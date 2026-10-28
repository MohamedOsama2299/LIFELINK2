namespace LifeLink.Core.Entities;

/// <summary>
/// Represents a persistent Refresh Token issued to a user for session renewal.
/// Implements Refresh Token Rotation (RTR) to mitigate token theft and replay attacks.
/// </summary>
public class RefreshToken : BaseEntity
{
    public int UserId { get; set; }
    public User? User { get; set; }

    /// <summary>
    /// Cryptographically secure random token string.
    /// </summary>
    public string Token { get; set; } = string.Empty;

    /// <summary>
    /// JTI (JWT ID) of the access token paired with this refresh token.
    /// </summary>
    public string JwtId { get; set; } = string.Empty;

    /// <summary>
    /// Token expiry timestamp in UTC.
    /// </summary>
    public DateTime ExpiresAt { get; set; }

    /// <summary>
    /// Timestamp when this token was revoked (null if active).
    /// </summary>
    public DateTime? RevokedAt { get; set; }

    /// <summary>
    /// If rotated, points to the new replacement refresh token.
    /// </summary>
    public string? ReplacedByToken { get; set; }

    /// <summary>
    /// Audit reason why token was revoked (e.g. "Replaced by new token", "Logout", "Session revoked").
    /// </summary>
    public string? ReasonRevoked { get; set; }

    /// <summary>
    /// Client IP address that requested this token.
    /// </summary>
    public string? CreatedByIp { get; set; }

    /// <summary>
    /// Client IP address that revoked this token.
    /// </summary>
    public string? RevokedByIp { get; set; }

    /// <summary>
    /// Indicates whether the token has expired.
    /// </summary>
    public bool IsExpired => DateTime.UtcNow >= ExpiresAt;

    /// <summary>
    /// Indicates whether the token has been explicitly revoked.
    /// </summary>
    public bool IsRevoked => RevokedAt.HasValue;

    /// <summary>
    /// Indicates whether the token is currently valid and usable.
    /// </summary>
    public bool IsActive => !IsRevoked && !IsExpired;
}
