using System.Security.Claims;
using LifeLink.Core.Common;

namespace LifeLink.API.Extensions;

/// <summary>
/// Extension methods for ClaimsPrincipal to extract strongly-typed user claims.
/// </summary>
public static class ClaimsPrincipalExtensions
{
    /// <summary>
    /// Extracts the integer UserId from the user's claims (ClaimTypes.NameIdentifier or 'sub').
    /// </summary>
    public static int? GetUserId(this ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);

        var idClaim = user.FindFirst(ClaimTypes.NameIdentifier)?.Value
                   ?? user.FindFirst("sub")?.Value;

        return int.TryParse(idClaim, out var userId) ? userId : null;
    }

    /// <summary>
    /// Extracts the user's role from claims.
    /// </summary>
    public static string? GetRole(this ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return user.FindFirst(ClaimTypes.Role)?.Value
            ?? user.FindFirst("role")?.Value;
    }

    /// <summary>
    /// Extracts the user's associated HospitalId from claims if assigned.
    /// Supports standardized 'hospital_id' claim with fallback to 'HospitalId'.
    /// </summary>
    public static int? GetHospitalId(this ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);

        var idClaim = user.FindFirst("hospital_id")?.Value
                   ?? user.FindFirst("HospitalId")?.Value;
        return int.TryParse(idClaim, out var hospitalId) ? hospitalId : null;
    }

    /// <summary>
    /// Returns true if the authenticated user has the Admin role.
    /// </summary>
    public static bool IsAdmin(this ClaimsPrincipal user) =>
        user.IsInRole(AppRoles.Admin) ||
        user.IsInRole(AppRoles.SuperAdmin) ||
        string.Equals(user.GetRole(), AppRoles.Admin, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(user.GetRole(), AppRoles.SuperAdmin, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Returns true if the authenticated user has the Hospital or HospitalAdmin role.
    /// </summary>
    public static bool IsHospitalStaff(this ClaimsPrincipal user) =>
        user.IsInRole(AppRoles.Hospital) || user.IsInRole(AppRoles.HospitalAdmin) || AppRoles.IsHospitalRole(user.GetRole());
}
