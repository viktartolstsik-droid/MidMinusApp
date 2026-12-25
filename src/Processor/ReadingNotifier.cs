using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Processor;

public sealed class ReadingNotifier(HttpClient http, IOptions<NotificationOptions> options, ILogger<ReadingNotifier> logger)
    : IReadingNotifier
{
    private readonly NotificationOptions _options = options.Value;

    public async Task NotifyAsync(ReadingNotice notice, CancellationToken cancellationToken)
    {
        var body = new PersistedReading(
            notice.Id,
            notice.Location,
            notice.Type,
            notice.Value,
            notice.Unit,
            notice.IngestedAt);

        Exception? lastError = null;
        for (var attempt = 1; attempt <= _options.MaxAttempts; attempt++)
        {
            try
            {
                using var response = await http.PostAsJsonAsync("/internal/readings", body, JsonSerializerOptions.Web, cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    logger.LogInformation("Notified readingId {ReadingId}", notice.Id);
                    return;
                }

                if ((int)response.StatusCode < 500)
                {
                    logger.LogWarning(
                        "Notification rejected readingId {ReadingId} with status {StatusCode}",
                        notice.Id,
                        (int)response.StatusCode);
                    return;
                }

                lastError = null;
                logger.LogWarning(
                    "Notification returned {StatusCode} for readingId {ReadingId} on attempt {Attempt}",
                    (int)response.StatusCode,
                    notice.Id,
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
                    "Notification call failed for readingId {ReadingId} on attempt {Attempt}",
                    notice.Id,
                    attempt);
            }

            if (attempt < _options.MaxAttempts)
            {
                await Task.Delay(_options.RetryDelay, cancellationToken);
            }
        }

        logger.LogWarning(
            lastError,
            "Gave up notifying readingId {ReadingId} after {Attempts} attempts",
            notice.Id,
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
