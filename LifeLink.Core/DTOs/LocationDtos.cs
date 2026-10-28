using System.ComponentModel.DataAnnotations;

namespace LifeLink.Core.DTOs;

/// <summary>
/// Data Transfer Object for donor real-time GPS location updates.
/// </summary>
public record LocationUpdateDto(
    [Required(ErrorMessage = "Latitude is required.")]
    [Range(-90.0, 90.0, ErrorMessage = "Latitude must be between -90 and 90 degrees.")]
    double Latitude,

    [Required(ErrorMessage = "Longitude is required.")]
    [Range(-180.0, 180.0, ErrorMessage = "Longitude must be between -180 and 180 degrees.")]
    double Longitude
);

/// <summary>
/// Response shape returned after persisting a donor's GPS coordinates.
/// </summary>
public record LocationUpdateResponseDto(
    int RequestId,
    int DonorId,
    double Latitude,
    double Longitude,
    DateTime UpdatedAtUtc,
    string Message
);

