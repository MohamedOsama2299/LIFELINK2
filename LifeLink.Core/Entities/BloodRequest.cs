namespace LifeLink.Core.Entities;

/// <summary>
/// Represents an emergency or scheduled blood request.
/// </summary>
public class BloodRequest : BaseEntity
{
    public string BloodType { get; set; } = string.Empty;
    public int UnitsRequested { get; set; }
    public string Urgency { get; set; } = "Normal";          // "Normal", "Urgent", "Critical"
    public string Status { get; set; } = "Pending";          // "Pending", "Fulfilled", "Cancelled"
    public string? Notes { get; set; }

    // Foreign keys
    public int UserId { get; set; }
    public int HospitalId { get; set; }

    // Navigation properties
    public User User { get; set; } = null!;
    public Hospital Hospital { get; set; } = null!;
}
