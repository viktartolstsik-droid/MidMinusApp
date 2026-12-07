using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Processor.Tests;

public sealed class ReadingNotifierTests
{
    private static readonly DateTimeOffset IngestedAt = new(2026, 11, 30, 7, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Post_SendsIngestedAtAsRecordedAt()
    {
        var handler = new ScriptedHandler(HttpStatusCode.NoContent);
        var reading = Sample();
        await NotifyAsync(handler, reading, maxAttempts: 3);

        Assert.Equal(1, handler.Calls);
        using var document = JsonDocument.Parse(handler.Body!);
        Assert.Equal(reading.Id, document.RootElement.GetProperty("readingId").GetGuid());
        Assert.Equal(reading.Location, document.RootElement.GetProperty("location").GetString());
        Assert.Equal(reading.Type, document.RootElement.GetProperty("type").GetString());
        Assert.Equal(reading.Value, document.RootElement.GetProperty("value").GetDecimal());
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("unit").ValueKind);
        Assert.Equal(IngestedAt, document.RootElement.GetProperty("recordedAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task ServerError_IsRetriedThenAccepted()
    {
        var handler = new ScriptedHandler(HttpStatusCode.InternalServerError, HttpStatusCode.BadGateway, HttpStatusCode.NoContent);
        await NotifyAsync(handler, Sample(), maxAttempts: 3);

        Assert.Equal(3, handler.Calls);
    }

    [Fact]
    public async Task RejectedBody_IsNotRetried()
    {
        var handler = new ScriptedHandler(HttpStatusCode.BadRequest);
        await NotifyAsync(handler, Sample(), maxAttempts: 3);

        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task StoppedNotification_GivesUpWithoutThrowing()
    {
        var handler = new ScriptedHandler(throwOnEveryCall: true);
        await NotifyAsync(handler, Sample(), maxAttempts: 2);

        Assert.Equal(2, handler.Calls);
    }

    private static async Task NotifyAsync(ScriptedHandler handler, Reading reading, int maxAttempts)
    {
        using var http = new HttpClient(handler, disposeHandler: false) { BaseAddress = new Uri("http://notification") };
        var notifier = new ReadingNotifier(
            http,
            Options.Create(new NotificationOptions
            {
                BaseUrl = http.BaseAddress,
                MaxAttempts = maxAttempts,
                RetryDelay = TimeSpan.Zero,
            }),
            NullLogger<ReadingNotifier>.Instance);
        await notifier.NotifyAsync(reading, CancellationToken.None);
    }

    private static Reading Sample() => new()
    {
        Id = Guid.Parse("6f1c1d4a-1b2e-4c3d-9a5b-7e8f90123456"),
        Location = "Kitchen",
        Type = "air_quality.co2",
        Value = 640.5m,
        Unit = null,
        IngestedAt = IngestedAt,
    };

    private sealed class ScriptedHandler : HttpMessageHandler
    {
        private readonly Queue<HttpStatusCode> _statuses;
        private readonly bool _throwOnEveryCall;

        public ScriptedHandler(params HttpStatusCode[] statuses)
        {
            _statuses = new Queue<HttpStatusCode>(statuses);
        }

        public ScriptedHandler(bool throwOnEveryCall)
        {
            _throwOnEveryCall = throwOnEveryCall;
            _statuses = new Queue<HttpStatusCode>();
        }

        public int Calls { get; private set; }

        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            if (request.Content is not null)
            {
                Body = await request.Content.ReadAsStringAsync(cancellationToken);
            }

            if (_throwOnEveryCall)
            {
                throw new HttpRequestException("Notification is stopped.");
            }

            var status = _statuses.Count > 0 ? _statuses.Dequeue() : HttpStatusCode.InternalServerError;
            return new HttpResponseMessage(status);
        }
    }
}
