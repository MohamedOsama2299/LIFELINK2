using System.ComponentModel.DataAnnotations;

namespace LifeLink.Core.Entities;

/// <summary>
/// Represents a blood donation request with geolocation support for emergency donor matching.
/// </summary>
public class DonationRequest : BaseEntity
{
    public string PatientName { get; set; } = string.Empty;
    public string BloodType { get; set; } = string.Empty;       // e.g. "A+", "O-", "AB+"
    public int UnitsNeeded { get; set; } = 1;
    public string UrgencyLevel { get; set; } = "Normal";       // "Normal", "Urgent", "Critical"
    public string Status { get; set; } = "Pending";             // "Pending", "Active", "Fulfilled", "Cancelled"
    public bool IsFulfilled { get; set; } = false;

    /// <summary>
    /// When true, this is a direct hospital blood-bank exchange request (patient brings a matching donor).
    /// Exchange requests are excluded from general broadcast / nearby donor lists.
    /// </summary>
    public bool IsExchange { get; set; } = false;

    /// <summary>
    /// True when the creator has explicitly cancelled this request.
    /// Cancelled requests are excluded from all active and nearby lists.
    /// </summary>
    public bool IsCancelled { get; set; } = false;

    /// <summary>
    /// UTC timestamp of when this request was completed/fulfilled, if applicable.
    /// </summary>
    public DateTime? CompletedAt { get; set; }

    /// <summary>
    /// UTC timestamp of when this request was cancelled, if applicable.
    /// </summary>
    public DateTime? CancelledAt { get; set; }

    /// <summary>
    /// UTC timestamp of when this request expires if not fulfilled.
    /// Used by scheduled background expiration jobs.
    /// </summary>
    public DateTime? ExpiresAt { get; set; }

    public string? HospitalName { get; set; }
    public string Address { get; set; } = string.Empty;
    public string? ContactPhone { get; set; }
    public string? Notes { get; set; }
    public string? QrToken { get; set; }
    public DateTime? QrVerifiedAtUtc { get; set; }

    // Geolocation coordinates for emergency matching
    public decimal Latitude { get; set; }
    public decimal Longitude { get; set; }

    // Foreign key & navigation to requesting user
    public int UserId { get; set; }
    public User User { get; set; } = null!;

    // Optional foreign key & navigation to hospital
    public int? HospitalId { get; set; }
    public Hospital? Hospital { get; set; }

    // Navigation: donations linked to this request
    public ICollection<BloodDonation> Donations { get; set; } = [];

    [Timestamp]
    public byte[] RowVersion { get; set; } = [];
}
