namespace Processor;

public interface IReadingNotifier
{
    Task NotifyAsync(Reading reading, CancellationToken cancellationToken);
}
