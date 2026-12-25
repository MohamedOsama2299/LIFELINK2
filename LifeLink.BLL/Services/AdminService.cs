using System.Globalization;
using LifeLink.Core.Common;
using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;
using LifeLink.Core.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace LifeLink.BLL.Services;

/// <summary>
/// Service implementing Admin dashboard aggregates, donation metrics reporting,
/// top donor recognition, and user status administration.
/// </summary>
public class AdminService(IUnitOfWork unitOfWork, IMemoryCache memoryCache) : IAdminService
{
    private IGenericRepository<User> UserRepo => unitOfWork.Repository<User>();
    private IGenericRepository<Hospital> HospitalRepo => unitOfWork.Repository<Hospital>();
    private IGenericRepository<BloodInventory> InventoryRepo => unitOfWork.Repository<BloodInventory>();
    private IGenericRepository<BloodDonation> DonationRepo => unitOfWork.Repository<BloodDonation>();
    private IGenericRepository<DonationRequest> RequestRepo => unitOfWork.Repository<DonationRequest>();

    public async Task<AdminDashboardSummaryDto> GetDashboardSummaryAsync(CancellationToken ct = default)
    {
        var totalDonors = await UserRepo.Query()
            .CountAsync(u => string.IsNullOrEmpty(u.Role) || u.Role == AppRoles.Donor, ct);
        var totalHospitals = await HospitalRepo.Query().CountAsync(ct);
        var activeRequests = await RequestRepo.Query()
            .CountAsync(r => !r.IsFulfilled && !r.IsCancelled && r.Status != "Expired", ct);
        var completedDonations = await DonationRepo.Query()
            .CountAsync(d => d.Status == DonationStatuses.Completed, ct);
        var totalStock = await InventoryRepo.Query().SumAsync(i => (int?)i.UnitsAvailable, ct) ?? 0;

        return new AdminDashboardSummaryDto(
            TotalDonors: totalDonors,
            TotalHospitals: totalHospitals,
            ActiveRequests: activeRequests,
            CompletedDonations: completedDonations,
            TotalBloodStock: totalStock
        );
    }

    public async Task<DonationMetricsReportDto> GetDonationMetricsReportAsync(int months = 6, CancellationToken ct = default)
    {
        if (months < 1) months = 6;
        if (months > 24) months = 24;

        var donations = await DonationRepo.GetAllAsync(ct);
        var total = donations.Count;
        var completed = donations.Count(d => string.Equals(d.Status, "Completed", StringComparison.OrdinalIgnoreCase));
        var cancelled = donations.Count(d => string.Equals(d.Status, "Cancelled", StringComparison.OrdinalIgnoreCase));
        var rate = total > 0 ? Math.Round((double)completed / total * 100.0, 1) : 0.0;

        var now = DateTime.UtcNow;
        var monthlyList = new List<MonthlyDonationMetricDto>();

        for (int i = months - 1; i >= 0; i--)
        {
            var target = now.AddMonths(-i);
            var year = target.Year;
            var month = target.Month;
            var label = target.ToString("MMM yyyy", CultureInfo.InvariantCulture);

            var monthItems = donations.Where(d => d.DonationDate.Year == year && d.DonationDate.Month == month).ToList();
            var monthCompleted = monthItems.Count(d => string.Equals(d.Status, "Completed", StringComparison.OrdinalIgnoreCase));
            var monthCancelled = monthItems.Count(d => string.Equals(d.Status, "Cancelled", StringComparison.OrdinalIgnoreCase));
            var monthUnits = monthItems.Where(d => string.Equals(d.Status, "Completed", StringComparison.OrdinalIgnoreCase)).Sum(d => d.UnitsDonated > 0 ? d.UnitsDonated : 1);

            monthlyList.Add(new MonthlyDonationMetricDto(
                Year: year,
                Month: month,
                MonthLabel: label,
                CompletedCount: monthCompleted,
                CancelledCount: monthCancelled,
                UnitsCollected: monthUnits
            ));
        }

        return new DonationMetricsReportDto(
            TotalDonationsRecorded: total,
            TotalCompleted: completed,
            TotalCancelled: cancelled,
            CompletionRatePercentage: rate,
            MonthlyBreakdown: monthlyList
        );
    }

    public async Task<IReadOnlyList<TopDonorReportDto>> GetTopDonorsReportAsync(int count = 10, CancellationToken ct = default)
    {
        if (count < 1) count = 10;
        if (count > 50) count = 50;

        var donations = await DonationRepo.GetAllAsync(ct);
        var users = (await UserRepo.GetAllAsync(ct)).ToDictionary(u => u.Id);

        var topDonors = donations
            .Where(d => string.Equals(d.Status, "Completed", StringComparison.OrdinalIgnoreCase))
            .GroupBy(d => d.UserId)
            .Select(g =>
            {
                users.TryGetValue(g.Key, out var user);
                return new TopDonorReportDto(
                    DonorId: g.Key,
                    FullName: user?.FullName ?? $"Donor #{g.Key}",
                    Email: user?.Email ?? string.Empty,
                    PhoneNumber: user?.PhoneNumber ?? string.Empty,
                    BloodType: user?.BloodType ?? g.FirstOrDefault()?.BloodType ?? "Unknown",
                    CompletedDonationsCount: g.Count(),
                    TotalUnitsDonated: g.Sum(d => d.UnitsDonated > 0 ? d.UnitsDonated : 1),
                    LastDonationDate: g.Max(d => d.DonationDate)
                );
            })
            .OrderByDescending(d => d.CompletedDonationsCount)
            .ThenByDescending(d => d.TotalUnitsDonated)
            .Take(count)
            .ToList();

        return topDonors;
    }

