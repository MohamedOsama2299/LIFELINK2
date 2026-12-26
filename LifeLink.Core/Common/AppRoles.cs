namespace LifeLink.Core.Common;

/// <summary>
/// Role name constants for role-based authorization across LifeLink.
/// </summary>
public static class AppRoles
{
    public const string SuperAdmin = "SuperAdmin";
    public const string Admin = "Admin";
    public const string AdminPortal = SuperAdmin + "," + Admin;
    public const string Hospital = "Hospital";
    public const string HospitalAdmin = "HospitalAdmin";
    public const string Donor = "Donor";
    public const string HospitalStaff = Hospital + "," + HospitalAdmin;
    public const string HospitalStaffOrAdmin = HospitalStaff + "," + Admin;

    public static readonly string[] All = [ SuperAdmin, Admin, Hospital, HospitalAdmin, Donor ];

    public static bool IsHospitalRole(string? role) =>
        !string.IsNullOrWhiteSpace(role) &&
        (string.Equals(role.Trim(), Hospital, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(role.Trim(), HospitalAdmin, StringComparison.OrdinalIgnoreCase));

    public static bool IsValid(string? role) =>
        !string.IsNullOrWhiteSpace(role) && All.Contains(role.Trim(), StringComparer.OrdinalIgnoreCase);
}
