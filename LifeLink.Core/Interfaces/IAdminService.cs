using LifeLink.Core.DTOs;

namespace LifeLink.Core.Interfaces;

/// <summary>
/// Service interface for Admin operations, dashboard aggregates, reports, and user administration.
/// </summary>
public interface IAdminService
{
    /// <summary>
    /// Retrieves executive dashboard overview KPI totals.
    /// </summary>
    Task<AdminDashboardSummaryDto> GetDashboardSummaryAsync(CancellationToken ct = default);

    /// <summary>
    /// Retrieves donation performance metrics and monthly breakdown (Completed vs Cancelled).
    /// </summary>
    Task<DonationMetricsReportDto> GetDonationMetricsReportAsync(int months = 6, CancellationToken ct = default);

    /// <summary>
    /// Retrieves top 10 donors ordered by total completed donations.
    /// </summary>
    Task<IReadOnlyList<TopDonorReportDto>> GetTopDonorsReportAsync(int count = 10, CancellationToken ct = default);

    /// <summary>
    /// Retrieves a paginated list of users filtered by role, status, and search query.
    /// </summary>
    Task<PaginatedUserResponseDto> GetPaginatedUsersAsync(UserFilterDto filter, CancellationToken ct = default);

    /// <summary>
    /// Activates or deactivates a user account.
    /// </summary>
    Task<AdminUserListItemDto> ToggleUserStatusAsync(int userId, bool? isActive = null, string? reason = null, CancellationToken ct = default);
}
