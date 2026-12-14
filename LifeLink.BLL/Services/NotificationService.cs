using LifeLink.BLL.Hubs;
using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;
using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace LifeLink.BLL.Services;

/// <summary>
/// Service responsible for real-time SignalR notifications and persistent database alerts.
/// </summary>
public class NotificationService(
    IUnitOfWork unitOfWork,
    IHubContext<NotificationHub> hubContext,
    ILocationService locationService,
    ILogger<NotificationService> logger) : INotificationService
{
    private IGenericRepository<Notification> NotificationRepo => unitOfWork.Repository<Notification>();
    private IGenericRepository<User> UserRepo => unitOfWork.Repository<User>();
    private IGenericRepository<DonationRequest> RequestRepo => unitOfWork.Repository<DonationRequest>();

    public async Task<Notification> SendNotificationToUserAsync(int userId, string title, string message, CancellationToken ct = default)
    {
        var notification = new Notification
        {
            UserId = userId,
            Title = title,
            Message = message,
            IsRead = false,
            CreatedAt = DateTime.UtcNow
        };

        await NotificationRepo.AddAsync(notification, ct);
        await unitOfWork.CompleteAsync(ct);

        var payload = new
        {
            id = notification.Id,
            userId = notification.UserId,
            title = notification.Title,
            message = notification.Message,
            createdAt = notification.CreatedAt
        };

        try
        {
            await hubContext.Clients.User(userId.ToString()).SendAsync("ReceiveNotification", payload, ct);
            await hubContext.Clients.Group($"user_{userId}").SendAsync("ReceiveNotification", payload, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to send real-time SignalR push to user {UserId}.", userId);
        }

        return notification;
    }

    public async Task<int> BroadcastUrgentRequestAsync(int donationRequestId, double radiusKm = 25.0, CancellationToken ct = default)
    {
        var request = await RequestRepo.GetByIdAsync(donationRequestId, ct);
        if (request is null)
        {
            logger.LogWarning("Cannot broadcast urgent request: ID {RequestId} not found.", donationRequestId);
            return 0;
        }

        var allDonors = await UserRepo.FindAsync(
            u => u.IsActive &&
                 u.Latitude.HasValue &&
                 u.Longitude.HasValue &&
                 (string.IsNullOrEmpty(request.BloodType) || u.BloodType == request.BloodType),
            ct);

        var notifications = new List<Notification>();
        var alertTitle = $"URGENT: Blood Type {request.BloodType} Needed!";

        foreach (var donor in allDonors)
        {
            if (donor.Id == request.UserId) continue; // Don't notify the requester themselves

            var distance = locationService.CalculateDistanceInKm(
                request.Latitude,
                request.Longitude,
                donor.Latitude!.Value,
                donor.Longitude!.Value);

            if (distance <= radiusKm)
            {
                var alertMessage = $"Urgent request for {request.PatientName} ({request.UnitsNeeded} units of {request.BloodType}) located {distance:F1} km away at {request.HospitalName ?? request.Address}. Urgency: {request.UrgencyLevel}.";

                notifications.Add(new Notification
                {
                    UserId = donor.Id,
                    Title = alertTitle,
                    Message = alertMessage,
                    IsRead = false,
                    CreatedAt = DateTime.UtcNow
                });

                // Real-time SignalR push
                var payload = new
                {
                    requestId = request.Id,
                    patientName = request.PatientName,
                    bloodType = request.BloodType,
                    urgencyLevel = request.UrgencyLevel,
                    distanceKm = Math.Round(distance, 1),
                    hospitalName = request.HospitalName,
                    address = request.Address,
                    createdAt = DateTime.UtcNow
                };

                _ = hubContext.Clients.User(donor.Id.ToString()).SendAsync("UrgentBloodRequestAlert", payload, ct);
                _ = hubContext.Clients.Group($"user_{donor.Id}").SendAsync("UrgentBloodRequestAlert", payload, ct);
            }
        }

        // Also broadcast to public urgent-requests group and blood group topic
        var broadcastPayload = new
        {
            requestId = request.Id,
            patientName = request.PatientName,
            bloodType = request.BloodType,
            urgencyLevel = request.UrgencyLevel,
            latitude = request.Latitude,
            longitude = request.Longitude,
            hospitalName = request.HospitalName,
            createdAt = DateTime.UtcNow
        };

        await hubContext.Clients.Group("urgent-requests").SendAsync("UrgentBloodRequestAlert", broadcastPayload, ct);
        await hubContext.Clients.Group($"blood_{request.BloodType.ToUpperInvariant()}").SendAsync("UrgentBloodRequestAlert", broadcastPayload, ct);

        if (notifications.Count > 0)
        {
            await NotificationRepo.AddRangeAsync(notifications, ct);
            await unitOfWork.CompleteAsync(ct);
        }

        return notifications.Count;
    }
}
