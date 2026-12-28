namespace LifeLink.Core.Entities;

/// <summary>
/// Represents an emergency SOS alert triggered by a user with GPS coordinates.
/// </summary>
public class SosAlert : BaseEntity
{
    public int UserId { get; set; }
    public User? User { get; set; }

    public string? BloodType { get; set; }
    public decimal Latitude { get; set; }
    public decimal Longitude { get; set; }
    public string Status { get; set; } = "Active"; // Active, Cancelled, Resolved
    public string? Notes { get; set; }

    public int NotifiedHospitalsCount { get; set; }
    public int NotifiedDonorsCount { get; set; }

    public DateTime? CancelledAtUtc { get; set; }
    public DateTime? ResolvedAtUtc { get; set; }
}
