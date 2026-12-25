using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Logging;
using Notification;

namespace Notification.Tests;

public sealed class ReadingBroadcastTests : IAsyncLifetime
{
    private readonly WebApplicationFactory<Program> factory = new();
    private HubConnection? connection;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (connection is not null)
        {
            await connection.DisposeAsync();
        }

        await factory.DisposeAsync();
    }

    [Fact]
    public async Task Post_DeliversTheSameReadingToAConnectedClient()
    {
        var readingId = Guid.Parse("6f1c1d4a-1b2e-4c3d-9a5b-7e8f90123456");
        var recordedAt = DateTimeOffset.Parse("2026-12-04T07:15:00Z");
        var received = new TaskCompletionSource<ReadingPersistedNotification>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        await ConnectAsync(message => received.TrySetResult(message));

        var response = await factory.CreateClient().PostAsJsonAsync("/internal/readings", new
        {
            readingId,
            location = "kitchen",
            type = "motion",
            value = 0,
            unit = "",
            recordedAt,
        });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var message = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(readingId, message.ReadingId);
        Assert.Equal("kitchen", message.Location);
        Assert.Equal("motion", message.Type);
        Assert.Equal(0m, message.Value);
        Assert.Equal("", message.Unit);
        Assert.Equal(recordedAt, message.RecordedAt);
    }

    [Fact]
    public async Task Post_LogsTheBroadcastReadingId()
    {
        var readingId = Guid.Parse("6f1c1d4a-1b2e-4c3d-9a5b-7e8f90123456");
        var logs = new CollectingLoggerProvider();
        await using var loggedFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureLogging(logging => logging.AddProvider(logs));
        });

        var response = await loggedFactory.CreateClient().PostAsJsonAsync("/internal/readings", new
        {
            readingId,
            location = "kitchen",
            type = "motion",
            value = 0,
            unit = "",
            recordedAt = DateTimeOffset.Parse("2026-12-04T07:15:00Z"),
        });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Contains(logs.Snapshot(), line => line.Contains($"Broadcast readingId {readingId}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Post_WithoutValue_DoesNotNotify()
    {
        var received = false;
        await ConnectAsync(_ => received = true);

        var response = await factory.CreateClient().PostAsJsonAsync("/internal/readings", new
        {
            readingId = Guid.Parse("6f1c1d4a-1b2e-4c3d-9a5b-7e8f90123456"),
            location = "kitchen",
            type = "motion",
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await Task.Delay(TimeSpan.FromMilliseconds(200));
        Assert.False(received);
    }

    [Fact]
    public async Task Health_ReturnsOk()
    {
        var response = await factory.CreateClient().GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Negotiate_AllowsOnlyTheFrontendOrigin()
    {
        var client = factory.CreateClient();

        var allowed = await NegotiateAsync(client, "http://localhost:3000");
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Equal("http://localhost:3000", allowed.Headers.GetValues("Access-Control-Allow-Origin").Single());

        var denied = await NegotiateAsync(client, "http://localhost:9999");
        Assert.False(denied.Headers.Contains("Access-Control-Allow-Origin"));
    }

    private async Task ConnectAsync(Action<ReadingPersistedNotification> onReading)
    {
        connection = new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, "/hubs/readings"), options =>
            {
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.WebSocketFactory = (context, cancellationToken) =>
                    new ValueTask<WebSocket>(ConnectWebSocketAsync(context.Uri, cancellationToken));
            })
            .Build();
        connection.On("ReadingUpdated", onReading);
        await connection.StartAsync();
    }

    private Task<WebSocket> ConnectWebSocketAsync(Uri uri, CancellationToken cancellationToken)
    {
        var webSocketUri = new UriBuilder(uri) { Scheme = "ws" }.Uri;
        return factory.Server.CreateWebSocketClient().ConnectAsync(webSocketUri, cancellationToken);
    }

    private static async Task<HttpResponseMessage> NegotiateAsync(HttpClient client, string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/hubs/readings/negotiate?negotiateVersion=1");
        request.Headers.TryAddWithoutValidation("Origin", origin);
        return await client.SendAsync(request);
    }

    private sealed class CollectingLoggerProvider : ILoggerProvider
    {
        private readonly object _gate = new();

        private readonly List<string> _messages = [];

        public ILogger CreateLogger(string categoryName) => new CollectingLogger(this);

        public string[] Snapshot()
        {
            lock (_gate)
            {
                return [.. _messages];
            }
        }

        public void Dispose()
        {
        }

        private void Add(string message)
        {
            lock (_gate)
            {
                _messages.Add(message);
            }
        }

        private sealed class CollectingLogger(CollectingLoggerProvider provider) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                provider.Add(formatter(state, exception));
            }
        }
    }
}
