using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Processor;

public sealed class ReadingNotifier(HttpClient http, IOptions<NotificationOptions> options, ILogger<ReadingNotifier> logger)
    : IReadingNotifier
{
    private readonly NotificationOptions _options = options.Value;

    public async Task NotifyAsync(Reading reading, CancellationToken cancellationToken)
    {
        var body = new PersistedReading(
            reading.Id,
            reading.Location,
            reading.Type,
            reading.Value,
            reading.Unit,
            reading.IngestedAt);

        Exception? lastError = null;
        for (var attempt = 1; attempt <= _options.MaxAttempts; attempt++)
        {
            try
            {
                using var response = await http.PostAsJsonAsync("/internal/readings", body, JsonSerializerOptions.Web, cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    return;
                }

                if ((int)response.StatusCode < 500)
                {
                    logger.LogWarning(
                        "Notification rejected reading {ReadingId} with status {StatusCode}",
                        reading.Id,
                        (int)response.StatusCode);
                    return;
                }

                lastError = null;
                logger.LogWarning(
                    "Notification returned {StatusCode} for reading {ReadingId} on attempt {Attempt}",
                    (int)response.StatusCode,
                    reading.Id,
                    attempt);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex;
                logger.LogWarning(
                    ex,
                    "Notification call failed for reading {ReadingId} on attempt {Attempt}",
                    reading.Id,
                    attempt);
            }

            if (attempt < _options.MaxAttempts)
            {
                await Task.Delay(_options.RetryDelay, cancellationToken);
            }
        }

        logger.LogWarning(
            lastError,
            "Gave up notifying reading {ReadingId} after {Attempts} attempts",
            reading.Id,
            _options.MaxAttempts);
    }

    private sealed record PersistedReading(
        Guid ReadingId,
        string Location,
        string Type,
        decimal Value,
        string? Unit,
        DateTimeOffset RecordedAt);
}
