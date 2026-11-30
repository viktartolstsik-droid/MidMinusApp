namespace Processor;

public sealed class Reading
{
    public Guid Id { get; set; }

    public string SourceId { get; set; } = string.Empty;

    public string Location { get; set; } = string.Empty;

    public string Type { get; set; } = string.Empty;

    public decimal Value { get; set; }

    public string? Unit { get; set; }

    public DateTimeOffset IngestedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
