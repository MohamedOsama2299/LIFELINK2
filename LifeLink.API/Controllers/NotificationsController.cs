using LifeLink.API.Extensions;
using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;
using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LifeLink.API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class NotificationsController(IUnitOfWork unitOfWork) : ControllerBase
{
    private IGenericRepository<Notification> NotificationRepo
        => unitOfWork.Repository<Notification>();

    /// <summary>
    /// Returns all notifications for the currently authenticated user,
    /// ordered by most-recent first.
    /// </summary>
    /// <response code="200">List of notifications (may be empty).</response>
    /// <response code="401">JWT token missing or invalid.</response>
    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<NotificationResponseDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IEnumerable<NotificationResponseDto>>> GetMyNotifications(
        CancellationToken ct)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        var notifications = await NotificationRepo.FindAsync(
            n => n.UserId == currentUserId.Value,
            ct);

        var result = notifications
            .OrderByDescending(n => n.CreatedAt)
            .Select(MapToDto);

        return Ok(result);
    }

    /// <summary>
    /// Marks a specific notification as read (<c>IsRead = true</c>).
    /// Only the owning user may mark their own notifications.
    /// </summary>
    /// <param name="id">Notification ID.</param>
    /// <response code="204">Notification successfully marked as read.</response>
    /// <response code="401">JWT token missing or invalid.</response>
    /// <response code="404">Notification not found or does not belong to the current user.</response>
    [HttpPut("{id:int}/read")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> MarkAsRead(int id, CancellationToken ct)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        // FindAsync with ownership check in one query — avoids a separate round-trip
        var notification = await NotificationRepo.FirstOrDefaultAsync(
            n => n.Id == id && n.UserId == currentUserId.Value,
            ct);

        // Return 404 regardless of whether the notification exists but belongs to
        // another user — prevents enumeration of other users' notification IDs.
        if (notification is null)
        {
            return NotFound(new { message = $"Notification with ID {id} was not found." });
        }

        if (notification.IsRead)
        {
            // Idempotent — already read, return success without a write
            return NoContent();
        }

        notification.IsRead = true;
        NotificationRepo.Update(notification);
        await unitOfWork.CompleteAsync(ct);

        return NoContent();
    }

    /// <summary>
    /// Marks all unread notifications for the currently authenticated user as read.
    /// </summary>
    /// <response code="204">All notifications successfully marked as read.</response>
    /// <response code="401">JWT token missing or invalid.</response>
    [HttpPut("read-all")]
    [HttpPut("mark-all-read")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> MarkAllAsRead(CancellationToken ct)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        var unreadNotifications = await NotificationRepo.FindAsync(
            n => n.UserId == currentUserId.Value && !n.IsRead,
            ct);

        foreach (var notification in unreadNotifications)
        {
            notification.IsRead = true;
            NotificationRepo.Update(notification);
        }

        await unitOfWork.CompleteAsync(ct);

        return NoContent();
    }

    // ── Private mapper ──────────────────────────────────────────────────────────────

    private static NotificationResponseDto MapToDto(Notification n) =>
        new(n.Id, n.Title, n.Message, n.IsRead, n.CreatedAt);
}
