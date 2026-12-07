namespace Processor;

public sealed class NotificationOptions
{
    public const string SectionName = "Notification";

    public Uri? BaseUrl { get; set; }

    // One try plus two repeats. A longer loop would hold the consumer on a dead Notification.
    public int MaxAttempts { get; set; } = 3;

    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromMilliseconds(200);
}
