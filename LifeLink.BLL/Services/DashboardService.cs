using System.Globalization;
using LifeLink.Core.Common;
using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;
using LifeLink.Core.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace LifeLink.BLL.Services;

/// <summary>
/// Business service providing real-time platform statistics, executive KPI summaries,
/// donation analytics, hospital reporting, and donor leaderboards for Administrators.
/// </summary>
public class DashboardService(IUnitOfWork unitOfWork) : IDashboardService
{
    private IGenericRepository<User> UserRepo => unitOfWork.Repository<User>();
    private IGenericRepository<Hospital> HospitalRepo => unitOfWork.Repository<Hospital>();
    private IGenericRepository<BloodInventory> InventoryRepo => unitOfWork.Repository<BloodInventory>();
    private IGenericRepository<BloodDonation> DonationRepo => unitOfWork.Repository<BloodDonation>();
    private IGenericRepository<DonationRequest> RequestRepo => unitOfWork.Repository<DonationRequest>();

    public async Task<DashboardSummaryDto> GetSummaryAsync(CancellationToken ct = default)
    {
        var totalDonors = await UserRepo.Query()
            .CountAsync(u => string.IsNullOrEmpty(u.Role) || u.Role == AppRoles.Donor, ct);
        var totalHospitals = await HospitalRepo.Query().CountAsync(ct);
        var totalStockUnits = await InventoryRepo.Query().SumAsync(i => (int?)i.UnitsAvailable, ct) ?? 0;
        var criticalAlerts = await InventoryRepo.Query().CountAsync(i => i.UnitsAvailable <= 2, ct);

        var completedDonationsQuery = DonationRepo.Query().Where(d => d.Status == DonationStatuses.Completed);
        var totalDonations = await completedDonationsQuery.CountAsync(ct);
        var totalUnitsDonated = await completedDonationsQuery
            .SumAsync(d => (int?)(d.UnitsDonated > 0 ? d.UnitsDonated : 1), ct) ?? 0;

        var totalRequests = await RequestRepo.Query().CountAsync(ct);
        var activeRequests = await RequestRepo.Query().CountAsync(r => !r.IsFulfilled && !r.IsCancelled, ct);
        var fulfilledRequests = await RequestRepo.Query().CountAsync(r => r.IsFulfilled, ct);
        var cancelledRequests = await RequestRepo.Query().CountAsync(r => r.IsCancelled, ct);

        var fulfillmentRate = totalRequests > 0
            ? Math.Round((double)fulfilledRequests / totalRequests * 100.0, 1)
            : 0.0;

        return new DashboardSummaryDto(
            TotalDonors: totalDonors,
            TotalHospitals: totalHospitals,
            TotalBloodUnitsInStock: totalStockUnits,
            TotalDonationsCompleted: totalDonations,
            TotalUnitsDonated: totalUnitsDonated,
            TotalRequests: totalRequests,
            ActiveRequests: activeRequests,
            FulfilledRequests: fulfilledRequests,
            CancelledRequests: cancelledRequests,
            CriticalStockAlertCount: criticalAlerts,
            FulfillmentRatePercentage: fulfillmentRate
        );
    }

    public async Task<IReadOnlyList<BloodGroupDistributionDto>> GetBloodStockDistributionAsync(CancellationToken ct = default)
    {
        var inventories = await InventoryRepo.GetAllAsync(ct);
        var totalStock = inventories.Sum(i => i.UnitsAvailable);

        var groupedStock = inventories
            .GroupBy(i => i.BloodType.ToUpperInvariant())
            .ToDictionary(
                g => g.Key,
                g => new
                {
                    TotalUnits = g.Sum(x => x.UnitsAvailable),
                    HospitalsWithStock = g.Count(x => x.UnitsAvailable > 0)
                });

        var result = new List<BloodGroupDistributionDto>();

        foreach (var type in BloodTypes.All)
        {
            if (groupedStock.TryGetValue(type, out var stats))
            {
                var percentage = totalStock > 0
                    ? Math.Round((double)stats.TotalUnits / totalStock * 100.0, 1)
                    : 0.0;

                result.Add(new BloodGroupDistributionDto(
                    BloodType: type,
                    TotalUnits: stats.TotalUnits,
                    HospitalsWithStockCount: stats.HospitalsWithStock,
                    Status: DetermineStockStatus(stats.TotalUnits),
                    PercentageOfTotalStock: percentage
                ));
            }
            else
            {
                result.Add(new BloodGroupDistributionDto(
                    BloodType: type,
                    TotalUnits: 0,
                    HospitalsWithStockCount: 0,
                    Status: "Critical",
                    PercentageOfTotalStock: 0.0
                ));
            }
        }

        return result;
    }

