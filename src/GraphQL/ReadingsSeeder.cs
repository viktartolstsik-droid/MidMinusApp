using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GraphQL;

// A missing Readings table must not take down liveness: /health stays green while this keeps retrying.
// A row already stored for the same source and time is left as it is.
internal sealed class ReadingsSeeder(
    IDbContextFactory<ReadingsDbContext> contexts,
    IOptions<SeedOptions> seed,
    IOptions<PostgresOptions> postgres,
    ILogger<ReadingsSeeder> logger) : BackgroundService
{
    private readonly PostgresOptions _postgres = postgres.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!seed.Value.Enabled)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var db = await contexts.CreateDbContextAsync(stoppingToken);
                var inserted = await ReadingsSeed.InsertMissingAsync(db, stoppingToken);
                logger.LogInformation("Demo readings are in place; inserted {Inserted}", inserted);
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ReadingsSeed.ShouldRetry(ex))
            {
                logger.LogWarning(ex, "Demo readings seed will try again");
                try
                {
                    await Task.Delay(_postgres.ConnectTimeout, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Demo readings seed stopped");
                return;
            }
        }
    }
}
