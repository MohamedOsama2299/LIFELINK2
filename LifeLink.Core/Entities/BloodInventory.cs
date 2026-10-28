namespace LifeLink.Core.Entities;

/// <summary>
/// Tracks the blood stock levels at a specific hospital.
/// </summary>
public class BloodInventory : BaseEntity
{
    public string BloodType { get; set; } = string.Empty;    // e.g. "A+", "O-", "AB+"
    public int UnitsAvailable { get; set; }
    public DateTime LastUpdated { get; set; } = DateTime.UtcNow;

    // Foreign key
    public int HospitalId { get; set; }

    // Navigation property
    public Hospital Hospital { get; set; } = null!;
}
