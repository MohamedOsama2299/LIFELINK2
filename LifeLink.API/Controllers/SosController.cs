using LifeLink.API.Extensions;
using LifeLink.Core.DTOs;
using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LifeLink.API.Controllers;

/// <summary>
/// Emergency SOS alert endpoints for triggering, monitoring, and cancelling live SOS alerts.
/// </summary>
[Authorize]
[ApiController]
[Route("api/sos")]
public class SosController(ISosService sosService) : ControllerBase
{
    /// <summary>
    /// Triggers an emergency SOS alert with GPS coordinates and notifies nearby hospitals and eligible donors.
    /// </summary>
    [HttpPost("trigger")]
    [ProducesResponseType(typeof(SosAlertResponseDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<SosAlertResponseDto>> Trigger(
        [FromBody] TriggerSosDto dto,
        CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var userId = User.GetUserId();
        if (!userId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        var result = await sosService.TriggerSosAsync(userId.Value, dto, ct);
        return CreatedAtAction(nameof(GetStatus), new { id = result.Id }, result);
    }

    /// <summary>
    /// Retrieves live status and nearby responding hospitals for an SOS alert.
    /// </summary>
    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(SosAlertResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SosAlertResponseDto>> GetStatus(int id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (!userId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        var isPrivileged = User.IsAdmin() || User.IsHospitalStaff();
        return Ok(await sosService.GetSosStatusAsync(id, userId.Value, isPrivileged, ct));
    }

    /// <summary>
    /// Cancels an active SOS alert.
    /// </summary>
    [HttpPost("{id:int}/cancel")]
    [ProducesResponseType(typeof(SosAlertResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<SosAlertResponseDto>> Cancel(int id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (!userId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        return Ok(await sosService.CancelSosAsync(id, userId.Value, User.IsAdmin(), ct));
    }
}
