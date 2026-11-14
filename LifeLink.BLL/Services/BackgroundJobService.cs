using LifeLink.Core.Entities;
using LifeLink.Core.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LifeLink.BLL.Services;

/// <summary>
/// Service implementing scheduled background job tasks for Hangfire / Quartz.NET:
/// - Expiring outdated donation requests past their deadline.
/// - Sending 90-day eligibility recovery reminders to donors.
/// Uses IServiceScopeFactory to create isolated DbContext scopes per job execution,
/// preventing DbContext concurrency collisions during background processing.
/// </summary>
public class BackgroundJobService(
    IServiceScopeFactory serviceScopeFactory,
    ILogger<BackgroundJobService> logger) : IBackgroundJobService
{
    public async Task<int> CheckAndExpireRequestsAsync(CancellationToken ct = default)
    {
        logger.LogInformation("BackgroundJob: Starting hourly request expiration check at {Time} UTC...", DateTime.UtcNow);

        using var scope = serviceScopeFactory.CreateScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var notificationService = scope.ServiceProvider.GetRequiredService<INotificationService>();

        var requestRepo = unitOfWork.Repository<DonationRequest>();

        var activeRequests = await requestRepo.FindAsync(
            r => !r.IsFulfilled && !r.IsCancelled && r.Status != "Expired",
            ct);

        var now = DateTime.UtcNow;
        var expiredRequests = new List<DonationRequest>();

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
                requestRepo.Update(req);
                expiredRequests.Add(req);
            }
        }

        var expiredCount = expiredRequests.Count;

        if (expiredCount > 0)
        {
            // Strictly await persistence sequentially before sending any side-effects
            await unitOfWork.CompleteAsync(ct);
            logger.LogInformation("BackgroundJob: Successfully expired {Count} donation requests in database.", expiredCount);

            // Notify requesters sequentially using awaited calls to avoid concurrency collisions
            foreach (var req in expiredRequests)
            {
                try
                {
                    await notificationService.SendNotificationToUserAsync(
                        req.UserId,
                        "Donation Request Expired",
                        $"Your blood request for '{req.PatientName}' ({req.BloodType}) has expired. You may submit a new request if assistance is still needed.",
                        ct);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "BackgroundJob: Failed to send expiration notification to user {UserId} for request {RequestId}.", req.UserId, req.Id);
                }
            }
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

        using var scope = serviceScopeFactory.CreateScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var notificationService = scope.ServiceProvider.GetRequiredService<INotificationService>();

        var donationRepo = unitOfWork.Repository<BloodDonation>();
        var userRepo = unitOfWork.Repository<User>();
        var notificationRepo = unitOfWork.Repository<Notification>();

        var donations = await donationRepo.FindAsync(d => d.Status == "Completed", ct);
        var users = (await userRepo.FindAsync(u => u.IsActive, ct)).ToDictionary(u => u.Id);

        var now = DateTime.UtcNow;
        var reminderCount = 0;

        // Only load notifications created in the past 14 days to check for duplicates.
        // This avoids loading the entire Notifications table into memory as it grows.
        var cutoffDate = now.AddDays(-14);
        var recentEligibilityNotifications = await notificationRepo.FindAsync(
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
                var alreadyReminded = recentEligibilityNotifications.Any(n => n.UserId == user.Id);

                if (!alreadyReminded)
                {
                    try
                    {
                        await notificationService.SendNotificationToUserAsync(
                            user.Id,
                            "You Are Eligible to Donate Blood Again!",
                            $"Hello {user.FullName}, 90 days have passed since your last donation on {item.LastDonationDate:yyyy-MM-dd}. You are now eligible to donate blood again and help save lives!",
                            ct);

                        reminderCount++;
                    }
                    catch (Exception ex)
                    {
                        logger.LogError(ex, "BackgroundJob: Failed to send eligibility reminder to donor {UserId}.", user.Id);
                    }
                }
            }
        }

        logger.LogInformation("BackgroundJob: Dispatched {Count} eligibility reminders to donors.", reminderCount);
        return reminderCount;
    }
}
