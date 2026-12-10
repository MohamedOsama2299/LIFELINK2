namespace LifeLink.Core.Interfaces;

/// <summary>
/// Service interface for recurring scheduled background tasks (Hangfire / Quartz).
/// </summary>
public interface IBackgroundJobService
{
    /// <summary>
    /// Hourly job: Finds unfulfilled, non-cancelled donation requests whose deadline has passed
    /// and transitions them to 'Expired'.
    /// </summary>
    Task<int> CheckAndExpireRequestsAsync(CancellationToken ct = default);

    /// <summary>
    /// Daily job: Sends eligibility reminder notifications to donors who completed 90 days
    /// since their last donation, informing them they can donate again.
    /// </summary>
    Task<int> SendDonorEligibilityRemindersAsync(CancellationToken ct = default);

    /// <summary>
    /// 6-hourly job: Notifies active hospital staff about pending blood donations
    /// whose donation date is older than 24 hours without hospital verification.
    /// </summary>
    Task<int> NotifyPendingDonationVerificationsAsync(CancellationToken ct = default);

    /// <summary>
    /// Daily job: Marks expired blood batches, recalculates hospital inventory,
    /// and notifies active hospital staff.
    /// </summary>
    Task<int> ExpireBloodBatchesAsync(CancellationToken ct = default);
}
