using Contracts;

namespace Processor;

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMQ";

    public string Host { get; set; } = "localhost";

    public int Port { get; set; } = 5672;

    public string UserName { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public string Queue { get; set; } = RawReadingTransport.QueueName;

    // Bounds both /ready's view of a reconnect and the pause before the next connection attempt.
    public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(5);

    // A quorum queue returns a message immediately. Without this pause a database outage spends the delivery limit in one burst.
    public TimeSpan RequeueDelay { get; set; } = TimeSpan.FromSeconds(2);
}
