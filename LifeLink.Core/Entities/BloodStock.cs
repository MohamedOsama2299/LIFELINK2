using LifeLink.Core.Enums;

namespace LifeLink.Core.Entities;

/// <summary>
/// Represents blood inventory stock at a specific hospital or blood bank.
/// </summary>
public class BloodStock : BaseEntity
{
    // Foreign key to Hospital
    public int HospitalId { get; set; }
    public Hospital Hospital { get; set; } = null!;

    // Blood Group Enum
    public BloodGroup BloodType { get; set; }

    // Current quantity in units
    public int QuantityUnits { get; set; }

    // Timestamp of last update
    public DateTime LastUpdatedAt { get; set; } = DateTime.UtcNow;
}
