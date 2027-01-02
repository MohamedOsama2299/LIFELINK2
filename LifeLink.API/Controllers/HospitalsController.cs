using LifeLink.API.Extensions;
using LifeLink.Core.Common;
using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;
using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace LifeLink.API.Controllers;
[ApiController]
[Route("api/[controller]")]
public class HospitalsController(
    IUnitOfWork unitOfWork,
    ILocationService locationService,
    IGeocodingService geocodingService) : ControllerBase
{
    private IGenericRepository<Hospital> HospitalRepo => unitOfWork.Repository<Hospital>();

    /// <summary>
    /// Registers a new hospital or blood bank. Admin-only.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpPost]
    public async Task<ActionResult<HospitalResponseDto>> Create(
        [FromBody] CreateHospitalDto dto,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var address = dto.Address?.Trim() ?? string.Empty;
        var city = dto.City?.Trim() ?? string.Empty;

        double? resolvedLat = dto.Latitude;
        double? resolvedLon = dto.Longitude;
        if (!resolvedLat.HasValue || !resolvedLon.HasValue)
        {
            var (geoLat, geoLon) = await geocodingService.GeocodeAsync(address, city, ct);
            resolvedLat ??= geoLat;
            resolvedLon ??= geoLon;
        }

        var status = "Approved";
        if (!string.IsNullOrWhiteSpace(dto.Status))
        {
            status = dto.Status.Trim().ToLowerInvariant() switch
            {
                "active" or "approved" => "Approved",
                "inactive" or "disabled" => "Disabled",
                "pending" => "Pending",
                _ => string.Empty
            };
            if (string.IsNullOrEmpty(status))
            {
                return BadRequest(new { message = $"Invalid hospital status '{dto.Status}'." });
            }
        }
        else if (dto.IsActive.HasValue)
        {
            status = dto.IsActive.Value ? "Approved" : "Disabled";
        }

        var hospitalId = await GenerateUniqueHospitalIdAsync(ct);

        var hospital = new Hospital
        {
            Id = hospitalId,
            Name = dto.Name?.Trim() ?? string.Empty,
            City = city,
            Address = address,
            PhoneNumber = dto.PhoneNumber?.Trim() ?? string.Empty,
            Email = dto.Email?.Trim() ?? string.Empty,
            Status = status,
            Latitude = resolvedLat ?? 0,
            Longitude = resolvedLon ?? 0
        };

        await HospitalRepo.AddAsync(hospital, ct);
        await unitOfWork.CompleteAsync(ct);

        var response = MapToResponseDto(hospital);
        return CreatedAtAction(nameof(GetById), new { id = hospital.Id }, response);
    }

    private async Task<int> GenerateUniqueHospitalIdAsync(CancellationToken ct)
    {
        const int maxAttempts = 20;
        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            var candidateId = Random.Shared.Next(100000, 1000000);
            var exists = await HospitalRepo.Query()
                .IgnoreQueryFilters()
                .AnyAsync(h => h.Id == candidateId, ct);
            if (!exists)
            {
                return candidateId;
            }
        }

        throw new InvalidOperationException("Unable to generate a unique 6-digit hospital ID after multiple attempts.");
    }

    /// <summary>
    /// Retrieves all registered hospitals (automatically filtered for non-deleted records).
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<IEnumerable<HospitalResponseDto>>> GetAll(CancellationToken ct)
    {
        var hospitals = await HospitalRepo.GetAllAsync(ct);
        var result = hospitals.Select(MapToResponseDto);
        return Ok(result);
    }

    /// <summary>
    /// Retrieves a hospital by its ID.
    /// </summary>
    [HttpGet("{id:int}")]
    public async Task<ActionResult<HospitalResponseDto>> GetById(int id, CancellationToken ct)
    {
        var hospital = await HospitalRepo.GetByIdAsync(id, ct);
        if (hospital is null)
        {
            return NotFound(new { message = $"Hospital with ID {id} was not found." });
        }

        return Ok(MapToResponseDto(hospital));
    }

    /// <summary>
    /// Finds hospitals within a specified radius (in km) from given coordinates.
    /// Ordered from closest to farthest.
    /// </summary>
    /// <param name="latitude">Target latitude.</param>
    /// <param name="longitude">Target longitude.</param>
    /// <param name="maxDistanceKm">Search radius in kilometers (defaults to 15.0 km).</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpGet("nearby")]
    public async Task<ActionResult<IEnumerable<NearbyHospitalDto>>> GetNearby(
        [FromQuery] double latitude,
        [FromQuery] double longitude,
        [FromQuery] double maxDistanceKm = 15.0,
        CancellationToken ct = default)
    {
        var hospitals = await HospitalRepo.GetAllAsync(ct);

        var nearbyHospitals = hospitals
            .Select(h => new
            {
                Hospital = h,
                DistanceKm = locationService.CalculateDistanceInKm(
                    latitude,
                    longitude,
                    h.Latitude,
                    h.Longitude)
            })
            .Where(x => x.DistanceKm <= maxDistanceKm)
            .OrderBy(x => x.DistanceKm)
            .Select(x => new NearbyHospitalDto(
                x.Hospital.Id,
                x.Hospital.Name,
                x.Hospital.Address,
                x.Hospital.PhoneNumber,
                x.Hospital.Latitude,
                x.Hospital.Longitude,
                x.DistanceKm,
                x.Hospital.CreatedAt
            ))
            .ToList();

        return Ok(nearbyHospitals);
    }

    /// <summary>
    /// Officially documents that the hospital received the blood unit from a completed donation,
    /// and automatically increments the hospital's blood stock for that blood group.
    /// Authorized: Hospital staff, Admin.
    /// </summary>
    /// <param name="id">Blood donation ID.</param>
    /// <param name="dto">Optional receipt verification notes.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpPost("donations/{id:int}/verify-receipt")]
    [Authorize(Roles = AppRoles.HospitalStaffOrAdmin)]
    public async Task<ActionResult<DonationResponseDto>> VerifyReceipt(
        int id,
        [FromBody] VerifyReceiptDto? dto,
        [FromServices] IBloodInventoryService bloodInventoryService,
        CancellationToken ct)
    {
        var donationRepo = unitOfWork.Repository<BloodDonation>();
        var donation = await donationRepo.GetByIdAsync(id, ct);
        if (donation is null)
        {
            return NotFound(new { message = $"Blood donation with ID {id} was not found." });
        }

        if (donation.IsVerifiedByHospital)
        {
            return BadRequest(new { message = $"Blood donation with ID {id} is already verified as received by hospital on {donation.VerifiedAt:yyyy-MM-dd HH:mm}." });
        }

        DonationRequest? linkedRequest = donation.DonationRequestId.HasValue
            ? await unitOfWork.Repository<DonationRequest>().GetByIdAsync(donation.DonationRequestId.Value, ct)
            : null;

        // Determine verifying hospital
        int hospitalId;
        if (User.IsAdmin())
        {
            var resolvedHospitalId = linkedRequest?.HospitalId ?? donation.TargetHospitalId;
            if (!resolvedHospitalId.HasValue)
            {
                return BadRequest(new
                {
                    message = "Cannot determine the target hospital for this donation. " +
                              "Assign a hospital to the linked request or specify a target hospital before verifying receipt."
                });
            }

            hospitalId = resolvedHospitalId.Value;
        }
        else
        {
            var callerHospitalId = User.GetHospitalId();
            var matchesRequest = linkedRequest is not null && linkedRequest.HospitalId == callerHospitalId;
            var matchesTarget = linkedRequest is null && donation.TargetHospitalId == callerHospitalId;

            if (!callerHospitalId.HasValue || (!matchesRequest && !matchesTarget))
            {
                return Forbid();
            }

            hospitalId = callerHospitalId.Value;
        }

        var hospital = await HospitalRepo.GetByIdAsync(hospitalId, ct);
        if (hospital is null)
        {
            return BadRequest(new { message = $"Hospital with ID {hospitalId} does not exist." });
        }

        var now = DateTime.UtcNow;
        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            // Mark receipt verified
            donation.IsVerifiedByHospital = true;
            if (DonationStatuses.IsActive(donation.Status))
            {
                donation.Status = DonationStatuses.Completed;
            }
            donation.VerifiedAt = now;
            donation.VerifiedByHospitalId = hospitalId;
            if (!string.IsNullOrWhiteSpace(dto?.Notes))
            {
                donation.Notes = string.IsNullOrWhiteSpace(donation.Notes)
                    ? dto.Notes
                    : $"{donation.Notes} | Verification note: {dto.Notes}";
            }

            donationRepo.Update(donation);

            // Update donor LastDonationDate for 90-day cooldown consistency
            var userRepo = unitOfWork.Repository<User>();
            var donor = await userRepo.GetByIdAsync(donation.UserId, ct);
            if (donor is not null)
            {
                donor.LastDonationDate = now;
                userRepo.Update(donor);
            }

            // Mark linked DonationRequest fulfilled when verified
            if (linkedRequest is not null && !linkedRequest.IsFulfilled && !linkedRequest.IsCancelled)
            {
                linkedRequest.IsFulfilled = true;
                linkedRequest.Status = "Fulfilled";
                linkedRequest.CompletedAt = now;
                unitOfWork.Repository<DonationRequest>().Update(linkedRequest);
            }

            await unitOfWork.CompleteAsync(ct);

            // TODO: Confirm max donation units with domain/medical lead
            if (donation.UnitsDonated < 1 || donation.UnitsDonated > 10)
            {
                await unitOfWork.RollbackTransactionAsync(ct);
                return BadRequest(new { message = $"Donation units ({donation.UnitsDonated}) must be between 1 and 10." });
            }

            // Credit hospital blood inventory inside the same transaction
            await bloodInventoryService.TryCreditVerifiedDonationAsync(
                hospitalId,
                donation.BloodType,
                donation.UnitsDonated,
                donation.Id,
                ct);

            await unitOfWork.CommitTransactionAsync(ct);
        }
        catch
        {
            await unitOfWork.RollbackTransactionAsync(ct);
            throw;
        }

        var response = new DonationResponseDto(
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
        );

        return Ok(response);
    }

    /// <summary>
    /// Directly assigns a donation request to a specific hospital.
    /// Authorized: Hospital staff, Admin.
    /// </summary>
    /// <param name="requestId">Donation request identifier.</param>
    /// <param name="dto">Hospital assignment payload.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpPost("requests/{requestId:int}/assign")]
    [Authorize(Roles = AppRoles.HospitalStaffOrAdmin)]
    public async Task<ActionResult<DonationRequestResponseDto>> AssignRequestToHospital(
        int requestId,
        [FromBody] AssignHospitalDto dto,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dto);

        int? callerHospitalId = null;
        if (!User.IsAdmin())
        {
            callerHospitalId = User.GetHospitalId();
            if (!callerHospitalId.HasValue || dto.HospitalId != callerHospitalId.Value)
            {
                return Forbid();
            }
        }

        var requestRepo = unitOfWork.Repository<DonationRequest>();
        var request = await requestRepo.GetByIdAsync(requestId, ct);
        if (request is null)
        {
            return NotFound(new { message = $"Donation request with ID {requestId} was not found." });
        }

        if (!User.IsAdmin() && request.HospitalId.HasValue && request.HospitalId.Value != callerHospitalId!.Value)
        {
            return Forbid();
        }

        var hospital = await HospitalRepo.GetByIdAsync(dto.HospitalId, ct);
        if (hospital is null)
        {
            return NotFound(new { message = $"Hospital with ID {dto.HospitalId} was not found." });
        }

        request.HospitalId = hospital.Id;
        request.HospitalName = hospital.Name;
        if (!string.IsNullOrWhiteSpace(dto.Notes))
        {
            request.Notes = string.IsNullOrWhiteSpace(request.Notes)
                ? dto.Notes
                : $"{request.Notes} | Hospital assignment: {dto.Notes}";
        }

        requestRepo.Update(request);
        await unitOfWork.CompleteAsync(ct);

        var response = new DonationRequestResponseDto(
            request.Id,
            request.UserId,
            request.PatientName,
            request.BloodType,
            request.HospitalId,
            request.UrgencyLevel,
            request.IsFulfilled,
            request.IsExchange,
            request.IsCancelled,
            request.Latitude,
            request.Longitude,
            request.CreatedAt,
            request.ExpiresAt,
            request.Status,
            request.UnitsNeeded,
            request.Notes
        );

        return Ok(response);
    }

    private static HospitalResponseDto MapToResponseDto(Hospital h) =>
        new(
            h.Id,
            h.Name,
            h.Address,
            h.PhoneNumber,
            h.Latitude,
            h.Longitude,
            h.CreatedAt
        );
}
