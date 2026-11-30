using System.Text.Json;
using Contracts;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Processor;

public sealed class ReadingConsumer(IOptions<RabbitMqOptions> options, ILogger<ReadingConsumer> logger) : BackgroundService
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
        try
        {
            var message = JsonSerializer.Deserialize<RawReadingMessage>(delivery.Body.Span, RawReadingTransport.JsonOptions);
            if (message is null)
            {
                // Unreadable JSON is not acknowledged. Returning it lets the quorum delivery limit dead-letter it.
                // Rejecting poison messages without requeue is the next task.
                await ReturnAsync(channel, delivery.DeliveryTag, stoppingToken);
                return;
            }

            logger.LogInformation(
                "Consumed reading messageId {MessageId} sourceId {SourceId}",
                message.MessageId,
                message.SourceId);

            // Acknowledged as soon as the JSON is read, so the stand queue does not fill up before the database exists.
            // The validate-and-dedupe task moves this ack to after a committed save.
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, stoppingToken);
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "Unreadable JSON for delivery {DeliveryTag}; returning it to the queue", delivery.DeliveryTag);
            await ReturnAsync(channel, delivery.DeliveryTag, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to accept delivery {DeliveryTag}; returning it to the queue", delivery.DeliveryTag);
            await ReturnAsync(channel, delivery.DeliveryTag, CancellationToken.None);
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
