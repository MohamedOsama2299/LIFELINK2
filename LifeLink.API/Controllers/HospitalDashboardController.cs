using LifeLink.API.Extensions;
using LifeLink.Core.Common;
using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;
using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LifeLink.API.Controllers;

/// <summary>
/// Read-only, hospital-scoped dashboard.
/// One call returns everything a single hospital needs: stock levels, low-stock alerts,
/// batches expiring soon, and today's appointment slots.
/// Hospital staff are always scoped to their own hospital by the hospital_id claim in the JWT;
/// an Admin may query any hospital by passing hospitalId explicitly.
/// </summary>
[ApiController]
[Route("api/hospital-dashboard")]
[Authorize(Roles = AppRoles.HospitalStaffOrAdmin)]
public class HospitalDashboardController(
    IBloodInventoryService inventoryService,
    IUnitOfWork unitOfWork) : ControllerBase
{
    /// <summary>
    /// Retrieves the aggregated dashboard for a single hospital.
    /// GET /api/hospital-dashboard/summary
    /// </summary>
    /// <param name="hospitalId">Target hospital. Required for Admins, ignored for hospital staff.</param>
    /// <param name="lowStockThreshold">Units at or below which a blood type counts as low stock (default 5).</param>
    /// <param name="expiringWithinDays">Window used to flag batches that expire soon (default 7 days).</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpGet("summary")]
    [ProducesResponseType(typeof(HospitalDashboardSummaryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<HospitalDashboardSummaryDto>> GetSummary(
        [FromQuery] int? hospitalId = null,
        [FromQuery] int lowStockThreshold = 5,
        [FromQuery] int expiringWithinDays = 7,
        CancellationToken ct = default)
    {
        if (lowStockThreshold < 0)
        {
            return BadRequest(new { message = "lowStockThreshold must be zero or greater." });
        }

        if (expiringWithinDays < 0)
        {
            return BadRequest(new { message = "expiringWithinDays must be zero or greater." });
        }

        if (!TryResolveHospitalId(hospitalId, out var targetHospitalId, out var errorResult))
        {
            return errorResult!;
        }

        try
        {
            var summary = await inventoryService.GetHospitalInventorySummaryAsync(targetHospitalId, ct);
            var alerts = await inventoryService.GetLowStockAlertsAsync(targetHospitalId, lowStockThreshold, ct);
            var expiring = await inventoryService.GetExpiringSoonAsync(targetHospitalId, expiringWithinDays, ct);

            var slotRepo = unitOfWork.Repository<AppointmentSlot>();

            // "Today" is the hospital's local day expressed in UTC boundaries.
            var todayStartUtc = DateTime.UtcNow.Date;
            var todayEndUtc = todayStartUtc.AddDays(1);

            var slots = await slotRepo.FindAsync(
                s => s.HospitalId == targetHospitalId &&
                     s.SlotStartUtc >= todayStartUtc &&
                     s.SlotStartUtc < todayEndUtc,
                ct);

            var todaysAppointments = slots
                .OrderBy(s => s.SlotStartUtc)
                .Select(s => new HospitalAppointmentDto(
                    SlotId: s.Id,
                    SlotStartUtc: s.SlotStartUtc,
                    SlotEndUtc: s.SlotEndUtc,
                    IsBooked: s.IsBooked,
                    DonorName: s.DonorName,
                    DonorPhone: s.DonorPhone))
                .ToList();

            return Ok(new HospitalDashboardSummaryDto(
                HospitalId: summary.HospitalId,
                HospitalName: summary.HospitalName,
                TotalUnitsAvailable: summary.TotalUnitsAvailable,
                LowStockAlertsCount: alerts.Count,
                LowStockThreshold: lowStockThreshold,
                ExpiringWithinDays: expiringWithinDays,
                ExpiringBatchesCount: expiring.Count,
                ExpiringUnitsCount: expiring.Sum(b => b.Units),
                TodaysAppointmentsCount: todaysAppointments.Count,
                TodaysBookedAppointmentsCount: todaysAppointments.Count(s => s.IsBooked),
                Stocks: summary.Stocks,
                LowStockAlerts: alerts,
                ExpiringBatches: expiring,
                TodaysAppointments: todaysAppointments));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Resolves which hospital the caller is allowed to read.
    /// Hospital staff are locked to their own hospital; Admins must name one.
    /// </summary>
    private bool TryResolveHospitalId(int? requestedHospitalId, out int hospitalId, out ActionResult? errorResult)
    {
        errorResult = null;
        hospitalId = 0;

        if (User.IsAdmin())
        {
            if (requestedHospitalId is > 0)
            {
                hospitalId = requestedHospitalId.Value;
                return true;
            }

            errorResult = BadRequest(new { message = "Admin must provide a hospitalId query parameter." });
            return false;
        }

        var callerHospitalId = User.GetHospitalId();
        if (!callerHospitalId.HasValue)
        {
            errorResult = Forbid();
            return false;
        }

        if (requestedHospitalId.HasValue && requestedHospitalId.Value != callerHospitalId.Value)
        {
            errorResult = Forbid();
            return false;
        }

        hospitalId = callerHospitalId.Value;
        return true;
    }
}
