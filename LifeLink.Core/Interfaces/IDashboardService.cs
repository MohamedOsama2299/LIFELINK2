using LifeLink.Core.DTOs;

namespace LifeLink.Core.Interfaces;

/// <summary>
/// Service contract for aggregating platform-wide metrics, inventory distribution, analytics, and reports for Administrators.
/// </summary>
public interface IDashboardService
{
    /// <summary>
    /// Computes high-level KPI metrics for the LifeLink platform.
    /// </summary>
    Task<DashboardSummaryDto> GetSummaryAsync(CancellationToken ct = default);

    /// <summary>
    /// Computes blood unit distribution and availability across all standard blood groups.
    /// </summary>
    Task<IReadOnlyList<BloodGroupDistributionDto>> GetBloodStockDistributionAsync(CancellationToken ct = default);

    /// <summary>
    /// Computes donation vs request trends, fulfillment rates, and urgency distributions over recent months.
    /// </summary>
    Task<DonationAnalyticsDto> GetDonationAnalyticsAsync(int months = 6, CancellationToken ct = default);

    /// <summary>
    /// Computes per-hospital inventory, request fulfillment, and alert stats.
    /// </summary>
    Task<IReadOnlyList<HospitalReportDto>> GetHospitalReportsAsync(CancellationToken ct = default);

    /// <summary>
    /// Retrieves top performing blood donors ranked by total donations and units given.
    /// </summary>
    Task<IReadOnlyList<TopDonorDto>> GetTopDonorsAsync(int count = 10, CancellationToken ct = default);

    /// <summary>
    /// Generates custom range report metrics between two dates.
    /// </summary>
    Task<DateRangeReportDto> GenerateReportAsync(DateTime? fromDate, DateTime? toDate, CancellationToken ct = default);
}
