using LifeLink.BLL.Hubs;
using LifeLink.Core.Common;
using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;
using LifeLink.Core.Exceptions;
using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace LifeLink.BLL.Services;

public class SosService(
    IUnitOfWork unitOfWork,
    ILocationService locationService,
    IHubContext<NotificationHub> notificationHub) : ISosService
{
    private const double HospitalRadiusKm = 50.0;
    private const double DonorRadiusKm = 25.0;

    private IGenericRepository<SosAlert> SosRepo => unitOfWork.Repository<SosAlert>();
    private IGenericRepository<Hospital> HospitalRepo => unitOfWork.Repository<Hospital>();
    private IGenericRepository<User> UserRepo => unitOfWork.Repository<User>();
    private IGenericRepository<Notification> NotificationRepo => unitOfWork.Repository<Notification>();

    public async Task<SosAlertResponseDto> TriggerSosAsync(int userId, TriggerSosDto dto, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var caller = await UserRepo.Query().FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new UnauthorizedException($"User with ID {userId} does not exist.");

        string? normalizedBloodType = null;
        if (!string.IsNullOrWhiteSpace(dto.BloodType))
        {
            if (!BloodTypes.IsValid(dto.BloodType))
            {
                throw new BadRequestException($"Invalid blood type '{dto.BloodType}'.");
            }
            normalizedBloodType = BloodTypes.Normalize(dto.BloodType);
        }

        var nearbyHospitals = await FindNearbyHospitalsAsync(dto.Latitude, dto.Longitude, ct);
        var nearbyHospitalIds = nearbyHospitals.Select(h => h.HospitalId).ToHashSet();

        var hospitalStaff = nearbyHospitalIds.Count > 0
            ? await UserRepo.Query()
                .Where(u => u.IsActive && u.HospitalId.HasValue && nearbyHospitalIds.Contains(u.HospitalId.Value) &&
                            (u.Role == AppRoles.Hospital || u.Role == AppRoles.HospitalAdmin))
                .ToListAsync(ct)
            : [];

        var cooldownCutoff = DateTime.UtcNow.AddDays(-90);
        var eligibleDonors = await UserRepo.Query()
            .Where(u => u.IsActive &&
                        u.Role == AppRoles.Donor &&
                        u.Id != userId &&
                        u.Latitude.HasValue &&
                        u.Longitude.HasValue &&
                        (!u.LastDonationDate.HasValue || u.LastDonationDate.Value <= cooldownCutoff))
            .ToListAsync(ct);

        var matchedDonors = eligibleDonors
            .Where(d => locationService.CalculateDistanceInKm(dto.Latitude, dto.Longitude, d.Latitude!.Value, d.Longitude!.Value) <= DonorRadiusKm &&
                        (normalizedBloodType is null || (BloodTypes.IsValid(d.BloodType) && BloodCompatibility.IsRbcCompatible(d.BloodType, normalizedBloodType))) &&
                        !EligibilityService.HasMedicalBlockerCore(d.MedicalHistory))
            .ToList();

        var sos = new SosAlert
        {
            UserId = userId,
            BloodType = normalizedBloodType,
            Latitude = dto.Latitude,
            Longitude = dto.Longitude,
            Status = "Active",
            Notes = dto.Notes?.Trim(),
            NotifiedHospitalsCount = nearbyHospitals.Count,
            NotifiedDonorsCount = matchedDonors.Count
        };

        await SosRepo.AddAsync(sos, ct);

        var notifications = new List<Notification>();
        var title = "EMERGENCY SOS ALERT";
        var body = $"SOS triggered by {caller.FullName}" +
                   (normalizedBloodType is not null ? $" ({normalizedBloodType})" : string.Empty) +
                   $" at ({dto.Latitude:F4}, {dto.Longitude:F4}).";

        foreach (var staff in hospitalStaff)
        {
            notifications.Add(new Notification
            {
                UserId = staff.Id,
                Title = title,
                Message = body,
                IsRead = false
            });
        }

        foreach (var donor in matchedDonors)
        {
            notifications.Add(new Notification
            {
                UserId = donor.Id,
                Title = title,
                Message = body,
                IsRead = false
            });
        }

        if (notifications.Count > 0)
        {
            await NotificationRepo.AddRangeAsync(notifications, ct);
        }

        await unitOfWork.CompleteAsync(ct);

        var response = MapToDto(sos, nearbyHospitals);
        await BroadcastSosAsync("SosAlertTriggered", response, hospitalStaff, matchedDonors, ct);
        return response;
    }

    public async Task<SosAlertResponseDto> GetSosStatusAsync(int sosId, int callerUserId, bool isPrivileged, CancellationToken ct = default)
    {
        var sos = await SosRepo.Query().FirstOrDefaultAsync(s => s.Id == sosId, ct)
            ?? throw new NotFoundException($"SOS alert with ID {sosId} was not found.");

        if (!isPrivileged && sos.UserId != callerUserId)
        {
            throw new ForbiddenException("You do not have permission to view this SOS alert.");
        }

        var nearbyHospitals = await FindNearbyHospitalsAsync(sos.Latitude, sos.Longitude, ct);
        return MapToDto(sos, nearbyHospitals);
    }

    public async Task<SosAlertResponseDto> CancelSosAsync(int sosId, int callerUserId, bool isAdmin, CancellationToken ct = default)
    {
        var sos = await SosRepo.GetByIdAsync(sosId, ct)
            ?? throw new NotFoundException($"SOS alert with ID {sosId} was not found.");

        if (!isAdmin && sos.UserId != callerUserId)
        {
            throw new ForbiddenException("You can only cancel your own SOS alert.");
        }

        if (!string.Equals(sos.Status, "Active", StringComparison.OrdinalIgnoreCase))
        {
            throw new ConflictException($"SOS alert #{sosId} is already '{sos.Status}' and cannot be cancelled.");
        }

        sos.Status = "Cancelled";
        sos.CancelledAtUtc = DateTime.UtcNow;
        sos.UpdatedAt = DateTime.UtcNow;
        SosRepo.Update(sos);
        await unitOfWork.CompleteAsync(ct);

        var nearbyHospitals = await FindNearbyHospitalsAsync(sos.Latitude, sos.Longitude, ct);
        var response = MapToDto(sos, nearbyHospitals);

        try
        {
            await notificationHub.Clients.Group("admins").SendAsync("SosAlertCancelled", response, ct);
            await notificationHub.Clients.Group("urgent-requests").SendAsync("SosAlertCancelled", response, ct);
        }
        catch
        {
            // SignalR push is best-effort.
        }

        return response;
    }

    private async Task<IReadOnlyList<SosNearbyHospitalDto>> FindNearbyHospitalsAsync(decimal lat, decimal lon, CancellationToken ct)
    {
        var hospitals = await HospitalRepo.Query()
            .Where(h => h.Status == "Approved")
            .ToListAsync(ct);

        return hospitals
            .Select(h => new
            {
                Hospital = h,
                DistanceKm = locationService.CalculateDistanceInKm((double)lat, (double)lon, h.Latitude, h.Longitude)
            })
            .Where(x => x.DistanceKm <= HospitalRadiusKm)
            .OrderBy(x => x.DistanceKm)
            .Take(10)
            .Select(x => new SosNearbyHospitalDto(
                x.Hospital.Id,
                x.Hospital.Name,
                x.Hospital.Address,
                x.Hospital.PhoneNumber,
                Math.Round(x.DistanceKm, 2),
                x.Hospital.Status))
            .ToList();
    }

    private async Task BroadcastSosAsync(
        string eventName,
        SosAlertResponseDto payload,
        IReadOnlyList<User> hospitalStaff,
        IReadOnlyList<User> matchedDonors,
        CancellationToken ct)
    {
        try
        {
            await notificationHub.Clients.Group("admins").SendAsync(eventName, payload, ct);
            await notificationHub.Clients.Group("urgent-requests").SendAsync(eventName, payload, ct);

            foreach (var staff in hospitalStaff)
            {
                await notificationHub.Clients.User(staff.Id.ToString()).SendAsync(eventName, payload, ct);
            }
            foreach (var donor in matchedDonors)
            {
                await notificationHub.Clients.User(donor.Id.ToString()).SendAsync(eventName, payload, ct);
            }
        }
        catch
        {
            // SignalR push is best-effort.
        }
    }

    private static SosAlertResponseDto MapToDto(SosAlert s, IReadOnlyList<SosNearbyHospitalDto> hospitals) =>
        new(
            s.Id,
            s.UserId,
            s.BloodType,
            s.Latitude,
            s.Longitude,
            s.Status,
            s.NotifiedHospitalsCount,
            s.NotifiedDonorsCount,
            s.CreatedAt,
            s.CancelledAtUtc,
            hospitals
        );
}
