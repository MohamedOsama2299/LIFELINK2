using LifeLink.Core.Exceptions;
using System.Security.Claims;
using LifeLink.Core.Common;
using LifeLink.Core.DTOs;
using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LifeLink.API.Controllers;

/// <summary>
/// Handles blood exchange / replacement donation transactions.
/// </summary>
[ApiController]
[Route("api/blood-exchange")]
[Authorize(Roles = AppRoles.HospitalStaffOrAdmin)]
public class BloodExchangeController(
    IBloodExchangeService bloodExchangeService,
    IUnitOfWork unitOfWork) : ControllerBase
{
    /// <summary>
    /// Processes a replacement blood donation where a patient relative or donor supplies blood
    /// in exchange for a unit of another requested blood type from the hospital blood inventory.
    /// </summary>
    /// <param name="dto">The exchange parameters.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Transaction details.</returns>
    [HttpPost]
    [ProducesResponseType(typeof(BloodExchangeResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<BloodExchangeResponseDto>> ProcessExchange(
        [FromBody] CreateBloodExchangeDto dto,
        CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        try
        {
            // Resolve hospital ID from claims if the authenticated user is Hospital staff
            var targetHospitalId = await ResolveHospitalIdAsync(ct);

            var result = await bloodExchangeService.ProcessBloodExchangeAsync(targetHospitalId, dto, ct);
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Not Found",
                detail: ex.Message,
                instance: HttpContext.Request.Path);
        }
        catch (InvalidOperationException ex)
        {
            return Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Exchange Processing Failed",
                detail: ex.Message,
                instance: HttpContext.Request.Path);
        }
    }

    private async Task<int> ResolveHospitalIdAsync(CancellationToken ct)
    {
        // 1. If user claim has hospital_id / HospitalId
        var hospitalIdClaim = User.FindFirst("hospital_id")?.Value
                           ?? User.FindFirst("HospitalId")?.Value;
        if (int.TryParse(hospitalIdClaim, out var claimHospitalId) && claimHospitalId > 0)
        {
            return claimHospitalId;
        }

        // 2. Query user entity to verify assigned HospitalId
        var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (int.TryParse(userIdClaim, out var userId))
        {
            var user = await unitOfWork.Repository<LifeLink.Core.Entities.User>().GetByIdAsync(userId, ct);
            if (user?.HospitalId is not null && user.HospitalId.Value > 0)
            {
                return user.HospitalId.Value;
            }
        }

        // 3. If Admin, require explicit hospitalId query parameter
        if (User.IsInRole("Admin"))
        {
            if (Request.Query.TryGetValue("hospitalId", out var queryVal) && int.TryParse(queryVal, out var qHospitalId) && qHospitalId > 0)
            {
                return qHospitalId;
            }

            throw new BadRequestException("Admin must explicitly provide a valid target hospitalId query parameter.");
        }

        throw new InvalidOperationException("Unable to determine hospital context for this exchange. Please specify or associate a hospital.");
    }
}
