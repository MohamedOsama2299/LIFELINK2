using System.ComponentModel.DataAnnotations;
using LifeLink.Core.Enums;

namespace LifeLink.Core.DTOs;

/// <summary>
/// Data Transfer Object for donor self-registration.
/// </summary>
public record RegisterDonorDto(
    [Required]
    [StringLength(100, MinimumLength = 2)]
    string FullName,

    [Required]
    [EmailAddress]
    string Email,

    [Required]
    [StringLength(100, MinimumLength = 6)]
    string Password,

    [Required]
    string BloodType,

    [Required]
    [Phone]
    string PhoneNumber,

    [Required]
    Gender Gender,

    [Required]
    [RegularExpression(@"^[0-9]{14}$", ErrorMessage = "National ID must be exactly 14 digits.")]
    string NationalId,

    [Required]
    DateTime DateOfBirth,

    decimal? Latitude = null,
    decimal? Longitude = null,
    int? HospitalId = null
);

/// <summary>
/// Data Transfer Object for hospital staff registration.
/// </summary>
public record RegisterHospitalDto(
    [Required]
    [StringLength(100, MinimumLength = 2)]
    string FullName,

    [Required]
    [EmailAddress]
    string Email,

    [Required]
    [StringLength(100, MinimumLength = 6)]
    string Password,

    [Required]
    [Range(1, int.MaxValue, ErrorMessage = "HospitalId must be a valid positive hospital ID.")]
    int HospitalId,

    [Required]
    [RegularExpression(@"^[0-9]{14}$", ErrorMessage = "National ID must be exactly 14 digits.")]
    string NationalId,

    [Required]
    [Phone]
    string PhoneNumber,

    [Required]
    string BloodType
);

/// <summary>
/// Data Transfer Object for user authentication / login.
/// </summary>
public record LoginDto(
    [Required]
    [EmailAddress]
    string Email,

    [Required]
    string Password
);

/// <summary>
/// Response returned upon successful registration or login containing the JWT token.
/// </summary>
public record AuthResponseDto(
    string Token,
    string Email,
    DateTime Expiration,
    string Role = "Donor",
    int? UserId = null,
    string? FullName = null,
    int? HospitalId = null,
    string? RefreshToken = null,
    DateTime? RefreshTokenExpiration = null,
    string? PublicCode = null
);

/// <summary>
/// Data Transfer Object for renewing an expired Access Token using a paired Refresh Token.
/// </summary>
public record RefreshTokenRequestDto(
    [Required]
    string Token,

    [Required]
    string RefreshToken
);

/// <summary>
/// Data Transfer Object for explicitly revoking a Refresh Token (session logout).
/// </summary>
public record RevokeTokenRequestDto(
    [Required]
    string RefreshToken
);

/// <summary>
/// Data Transfer Object for initiating password reset via email OTP code.
/// </summary>
public record ForgotPasswordDto(
    [Required]
    [EmailAddress]
    string Email
);

/// <summary>
/// Data Transfer Object for validating the password reset token or OTP code.
/// </summary>
public record VerifyResetCodeDto : IValidatableObject
{
    [Required(ErrorMessage = "Email is required.")]
    [EmailAddress(ErrorMessage = "Invalid email format.")]
    public string Email { get; init; } = string.Empty;

    public string? Token { get; init; }

    public string? Code { get; init; }

    public VerifyResetCodeDto() { }

    public VerifyResetCodeDto(string email, string code)
    {
        Email = email;
        Code = code;
        Token = code;
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public string ResetToken => !string.IsNullOrWhiteSpace(Token) ? Token.Trim() : (Code?.Trim() ?? string.Empty);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(Token) && string.IsNullOrWhiteSpace(Code))
        {
            yield return new ValidationResult("Reset token is required.", [nameof(Token)]);
        }
    }
}

/// <summary>
/// Data Transfer Object for setting a new password using the validated reset token or code.
/// Supports both 'token' and 'code' payload properties.
/// </summary>
public record ResetPasswordDto : IValidatableObject
{
    [Required(ErrorMessage = "Email is required.")]
    [EmailAddress(ErrorMessage = "Invalid email format.")]
    public string Email { get; init; } = string.Empty;

    public string? Token { get; init; }

    public string? Code { get; init; }

    [Required(ErrorMessage = "New password is required.")]
    [StringLength(100, MinimumLength = 6, ErrorMessage = "Password must be at least 6 characters long.")]
    public string NewPassword { get; init; } = string.Empty;

    public ResetPasswordDto() { }

    public ResetPasswordDto(string email, string token, string newPassword)
    {
        Email = email;
        Token = token;
        Code = token;
        NewPassword = newPassword;
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public string ResetToken => !string.IsNullOrWhiteSpace(Token) ? Token.Trim() : (Code?.Trim() ?? string.Empty);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(Token) && string.IsNullOrWhiteSpace(Code))
        {
            yield return new ValidationResult("Reset token is required.", [nameof(Token)]);
        }
    }
}
