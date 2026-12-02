using HotChocolate;
using HotChocolate.Types;

namespace GraphQL;

public sealed class Reading
{
    [GraphQLType(typeof(IdType))]
    public Guid Id { get; set; }

    public string SourceId { get; set; } = string.Empty;

    public string Location { get; set; } = string.Empty;

    public string Type { get; set; } = string.Empty;

    [GraphQLType(typeof(FloatType))]
    public decimal Value { get; set; }

    public string? Unit { get; set; }

    public DateTimeOffset IngestedAt { get; set; }

    [GraphQLIgnore]
    public DateTimeOffset CreatedAt { get; set; }
}
