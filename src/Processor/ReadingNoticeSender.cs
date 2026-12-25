namespace Processor;

public sealed class ReadingNoticeSender(
    ReadingNoticeQueue queue,
    IReadingNotifier notifier,
    ILogger<ReadingNoticeSender> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var notice in queue.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await notifier.NotifyAsync(notice, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Notice for readingId {ReadingId} failed", notice.Id);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
