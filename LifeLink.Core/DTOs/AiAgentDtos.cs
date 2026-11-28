using System.ComponentModel.DataAnnotations;

namespace LifeLink.Core.DTOs;

// ───────────────────────────────────────────────
//  GET /api/ai-agent/hospitals
// ───────────────────────────────────────────────

/// <summary>
/// Query parameters for the AI Agent nearest-hospital lookup.
/// </summary>
public record NearestHospitalQueryDto(
    [Required][Range(-90.0, 90.0)] double Latitude,
    [Required][Range(-180.0, 180.0)] double Longitude,
    [Required][MinLength(1)] string BloodType
);

/// <summary>
/// An available appointment slot projected inside the hospital result.
/// </summary>
public record AvailableSlotDto(
    int SlotId,
    DateTime SlotStartUtc,
    DateTime SlotEndUtc
);

/// <summary>
/// Hospital result returned by the AI Agent nearest-hospital search, including
/// distance, real-time inventory, and available booking slots.
/// </summary>
public record NearestHospitalResultDto(
    int HospitalId,
    string Name,
    string Address,
    string PhoneNumber,
    double Latitude,
    double Longitude,
    double DistanceKm,
    int UnitsAvailable,
    IReadOnlyList<AvailableSlotDto> AvailableSlots
);

// ───────────────────────────────────────────────
//  POST /api/ai-agent/book-appointment
// ───────────────────────────────────────────────

/// <summary>
/// Request body for committing an appointment slot booking.
/// </summary>
public record BookAppointmentDto(
    [Required] int HospitalId,
    [Required] int SlotId,
    [Required][MinLength(2)] string DonorName,
    [Required][Phone] string DonorPhone
);

/// <summary>
/// Confirmation returned after a successful appointment booking.
/// </summary>
public record BookAppointmentResultDto(
    int AppointmentSlotId,
    int HospitalId,
    string HospitalName,
    string DonorName,
    string DonorPhone,
    DateTime SlotStartUtc,
    DateTime SlotEndUtc,
    DateTime BookedAtUtc
);

// ───────────────────────────────────────────────
//  POST /api/ai-agent/emergency-inventory
// ───────────────────────────────────────────────

/// <summary>
/// Request body for checking emergency blood inventory near a location.
/// </summary>
public record EmergencyInventoryQueryDto(
    [Required][Range(-90.0, 90.0)] double Latitude,
    [Required][Range(-180.0, 180.0)] double Longitude,
    [Required][MinLength(1)] string BloodType,
    [Required][Range(1, 10000)] int RequestedBags
);

/// <summary>
/// An individual hospital inventory entry returned in the emergency check.
/// </summary>
public record EmergencyInventoryItemDto(
    int HospitalId,
    string HospitalName,
    string Address,
    string PhoneNumber,
    double DistanceKm,
    int UnitsAvailable,
    bool CanFulfillRequest
);

/// <summary>
/// Overall result of an emergency inventory check.
/// </summary>
public record EmergencyInventoryResultDto(
    string BloodType,
    int RequestedBags,
    int TotalUnitsAvailableNearby,
    bool CanFulfillFromSingleHospital,
    IReadOnlyList<EmergencyInventoryItemDto> NearbyHospitals
);
