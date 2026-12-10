using System.ComponentModel.DataAnnotations;

namespace LifeLink.Core.DTOs;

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

public record CreateBloodBatchDto(
    [Required]
    int HospitalId,

    [Required]
    [MaxLength(5)]
    string BloodType,

    [Range(1, 10000, ErrorMessage = "Units must be at least 1.")]
    int Units,

    DateTime? CollectedAtUtc = null,
    DateTime? ExpiresAtUtc = null,
    string? Notes = null
);

public record BloodBatchDto(
    int Id,
    int HospitalId,
    string HospitalName,
    string BloodType,
    int Units,
    DateTime CollectedAtUtc,
    DateTime ExpiresAtUtc,
    bool IsExpired,
    string? Notes
);
