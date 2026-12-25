using System.Text.Json;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace Ingestor;

public sealed class WeakAppClient(HttpClient http, CircuitBreakerStateProvider circuit)
{
    public const string MetersPath = "meters";

    public async Task<PollResult> GetMetersAsync(CancellationToken cancellationToken)
    {
        WeakAppCallContext.Begin();

        HttpResponseMessage response;
        try
        {
            response = await http.GetAsync(MetersPath, cancellationToken);
        }
        catch (BrokenCircuitException)
        {
            return Complete(PollResult.Failed(PollOutcome.CircuitOpen));
        }
        catch (TimeoutRejectedException)
        {
            return Complete(PollResult.Failed(PollOutcome.Timeout));
        }
        catch (HttpRequestException)
        {
            return Complete(PollResult.Failed(PollOutcome.Unreachable));
        }

        using (response)
        {
            var status = (int)response.StatusCode;
            if (status == 200)
            {
                return Complete(await ReadMetersAsync(response.Content, cancellationToken));
            }

            var outcome = status switch
            {
                401 => PollOutcome.Unauthorized,
                429 => PollOutcome.RateLimited,
                >= 500 => PollOutcome.ServerError,
                _ => PollOutcome.UnexpectedStatus,
            };
            return Complete(PollResult.Failed(outcome, status));
        }
    }

    // WeakApp sometimes answers 200 with `{"error":"data corrupted"}` glued to an array, so only a well-formed array counts.
    private static async Task<PollResult> ReadMetersAsync(HttpContent content, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = await content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return PollResult.Failed(PollOutcome.MalformedBody, 200);
            }

            var meters = document.RootElement.EnumerateArray().Select(meter => meter.Clone()).ToList();
            return PollResult.Success(meters);
        }
        catch (JsonException)
        {
            return PollResult.Failed(PollOutcome.MalformedBody, 200);
        }
    }

    private PollResult Complete(PollResult result) =>
        result with
        {
            RetryCount = WeakAppCallContext.RetryCount,
            CircuitState = circuit.CircuitState.ToString(),
        };
}