    public async Task<DonationAnalyticsDto> GetDonationAnalyticsAsync(int months = 6, CancellationToken ct = default)
    {
        if (months < 1) months = 6;
        if (months > 24) months = 24;

        var requests = await RequestRepo.GetAllAsync(ct);
        var donations = await DonationRepo.GetAllAsync(ct);

        var totalRequests = requests.Count;
        var fulfilledRequests = requests.Count(r => r.IsFulfilled);
        var exchangeRequests = requests.Count(r => r.IsExchange);
        var standardRequests = totalRequests - exchangeRequests;

        var fulfillmentRate = totalRequests > 0
            ? Math.Round((double)fulfilledRequests / totalRequests * 100.0, 1)
            : 0.0;

        // Urgency breakdown
        var criticalCount = requests.Count(r => string.Equals(r.UrgencyLevel, "Critical", StringComparison.OrdinalIgnoreCase));
        var urgentCount = requests.Count(r => string.Equals(r.UrgencyLevel, "Urgent", StringComparison.OrdinalIgnoreCase));
        var normalCount = totalRequests - criticalCount - urgentCount;

        var urgencyDistribution = new UrgencyDistributionDto(
            CriticalCount: criticalCount,
            UrgentCount: urgentCount,
            NormalCount: normalCount
        );

        // Compute monthly trends
        var now = DateTime.UtcNow;
        var monthlyTrends = new List<MonthlyTrendDto>();

        for (int i = months - 1; i >= 0; i--)
        {
            var targetMonth = now.AddMonths(-i);
            var year = targetMonth.Year;
            var month = targetMonth.Month;
            var label = targetMonth.ToString("MMM yyyy", CultureInfo.InvariantCulture);

            var monthDonations = donations
                .Where(d => string.Equals(d.Status, DonationStatuses.Completed, StringComparison.OrdinalIgnoreCase) &&
                            d.DonationDate.Year == year &&
                            d.DonationDate.Month == month)
                .ToList();
            var monthRequests = requests.Where(r => r.CreatedAt.Year == year && r.CreatedAt.Month == month).ToList();

            monthlyTrends.Add(new MonthlyTrendDto(
                Year: year,
                Month: month,
                MonthLabel: label,
                DonationsCount: monthDonations.Count,
                UnitsDonated: monthDonations.Sum(d => d.UnitsDonated > 0 ? d.UnitsDonated : 1),
                RequestsCount: monthRequests.Count,
                FulfilledRequestsCount: monthRequests.Count(r => r.IsFulfilled)
            ));
        }

        return new DonationAnalyticsDto(
            TotalRequests: totalRequests,
            FulfilledRequests: fulfilledRequests,
            ExchangeRequests: exchangeRequests,
            StandardRequests: standardRequests,
            FulfillmentRatePercentage: fulfillmentRate,
            UrgencyBreakdown: urgencyDistribution,
            MonthlyTrends: monthlyTrends
        );
    }

