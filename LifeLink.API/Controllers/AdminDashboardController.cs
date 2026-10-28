using LifeLink.Core.DTOs;
using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LifeLink.API.Controllers;

[Authorize(Roles = "Admin")]
[ApiController]
[Route("api/Admin")]
public class AdminDashboardController(
    IAdminService adminService,
    IDashboardService dashboardService) : ControllerBase
{
    /// <summary>
    /// Retrieves total counts of Donors, Hospitals, Active Requests, Completed Donations, and Total Blood Stock.
    /// GET /api/Admin/dashboard/summary
    /// </summary>
    [HttpGet("dashboard/summary")]
    public async Task<ActionResult<AdminDashboardSummaryDto>> GetDashboardSummary(CancellationToken ct)
    {
        var summary = await adminService.GetDashboardSummaryAsync(ct);
        return Ok(summary);
    }

    /// <summary>
    /// Retrieves donation performance metrics over time (monthly breakdown, Completed vs Cancelled).
    /// GET /api/Admin/reports/donations
    /// </summary>
    /// <param name="months">Number of past months to analyze (default 6).</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpGet("reports/donations")]
    public async Task<ActionResult<DonationMetricsReportDto>> GetDonationMetrics(
        [FromQuery] int months = 6,
        CancellationToken ct = default)
    {
        var metrics = await adminService.GetDonationMetricsReportAsync(months, ct);
        return Ok(metrics);
    }

    /// <summary>
    /// Retrieves top 10 donors ordered by total completed donations.
    /// GET /api/Admin/reports/top-donors
    /// </summary>
    /// <param name="count">Number of top donors to retrieve (default 10).</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpGet("reports/top-donors")]
    public async Task<ActionResult<IEnumerable<TopDonorReportDto>>> GetTopDonors(
        [FromQuery] int count = 10,
        CancellationToken ct = default)
    {
        var topDonors = await adminService.GetTopDonorsReportAsync(count, ct);
        return Ok(topDonors);
    }

    /// <summary>
    /// Retrieves a paginated list of users with role and active status filters.
    /// GET /api/Admin/users
    /// </summary>
    [HttpGet("users")]
    public async Task<ActionResult<PaginatedUserResponseDto>> GetUsers(
        [FromQuery] UserFilterDto filter,
        CancellationToken ct = default)
    {
        var paginatedUsers = await adminService.GetPaginatedUsersAsync(filter, ct);
        return Ok(paginatedUsers);
    }

    /// <summary>
    /// Activates or deactivates a user account.
    /// PATCH /api/Admin/users/{id}/toggle-status
    /// </summary>
    /// <param name="id">User identifier.</param>
    /// <param name="dto">Optional status toggle payload.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpPatch("users/{id:int}/toggle-status")]
    public async Task<ActionResult<AdminUserListItemDto>> ToggleUserStatus(
        int id,
        [FromBody] ToggleUserStatusDto? dto,
        CancellationToken ct)
    {
        try
        {
            var result = await adminService.ToggleUserStatusAsync(id, dto?.IsActive, dto?.Reason, ct);
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    // ───── Extended Dashboard Analytics Endpoints ─────

    /// <summary>
    /// Retrieves blood stock breakdown across all 8 blood groups with platform percentage.
    /// GET /api/Admin/dashboard/blood-distribution
    /// </summary>
    [HttpGet("dashboard/blood-distribution")]
    public async Task<ActionResult<IEnumerable<BloodGroupDistributionDto>>> GetBloodDistribution(CancellationToken ct)
    {
        var distribution = await dashboardService.GetBloodStockDistributionAsync(ct);
        return Ok(distribution);
    }

    /// <summary>
    /// Retrieves individual hospital reports detailing inventory status, request fulfillment, and low-stock alerts.
    /// GET /api/Admin/dashboard/hospitals
    /// </summary>
    [HttpGet("dashboard/hospitals")]
    public async Task<ActionResult<IEnumerable<HospitalReportDto>>> GetHospitalReports(CancellationToken ct)
    {
        var reports = await dashboardService.GetHospitalReportsAsync(ct);
        return Ok(reports);
    }

    /// <summary>
    /// Generates custom activity report over a specified date range.
    /// GET /api/Admin/dashboard/reports
    /// </summary>
    [HttpGet("dashboard/reports")]
    public async Task<ActionResult<DateRangeReportDto>> GenerateDateRangeReport(
        [FromQuery] DateTime? fromDate = null,
        [FromQuery] DateTime? toDate = null,
        CancellationToken ct = default)
    {
        if (fromDate.HasValue && toDate.HasValue && fromDate.Value > toDate.Value)
        {
            return BadRequest(new { message = "fromDate cannot be greater than toDate." });
        }

        var report = await dashboardService.GenerateReportAsync(fromDate, toDate, ct);
        return Ok(report);
    }
}
