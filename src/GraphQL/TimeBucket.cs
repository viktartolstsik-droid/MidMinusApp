using HotChocolate;

namespace GraphQL;

public enum TimeBucket
{
    [GraphQLName("HOUR")]
    Hour,

    [GraphQLName("DAY")]
    Day,
}
