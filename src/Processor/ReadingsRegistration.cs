using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Processor;

public static class ReadingsRegistration
{
    public static IServiceCollection AddReadingsDatabase(this IServiceCollection services)
    {
        services.AddDbContextFactory<ReadingsDbContext>((provider, options) =>
        {
            var postgres = provider.GetRequiredService<IOptions<PostgresOptions>>().Value;
            options.UseNpgsql(postgres.ConnectionString);
        });
        services.AddSingleton<ReadingStore>();
        services.AddHostedService<ReadingsMigrator>();
        services.AddHealthChecks().AddCheck<PostgresHealthCheck>("postgres", tags: [RabbitMqRegistration.ReadyTag]);
        return services;
    }
}
