using System.Data;
using LifeLink.API.Extensions;
using LifeLink.Core.Common;
using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;
using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LifeLink.API.Controllers;

[Authorize]
[ApiController]
[Route("api/appointmentslots")]
public class AppointmentSlotsController(
    IUnitOfWork unitOfWork,
    IBloodInventoryService bloodInventoryService,
    IEligibilityService eligibilityService) : ControllerBase
{
    private IGenericRepository<AppointmentSlot> SlotRepo => unitOfWork.Repository<AppointmentSlot>();
    private IGenericRepository<Hospital> HospitalRepo => unitOfWork.Repository<Hospital>();
    private IGenericRepository<User> UserRepo => unitOfWork.Repository<User>();
    private IGenericRepository<BloodDonation> DonationRepo => unitOfWork.Repository<BloodDonation>();

    /// <summary>
    /// Creates one or more appointment slots for the authenticated staff member's hospital.
    /// </summary>
    [HttpPost]
    [Authorize(Roles = AppRoles.HospitalStaffOrAdmin)]
    public async Task<ActionResult<IReadOnlyList<AppointmentSlotDto>>> CreateSlots(
        [FromBody] CreateAppointmentSlotsDto dto,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (dto.Slots is null || dto.Slots.Count == 0)
        {
            return BadRequest(new { message = "At least one slot must be provided." });
        }

        int hospitalId;
        if (User.IsAdmin())
        {
            var resolved = dto.HospitalId ?? User.GetHospitalId();
            if (!resolved.HasValue || resolved.Value <= 0)
            {
                return BadRequest(new { message = "Admin must provide a valid HospitalId." });
            }
            hospitalId = resolved.Value;
        }
        else
        {
            var callerHospitalId = User.GetHospitalId();
            if (!callerHospitalId.HasValue)
            {
                return Forbid();
            }

            if (dto.HospitalId.HasValue && dto.HospitalId.Value != callerHospitalId.Value)
            {
                return Forbid();
            }

            hospitalId = callerHospitalId.Value;
        }

        var hospital = await HospitalRepo.GetByIdAsync(hospitalId, ct);
        if (hospital is null)
        {
            return NotFound(new { message = $"Hospital with ID {hospitalId} was not found." });
        }

        var now = DateTime.UtcNow;
        var existingSlots = await SlotRepo.FindAsync(s => s.HospitalId == hospitalId, ct);
        var created = new List<AppointmentSlot>();
        foreach (var item in dto.Slots)
        {
            if (item.SlotStartUtc <= now)
            {
                return BadRequest(new { message = "SlotStartUtc must be in the future." });
            }

            if (item.SlotEndUtc <= item.SlotStartUtc)
            {
                return BadRequest(new { message = "SlotEndUtc must be greater than SlotStartUtc." });
            }

            var overlapsExisting = existingSlots.Any(s => item.SlotStartUtc < s.SlotEndUtc && item.SlotEndUtc > s.SlotStartUtc)
                                || created.Any(s => item.SlotStartUtc < s.SlotEndUtc && item.SlotEndUtc > s.SlotStartUtc);
            if (overlapsExisting)
            {
                return Conflict(new { message = "One or more slots overlap with an existing appointment slot." });
            }

            var slot = new AppointmentSlot
            {
                HospitalId = hospitalId,
                SlotStartUtc = item.SlotStartUtc,
                SlotEndUtc = item.SlotEndUtc,
                IsBooked = false
            };

            await SlotRepo.AddAsync(slot, ct);
            created.Add(slot);
        }

        await unitOfWork.CompleteAsync(ct);

        var result = created
            .Select(s => MapToDto(s, hospital.Name))
            .ToList();

        return Ok(result);
    }

    /// <summary>
    /// Updates the time window of an unbooked appointment slot belonging to the caller's hospital.
    /// </summary>
    [HttpPut("{id:int}")]
    [Authorize(Roles = AppRoles.HospitalStaffOrAdmin)]
    public async Task<ActionResult<AppointmentSlotDto>> UpdateSlot(
        int id,
        [FromBody] UpdateAppointmentSlotDto dto,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (dto.SlotStartUtc <= DateTime.UtcNow)
        {
            return BadRequest(new { message = "SlotStartUtc must be in the future." });
        }

        if (dto.SlotEndUtc <= dto.SlotStartUtc)
        {
            return BadRequest(new { message = "SlotEndUtc must be greater than SlotStartUtc." });
        }

        var slot = await SlotRepo.GetByIdAsync(id, ct);
        if (slot is null)
        {
            return NotFound(new { message = $"Appointment slot with ID {id} was not found." });
        }

        if (!EnsureHospitalAuthorization(slot.HospitalId, out var errorResult))
        {
            return errorResult!;
        }

        if (slot.IsBooked)
        {
            return BadRequest(new { message = "Cannot edit an already booked appointment slot." });
        }

        var siblingSlots = await SlotRepo.FindAsync(s => s.HospitalId == slot.HospitalId && s.Id != id, ct);
        if (siblingSlots.Any(s => dto.SlotStartUtc < s.SlotEndUtc && dto.SlotEndUtc > s.SlotStartUtc))
        {
            return Conflict(new { message = "Updated slot time overlaps with an existing appointment slot." });
        }

        slot.SlotStartUtc = dto.SlotStartUtc;
        slot.SlotEndUtc = dto.SlotEndUtc;
        SlotRepo.Update(slot);
        await unitOfWork.CompleteAsync(ct);

        var hospital = await HospitalRepo.GetByIdAsync(slot.HospitalId, ct);
        return Ok(MapToDto(slot, hospital?.Name ?? "Unknown Hospital"));
    }

    /// <summary>
    /// Cancels (soft-deletes) an unbooked appointment slot belonging to the caller's hospital.
    /// </summary>
    [HttpDelete("{id:int}")]
    [Authorize(Roles = AppRoles.HospitalStaffOrAdmin)]
    public async Task<IActionResult> DeleteSlot(int id, CancellationToken ct)
    {
        var slot = await SlotRepo.GetByIdAsync(id, ct);
        if (slot is null)
        {
            return NotFound(new { message = $"Appointment slot with ID {id} was not found." });
        }

        if (!EnsureHospitalAuthorization(slot.HospitalId, out var errorResult))
        {
            return errorResult!;
        }

        if (slot.IsBooked)
        {
            return BadRequest(new { message = "Cannot delete an already booked appointment slot." });
        }

        SlotRepo.Delete(slot);
        await unitOfWork.CompleteAsync(ct);
        return NoContent();
    }

    /// <summary>
    /// Retrieves all appointment slots for the authenticated staff member's hospital.
    /// </summary>
    [HttpGet("my-hospital")]
    [Authorize(Roles = AppRoles.HospitalStaffOrAdmin)]
    public async Task<ActionResult<IReadOnlyList<AppointmentSlotDto>>> GetMyHospitalSlots(CancellationToken ct)
    {
        var callerHospitalId = User.GetHospitalId();
        if (!callerHospitalId.HasValue)
        {
            return Forbid();
        }

        var hospital = await HospitalRepo.GetByIdAsync(callerHospitalId.Value, ct);
        if (hospital is null)
        {
            return NotFound(new { message = $"Hospital with ID {callerHospitalId.Value} was not found." });
        }

        var slots = await SlotRepo.FindAsync(s => s.HospitalId == callerHospitalId.Value, ct);
        var result = slots
            .OrderBy(s => s.SlotStartUtc)
            .Select(s => MapToDto(s, hospital.Name))
            .ToList();

        return Ok(result);
    }

    /// <summary>
    /// Retrieves unbooked future appointment slots for a specific hospital.
    /// </summary>
    [HttpGet("hospital/{hospitalId:int}/available")]
    public async Task<ActionResult<IReadOnlyList<AppointmentSlotDto>>> GetAvailableSlots(
        int hospitalId,
        CancellationToken ct)
    {
        var hospital = await HospitalRepo.GetByIdAsync(hospitalId, ct);
        if (hospital is null)
        {
            return NotFound(new { message = $"Hospital with ID {hospitalId} was not found." });
        }

        var now = DateTime.UtcNow;
        var slots = await SlotRepo.FindAsync(
            s => s.HospitalId == hospitalId && !s.IsBooked && s.SlotStartUtc > now,
            ct);

        var result = slots
            .OrderBy(s => s.SlotStartUtc)
            .Select(s => MapToDto(s, hospital.Name))
            .ToList();

        return Ok(result);
    }

    /// <summary>
    /// Books an available appointment slot for the authenticated donor.
    /// </summary>
    [HttpPost("{id:int}/book")]
    public async Task<ActionResult<AppointmentSlotDto>> BookSlot(
        int id,
        [FromBody] BookAppointmentSlotDto? dto,
        CancellationToken ct)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        var donor = await UserRepo.GetByIdAsync(currentUserId.Value, ct);
        if (donor is null)
        {
            return Unauthorized(new { message = $"User with ID {currentUserId.Value} does not exist." });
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

        await unitOfWork.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            var slot = await SlotRepo.GetByIdAsync(id, ct);
            if (slot is null)
            {
                await unitOfWork.RollbackTransactionAsync(ct);
                return NotFound(new { message = $"Appointment slot with ID {id} was not found." });
            }

            if (slot.IsBooked)
            {
                await unitOfWork.RollbackTransactionAsync(ct);
                return Conflict(new { message = $"Appointment slot {id} has already been booked." });
            }

            if (slot.SlotStartUtc <= DateTime.UtcNow)
            {
                await unitOfWork.RollbackTransactionAsync(ct);
                return BadRequest(new { message = $"Appointment slot {id} is in the past and cannot be booked." });
            }

            var nowUtc = DateTime.UtcNow;
            var donorBookedSlots = await SlotRepo.FindAsync(
                s => s.IsBooked &&
                     s.DonorUserId == currentUserId.Value &&
                     s.SlotEndUtc > nowUtc,
                ct);
            if (donorBookedSlots.Any())
            {
                await unitOfWork.RollbackTransactionAsync(ct);
                return Conflict(new { message = "You already have an active future appointment booking." });
            }

            slot.IsBooked = true;
            slot.DonorUserId = currentUserId.Value;
            slot.DonorName = string.IsNullOrWhiteSpace(dto?.DonorName) ? donor.FullName : dto.DonorName.Trim();
            slot.DonorPhone = string.IsNullOrWhiteSpace(dto?.DonorPhone) ? donor.PhoneNumber : dto.DonorPhone.Trim();
            slot.BookedAtUtc = DateTime.UtcNow;

            SlotRepo.Update(slot);
            await unitOfWork.CompleteAsync(ct);
            await unitOfWork.CommitTransactionAsync(ct);

            var hospital = await HospitalRepo.GetByIdAsync(slot.HospitalId, ct);
            return Ok(MapToDto(slot, hospital?.Name ?? "Unknown Hospital"));
        }
        catch
        {
            await unitOfWork.RollbackTransactionAsync(ct);
            throw;
        }
    }

    /// <summary>
    /// Cancels the authenticated donor's own booking on an appointment slot.
    /// </summary>
    [HttpDelete("{id:int}/book")]
    public async Task<IActionResult> CancelBooking(int id, CancellationToken ct)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        var slot = await SlotRepo.GetByIdAsync(id, ct);
        if (slot is null)
        {
            return NotFound(new { message = $"Appointment slot with ID {id} was not found." });
        }

        if (!slot.IsBooked)
        {
            return BadRequest(new { message = $"Appointment slot {id} is not currently booked." });
        }

        // Guard: a donor who already donated at this slot cannot cancel the booking afterwards.
        var recordedDonation = await DonationRepo.FindAsync(d => d.AppointmentSlotId == id, ct);
        if (recordedDonation.Count > 0)
        {
            return BadRequest(new { message = $"Appointment slot {id} has already been used for a donation and cannot be cancelled." });
        }

        if (slot.DonorUserId != currentUserId.Value)
        {
            return Forbid();
        }

        slot.IsBooked = false;
        slot.DonorUserId = null;
        slot.DonorName = null;
        slot.DonorPhone = null;
        slot.BookedAtUtc = null;

        SlotRepo.Update(slot);
        await unitOfWork.CompleteAsync(ct);
        return NoContent();
    }

    /// <summary>
    /// Confirms donor arrival for a booked slot, records a completed BloodDonation,
    /// and updates the hospital's blood inventory using the shared verification credit logic.
    /// </summary>
    [HttpPost("{id:int}/confirm-arrival")]
    [Authorize(Roles = AppRoles.HospitalStaffOrAdmin)]
    public async Task<ActionResult<DonationResponseDto>> ConfirmArrival(
        int id,
        [FromBody] ConfirmSlotArrivalDto? dto,
        CancellationToken ct)
    {
        await unitOfWork.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        BloodDonation donation;
        try
        {
            var slot = await SlotRepo.GetByIdAsync(id, ct);
            if (slot is null)
            {
                await unitOfWork.RollbackTransactionAsync(ct);
                return NotFound(new { message = $"Appointment slot with ID {id} was not found." });
            }

            if (!EnsureHospitalAuthorization(slot.HospitalId, out var errorResult))
            {
                await unitOfWork.RollbackTransactionAsync(ct);
                return errorResult!;
            }

            if (!slot.IsBooked || !slot.DonorUserId.HasValue)
            {
                await unitOfWork.RollbackTransactionAsync(ct);
                return BadRequest(new { message = $"Appointment slot {id} does not have an active registered donor booking." });
            }

            // Guard: a slot can only produce one donation record, however many times the button is pressed.
            var alreadyConfirmed = await DonationRepo.FindAsync(d => d.AppointmentSlotId == id, ct);
            if (alreadyConfirmed.Count > 0)
            {
                await unitOfWork.RollbackTransactionAsync(ct);
                return Conflict(new { message = $"Appointment slot {id} has already been confirmed and recorded as a donation." });
            }

            var donor = await UserRepo.GetByIdAsync(slot.DonorUserId.Value, ct);
            if (donor is null)
            {
                await unitOfWork.RollbackTransactionAsync(ct);
                return NotFound(new { message = $"Donor with ID {slot.DonorUserId.Value} was not found." });
            }

            var eligibility = await eligibilityService.GetEligibilityDetailsAsync(donor.Id, ct);
            if (!eligibility.IsEligible)
            {
                await unitOfWork.RollbackTransactionAsync(ct);
                return BadRequest(new
                {
                    message = eligibility.ReasonMessage,
                    nextEligibleDate = eligibility.NextEligibleDate,
                    daysRemaining = eligibility.DaysRemaining
                });
            }

            var rawBloodType = !string.IsNullOrWhiteSpace(dto?.BloodType)
                ? dto.BloodType.Trim()
                : (!string.IsNullOrWhiteSpace(donor.BloodType) ? donor.BloodType.Trim() : null);

            if (string.IsNullOrWhiteSpace(rawBloodType))
            {
                await unitOfWork.RollbackTransactionAsync(ct);
                return BadRequest(new { message = "Blood type is required to confirm arrival." });
            }

            if (!BloodTypes.IsValid(rawBloodType))
            {
                await unitOfWork.RollbackTransactionAsync(ct);
                return BadRequest(new { message = $"Invalid blood type '{rawBloodType}'." });
            }

            var bloodType = BloodTypes.Normalize(rawBloodType);
            var units = dto is not null && dto.UnitsDonated > 0 ? dto.UnitsDonated : 1;
            var now = DateTime.UtcNow;

            donation = new BloodDonation
            {
                UserId = donor.Id,
                AppointmentSlotId = slot.Id,
                BloodType = bloodType,
                UnitsDonated = units,
                DonationDate = now,
                Status = DonationStatuses.Completed,
                IsVerifiedByHospital = true,
                VerifiedAt = now,
                VerifiedByHospitalId = slot.HospitalId,
                Notes = dto?.Notes
            };

            await DonationRepo.AddAsync(donation, ct);

            donor.LastDonationDate = now;
            UserRepo.Update(donor);

            await unitOfWork.CompleteAsync(ct);

            await bloodInventoryService.TryCreditVerifiedDonationAsync(
                slot.HospitalId,
                donation.BloodType,
                donation.UnitsDonated,
                donation.Id,
                ct);

            await unitOfWork.CommitTransactionAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is not null)
        {
            await unitOfWork.RollbackTransactionAsync(ct);
            return Conflict(new { message = "The donation could not be confirmed because another request changed the linked records. Retry the confirmation." });
        }
        catch
        {
            await unitOfWork.RollbackTransactionAsync(ct);
            throw;
        }

        return Ok(new DonationResponseDto(
            donation.Id,
            donation.DonationRequestId ?? 0,
            donation.UserId,
            donation.DonationDate,
            donation.Notes,
            donation.BloodType,
            donation.Status,
            donation.IsVerifiedByHospital,
            donation.VerifiedAt,
            donation.VerifiedByHospitalId
        ));
    }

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

    private static AppointmentSlotDto MapToDto(AppointmentSlot s, string hospitalName) =>
        new(
            s.Id,
            s.HospitalId,
            hospitalName,
            s.SlotStartUtc,
            s.SlotEndUtc,
            s.IsBooked,
            s.DonorUserId,
            s.DonorName,
            s.DonorPhone,
            s.BookedAtUtc
        );
}
