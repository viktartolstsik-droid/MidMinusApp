using System.Diagnostics;
using Contracts;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Processor;

public sealed class ReadingConsumer(
    IOptions<RabbitMqOptions> options,
    ReadingStore store,
    IReadingNoticeQueue notices,
    ILogger<ReadingConsumer> logger) : BackgroundService
{
    private const ushort PrefetchCount = 1;

    private readonly RabbitMqOptions _options = options.Value;
    private IConnection? _connection;
    private IChannel? _channel;

    public bool IsConnected => Volatile.Read(ref _channel) is { IsOpen: true };

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await ConsumeUntilDisconnectAsync(stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogWarning(ex, "RabbitMQ consumer disconnected; connecting again");
                    await Task.Delay(_options.ConnectTimeout, stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            await CloseAsync();
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await CloseAsync();
    }

    // Automatic recovery is off, matching the publisher: a dropped connection is closed and opened again,
    // and the queue is redeclared with the shared arguments.
    private async Task ConsumeUntilDisconnectAsync(CancellationToken stoppingToken)
    {
        using var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        connectTimeout.CancelAfter(_options.ConnectTimeout);

        var factory = new ConnectionFactory
        {
            HostName = _options.Host,
            Port = _options.Port,
            UserName = _options.UserName,
            Password = _options.Password,
            ClientProvidedName = "processor",
            AutomaticRecoveryEnabled = false,
            RequestedConnectionTimeout = _options.ConnectTimeout,
        };

        var connection = await factory.CreateConnectionAsync(connectTimeout.Token);
        try
        {
            var channel = await connection.CreateChannelAsync(cancellationToken: connectTimeout.Token);
            try
            {
                await DeclareAsync(channel, connectTimeout.Token);
                await channel.BasicQosAsync(prefetchSize: 0, PrefetchCount, global: false, connectTimeout.Token);

                var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                connection.ConnectionShutdownAsync += (_, _) =>
                {
                    closed.TrySetResult();
                    return Task.CompletedTask;
                };
                channel.ChannelShutdownAsync += (_, _) =>
                {
                    closed.TrySetResult();
                    return Task.CompletedTask;
                };

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += (_, delivery) => HandleAsync(channel, delivery, stoppingToken);
                await channel.BasicConsumeAsync(
                    queue: _options.Queue,
                    autoAck: false,
                    consumer: consumer,
                    cancellationToken: connectTimeout.Token);

                Volatile.Write(ref _connection, connection);
                Volatile.Write(ref _channel, channel);
                logger.LogInformation(
                    "Consuming {Queue} at {Host}:{Port} with prefetch {PrefetchCount}",
                    _options.Queue, _options.Host, _options.Port, PrefetchCount);

                if (!connection.IsOpen || !channel.IsOpen)
                {
                    return;
                }

                await closed.Task.WaitAsync(stoppingToken);
            }
            finally
            {
                if (ReferenceEquals(Volatile.Read(ref _channel), channel))
                {
                    Volatile.Write(ref _channel, null);
                }

                await channel.DisposeAsync();
            }
        }
        finally
        {
            if (ReferenceEquals(Volatile.Read(ref _connection), connection))
            {
                Volatile.Write(ref _connection, null);
            }

            await connection.DisposeAsync();
        }

        if (!stoppingToken.IsCancellationRequested)
        {
            throw new InvalidOperationException("RabbitMQ connection closed.");
        }
    }

    private async Task DeclareAsync(IChannel channel, CancellationToken cancellationToken)
    {
        await channel.QueueDeclareAsync(
            queue: RawReadingTransport.DeadLetterQueueFor(_options.Queue),
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: cancellationToken);
        await channel.QueueDeclareAsync(
            queue: _options.Queue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: RawReadingTransport.QueueArguments(_options.Queue),
            cancellationToken: cancellationToken);
    }

    private async Task HandleAsync(IChannel channel, BasicDeliverEventArgs delivery, CancellationToken stoppingToken)
    {
        using var activity = Tracing.Source.StartActivity("store reading");

        if (!ReadingPayload.TryRead(delivery.Body.Span, out var message) || message is null)
        {
            activity?.SetTag("reading.result", "Unreadable");
            activity?.SetStatus(ActivityStatusCode.Error, "Unreadable message");
            // Poison cannot become a row, so it is dead-lettered on the first delivery instead of spending the delivery limit.
            logger.LogWarning("Rejected unreadable reading for delivery {DeliveryTag}", delivery.DeliveryTag);
            await RejectAsync(channel, delivery.DeliveryTag, stoppingToken);
            logger.LogWarning("Nacked delivery {DeliveryTag} without requeue", delivery.DeliveryTag);
            return;
        }

        // The same id is in the logs of both services, so a span leads to its log lines.
        activity?.SetTag("messaging.message.id", message.MessageId.ToString());
        activity?.SetTag("reading.source_id", message.SourceId);

        using (logger.BeginScope(new Dictionary<string, object>
        {
            ["MessageId"] = message.MessageId,
            ["SourceId"] = message.SourceId,
        }))
        {
            try
            {
                var save = await store.SaveAsync(message, stoppingToken);
                activity?.SetTag("reading.result", save.Result.ToString());
                if (save.Result is ReadingSaveResult.Rejected or ReadingSaveResult.Unavailable)
                {
                    activity?.SetStatus(ActivityStatusCode.Error, save.Result.ToString());
                }

                switch (save.Result)
                {
                    case ReadingSaveResult.Stored:
                        logger.LogInformation(
                            "Stored reading messageId {MessageId} sourceId {SourceId} readingId {ReadingId}",
                            message.MessageId,
                            message.SourceId,
                            save.Reading!.Id);
                        await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, stoppingToken);
                        logger.LogInformation(
                            "Acked messageId {MessageId} sourceId {SourceId} readingId {ReadingId}",
                            message.MessageId,
                            message.SourceId,
                            save.Reading.Id);
                        // The notice leaves this handler immediately, so the next reading is not held behind HTTP.
                        notices.TryEnqueue(save.Reading);
                        break;
                    case ReadingSaveResult.Duplicate:
                        // The same poll was delivered again. The unique pair is already stored, so the redelivery is done.
                        logger.LogInformation(
                            "Duplicate reading messageId {MessageId} sourceId {SourceId}",
                            message.MessageId,
                            message.SourceId);
                        await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, stoppingToken);
                        logger.LogInformation(
                            "Acked duplicate messageId {MessageId} sourceId {SourceId}",
                            message.MessageId,
                            message.SourceId);
                        break;
                    case ReadingSaveResult.Rejected:
                        await RejectAsync(channel, delivery.DeliveryTag, stoppingToken);
                        logger.LogWarning(
                            "Nacked messageId {MessageId} sourceId {SourceId} without requeue",
                            message.MessageId,
                            message.SourceId);
                        break;
                    case ReadingSaveResult.Unavailable:
                        logger.LogWarning(
                            "Postgres unavailable for messageId {MessageId} sourceId {SourceId}; returning the delivery to the queue",
                            message.MessageId,
                            message.SourceId);
                        await Task.Delay(_options.RequeueDelay, stoppingToken);
                        await ReturnAsync(channel, delivery.DeliveryTag, stoppingToken);
                        logger.LogWarning(
                            "Nacked messageId {MessageId} sourceId {SourceId} with requeue",
                            message.MessageId,
                            message.SourceId);
                        break;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                activity?.SetStatus(ActivityStatusCode.Error, ex.GetType().Name);
                logger.LogWarning(ex, "Failed to accept delivery {DeliveryTag}; returning it to the queue", delivery.DeliveryTag);
                try
                {
                    await Task.Delay(_options.RequeueDelay, CancellationToken.None);
                }
                catch (OperationCanceledException)
                {
                }

                await ReturnAsync(channel, delivery.DeliveryTag, CancellationToken.None);
                logger.LogWarning(
                    "Nacked messageId {MessageId} sourceId {SourceId} with requeue",
                    message.MessageId,
                    message.SourceId);
            }
        }
    }

    private async Task RejectAsync(IChannel channel, ulong deliveryTag, CancellationToken cancellationToken)
    {
        try
        {
            await channel.BasicNackAsync(deliveryTag, multiple: false, requeue: false, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogDebug(ex, "Rejecting delivery {DeliveryTag} failed", deliveryTag);
        }
    }

    private async Task ReturnAsync(IChannel channel, ulong deliveryTag, CancellationToken cancellationToken)
    {
        try
        {
            await channel.BasicNackAsync(deliveryTag, multiple: false, requeue: true, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogDebug(ex, "Returning delivery {DeliveryTag} to the queue failed", deliveryTag);
        }
    }

    private async Task CloseAsync()
    {
        var channel = Interlocked.Exchange(ref _channel, null);
        var connection = Interlocked.Exchange(ref _connection, null);

        try
        {
            if (channel is not null)
            {
                await channel.DisposeAsync();
            }

            if (connection is not null)
            {
                await connection.DisposeAsync();
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Closing a broken RabbitMQ connection failed");
        }
    }
}
