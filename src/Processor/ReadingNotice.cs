namespace Processor;

public sealed record ReadingNotice(
    Guid Id,
    string Location,
    string Type,
    decimal Value,
    string? Unit,
    DateTimeOffset IngestedAt);
