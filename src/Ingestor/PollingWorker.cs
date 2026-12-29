using System.Diagnostics;
using Microsoft.Extensions.Options;

namespace Ingestor;

public sealed class PollingWorker(
    IServiceScopeFactory scopeFactory,
    IReadingPublisher publisher,
    IOptions<PollingOptions> pollingOptions,
    IOptions<WeakAppOptions> weakAppOptions,
    ILogger<PollingWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = pollingOptions.Value.Interval;
        var weakApp = weakAppOptions.Value;

        logger.LogInformation(
            "Polling {BaseUrl} every {Interval} with timeout {Timeout}",
            weakApp.BaseUrl, interval, weakApp.Timeout);

        using var timer = new PeriodicTimer(interval);
        var cycle = 0L;

        do
        {
            cycle++;
            await PollOnceAsync(cycle, stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    internal async Task PollOnceAsync(long cycle, CancellationToken stoppingToken)
    {
        using var activity = Tracing.Source.StartActivity("poll weakapp");
        activity?.SetTag("poll.cycle", cycle);

        try
        {
            // Typed HttpClient is resolved per cycle so the factory can rotate its handler.
            using var scope = scopeFactory.CreateScope();
            var client = scope.ServiceProvider.GetRequiredService<WeakAppClient>();

            var result = await client.GetMetersAsync(stoppingToken);
            activity?.SetTag("poll.outcome", result.Outcome.ToString());
            activity?.SetTag("poll.retries", result.RetryCount);
            activity?.SetTag("poll.circuit", result.CircuitState);

            if (!result.IsSuccess)
            {
                activity?.SetStatus(ActivityStatusCode.Error, result.Outcome.ToString());
                logger.LogWarning(
                    "Poll cycle {Cycle} failed: {Outcome}, HTTP status {StatusCode}, retries {RetryCount}, circuit {CircuitState}",
                    cycle, result.Outcome, result.StatusCode, result.RetryCount, result.CircuitState);
                return;
            }

            var mapped = ReadingMapper.Map(result.Meters, DateTimeOffset.UtcNow);
            activity?.SetTag("poll.messages", mapped.Messages.Count);

            if (mapped.Messages.Count > 0)
            {
                try
                {
                    await publisher.PublishAsync(mapped.Messages, stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    activity?.SetStatus(ActivityStatusCode.Error, "Publishing failed");
                    logger.LogError(
                        ex,
                        "Poll cycle {Cycle}: publishing {MessageCount} messages failed, HTTP status {StatusCode}, retries {RetryCount}, circuit {CircuitState}, next cycle retries",
                        cycle, mapped.Messages.Count, result.StatusCode, result.RetryCount, result.CircuitState);
                    return;
                }

                foreach (var message in mapped.Messages)
                {
                    using (logger.BeginScope(new Dictionary<string, object>
                    {
                        ["MessageId"] = message.MessageId,
                        ["SourceId"] = message.SourceId,
                    }))
                    {
                        logger.LogInformation(
                            "Published reading messageId {MessageId} sourceId {SourceId}",
                            message.MessageId,
                            message.SourceId);
                    }
                }
            }

            logger.LogInformation(
                "Poll cycle {Cycle}: HTTP status {StatusCode}, retries {RetryCount}, circuit {CircuitState}, received {MeterCount} meters, skipped {SkippedCount}, published {PublishedCount} messages",
                cycle, result.StatusCode, result.RetryCount, result.CircuitState, result.Meters.Count, mapped.SkippedMeters, mapped.Messages.Count);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.GetType().Name);
            logger.LogError(ex, "Poll cycle {Cycle} failed unexpectedly", cycle);
        }
    }
}
