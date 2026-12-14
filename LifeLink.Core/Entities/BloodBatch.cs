using System.ComponentModel.DataAnnotations;

namespace LifeLink.Core.Entities;

/// <summary>
/// Represents a tracked batch of blood units with collection and expiration timestamps.
/// </summary>
public class BloodBatch : BaseEntity
{
    public int HospitalId { get; set; }
    public Hospital Hospital { get; set; } = null!;

    public string BloodType { get; set; } = string.Empty;
    public int Units { get; set; }
    public DateTime CollectedAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public bool IsExpired { get; set; }
    public string? Notes { get; set; }

    [Timestamp]
    public byte[] RowVersion { get; set; } = [];
}
