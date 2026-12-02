using HotChocolate.Execution.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GraphQL;

public static class ReadingsRegistration
{
    public const string ReadyTag = "ready";

    public const int MaxPageSize = 100;

    public const int DefaultPageSize = 20;

    public static readonly TimeSpan ExecutionTimeout = TimeSpan.FromSeconds(30);

    public const int MaxExecutionDepth = 10;

    public static IServiceCollection AddReadingsDatabase(this IServiceCollection services)
    {
        services.AddPooledDbContextFactory<ReadingsDbContext>((provider, options) =>
        {
            var postgres = provider.GetRequiredService<IOptions<PostgresOptions>>().Value;
            options.UseNpgsql(postgres.ConnectionString);
        });
        services.AddHealthChecks().AddCheck<PostgresHealthCheck>("postgres", tags: [ReadyTag]);
        return services;
    }

    public static IRequestExecutorBuilder AddReadingsSchema(this IServiceCollection services)
    {
        return services
            .AddGraphQLServer()
            .RegisterDbContextFactory<ReadingsDbContext>()
            .AddQueryType<ReadingsQuery>()
            .AddProjections()
            .AddFiltering()
            .AddSorting()
            .ModifyPagingOptions(options =>
            {
                options.MaxPageSize = MaxPageSize;
                options.DefaultPageSize = DefaultPageSize;
                options.IncludeTotalCount = true;
            })
            .ModifyRequestOptions(options => options.ExecutionTimeout = ExecutionTimeout)
            .AddMaxExecutionDepthRule(MaxExecutionDepth, skipIntrospectionFields: true);
    }
}
