using LifeLink.API.Extensions;
using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;
using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace LifeLink.API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class UsersController(IUnitOfWork unitOfWork, ILocationService locationService, IPasswordHasher<User> passwordHasher) : ControllerBase
{
    private IGenericRepository<User> UserRepo => unitOfWork.Repository<User>();

    /// <summary>
    /// Retrieves all active users (automatically filtered for non-deleted records).
    /// Admin-only: returns full PII including NationalId and MedicalHistory.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpGet]
    public async Task<ActionResult<IEnumerable<UserResponseDto>>> GetAll(CancellationToken ct)
    {
        var users = await UserRepo.GetAllAsync(ct);

        var result = users.Select(u => new UserResponseDto(
            u.Id,
            u.FullName,
            u.Email,
            u.PhoneNumber,
            u.BloodType,
            u.DateOfBirth,
            u.Address,
            u.Latitude,
            u.Longitude,
            u.CreatedAt,
            u.Role,
            u.HospitalId,
            u.IsActive,
            u.MedicalHistory,
            u.Gender,
            u.NationalId
        ));

        return Ok(result);
    }

    /// <summary>
    /// Retrieves a user by their ID. Admin-only: returns full PII.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpGet("{id:int}")]
    public async Task<ActionResult<UserResponseDto>> GetById(int id, CancellationToken ct)
    {
        var user = await UserRepo.GetByIdAsync(id, ct);
        if (user is null)
        {
            return NotFound(new { message = $"User with ID {id} not found." });
        }

        return Ok(new UserResponseDto(
            user.Id,
            user.FullName,
            user.Email,
            user.PhoneNumber,
            user.BloodType,
            user.DateOfBirth,
            user.Address,
            user.Latitude,
            user.Longitude,
            user.CreatedAt,
            user.Role,
            user.HospitalId,
            user.IsActive,
            user.MedicalHistory,
            user.Gender,
            user.NationalId
        ));
    }

    /// <summary>
    /// Searches for registered blood donors within a specified radius (in kilometers) of a coordinate.
    /// Results are filtered by distance and ordered from closest to farthest.
    /// </summary>
    /// <param name="latitude">Target latitude (e.g., hospital or emergency location).</param>
    /// <param name="longitude">Target longitude (e.g., hospital or emergency location).</param>
    /// <param name="bloodType">Optional blood type filter (e.g. "O+", "A-"). If omitted, all blood types are searched.</param>
    /// <param name="maxDistanceKm">Maximum distance radius in kilometers (defaults to 15.0 km).</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpGet("nearby-donors")]
    public async Task<ActionResult<IEnumerable<NearbyDonorDto>>> GetNearbyDonors(
        [FromQuery] decimal latitude,
        [FromQuery] decimal longitude,
        [FromQuery] string? bloodType = null,
        [FromQuery] double maxDistanceKm = 15.0,
        CancellationToken ct = default)
    {
        if (!User.IsAdmin() && !User.IsHospitalStaff())
        {
            var callerId = User.GetUserId();
            if (!callerId.HasValue)
            {
                return Forbid();
            }

            var activeRequests = await unitOfWork.Repository<DonationRequest>().FindAsync(
                r => r.UserId == callerId.Value &&
                     !r.IsCancelled &&
                     !r.IsFulfilled &&
                     r.Status != "Cancelled" &&
                     r.Status != "Fulfilled",
                ct);

            if (!activeRequests.Any())
            {
                return Forbid();
            }
        }

        // Fetch donors with recorded coordinates and optional blood type match
        var donors = await UserRepo.FindAsync(
            u => u.Latitude.HasValue && u.Longitude.HasValue &&
                 (string.IsNullOrEmpty(bloodType) || u.BloodType == bloodType),
            ct);

        var nearbyDonors = donors
            .Select(u => new
            {
                Donor = u,
                DistanceKm = locationService.CalculateDistanceInKm(
                    latitude,
                    longitude,
                    u.Latitude!.Value,
                    u.Longitude!.Value)
            })
            .Where(x => x.DistanceKm <= maxDistanceKm)
            .OrderBy(x => x.DistanceKm)
            .Select(x => new NearbyDonorDto(
                x.Donor.Id,
                x.Donor.FullName,
                x.Donor.Email,
                x.Donor.PhoneNumber,
                x.Donor.BloodType,
                x.Donor.Address,
                x.Donor.Latitude!.Value,
                x.Donor.Longitude!.Value,
                x.DistanceKm
            ))
            .ToList();

        return Ok(nearbyDonors);
    }

    /// <summary>
    /// Creates a new user record. Admin-only: bypasses the normal self-registration
    /// flow (AuthController) and allows arbitrary role assignment.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpPost]
    public async Task<ActionResult<UserResponseDto>> Create([FromBody] CreateUserDto dto, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(dto.PasswordHash))
        {
            return BadRequest(new { message = "Password is required." });
        }

        var user = new User
        {
            FullName = dto.FullName,
            Email = dto.Email,
            PhoneNumber = dto.PhoneNumber,
            BloodType = dto.BloodType,
            DateOfBirth = dto.DateOfBirth,
            Address = dto.Address,
            Latitude = dto.Latitude,
            Longitude = dto.Longitude,
            Role = dto.Role ?? "Donor",
            HospitalId = dto.HospitalId,
            MedicalHistory = dto.MedicalHistory,
            Gender = dto.Gender,
            NationalId = dto.NationalId?.Trim() ?? string.Empty
        };

        user.PasswordHash = passwordHasher.HashPassword(user, dto.PasswordHash);

        await UserRepo.AddAsync(user, ct);
        await unitOfWork.CompleteAsync(ct);

        var response = new UserResponseDto(
            user.Id,
            user.FullName,
            user.Email,
            user.PhoneNumber,
            user.BloodType,
            user.DateOfBirth,
            user.Address,
            user.Latitude,
            user.Longitude,
            user.CreatedAt,
            user.Role,
            user.HospitalId,
            user.IsActive,
            user.MedicalHistory,
            user.Gender,
            user.NationalId
        );

        return CreatedAtAction(nameof(GetById), new { id = user.Id }, response);
    }

    /// <summary>
    /// Checks a donor's blood donation eligibility based on the 90-day cooldown period and medical history.
    /// </summary>
    [HttpGet("{id:int}/eligibility")]
    public async Task<ActionResult<DonorEligibilityDto>> CheckEligibility(int id, CancellationToken ct)
    {
        var user = await UserRepo.GetByIdAsync(id, ct);
        if (user is null)
        {
            return NotFound(new { message = $"User with ID {id} not found." });
        }

        var donationRepo = unitOfWork.Repository<BloodDonation>();
        var donations = await donationRepo.FindAsync(
            d => d.UserId == id && d.Status == "Completed",
            ct);

        var lastDonation = donations.OrderByDescending(d => d.DonationDate).FirstOrDefault();
        var now = DateTime.UtcNow;

        int? daysSince = null;
        int? daysRemaining = null;
        DateTime? nextEligibleDate = null;
        var isEligibleByDate = true;
        var statusMessage = "Eligible to donate blood.";

        if (lastDonation is not null)
        {
            daysSince = (int)(now - lastDonation.DonationDate).TotalDays;
            if (daysSince < 90)
            {
                isEligibleByDate = false;
                daysRemaining = 90 - daysSince.Value;
                nextEligibleDate = lastDonation.DonationDate.AddDays(90);
                statusMessage = $"Ineligible: Must wait at least 90 days between donations. {daysRemaining} days remaining until eligible on {nextEligibleDate:yyyy-MM-dd}.";
            }
        }

        // Check medical blocker
        var hasMedicalBlocker = !string.IsNullOrWhiteSpace(user.MedicalHistory) &&
            (user.MedicalHistory.Contains("ineligible", StringComparison.OrdinalIgnoreCase) ||
             user.MedicalHistory.Contains("chronic", StringComparison.OrdinalIgnoreCase) ||
             user.MedicalHistory.Contains("hepatitis", StringComparison.OrdinalIgnoreCase) ||
             user.MedicalHistory.Contains("hiv", StringComparison.OrdinalIgnoreCase) ||
             user.MedicalHistory.Contains("blocker", StringComparison.OrdinalIgnoreCase));

        if (hasMedicalBlocker)
        {
            statusMessage = "Ineligible due to recorded medical conditions or health restrictions.";
        }

        if (!user.IsActive)
        {
            statusMessage = "User account is currently deactivated.";
        }

        var overallEligible = isEligibleByDate && !hasMedicalBlocker && user.IsActive;

        return Ok(new DonorEligibilityDto(
            UserId: user.Id,
            FullName: user.FullName,
            BloodType: user.BloodType,
            IsEligible: overallEligible,
            DaysSinceLastDonation: daysSince,
            DaysRemainingUntilEligible: daysRemaining,
            LastDonationDate: lastDonation?.DonationDate,
            NextEligibleDate: nextEligibleDate,
            StatusMessage: statusMessage,
            MedicalHistory: user.MedicalHistory,
            HasMedicalBlocker: hasMedicalBlocker
        ));
    }

    /// <summary>
    /// Updates an existing user's details, medical conditions, and location. Admin-only.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] UpdateUserDto dto, CancellationToken ct)
    {
        var user = await UserRepo.GetByIdAsync(id, ct);
        if (user is null)
        {
            return NotFound(new { message = $"User with ID {id} not found." });
        }

        user.FullName = dto.FullName;
        user.PhoneNumber = dto.PhoneNumber;
        user.BloodType = dto.BloodType;
        user.Address = dto.Address;

        if (dto.Latitude.HasValue) user.Latitude = dto.Latitude.Value;
        if (dto.Longitude.HasValue) user.Longitude = dto.Longitude.Value;
        if (!string.IsNullOrWhiteSpace(dto.Role)) user.Role = dto.Role;
        if (dto.HospitalId.HasValue) user.HospitalId = dto.HospitalId;
        if (dto.MedicalHistory is not null) user.MedicalHistory = dto.MedicalHistory;
        if (dto.IsActive.HasValue) user.IsActive = dto.IsActive.Value;
        if (dto.Gender.HasValue) user.Gender = dto.Gender.Value;
        if (!string.IsNullOrWhiteSpace(dto.NationalId)) user.NationalId = dto.NationalId.Trim();

        UserRepo.Update(user);
        await unitOfWork.CompleteAsync(ct);

        return NoContent();
    }

    /// <summary>
    /// Performs a soft delete on a user (marks IsDeleted = true, stamps DeletedAt). Admin-only.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var deleted = await UserRepo.DeleteByIdAsync(id, ct);
        if (!deleted)
        {
            return NotFound(new { message = $"User with ID {id} not found." });
        }

        await unitOfWork.CompleteAsync(ct);
        return NoContent();
    }
}
