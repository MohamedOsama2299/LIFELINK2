using System.Text.RegularExpressions;
using LifeLink.Core.Common;
using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;
using LifeLink.Core.Interfaces;

namespace LifeLink.BLL.Services;

/// <summary>
/// Service responsible for strictly evaluating and enforcing the 90-day cooldown donor eligibility rule.
/// </summary>
public partial class EligibilityService(IUnitOfWork unitOfWork) : IEligibilityService
{
    public const int CooldownDays = 90;

    // TODO: Replace keyword heuristic with structured medical eligibility fields after medical lead review
    [GeneratedRegex(@"\b(?:no|not|non|without|negative(?:\s+for)?)[-\s]+(?:ineligible|chronic|hepatitis|hiv|blocker)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NegatedBlockerRegex();

    [GeneratedRegex(@"\b(?:ineligible|chronic|hepatitis|hiv|blocker)\b", RegexOptions.IgnoreCase)]
    private static partial Regex PositiveBlockerRegex();

    public bool HasMedicalBlocker(string? medicalHistory) => HasMedicalBlockerCore(medicalHistory);

    public static bool HasMedicalBlockerCore(string? medicalHistory)
    {
        if (string.IsNullOrWhiteSpace(medicalHistory))
        {
            return false;
        }

        // Strip negated phrases like "non-chronic" or "no hepatitis" before checking blocker keywords.
        var sanitized = NegatedBlockerRegex().Replace(medicalHistory, " ");
        return PositiveBlockerRegex().IsMatch(sanitized);
    }

    /// <inheritdoc />
    public async Task<bool> IsDonorEligibleAsync(int userId, CancellationToken ct = default)
    {
        var details = await GetEligibilityDetailsAsync(userId, ct);
        return details.IsEligible;
    }

    /// <inheritdoc />
    public async Task<DonorEligibilityResultDto> GetEligibilityDetailsAsync(int userId, CancellationToken ct = default)
    {
        var userRepo = unitOfWork.Repository<User>();
        var user = await userRepo.GetByIdAsync(userId, ct)
            ?? throw new KeyNotFoundException($"Donor with ID {userId} was not found.");

        DateTime? mostRecentDonation = user.LastDonationDate;

        // Check the most recent completed donation in BloodDonations table
        var donationRepo = unitOfWork.Repository<BloodDonation>();
        var completedDonations = await donationRepo.FindAsync(
            d => d.UserId == userId && d.Status == DonationStatuses.Completed,
            ct);

        var lastCompletedDonation = completedDonations.OrderByDescending(d => d.DonationDate).FirstOrDefault();
        if (lastCompletedDonation != null)
        {
            if (!mostRecentDonation.HasValue || lastCompletedDonation.DonationDate > mostRecentDonation.Value)
            {
                mostRecentDonation = lastCompletedDonation.DonationDate;
            }
        }

        var hasMedicalBlocker = HasMedicalBlockerCore(user.MedicalHistory);

        if (!user.IsActive)
        {
            return new DonorEligibilityResultDto(
                IsEligible: false,
                LastDonationDate: mostRecentDonation,
                NextEligibleDate: mostRecentDonation?.AddDays(CooldownDays),
                DaysRemaining: 0,
                ReasonMessage: "Donor account is currently deactivated.",
                HasMedicalBlocker: hasMedicalBlocker,
                IsActive: false
            );
        }

        if (hasMedicalBlocker)
        {
            return new DonorEligibilityResultDto(
                IsEligible: false,
                LastDonationDate: mostRecentDonation,
                NextEligibleDate: mostRecentDonation?.AddDays(CooldownDays),
                DaysRemaining: 0,
                ReasonMessage: "Donor is not eligible to donate due to recorded medical restrictions in profile.",
                HasMedicalBlocker: true,
                IsActive: true
            );
        }

        // Rule 1: Eligible if never donated before
        if (!mostRecentDonation.HasValue)
        {
            return new DonorEligibilityResultDto(
                IsEligible: true,
                LastDonationDate: null,
                NextEligibleDate: null,
                DaysRemaining: 0,
                ReasonMessage: "Donor is fully eligible to donate blood.",
                HasMedicalBlocker: false,
                IsActive: true
            );
        }

        var nextEligibleDate = mostRecentDonation.Value.AddDays(CooldownDays);
        var now = DateTime.UtcNow;

        // Rule 2: Eligible if 90 days have elapsed since last donation
        if (nextEligibleDate <= now)
        {
            return new DonorEligibilityResultDto(
                IsEligible: true,
                LastDonationDate: mostRecentDonation.Value,
                NextEligibleDate: nextEligibleDate,
                DaysRemaining: 0,
                ReasonMessage: "Donor is eligible to donate blood. 90-day recovery interval has elapsed.",
                HasMedicalBlocker: false,
                IsActive: true
            );
        }

        // Rule 3: Ineligible - cooldown active
        var timeSpanRemaining = nextEligibleDate - now;
        var daysRemaining = (int)Math.Ceiling(timeSpanRemaining.TotalDays);
        if (daysRemaining < 1) daysRemaining = 1;

        return new DonorEligibilityResultDto(
            IsEligible: false,
            LastDonationDate: mostRecentDonation.Value,
            NextEligibleDate: nextEligibleDate,
            DaysRemaining: daysRemaining,
            ReasonMessage: $"Donor is ineligible to donate. A 90-day cooldown period is required between donations. " +
                           $"{daysRemaining} day(s) remaining until eligible on {nextEligibleDate:yyyy-MM-dd}.",
            HasMedicalBlocker: false,
            IsActive: true
        );
    }
}