    public async Task<IReadOnlyList<HospitalReportDto>> GetHospitalReportsAsync(CancellationToken ct = default)
    {
        var hospitals = await HospitalRepo.GetAllAsync(ct);
        var inventories = await InventoryRepo.GetAllAsync(ct);
        var requests = await RequestRepo.GetAllAsync(ct);

        var inventoryGrouped = inventories
            .GroupBy(i => i.HospitalId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var requestsGrouped = requests
            .Where(r => r.HospitalId.HasValue)
            .GroupBy(r => r.HospitalId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        var reports = new List<HospitalReportDto>();

        foreach (var hospital in hospitals.OrderBy(h => h.Name))
        {
            var hospitalStocks = inventoryGrouped.GetValueOrDefault(hospital.Id) ?? [];
            var hospitalRequests = requestsGrouped.GetValueOrDefault(hospital.Id) ?? [];

            var totalUnits = hospitalStocks.Sum(s => s.UnitsAvailable);
            var lowStockGroups = hospitalStocks.Count(s => s.UnitsAvailable <= 5);
            var fulfilledReqs = hospitalRequests.Count(r => r.IsFulfilled);
            var pendingReqs = hospitalRequests.Count(r => !r.IsFulfilled && !r.IsCancelled);
            DateTime? lastUpdate = hospitalStocks.Count > 0 ? hospitalStocks.Max(s => s.LastUpdated) : null;

            reports.Add(new HospitalReportDto(
                HospitalId: hospital.Id,
                HospitalName: hospital.Name,
                Address: hospital.Address,
                PhoneNumber: hospital.PhoneNumber,
                TotalUnitsInStock: totalUnits,
                LowStockGroupsCount: lowStockGroups,
                FulfilledRequestsCount: fulfilledReqs,
                PendingRequestsCount: pendingReqs,
                LastStockUpdate: lastUpdate
            ));
        }

        return reports;
    }

    public async Task<IReadOnlyList<TopDonorDto>> GetTopDonorsAsync(int count = 10, CancellationToken ct = default)
    {
        if (count < 1) count = 10;
        if (count > 100) count = 100;

        var grouped = await DonationRepo.Query()
            .Where(d => d.Status == DonationStatuses.Completed)
            .GroupBy(d => d.UserId)
            .Select(g => new
            {
                UserId = g.Key,
                TotalDonations = g.Count(),
                TotalUnitsDonated = g.Sum(d => d.UnitsDonated > 0 ? d.UnitsDonated : 1),
                LastDonationDate = g.Max(d => d.DonationDate)
            })
            .OrderByDescending(x => x.TotalUnitsDonated)
            .ThenByDescending(x => x.TotalDonations)
            .Take(count)
            .ToListAsync(ct);

        var topUserIds = grouped.Select(x => x.UserId).ToList();
        var users = topUserIds.Count > 0
            ? await UserRepo.Query().Where(u => topUserIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct)
            : [];

        return grouped.Select(g =>
        {
            users.TryGetValue(g.UserId, out var user);
            return new TopDonorDto(
                UserId: g.UserId,
                FullName: user?.FullName ?? $"User #{g.UserId}",
                Email: user?.Email ?? string.Empty,
                PhoneNumber: user?.PhoneNumber ?? string.Empty,
                BloodType: user?.BloodType ?? "Unknown",
                TotalDonations: g.TotalDonations,
                TotalUnitsDonated: g.TotalUnitsDonated,
                LastDonationDate: g.LastDonationDate
            );
        }).ToList();
    }

    public async Task<DateRangeReportDto> GenerateReportAsync(DateTime? fromDate, DateTime? toDate, CancellationToken ct = default)
    {
        var end = toDate ?? DateTime.UtcNow;
        if (toDate.HasValue && toDate.Value.TimeOfDay == TimeSpan.Zero)
        {
            end = toDate.Value.Date.AddDays(1).AddTicks(-1);
        }
        var start = fromDate ?? end.AddDays(-30);

        var donations = await DonationRepo.FindAsync(
            d => d.Status == DonationStatuses.Completed && d.DonationDate >= start && d.DonationDate <= end,
            ct);
        var requests = await RequestRepo.FindAsync(r => r.CreatedAt >= start && r.CreatedAt <= end, ct);
        var users = await UserRepo.FindAsync(u => u.CreatedAt >= start && u.CreatedAt <= end, ct);

        return new DateRangeReportDto(
            FromDate: start,
            ToDate: end,
            DonationsCompleted: donations.Count,
            TotalUnitsCollected: donations.Sum(d => d.UnitsDonated > 0 ? d.UnitsDonated : 1),
            RequestsCreated: requests.Count,
            RequestsFulfilled: requests.Count(r => r.IsFulfilled),
            NewDonorsRegistered: users.Count(u => string.IsNullOrWhiteSpace(u.Role) || u.Role.Equals(AppRoles.Donor, StringComparison.OrdinalIgnoreCase))
        );
    }

    private static string DetermineStockStatus(int totalUnits) =>
        totalUnits switch
        {
            <= 10 => "Critical",
            <= 25 => "Low",
            _ => "Sufficient"
        };
}
