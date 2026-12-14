namespace LifeLink.Core.DTOs;

/// <summary>
/// Evaluation result of donor blood donation eligibility according to the 90-day cooldown constraint.
/// </summary>
public record DonorEligibilityResultDto(
    bool IsEligible,
    DateTime? LastDonationDate,
    DateTime? NextEligibleDate,
    int DaysRemaining,
    string ReasonMessage,
    bool HasMedicalBlocker = false,
    bool IsActive = true
);
