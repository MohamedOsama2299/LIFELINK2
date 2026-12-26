using LifeLink.Core.DTOs;

namespace LifeLink.Core.Interfaces;

/// <summary>
/// Service contract for the global LifeLink Admin Portal (SuperAdmin / Admin).
/// </summary>
public interface IAdminPortalService
{
    // Hospitals
    Task<AdminPagedResultDto<AdminHospitalListItemDto>> GetHospitalsAsync(AdminHospitalQueryDto query, CancellationToken ct = default);
    Task<AdminHospitalDetailDto> GetHospitalByIdAsync(int id, CancellationToken ct = default);
    Task<AdminHospitalDetailDto> CreateHospitalAsync(AdminCreateHospitalDto dto, CancellationToken ct = default);
    Task<AdminHospitalDetailDto> UpdateHospitalAsync(int id, AdminUpdateHospitalDto dto, CancellationToken ct = default);
    Task<AdminHospitalDetailDto> ApproveHospitalAsync(int id, CancellationToken ct = default);
    Task<AdminHospitalDetailDto> DisableHospitalAsync(int id, CancellationToken ct = default);
    Task DeleteHospitalAsync(int id, CancellationToken ct = default);

    // Blood Requests
    Task<AdminPagedResultDto<AdminBloodRequestItemDto>> GetBloodRequestsAsync(AdminBloodRequestQueryDto query, CancellationToken ct = default);
    Task<AdminBloodRequestItemDto> CreateBloodRequestAsync(int adminUserId, AdminCreateBloodRequestDto dto, CancellationToken ct = default);

    // Emergencies
    Task<IReadOnlyList<AdminEmergencyItemDto>> GetEmergenciesAsync(CancellationToken ct = default);
    Task<AdminEmergencyItemDto> ResolveEmergencyAsync(int id, CancellationToken ct = default);

    // Donations
    Task<AdminDonationSummaryDto> GetDonationsSummaryAsync(CancellationToken ct = default);
    Task<AdminPagedResultDto<AdminDonationItemDto>> GetDonationsAsync(AdminDonationQueryDto query, CancellationToken ct = default);
    Task<AdminExportFileDto> ExportDonationsAsync(string format, AdminDonationQueryDto query, CancellationToken ct = default);

    // Reports & Analytics
    Task<AdminReportsDto> GetReportsAsync(string? range = "30d", CancellationToken ct = default);
    Task<AdminExportFileDto> ExportReportsAsync(string format, string? range = "30d", CancellationToken ct = default);

    // Topbar
    Task<AdminTopbarNotificationsDto> GetNotificationsAsync(int adminUserId, CancellationToken ct = default);
    Task<AdminTopbarMessagesDto> GetMessagesAsync(int adminUserId, CancellationToken ct = default);
}
