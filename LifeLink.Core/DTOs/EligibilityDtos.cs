namespace LifeLink.Core.DTOs;

/// <summary>
/// Detailed evaluation of donor eligibility based on the 90-day cooldown and medical blockers.
/// </summary>
public record DonorEligibilityDto(
    int UserId,
    string FullName,
    string BloodType,
    bool IsEligible,
    int? DaysSinceLastDonation,
    int? DaysRemainingUntilEligible,
    DateTime? LastDonationDate,
    DateTime? NextEligibleDate,
    string StatusMessage,
    string? MedicalHistory,
    bool HasMedicalBlocker
);

/// <summary>
/// Request DTO for hospital verification of blood receipt.
/// </summary>
public record VerifyReceiptDto(
    string? Notes = null
);

/// <summary>
/// Request DTO for assigning a donation request to a hospital.
/// </summary>
public record AssignHospitalDto(
    int HospitalId,
    string? Notes = null
);
