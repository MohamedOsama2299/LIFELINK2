using System.Security.Claims;
using LifeLink.Core.Common;
using LifeLink.Core.Entities;
using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace LifeLink.BLL.Hubs;

/// <summary>
/// Real-time SignalR Hub for live donor GPS tracking during navigation to the hospital.
/// Mapped at /hubs/location.
/// </summary>
[Authorize]
public class LocationHub : Hub
{
    private readonly IUnitOfWork _unitOfWork;

    public LocationHub(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    /// <summary>
    /// Broadcasts real-time coordinates to all subscribers in the tracking group for the given request ID.
    /// </summary>
    /// <param name="requestId">Donation request identifier.</param>
    /// <param name="latitude">Current donor latitude.</param>
    /// <param name="longitude">Current donor longitude.</param>
    public async Task SendLocation(string requestId, double latitude, double longitude)
    {
        var user = Context.User;
        if (user == null || user.Identity?.IsAuthenticated != true)
        {
            throw new HubException("Unauthorized: Authentication required.");
        }

        if (!int.TryParse(requestId, out var reqId))
        {
            throw new HubException("Invalid request ID format.");
        }

        var userIdClaim = user.FindFirst(ClaimTypes.NameIdentifier)?.Value
                       ?? user.FindFirst("sub")?.Value
                       ?? Context.UserIdentifier;

        if (!int.TryParse(userIdClaim, out var currentUserId))
        {
            throw new HubException("Unauthorized: Invalid user identifier.");
        }

        var donation = await _unitOfWork.Repository<BloodDonation>().FirstOrDefaultAsync(d =>
            d.DonationRequestId == reqId &&
            d.UserId == currentUserId &&
            (d.Status == DonationStatuses.Pending ||
             d.Status == DonationStatuses.Scheduled ||
             d.Status == DonationStatuses.InTransit ||
             d.Status == DonationStatuses.Active));

        if (donation == null && !user.IsInRole(AppRoles.Admin))
        {
            throw new HubException("Unauthorized: Only the assigned donor may broadcast live location for this request.");
        }

        var groupName = GetGroupName(requestId);
        await Clients.Group(groupName).SendAsync("ReceiveLocation", requestId, latitude, longitude);
    }

    /// <summary>
    /// Subscribes the caller connection to the live tracking group for a donation request.
    /// Validates that the caller is the requester, the assigned donor, or authorized hospital/Admin staff.
    /// </summary>
    /// <param name="requestId">Donation request identifier.</param>
    public async Task JoinTrackingGroup(string requestId)
    {
        var user = Context.User;
        if (user == null || !user.Identity?.IsAuthenticated == true)
        {
            throw new HubException("Unauthorized: Authentication required.");
        }

        if (!int.TryParse(requestId, out var reqId))
        {
            throw new HubException("Invalid request ID format.");
        }

        // Admin users may monitor any tracking group
        if (user.IsInRole(AppRoles.Admin))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, GetGroupName(requestId));
            return;
        }

        var request = await _unitOfWork.Repository<DonationRequest>().GetByIdAsync(reqId);
        if (request == null)
        {
            throw new HubException("Donation request not found.");
        }

        // Hospital staff may only monitor tracking groups for requests assigned to their own hospital
        if (user.IsInRole(AppRoles.Hospital) || user.IsInRole(AppRoles.HospitalAdmin))
        {
            var hospitalIdClaim = user.FindFirst("hospital_id")?.Value
                               ?? user.FindFirst("HospitalId")?.Value;
            if (int.TryParse(hospitalIdClaim, out var callerHospitalId) &&
                request.HospitalId.HasValue &&
                request.HospitalId.Value == callerHospitalId)
            {
                await Groups.AddToGroupAsync(Context.ConnectionId, GetGroupName(requestId));
                return;
            }

            throw new HubException("Unauthorized: You can only monitor requests assigned to your hospital.");
        }

        var userIdClaim = user.FindFirst(ClaimTypes.NameIdentifier)?.Value
                       ?? user.FindFirst("sub")?.Value
                       ?? Context.UserIdentifier;

        if (!int.TryParse(userIdClaim, out var currentUserId))
        {
            throw new HubException("Unauthorized: Invalid user identifier.");
        }

        // Check if caller is the requester
        if (request.UserId == currentUserId)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, GetGroupName(requestId));
            return;
        }

        // Check if caller is the assigned donor for this request
        var donation = await _unitOfWork.Repository<BloodDonation>().FirstOrDefaultAsync(d =>
            d.DonationRequestId == reqId &&
            d.UserId == currentUserId &&
            (d.Status == DonationStatuses.Pending ||
             d.Status == DonationStatuses.Scheduled ||
             d.Status == DonationStatuses.InTransit ||
             d.Status == DonationStatuses.Completed));

        if (donation != null)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, GetGroupName(requestId));
            return;
        }

        throw new HubException("Unauthorized: You do not have permission to join the tracking group for this donation request.");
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
