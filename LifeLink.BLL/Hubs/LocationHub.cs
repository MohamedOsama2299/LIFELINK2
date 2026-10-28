using Microsoft.AspNetCore.SignalR;

namespace LifeLink.BLL.Hubs;

/// <summary>
/// Real-time SignalR Hub for live donor GPS tracking during navigation to the hospital.
/// Mapped at /hubs/location.
/// </summary>
public class LocationHub : Hub
{
    /// <summary>
    /// Broadcasts real-time coordinates to all subscribers in the tracking group for the given request ID.
    /// </summary>
    /// <param name="requestId">Donation request identifier.</param>
    /// <param name="latitude">Current donor latitude.</param>
    /// <param name="longitude">Current donor longitude.</param>
    public async Task SendLocation(string requestId, double latitude, double longitude)
    {
        var groupName = GetGroupName(requestId);
        await Clients.Group(groupName).SendAsync("ReceiveLocation", requestId, latitude, longitude);
    }

    /// <summary>
    /// Subscribes the caller connection to the live tracking group for a donation request.
    /// </summary>
    /// <param name="requestId">Donation request identifier.</param>
    public async Task JoinTrackingGroup(string requestId)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, GetGroupName(requestId));
    }

    /// <summary>
    /// Unsubscribes the caller connection from the tracking group for a donation request.
    /// </summary>
    /// <param name="requestId">Donation request identifier.</param>
    public async Task LeaveTrackingGroup(string requestId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, GetGroupName(requestId));
    }

    /// <summary>
    /// Generates a standardized group name for a donation request tracking session.
    /// </summary>
    private static string GetGroupName(string requestId) => $"request_{requestId}";
}

