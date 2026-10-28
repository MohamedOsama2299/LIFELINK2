using System.ComponentModel.DataAnnotations;
using LifeLink.Core.Enums;

namespace LifeLink.Core.DTOs;

/// <summary>
/// Data Transfer Object representing blood stock for a specific hospital and blood group.
/// </summary>
public record BloodStockDto(
    int Id,
    int HospitalId,
    string HospitalName,
    BloodGroup BloodType,
    string BloodTypeDisplay,
    int QuantityUnits,
    DateTime LastUpdatedAt,
    string Status // "Critical", "Low", "Sufficient"
);

/// <summary>
/// Request DTO for updating or adding blood stock units.
/// </summary>
public record UpdateBloodStockDto(
    [Required]
    int HospitalId,

    [Required]
    string BloodType,

    [Range(0, 100000, ErrorMessage = "Quantity units must be greater than or equal to 0.")]
    int QuantityUnits,

    string? Operation = "Set", // "Set", "Add", "Deduct"
    string? Notes = null
);

/// <summary>
/// Aggregated stock summary grouped by blood type across all hospitals.
/// </summary>
public record BloodStockSummaryDto(
    BloodGroup BloodType,
    string BloodTypeDisplay,
    int TotalQuantityUnits,
    int HospitalsWithStockCount,
    string Status
);

/// <summary>
/// Alert DTO for blood stocks below the specified threshold.
/// </summary>
public record LowBloodStockAlertDto(
    int HospitalId,
    string HospitalName,
    BloodGroup BloodType,
    string BloodTypeDisplay,
    int QuantityUnits,
    int Threshold,
    string AlertSeverity // "Critical" (<= 2) or "Warning" (<= 5)
);

// ───── BloodInventory compatibility DTOs ─────

public record BloodInventoryDto(
    int Id,
    int HospitalId,
    string HospitalName,
    string BloodType,
    int UnitsAvailable,
    string Status, // "Critical", "Low", "Sufficient"
    DateTime LastUpdated
);

public record UpdateStockDto(
    [Required]
    int HospitalId,

    [Required]
    string BloodType,

    [Range(0, 100000, ErrorMessage = "Units must be greater than or equal to 0.")]
    int UnitsAvailable,

    string? Notes = null
);

public record AdjustStockDto(
    [Required]
    int HospitalId,

    [Required]
    string BloodType,

    [Range(1, 10000, ErrorMessage = "Units must be at least 1.")]
    int Units,

    string? Reason = null
);

public record TransferStockDto(
    [Required]
    int FromHospitalId,

    [Required]
    int ToHospitalId,

    [Required]
    string BloodType,

    [Range(1, 10000, ErrorMessage = "Units to transfer must be at least 1.")]
    int Units,

    string? Notes = null
);

public record LowStockAlertDto(
    int HospitalId,
    string HospitalName,
    string BloodType,
    int UnitsAvailable,
    int Threshold,
    string Severity
);

public record HospitalInventorySummaryDto(
    int HospitalId,
    string HospitalName,
    int TotalUnitsAvailable,
    int LowStockAlertsCount,
    IReadOnlyList<BloodInventoryDto> Stocks
);
