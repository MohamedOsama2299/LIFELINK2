using LifeLink.Core.Entities;
using LifeLink.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace LifeLink.BLL.Services;

/// <summary>
/// Service implementing scheduled background job tasks for Hangfire / Quartz.NET:
/// - Expiring outdated donation requests past their deadline.
/// - Sending 90-day eligibility recovery reminders to donors.
/// </summary>
public class BackgroundJobService(
    IUnitOfWork unitOfWork,
    INotificationService notificationService,
    ILogger<BackgroundJobService> logger) : IBackgroundJobService
{
    private IGenericRepository<DonationRequest> RequestRepo => unitOfWork.Repository<DonationRequest>();
    private IGenericRepository<BloodDonation> DonationRepo => unitOfWork.Repository<BloodDonation>();
    private IGenericRepository<User> UserRepo => unitOfWork.Repository<User>();
    private IGenericRepository<Notification> NotificationRepo => unitOfWork.Repository<Notification>();

    public async Task<int> CheckAndExpireRequestsAsync(CancellationToken ct = default)
    {
        logger.LogInformation("BackgroundJob: Starting hourly request expiration check at {Time} UTC...", DateTime.UtcNow);

        var activeRequests = await RequestRepo.FindAsync(
            r => !r.IsFulfilled && !r.IsCancelled && r.Status != "Expired",
            ct);

        var now = DateTime.UtcNow;
        var expiredCount = 0;

        foreach (var req in activeRequests)
        {
            var isExpired = false;

            if (req.ExpiresAt.HasValue)
            {
                isExpired = req.ExpiresAt.Value <= now;
            }
            else
            {
                // Default fallback deadlines based on urgency
                var maxAge = req.UrgencyLevel.ToUpperInvariant() switch
                {
                    "CRITICAL" => TimeSpan.FromHours(48),
                    "URGENT" => TimeSpan.FromHours(72),
                    _ => TimeSpan.FromDays(7)
                };

                isExpired = (now - req.CreatedAt) >= maxAge;
            }

            if (isExpired)
            {
                req.Status = "Expired";
                req.IsCancelled = true;
                req.CancelledAt = now;
                RequestRepo.Update(req);
                expiredCount++;

                // Notify requester that their request has expired
                _ = notificationService.SendNotificationToUserAsync(
                    req.UserId,
                    "Donation Request Expired",
                    $"Your blood request for '{req.PatientName}' ({req.BloodType}) has expired. You may submit a new request if assistance is still needed.",
                    ct);
            }
        }

        if (expiredCount > 0)
        {
            await unitOfWork.CompleteAsync(ct);
            logger.LogInformation("BackgroundJob: Successfully expired {Count} donation requests.", expiredCount);
        }
        else
        {
            logger.LogInformation("BackgroundJob: No donation requests required expiration.");
        }

        return expiredCount;
    }

    public async Task<int> SendDonorEligibilityRemindersAsync(CancellationToken ct = default)
    {
        logger.LogInformation("BackgroundJob: Starting daily donor eligibility reminder scan at {Time} UTC...", DateTime.UtcNow);

        var donations = await DonationRepo.FindAsync(d => d.Status == "Completed", ct);
        var users = (await UserRepo.FindAsync(u => u.IsActive, ct)).ToDictionary(u => u.Id);

        var now = DateTime.UtcNow;
        var reminderCount = 0;

        // Only load notifications created in the past 14 days to check for duplicates.
        // This avoids loading the entire Notifications table into memory as it grows.
        var cutoffDate = now.AddDays(-14);
        var recentEligibilityNotifications = await NotificationRepo.FindAsync(
            n => n.CreatedAt >= cutoffDate &&
                 n.Title.Contains("Eligible to Donate"),
            ct);

        // Find the latest completed donation per user
        var latestDonationByDonor = donations
            .GroupBy(d => d.UserId)
            .Select(g => new { UserId = g.Key, LastDonationDate = g.Max(x => x.DonationDate) })
            .ToList();

        foreach (var item in latestDonationByDonor)
        {
            if (!users.TryGetValue(item.UserId, out var user)) continue;

            var daysSince = (now - item.LastDonationDate).TotalDays;

            // Trigger when donor has completed 90 days (between 90 and 97 days, avoiding sending every day)
            if (daysSince >= 90.0 && daysSince <= 97.0)
            {
                // Check if we already sent an eligibility reminder in the past 14 days.
                // recentEligibilityNotifications is already filtered at DB level (title + cutoff date).
                var alreadyReminded = recentEligibilityNotifications.Any(n =>
                    n.UserId == user.Id);

                if (!alreadyReminded)
                {
                    await notificationService.SendNotificationToUserAsync(
                        user.Id,
                        "You Are Eligible to Donate Blood Again!",
                        $"Hello {user.FullName}, 90 days have passed since your last donation on {item.LastDonationDate:yyyy-MM-dd}. You are now eligible to donate blood again and help save lives!",
                        ct);

                    reminderCount++;
                }
            }
        }

        logger.LogInformation("BackgroundJob: Dispatched {Count} eligibility reminders to donors.", reminderCount);
        return reminderCount;
    }
}
