using LifeLink.Core.DTOs;

namespace LifeLink.Core.Interfaces;

/// <summary>
/// Service interface for strictly evaluating and enforcing donor blood donation eligibility.
/// </summary>
public interface IEligibilityService
{
    /// <summary>
    /// Checks if a donor is currently eligible to donate blood (90-day cooldown elapsed).
    /// </summary>
    /// <param name="userId">Unique identifier of the donor user.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>True if eligible; false otherwise.</returns>
    Task<bool> IsDonorEligibleAsync(int userId, CancellationToken ct = default);

    /// <summary>
    /// Evaluates donor eligibility details including last donation date, next eligible date, days remaining, and reason message.
    /// </summary>
    /// <param name="userId">Unique identifier of the donor user.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Detailed eligibility result DTO.</returns>
    Task<DonorEligibilityResultDto> GetEligibilityDetailsAsync(int userId, CancellationToken ct = default);

    /// <summary>
    /// Evaluates whether a donor's medical history string indicates a donation blocker.
    /// </summary>
    bool HasMedicalBlocker(string? medicalHistory);
}