    public async Task<PaginatedUserResponseDto> GetPaginatedUsersAsync(UserFilterDto filter, CancellationToken ct = default)
    {
        var query = UserRepo.Query();

        if (!string.IsNullOrWhiteSpace(filter.Role))
        {
            var role = filter.Role.Trim();
            query = query.Where(u => u.Role == role);
        }

        if (filter.IsActive.HasValue)
        {
            query = query.Where(u => u.IsActive == filter.IsActive.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.SearchTerm))
        {
            var term = filter.SearchTerm.Trim().ToLower();
            query = query.Where(u =>
                u.FullName.ToLower().Contains(term) ||
                u.Email.ToLower().Contains(term) ||
                u.PhoneNumber.Contains(term) ||
                u.BloodType.ToLower().Contains(term));
        }

        var totalCount = await query.CountAsync(ct);
        var page = filter.Page < 1 ? 1 : filter.Page;
        var pageSize = filter.PageSize < 1 ? 10 : (filter.PageSize > 100 ? 100 : filter.PageSize);
        var totalPages = (int)Math.Ceiling((double)totalCount / pageSize);

        var pagedUsers = await query
            .OrderByDescending(u => u.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var hospitalIds = pagedUsers.Where(u => u.HospitalId.HasValue).Select(u => u.HospitalId!.Value).Distinct().ToList();
        var hospitals = hospitalIds.Count > 0
            ? await HospitalRepo.Query().Where(h => hospitalIds.Contains(h.Id)).ToDictionaryAsync(h => h.Id, h => h.Name, ct)
            : [];

        var pagedUserIds = pagedUsers.Select(u => u.Id).ToList();
        var lastDonationByDonor = pagedUserIds.Count > 0
            ? await DonationRepo.Query()
                .Where(d => pagedUserIds.Contains(d.UserId) && d.Status == DonationStatuses.Completed)
                .GroupBy(d => d.UserId)
                .Select(g => new { UserId = g.Key, LastDate = g.Max(d => d.DonationDate) })
                .ToDictionaryAsync(x => x.UserId, x => x.LastDate, ct)
            : [];

        var pagedItems = pagedUsers
            .Select(u => new AdminUserListItemDto(
                Id: u.Id,
                FullName: u.FullName,
                Email: u.Email,
                PhoneNumber: u.PhoneNumber,
                BloodType: u.BloodType,
                Role: u.Role,
                IsActive: u.IsActive,
                HospitalId: u.HospitalId,
                HospitalName: u.HospitalId.HasValue ? hospitals.GetValueOrDefault(u.HospitalId.Value) : null,
                MedicalHistory: u.MedicalHistory,
                CreatedAt: u.CreatedAt,
                LastDonationDate: lastDonationByDonor.GetValueOrDefault(u.Id),
                Gender: u.Gender,
                NationalId: u.NationalId ?? string.Empty
            ))
            .ToList();

        return new PaginatedUserResponseDto(
            Items: pagedItems,
            TotalCount: totalCount,
            Page: page,
            PageSize: pageSize,
            TotalPages: totalPages
        );
    }

    public async Task<AdminUserListItemDto> ToggleUserStatusAsync(int userId, bool? isActive = null, string? reason = null, CancellationToken ct = default)
    {
        var user = await UserRepo.GetByIdAsync(userId, ct)
            ?? throw new KeyNotFoundException($"User with ID {userId} was not found.");

        var previousTokenVersion = user.TokenVersion;
        user.IsActive = isActive ?? !user.IsActive;
        user.TokenVersion++;
        if (!user.IsActive)
        {
            user.IsRefreshTokenRevoked = true;
        }
        user.UpdatedAt = DateTime.UtcNow;
        UserRepo.Update(user);
        await unitOfWork.CompleteAsync(ct);
        memoryCache.Remove($"jwt-valid:{user.Id}:{previousTokenVersion}");

        var hospitals = (await HospitalRepo.GetAllAsync(ct)).ToDictionary(h => h.Id, h => h.Name);
        var donations = await DonationRepo.FindAsync(d => d.UserId == userId && d.Status == "Completed", ct);
        var lastDonation = donations.Count > 0 ? donations.Max(d => d.DonationDate) : (DateTime?)null;

        return new AdminUserListItemDto(
            Id: user.Id,
            FullName: user.FullName,
            Email: user.Email,
            PhoneNumber: user.PhoneNumber,
            BloodType: user.BloodType,
            Role: user.Role,
            IsActive: user.IsActive,
            HospitalId: user.HospitalId,
            HospitalName: user.HospitalId.HasValue ? hospitals.GetValueOrDefault(user.HospitalId.Value) : null,
            MedicalHistory: user.MedicalHistory,
            CreatedAt: user.CreatedAt,
            LastDonationDate: lastDonation,
            Gender: user.Gender,
            NationalId: user.NationalId ?? string.Empty
        );
    }
}
