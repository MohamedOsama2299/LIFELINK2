namespace LifeLink.Core.Entities;

/// <summary>
/// Represents a bookable donation appointment slot at a hospital.
/// Each slot tracks availability and reservation status to prevent double booking.
/// </summary>
public class AppointmentSlot : BaseEntity
{
    /// <summary>Scheduled start time of the appointment (UTC).</summary>
    public DateTime SlotStartUtc { get; set; }

    /// <summary>Scheduled end time of the appointment (UTC).</summary>
    public DateTime SlotEndUtc { get; set; }

    /// <summary>Whether this slot has been reserved by a donor.</summary>
    public bool IsBooked { get; set; } = false;

    /// <summary>Optional foreign key to the registered donor user who booked the slot.</summary>
    public int? DonorUserId { get; set; }

    /// <summary>Navigation property to the donor user.</summary>
    public User? DonorUser { get; set; }

    /// <summary>Name of the donor who booked the slot (denormalized for quick read).</summary>
    public string? DonorName { get; set; }

    /// <summary>Phone number of the donor who booked the slot.</summary>
    public string? DonorPhone { get; set; }

    /// <summary>UTC timestamp when the booking was confirmed.</summary>
    public DateTime? BookedAtUtc { get; set; }

    // Concurrency token — prevents double booking under concurrent requests
    [System.ComponentModel.DataAnnotations.Timestamp]
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    // Foreign key
    public int HospitalId { get; set; }

    // Navigation property
    public Hospital Hospital { get; set; } = null!;
}
