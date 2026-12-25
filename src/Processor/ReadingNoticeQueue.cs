using System.Threading.Channels;
using Microsoft.Extensions.Options;

namespace Processor;

public sealed class ReadingNoticeQueue : IReadingNoticeQueue
{
    private readonly Channel<ReadingNotice> _notices;
    private readonly ILogger<ReadingNoticeQueue> _logger;

    public ReadingNoticeQueue(IOptions<NotificationOptions> options, ILogger<ReadingNoticeQueue> logger)
    {
        _logger = logger;
        _notices = Channel.CreateBounded<ReadingNotice>(new BoundedChannelOptions(options.Value.QueueCapacity)
        {
            // TryWrite returns immediately when the queue is full, so the consumer never waits.
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
        });
    }

    public ChannelReader<ReadingNotice> Reader => _notices.Reader;

    public bool TryEnqueue(Reading reading)
    {
        var notice = new ReadingNotice(
            reading.Id,
            reading.Location,
            reading.Type,
            reading.Value,
            reading.Unit,
            reading.IngestedAt);
        if (_notices.Writer.TryWrite(notice))
        {
            return true;
        }

        _logger.LogWarning("Dropped notice for readingId {ReadingId}; the notification queue is full", reading.Id);
        return false;
    }
}
