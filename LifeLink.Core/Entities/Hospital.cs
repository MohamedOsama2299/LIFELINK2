namespace LifeLink.Core.Entities;

/// <summary>
/// Represents a hospital or blood bank registered on the platform.
/// </summary>
public class Hospital : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? PublicCode { get; set; }
    public string City { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Status { get; set; } = "Approved";
    public int BedsCount { get; set; } = 0;
    public int? FoundedYear { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }

    // Navigation properties
    public ICollection<BloodInventory> BloodInventories { get; set; } = [];
    public ICollection<BloodRequest> BloodRequests { get; set; } = [];
    public ICollection<User> StaffUsers { get; set; } = [];
    public ICollection<BloodDonation> VerifiedDonations { get; set; } = [];
}
