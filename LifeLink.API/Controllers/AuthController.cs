using LifeLink.Core.DTOs;
using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;

namespace LifeLink.API.Controllers;

[ApiController]
[Route("api/[controller]")]
[AllowAnonymous]
[EnableRateLimiting("auth-limiter")]
public class AuthController(IAuthService authService) : ControllerBase
{
    /// <summary>
    /// Registers a new donor account and returns a JWT authentication token.
    /// </summary>
    /// <param name="dto">Donor registration payload.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpPost("register-donor")]
    [ProducesResponseType(typeof(AuthResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<AuthResponseDto>> RegisterDonor(
        [FromBody] RegisterDonorDto dto,
        CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        try
        {
            var response = await authService.RegisterDonorAsync(dto, ct);
            return Ok(response);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Registers a new hospital staff account and returns a JWT authentication token.
    /// </summary>
    /// <param name="dto">Hospital registration payload.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpPost("register-hospital")]
    [ProducesResponseType(typeof(AuthResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<AuthResponseDto>> RegisterHospital(
        [FromBody] RegisterHospitalDto dto,
        CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        try
        {
            var response = await authService.RegisterHospitalAsync(dto, ct);
            return Ok(response);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Authenticates user credentials and issues a JWT token.
    /// </summary>
    /// <param name="dto">Login credentials payload.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpPost("login")]
    [ProducesResponseType(typeof(AuthResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<AuthResponseDto>> Login(
        [FromBody] LoginDto dto,
        CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        try
        {
            var response = await authService.LoginAsync(dto, ct);
            return Ok(response);
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Initiates the forgot-password flow by generating a 6-digit OTP and sending it via email.
    /// </summary>
    /// <param name="dto">Forgot password request payload containing the user's registered email.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpPost("forgot-password")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ForgotPassword(
        [FromBody] ForgotPasswordDto dto,
        CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        try
        {
            await authService.ForgotPasswordAsync(dto, ct);
            return Ok(new { message = "If an account with this email exists, a password reset code has been sent." });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Verifies if a 6-digit password reset OTP code is valid and unexpired.
    /// </summary>
    /// <param name="dto">Verify reset code payload.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpPost("verify-reset-code")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> VerifyResetCode(
        [FromBody] VerifyResetCodeDto dto,
        CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        try
        {
            var isValid = await authService.VerifyResetCodeAsync(dto, ct);
            if (!isValid)
            {
                return BadRequest(new { message = "Invalid or expired password reset code." });
            }

            return Ok(new { message = "Reset code is valid." });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Resets user password using the verified 6-digit OTP code and sets the new password.
    /// </summary>
    /// <param name="dto">Reset password payload containing email, code, and new password.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpPost("reset-password")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ResetPassword(
        [FromBody] ResetPasswordDto dto,
        CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        try
        {
            await authService.ResetPasswordAsync(dto, ct);
            return Ok(new { message = "Password has been successfully reset. You can now login with your new password." });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Refreshes an expired JWT access token using a paired valid Refresh Token.
    /// Implements Refresh Token Rotation (RTR).
    /// </summary>
    /// <param name="dto">Refresh token payload containing the expired access token and refresh token.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpPost("refresh-token")]
    [HttpPost("/auth/refresh-token")]
    [ProducesResponseType(typeof(AuthResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<AuthResponseDto>> RefreshToken(
        [FromBody] RefreshTokenRequestDto dto,
        CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        try
        {
            var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString();
            var response = await authService.RefreshTokenAsync(dto, ipAddress, ct);
            return Ok(response);
        }
        catch (SecurityTokenException ex)
        {
            return Unauthorized(new { message = ex.Message });
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Revokes an active Refresh Token to terminate a session (logout).
    /// </summary>
    /// <param name="dto">Payload containing the refresh token to revoke.</param>
    /// <param name="ct">Cancellation token.</param>
    [HttpPost("revoke-token")]
    [HttpPost("/auth/revoke-token")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> RevokeToken(
        [FromBody] RevokeTokenRequestDto dto,
        CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        try
        {
            var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString();
            await authService.RevokeTokenAsync(dto, ipAddress, ct);
            return Ok(new { message = "Token successfully revoked." });
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}
