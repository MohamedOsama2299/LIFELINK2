using System.ComponentModel.DataAnnotations;

namespace LifeLink.Core.DTOs;

public record CreateHospitalDto(
    [Required, StringLength(200, MinimumLength = 2)] string Name,
    [Required, StringLength(500, MinimumLength = 2)] string Address,
    [Required, Phone, StringLength(30)] string PhoneNumber,
    [Range(-90.0, 90.0)] double? Latitude = null,
    [Range(-180.0, 180.0)] double? Longitude = null,
    [EmailAddress, StringLength(200)] string? Email = null,
    [StringLength(100)] string? City = null,
    bool? IsActive = null,
    [StringLength(20)] string? Status = null
);

public record HospitalResponseDto(
    int Id,
    string Name,
    string Address,
    string PhoneNumber,
    double Latitude,
    double Longitude,
    DateTime CreatedAt
);

public record NearbyHospitalDto(
    int Id,
    string Name,
    string Address,
    string PhoneNumber,
    double Latitude,
    double Longitude,
    double DistanceKm,
    DateTime CreatedAt
);
