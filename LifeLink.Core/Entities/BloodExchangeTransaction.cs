namespace LifeLink.Core.Entities;

/// <summary>
/// Records a blood replacement/exchange transaction where a donor provides
/// replacement blood in exchange for another requested blood type from hospital stock.
/// </summary>
public class BloodExchangeTransaction : BaseEntity
{
    public int HospitalId { get; set; }
    public Hospital Hospital { get; set; } = null!;

    public string RequestedBloodType { get; set; } = string.Empty;
    public int RequestedUnits { get; set; }

    public string ReplacementBloodType { get; set; } = string.Empty;
    public int ReplacementUnits { get; set; }

    public string DonorName { get; set; } = string.Empty;
    public string DonorNationalId { get; set; } = string.Empty;
    public string DonorPhone { get; set; } = string.Empty;

    public int? DonorUserId { get; set; }
    public User? DonorUser { get; set; }

    public string? Notes { get; set; }
    public DateTime ProcessedAtUtc { get; set; } = DateTime.UtcNow;
}

