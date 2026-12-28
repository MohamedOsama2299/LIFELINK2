using LifeLink.Core.Common;
using LifeLink.Core.DTOs;
using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LifeLink.API.Controllers;

/// <summary>
/// Blood donation campaign endpoints for the Donor App Home screen and Admin management.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class CampaignsController(ICampaignService campaignService) : ControllerBase
{
    /// <summary>
    /// Returns currently active blood donation campaigns.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("active")]
    [ProducesResponseType(typeof(IReadOnlyList<CampaignDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<CampaignDto>>> GetActive(CancellationToken ct)
    {
        return Ok(await campaignService.GetActiveCampaignsAsync(ct));
    }

    /// <summary>
    /// Creates a new blood donation campaign (Admin / SuperAdmin only).
    /// </summary>
    [Authorize(Roles = AppRoles.AdminPortal)]
    [HttpPost]
    [ProducesResponseType(typeof(CampaignDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<CampaignDto>> Create(
        [FromBody] CreateCampaignDto dto,
        CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var created = await campaignService.CreateCampaignAsync(dto, ct);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    /// <summary>
    /// Soft-deletes a campaign (Admin / SuperAdmin only).
    /// </summary>
    [Authorize(Roles = AppRoles.AdminPortal)]
    [HttpDelete("{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        await campaignService.DeleteCampaignAsync(id, ct);
        return NoContent();
    }
}
