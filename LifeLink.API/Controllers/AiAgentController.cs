using LifeLink.API.Extensions;
using LifeLink.Core.Common;
using LifeLink.Core.DTOs;
using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LifeLink.API.Controllers;

/// <summary>
/// AI Agent integration endpoints for hospital discovery, appointment booking, and emergency inventory checks.
/// </summary>
[Authorize]
[ApiController]
[Route("api/ai-agent")]
public class AiAgentController(IAiAgentService aiAgentService) : ControllerBase
{
    // ─────────────────────────────────────────────────────────────────────────
    //  GET /api/ai-agent/hospitals
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Identifies the nearest hospitals that hold the requested blood type,
    /// ordered by proximity, together with available appointment slots.
    /// </summary>
    /// <param name="latitude">Caller's GPS latitude (-90 to 90).</param>
    /// <param name="longitude">Caller's GPS longitude (-180 to 180).</param>
    /// <param name="bloodType">Required blood type (e.g. "A+", "O-", "AB+").</param>
    /// <param name="ct">Cancellation token.</param>
    [Authorize(Roles = AppRoles.HospitalStaffOrAdmin)]
    [HttpGet("hospitals")]
    [ProducesResponseType(typeof(IReadOnlyList<NearestHospitalResultDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<IReadOnlyList<NearestHospitalResultDto>>> GetNearestHospitals(
        [FromQuery] double latitude,
        [FromQuery] double longitude,
        [FromQuery] string bloodType,
        CancellationToken ct)
    {
        if (latitude < -90 || latitude > 90)
            return BadRequest(new { message = "Latitude must be between -90 and 90." });

        if (longitude < -180 || longitude > 180)
            return BadRequest(new { message = "Longitude must be between -180 and 180." });

        if (!BloodTypes.IsValid(bloodType))
            return BadRequest(new { message = $"Invalid blood type '{bloodType}'. Accepted values: {string.Join(", ", BloodTypes.All)}." });

        var query   = new NearestHospitalQueryDto(latitude, longitude, BloodTypes.Normalize(bloodType));
        var results = await aiAgentService.GetNearestHospitalsAsync(query, ct);
        return Ok(results);
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  POST /api/ai-agent/book-appointment
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Commits a specific appointment slot inside a database transaction
    /// to prevent double booking under concurrent requests.
    /// Returns 409 Conflict if the slot was taken by a concurrent request.
    /// </summary>
    /// <param name="dto">Booking payload (hospitalId, slotId, donorName, donorPhone).</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpPost("book-appointment")]
    [ProducesResponseType(typeof(BookAppointmentResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<BookAppointmentResultDto>> BookAppointment(
        [FromBody] BookAppointmentDto dto,
        CancellationToken ct)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        var result = await aiAgentService.BookAppointmentAsync(dto, User.GetUserId(), ct);
        return Ok(result);
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  POST /api/ai-agent/emergency-inventory
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Checks active BloodInventory stock levels for hospitals near the caller's location
    /// that can supply the requested blood type and volume for immediate dispatch.
    /// </summary>
    /// <param name="dto">Query payload (latitude, longitude, bloodType, requestedBags).</param>
    /// <param name="ct">Cancellation token.</param>
    [Authorize(Roles = AppRoles.HospitalStaffOrAdmin)]
    [HttpPost("emergency-inventory")]
    [ProducesResponseType(typeof(EmergencyInventoryResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<EmergencyInventoryResultDto>> CheckEmergencyInventory(
        [FromBody] EmergencyInventoryQueryDto dto,
        CancellationToken ct)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        if (!BloodTypes.IsValid(dto.BloodType))
            return BadRequest(new { message = $"Invalid blood type '{dto.BloodType}'. Accepted values: {string.Join(", ", BloodTypes.All)}." });

        var normalizedDto = dto with { BloodType = BloodTypes.Normalize(dto.BloodType) };
        var result = await aiAgentService.CheckEmergencyInventoryAsync(normalizedDto, ct);
        return Ok(result);
    }
}
