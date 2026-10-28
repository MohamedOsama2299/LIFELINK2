namespace LifeLink.Core.DTOs;

/// <summary>
/// High-level executive KPI overview for the Admin Dashboard.
/// </summary>
public record DashboardSummaryDto(
    int TotalDonors,
    int TotalHospitals,
    int TotalBloodUnitsInStock,
    int TotalDonationsCompleted,
    int TotalUnitsDonated,
    int TotalRequests,
    int ActiveRequests,
    int FulfilledRequests,
    int CancelledRequests,
    int CriticalStockAlertCount,
    double FulfillmentRatePercentage
);

/// <summary>
/// Aggregated stock metrics per blood group across all blood banks.
/// </summary>
public record BloodGroupDistributionDto(
    string BloodType,
    int TotalUnits,
    int HospitalsWithStockCount,
    string Status, // "Critical", "Low", "Sufficient"
    double PercentageOfTotalStock
);

/// <summary>
/// Monthly historical trend for donations and requests.
/// </summary>
public record MonthlyTrendDto(
    int Year,
    int Month,
    string MonthLabel,
    int DonationsCount,
    int UnitsDonated,
    int RequestsCount,
    int FulfilledRequestsCount
);

/// <summary>
/// Urgency classification breakdown for donation requests.
/// </summary>
public record UrgencyDistributionDto(
    int CriticalCount,
    int UrgentCount,
    int NormalCount
);

/// <summary>
/// Comprehensive analytics covering donation patterns, urgencies, and timeline trends.
/// </summary>
public record DonationAnalyticsDto(
    int TotalRequests,
    int FulfilledRequests,
    int ExchangeRequests,
    int StandardRequests,
    double FulfillmentRatePercentage,
    UrgencyDistributionDto UrgencyBreakdown,
    IReadOnlyList<MonthlyTrendDto> MonthlyTrends
);

/// <summary>
/// Detailed performance and inventory status per hospital.
/// </summary>
public record HospitalReportDto(
    int HospitalId,
    string HospitalName,
    string Address,
    string PhoneNumber,
    int TotalUnitsInStock,
    int LowStockGroupsCount,
    int FulfilledRequestsCount,
    int PendingRequestsCount,
    DateTime? LastStockUpdate
);

/// <summary>
/// Recognition metrics for top active blood donors.
/// </summary>
public record TopDonorDto(
    int UserId,
    string FullName,
    string Email,
    string PhoneNumber,
    string BloodType,
    int TotalDonations,
    int TotalUnitsDonated,
    DateTime? LastDonationDate
);

/// <summary>
/// Filtered activity report across a user-specified date window.
/// </summary>
public record DateRangeReportDto(
    DateTime FromDate,
    DateTime ToDate,
    int DonationsCompleted,
    int TotalUnitsCollected,
    int RequestsCreated,
    int RequestsFulfilled,
    int NewDonorsRegistered
);
