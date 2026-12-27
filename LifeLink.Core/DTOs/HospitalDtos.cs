using System.ComponentModel.DataAnnotations;

namespace LifeLink.Core.DTOs;

public record CreateHospitalDto(
    [Required, StringLength(200, MinimumLength = 2)] string Name,
    [Required, StringLength(500, MinimumLength = 2)] string Address,
    [Required, Phone, StringLength(30)] string PhoneNumber,
    [Range(-90.0, 90.0)] double Latitude,
    [Range(-180.0, 180.0)] double Longitude,
    [EmailAddress, StringLength(200)] string? Email = null
);

public record HospitalResponseDto(
    int Id,
    string Name,
    string Address,
    string PhoneNumber,
    double Latitude,
    double Longitude,
    DateTime CreatedAt,
    string? PublicCode = null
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
