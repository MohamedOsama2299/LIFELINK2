using LifeLink.API.Extensions;
using LifeLink.Core.Common;
using LifeLink.Core.DTOs;
using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LifeLink.API.Controllers;

/// <summary>
/// Global Admin Portal APIs for SuperAdmin and Admin roles.
/// </summary>
[Authorize(Roles = AppRoles.AdminPortal)]
[ApiController]
[Route("api/admin")]
public class AdminPortalController(IAdminPortalService adminPortalService) : ControllerBase
{
    // ─────────────────────────────────────────────────────────────────────────
    //  1. Hospitals & Hospital Details
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Lists hospitals with optional search, status filter (Approved/Pending/Disabled), and pagination.
    /// </summary>
    [HttpGet("hospitals")]
    [ProducesResponseType(typeof(AdminPagedResultDto<AdminHospitalListItemDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<AdminPagedResultDto<AdminHospitalListItemDto>>> GetHospitals(
        [FromQuery] AdminHospitalQueryDto query,
        CancellationToken ct)
    {
        return Ok(await adminPortalService.GetHospitalsAsync(query, ct));
    }

    /// <summary>
    /// Retrieves full hospital details by ID.
    /// </summary>
    [HttpGet("hospitals/{id:int}")]
    [ProducesResponseType(typeof(AdminHospitalDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AdminHospitalDetailDto>> GetHospitalById(int id, CancellationToken ct)
    {
        return Ok(await adminPortalService.GetHospitalByIdAsync(id, ct));
    }

    /// <summary>
    /// Creates a new hospital from the Admin Portal.
    /// </summary>
    [HttpPost("hospitals")]
    [ProducesResponseType(typeof(AdminHospitalDetailDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<AdminHospitalDetailDto>> CreateHospital(
        [FromBody] AdminCreateHospitalDto dto,
        CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var created = await adminPortalService.CreateHospitalAsync(dto, ct);
        return CreatedAtAction(nameof(GetHospitalById), new { id = created.Id }, created);
    }

    /// <summary>
    /// Updates an existing hospital's metadata and capacity.
    /// </summary>
    [HttpPut("hospitals/{id:int}")]
    [ProducesResponseType(typeof(AdminHospitalDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AdminHospitalDetailDto>> UpdateHospital(
        int id,
        [FromBody] AdminUpdateHospitalDto dto,
        CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        return Ok(await adminPortalService.UpdateHospitalAsync(id, dto, ct));
    }

    /// <summary>
    /// Approves a pending or disabled hospital. Returns 409 if already approved.
    /// </summary>
    [HttpPatch("hospitals/{id:int}/approve")]
    [ProducesResponseType(typeof(AdminHospitalDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AdminHospitalDetailDto>> ApproveHospital(int id, CancellationToken ct)
    {
        return Ok(await adminPortalService.ApproveHospitalAsync(id, ct));
    }

    /// <summary>
    /// Disables an active or pending hospital. Returns 409 if already disabled.
    /// </summary>
    [HttpPatch("hospitals/{id:int}/disable")]
    [ProducesResponseType(typeof(AdminHospitalDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AdminHospitalDetailDto>> DisableHospital(int id, CancellationToken ct)
    {
        return Ok(await adminPortalService.DisableHospitalAsync(id, ct));
    }

    /// <summary>
    /// Soft-deletes a hospital if no blocking linked records exist; returns 409 otherwise.
    /// </summary>
    [HttpDelete("hospitals/{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteHospital(int id, CancellationToken ct)
    {
        await adminPortalService.DeleteHospitalAsync(id, ct);
        return NoContent();
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  2. Blood Requests
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Lists blood requests across all hospitals with filtering, sorting, and pagination.
    /// </summary>
    [HttpGet("blood-requests")]
    [ProducesResponseType(typeof(AdminPagedResultDto<AdminBloodRequestItemDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<AdminPagedResultDto<AdminBloodRequestItemDto>>> GetBloodRequests(
        [FromQuery] AdminBloodRequestQueryDto query,
        CancellationToken ct)
    {
        return Ok(await adminPortalService.GetBloodRequestsAsync(query, ct));
    }

    /// <summary>
    /// Creates a blood request on behalf of the Admin Portal.
    /// </summary>
    [HttpPost("blood-requests")]
    [ProducesResponseType(typeof(AdminBloodRequestItemDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AdminBloodRequestItemDto>> CreateBloodRequest(
        [FromBody] AdminCreateBloodRequestDto dto,
        CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var adminUserId = User.GetUserId();
        if (!adminUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        var created = await adminPortalService.CreateBloodRequestAsync(adminUserId.Value, dto, ct);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  3. Emergencies
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Lists urgent and critical emergency requests (Active, Responding, Resolved).
    /// </summary>
    [HttpGet("emergencies")]
    [ProducesResponseType(typeof(IReadOnlyList<AdminEmergencyItemDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AdminEmergencyItemDto>>> GetEmergencies(CancellationToken ct)
    {
        return Ok(await adminPortalService.GetEmergenciesAsync(ct));
    }

    /// <summary>
    /// Marks an active/responding emergency request as resolved and broadcasts via SignalR.
    /// </summary>
    [HttpPatch("emergencies/{id:int}/resolve")]
    [ProducesResponseType(typeof(AdminEmergencyItemDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AdminEmergencyItemDto>> ResolveEmergency(int id, CancellationToken ct)
    {
        return Ok(await adminPortalService.ResolveEmergencyAsync(id, ct));
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  4. Donations
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns global donation summary KPIs.
    /// </summary>
    [HttpGet("donations/summary")]
    [ProducesResponseType(typeof(AdminDonationSummaryDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AdminDonationSummaryDto>> GetDonationsSummary(CancellationToken ct)
    {
        return Ok(await adminPortalService.GetDonationsSummaryAsync(ct));
    }

    /// <summary>
    /// Lists donations across all hospitals with filtering, sorting, and pagination.
    /// </summary>
    [HttpGet("donations")]
    [ProducesResponseType(typeof(AdminPagedResultDto<AdminDonationItemDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<AdminPagedResultDto<AdminDonationItemDto>>> GetDonations(
        [FromQuery] AdminDonationQueryDto query,
        CancellationToken ct)
    {
        return Ok(await adminPortalService.GetDonationsAsync(query, ct));
    }

    /// <summary>
    /// Exports filtered donations as CSV or PDF.
    /// </summary>
    [HttpGet("donations/export")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ExportDonations(
        [FromQuery] string format = "csv",
        [FromQuery] AdminDonationQueryDto? query = null,
        CancellationToken ct = default)
    {
        var file = await adminPortalService.ExportDonationsAsync(format, query ?? new AdminDonationQueryDto(), ct);
        return File(file.Content, file.ContentType, file.FileName);
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  5. Reports & Analytics
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns Admin Portal KPIs with MoM deltas and chart series for the requested range (7d, 30d, 90d, 365d).
    /// </summary>
    [HttpGet("reports")]
    [ProducesResponseType(typeof(AdminReportsDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AdminReportsDto>> GetReports(
        [FromQuery] string? range = "30d",
        CancellationToken ct = default)
    {
        return Ok(await adminPortalService.GetReportsAsync(range, ct));
    }

    /// <summary>
    /// Exports Admin Portal analytics report as PDF or XLSX.
    /// </summary>
    [HttpGet("reports/export")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ExportReports(
        [FromQuery] string format = "pdf",
        [FromQuery] string? range = "30d",
        CancellationToken ct = default)
    {
        var file = await adminPortalService.ExportReportsAsync(format, range, ct);
        return File(file.Content, file.ContentType, file.FileName);
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  6. Topbar (Notifications & Messages)
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns topbar notifications and unread count for the authenticated Admin.
    /// </summary>
    [HttpGet("notifications")]
    [ProducesResponseType(typeof(AdminTopbarNotificationsDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AdminTopbarNotificationsDto>> GetNotifications(CancellationToken ct)
    {
        var adminUserId = User.GetUserId();
        if (!adminUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        return Ok(await adminPortalService.GetNotificationsAsync(adminUserId.Value, ct));
    }

    /// <summary>
    /// Returns topbar messages and unread count for the authenticated Admin.
    /// </summary>
    [HttpGet("messages")]
    [ProducesResponseType(typeof(AdminTopbarMessagesDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AdminTopbarMessagesDto>> GetMessages(CancellationToken ct)
    {
        var adminUserId = User.GetUserId();
        if (!adminUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        return Ok(await adminPortalService.GetMessagesAsync(adminUserId.Value, ct));
    }
}
