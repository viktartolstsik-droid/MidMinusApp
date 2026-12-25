using Microsoft.AspNetCore.SignalR;

namespace Notification;

public sealed class ReadingsHub(ILogger<ReadingsHub> logger) : Hub
{
    public override Task OnConnectedAsync()
    {
        logger.LogInformation("SignalR client connected {ConnectionId}", Context.ConnectionId);
        return base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        if (exception is null)
        {
            logger.LogInformation("SignalR client disconnected {ConnectionId}", Context.ConnectionId);
        }
        else
        {
            logger.LogWarning(exception, "SignalR client disconnected {ConnectionId}", Context.ConnectionId);
        }

        return base.OnDisconnectedAsync(exception);
    }
}
