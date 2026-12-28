using LifeLink.Core.DTOs;

namespace LifeLink.Core.Interfaces;

public interface ICampaignService
{
    Task<IReadOnlyList<CampaignDto>> GetActiveCampaignsAsync(CancellationToken ct = default);
    Task<CampaignDto> CreateCampaignAsync(CreateCampaignDto dto, CancellationToken ct = default);
    Task DeleteCampaignAsync(int id, CancellationToken ct = default);
}
