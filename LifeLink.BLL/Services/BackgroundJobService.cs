using System.Data;
using LifeLink.Core.Common;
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
        var donationRepo = unitOfWork.Repository<BloodDonation>();

        var activeRequests = await requestRepo.FindAsync(
            r => !r.IsFulfilled &&
                 !r.IsCancelled &&
                 r.Status != "Expired" &&
                 r.Status != "Accepted" &&
                 r.Status != "In-Transit" &&
                 r.Status != "InProgress",
            ct);

        var activeRequestIdsWithDonations = (await donationRepo.FindAsync(
                d => d.DonationRequestId.HasValue &&
                     (d.Status == DonationStatuses.Pending ||
                      d.Status == DonationStatuses.Scheduled ||
                      d.Status == DonationStatuses.InTransit ||
                      d.Status == DonationStatuses.Active),
                ct))
            .Select(d => d.DonationRequestId!.Value)
            .ToHashSet();

        var now = DateTime.UtcNow;
        var expiredRequests = new List<DonationRequest>();

        foreach (var req in activeRequests)
        {
            if (activeRequestIdsWithDonations.Contains(req.Id))
            {
                continue;
            }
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

        var donations = await donationRepo.FindAsync(d => d.Status == DonationStatuses.Completed, ct);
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

        // Find the latest completed donation per user, also accounting for User.LastDonationDate (e.g. blood exchanges)
        var lastDonationByDonorId = donations
            .GroupBy(d => d.UserId)
            .ToDictionary(g => g.Key, g => g.Max(x => x.DonationDate));

        var latestDonationByDonor = users.Values
            .Select(u =>
            {
                DateTime? fromDonations = lastDonationByDonorId.TryGetValue(u.Id, out var dDate) ? dDate : null;
                DateTime? effective = (fromDonations, u.LastDonationDate) switch
                {
                    (not null, not null) => fromDonations.Value > u.LastDonationDate.Value ? fromDonations.Value : u.LastDonationDate.Value,
                    (not null, null) => fromDonations.Value,
                    (null, not null) => u.LastDonationDate.Value,
                    _ => null
                };
                return new { UserId = u.Id, LastDonationDate = effective };
            })
            .Where(x => x.LastDonationDate.HasValue)
            .Select(x => new { x.UserId, LastDonationDate = x.LastDonationDate!.Value })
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

    public async Task<int> NotifyPendingDonationVerificationsAsync(CancellationToken ct = default)
    {
        logger.LogInformation("BackgroundJob: Starting pending donation verification scan at {Time} UTC...", DateTime.UtcNow);

        using var scope = serviceScopeFactory.CreateScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var donationRepo = unitOfWork.Repository<BloodDonation>();
        var requestRepo = unitOfWork.Repository<DonationRequest>();
        var userRepo = unitOfWork.Repository<User>();
        var notificationRepo = unitOfWork.Repository<Notification>();

        var cutoff = DateTime.UtcNow.AddHours(-24);
        var pendingDonations = await donationRepo.FindAsync(
            d => d.Status == "Pending" && d.DonationDate < cutoff && d.DonationRequestId.HasValue,
            ct);

        if (pendingDonations.Count == 0)
        {
            logger.LogInformation("BackgroundJob: Created 0 pending donation verification notifications.");
            return 0;
        }

        var requestIds = pendingDonations
            .Select(d => d.DonationRequestId!.Value)
            .Distinct()
            .ToHashSet();

        var requests = (await requestRepo.FindAsync(r => requestIds.Contains(r.Id), ct))
            .ToDictionary(r => r.Id);

        var staffByHospital = (await userRepo.FindAsync(
                u => u.IsActive &&
                     u.HospitalId.HasValue &&
                     (u.Role == AppRoles.Hospital || u.Role == AppRoles.HospitalAdmin),
                ct))
            .GroupBy(u => u.HospitalId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        const string titlePrefix = "Pending donation verification #";
        var dedupCutoff = DateTime.UtcNow.AddDays(-7);
        var existingNotifications = await notificationRepo.FindAsync(
            n => n.Title.StartsWith(titlePrefix) && n.CreatedAt >= dedupCutoff,
            ct);
        var existingKeys = existingNotifications
            .Select(n => (n.UserId, n.Title))
            .ToHashSet();

        var createdCount = 0;
        var now = DateTime.UtcNow;

        foreach (var donation in pendingDonations)
        {
            if (!requests.TryGetValue(donation.DonationRequestId!.Value, out var request) ||
                !request.HospitalId.HasValue)
            {
                continue;
            }

            if (!staffByHospital.TryGetValue(request.HospitalId.Value, out var staffUsers))
            {
                continue;
            }

            var title = $"{titlePrefix}{donation.Id}";
            var message = $"Donation #{donation.Id} ({donation.BloodType}, {donation.UnitsDonated} unit(s)) has been pending hospital verification since {donation.DonationDate:yyyy-MM-dd HH:mm} UTC.";

            foreach (var staff in staffUsers)
            {
                if (!existingKeys.Add((staff.Id, title)))
                {
                    continue;
                }

                await notificationRepo.AddAsync(new Notification
                {
                    UserId = staff.Id,
                    Title = title,
                    Message = message,
                    CreatedAt = now,
                    IsRead = false
                }, ct);

                createdCount++;
            }
        }

        if (createdCount > 0)
        {
            await unitOfWork.CompleteAsync(ct);
        }

        logger.LogInformation("BackgroundJob: Created {Count} pending donation verification notifications.", createdCount);
        return createdCount;
    }

    public async Task<int> ExpireBloodBatchesAsync(CancellationToken ct = default)
    {
        logger.LogInformation("BackgroundJob: Starting daily blood batch expiry check at {Time} UTC...", DateTime.UtcNow);

        using var scope = serviceScopeFactory.CreateScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var notificationService = scope.ServiceProvider.GetRequiredService<INotificationService>();

        var batchRepo = unitOfWork.Repository<BloodBatch>();
        var inventoryRepo = unitOfWork.Repository<BloodInventory>();
        var userRepo = unitOfWork.Repository<User>();

        var now = DateTime.UtcNow;
        IReadOnlyList<BloodBatch> expiredBatches;

        await unitOfWork.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            // Re-read inside the serializable transaction so concurrent batch writes cannot be lost.
            expiredBatches = await batchRepo.FindAsync(
                b => !b.IsExpired && b.ExpiresAtUtc <= now,
                ct);

            if (expiredBatches.Count == 0)
            {
                await unitOfWork.CommitTransactionAsync(ct);
                logger.LogInformation("BackgroundJob: No blood batches expired.");
                return 0;
            }

            foreach (var batch in expiredBatches)
            {
                batch.IsExpired = true;
                batchRepo.Update(batch);
            }

            await unitOfWork.CompleteAsync(ct);

            // Recompute stock from remaining unexpired batches instead of blindly decrementing.
            var groups = expiredBatches.GroupBy(b => (b.HospitalId, b.BloodType)).ToList();
            foreach (var group in groups)
            {
                var activeTotal = (await batchRepo.FindAsync(
                        b => b.HospitalId == group.Key.HospitalId &&
                             b.BloodType == group.Key.BloodType &&
                             !b.IsExpired &&
                             b.ExpiresAtUtc > now &&
                             b.Units > 0,
                        ct))
                    .Sum(b => b.Units);

                var stock = await inventoryRepo.FirstOrDefaultAsync(
                    i => i.HospitalId == group.Key.HospitalId && i.BloodType == group.Key.BloodType,
                    ct);

                if (stock is null)
                {
                    await inventoryRepo.AddAsync(new BloodInventory
                    {
                        HospitalId = group.Key.HospitalId,
                        BloodType = group.Key.BloodType,
                        UnitsAvailable = activeTotal,
                        LastUpdated = now
                    }, ct);
                }
                else if (stock.UnitsAvailable != activeTotal)
                {
                    stock.UnitsAvailable = activeTotal;
                    stock.LastUpdated = now;
                    inventoryRepo.Update(stock);
                }
            }

            await unitOfWork.CompleteAsync(ct);
            await unitOfWork.CommitTransactionAsync(ct);
        }
        catch
        {
            await unitOfWork.RollbackTransactionAsync(ct);
            throw;
        }

        var batchesByHospital = expiredBatches.GroupBy(b => b.HospitalId);
        foreach (var hospitalGroup in batchesByHospital)
        {
            try
            {
                var hospitalId = hospitalGroup.Key;
                var totalExpiredUnits = hospitalGroup.Sum(b => b.Units);
                var bloodTypesSummary = string.Join(", ", hospitalGroup.Select(b => b.BloodType).Distinct());

                var staffUsers = await userRepo.FindAsync(
                    u => u.IsActive &&
                         u.HospitalId == hospitalId &&
                         (u.Role == AppRoles.Hospital || u.Role == AppRoles.HospitalAdmin),
                    ct);

                foreach (var staff in staffUsers)
                {
                    await notificationService.SendNotificationToUserAsync(
                        staff.Id,
                        "Expired Blood Batches Alert",
                        $"{hospitalGroup.Count()} blood batch(es) ({totalExpiredUnits} unit(s), types: {bloodTypesSummary}) have expired and been removed from available inventory.",
                        ct);
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "BackgroundJob: Failed to send batch expiry notification for hospital {HospitalId}.", hospitalGroup.Key);
            }
        }

        logger.LogInformation("BackgroundJob: Marked {Count} blood batches as expired.", expiredBatches.Count);
        return expiredBatches.Count;
    }
}
