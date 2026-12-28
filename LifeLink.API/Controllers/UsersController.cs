using LifeLink.API.Extensions;
using LifeLink.Core.Common;
using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;
using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace LifeLink.API.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class UsersController(
    IUnitOfWork unitOfWork,
    ILocationService locationService,
    IPasswordHasher<User> passwordHasher,
    IEligibilityService eligibilityService,
    IMemoryCache memoryCache) : ControllerBase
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
            u.NationalId ?? string.Empty,
            u.EmergencyContact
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
            user.NationalId ?? string.Empty,
            user.EmergencyContact
        ));
    }

    /// <summary>
    /// Retrieves the authenticated donor's profile, including EmergencyContact, TotalDonations, and achievement badges.
    /// </summary>
    [HttpGet("me")]
    [HttpGet("profile")]
    [ProducesResponseType(typeof(DonorProfileDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<DonorProfileDto>> GetMyProfile(CancellationToken ct)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        var user = await UserRepo.Query().FirstOrDefaultAsync(u => u.Id == currentUserId.Value, ct);
        if (user is null)
        {
            return NotFound(new { message = $"User with ID {currentUserId.Value} not found." });
        }

        return Ok(await BuildDonorProfileDtoAsync(user, ct));
    }

    /// <summary>
    /// Updates the authenticated user's own profile details including EmergencyContact.
    /// </summary>
    [HttpPut("me")]
    [HttpPut("profile")]
    [ProducesResponseType(typeof(DonorProfileDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<DonorProfileDto>> UpdateMyProfile(
        [FromBody] UpdateProfileDto dto,
        CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        var user = await UserRepo.GetByIdAsync(currentUserId.Value, ct);
        if (user is null)
        {
            return NotFound(new { message = $"User with ID {currentUserId.Value} not found." });
        }

        user.FullName = dto.FullName.Trim();
        user.PhoneNumber = dto.PhoneNumber.Trim();
        user.Address = dto.Address.Trim();
        user.EmergencyContact = string.IsNullOrWhiteSpace(dto.EmergencyContact) ? null : dto.EmergencyContact.Trim();
        if (dto.MedicalHistory is not null) user.MedicalHistory = dto.MedicalHistory.Trim();
        if (dto.Latitude.HasValue) user.Latitude = dto.Latitude.Value;
        if (dto.Longitude.HasValue) user.Longitude = dto.Longitude.Value;
        user.UpdatedAt = DateTime.UtcNow;

        UserRepo.Update(user);
        await unitOfWork.CompleteAsync(ct);

        return Ok(await BuildDonorProfileDtoAsync(user, ct));
    }

    private async Task<DonorProfileDto> BuildDonorProfileDtoAsync(User user, CancellationToken ct)
    {
        var totalDonations = await unitOfWork.Repository<BloodDonation>().Query()
            .CountAsync(d => d.UserId == user.Id && d.Status == DonationStatuses.Completed, ct);

        var badges = new List<DonorBadgeDto>
        {
            new("REGULAR_DONOR", "Regular Donor", "Completed at least 1 blood donation.", totalDonations >= 1, 1),
            new("BLOOD_HERO", "Blood Hero", "Completed at least 3 blood donations.", totalDonations >= 3, 3),
            new("LIFE_CHAMPION", "Life Champion", "Completed at least 5 blood donations.", totalDonations >= 5, 5),
            new("FIVE_STAR_DONOR", "5-Star Donor", "Completed 10 or more blood donations.", totalDonations >= 10, 10)
        };

        return new DonorProfileDto(
            Id: user.Id,
            FullName: user.FullName,
            Email: user.Email,
            PhoneNumber: user.PhoneNumber,
            BloodType: user.BloodType,
            DateOfBirth: user.DateOfBirth,
            Address: user.Address,
            EmergencyContact: user.EmergencyContact,
            Latitude: user.Latitude,
            Longitude: user.Longitude,
            Role: user.Role,
            TotalDonations: totalDonations,
            Badges: badges,
            CreatedAt: user.CreatedAt
        );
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

        var effectiveRadius = Math.Clamp(maxDistanceKm, 0.1, 100.0);
        var cooldownCutoff = DateTime.UtcNow.AddDays(-90);
        var normalizedBloodType = !string.IsNullOrWhiteSpace(bloodType) && BloodTypes.IsValid(bloodType)
            ? BloodTypes.Normalize(bloodType)
            : bloodType;
        var canSeeFullDonorPii = User.IsAdmin() || User.IsHospitalStaff();

        // Fetch active, eligible donors with recorded coordinates and optional blood type match
        var donors = await UserRepo.FindAsync(
            u => u.IsActive &&
                 u.Role == AppRoles.Donor &&
                 u.Latitude.HasValue &&
                 u.Longitude.HasValue &&
                 (!u.LastDonationDate.HasValue || u.LastDonationDate.Value <= cooldownCutoff) &&
                 (string.IsNullOrEmpty(normalizedBloodType) || u.BloodType == normalizedBloodType),
            ct);

        var nearbyDonors = donors
            .Where(u => !eligibilityService.HasMedicalBlocker(u.MedicalHistory))
            .Select(u => new
            {
                Donor = u,
                DistanceKm = locationService.CalculateDistanceInKm(
                    latitude,
                    longitude,
                    u.Latitude!.Value,
                    u.Longitude!.Value)
            })
            .Where(x => x.DistanceKm <= effectiveRadius)
            .OrderBy(x => x.DistanceKm)
            .Select(x => new NearbyDonorDto(
                x.Donor.Id,
                x.Donor.FullName,
                canSeeFullDonorPii ? x.Donor.Email : string.Empty,
                canSeeFullDonorPii ? x.Donor.PhoneNumber : string.Empty,
                x.Donor.BloodType,
                canSeeFullDonorPii ? x.Donor.Address : string.Empty,
                canSeeFullDonorPii ? x.Donor.Latitude!.Value : Math.Round(x.Donor.Latitude!.Value, 2),
                canSeeFullDonorPii ? x.Donor.Longitude!.Value : Math.Round(x.Donor.Longitude!.Value, 2),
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

        if (string.IsNullOrWhiteSpace(dto.Email))
        {
            return BadRequest(new { message = "Email is required." });
        }

        var normalizedEmail = dto.Email.Trim().ToLowerInvariant();
        var existingEmail = await UserRepo.FirstOrDefaultAsync(u => u.Email == normalizedEmail, ct);
        if (existingEmail is not null)
        {
            return BadRequest(new { message = $"A user with email '{dto.Email}' already exists." });
        }

        var normalizedNationalId = string.IsNullOrWhiteSpace(dto.NationalId) ? null : dto.NationalId.Trim();
        if (normalizedNationalId is not null)
        {
            var existingNatId = await UserRepo.FirstOrDefaultAsync(u => u.NationalId == normalizedNationalId, ct);
            if (existingNatId is not null)
            {
                return BadRequest(new { message = $"A user with National ID '{normalizedNationalId}' already exists." });
            }
        }

        if (!BloodTypes.IsValid(dto.BloodType))
        {
            return BadRequest(new { message = $"Invalid blood type '{dto.BloodType}'." });
        }

        var requestedRole = string.IsNullOrWhiteSpace(dto.Role) ? AppRoles.Donor : dto.Role.Trim();
        if (!AppRoles.IsValid(requestedRole))
        {
            return BadRequest(new { message = $"Invalid role '{dto.Role}'. Accepted roles: {string.Join(", ", AppRoles.All)}." });
        }
        var canonicalRole = AppRoles.All.First(r => string.Equals(r, requestedRole, StringComparison.OrdinalIgnoreCase));

        if (AppRoles.IsHospitalRole(canonicalRole) && (!dto.HospitalId.HasValue || dto.HospitalId.Value <= 0))
        {
            return BadRequest(new { message = $"A valid HospitalId is required for role '{canonicalRole}'." });
        }

        if (dto.HospitalId.HasValue)
        {
            if (dto.HospitalId.Value <= 0 || !await unitOfWork.Repository<Hospital>().ExistsAsync(dto.HospitalId.Value, ct))
            {
                return BadRequest(new { message = $"Hospital with ID {dto.HospitalId.Value} does not exist." });
            }
        }

        var user = new User
        {
            FullName = dto.FullName,
            Email = normalizedEmail,
            PhoneNumber = dto.PhoneNumber,
            BloodType = BloodTypes.Normalize(dto.BloodType),
            DateOfBirth = dto.DateOfBirth,
            Address = dto.Address,
            Latitude = dto.Latitude,
            Longitude = dto.Longitude,
            Role = canonicalRole,
            HospitalId = AppRoles.IsHospitalRole(canonicalRole) ? dto.HospitalId : null,
            MedicalHistory = dto.MedicalHistory,
            Gender = dto.Gender,
            NationalId = normalizedNationalId
        };

        user.PasswordHash = passwordHasher.HashPassword(user, dto.PasswordHash);

        await UserRepo.AddAsync(user, ct);
        try
        {
            await unitOfWork.CompleteAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            return Conflict(new { message = "A user with the same Email or National ID already exists." });
        }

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
            user.NationalId ?? string.Empty
        );

        return CreatedAtAction(nameof(GetById), new { id = user.Id }, response);
    }

    /// <summary>
    /// Checks a donor's blood donation eligibility based on the 90-day cooldown period and medical history.
    /// </summary>
    [HttpGet("{id:int}/eligibility")]
    public async Task<ActionResult<DonorEligibilityDto>> CheckEligibility(int id, CancellationToken ct)
    {
        var currentUserId = User.GetUserId();
        if (!currentUserId.HasValue)
        {
            return Unauthorized(new { message = "User identity could not be verified from token claims." });
        }

        var isOwner = currentUserId.Value == id;
        var isAdmin = User.IsAdmin();
        if (!isOwner && !isAdmin && !User.IsHospitalStaff())
        {
            return Forbid();
        }

        if (!isOwner && !isAdmin && User.IsHospitalStaff())
        {
            var callerHospitalId = User.GetHospitalId();
            if (!callerHospitalId.HasValue || !await IsDonorLinkedToHospitalAsync(id, callerHospitalId.Value, ct))
            {
                return Forbid();
            }
        }

        var user = await UserRepo.GetByIdAsync(id, ct);
        if (user is null)
        {
            return NotFound(new { message = $"User with ID {id} not found." });
        }

        var eligibility = await eligibilityService.GetEligibilityDetailsAsync(id, ct);
        int? daysSince = eligibility.LastDonationDate.HasValue
            ? (int)(DateTime.UtcNow - eligibility.LastDonationDate.Value).TotalDays
            : null;
        int? daysRemaining = eligibility.DaysRemaining > 0 ? eligibility.DaysRemaining : null;

        return Ok(new DonorEligibilityDto(
            UserId: user.Id,
            FullName: user.FullName,
            BloodType: user.BloodType,
            IsEligible: eligibility.IsEligible,
            DaysSinceLastDonation: daysSince,
            DaysRemainingUntilEligible: daysRemaining,
            LastDonationDate: eligibility.LastDonationDate,
            NextEligibleDate: eligibility.NextEligibleDate,
            StatusMessage: eligibility.ReasonMessage,
            MedicalHistory: (isOwner || isAdmin) ? user.MedicalHistory : null,
            HasMedicalBlocker: eligibility.HasMedicalBlocker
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
        if (!string.IsNullOrWhiteSpace(dto.BloodType))
        {
            if (!BloodTypes.IsValid(dto.BloodType))
            {
                return BadRequest(new { message = $"Invalid blood type '{dto.BloodType}'." });
            }
            user.BloodType = BloodTypes.Normalize(dto.BloodType);
        }
        user.Address = dto.Address;

        var previousTokenVersion = user.TokenVersion;
        var shouldRevokeToken = false;

        if (dto.Latitude.HasValue) user.Latitude = dto.Latitude.Value;
        if (dto.Longitude.HasValue) user.Longitude = dto.Longitude.Value;
        if (!string.IsNullOrWhiteSpace(dto.Role))
        {
            if (!AppRoles.IsValid(dto.Role))
            {
                return BadRequest(new { message = $"Invalid role '{dto.Role}'. Accepted roles: {string.Join(", ", AppRoles.All)}." });
            }
            var canonicalRole = AppRoles.All.First(r => string.Equals(r, dto.Role.Trim(), StringComparison.OrdinalIgnoreCase));
            if (!string.Equals(user.Role, canonicalRole, StringComparison.Ordinal))
            {
                user.Role = canonicalRole;
                shouldRevokeToken = true;
            }
        }
        if (dto.HospitalId.HasValue)
        {
            if (dto.HospitalId.Value <= 0 || !await unitOfWork.Repository<Hospital>().ExistsAsync(dto.HospitalId.Value, ct))
            {
                return BadRequest(new { message = $"Hospital with ID {dto.HospitalId.Value} does not exist." });
            }
            user.HospitalId = dto.HospitalId;
        }
        if (AppRoles.IsHospitalRole(user.Role) && (!user.HospitalId.HasValue || user.HospitalId.Value <= 0))
        {
            return BadRequest(new { message = $"A valid HospitalId is required for role '{user.Role}'." });
        }
        if (dto.MedicalHistory is not null) user.MedicalHistory = dto.MedicalHistory;
        if (dto.EmergencyContact is not null) user.EmergencyContact = string.IsNullOrWhiteSpace(dto.EmergencyContact) ? null : dto.EmergencyContact.Trim();
        if (dto.IsActive.HasValue && user.IsActive != dto.IsActive.Value)
        {
            user.IsActive = dto.IsActive.Value;
            shouldRevokeToken = true;
            if (!user.IsActive)
            {
                user.IsRefreshTokenRevoked = true;
            }
        }
        if (dto.Gender.HasValue) user.Gender = dto.Gender.Value;
        if (!string.IsNullOrWhiteSpace(dto.NationalId))
        {
            var trimmedNationalId = dto.NationalId.Trim();
            var existingNatUser = await UserRepo.FirstOrDefaultAsync(
                u => u.NationalId == trimmedNationalId && u.Id != id,
                ct);
            if (existingNatUser is not null)
            {
                return Conflict(new { message = $"A user with National ID '{trimmedNationalId}' already exists." });
            }
            user.NationalId = trimmedNationalId;
        }

        if (shouldRevokeToken)
        {
            user.TokenVersion++;
        }

        UserRepo.Update(user);
        try
        {
            await unitOfWork.CompleteAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            return Conflict(new { message = "A user with the same Email or National ID already exists." });
        }

        if (shouldRevokeToken)
        {
            memoryCache.Remove($"jwt-valid:{user.Id}:{previousTokenVersion}");
        }

        return NoContent();
    }

    /// <summary>
    /// Performs a soft delete on a user (marks IsDeleted = true, stamps DeletedAt). Admin-only.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var user = await UserRepo.GetByIdAsync(id, ct);
        if (user is null)
        {
            return NotFound(new { message = $"User with ID {id} not found." });
        }

        var previousTokenVersion = user.TokenVersion;
        user.IsActive = false;
        user.IsRefreshTokenRevoked = true;
        user.TokenVersion++;
        UserRepo.Update(user);
        UserRepo.Delete(user);

        await unitOfWork.CompleteAsync(ct);
        memoryCache.Remove($"jwt-valid:{user.Id}:{previousTokenVersion}");
        return NoContent();
    }

    private async Task<bool> IsDonorLinkedToHospitalAsync(int donorId, int hospitalId, CancellationToken ct)
    {
        var hasSlot = (await unitOfWork.Repository<AppointmentSlot>().FindAsync(
            s => s.HospitalId == hospitalId && s.DonorUserId == donorId,
            ct)).Any();
        if (hasSlot) return true;

        var hospitalRequests = await unitOfWork.Repository<DonationRequest>().FindAsync(
            r => r.HospitalId == hospitalId,
            ct);
        if (hospitalRequests.Any(r => r.UserId == donorId))
        {
            return true;
        }

        var hospitalRequestIds = hospitalRequests.Select(r => r.Id).ToHashSet();
        var donorDonations = await unitOfWork.Repository<BloodDonation>().FindAsync(
            d => d.UserId == donorId,
            ct);
        if (donorDonations.Any(d =>
                d.VerifiedByHospitalId == hospitalId ||
                d.TargetHospitalId == hospitalId ||
                (d.DonationRequestId.HasValue && hospitalRequestIds.Contains(d.DonationRequestId.Value))))
        {
            return true;
        }

        return false;
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        for (var current = ex.InnerException; current is not null; current = current.InnerException)
        {
            if (current is SqlException sqlEx && (sqlEx.Number == 2601 || sqlEx.Number == 2627))
            {
                return true;
            }
        }
        return false;
    }
}
