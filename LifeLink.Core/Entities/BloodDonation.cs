using System.ComponentModel.DataAnnotations;

namespace LifeLink.Core.Entities;

/// <summary>
/// Records a blood donation event by a user (donor) and optionally links to a donation request.
/// </summary>
public class BloodDonation : BaseEntity
{
    public string BloodType { get; set; } = string.Empty;
    public string? PublicCode { get; set; }
    public int UnitsDonated { get; set; } = 1;
    public DateTime DonationDate { get; set; } = DateTime.UtcNow;
    public string Status { get; set; } = "Completed";       // "Scheduled", "Completed", "Cancelled"
    public string? Notes { get; set; }

    // Hospital Receipt Verification
    public bool IsVerifiedByHospital { get; set; } = false;
    public DateTime? VerifiedAt { get; set; }
    public int? VerifiedByHospitalId { get; set; }
    public Hospital? VerifiedByHospital { get; set; }

    // Foreign key to Donor (User)
    public int UserId { get; set; }
    public User User { get; set; } = null!;

    // Optional foreign key to the associated DonationRequest
    public int? DonationRequestId { get; set; }
    public DonationRequest? DonationRequest { get; set; }

    // Optional foreign key to the associated AppointmentSlot
    public int? AppointmentSlotId { get; set; }
    public AppointmentSlot? AppointmentSlot { get; set; }

    // Optional target hospital for standalone/general donations awaiting verification
    public int? TargetHospitalId { get; set; }
    public Hospital? TargetHospital { get; set; }

    [Timestamp]
    public byte[] RowVersion { get; set; } = [];
}
