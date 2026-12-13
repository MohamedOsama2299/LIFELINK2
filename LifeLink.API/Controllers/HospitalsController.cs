using LifeLink.API.Extensions;
using LifeLink.Core.Common;
using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;
using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace LifeLink.API.Controllers;
[ApiController]
[Route("api/[controller]")]
public class HospitalsController(IUnitOfWork unitOfWork, ILocationService locationService) : ControllerBase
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

        if (string.IsNullOrWhiteSpace(dto.Name))
        {
            return BadRequest(new { message = "Hospital name is required." });
        }

        var hospital = new Hospital
        {
            Name = dto.Name.Trim(),
            Address = dto.Address.Trim(),
            PhoneNumber = dto.PhoneNumber.Trim(),
            Email = dto.Email?.Trim() ?? string.Empty,
            Latitude = dto.Latitude,
            Longitude = dto.Longitude
        };

        await HospitalRepo.AddAsync(hospital, ct);
        await unitOfWork.CompleteAsync(ct);

        var response = MapToResponseDto(hospital);
        return CreatedAtAction(nameof(GetById), new { id = hospital.Id }, response);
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
            // Admin must have an explicit hospital resolved from the linked request.
            // We do NOT silently fall back to a hardcoded ID to avoid misassigning inventory.
            if (!donation.DonationRequestId.HasValue)
            {
                return BadRequest(new
                {
                    message = "Cannot determine the target hospital for a standalone donation. " +
                              "Please provide the HospitalId explicitly or link this donation to a request."
                });
            }

            if (linkedRequest?.HospitalId is null)
            {
                return BadRequest(new
                {
                    message = $"The linked donation request (#{donation.DonationRequestId.Value}) has no associated hospital. " +
                              "Assign a hospital to the request before verifying receipt."
                });
            }

            hospitalId = linkedRequest.HospitalId.Value;
        }
        else
        {
            var callerHospitalId = User.GetHospitalId();
            if (!callerHospitalId.HasValue || linkedRequest?.HospitalId != callerHospitalId.Value)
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

        // Mark receipt verified
        donation.IsVerifiedByHospital = true;
        if (donation.Status == "Pending") donation.Status = "Completed";
        donation.VerifiedAt = DateTime.UtcNow;
        donation.VerifiedByHospitalId = hospitalId;
        if (!string.IsNullOrWhiteSpace(dto?.Notes))
        {
            donation.Notes = string.IsNullOrWhiteSpace(donation.Notes)
                ? dto.Notes
                : $"{donation.Notes} | Verification note: {dto.Notes}";
        }

        donationRepo.Update(donation);
        await unitOfWork.CompleteAsync(ct);

        // Automatically update the hospital's blood inventory
        await bloodInventoryService.TryCreditVerifiedDonationAsync(
            hospitalId,
            donation.BloodType,
            donation.UnitsDonated,
            donation.Id,
            ct);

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
