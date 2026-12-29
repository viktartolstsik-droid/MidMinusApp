using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Contracts;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Notification;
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

public sealed class ReadingConsumerTests(RabbitMqFixture rabbit, PostgresFixture postgres)
    : IClassFixture<RabbitMqFixture>, IClassFixture<PostgresFixture>
{
    private static readonly DateTimeOffset IngestedAt = new(2026, 11, 30, 7, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ReadableJson_IsStoredAndAcknowledged()
    {
        var queue = $"test.{Guid.NewGuid():N}";
        var message = Sample($"Kitchen:air_quality.co2:{Guid.NewGuid():N}", "air_quality.co2", IngestedAt, 640m);
        await using var provider = await CreateDatabaseAsync();
        var logger = new CollectingLogger<ReadingConsumer>();
        var consumer = CreateConsumer(queue, logger, provider);
        await consumer.StartAsync(CancellationToken.None);
        try
        {
            await WaitUntilAsync(() => consumer.IsConnected);
            var health = await new RabbitMqHealthCheck(consumer).CheckHealthAsync(new HealthCheckContext());
            Assert.Equal(HealthStatus.Healthy, health.Status);

            await PublishAsync(queue, Serialize(message));
            await WaitUntilAsync(() => logger.Contains($"Stored reading messageId {message.MessageId}"));
            await WaitUntilSettledAsync(queue);

            var row = await LoadAsync(provider, message.SourceId, message.IngestedAt);
            Assert.Equal(message.Location, row.Location);
            Assert.Equal(message.Type, row.Type);
            Assert.Equal(message.Value, row.Value);
            Assert.Null(row.Unit);
            Assert.NotEqual(Guid.Empty, row.Id);
            Assert.NotEqual(default, row.CreatedAt);
            Assert.True(logger.Contains($"readingId {row.Id}"));
            Assert.True(logger.Contains($"Acked messageId {message.MessageId}"));
            Assert.Null(await PeekDeadLetterAsync(queue));
        }
        finally
        {
            await consumer.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Delivery_ContinuesTheTraceFromMessageHeaders()
    {
        var traceId = ActivityTraceId.CreateRandom();
        var finished = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is Tracing.SourceName or RabbitMQActivitySource.SubscriberSourceName or "Npgsql",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = finished.Enqueue,
        };
        ActivitySource.AddActivityListener(listener);

        var queue = $"test.{Guid.NewGuid():N}";
        var message = Sample($"Kitchen:energy:{Guid.NewGuid():N}", "energy", IngestedAt, 12m);
        await using var provider = await CreateDatabaseAsync();
        var consumer = CreateConsumer(queue, new CollectingLogger<ReadingConsumer>(), provider);
        await consumer.StartAsync(CancellationToken.None);
        try
        {
            await WaitUntilAsync(() => consumer.IsConnected);
            await PublishAsync(queue, Serialize(message), new Dictionary<string, object?>
            {
                ["traceparent"] = $"00-{traceId}-{ActivitySpanId.CreateRandom()}-01",
            });

            await WaitUntilAsync(() => finished.Any(activity => activity.TraceId == traceId && activity.OperationName == "store reading"));
            var store = finished.Single(activity => activity.TraceId == traceId && activity.OperationName == "store reading");
            Assert.Equal("Stored", store.GetTagItem("reading.result"));
            Assert.Equal(message.MessageId.ToString(), store.GetTagItem("messaging.message.id"));
            Assert.Contains(finished, activity => activity.Source.Name == "Npgsql" && activity.ParentSpanId == store.SpanId);
        }
        finally
        {
            await consumer.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task SameSourceAndIngestedAt_AcknowledgesTheSecondDelivery()
    {
        var queue = $"test.{Guid.NewGuid():N}";
        var first = Sample($"Hall:motion:{Guid.NewGuid():N}", "motion", IngestedAt, 0m);
        var second = first with { MessageId = Guid.NewGuid() };
        await using var provider = await CreateDatabaseAsync();
        var logger = new CollectingLogger<ReadingConsumer>();
        var notifier = new RecordingNotifier();
        var notices = CreateNoticeQueue(8);
        var sender = new ReadingNoticeSender(notices, notifier, NullLogger<ReadingNoticeSender>.Instance);
        await sender.StartAsync(CancellationToken.None);
        var consumer = CreateConsumer(queue, logger, provider, notices);
        await consumer.StartAsync(CancellationToken.None);
        try
        {
            await WaitUntilAsync(() => consumer.IsConnected);
            await PublishAsync(queue, Serialize(first));
            await PublishAsync(queue, Serialize(second));
            await WaitUntilAsync(() => logger.Contains($"Duplicate reading messageId {second.MessageId}"));
            await WaitUntilAsync(() => logger.Contains($"Acked duplicate messageId {second.MessageId}"));
            await WaitUntilAsync(() => notifier.Count >= 1);
            await Task.Delay(200);
            await WaitUntilSettledAsync(queue);

            Assert.Equal(1, notifier.Count);
            Assert.Equal(1, await CountAsync(provider, first.SourceId));
            var row = await LoadAsync(provider, first.SourceId, first.IngestedAt);
            Assert.Equal(0m, row.Value);
            Assert.Equal(row.Id, notifier.Ids[0]);
            Assert.Null(await PeekDeadLetterAsync(queue));
        }
        finally
        {
            await consumer.StopAsync(CancellationToken.None);
            await sender.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task TwoPolls_SameValueDifferentIngestedAt_StoresTwoRows()
    {
        var queue = $"test.{Guid.NewGuid():N}";
        var sourceId = $"Hall:motion:{Guid.NewGuid():N}";
        var first = Sample(sourceId, "motion", IngestedAt, 1m);
        var second = Sample(sourceId, "motion", IngestedAt.AddMinutes(1), 1m);
        await using var provider = await CreateDatabaseAsync();
        var logger = new CollectingLogger<ReadingConsumer>();
        var consumer = CreateConsumer(queue, logger, provider);
        await consumer.StartAsync(CancellationToken.None);
        try
        {
            await WaitUntilAsync(() => consumer.IsConnected);
            await PublishAsync(queue, Serialize(first));
            await PublishAsync(queue, Serialize(second));
            await WaitUntilAsync(() => logger.Contains($"Stored reading messageId {second.MessageId}"));
            await WaitUntilSettledAsync(queue);

            Assert.Equal(2, await CountAsync(provider, first.SourceId));
            Assert.Null(await PeekDeadLetterAsync(queue));
        }
        finally
        {
            await consumer.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task UnreadableJson_GoesToDeadLetterOnFirstDelivery()
    {
        var queue = $"test.{Guid.NewGuid():N}";
        var logger = new CollectingLogger<ReadingConsumer>();
        await using var provider = await CreateDatabaseAsync();
        var consumer = CreateConsumer(queue, logger, provider);
        await consumer.StartAsync(CancellationToken.None);
        try
        {
            await WaitUntilAsync(() => consumer.IsConnected);
            await PublishAsync(queue, "not-json"u8.ToArray());

            var deadLetter = await WaitForDeadLetterAsync(queue);
            Assert.Equal("not-json", Encoding.UTF8.GetString(deadLetter.Body.Span));
            Assert.True(DeliveryCount(deadLetter) < RawReadingTransport.DeliveryLimit);
            Assert.DoesNotContain(logger.Snapshot(), message => message.Contains("Stored reading", StringComparison.Ordinal));
            Assert.True(logger.Contains("Nacked delivery"));
            await WaitUntilSettledAsync(queue);
        }
        finally
        {
            await consumer.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task MissingRequiredField_GoesToDeadLetterOnFirstDelivery()
    {
        var queue = $"test.{Guid.NewGuid():N}";
        var message = Sample($"Kitchen:energy:{Guid.NewGuid():N}", "energy", IngestedAt, 12m);
        var node = JsonNode.Parse(JsonSerializer.Serialize(message, RawReadingTransport.JsonOptions))!.AsObject();
        node.Remove("location");
        var body = Encoding.UTF8.GetBytes(node.ToJsonString());

        var logger = new CollectingLogger<ReadingConsumer>();
        await using var provider = await CreateDatabaseAsync();
        var consumer = CreateConsumer(queue, logger, provider);
        await consumer.StartAsync(CancellationToken.None);
        try
        {
            await WaitUntilAsync(() => consumer.IsConnected);
            await PublishAsync(queue, body);

            var deadLetter = await WaitForDeadLetterAsync(queue);
            Assert.Equal(Encoding.UTF8.GetString(body), Encoding.UTF8.GetString(deadLetter.Body.Span));
            Assert.True(DeliveryCount(deadLetter) < RawReadingTransport.DeliveryLimit);
            Assert.Equal(0, await CountAsync(provider, message.SourceId));
            await WaitUntilSettledAsync(queue);
        }
        finally
        {
            await consumer.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task NewRow_ReachesAConnectedClient()
    {
        var queue = $"test.{Guid.NewGuid():N}";
        var message = Sample($"Kitchen:air_quality.co2:{Guid.NewGuid():N}", "air_quality.co2", IngestedAt, 640m);
        await using var notification = new WebApplicationFactory<ReadingsHub>();
        await using var provider = await CreateDatabaseAsync();
        var received = new TaskCompletionSource<ReadingPersistedNotification>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var connection = await ConnectClientAsync(notification, reading => received.TrySetResult(reading));
        using var http = new HttpClient(notification.Server.CreateHandler())
        {
            BaseAddress = notification.Server.BaseAddress,
            Timeout = TimeSpan.FromSeconds(3),
        };
        var notifier = new ReadingNotifier(
            http,
            Options.Create(new NotificationOptions { BaseUrl = http.BaseAddress, RetryDelay = TimeSpan.FromMilliseconds(10) }),
            NullLogger<ReadingNotifier>.Instance);

        var logger = new CollectingLogger<ReadingConsumer>();
        var notices = CreateNoticeQueue(8);
        var sender = new ReadingNoticeSender(notices, notifier, NullLogger<ReadingNoticeSender>.Instance);
        await sender.StartAsync(CancellationToken.None);
        var consumer = CreateConsumer(queue, logger, provider, notices);
        await consumer.StartAsync(CancellationToken.None);
        try
        {
            await WaitUntilAsync(() => consumer.IsConnected);
            await PublishAsync(queue, Serialize(message));
            var update = await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await WaitUntilSettledAsync(queue);

            var row = await LoadAsync(provider, message.SourceId, message.IngestedAt);
            Assert.Equal(row.Id, update.ReadingId);
            Assert.Equal(message.Location, update.Location);
            Assert.Equal(message.Type, update.Type);
            Assert.Equal(message.Value, update.Value);
            Assert.Null(update.Unit);
            Assert.Equal(message.IngestedAt, update.RecordedAt);
            Assert.Null(await PeekDeadLetterAsync(queue));
        }
        finally
        {
            await consumer.StopAsync(CancellationToken.None);
            await sender.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task StoppedNotification_StillStoresAndAcknowledges()
    {
        var queue = $"test.{Guid.NewGuid():N}";
        var message = Sample($"Hall:energy:{Guid.NewGuid():N}", "energy", IngestedAt, 12m);
        var handler = new ThrowingHandler();
        using var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://notification"),
            Timeout = TimeSpan.FromSeconds(1),
        };
        var notifier = new ReadingNotifier(
            http,
            Options.Create(new NotificationOptions
            {
                BaseUrl = http.BaseAddress,
                MaxAttempts = 2,
                RetryDelay = TimeSpan.Zero,
            }),
            NullLogger<ReadingNotifier>.Instance);
        await using var provider = await CreateDatabaseAsync();
        var logger = new CollectingLogger<ReadingConsumer>();
        var notices = CreateNoticeQueue(8);
        var sender = new ReadingNoticeSender(notices, notifier, NullLogger<ReadingNoticeSender>.Instance);
        await sender.StartAsync(CancellationToken.None);
        var consumer = CreateConsumer(queue, logger, provider, notices);
        await consumer.StartAsync(CancellationToken.None);
        try
        {
            await WaitUntilAsync(() => consumer.IsConnected);
            await PublishAsync(queue, Serialize(message));
            await WaitUntilAsync(() => handler.Calls >= 2);
            await Task.Delay(100);
            await WaitUntilSettledAsync(queue);

            Assert.Equal(2, handler.Calls);
            Assert.False(logger.Contains("returning the delivery to the queue"));
            Assert.Equal(1, await CountAsync(provider, message.SourceId));
            Assert.Equal(12m, (await LoadAsync(provider, message.SourceId, message.IngestedAt)).Value);
            Assert.Null(await PeekDeadLetterAsync(queue));
        }
        finally
        {
            await consumer.StopAsync(CancellationToken.None);
            await sender.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task SlowNotification_DoesNotHoldTheNextReading()
    {
        var queue = $"test.{Guid.NewGuid():N}";
        var sourceId = $"Kitchen:energy:{Guid.NewGuid():N}";
        var first = Sample(sourceId, "energy", IngestedAt, 1m);
        var second = Sample(sourceId, "energy", IngestedAt.AddMinutes(1), 2m);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var notifier = new HoldingNotifier(gate.Task);
        var notices = CreateNoticeQueue(8);
        var sender = new ReadingNoticeSender(notices, notifier, NullLogger<ReadingNoticeSender>.Instance);
        await sender.StartAsync(CancellationToken.None);
        await using var provider = await CreateDatabaseAsync();
        var logger = new CollectingLogger<ReadingConsumer>();
        var consumer = CreateConsumer(queue, logger, provider, notices);
        await consumer.StartAsync(CancellationToken.None);
        try
        {
            await WaitUntilAsync(() => consumer.IsConnected);
            await PublishAsync(queue, Serialize(first));
            await PublishAsync(queue, Serialize(second));
            await WaitUntilAsync(() => logger.Contains($"Stored reading messageId {second.MessageId}"));
            await WaitUntilSettledAsync(queue);

            Assert.Equal(2, await CountAsync(provider, sourceId));
            Assert.Null(await PeekDeadLetterAsync(queue));
        }
        finally
        {
            gate.TrySetResult();
            await consumer.StopAsync(CancellationToken.None);
            await sender.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task UnreachableBroker_ReadyIsUnhealthy()
    {
        var logger = new CollectingLogger<ReadingConsumer>();
        var services = new ServiceCollection();
        services.AddDbContextFactory<ReadingsDbContext>(options => options.UseNpgsql(
            "Host=127.0.0.1;Port=1;Database=midminus;Username=midminus;Password=change-me;Timeout=1"));
        await using var provider = services.BuildServiceProvider();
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
            new ReadingStore(provider.GetRequiredService<IDbContextFactory<ReadingsDbContext>>(), NullLogger<ReadingStore>.Instance),
            new DiscardingNoticeQueue(),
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

    private ReadingConsumer CreateConsumer(
        string queue,
        CollectingLogger<ReadingConsumer> logger,
        ServiceProvider provider,
        IReadingNoticeQueue? notices = null) =>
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
            new ReadingStore(provider.GetRequiredService<IDbContextFactory<ReadingsDbContext>>(), NullLogger<ReadingStore>.Instance),
            notices ?? new DiscardingNoticeQueue(),
            logger);

    private static ReadingNoticeQueue CreateNoticeQueue(int capacity) =>
        new(
            Options.Create(new NotificationOptions { QueueCapacity = capacity }),
            NullLogger<ReadingNoticeQueue>.Instance);

    private async Task<ServiceProvider> CreateDatabaseAsync()
    {
        var services = new ServiceCollection();
        services.AddDbContextFactory<ReadingsDbContext>(options => options.UseNpgsql(postgres.Container.GetConnectionString()));
        var provider = services.BuildServiceProvider();
        await using var db = await provider.GetRequiredService<IDbContextFactory<ReadingsDbContext>>().CreateDbContextAsync();
        await db.Database.MigrateAsync();
        return provider;
    }

    private static async Task<Reading> LoadAsync(ServiceProvider provider, string sourceId, DateTimeOffset ingestedAt)
    {
        await using var db = await provider.GetRequiredService<IDbContextFactory<ReadingsDbContext>>().CreateDbContextAsync();
        return await db.Readings.SingleAsync(row => row.SourceId == sourceId && row.IngestedAt == ingestedAt);
    }

    private static async Task<int> CountAsync(ServiceProvider provider, string sourceId)
    {
        await using var db = await provider.GetRequiredService<IDbContextFactory<ReadingsDbContext>>().CreateDbContextAsync();
        return await db.Readings.CountAsync(row => row.SourceId == sourceId);
    }

    private static RawReadingMessage Sample(string sourceId, string type, DateTimeOffset ingestedAt, decimal value) => new(
        MessageId: Guid.NewGuid(),
        IngestedAt: ingestedAt,
        SourceId: sourceId,
        Location: sourceId.Split(':')[0],
        Type: type,
        Value: value,
        Unit: null,
        RawPayload: null);

    private static byte[] Serialize(RawReadingMessage message) =>
        JsonSerializer.SerializeToUtf8Bytes(message, RawReadingTransport.JsonOptions);

    private static long DeliveryCount(BasicGetResult delivery)
    {
        if (delivery.BasicProperties.Headers is not { } headers
            || !headers.TryGetValue("x-delivery-count", out var value)
            || value is null)
        {
            return 0;
        }

        return Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private async Task PublishAsync(string queue, byte[] body, Dictionary<string, object?>? headers = null)
    {
        await using var connection = await ConnectAsync();
        await using var channel = await connection.CreateChannelAsync();
        await channel.BasicPublishAsync(string.Empty, queue, mandatory: false, new BasicProperties { Headers = headers }, body);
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

    private async Task<BasicGetResult?> PeekDeadLetterAsync(string queue)
    {
        await using var connection = await ConnectAsync();
        await using var channel = await connection.CreateChannelAsync();
        return await channel.BasicGetAsync(RawReadingTransport.DeadLetterQueueFor(queue), autoAck: false);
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

    private static async Task<HubConnection> ConnectClientAsync(
        WebApplicationFactory<ReadingsHub> notification,
        Action<ReadingPersistedNotification> onReading)
    {
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(notification.Server.BaseAddress, "/hubs/readings"), options =>
            {
                options.HttpMessageHandlerFactory = _ => notification.Server.CreateHandler();
                options.WebSocketFactory = (context, cancellationToken) =>
                {
                    var webSocketUri = new UriBuilder(context.Uri) { Scheme = "ws" }.Uri;
                    return new ValueTask<WebSocket>(
                        notification.Server.CreateWebSocketClient().ConnectAsync(webSocketUri, cancellationToken));
                };
            })
            .Build();
        connection.On("ReadingUpdated", onReading);
        await connection.StartAsync();
        return connection;
    }

    private sealed class RecordingNotifier : IReadingNotifier
    {
        private readonly List<Guid> _ids = [];

        public int Count
        {
            get
            {
                lock (_ids)
                {
                    return _ids.Count;
                }
            }
        }

        public IReadOnlyList<Guid> Ids
        {
            get
            {
                lock (_ids)
                {
                    return [.. _ids];
                }
            }
        }

        public Task NotifyAsync(ReadingNotice notice, CancellationToken cancellationToken)
        {
            lock (_ids)
            {
                _ids.Add(notice.Id);
            }

            return Task.CompletedTask;
        }
    }

    private sealed class HoldingNotifier(Task gate) : IReadingNotifier
    {
        public Task NotifyAsync(ReadingNotice notice, CancellationToken cancellationToken) =>
            gate.WaitAsync(cancellationToken);
    }

    private sealed class DiscardingNoticeQueue : IReadingNoticeQueue
    {
        public bool TryEnqueue(Reading reading) => true;
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        public int Calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            throw new HttpRequestException("Notification is stopped.");
        }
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
