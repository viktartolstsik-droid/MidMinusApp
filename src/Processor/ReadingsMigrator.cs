using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Processor;

// A database outage must not take down liveness: /health stays green while this keeps retrying.
public sealed class ReadingsMigrator(
    IDbContextFactory<ReadingsDbContext> contexts,
    IOptions<PostgresOptions> options,
    ILogger<ReadingsMigrator> logger) : BackgroundService
{
    private readonly PostgresOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var db = await contexts.CreateDbContextAsync(stoppingToken);
                await db.Database.MigrateAsync(stoppingToken);
                logger.LogInformation("Readings schema is up to date");
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Postgres migration failed; trying again");
                try
                {
                    await Task.Delay(_options.ConnectTimeout, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
            }
        }
    }
}
