using System.ComponentModel.DataAnnotations;

namespace LifeLink.Core.DTOs;

public record TriggerSosDto(
    [Required, Range(-90.0, 90.0)] decimal Latitude,
    [Required, Range(-180.0, 180.0)] decimal Longitude,
    [StringLength(5)] string? BloodType = null,
    [StringLength(500)] string? Notes = null
);

public record SosNearbyHospitalDto(
    int HospitalId,
    string Name,
    string Address,
    string PhoneNumber,
    double DistanceKm,
    string Status
);

public record SosAlertResponseDto(
    int Id,
    int UserId,
    string? BloodType,
    decimal Latitude,
    decimal Longitude,
    string Status,
    int NotifiedHospitalsCount,
    int NotifiedDonorsCount,
    DateTime CreatedAtUtc,
    DateTime? CancelledAtUtc,
    IReadOnlyList<SosNearbyHospitalDto> NearbyHospitals
);
