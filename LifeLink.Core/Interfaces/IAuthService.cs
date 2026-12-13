using LifeLink.Core.DTOs;

namespace LifeLink.Core.Interfaces;

/// <summary>
/// Service interface for handling user authentication and token generation.
/// </summary>
public interface IAuthService
{
    /// <summary>
    /// Registers a new donor account, hashes their password, persists to the database, and generates a JWT.
    /// </summary>
    Task<AuthResponseDto> RegisterDonorAsync(RegisterDonorDto dto, CancellationToken ct = default);

    /// <summary>
    /// Registers a new hospital staff (HospitalAdmin) account linked to an existing hospital and generates a JWT.
    /// </summary>
    Task<AuthResponseDto> RegisterHospitalAsync(RegisterHospitalDto dto, CancellationToken ct = default);

    /// <summary>
    /// Validates user credentials and returns a new JWT on successful authentication.
    /// </summary>
    Task<AuthResponseDto> LoginAsync(LoginDto dto, CancellationToken ct = default);

    /// <summary>
    /// Generates a 6-digit password reset code, stores it on the user with a 15-minute expiration, and dispatches the code via email.
    /// </summary>
    Task ForgotPasswordAsync(ForgotPasswordDto dto, CancellationToken ct = default);

    /// <summary>
    /// Validates the provided 6-digit reset code against the user's active reset token.
    /// </summary>
    Task<bool> VerifyResetCodeAsync(VerifyResetCodeDto dto, CancellationToken ct = default);

    /// <summary>
    /// Validates the reset code, hashes the new password, and clears the reset token.
    /// </summary>
    Task ResetPasswordAsync(ResetPasswordDto dto, CancellationToken ct = default);

    /// <summary>
    /// Validates an expired access token and its paired refresh token, performing Refresh Token Rotation (RTR).
    /// </summary>
    Task<AuthResponseDto> RefreshTokenAsync(RefreshTokenRequestDto dto, string? ipAddress = null, CancellationToken ct = default);

    /// <summary>
    /// Explicitly revokes an active refresh token to end a session.
    /// </summary>
    Task RevokeTokenAsync(RevokeTokenRequestDto dto, string? ipAddress = null, CancellationToken ct = default);
}
