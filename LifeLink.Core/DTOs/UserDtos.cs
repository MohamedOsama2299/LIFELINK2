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
    string? NationalId = null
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
    string? PublicCode = null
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
