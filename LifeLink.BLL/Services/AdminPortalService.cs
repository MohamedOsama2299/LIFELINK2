using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using LifeLink.BLL.Hubs;
using LifeLink.Core.Common;
using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;
using LifeLink.Core.Exceptions;
using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LifeLink.BLL.Services;

/// <summary>
/// Service implementation for the global LifeLink Admin Portal (SuperAdmin / Admin).
/// </summary>
public class AdminPortalService(
    IUnitOfWork unitOfWork,
    IHubContext<NotificationHub> notificationHub,
    IGeocodingService geocodingService) : IAdminPortalService
{
    private IGenericRepository<Hospital> HospitalRepo => unitOfWork.Repository<Hospital>();
    private IGenericRepository<DonationRequest> RequestRepo => unitOfWork.Repository<DonationRequest>();
    private IGenericRepository<BloodDonation> DonationRepo => unitOfWork.Repository<BloodDonation>();
    private IGenericRepository<BloodInventory> InventoryRepo => unitOfWork.Repository<BloodInventory>();
    private IGenericRepository<BloodBatch> BatchRepo => unitOfWork.Repository<BloodBatch>();
    private IGenericRepository<AppointmentSlot> SlotRepo => unitOfWork.Repository<AppointmentSlot>();
    private IGenericRepository<User> UserRepo => unitOfWork.Repository<User>();
    private IGenericRepository<Notification> NotificationRepo => unitOfWork.Repository<Notification>();

    // ─────────────────────────────────────────────────────────────────────────
    //  1. Hospitals & Hospital Details
    // ─────────────────────────────────────────────────────────────────────────

    public async Task<AdminPagedResultDto<AdminHospitalListItemDto>> GetHospitalsAsync(
        AdminHospitalQueryDto query,
        CancellationToken ct = default)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize <= 0 ? 10 : query.PageSize, 1, 100);

        var q = HospitalRepo.Query();

        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            var status = query.Status.Trim();
            q = q.Where(h => h.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLower();
            q = q.Where(h =>
                h.Name.ToLower().Contains(term) ||
                h.City.ToLower().Contains(term) ||
                h.Address.ToLower().Contains(term) ||
                h.Email.ToLower().Contains(term) ||
                h.PhoneNumber.Contains(term));
        }

        var totalCount = await q.CountAsync(ct);
        var totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling((double)totalCount / pageSize);

        var hospitals = await q
            .OrderByDescending(h => h.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var hospitalIds = hospitals.Select(h => h.Id).ToList();
        var requestCounts = hospitalIds.Count > 0
            ? await RequestRepo.Query()
                .Where(r => r.HospitalId.HasValue && hospitalIds.Contains(r.HospitalId.Value))
                .GroupBy(r => r.HospitalId!.Value)
                .Select(g => new { HospitalId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.HospitalId, x => x.Count, ct)
            : [];

        var items = hospitals.Select(h => new AdminHospitalListItemDto(
            Id: h.Id,
            Name: h.Name,
            City: h.City,
            Address: h.Address,
            Phone: h.PhoneNumber,
            Email: h.Email,
            Status: h.Status,
            RequestsCount: requestCounts.GetValueOrDefault(h.Id),
            BedsCount: h.BedsCount,
            FoundedYear: h.FoundedYear,
            Latitude: h.Latitude,
            Longitude: h.Longitude,
            CreatedAt: h.CreatedAt
        )).ToList();

        return new AdminPagedResultDto<AdminHospitalListItemDto>(items, totalCount, page, pageSize, totalPages);
    }

    public async Task<AdminHospitalDetailDto> GetHospitalByIdAsync(int id, CancellationToken ct = default)
    {
        var hospital = await HospitalRepo.Query().FirstOrDefaultAsync(h => h.Id == id, ct)
            ?? throw new NotFoundException($"Hospital with ID {id} was not found.");

        return await BuildHospitalDetailDtoAsync(hospital, ct);
    }

    public async Task<AdminHospitalDetailDto> CreateHospitalAsync(AdminCreateHospitalDto dto, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var address = dto.Address.Trim();
        var city = dto.City?.Trim() ?? string.Empty;

        double? resolvedLat = dto.Latitude;
        double? resolvedLon = dto.Longitude;
        if (!resolvedLat.HasValue || !resolvedLon.HasValue)
        {
            var (geoLat, geoLon) = await geocodingService.GeocodeAsync(address, city, ct);
            resolvedLat ??= geoLat;
            resolvedLon ??= geoLon;
        }

        var hospitalId = await GenerateUniqueHospitalIdAsync(ct);

        var hospital = new Hospital
        {
            Id = hospitalId,
            Name = dto.Name.Trim(),
            City = city,
            Address = address,
            PhoneNumber = dto.PhoneNumber.Trim(),
            Email = dto.Email?.Trim() ?? string.Empty,
            Status = ResolveHospitalStatus(dto.Status, dto.IsActive, "Approved"),
            BedsCount = dto.BedsCount,
            FoundedYear = dto.FoundedYear,
            Latitude = resolvedLat ?? 0,
            Longitude = resolvedLon ?? 0
        };

        await HospitalRepo.AddAsync(hospital, ct);
        await unitOfWork.CompleteAsync(ct);

        return await BuildHospitalDetailDtoAsync(hospital, ct);
    }

    private async Task<int> GenerateUniqueHospitalIdAsync(CancellationToken ct)
    {
        const int maxAttempts = 20;
        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            var candidateId = Random.Shared.Next(100000, 1000000);
            var exists = await HospitalRepo.Query()
                .IgnoreQueryFilters()
                .AnyAsync(h => h.Id == candidateId, ct);
            if (!exists)
            {
                return candidateId;
            }
        }

        throw new InvalidOperationException("Unable to generate a unique 6-digit hospital ID after multiple attempts.");
    }

    public async Task<AdminHospitalDetailDto> UpdateHospitalAsync(int id, AdminUpdateHospitalDto dto, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var hospital = await HospitalRepo.GetByIdAsync(id, ct)
            ?? throw new NotFoundException($"Hospital with ID {id} was not found.");

        var newAddress = dto.Address.Trim();
        var newCity = dto.City?.Trim() ?? string.Empty;
        var addressOrCityChanged =
            !string.Equals(hospital.Address, newAddress, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(hospital.City, newCity, StringComparison.OrdinalIgnoreCase);

        double? resolvedLat = dto.Latitude;
        double? resolvedLon = dto.Longitude;
        if ((!resolvedLat.HasValue || !resolvedLon.HasValue) &&
            (addressOrCityChanged || (hospital.Latitude == 0 && hospital.Longitude == 0)))
        {
            var (geoLat, geoLon) = await geocodingService.GeocodeAsync(newAddress, newCity, ct);
            resolvedLat ??= geoLat;
            resolvedLon ??= geoLon;
        }

        hospital.Name = dto.Name.Trim();
        hospital.City = newCity;
        hospital.Address = newAddress;
        hospital.PhoneNumber = dto.PhoneNumber.Trim();
        hospital.Email = dto.Email?.Trim() ?? string.Empty;
        hospital.Status = ResolveHospitalStatus(dto.Status, dto.IsActive, hospital.Status);
        hospital.BedsCount = dto.BedsCount;
        hospital.FoundedYear = dto.FoundedYear;
        if (resolvedLat.HasValue) hospital.Latitude = resolvedLat.Value;
        if (resolvedLon.HasValue) hospital.Longitude = resolvedLon.Value;
        hospital.UpdatedAt = DateTime.UtcNow;

        HospitalRepo.Update(hospital);
        await unitOfWork.CompleteAsync(ct);

        return await BuildHospitalDetailDtoAsync(hospital, ct);
    }

    private static string ResolveHospitalStatus(string? status, bool? isActive, string fallbackStatus)
    {
        if (!string.IsNullOrWhiteSpace(status))
        {
            return status.Trim().ToLowerInvariant() switch
            {
                "active" or "approved" => "Approved",
                "inactive" or "disabled" => "Disabled",
                "pending" => "Pending",
                _ => throw new BadRequestException($"Invalid hospital status '{status}'. Accepted values: Active, Inactive, Approved, Pending, Disabled.")
            };
        }

        if (isActive.HasValue)
        {
            return isActive.Value ? "Approved" : "Disabled";
        }

        return fallbackStatus;
    }

    public async Task<AdminHospitalDetailDto> ApproveHospitalAsync(int id, CancellationToken ct = default)
    {
        var hospital = await HospitalRepo.GetByIdAsync(id, ct)
            ?? throw new NotFoundException($"Hospital with ID {id} was not found.");

        if (string.Equals(hospital.Status, "Approved", StringComparison.OrdinalIgnoreCase))
        {
            throw new ConflictException($"Hospital with ID {id} is already approved.");
        }

        hospital.Status = "Approved";
        hospital.UpdatedAt = DateTime.UtcNow;
        HospitalRepo.Update(hospital);
        await unitOfWork.CompleteAsync(ct);

        return await BuildHospitalDetailDtoAsync(hospital, ct);
    }

    public async Task<AdminHospitalDetailDto> DisableHospitalAsync(int id, CancellationToken ct = default)
    {
        var hospital = await HospitalRepo.GetByIdAsync(id, ct)
            ?? throw new NotFoundException($"Hospital with ID {id} was not found.");

        if (string.Equals(hospital.Status, "Disabled", StringComparison.OrdinalIgnoreCase))
        {
            throw new ConflictException($"Hospital with ID {id} is already disabled.");
        }

        hospital.Status = "Disabled";
        hospital.UpdatedAt = DateTime.UtcNow;
        HospitalRepo.Update(hospital);
        await unitOfWork.CompleteAsync(ct);

        return await BuildHospitalDetailDtoAsync(hospital, ct);
    }

    public async Task DeleteHospitalAsync(int id, CancellationToken ct = default)
    {
        var hospital = await HospitalRepo.GetByIdAsync(id, ct)
            ?? throw new NotFoundException($"Hospital with ID {id} was not found.");

        var hasBlockingRefs =
            await UserRepo.Query().AnyAsync(u => u.HospitalId == id, ct) ||
            await RequestRepo.Query().AnyAsync(r => r.HospitalId == id, ct) ||
            await InventoryRepo.Query().AnyAsync(i => i.HospitalId == id && i.UnitsAvailable > 0, ct) ||
            await BatchRepo.Query().AnyAsync(b => b.HospitalId == id && b.Units > 0, ct) ||
            await SlotRepo.Query().AnyAsync(s => s.HospitalId == id, ct) ||
            await DonationRepo.Query().AnyAsync(d => d.VerifiedByHospitalId == id || d.TargetHospitalId == id, ct);

        if (hasBlockingRefs)
        {
            throw new ConflictException($"Hospital with ID {id} has linked staff, requests, inventory, or appointments and cannot be deleted. Disable it instead.");
        }

        try
        {
            HospitalRepo.Delete(hospital);
            await unitOfWork.CompleteAsync(ct);
        }
        catch (DbUpdateException ex) when (IsForeignKeyViolation(ex))
        {
            throw new ConflictException($"Hospital with ID {id} cannot be deleted because it is referenced by existing records.", ex);
        }
    }

    private async Task<AdminHospitalDetailDto> BuildHospitalDetailDtoAsync(Hospital h, CancellationToken ct)
    {
        var requestsCount = await RequestRepo.Query().CountAsync(r => r.HospitalId == h.Id, ct);
        var staffCount = await UserRepo.Query().CountAsync(u => u.HospitalId == h.Id, ct);
        var completedDonations = await DonationRepo.Query()
            .CountAsync(d => d.Status == DonationStatuses.Completed &&
                             (d.VerifiedByHospitalId == h.Id || d.TargetHospitalId == h.Id), ct);
        var totalBloodUnits = await InventoryRepo.Query()
            .Where(i => i.HospitalId == h.Id)
            .SumAsync(i => (int?)i.UnitsAvailable, ct) ?? 0;

        return new AdminHospitalDetailDto(
            Id: h.Id,
            Name: h.Name,
            City: h.City,
            Address: h.Address,
            Phone: h.PhoneNumber,
            Email: h.Email,
            Status: h.Status,
            RequestsCount: requestsCount,
            BedsCount: h.BedsCount,
            FoundedYear: h.FoundedYear,
            Latitude: h.Latitude,
            Longitude: h.Longitude,
            StaffCount: staffCount,
            CompletedDonationsCount: completedDonations,
            TotalBloodUnits: totalBloodUnits,
            CreatedAt: h.CreatedAt,
            UpdatedAt: h.UpdatedAt
        );
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  2. Blood Requests
    // ─────────────────────────────────────────────────────────────────────────

    public async Task<AdminPagedResultDto<AdminBloodRequestItemDto>> GetBloodRequestsAsync(
        AdminBloodRequestQueryDto query,
        CancellationToken ct = default)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize <= 0 ? 10 : query.PageSize, 1, 100);

        var q = RequestRepo.Query();

        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            var status = query.Status.Trim();
            q = q.Where(r => r.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(query.Priority))
        {
            if (UrgencyLevels.TryNormalize(query.Priority, out var normPriority))
            {
                q = q.Where(r => r.UrgencyLevel == normPriority);
            }
            else
            {
                var rawPriority = query.Priority.Trim();
                q = q.Where(r => r.UrgencyLevel == rawPriority);
            }
        }

        if (!string.IsNullOrWhiteSpace(query.BloodType))
        {
            var bt = BloodTypes.Normalize(query.BloodType);
            q = q.Where(r => r.BloodType == bt);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLower();
            q = q.Where(r =>
                r.PatientName.ToLower().Contains(term) ||
                (r.HospitalName != null && r.HospitalName.ToLower().Contains(term)) ||
                r.BloodType.ToLower().Contains(term) ||
                r.Address.ToLower().Contains(term));
        }

        var totalCount = await q.CountAsync(ct);
        var totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling((double)totalCount / pageSize);

        var asc = string.Equals(query.SortDir, "asc", StringComparison.OrdinalIgnoreCase);
        q = (query.SortBy?.Trim().ToLowerInvariant()) switch
        {
            "patientname" => asc ? q.OrderBy(r => r.PatientName) : q.OrderByDescending(r => r.PatientName),
            "bloodtype" => asc ? q.OrderBy(r => r.BloodType) : q.OrderByDescending(r => r.BloodType),
            "units" => asc ? q.OrderBy(r => r.UnitsNeeded) : q.OrderByDescending(r => r.UnitsNeeded),
            "priority" => asc ? q.OrderBy(r => r.UrgencyLevel) : q.OrderByDescending(r => r.UrgencyLevel),
            "status" => asc ? q.OrderBy(r => r.Status) : q.OrderByDescending(r => r.Status),
            _ => asc ? q.OrderBy(r => r.CreatedAt) : q.OrderByDescending(r => r.CreatedAt)
        };

        var rows = await q
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var items = rows.Select(r => new AdminBloodRequestItemDto(
            Id: r.Id,
            RequestId: $"REQ-{r.Id:D5}",
            PatientName: r.PatientName,
            BloodType: r.BloodType,
            HospitalName: r.HospitalName ?? "Unspecified",
            HospitalId: r.HospitalId,
            Units: r.UnitsNeeded,
            Priority: r.UrgencyLevel,
            Status: r.Status,
            CreatedAt: r.CreatedAt
        )).ToList();

        return new AdminPagedResultDto<AdminBloodRequestItemDto>(items, totalCount, page, pageSize, totalPages);
    }

    public async Task<AdminBloodRequestItemDto> CreateBloodRequestAsync(
        int adminUserId,
        AdminCreateBloodRequestDto dto,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (!BloodTypes.IsValid(dto.BloodType))
        {
            throw new BadRequestException($"Invalid blood type '{dto.BloodType}'. Accepted values: {string.Join(", ", BloodTypes.All)}.");
        }

        if (!UrgencyLevels.TryNormalize(dto.Priority, out var normalizedPriority))
        {
            throw new BadRequestException($"Invalid priority '{dto.Priority}'. Accepted values: {string.Join(", ", UrgencyLevels.AcceptedInputs)}.");
        }

        if (dto.ExpiresAt.HasValue && dto.ExpiresAt.Value <= DateTime.UtcNow)
        {
            throw new BadRequestException("ExpiresAt must be in the future.");
        }

        Hospital? targetHospital = null;
        if (dto.HospitalId.HasValue)
        {
            if (dto.HospitalId.Value <= 0)
            {
                throw new BadRequestException("HospitalId must be a positive integer.");
            }

            targetHospital = await HospitalRepo.Query().FirstOrDefaultAsync(h => h.Id == dto.HospitalId.Value, ct)
                ?? throw new NotFoundException($"Hospital with ID {dto.HospitalId.Value} was not found.");
        }

        var request = new DonationRequest
        {
            UserId = adminUserId,
            PatientName = dto.PatientName.Trim(),
            BloodType = BloodTypes.Normalize(dto.BloodType),
            UnitsNeeded = dto.Units,
            UrgencyLevel = normalizedPriority,
            Status = "Pending",
            HospitalId = targetHospital?.Id,
            HospitalName = !string.IsNullOrWhiteSpace(dto.HospitalName) ? dto.HospitalName.Trim() : targetHospital?.Name,
            Address = !string.IsNullOrWhiteSpace(dto.Address) ? dto.Address.Trim() : (targetHospital?.Address ?? string.Empty),
            ContactPhone = !string.IsNullOrWhiteSpace(dto.ContactPhone) ? dto.ContactPhone.Trim() : targetHospital?.PhoneNumber,
            Latitude = dto.Latitude != 0 ? dto.Latitude : (decimal)(targetHospital?.Latitude ?? 0),
            Longitude = dto.Longitude != 0 ? dto.Longitude : (decimal)(targetHospital?.Longitude ?? 0),
            ExpiresAt = dto.ExpiresAt,
            Notes = dto.Notes?.Trim()
        };

        await RequestRepo.AddAsync(request, ct);
        await unitOfWork.CompleteAsync(ct);

        if (normalizedPriority == UrgencyLevels.Critical || normalizedPriority == UrgencyLevels.Urgent)
        {
            await BroadcastAdminEmergencyAsync("EmergencyCreated", request, ct);
        }

        return new AdminBloodRequestItemDto(
            Id: request.Id,
            RequestId: $"REQ-{request.Id:D5}",
            PatientName: request.PatientName,
            BloodType: request.BloodType,
            HospitalName: request.HospitalName ?? "Unspecified",
            HospitalId: request.HospitalId,
            Units: request.UnitsNeeded,
            Priority: request.UrgencyLevel,
            Status: request.Status,
            CreatedAt: request.CreatedAt
        );
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  3. Emergencies
    // ─────────────────────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<AdminEmergencyItemDto>> GetEmergenciesAsync(CancellationToken ct = default)
    {
        var requests = await RequestRepo.Query()
            .Include(r => r.Hospital)
            .Where(r => !r.IsExchange &&
                        (r.UrgencyLevel == UrgencyLevels.Critical || r.UrgencyLevel == UrgencyLevels.Urgent))
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(ct);

        return requests.Select(MapEmergencyItem).ToList();
    }

    public async Task<AdminEmergencyItemDto> ResolveEmergencyAsync(int id, CancellationToken ct = default)
    {
        var request = await RequestRepo.Query(asNoTracking: false)
            .Include(r => r.Hospital)
            .FirstOrDefaultAsync(r => r.Id == id, ct)
            ?? throw new NotFoundException($"Emergency request with ID {id} was not found.");

        if (request.IsFulfilled || string.Equals(request.Status, "Fulfilled", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(request.Status, "Completed", StringComparison.OrdinalIgnoreCase))
        {
            throw new ConflictException($"Emergency request with ID {id} is already resolved.");
        }

        if (request.IsCancelled || string.Equals(request.Status, "Cancelled", StringComparison.OrdinalIgnoreCase))
        {
            throw new ConflictException($"Emergency request with ID {id} has been cancelled and cannot be resolved.");
        }

        var now = DateTime.UtcNow;
        var activeDonations = await DonationRepo.Query(asNoTracking: false)
            .Where(d => d.DonationRequestId == id &&
                        (d.Status == DonationStatuses.Pending ||
                         d.Status == DonationStatuses.Scheduled ||
                         d.Status == DonationStatuses.InTransit ||
                         d.Status == DonationStatuses.Active))
            .ToListAsync(ct);

        foreach (var activeDonation in activeDonations)
        {
            activeDonation.Status = DonationStatuses.Cancelled;
            activeDonation.UpdatedAt = now;
            activeDonation.Notes = string.IsNullOrWhiteSpace(activeDonation.Notes)
                ? $"Cancelled because emergency #{id} was resolved by Admin."
                : $"{activeDonation.Notes} | Cancelled because emergency #{id} was resolved by Admin.";
            DonationRepo.Update(activeDonation);
        }

        request.IsFulfilled = true;
        request.Status = "Fulfilled";
        request.CompletedAt = now;
        request.UpdatedAt = now;
        RequestRepo.Update(request);

        await unitOfWork.CompleteAsync(ct);

        var dto = MapEmergencyItem(request);
        await BroadcastAdminEmergencyAsync("EmergencyResolved", request, ct);
        return dto;
    }

    private static AdminEmergencyItemDto MapEmergencyItem(DonationRequest r)
    {
        var status = r.IsFulfilled || string.Equals(r.Status, "Fulfilled", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(r.Status, "Completed", StringComparison.OrdinalIgnoreCase)
            ? "Resolved"
            : (string.Equals(r.Status, "Accepted", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(r.Status, "In-Transit", StringComparison.OrdinalIgnoreCase)
                ? "Responding"
                : "Active");

        var hospitalName = r.Hospital?.Name ?? r.HospitalName ?? "Unspecified";
        var hospitalPhone = r.Hospital?.PhoneNumber ?? r.ContactPhone ?? string.Empty;
        var locationLabel = !string.IsNullOrWhiteSpace(r.Address)
            ? r.Address
            : $"{r.Latitude:F4}, {r.Longitude:F4}";

        return new AdminEmergencyItemDto(
            Id: r.Id,
            Code: $"EMG-{r.Id:D5}",
            BloodType: r.BloodType,
            Severity: r.UrgencyLevel,
            Status: status,
            HospitalName: hospitalName,
            HospitalPhone: hospitalPhone,
            LocationLabel: locationLabel,
            Latitude: r.Latitude,
            Longitude: r.Longitude,
            UnitsNeeded: r.UnitsNeeded,
            CreatedAt: r.CreatedAt,
            ResolvedAt: r.CompletedAt
        );
    }

    private async Task BroadcastAdminEmergencyAsync(string eventName, DonationRequest request, CancellationToken ct)
    {
        try
        {
            var payload = MapEmergencyItem(request);
            await notificationHub.Clients.Group("admins").SendAsync(eventName, payload, ct);
        }
        catch
        {
            // SignalR broadcast is best-effort and must not fail DB commits.
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  4. Donations
    // ─────────────────────────────────────────────────────────────────────────

    public async Task<AdminDonationSummaryDto> GetDonationsSummaryAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);

        var totalDonations = await DonationRepo.Query().CountAsync(ct);
        var thisMonth = await DonationRepo.Query().CountAsync(d => d.DonationDate >= monthStart, ct);
        var withCertificate = await DonationRepo.Query()
            .CountAsync(d => d.Status == DonationStatuses.Completed && d.IsVerifiedByHospital, ct);
        var livesSaved = await DonationRepo.Query()
            .Where(d => d.Status == DonationStatuses.Completed)
            .SumAsync(d => (int?)(d.UnitsDonated > 0 ? d.UnitsDonated : 1), ct) ?? 0;

        return new AdminDonationSummaryDto(totalDonations, thisMonth, withCertificate, livesSaved);
    }

    public async Task<AdminPagedResultDto<AdminDonationItemDto>> GetDonationsAsync(
        AdminDonationQueryDto query,
        CancellationToken ct = default)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize <= 0 ? 10 : query.PageSize, 1, 100);

        var q = BuildDonationFilterQuery(query);
        var totalCount = await q.CountAsync(ct);
        var totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling((double)totalCount / pageSize);

        var rows = await q
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var items = rows.Select(MapDonationItem).ToList();
        return new AdminPagedResultDto<AdminDonationItemDto>(items, totalCount, page, pageSize, totalPages);
    }

    public async Task<AdminExportFileDto> ExportDonationsAsync(
        string format,
        AdminDonationQueryDto query,
        CancellationToken ct = default)
    {
        var normalizedFormat = (format ?? "csv").Trim().ToLowerInvariant();
        if (normalizedFormat is not ("csv" or "pdf"))
        {
            throw new BadRequestException("Unsupported export format. Supported formats: csv, pdf.");
        }

        var rows = await BuildDonationFilterQuery(query)
            .Take(5000)
            .ToListAsync(ct);
        var items = rows.Select(MapDonationItem).ToList();

        if (normalizedFormat == "csv")
        {
            var sb = new StringBuilder();
            sb.AppendLine("Id,DonorName,DonorEmail,BloodType,UnitsDonated,Status,HospitalName,CertificateIssued,DonationDateUtc");
            foreach (var item in items)
            {
                sb.AppendLine(string.Join(",",
                    item.Id.ToString(CultureInfo.InvariantCulture),
                    EscapeCsv(item.DonorName),
                    EscapeCsv(item.DonorEmail),
                    EscapeCsv(item.BloodType),
                    item.UnitsDonated.ToString(CultureInfo.InvariantCulture),
                    EscapeCsv(item.Status),
                    EscapeCsv(item.HospitalName),
                    item.CertificateIssued ? "Yes" : "No",
                    item.DonationDate.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)));
            }

            return new AdminExportFileDto(
                Encoding.UTF8.GetBytes(sb.ToString()),
                "text/csv; charset=utf-8",
                $"lifelink-donations-{DateTime.UtcNow:yyyyMMddHHmmss}.csv");
        }

        var lines = new List<string>
        {
            "LifeLink Admin Portal - Donations Export",
            $"Generated UTC: {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}",
            $"Total Records: {items.Count}",
            "------------------------------------------------------------------------"
        };
        foreach (var item in items)
        {
            lines.Add($"#{item.Id} | {item.DonorName} | {item.BloodType} | {item.UnitsDonated}u | {item.Status} | {item.HospitalName} | Cert:{(item.CertificateIssued ? "Yes" : "No")} | {item.DonationDate:yyyy-MM-dd}");
        }

        return new AdminExportFileDto(
            BuildSimplePdf(lines),
            "application/pdf",
            $"lifelink-donations-{DateTime.UtcNow:yyyyMMddHHmmss}.pdf");
    }

    private IQueryable<BloodDonation> BuildDonationFilterQuery(AdminDonationQueryDto query)
    {
        var q = DonationRepo.Query()
            .Include(d => d.User)
            .Include(d => d.VerifiedByHospital)
            .Include(d => d.TargetHospital)
            .Include(d => d.DonationRequest)
                .ThenInclude(r => r!.Hospital)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            var status = query.Status.Trim();
            q = q.Where(d => d.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(query.BloodType))
        {
            var bt = BloodTypes.Normalize(query.BloodType);
            q = q.Where(d => d.BloodType == bt);
        }

        if (query.HospitalId.HasValue)
        {
            var hid = query.HospitalId.Value;
            q = q.Where(d => d.VerifiedByHospitalId == hid ||
                             d.TargetHospitalId == hid ||
                             (d.DonationRequest != null && d.DonationRequest.HospitalId == hid));
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLower();
            q = q.Where(d =>
                d.BloodType.ToLower().Contains(term) ||
                d.User.FullName.ToLower().Contains(term) ||
                d.User.Email.ToLower().Contains(term) ||
                (d.VerifiedByHospital != null && d.VerifiedByHospital.Name.ToLower().Contains(term)) ||
                (d.TargetHospital != null && d.TargetHospital.Name.ToLower().Contains(term)));
        }

        var asc = string.Equals(query.SortDir, "asc", StringComparison.OrdinalIgnoreCase);
        return (query.SortBy?.Trim().ToLowerInvariant()) switch
        {
            "donorname" => asc ? q.OrderBy(d => d.User.FullName) : q.OrderByDescending(d => d.User.FullName),
            "bloodtype" => asc ? q.OrderBy(d => d.BloodType) : q.OrderByDescending(d => d.BloodType),
            "units" => asc ? q.OrderBy(d => d.UnitsDonated) : q.OrderByDescending(d => d.UnitsDonated),
            "status" => asc ? q.OrderBy(d => d.Status) : q.OrderByDescending(d => d.Status),
            _ => asc ? q.OrderBy(d => d.DonationDate) : q.OrderByDescending(d => d.DonationDate)
        };
    }

    private static AdminDonationItemDto MapDonationItem(BloodDonation d)
    {
        var hospitalId = d.VerifiedByHospitalId ?? d.TargetHospitalId ?? d.DonationRequest?.HospitalId;
        var hospitalName = d.VerifiedByHospital?.Name
                           ?? d.TargetHospital?.Name
                           ?? d.DonationRequest?.Hospital?.Name
                           ?? d.DonationRequest?.HospitalName
                           ?? "General / Unassigned";

        return new AdminDonationItemDto(
            Id: d.Id,
            DonorName: d.User?.FullName ?? $"Donor #{d.UserId}",
            DonorEmail: d.User?.Email ?? string.Empty,
            BloodType: d.BloodType,
            UnitsDonated: d.UnitsDonated > 0 ? d.UnitsDonated : 1,
            Status: d.Status,
            HospitalName: hospitalName,
            HospitalId: hospitalId,
            CertificateIssued: d.Status == DonationStatuses.Completed && d.IsVerifiedByHospital,
            DonationDate: d.DonationDate
        );
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  5. Reports & Analytics
    // ─────────────────────────────────────────────────────────────────────────

    public async Task<AdminReportsDto> GetReportsAsync(string? range = "30d", CancellationToken ct = default)
    {
        var normalizedRange = string.IsNullOrWhiteSpace(range) ? "30d" : range.Trim().ToLowerInvariant();
        var days = normalizedRange switch
        {
            "7d" => 7,
            "90d" => 90,
            "365d" or "1y" => 365,
            _ => 30
        };

        var now = DateTime.UtcNow;
        var currentStart = now.AddDays(-days);
        var prevStart = currentStart.AddDays(-days);

        // 1. RequestsThisMonth (or selected range) + MoM delta
        var currReqs = await RequestRepo.Query().CountAsync(r => r.CreatedAt >= currentStart && r.CreatedAt <= now, ct);
        var prevReqs = await RequestRepo.Query().CountAsync(r => r.CreatedAt >= prevStart && r.CreatedAt < currentStart, ct);
        var requestsKpi = BuildKpi(currReqs, prevReqs, $"{currReqs}");

        // 2. AvgResponseTime (hours from CreatedAt to CompletedAt on fulfilled requests)
        var currCompletionPairs = await RequestRepo.Query()
            .Where(r => r.IsFulfilled && r.CompletedAt.HasValue && r.CreatedAt >= currentStart && r.CreatedAt <= now)
            .Select(r => new { r.CreatedAt, CompletedAt = r.CompletedAt!.Value })
            .ToListAsync(ct);
        var prevCompletionPairs = await RequestRepo.Query()
            .Where(r => r.IsFulfilled && r.CompletedAt.HasValue && r.CreatedAt >= prevStart && r.CreatedAt < currentStart)
            .Select(r => new { r.CreatedAt, CompletedAt = r.CompletedAt!.Value })
            .ToListAsync(ct);

        var currAvgHours = currCompletionPairs.Count > 0
            ? Math.Round(currCompletionPairs.Average(x => Math.Max(0, (x.CompletedAt - x.CreatedAt).TotalHours)), 1)
            : 0.0;
        var prevAvgHours = prevCompletionPairs.Count > 0
            ? Math.Round(prevCompletionPairs.Average(x => Math.Max(0, (x.CompletedAt - x.CreatedAt).TotalHours)), 1)
            : 0.0;
        var avgResponseKpi = BuildKpi(currAvgHours, prevAvgHours, $"{currAvgHours:F1}h");

        // 3. DonationSuccessRate (%)
        var currDonTotal = await DonationRepo.Query().CountAsync(d => d.DonationDate >= currentStart && d.DonationDate <= now, ct);
        var currDonDone = await DonationRepo.Query().CountAsync(d => d.DonationDate >= currentStart && d.DonationDate <= now && d.Status == DonationStatuses.Completed, ct);
        var prevDonTotal = await DonationRepo.Query().CountAsync(d => d.DonationDate >= prevStart && d.DonationDate < currentStart, ct);
        var prevDonDone = await DonationRepo.Query().CountAsync(d => d.DonationDate >= prevStart && d.DonationDate < currentStart && d.Status == DonationStatuses.Completed, ct);

        var currSuccessRate = currDonTotal > 0 ? Math.Round((double)currDonDone / currDonTotal * 100.0, 1) : 0.0;
        var prevSuccessRate = prevDonTotal > 0 ? Math.Round((double)prevDonDone / prevDonTotal * 100.0, 1) : 0.0;
        var successRateKpi = BuildKpi(currSuccessRate, prevSuccessRate, $"{currSuccessRate:F1}%");

        // 4. EmergencyResolution (%)
        var currEmgTotal = await RequestRepo.Query().CountAsync(r =>
            r.CreatedAt >= currentStart && r.CreatedAt <= now &&
            (r.UrgencyLevel == UrgencyLevels.Critical || r.UrgencyLevel == UrgencyLevels.Urgent), ct);
        var currEmgDone = await RequestRepo.Query().CountAsync(r =>
            r.CreatedAt >= currentStart && r.CreatedAt <= now && r.IsFulfilled &&
            (r.UrgencyLevel == UrgencyLevels.Critical || r.UrgencyLevel == UrgencyLevels.Urgent), ct);
        var prevEmgTotal = await RequestRepo.Query().CountAsync(r =>
            r.CreatedAt >= prevStart && r.CreatedAt < currentStart &&
            (r.UrgencyLevel == UrgencyLevels.Critical || r.UrgencyLevel == UrgencyLevels.Urgent), ct);
        var prevEmgDone = await RequestRepo.Query().CountAsync(r =>
            r.CreatedAt >= prevStart && r.CreatedAt < currentStart && r.IsFulfilled &&
            (r.UrgencyLevel == UrgencyLevels.Critical || r.UrgencyLevel == UrgencyLevels.Urgent), ct);

        var currEmgRate = currEmgTotal > 0 ? Math.Round((double)currEmgDone / currEmgTotal * 100.0, 1) : 0.0;
        var prevEmgRate = prevEmgTotal > 0 ? Math.Round((double)prevEmgDone / prevEmgTotal * 100.0, 1) : 0.0;
        var emgResolutionKpi = BuildKpi(currEmgRate, prevEmgRate, $"{currEmgRate:F1}%");

        // AnnualDonationsOverview (12 months)
        var yearStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-11);
        var monthlyDonations = await DonationRepo.Query()
            .Where(d => d.Status == DonationStatuses.Completed && d.DonationDate >= yearStart && d.DonationDate <= now)
            .GroupBy(d => new { d.DonationDate.Year, d.DonationDate.Month })
            .Select(g => new
            {
                g.Key.Year,
                g.Key.Month,
                Count = g.Count(),
                Units = g.Sum(x => x.UnitsDonated > 0 ? x.UnitsDonated : 1)
            })
            .ToListAsync(ct);

        var monthlyLookup = monthlyDonations.ToDictionary(x => (x.Year, x.Month));
        var annualOverview = new List<AdminAnnualDonationPointDto>(12);
        for (var i = 0; i < 12; i++)
        {
            var m = yearStart.AddMonths(i);
            monthlyLookup.TryGetValue((m.Year, m.Month), out var point);
            annualOverview.Add(new AdminAnnualDonationPointDto(
                m.Year,
                m.Month,
                m.ToString("MMM yyyy", CultureInfo.InvariantCulture),
                point?.Count ?? 0,
                point?.Units ?? 0));
        }

        // BloodRequestsThisWeek (last 7 UTC days)
        var weekStart = now.Date.AddDays(-6);
        var weeklyReqs = await RequestRepo.Query()
            .Where(r => r.CreatedAt >= weekStart && r.CreatedAt <= now)
            .GroupBy(r => r.CreatedAt.Date)
            .Select(g => new
            {
                Date = g.Key,
                Total = g.Count(),
                Fulfilled = g.Count(r => r.IsFulfilled)
            })
            .ToListAsync(ct);

        var weekLookup = weeklyReqs.ToDictionary(x => x.Date);
        var weeklyOverview = new List<AdminWeeklyRequestPointDto>(7);
        for (var i = 0; i < 7; i++)
        {
            var d = weekStart.AddDays(i);
            weekLookup.TryGetValue(d, out var point);
            weeklyOverview.Add(new AdminWeeklyRequestPointDto(
                d.ToString("ddd", CultureInfo.InvariantCulture),
                d,
                point?.Total ?? 0,
                point?.Fulfilled ?? 0));
        }

        // BloodTypeDistribution
        var invGrouped = await InventoryRepo.Query()
            .GroupBy(i => i.BloodType)
            .Select(g => new { BloodType = g.Key, Units = g.Sum(x => x.UnitsAvailable) })
            .ToListAsync(ct);
        var reqGrouped = await RequestRepo.Query()
            .GroupBy(r => r.BloodType)
            .Select(g => new { BloodType = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var invLookup = invGrouped.ToDictionary(x => x.BloodType.ToUpperInvariant(), x => x.Units);
        var reqLookup = reqGrouped.ToDictionary(x => x.BloodType.ToUpperInvariant(), x => x.Count);
        var totalUnitsAll = invLookup.Values.Sum();

        var distribution = BloodTypes.All.Select(bt =>
        {
            var units = invLookup.GetValueOrDefault(bt);
            var reqs = reqLookup.GetValueOrDefault(bt);
            var pct = totalUnitsAll > 0 ? Math.Round((double)units / totalUnitsAll * 100.0, 1) : 0.0;
            return new AdminBloodTypeDistributionItemDto(bt, units, reqs, pct);
        }).ToList();

        return new AdminReportsDto(
            Range: normalizedRange,
            RequestsThisMonth: requestsKpi,
            AvgResponseTime: avgResponseKpi,
            DonationSuccessRate: successRateKpi,
            EmergencyResolution: emgResolutionKpi,
            AnnualDonationsOverview: annualOverview,
            BloodRequestsThisWeek: weeklyOverview,
            BloodTypeDistribution: distribution
        );
    }

    public async Task<AdminExportFileDto> ExportReportsAsync(
        string format,
        string? range = "30d",
        CancellationToken ct = default)
    {
        var normalizedFormat = (format ?? "pdf").Trim().ToLowerInvariant();
        if (normalizedFormat is not ("pdf" or "xlsx"))
        {
            throw new BadRequestException("Unsupported export format. Supported formats: pdf, xlsx.");
        }

        var report = await GetReportsAsync(range, ct);

        if (normalizedFormat == "pdf")
        {
            var lines = new List<string>
            {
                $"LifeLink Admin Portal - Analytics Report ({report.Range})",
                $"Generated UTC: {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}",
                "------------------------------------------------------------------------",
                $"Requests ({report.Range}): {report.RequestsThisMonth.FormattedValue} (MoM: {report.RequestsThisMonth.MomDeltaPercent}%)",
                $"Avg Response Time: {report.AvgResponseTime.FormattedValue} (MoM: {report.AvgResponseTime.MomDeltaPercent}%)",
                $"Donation Success Rate: {report.DonationSuccessRate.FormattedValue} (MoM: {report.DonationSuccessRate.MomDeltaPercent}%)",
                $"Emergency Resolution: {report.EmergencyResolution.FormattedValue} (MoM: {report.EmergencyResolution.MomDeltaPercent}%)",
                "------------------------------------------------------------------------",
                "Blood Type Distribution:"
            };

            foreach (var bt in report.BloodTypeDistribution)
            {
                lines.Add($"  {bt.BloodType,-4} | Units: {bt.UnitsAvailable,-5} | Requests: {bt.RequestsCount,-5} | Share: {bt.Percentage:F1}%");
            }

            return new AdminExportFileDto(
                BuildSimplePdf(lines),
                "application/pdf",
                $"lifelink-report-{report.Range}-{DateTime.UtcNow:yyyyMMddHHmmss}.pdf");
        }

        var rows = new List<string[]>
        {
            new[] { "Metric", "Value", "Previous", "MoM Delta %" },
            new[] { $"Requests ({report.Range})", report.RequestsThisMonth.FormattedValue, report.RequestsThisMonth.PreviousValue.ToString(CultureInfo.InvariantCulture), report.RequestsThisMonth.MomDeltaPercent.ToString(CultureInfo.InvariantCulture) },
            new[] { "Avg Response Time", report.AvgResponseTime.FormattedValue, report.AvgResponseTime.PreviousValue.ToString(CultureInfo.InvariantCulture), report.AvgResponseTime.MomDeltaPercent.ToString(CultureInfo.InvariantCulture) },
            new[] { "Donation Success Rate", report.DonationSuccessRate.FormattedValue, report.DonationSuccessRate.PreviousValue.ToString(CultureInfo.InvariantCulture), report.DonationSuccessRate.MomDeltaPercent.ToString(CultureInfo.InvariantCulture) },
            new[] { "Emergency Resolution", report.EmergencyResolution.FormattedValue, report.EmergencyResolution.PreviousValue.ToString(CultureInfo.InvariantCulture), report.EmergencyResolution.MomDeltaPercent.ToString(CultureInfo.InvariantCulture) },
            new[] { "", "", "", "" },
            new[] { "Blood Type", "Units Available", "Requests Count", "Share %" }
        };

        foreach (var bt in report.BloodTypeDistribution)
        {
            rows.Add(new[]
            {
                bt.BloodType,
                bt.UnitsAvailable.ToString(CultureInfo.InvariantCulture),
                bt.RequestsCount.ToString(CultureInfo.InvariantCulture),
                bt.Percentage.ToString("F1", CultureInfo.InvariantCulture)
            });
        }

        return new AdminExportFileDto(
            BuildSimpleXlsx("Admin Report", rows),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"lifelink-report-{report.Range}-{DateTime.UtcNow:yyyyMMddHHmmss}.xlsx");
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  6. Topbar (Notifications & Messages)
    // ─────────────────────────────────────────────────────────────────────────

    public async Task<AdminTopbarNotificationsDto> GetNotificationsAsync(int adminUserId, CancellationToken ct = default)
    {
        var items = await NotificationRepo.Query()
            .Where(n => n.UserId == adminUserId)
            .OrderByDescending(n => n.CreatedAt)
            .Take(50)
            .Select(n => new NotificationResponseDto(
                n.Id,
                n.Title,
                n.Message,
                n.IsRead,
                n.CreatedAt))
            .ToListAsync(ct);

        var unreadCount = await NotificationRepo.Query()
            .CountAsync(n => n.UserId == adminUserId && !n.IsRead, ct);

        return new AdminTopbarNotificationsDto(items, unreadCount);
    }

    public async Task<AdminTopbarMessagesDto> GetMessagesAsync(int adminUserId, CancellationToken ct = default)
    {
        // Reuse Notification storage for admin-directed system/staff messages without duplicating tables.
        var items = await NotificationRepo.Query()
            .Where(n => n.UserId == adminUserId)
            .OrderByDescending(n => n.CreatedAt)
            .Take(30)
            .Select(n => new AdminMessageItemDto(
                n.Id,
                "LifeLink System",
                n.Title,
                n.Message,
                n.IsRead,
                n.CreatedAt))
            .ToListAsync(ct);

        var unreadCount = await NotificationRepo.Query()
            .CountAsync(n => n.UserId == adminUserId && !n.IsRead, ct);

        return new AdminTopbarMessagesDto(items, unreadCount);
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  Helpers
    // ─────────────────────────────────────────────────────────────────────────

    private static AdminReportKpiDto BuildKpi(double current, double previous, string formatted)
    {
        var delta = previous == 0
            ? (current > 0 ? 100.0 : 0.0)
            : Math.Round((current - previous) / previous * 100.0, 1);

        return new AdminReportKpiDto(current, previous, delta, formatted);
    }

    private static bool IsForeignKeyViolation(DbUpdateException ex)
    {
        for (var current = ex.InnerException; current is not null; current = current.InnerException)
        {
            if (current is SqlException sqlEx && sqlEx.Number == 547)
            {
                return true;
            }
        }
        return false;
    }

    private static string EscapeCsv(string? value)
    {
        var text = value ?? string.Empty;
        // Neutralize spreadsheet formula injection
        if (text.Length > 0 && (text[0] is '=' or '+' or '-' or '@' or '\t' or '\r'))
        {
            text = "'" + text;
        }

        if (text.Contains('"') || text.Contains(',') || text.Contains('\n') || text.Contains('\r'))
        {
            return $"\"{text.Replace("\"", "\"\"")}\"";
        }

        return text;
    }

    private static byte[] BuildSimplePdf(IReadOnlyList<string> lines)
    {
        var content = new StringBuilder();
        content.AppendLine("BT");
        content.AppendLine("/F1 10 Tf");
        content.AppendLine("40 760 Td");
        content.AppendLine("14 TL");

        foreach (var rawLine in lines.Take(50))
        {
            var safe = new string(rawLine
                .Select(c => c >= 32 && c <= 126 ? c : '?')
                .ToArray())
                .Replace("\\", "\\\\")
                .Replace("(", "\\(")
                .Replace(")", "\\)");
            content.AppendLine($"({safe}) Tj T*");
        }
        content.AppendLine("ET");

        var streamBytes = Encoding.ASCII.GetBytes(content.ToString());
        var sb = new StringBuilder();
        var offsets = new List<int>();

        void AppendObj(string body)
        {
            offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
            sb.Append(body);
        }

        sb.Append("%PDF-1.4\n");
        AppendObj("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        AppendObj("2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n");
        AppendObj("3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>\nendobj\n");
        AppendObj($"4 0 obj\n<< /Length {streamBytes.Length} >>\nstream\n{Encoding.ASCII.GetString(streamBytes)}endstream\nendobj\n");
        AppendObj("5 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Courier >>\nendobj\n");

        var xrefOffset = Encoding.ASCII.GetByteCount(sb.ToString());
        sb.Append($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var off in offsets)
        {
            sb.Append($"{off:D10} 00000 n \n");
        }
        sb.Append($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xrefOffset}\n%%EOF");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    private static byte[] BuildSimpleXlsx(string sheetName, IReadOnlyList<string[]> rows)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            AddZipEntry(zip, "[Content_Types].xml",
                """<?xml version="1.0" encoding="UTF-8"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/></Types>""");

            AddZipEntry(zip, "_rels/.rels",
                """<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""");

            AddZipEntry(zip, "xl/_rels/workbook.xml.rels",
                """<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/></Relationships>""");

            var safeSheetName = SecurityElement.Escape(sheetName) ?? "Report";
            AddZipEntry(zip, "xl/workbook.xml",
                $"""<?xml version="1.0" encoding="UTF-8"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="{safeSheetName}" sheetId="1" r:id="rId1"/></sheets></workbook>""");

            var sheetXml = new StringBuilder();
            sheetXml.Append("""<?xml version="1.0" encoding="UTF-8"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>""");
            for (var r = 0; r < rows.Count; r++)
            {
                sheetXml.Append($"<row r=\"{r + 1}\">");
                var cols = rows[r];
                for (var c = 0; c < cols.Length; c++)
                {
                    var cellRef = $"{(char)('A' + c)}{r + 1}";
                    var val = SecurityElement.Escape(cols[c] ?? string.Empty) ?? string.Empty;
                    sheetXml.Append($"<c r=\"{cellRef}\" t=\"inlineStr\"><is><t>{val}</t></is></c>");
                }
                sheetXml.Append("</row>");
            }
            sheetXml.Append("</sheetData></worksheet>");
            AddZipEntry(zip, "xl/worksheets/sheet1.xml", sheetXml.ToString());
        }

        return ms.ToArray();
    }

    private static void AddZipEntry(ZipArchive zip, string path, string content)
    {
        var entry = zip.CreateEntry(path, CompressionLevel.Fastest);
        using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
        writer.Write(content);
    }
}
