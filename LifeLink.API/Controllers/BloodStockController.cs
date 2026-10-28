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
public class BloodStockController(IBloodStockService bloodStockService) : ControllerBase
{
    /// <summary>
    /// Retrieves blood stock levels for a specific hospital across all 8 blood groups.
    /// </summary>
    /// <param name="hospitalId">Unique hospital identifier.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpGet("hospital/{hospitalId:int}")]
    public async Task<ActionResult<IEnumerable<BloodStockDto>>> GetStockByHospital(int hospitalId, CancellationToken ct)
    {
        try
        {
            var stocks = await bloodStockService.GetStockByHospitalAsync(hospitalId, ct);
            return Ok(stocks);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Retrieves overall stock aggregate grouped by blood type across all hospitals.
    /// </summary>
    /// <param name="ct">Cancellation token.</param>
    [HttpGet("summary")]
    public async Task<ActionResult<IEnumerable<BloodStockSummaryDto>>> GetOverallSummary(CancellationToken ct)
    {
        var summary = await bloodStockService.GetOverallStockSummaryAsync(ct);
        return Ok(summary);
    }

    /// <summary>
    /// Updates or adds blood stock units for a specific hospital and blood group.
    /// Authorized: Admin, Hospital staff.
    /// </summary>
    /// <param name="dto">Stock update payload (Operation: 'Set', 'Add', 'Deduct').</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpPost("update")]
    [Authorize(Roles = "Hospital,Admin")]
    public async Task<ActionResult<BloodStockDto>> UpdateStock([FromBody] UpdateBloodStockDto dto, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dto);

        // Verify Hospital staff authorization
        if (!User.IsAdmin())
        {
            var userHospitalId = User.GetHospitalId();
            if (!userHospitalId.HasValue || userHospitalId.Value != dto.HospitalId)
            {
                return Forbid();
            }
        }

        try
        {
            var result = await bloodStockService.UpdateStockUnitsAsync(dto, ct);
            return Ok(result);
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
    /// Lists all hospital blood stock items below the threshold (&lt; 5 units by default).
    /// </summary>
    /// <param name="threshold">Alert threshold (default 5).</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpGet("low-stock-alerts")]
    public async Task<ActionResult<IEnumerable<LowBloodStockAlertDto>>> GetLowStockAlerts(
        [FromQuery] int threshold = 5,
        CancellationToken ct = default)
    {
        var alerts = await bloodStockService.GetLowStockAlertsAsync(threshold, ct);
        return Ok(alerts);
    }
}
