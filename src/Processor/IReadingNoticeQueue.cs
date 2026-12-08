namespace Processor;

public interface IReadingNoticeQueue
{
    bool TryEnqueue(Reading reading);
}
