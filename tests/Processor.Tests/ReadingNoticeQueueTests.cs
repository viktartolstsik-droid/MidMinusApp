using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Processor.Tests;

public sealed class ReadingNoticeQueueTests
{
    [Fact]
    public void FullQueue_DropsTheNewNotice()
    {
        var logger = new CollectingLogger<ReadingNoticeQueue>();
        var queue = new ReadingNoticeQueue(Options.Create(new NotificationOptions { QueueCapacity = 1 }), logger);
        var first = Reading(Guid.Parse("6f1c1d4a-1b2e-4c3d-9a5b-7e8f90123456"));
        var second = Reading(Guid.Parse("7a2d2e5b-2c3f-4d4e-8b6c-8f9012345678"));

        Assert.True(queue.TryEnqueue(first));
        Assert.False(queue.TryEnqueue(second));
        Assert.True(logger.Contains($"Dropped notice for readingId {second.Id}"));
    }

    [Fact]
    public async Task Sender_DeliversAQueuedNotice()
    {
        var queue = new ReadingNoticeQueue(
            Options.Create(new NotificationOptions { QueueCapacity = 4 }),
            NullLogger<ReadingNoticeQueue>.Instance);
        var notifier = new RecordingNotifier();
        var sender = new ReadingNoticeSender(queue, notifier, NullLogger<ReadingNoticeSender>.Instance);
        var reading = Reading(Guid.Parse("6f1c1d4a-1b2e-4c3d-9a5b-7e8f90123456"));
        await sender.StartAsync(CancellationToken.None);
        try
        {
            Assert.True(queue.TryEnqueue(reading));
            await WaitUntilAsync(() => notifier.Count == 1);
            Assert.Equal(reading.Id, notifier.Ids[0]);
        }
        finally
        {
            await sender.StopAsync(CancellationToken.None);
        }
    }

    private static Reading Reading(Guid id) => new()
    {
        Id = id,
        Location = "Kitchen",
        Type = "energy",
        Value = 1m,
        IngestedAt = new DateTimeOffset(2026, 11, 30, 7, 0, 0, TimeSpan.Zero),
    };

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(20);
        }

        throw new TimeoutException("Condition was not met in time.");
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

    private sealed class CollectingLogger<T> : ILogger<T>
    {
        private readonly List<string> _messages = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_messages)
            {
                _messages.Add(formatter(state, exception));
            }
        }

        public bool Contains(string text)
        {
            lock (_messages)
            {
                return _messages.Exists(message => message.Contains(text, StringComparison.Ordinal));
            }
        }
    }
}
