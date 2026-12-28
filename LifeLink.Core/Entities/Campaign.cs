namespace LifeLink.Core.Entities;

/// <summary>
/// Represents a blood donation campaign displayed on the Donor App Home screen.
/// </summary>
public class Campaign : BaseEntity
{
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;

    public int? HospitalId { get; set; }
    public Hospital? Hospital { get; set; }

    public DateTime StartDateUtc { get; set; }
    public DateTime EndDateUtc { get; set; }
    public bool IsActive { get; set; } = true;
    public string? BannerImageUrl { get; set; }
    public int TargetUnits { get; set; }
}
