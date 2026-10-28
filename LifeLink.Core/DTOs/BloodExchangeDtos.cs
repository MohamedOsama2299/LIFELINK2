using System.ComponentModel.DataAnnotations;

namespace LifeLink.Core.DTOs;

/// <summary>
/// Payload to initiate a replacement blood donation / exchange transaction.
/// </summary>
public record CreateBloodExchangeDto(
    [Required(ErrorMessage = "Requested blood type is required.")]
    [RegularExpression(@"^(A|B|AB|O)[+-]$", ErrorMessage = "Invalid requested blood type format (e.g., A+, O-, AB+).")]
    string RequestedBloodType,

    [Range(1, 100, ErrorMessage = "Requested units must be between 1 and 100.")]
    int RequestedUnits,

    [Required(ErrorMessage = "Donor name is required.")]
    [StringLength(100, MinimumLength = 2, ErrorMessage = "Donor name must be between 2 and 100 characters.")]
    string DonorName,

    [Required(ErrorMessage = "Donor National ID is required.")]
    [RegularExpression(@"^[0-9]{14}$", ErrorMessage = "National ID must be exactly 14 numeric digits.")]
    string DonorNationalId,

    [Required(ErrorMessage = "Donor phone number is required.")]
    [Phone(ErrorMessage = "Invalid phone number format.")]
    string DonorPhone,

    [Required(ErrorMessage = "Replacement blood type is required.")]
    [RegularExpression(@"^(A|B|AB|O)[+-]$", ErrorMessage = "Invalid replacement blood type format (e.g., A+, O-, AB+).")]
    string ReplacementBloodType,

    [Range(1, 100, ErrorMessage = "Replacement units must be between 1 and 100.")]
    int ReplacementUnits,

    [StringLength(500, ErrorMessage = "Notes cannot exceed 500 characters.")]
    string? Notes = null
);

/// <summary>
/// Response payload returned after successfully executing a blood exchange transaction.
/// </summary>
public record BloodExchangeResponseDto(
    int TransactionId,
    int HospitalId,
    string IssuedBloodType,
    int IssuedUnits,
    string ReceivedBloodType,
    int ReceivedUnits,
    DateTime ProcessedAtUtc,
    string DonorName,
    string DonorNationalId,
    string? Notes = null
);

