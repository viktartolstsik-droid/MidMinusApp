namespace Processor;

public sealed class NotificationOptions
{
    public const string SectionName = "Notification";

    public Uri? BaseUrl { get; set; }

    // One try plus two repeats. The sender, not the queue consumer, waits between them.
    public int MaxAttempts { get; set; } = 3;

    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromMilliseconds(200);

    // Slack for a burst. Past this, a new notice is dropped and the stored row stays readable through GraphQL.
    public int QueueCapacity { get; set; } = 1000;
}
