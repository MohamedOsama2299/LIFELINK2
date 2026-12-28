using LifeLink.Core.Enums;

namespace LifeLink.Core.DTOs;

public record CreateUserDto(
    string FullName,
    string Email,
    string PasswordHash,
    string PhoneNumber,
    string BloodType,
    DateTime DateOfBirth,
    string Address,
    Gender Gender = Gender.Male,
    string NationalId = "",
    decimal? Latitude = null,
    decimal? Longitude = null,
    string Role = "Donor",
    int? HospitalId = null,
    string? MedicalHistory = null
);

public record UpdateUserDto(
    string FullName,
    string PhoneNumber,
    string BloodType,
    string Address,
    decimal? Latitude = null,
    decimal? Longitude = null,
    string? Role = null,
    int? HospitalId = null,
    string? MedicalHistory = null,
    bool? IsActive = null,
    Gender? Gender = null,
    string? NationalId = null,
    string? EmergencyContact = null
);

public record UpdateProfileDto(
    [System.ComponentModel.DataAnnotations.Required]
    [System.ComponentModel.DataAnnotations.StringLength(100, MinimumLength = 2)]
    string FullName,
    [System.ComponentModel.DataAnnotations.Required]
    [System.ComponentModel.DataAnnotations.Phone]
    string PhoneNumber,
    [System.ComponentModel.DataAnnotations.Required]
    [System.ComponentModel.DataAnnotations.StringLength(300, MinimumLength = 2)]
    string Address,
    [System.ComponentModel.DataAnnotations.StringLength(200)]
    string? EmergencyContact = null,
    [System.ComponentModel.DataAnnotations.StringLength(2000)]
    string? MedicalHistory = null,
    decimal? Latitude = null,
    decimal? Longitude = null
);

public record DonorBadgeDto(
    string Code,
    string Title,
    string Description,
    bool Unlocked,
    int RequiredDonations
);

public record DonorProfileDto(
    int Id,
    string FullName,
    string Email,
    string PhoneNumber,
    string BloodType,
    DateTime DateOfBirth,
    string Address,
    string? EmergencyContact,
    decimal? Latitude,
    decimal? Longitude,
    string Role,
    int TotalDonations,
    IReadOnlyList<DonorBadgeDto> Badges,
    DateTime CreatedAt
);

public record UserResponseDto(
    int Id,
    string FullName,
    string Email,
    string PhoneNumber,
    string BloodType,
    DateTime DateOfBirth,
    string Address,
    decimal? Latitude,
    decimal? Longitude,
    DateTime CreatedAt,
    string Role = "Donor",
    int? HospitalId = null,
    bool IsActive = true,
    string? MedicalHistory = null,
    Gender Gender = Gender.Male,
    string NationalId = "",
    string? EmergencyContact = null
);

public record NearbyDonorDto(
    int Id,
    string FullName,
    string Email,
    string PhoneNumber,
    string BloodType,
    string Address,
    decimal Latitude,
    decimal Longitude,
    double DistanceKm
);
