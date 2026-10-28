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
}
