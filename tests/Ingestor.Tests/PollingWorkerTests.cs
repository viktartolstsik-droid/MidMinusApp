using System.Net;
using Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Ingestor.Tests;

public sealed class PollingWorkerTests
{
    private const string ThreeMeters = """
        [
          { "type": "energy", "name": "Kitchen", "payload": { "energy": 482.13 } },
          { "type": "air_quality", "name": "Kitchen", "payload": { "co2": 640, "pm25": 12, "humidity": 41 } },
          { "type": "motion", "name": "Kitchen", "payload": { "motionDetected": true } }
        ]
        """;

    [Fact]
    public async Task Success_PublishesEveryMappedMessageWithOneIngestedAt()
    {
        var publisher = new FakePublisher();
        using var provider = BuildProvider(new StubHandler(StubHandler.Json(ThreeMeters)), publisher);

        await PollOnceAsync(provider);

        var batch = Assert.Single(publisher.Batches);
        Assert.Equal(
            ["Kitchen:energy", "Kitchen:air_quality.co2", "Kitchen:air_quality.pm25", "Kitchen:air_quality.humidity", "Kitchen:motion"],
            batch.Select(message => message.SourceId));
        Assert.Single(batch.Select(message => message.IngestedAt).Distinct());
    }

    [Fact]
    public async Task BadMeter_IsSkippedAndTheRestIsPublished()
    {
        var publisher = new FakePublisher();
        var body = """
            [
              { "type": "energy", "name": "Kitchen", "payload": { "energy": 1.5 } },
              { "type": "unknown", "name": "Garage", "payload": {} }
            ]
            """;
        using var provider = BuildProvider(new StubHandler(StubHandler.Json(body)), publisher);

        await PollOnceAsync(provider);

        var message = Assert.Single(Assert.Single(publisher.Batches));
        Assert.Equal("Kitchen:energy", message.SourceId);
    }

    [Fact]
    public async Task EmptyArray_PublishesNothing()
    {
        var publisher = new FakePublisher();
        using var provider = BuildProvider(new StubHandler(StubHandler.Json("[]")), publisher);

        await PollOnceAsync(provider);

        Assert.Equal(0, publisher.Calls);
    }

    [Fact]
    public async Task MalformedBody_PublishesNothing()
    {
        var publisher = new FakePublisher();
        using var provider = BuildProvider(new StubHandler(StubHandler.Json("""{"error":"data corrupted"}[]""")), publisher);

        await PollOnceAsync(provider);

        Assert.Equal(0, publisher.Calls);
    }

    [Fact]
    public async Task Unauthorized_PublishesNothing()
    {
        var publisher = new FakePublisher();
        using var provider = BuildProvider(new StubHandler(StubHandler.Status(HttpStatusCode.Unauthorized)), publisher);

        await PollOnceAsync(provider);

        Assert.Equal(0, publisher.Calls);
    }

    [Fact]
    public async Task Success_LogsPublishedMessageIdAndPollSummary()
    {
        var publisher = new FakePublisher();
        var logger = new CollectingLogger<PollingWorker>();
        using var provider = BuildProvider(new StubHandler(StubHandler.Json(ThreeMeters)), publisher, logger);

        await PollOnceAsync(provider);

        var published = Assert.Single(publisher.Batches);
        foreach (var message in published)
        {
            Assert.True(logger.Contains($"Published reading messageId {message.MessageId} sourceId {message.SourceId}"));
        }

        Assert.True(logger.Contains("HTTP status 200"));
        Assert.True(logger.Contains("retries 0"));
        Assert.True(logger.Contains("circuit Closed"));
        Assert.True(logger.Contains("skipped 0"));
        Assert.True(logger.Contains("published 5 messages"));
        Assert.DoesNotContain(logger.Snapshot(), line => line.Contains("test-key", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FailedPoll_LogsStatusRetriesAndCircuit()
    {
        var publisher = new FakePublisher();
        var logger = new CollectingLogger<PollingWorker>();
        using var provider = BuildProvider(
            new StubHandler(StubHandler.Status(HttpStatusCode.Unauthorized)),
            publisher,
            logger);

        await PollOnceAsync(provider);

        Assert.Equal(0, publisher.Calls);
        Assert.True(logger.Contains("HTTP status 401"));
        Assert.True(logger.Contains("retries 0"));
        Assert.True(logger.Contains("circuit Closed"));
        Assert.DoesNotContain(logger.Snapshot(), line => line.Contains("test-key", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PublishFailure_DoesNotThrowAndNextCycleRetries()
    {
        var publisher = new FakePublisher(failures: 1);
        using var provider = BuildProvider(new StubHandler(StubHandler.Json(ThreeMeters)), publisher);
        var worker = CreateWorker(provider);

        await worker.PollOnceAsync(1, CancellationToken.None);
        await worker.PollOnceAsync(2, CancellationToken.None);

        Assert.Equal(2, publisher.Calls);
        Assert.Equal(5, Assert.Single(publisher.Batches).Count);
    }

    private static Task PollOnceAsync(IServiceProvider provider) =>
        CreateWorker(provider).PollOnceAsync(1, CancellationToken.None);

    private static PollingWorker CreateWorker(IServiceProvider provider) =>
        ActivatorUtilities.CreateInstance<PollingWorker>(provider);

    private static ServiceProvider BuildProvider(
        StubHandler handler,
        FakePublisher publisher,
        CollectingLogger<PollingWorker>? logger = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOptions<PollingOptions>();
        services.AddOptions<WeakAppOptions>().Configure(options =>
        {
            options.BaseUrl = new Uri("http://weakapp:8080");
            options.ApiKey = "test-key";
        });
        services.AddWeakAppClient(retryDelay: TimeSpan.FromMilliseconds(1))
            .ConfigurePrimaryHttpMessageHandler(() => handler);
        services.AddSingleton<IReadingPublisher>(publisher);
        if (logger is not null)
        {
            services.AddSingleton<ILogger<PollingWorker>>(logger);
        }

        return services.BuildServiceProvider();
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

    private sealed class FakePublisher(int failures = 0) : IReadingPublisher
    {
        private readonly List<IReadOnlyList<RawReadingMessage>> _batches = [];

        public int Calls { get; private set; }

        public IReadOnlyList<IReadOnlyList<RawReadingMessage>> Batches => _batches;

        public Task PublishAsync(IReadOnlyList<RawReadingMessage> messages, CancellationToken cancellationToken)
        {
            Calls++;
            if (Calls <= failures)
            {
                throw new IOException("broker unreachable");
            }

            _batches.Add(messages);
            return Task.CompletedTask;
        }
    }
}
