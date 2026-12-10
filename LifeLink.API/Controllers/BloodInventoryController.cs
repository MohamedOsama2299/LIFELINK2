using LifeLink.API.Extensions;
using LifeLink.Core.Common;
using LifeLink.Core.DTOs;
using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LifeLink.API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class BloodInventoryController(IBloodInventoryService inventoryService) : ControllerBase
{
    /// <summary>
    /// Retrieves blood stock records across all registered hospitals with optional filtering.
    /// Restricted to Hospital staff and Admins to prevent unauthorized exposure of nationwide hospital inventories.
    /// </summary>
    [HttpGet]
    [Authorize(Roles = AppRoles.HospitalStaffOrAdmin)]
    public async Task<ActionResult<IEnumerable<BloodInventoryDto>>> GetAll(
        [FromQuery] string? bloodType = null,
        [FromQuery] bool lowStockOnly = false,
        [FromQuery] int threshold = 5,
        CancellationToken ct = default)
    {
        var inventories = await inventoryService.GetAllInventoriesAsync(bloodType, lowStockOnly, threshold, ct);

        if (!User.IsAdmin())
        {
            var callerHospitalId = User.GetHospitalId();
            if (!callerHospitalId.HasValue)
            {
                return Forbid();
            }

            inventories = inventories.Where(i => i.HospitalId == callerHospitalId.Value).ToList();
        }

        return Ok(inventories);
    }

    /// <summary>
    /// Retrieves stock levels for all standard blood groups at a specific hospital.
    /// </summary>
    [HttpGet("hospital/{hospitalId:int}")]
    [Authorize(Roles = AppRoles.HospitalStaffOrAdmin)]
    public async Task<ActionResult<IEnumerable<BloodInventoryDto>>> GetByHospital(int hospitalId, CancellationToken ct)
    {
        if (!EnsureHospitalAuthorization(hospitalId, out var errorResult))
        {
            return errorResult!;
        }

        try
        {
            var stocks = await inventoryService.GetHospitalInventoryAsync(hospitalId, ct);
            return Ok(stocks);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Retrieves a complete inventory summary for a specific hospital, including totals and alert counts.
    /// </summary>
    [HttpGet("hospital/{hospitalId:int}/summary")]
    [Authorize(Roles = AppRoles.HospitalStaffOrAdmin)]
    public async Task<ActionResult<HospitalInventorySummaryDto>> GetHospitalSummary(int hospitalId, CancellationToken ct)
    {
        if (!EnsureHospitalAuthorization(hospitalId, out var errorResult))
        {
            return errorResult!;
        }

        try
        {
            var summary = await inventoryService.GetHospitalInventorySummaryAsync(hospitalId, ct);
            return Ok(summary);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Retrieves stock for a specific blood group at a specific hospital.
    /// </summary>
    [HttpGet("hospital/{hospitalId:int}/{bloodType}")]
    [Authorize(Roles = AppRoles.HospitalStaffOrAdmin)]
    public async Task<ActionResult<BloodInventoryDto>> GetStock(int hospitalId, string bloodType, CancellationToken ct)
    {
        if (!EnsureHospitalAuthorization(hospitalId, out var errorResult))
        {
            return errorResult!;
        }

        var stock = await inventoryService.GetStockAsync(hospitalId, bloodType, ct);
        if (stock is null)
        {
            return NotFound(new { message = $"Hospital {hospitalId} or blood type {bloodType} not found." });
        }

        return Ok(stock);
    }

    /// <summary>
    /// Retrieves low stock alerts for blood groups below the alert threshold (default &lt;= 5 units).
    /// </summary>
    [HttpGet("alerts")]
    [Authorize(Roles = AppRoles.HospitalStaffOrAdmin)]
    public async Task<ActionResult<IEnumerable<LowStockAlertDto>>> GetAlerts(
        [FromQuery] int? hospitalId = null,
        [FromQuery] int threshold = 5,
        CancellationToken ct = default)
    {
        if (!User.IsAdmin())
        {
            var callerHospitalId = User.GetHospitalId();
            if (!callerHospitalId.HasValue)
            {
                return Forbid();
            }

            if (hospitalId.HasValue && hospitalId.Value != callerHospitalId.Value)
            {
                return Forbid();
            }

            hospitalId = callerHospitalId.Value;
        }

        var alerts = await inventoryService.GetLowStockAlertsAsync(hospitalId, threshold, ct);
        return Ok(alerts);
    }

    /// <summary>
    /// Adds blood units to hospital inventory (e.g., following blood donation intake).
    /// Restricted to Hospital staff and Admins.
    /// </summary>
    [HttpPost("add")]
    [Authorize(Roles = AppRoles.HospitalStaffOrAdmin)]
    public async Task<ActionResult<BloodInventoryDto>> AddStock([FromBody] AdjustStockDto dto, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (!EnsureHospitalAuthorization(dto.HospitalId, out var errorResult))
        {
            return errorResult!;
        }

        try
        {
            var updated = await inventoryService.AddStockAsync(dto.HospitalId, dto.BloodType, dto.Units, dto.Reason, ct);
            return Ok(updated);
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
    /// Deducts blood units from hospital inventory (e.g., patient transfusion or emergency dispatch).
    /// Restricted to Hospital staff and Admins.
    /// </summary>
    [HttpPost("deduct")]
    [Authorize(Roles = AppRoles.HospitalStaffOrAdmin)]
    public async Task<ActionResult<BloodInventoryDto>> DeductStock([FromBody] AdjustStockDto dto, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (!EnsureHospitalAuthorization(dto.HospitalId, out var errorResult))
        {
            return errorResult!;
        }

        try
        {
            var updated = await inventoryService.DeductStockAsync(dto.HospitalId, dto.BloodType, dto.Units, dto.Reason, ct);
            return Ok(updated);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Overwrites/sets the absolute stock count for a blood type (e.g., during physical inventory count/audit).
    /// Restricted to Hospital staff and Admins.
    /// </summary>
    [HttpPut("set")]
    [Authorize(Roles = AppRoles.HospitalStaffOrAdmin)]
    public async Task<ActionResult<BloodInventoryDto>> SetStock([FromBody] UpdateStockDto dto, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (!EnsureHospitalAuthorization(dto.HospitalId, out var errorResult))
        {
            return errorResult!;
        }

        try
        {
            var updated = await inventoryService.SetStockAsync(dto.HospitalId, dto.BloodType, dto.UnitsAvailable, dto.Notes, ct);
            return Ok(updated);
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
    /// Transfers blood units from one hospital to another.
    /// Restricted to Hospital staff and Admins.
    /// </summary>
    [HttpPost("transfer")]
    [Authorize(Roles = AppRoles.HospitalStaffOrAdmin)]
    public async Task<IActionResult> TransferStock([FromBody] TransferStockDto dto, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dto);

        // Hospital staff can initiate transfer only from their own hospital
        if (!EnsureHospitalAuthorization(dto.FromHospitalId, out var errorResult))
        {
            return errorResult!;
        }

        try
        {
            await inventoryService.TransferStockAsync(dto, ct);
            return Ok(new { message = $"Successfully transferred {dto.Units} units of {dto.BloodType} from Hospital #{dto.FromHospitalId} to Hospital #{dto.ToHospitalId}." });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Initializes missing standard blood groups with 0 units for a newly added hospital.
    /// </summary>
    [HttpPost("hospital/{hospitalId:int}/initialize")]
    [Authorize(Roles = AppRoles.HospitalStaffOrAdmin)]
    public async Task<ActionResult<HospitalInventorySummaryDto>> InitializeHospital(int hospitalId, CancellationToken ct)
    {
        if (!EnsureHospitalAuthorization(hospitalId, out var errorResult))
        {
            return errorResult!;
        }

        try
        {
            var summary = await inventoryService.InitializeHospitalInventoryAsync(hospitalId, ct);
            return Ok(summary);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Adds a tracked blood batch with collection and expiry dates, and recalculates available stock.
    /// </summary>
    [HttpPost("batches")]
    [Authorize(Roles = AppRoles.HospitalStaffOrAdmin)]
    public async Task<ActionResult<BloodBatchDto>> AddBatch([FromBody] CreateBloodBatchDto dto, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (!EnsureHospitalAuthorization(dto.HospitalId, out var errorResult))
        {
            return errorResult!;
        }

        try
        {
            var batch = await inventoryService.AddBatchAsync(
                dto.HospitalId,
                dto.BloodType,
                dto.Units,
                dto.CollectedAtUtc,
                dto.ExpiresAtUtc,
                dto.Notes,
                ct);
            return Ok(batch);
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
    /// Retrieves non-expired blood batches for a hospital expiring within the specified number of days.
    /// </summary>
    [HttpGet("hospital/{hospitalId:int}/expiring")]
    [Authorize(Roles = AppRoles.HospitalStaffOrAdmin)]
    public async Task<ActionResult<IEnumerable<BloodBatchDto>>> GetExpiringSoon(
        int hospitalId,
        [FromQuery] int days = 7,
        CancellationToken ct = default)
    {
        if (!EnsureHospitalAuthorization(hospitalId, out var errorResult))
        {
            return errorResult!;
        }

        try
        {
            var batches = await inventoryService.GetExpiringSoonAsync(hospitalId, days, ct);
            return Ok(batches);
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
    /// Validates whether the authenticated user has permission to manage stock for the target hospital.
    /// Admins have global access; Hospital staff can only manage their assigned hospital.
    /// </summary>
    private bool EnsureHospitalAuthorization(int targetHospitalId, out ActionResult? errorResult)
    {
        errorResult = null;

        if (User.IsAdmin())
        {
            return true;
        }

        var userHospitalId = User.GetHospitalId();
        if (!userHospitalId.HasValue || userHospitalId.Value != targetHospitalId)
        {
            errorResult = Forbid();
            return false;
        }

        return true;
    }
}
