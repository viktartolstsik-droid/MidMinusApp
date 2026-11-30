using System.Text;
using System.Text.Json;
using Contracts;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using Testcontainers.RabbitMq;

namespace Processor.Tests;

public sealed class RabbitMqFixture : IAsyncLifetime
{
    public const string UserName = "test";
    public const string Password = "test";

    public RabbitMqContainer Container { get; } = new RabbitMqBuilder("rabbitmq:3-management-alpine")
        .WithUsername(UserName)
        .WithPassword(Password)
        .Build();

    public Task InitializeAsync() => Container.StartAsync();

    public Task DisposeAsync() => Container.DisposeAsync().AsTask();
}

public sealed class ReadingConsumerTests(RabbitMqFixture rabbit) : IClassFixture<RabbitMqFixture>
{
    private static readonly DateTimeOffset IngestedAt = new(2026, 11, 30, 7, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ReadableJson_IsAcknowledgedAndLogged()
    {
        var queue = $"test.{Guid.NewGuid():N}";
        var message = new RawReadingMessage(
            MessageId: Guid.NewGuid(),
            IngestedAt: IngestedAt,
            SourceId: "Kitchen:air_quality.co2",
            Location: "Kitchen",
            Type: "air_quality.co2",
            Value: 640m,
            Unit: null,
            RawPayload: null);

        var logger = new CollectingLogger<ReadingConsumer>();
        var consumer = CreateConsumer(queue, logger);
        await consumer.StartAsync(CancellationToken.None);
        try
        {
            await WaitUntilAsync(() => consumer.IsConnected);
            var health = await new RabbitMqHealthCheck(consumer).CheckHealthAsync(new HealthCheckContext());
            Assert.Equal(HealthStatus.Healthy, health.Status);

            await PublishAsync(queue, JsonSerializer.SerializeToUtf8Bytes(message, RawReadingTransport.JsonOptions));
            await WaitUntilAsync(() => logger.Contains($"messageId {message.MessageId}") && logger.Contains($"sourceId {message.SourceId}"));
            await WaitUntilSettledAsync(queue);
        }
        finally
        {
            await consumer.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task UnreadableJson_IsNotAcknowledged()
    {
        var queue = $"test.{Guid.NewGuid():N}";
        var logger = new CollectingLogger<ReadingConsumer>();
        var consumer = CreateConsumer(queue, logger);
        await consumer.StartAsync(CancellationToken.None);
        try
        {
            await WaitUntilAsync(() => consumer.IsConnected);
            await PublishAsync(queue, "not-json"u8.ToArray());

            var deadLetter = await WaitForDeadLetterAsync(queue);
            Assert.Equal("not-json", Encoding.UTF8.GetString(deadLetter.Body.Span));
            Assert.DoesNotContain(logger.Snapshot(), message => message.Contains("Consumed reading", StringComparison.Ordinal));
            await WaitUntilSettledAsync(queue);
        }
        finally
        {
            await consumer.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task UnreachableBroker_ReadyIsUnhealthy()
    {
        var logger = new CollectingLogger<ReadingConsumer>();
        var consumer = new ReadingConsumer(
            Options.Create(new RabbitMqOptions
            {
                Host = "127.0.0.1",
                Port = 1,
                UserName = RabbitMqFixture.UserName,
                Password = RabbitMqFixture.Password,
                Queue = "unused",
                ConnectTimeout = TimeSpan.FromSeconds(1),
            }),
            logger);
        await consumer.StartAsync(CancellationToken.None);
        try
        {
            await WaitUntilAsync(() => logger.Contains("connecting again"));
            var health = await new RabbitMqHealthCheck(consumer).CheckHealthAsync(new HealthCheckContext());
            Assert.Equal(HealthStatus.Unhealthy, health.Status);
            Assert.False(consumer.IsConnected);
        }
        finally
        {
            await consumer.StopAsync(CancellationToken.None);
        }
    }

    private ReadingConsumer CreateConsumer(string queue, CollectingLogger<ReadingConsumer> logger) =>
        new(
            Options.Create(new RabbitMqOptions
            {
                Host = rabbit.Container.Hostname,
                Port = rabbit.Container.GetMappedPublicPort(5672),
                UserName = RabbitMqFixture.UserName,
                Password = RabbitMqFixture.Password,
                Queue = queue,
                ConnectTimeout = TimeSpan.FromSeconds(5),
            }),
            logger);

    private async Task PublishAsync(string queue, byte[] body)
    {
        await using var connection = await ConnectAsync();
        await using var channel = await connection.CreateChannelAsync();
        await channel.BasicPublishAsync(string.Empty, queue, mandatory: false, new BasicProperties(), body);
    }

    private Task<IConnection> ConnectAsync() =>
        new ConnectionFactory { Uri = new Uri(rabbit.Container.GetConnectionString()) }.CreateConnectionAsync();

    private async Task<BasicGetResult> WaitForDeadLetterAsync(string queue)
    {
        await using var connection = await ConnectAsync();
        await using var channel = await connection.CreateChannelAsync();
        var deadLetterQueue = RawReadingTransport.DeadLetterQueueFor(queue);
        for (var attempt = 0; attempt < 50; attempt++)
        {
            if (await channel.BasicGetAsync(deadLetterQueue, autoAck: true) is { } deadLetter)
            {
                return deadLetter;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException($"No message reached {deadLetterQueue}.");
    }

    private async Task WaitUntilSettledAsync(string queue)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            var listed = await rabbit.Container.ExecAsync(
                ["rabbitmqctl", "list_queues", "name", "messages", "messages_unacknowledged", "--quiet"]);
            if (listed.ExitCode == 0 && listed.Stdout.Split('\n').Any(line => line.StartsWith($"{queue}\t0\t0", StringComparison.Ordinal)))
            {
                return;
            }

            await Task.Delay(100);
        }

        var last = await rabbit.Container.ExecAsync(
            ["rabbitmqctl", "list_queues", "name", "messages", "messages_unacknowledged"]);
        throw new TimeoutException($"Queue {queue} still has messages or unacknowledged deliveries.{Environment.NewLine}{last.Stdout}");
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException("Condition was not met in time.");
    }

    private sealed class CollectingLogger<T> : ILogger<T>
    {
        private readonly object _gate = new();

        private readonly List<string> _messages = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_gate)
            {
                _messages.Add(formatter(state, exception));
            }
        }

        public bool Contains(string text)
        {
            lock (_gate)
            {
                return _messages.Exists(message => message.Contains(text, StringComparison.Ordinal));
            }
        }

        public string[] Snapshot()
        {
            lock (_gate)
            {
                return [.. _messages];
            }
        }
    }
}
