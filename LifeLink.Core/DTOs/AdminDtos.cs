namespace LifeLink.Core.DTOs;

/// <summary>
/// Executive KPI overview for Admin Dashboard (/api/Admin/dashboard/summary).
/// </summary>
public record AdminDashboardSummaryDto(
    int TotalDonors,
    int TotalHospitals,
    int ActiveRequests,
    int CompletedDonations,
    int TotalBloodStock
);

/// <summary>
/// Monthly donation metric breakdown for Completed vs Cancelled.
/// </summary>
public record MonthlyDonationMetricDto(
    int Year,
    int Month,
    string MonthLabel,
    int CompletedCount,
    int CancelledCount,
    int UnitsCollected
);

/// <summary>
/// Comprehensive donation metrics report (/api/Admin/reports/donations).
/// </summary>
public record DonationMetricsReportDto(
    int TotalDonationsRecorded,
    int TotalCompleted,
    int TotalCancelled,
    double CompletionRatePercentage,
    IReadOnlyList<MonthlyDonationMetricDto> MonthlyBreakdown
);

/// <summary>
/// Top 10 donor record (/api/Admin/reports/top-donors).
/// </summary>
public record TopDonorReportDto(
    int DonorId,
    string FullName,
    string Email,
    string PhoneNumber,
    string BloodType,
    int CompletedDonationsCount,
    int TotalUnitsDonated,
    DateTime? LastDonationDate
);

/// <summary>
/// Query filters for paginated user listing (/api/Admin/users).
/// </summary>
public record UserFilterDto(
    string? Role = null,
    bool? IsActive = null,
    string? SearchTerm = null,
    int Page = 1,
    int PageSize = 10
);

/// <summary>
/// Paginated list wrapper for users (/api/Admin/users).
/// </summary>
public record PaginatedUserResponseDto(
    IReadOnlyList<AdminUserListItemDto> Items,
    int TotalCount,
    int Page,
    int PageSize,
    int TotalPages
);

/// <summary>
/// Detailed user item returned in paginated list.
/// </summary>
public record AdminUserListItemDto(
    int Id,
    string FullName,
    string Email,
    string PhoneNumber,
    string BloodType,
    string Role,
    bool IsActive,
    int? HospitalId,
    string? HospitalName,
    string? MedicalHistory,
    DateTime CreatedAt,
    DateTime? LastDonationDate,
    LifeLink.Core.Enums.Gender Gender = LifeLink.Core.Enums.Gender.Male,
    string NationalId = ""
);

/// <summary>
/// Request DTO for toggling user active status (/api/Admin/users/{id}/toggle-status).
/// </summary>
public record ToggleUserStatusDto(
    bool? IsActive = null,
    string? Reason = null
);
