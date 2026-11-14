using Microsoft.AspNetCore.Authorization;

namespace LifeLink.API.Hubs;

/// <summary>
/// Alias forwarding to LifeLink.BLL.Hubs.NotificationHub.
/// </summary>
[Authorize]
public class NotificationHub : LifeLink.BLL.Hubs.NotificationHub
{
}
