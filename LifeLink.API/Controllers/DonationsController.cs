using LifeLink.API.Extensions;
using LifeLink.Core.Common;
using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;
using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LifeLink.API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class DonationsController(IUnitOfWork unitOfWork, IEligibilityService eligibilityService) : ControllerBase
{
    private IGenericRepository<BloodDonation> DonationRepo => unitOfWork.Repository<BloodDonation>();
    private IGenericRepository<DonationRequest> RequestRepo => unitOfWork.Repository<DonationRequest>();
    private IGenericRepository<User> UserRepo => unitOfWork.Repository<User>();

    /// <summary>
    /// Records a new blood donation for the authenticated donor and automatically marks the associated donation request as fulfilled.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<DonationResponseDto>> Create(
        [FromBody] CreateDonationDto dto,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dto);

        // 1. Extract and verify authenticated donor from JWT claims
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        var donor = await UserRepo.GetByIdAsync(currentUserId.Value, ct);
        if (donor is null)
        {
            return Unauthorized(new { message = $"Donor with ID {currentUserId.Value} does not exist." });
        }

        var existingPendingDonation = await DonationRepo.FirstOrDefaultAsync(
            d => d.UserId == currentUserId.Value &&
                 (d.Status == DonationStatuses.Pending ||
                  d.Status == DonationStatuses.Scheduled ||
                  d.Status == DonationStatuses.InTransit ||
                  d.Status == DonationStatuses.Active),
            ct);
        if (existingPendingDonation is not null)
        {
            return BadRequest(new { message = "You already have an active donation awaiting confirmation or completion." });
        }

        if (!donor.IsActive)
        {
            return BadRequest(new { message = "Donor account is currently deactivated." });
        }

        // Validate medical conditions / blockers
        if (!string.IsNullOrWhiteSpace(donor.MedicalHistory) &&
            (donor.MedicalHistory.Contains("ineligible", StringComparison.OrdinalIgnoreCase) ||
             donor.MedicalHistory.Contains("chronic", StringComparison.OrdinalIgnoreCase) ||
             donor.MedicalHistory.Contains("hepatitis", StringComparison.OrdinalIgnoreCase) ||
             donor.MedicalHistory.Contains("hiv", StringComparison.OrdinalIgnoreCase) ||
             donor.MedicalHistory.Contains("blocker", StringComparison.OrdinalIgnoreCase)))
        {
            return BadRequest(new { message = "Donor is not eligible to donate due to recorded medical restrictions in profile." });
        }

        // Enforce 90-day cooldown donor eligibility rule via IEligibilityService
        var eligibility = await eligibilityService.GetEligibilityDetailsAsync(currentUserId.Value, ct);
        if (!eligibility.IsEligible)
        {
            return BadRequest(new
            {
                message = eligibility.ReasonMessage,
                nextEligibleDate = eligibility.NextEligibleDate,
                daysRemaining = eligibility.DaysRemaining
            });
        }

        // 2. Verify DonationRequest exists and is open
        var request = await RequestRepo.GetByIdAsync(dto.DonationRequestId, ct);
        if (request is null)
        {
            return BadRequest(new { message = $"Donation request with ID {dto.DonationRequestId} does not exist." });
        }

        if (request.UserId == currentUserId.Value)
        {
            return BadRequest(new { message = "You cannot donate to your own donation request." });
        }

        if (request.IsCancelled || string.Equals(request.Status, "Cancelled", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { message = $"Donation request with ID {dto.DonationRequestId} has been cancelled." });
        }

        if (request.ExpiresAt.HasValue && request.ExpiresAt.Value <= DateTime.UtcNow)
        {
            return BadRequest(new { message = $"Donation request with ID {dto.DonationRequestId} has expired." });
        }

        if (request.IsFulfilled)
        {
            return BadRequest(new { message = $"Donation request with ID {dto.DonationRequestId} is already marked as fulfilled." });
        }

        var donorBloodType = !string.IsNullOrWhiteSpace(donor.BloodType) ? donor.BloodType : request.BloodType;
        if (!BloodTypes.IsValid(donorBloodType) || !BloodCompatibility.IsRbcCompatible(donorBloodType, request.BloodType))
        {
            return BadRequest(new
            {
                message = $"Donor blood type '{donorBloodType}' is not compatible with requested blood type '{request.BloodType}'."
            });
        }

        // 3. Create the donation entity bound to authenticated donor
        var donation = new BloodDonation
        {
            UserId = currentUserId.Value,
            DonationRequestId = dto.DonationRequestId,
            BloodType = BloodTypes.Normalize(donorBloodType),
            UnitsDonated = dto.UnitsDonated > 0 ? dto.UnitsDonated : 1,
            DonationDate = DateTime.UtcNow,
            Status = DonationStatuses.Pending,
            Notes = dto.Notes
        };

        await DonationRepo.AddAsync(donation, ct);

        // Commit changes atomically within the same transaction
        await unitOfWork.CompleteAsync(ct);

        var response = new DonationResponseDto(
            donation.Id,
            donation.DonationRequestId ?? dto.DonationRequestId,
            donation.UserId,
            donation.DonationDate,
            donation.Notes,
            donation.BloodType,
            donation.Status
        );

        return CreatedAtAction(nameof(GetById), new { id = donation.Id }, response);
    }

    /// <summary>
    /// Retrieves donation history for the currently authenticated donor.
    /// </summary>
    [HttpGet("my-donations")]
    public async Task<ActionResult<IEnumerable<DonationResponseDto>>> GetMyDonations(CancellationToken ct)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        return await GetByDonorId(currentUserId.Value, ct);
    }

    /// <summary>
    /// Retrieves donation history for a specific donor.
    /// </summary>
    [HttpGet("donor/{donorId:int}")]
    public async Task<ActionResult<IEnumerable<DonationResponseDto>>> GetByDonorId(
        int donorId,
        CancellationToken ct)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        if (donorId != currentUserId.Value && !User.IsAdmin() && !User.IsHospitalStaff())
        {
            return Forbid();
        }

        var donations = await DonationRepo.FindAsync(d => d.UserId == donorId, ct);

        if (donorId != currentUserId.Value && !User.IsAdmin() && User.IsHospitalStaff())
        {
            var callerHospitalId = User.GetHospitalId();
            if (!callerHospitalId.HasValue)
            {
                return Forbid();
            }

            donations = await FilterDonationsForHospitalAsync(donations, callerHospitalId.Value, ct);
            if (donations.Count == 0)
            {
                return Forbid();
            }
        }

        var result = donations.Select(d => new DonationResponseDto(
            d.Id,
            d.DonationRequestId ?? 0,
            d.UserId,
            d.DonationDate,
            d.Notes,
            d.BloodType,
            d.Status
        ));

        return Ok(result);
    }

    /// <summary>
    /// Retrieves details of a specific donation record by ID.
    /// </summary>
    [HttpGet("{id:int}")]
    public async Task<ActionResult<DonationResponseDto>> GetById(
        int id,
        CancellationToken ct)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        var donation = await DonationRepo.GetByIdAsync(id, ct);
        if (donation is null)
        {
            return NotFound(new { message = $"Donation with ID {id} was not found." });
        }

        if (donation.UserId != currentUserId.Value && !User.IsAdmin() && !User.IsHospitalStaff())
        {
            return Forbid();
        }

        if (donation.UserId != currentUserId.Value && !User.IsAdmin() && User.IsHospitalStaff())
        {
            var callerHospitalId = User.GetHospitalId();
            if (!callerHospitalId.HasValue)
            {
                return Forbid();
            }

            var scoped = await FilterDonationsForHospitalAsync([donation], callerHospitalId.Value, ct);
            if (scoped.Count == 0)
            {
                return Forbid();
            }
        }

        var response = new DonationResponseDto(
            donation.Id,
            donation.DonationRequestId ?? 0,
            donation.UserId,
            donation.DonationDate,
            donation.Notes,
            donation.BloodType,
            donation.Status
        );

        return Ok(response);
    }

    /// <summary>
    /// Allows a donor whose original linked request was cancelled to redirect their
    /// donation to general hospital blood stock, instead of losing it entirely.
    /// <para>
    /// The existing <see cref="BloodDonation"/> record is re-used and updated in-place
    /// (no duplicate created). The DonationRequestId link is cleared, Status is set
    /// to "Completed", and an optional note is appended.
    /// </para>
    /// </summary>
    /// <remarks>
    /// Guard conditions:
    /// <list type="bullet">
    ///   <item>Only the donor who owns the donation may call this.</item>
    ///   <item>The donation must currently be in "Cancelled" state â€” i.e. it was
    ///         cancelled as a side-effect of <c>POST /api/DonationRequests/{id}/cancel</c>.</item>
    /// </list>
    /// </remarks>
    [HttpPost("{id:int}/proceed-general")]
    public async Task<ActionResult<DonationResponseDto>> ProceedWithGeneralDonation(
        int id,
        [FromBody] ProceedWithGeneralDonationDto dto,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        var donation = await DonationRepo.GetByIdAsync(id, ct);
        if (donation is null)
        {
            return NotFound(new { message = $"Donation with ID {id} was not found." });
        }

        // Ownership guard
        if (donation.UserId != currentUserId.Value)
        {
            return Forbid();
        }

        // Only re-activate donations that were cascade-cancelled by a request cancellation
        if (donation.Status != DonationStatuses.Cancelled)
        {
            return BadRequest(new
            {
                message = $"Donation with ID {id} is in '{donation.Status}' state. " +
                           "Only 'Cancelled' donations can be redirected to general stock."
            });
        }

        if (!dto.HospitalId.HasValue || dto.HospitalId.Value <= 0)
        {
            return BadRequest(new { message = "A target HospitalId is required to proceed with a general donation." });
        }

        var hospitalExists = await unitOfWork.Repository<Hospital>().ExistsAsync(dto.HospitalId.Value, ct);
        if (!hospitalExists)
        {
            return NotFound(new { message = $"Hospital with ID {dto.HospitalId.Value} was not found." });
        }

        var eligibility = await eligibilityService.GetEligibilityDetailsAsync(currentUserId.Value, ct);
        if (!eligibility.IsEligible)
        {
            return BadRequest(new
            {
                message = eligibility.ReasonMessage,
                nextEligibleDate = eligibility.NextEligibleDate,
                daysRemaining = eligibility.DaysRemaining
            });
        }

        var existingActive = await DonationRepo.FirstOrDefaultAsync(
            d => d.Id != id &&
                 d.UserId == currentUserId.Value &&
                 (d.Status == DonationStatuses.Pending ||
                  d.Status == DonationStatuses.Scheduled ||
                  d.Status == DonationStatuses.InTransit ||
                  d.Status == DonationStatuses.Active),
            ct);
        if (existingActive is not null)
        {
            return BadRequest(new { message = "You already have an active donation awaiting confirmation or completion." });
        }

        // Re-activate as Pending for hospital verification (never self-complete)
        donation.DonationRequestId = null;
        donation.TargetHospitalId  = dto.HospitalId.Value;
        donation.Status            = DonationStatuses.Pending;
        donation.IsVerifiedByHospital = false;
        donation.VerifiedAt        = null;
        donation.VerifiedByHospitalId = null;
        donation.DonationDate      = DateTime.UtcNow;
        donation.UnitsDonated      = dto.UnitsDonated > 0 ? dto.UnitsDonated : donation.UnitsDonated;
        donation.Notes             = string.IsNullOrWhiteSpace(dto.Notes)
            ? "Redirected to general hospital blood stock after original request was cancelled."
            : dto.Notes;

        DonationRepo.Update(donation);
        await unitOfWork.CompleteAsync(ct);

        var response = new DonationResponseDto(
            donation.Id,
            donation.DonationRequestId ?? 0,
            donation.UserId,
            donation.DonationDate,
            donation.Notes,
            donation.BloodType,
            donation.Status
        );

        return Ok(response);
    }

    private async Task<IReadOnlyList<BloodDonation>> FilterDonationsForHospitalAsync(
        IReadOnlyList<BloodDonation> donations,
        int hospitalId,
        CancellationToken ct)
    {
        if (donations.Count == 0) return [];

        var requestIds = donations
            .Where(d => d.DonationRequestId.HasValue)
            .Select(d => d.DonationRequestId!.Value)
            .Distinct()
            .ToHashSet();

        var slotIds = donations
            .Where(d => d.AppointmentSlotId.HasValue)
            .Select(d => d.AppointmentSlotId!.Value)
            .Distinct()
            .ToHashSet();

        var hospitalRequestIds = requestIds.Count > 0
            ? (await RequestRepo.FindAsync(r => requestIds.Contains(r.Id) && r.HospitalId == hospitalId, ct))
                .Select(r => r.Id)
                .ToHashSet()
            : [];

        var hospitalSlotIds = slotIds.Count > 0
            ? (await unitOfWork.Repository<AppointmentSlot>().FindAsync(
                    s => slotIds.Contains(s.Id) && s.HospitalId == hospitalId, ct))
                .Select(s => s.Id)
                .ToHashSet()
            : [];

        return donations.Where(d =>
            d.VerifiedByHospitalId == hospitalId ||
            d.TargetHospitalId == hospitalId ||
            (d.DonationRequestId.HasValue && hospitalRequestIds.Contains(d.DonationRequestId.Value)) ||
            (d.AppointmentSlotId.HasValue && hospitalSlotIds.Contains(d.AppointmentSlotId.Value)))
            .ToList();
    }
}
