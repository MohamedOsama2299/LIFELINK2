using System.Security.Claims;
using LifeLink.Core.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace LifeLink.BLL.Hubs;

/// <summary>
/// Real-time SignalR Hub for dispatching instant push notifications and emergency donor alerts.
/// Mapped to /hubs/notifications.
/// </summary>
[Authorize]
public class NotificationHub : Hub
{
    /// <summary>
    /// Joins a specific notification broadcast group (e.g. "blood-type-O+", "urgent-requests", "hospital_{id}", "admins").
    /// Restricts access to sensitive administrative and hospital groups based on caller claims.
    /// </summary>
    public async Task JoinGroup(string groupName)
    {
        var user = Context.User;
        if (user == null || !user.Identity?.IsAuthenticated == true)
        {
            throw new HubException("Unauthorized: Authentication required.");
        }

        if (string.IsNullOrWhiteSpace(groupName))
        {
            throw new HubException("Invalid group name.");
        }

        var normalizedGroupName = groupName.Trim().ToLowerInvariant();

        // 1. Restrict Admin groups
        if (normalizedGroupName.StartsWith("admin") || normalizedGroupName.Contains("admins"))
        {
            if (!user.IsInRole(AppRoles.Admin))
            {
                throw new HubException($"Unauthorized: Admin privileges required to join '{groupName}'.");
            }
        }

        // 2. Restrict user_* personal notification groups
        if (normalizedGroupName.StartsWith("user_"))
        {
            var expectedUserGroup = $"user_{Context.UserIdentifier}";
            if (!user.IsInRole(AppRoles.Admin) &&
                !string.Equals(groupName.Trim(), expectedUserGroup, StringComparison.OrdinalIgnoreCase))
            {
                throw new HubException("Unauthorized: You cannot join another user's notification group.");
            }
        }

        // 3. Restrict Hospital groups (e.g., "hospital_12", "hospitals")
        if (normalizedGroupName.StartsWith("hospital"))
        {
            var isHospitalUser = user.IsInRole(AppRoles.Hospital) || user.IsInRole(AppRoles.HospitalAdmin);
            var isAdmin = user.IsInRole(AppRoles.Admin);

            if (!isHospitalUser && !isAdmin)
            {
                throw new HubException($"Unauthorized: Hospital or Admin role required to join '{groupName}'.");
            }

            // If group is formatted as "hospital_{id}", verify hospital identity unless Admin
            if (!isAdmin && normalizedGroupName.StartsWith("hospital_"))
            {
                var parts = groupName.Trim().Split('_');
                if (parts.Length != 2 || !int.TryParse(parts[1], out var targetHospitalId))
                {
                    throw new HubException("Invalid hospital group format.");
                }

                var userHospitalIdStr = user.FindFirst("hospital_id")?.Value
                                     ?? user.FindFirst("HospitalId")?.Value;

                if (!int.TryParse(userHospitalIdStr, out var callerHospitalId) || callerHospitalId != targetHospitalId)
                {
                    throw new HubException("Unauthorized: You cannot join a group for a different hospital.");
                }
            }
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, groupName);
    }

    /// <summary>
    /// Leaves a specific notification group.
    /// </summary>
    public async Task LeaveGroup(string groupName)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, groupName);
    }

    public override async Task OnConnectedAsync()
    {
        var userId = Context.UserIdentifier;
        if (!string.IsNullOrEmpty(userId))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, $"user_{userId}");
        }

        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var userId = Context.UserIdentifier;
        if (!string.IsNullOrEmpty(userId))
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"user_{userId}");
        }

        await base.OnDisconnectedAsync(exception);
    }
}
