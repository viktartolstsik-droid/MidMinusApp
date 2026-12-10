namespace Processor;

public interface IReadingNotifier
{
    Task NotifyAsync(ReadingNotice notice, CancellationToken cancellationToken);
}
