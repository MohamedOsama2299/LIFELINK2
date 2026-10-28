using LifeLink.Core.Entities;

namespace LifeLink.Core.Interfaces;

/// <summary>
/// Service interface for dispatching real-time SignalR notifications and persisting database alerts.
/// </summary>
public interface INotificationService
{
    /// <summary>
    /// Sends a real-time push notification and stores a database notification for a specific user.
    /// </summary>
    Task<Notification> SendNotificationToUserAsync(int userId, string title, string message, CancellationToken ct = default);

    /// <summary>
    /// Broadcasts an urgent donation request alert via SignalR to online donors nearby and saves notifications.
    /// </summary>
    Task<int> BroadcastUrgentRequestAsync(int donationRequestId, double radiusKm = 25.0, CancellationToken ct = default);
}
