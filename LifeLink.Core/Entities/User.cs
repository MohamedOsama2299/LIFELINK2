using LifeLink.Core.Enums;

namespace LifeLink.Core.Entities;

/// <summary>
/// Represents a registered user (donor or requester) in the LifeLink platform.
/// </summary>
public class User : BaseEntity
{
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public string? EmergencyContact { get; set; }
    public string BloodType { get; set; } = string.Empty;       // e.g. "A+", "O-", "AB+"
    public DateTime DateOfBirth { get; set; }
    public string Address { get; set; } = string.Empty;

    // Biological gender
    public Gender Gender { get; set; } = Gender.Male;

    // National Identification Number (14 numeric digits; null for non-donor staff accounts)
    public string? NationalId { get; set; }

    // Geolocation for proximity-based donor matching
    public decimal? Latitude { get; set; }
    public decimal? Longitude { get; set; }

    // Account active status (toggleable by Admin)
    public bool IsActive { get; set; } = true;

    // Incremented whenever active access tokens must be revoked (logout, deactivation, role change)
    public int TokenVersion { get; set; } = 1;

    // Password reset token and expiry
    public string? PasswordResetToken { get; set; }
    public DateTime? PasswordResetTokenExpiresAt { get; set; }

    // Direct Refresh Token properties on User entity
    public string? RefreshToken { get; set; }
    public DateTime? RefreshTokenExpiryTime { get; set; }
    public bool IsRefreshTokenRevoked { get; set; } = false;

    // Recorded chronic illnesses or donation eligibility blockers
    public string? MedicalHistory { get; set; }

    // Last blood donation completion timestamp
    public DateTime? LastDonationDate { get; set; }

    // Role-based access control (Admin, Hospital, Donor)
    public string Role { get; set; } = "Donor";

    // Associated hospital (applicable when Role is Hospital staff)
    public int? HospitalId { get; set; }
    public Hospital? Hospital { get; set; }

    // Navigation properties
    public ICollection<BloodDonation> BloodDonations { get; set; } = [];
    public ICollection<BloodRequest> BloodRequests { get; set; } = [];
    public ICollection<DonationRequest> DonationRequests { get; set; } = [];
    public ICollection<Notification> Notifications { get; set; } = [];
    public ICollection<RefreshToken> RefreshTokens { get; set; } = [];
}
