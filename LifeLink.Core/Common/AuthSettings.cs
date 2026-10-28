namespace LifeLink.Core.Common;

/// <summary>
/// JWT Authentication configuration options.
/// </summary>
public class AuthSettings
{
    public const string SectionName = "AuthSettings";

    public string SecretKey { get; set; } = string.Empty;
    public string Issuer { get; set; } = string.Empty;
    public string Audience { get; set; } = string.Empty;
    public int ExpiryInDays { get; set; } = 7;
    public int AccessTokenExpirationMinutes { get; set; } = 60;
    public int RefreshTokenExpirationDays { get; set; } = 7;
}
