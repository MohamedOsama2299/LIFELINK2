using System.ComponentModel.DataAnnotations;

namespace LifeLink.Core.DTOs;

public record CampaignDto(
    int Id,
    string Title,
    string Description,
    string Location,
    int? HospitalId,
    string? HospitalName,
    DateTime StartDateUtc,
    DateTime EndDateUtc,
    bool IsActive,
    string? BannerImageUrl,
    int TargetUnits
);

public record CreateCampaignDto(
    [Required, StringLength(200, MinimumLength = 2)] string Title,
    [Required, StringLength(2000, MinimumLength = 2)] string Description,
    [Required, StringLength(300, MinimumLength = 2)] string Location,
    [Required] DateTime StartDateUtc,
    [Required] DateTime EndDateUtc,
    int? HospitalId = null,
    [StringLength(500)] string? BannerImageUrl = null,
    [Range(0, 100000)] int TargetUnits = 0
);
