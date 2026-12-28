using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;
using LifeLink.Core.Exceptions;
using LifeLink.Core.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace LifeLink.BLL.Services;

public class CampaignService(IUnitOfWork unitOfWork) : ICampaignService
{
    private IGenericRepository<Campaign> CampaignRepo => unitOfWork.Repository<Campaign>();
    private IGenericRepository<Hospital> HospitalRepo => unitOfWork.Repository<Hospital>();

    public async Task<IReadOnlyList<CampaignDto>> GetActiveCampaignsAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var campaigns = await CampaignRepo.Query()
            .Include(c => c.Hospital)
            .Where(c => c.IsActive && c.EndDateUtc >= now)
            .OrderBy(c => c.StartDateUtc)
            .ToListAsync(ct);

        return campaigns.Select(MapToDto).ToList();
    }

    public async Task<CampaignDto> CreateCampaignAsync(CreateCampaignDto dto, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (dto.EndDateUtc <= dto.StartDateUtc)
        {
            throw new BadRequestException("EndDateUtc must be greater than StartDateUtc.");
        }

        Hospital? hospital = null;
        if (dto.HospitalId.HasValue)
        {
            if (dto.HospitalId.Value <= 0)
            {
                throw new BadRequestException("HospitalId must be a positive integer.");
            }
            hospital = await HospitalRepo.Query().FirstOrDefaultAsync(h => h.Id == dto.HospitalId.Value, ct)
                ?? throw new NotFoundException($"Hospital with ID {dto.HospitalId.Value} was not found.");
        }

        var campaign = new Campaign
        {
            Title = dto.Title.Trim(),
            Description = dto.Description.Trim(),
            Location = dto.Location.Trim(),
            HospitalId = hospital?.Id,
            StartDateUtc = dto.StartDateUtc,
            EndDateUtc = dto.EndDateUtc,
            IsActive = true,
            BannerImageUrl = dto.BannerImageUrl?.Trim(),
            TargetUnits = dto.TargetUnits
        };

        await CampaignRepo.AddAsync(campaign, ct);
        await unitOfWork.CompleteAsync(ct);
        campaign.Hospital = hospital;

        return MapToDto(campaign);
    }

    public async Task DeleteCampaignAsync(int id, CancellationToken ct = default)
    {
        var campaign = await CampaignRepo.GetByIdAsync(id, ct)
            ?? throw new NotFoundException($"Campaign with ID {id} was not found.");

        CampaignRepo.Delete(campaign);
        await unitOfWork.CompleteAsync(ct);
    }

    private static CampaignDto MapToDto(Campaign c) =>
        new(
            c.Id,
            c.Title,
            c.Description,
            c.Location,
            c.HospitalId,
            c.Hospital?.Name,
            c.StartDateUtc,
            c.EndDateUtc,
            c.IsActive,
            c.BannerImageUrl,
            c.TargetUnits
        );
}
