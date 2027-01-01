using System.ComponentModel.DataAnnotations;

namespace LifeLink.Core.DTOs;

// ───── Hospitals ───────────────────────────────────────────────────────────────

public record AdminHospitalQueryDto(
    string? Search = null,
    string? Status = null,
    int Page = 1,
    int PageSize = 10
);

public record AdminHospitalListItemDto(
    int Id,
    string Name,
    string City,
    string Address,
    string Phone,
    string Email,
    string Status,
    int RequestsCount,
    int BedsCount,
    int? FoundedYear,
    double Latitude,
    double Longitude,
    DateTime CreatedAt
);

public record AdminHospitalDetailDto(
    int Id,
    string Name,
    string City,
    string Address,
    string Phone,
    string Email,
    string Status,
    int RequestsCount,
    int BedsCount,
    int? FoundedYear,
    double Latitude,
    double Longitude,
    int StaffCount,
    int CompletedDonationsCount,
    int TotalBloodUnits,
    DateTime CreatedAt,
    DateTime? UpdatedAt
);

public record AdminCreateHospitalDto(
    [Required, StringLength(200, MinimumLength = 2)] string Name,
    [StringLength(100)] string? City,
    [Required, StringLength(500, MinimumLength = 2)] string Address,
    [Required, Phone, StringLength(30)] string PhoneNumber,
    [EmailAddress, StringLength(200)] string? Email = null,
    [Range(0, 100000)] int BedsCount = 0,
    [Range(1800, 2100)] int? FoundedYear = null,
    [Range(-90.0, 90.0)] double? Latitude = null,
    [Range(-180.0, 180.0)] double? Longitude = null,
    bool? IsActive = null,
    [StringLength(20)] string? Status = null
);

public record AdminUpdateHospitalDto(
    [Required, StringLength(200, MinimumLength = 2)] string Name,
    [StringLength(100)] string? City,
    [Required, StringLength(500, MinimumLength = 2)] string Address,
    [Required, Phone, StringLength(30)] string PhoneNumber,
    [EmailAddress, StringLength(200)] string? Email = null,
    [Range(0, 100000)] int BedsCount = 0,
    [Range(1800, 2100)] int? FoundedYear = null,
    [Range(-90.0, 90.0)] double? Latitude = null,
    [Range(-180.0, 180.0)] double? Longitude = null,
    bool? IsActive = null,
    [StringLength(20)] string? Status = null
);

public record AdminPagedResultDto<T>(
    IReadOnlyList<T> Items,
    int TotalCount,
    int Page,
    int PageSize,
    int TotalPages
);

// ───── Blood Requests ──────────────────────────────────────────────────────────

public record AdminBloodRequestQueryDto(
    string? Search = null,
    string? Status = null,
    string? Priority = null,
    string? BloodType = null,
    string? SortBy = "createdAt",
    string? SortDir = "desc",
    int Page = 1,
    int PageSize = 10
);

public record AdminBloodRequestItemDto(
    int Id,
    string RequestId,
    string PatientName,
    string BloodType,
    string HospitalName,
    int? HospitalId,
    int Units,
    string Priority,
    string Status,
    DateTime CreatedAt
);

public record AdminCreateBloodRequestDto(
    [Required, StringLength(150, MinimumLength = 2)] string PatientName,
    [Required, StringLength(5)] string BloodType,
    [Required] string Priority,
    [Range(1, 50)] int Units = 1,
    int? HospitalId = null,
    [StringLength(200)] string? HospitalName = null,
    [StringLength(500)] string? Address = null,
    [StringLength(30)] string? ContactPhone = null,
    [Range(-90.0, 90.0)] decimal Latitude = 0,
    [Range(-180.0, 180.0)] decimal Longitude = 0,
    DateTime? ExpiresAt = null,
    [StringLength(500)] string? Notes = null
);

// ───── Emergencies ─────────────────────────────────────────────────────────────

public record AdminEmergencyItemDto(
    int Id,
    string Code,
    string BloodType,
    string Severity,
    string Status,
    string HospitalName,
    string HospitalPhone,
    string LocationLabel,
    decimal Latitude,
    decimal Longitude,
    int UnitsNeeded,
    DateTime CreatedAt,
    DateTime? ResolvedAt
);

// ───── Donations ───────────────────────────────────────────────────────────────

public record AdminDonationSummaryDto(
    int TotalDonations,
    int ThisMonth,
    int WithCertificate,
    int LivesSaved
);

public record AdminDonationQueryDto(
    string? Search = null,
    string? Status = null,
    string? BloodType = null,
    int? HospitalId = null,
    string? SortBy = "donationDate",
    string? SortDir = "desc",
    int Page = 1,
    int PageSize = 10
);

public record AdminDonationItemDto(
    int Id,
    string DonorName,
    string DonorEmail,
    string BloodType,
    int UnitsDonated,
    string Status,
    string HospitalName,
    int? HospitalId,
    bool CertificateIssued,
    DateTime DonationDate
);

// ───── Reports & Analytics ─────────────────────────────────────────────────────

public record AdminReportKpiDto(
    double Value,
    double PreviousValue,
    double MomDeltaPercent,
    string FormattedValue
);

public record AdminAnnualDonationPointDto(
    int Year,
    int Month,
    string MonthLabel,
    int DonationsCount,
    int UnitsCollected
);

public record AdminWeeklyRequestPointDto(
    string DayLabel,
    DateTime Date,
    int TotalRequests,
    int FulfilledRequests
);

public record AdminBloodTypeDistributionItemDto(
    string BloodType,
    int UnitsAvailable,
    int RequestsCount,
    double Percentage
);

public record AdminReportsDto(
    string Range,
    AdminReportKpiDto RequestsThisMonth,
    AdminReportKpiDto AvgResponseTime,
    AdminReportKpiDto DonationSuccessRate,
    AdminReportKpiDto EmergencyResolution,
    IReadOnlyList<AdminAnnualDonationPointDto> AnnualDonationsOverview,
    IReadOnlyList<AdminWeeklyRequestPointDto> BloodRequestsThisWeek,
    IReadOnlyList<AdminBloodTypeDistributionItemDto> BloodTypeDistribution
);

// ───── Topbar (Notifications & Messages) ───────────────────────────────────────

public record AdminTopbarNotificationsDto(
    IReadOnlyList<NotificationResponseDto> Items,
    int UnreadCount
);

public record AdminMessageItemDto(
    int Id,
    string SenderName,
    string Subject,
    string Preview,
    bool IsRead,
    DateTime CreatedAt
);

public record AdminTopbarMessagesDto(
    IReadOnlyList<AdminMessageItemDto> Items,
    int UnreadCount
);

// ───── File Export ─────────────────────────────────────────────────────────────

public record AdminExportFileDto(
    byte[] Content,
    string ContentType,
    string FileName
);
