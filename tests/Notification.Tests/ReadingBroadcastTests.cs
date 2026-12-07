using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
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
}
