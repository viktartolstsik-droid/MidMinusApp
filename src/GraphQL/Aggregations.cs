using HotChocolate.Types;

namespace GraphQL;

public sealed class TimeAggregation
{
    public DateTimeOffset BucketStart { get; set; }

    public string Location { get; set; } = string.Empty;

    public string Type { get; set; } = string.Empty;

    [GraphQLType(typeof(FloatType))]
    public decimal? Avg { get; set; }

    [GraphQLType(typeof(FloatType))]
    public decimal? Min { get; set; }

    [GraphQLType(typeof(FloatType))]
    public decimal? Max { get; set; }

    public int Count { get; set; }
}

public sealed class LocationAggregation
{
    public string Location { get; set; } = string.Empty;

    [GraphQLType(typeof(FloatType))]
    public decimal? Avg { get; set; }

    [GraphQLType(typeof(FloatType))]
    public decimal? Min { get; set; }

    [GraphQLType(typeof(FloatType))]
    public decimal? Max { get; set; }

    public int Count { get; set; }

    [GraphQLType(typeof(FloatType))]
    public decimal? LatestValue { get; set; }

    public DateTimeOffset? LatestAt { get; set; }
}

public sealed class TypeAggregation
{
    public string Type { get; set; } = string.Empty;

    [GraphQLType(typeof(FloatType))]
    public decimal? Avg { get; set; }

    [GraphQLType(typeof(FloatType))]
    public decimal? Min { get; set; }

    [GraphQLType(typeof(FloatType))]
    public decimal? Max { get; set; }

    public int Count { get; set; }

    [GraphQLType(typeof(FloatType))]
    public decimal? LatestValue { get; set; }

    public DateTimeOffset? LatestAt { get; set; }
}
