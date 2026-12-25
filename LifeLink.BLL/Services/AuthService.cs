    using System.Data;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using LifeLink.Core.Common;
using LifeLink.Core.DTOs;
using LifeLink.Core.Entities;
using LifeLink.Core.Exceptions;
using LifeLink.Core.Interfaces;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
namespace LifeLink.BLL.Services;
/// <summary>
/// Service providing user registration, password verification with IPasswordHasher,
/// JWT token generation, Refresh Token Rotation (RTR), and email-based password reset flows.
/// </summary>
public class AuthService(
    IUnitOfWork unitOfWork,
    IOptions<AuthSettings> authSettingsOptions,
    IPasswordHasher<User> passwordHasher,
    IEmailService emailService,
    IMemoryCache memoryCache) : IAuthService
{
    private const int MaxFailedResetAttempts = 5;
    private static readonly TimeSpan ResetLockoutDuration = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan ForgotPasswordCooldown = TimeSpan.FromSeconds(60);
    private readonly AuthSettings _authSettings = authSettingsOptions.Value;
    private IGenericRepository<User> UserRepo => unitOfWork.Repository<User>();
    private IGenericRepository<RefreshToken> RefreshTokenRepo => unitOfWork.Repository<RefreshToken>();

    public async Task<AuthResponseDto> RegisterDonorAsync(RegisterDonorDto dto, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var normalizedEmail = dto.Email.Trim().ToLowerInvariant();
        var existingUsers = await UserRepo.FindAsync(u => u.Email == normalizedEmail, ct);
        if (existingUsers.Any())
        {
            throw new InvalidOperationException($"A user with email '{dto.Email}' already exists.");
        }

        var normalizedNationalId = dto.NationalId?.Trim();
        if (!string.IsNullOrWhiteSpace(normalizedNationalId))
        {
            var existingNationalId = await UserRepo.FindAsync(u => u.NationalId == normalizedNationalId, ct);
            if (existingNationalId.Any())
            {
                throw new InvalidOperationException($"A user with National ID '{normalizedNationalId}' is already registered.");
            }
        }

        if (!BloodTypes.IsValid(dto.BloodType))
        {
            throw new ArgumentException($"Invalid blood type '{dto.BloodType}'.");
        }

        var user = new User
        {
            FullName = dto.FullName.Trim(),
            Email = normalizedEmail,
            PhoneNumber = dto.PhoneNumber.Trim(),
            BloodType = BloodTypes.Normalize(dto.BloodType),
            Gender = dto.Gender,
            NationalId = string.IsNullOrWhiteSpace(normalizedNationalId) ? null : normalizedNationalId,
            DateOfBirth = dto.DateOfBirth,
            Latitude = dto.Latitude,
            Longitude = dto.Longitude,
            Role = AppRoles.Donor,
            HospitalId = null
        };

        user.PasswordHash = passwordHasher.HashPassword(user, dto.Password);

        await UserRepo.AddAsync(user, ct);
        await unitOfWork.CompleteAsync(ct);

        return await BuildAuthResponseAsync(user, null, ct);
    }

    public async Task<AuthResponseDto> RegisterHospitalAsync(RegisterHospitalDto dto, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var normalizedEmail = dto.Email.Trim().ToLowerInvariant();
        var existingUsers = await UserRepo.FindAsync(u => u.Email == normalizedEmail, ct);
        if (existingUsers.Any())
        {
            throw new InvalidOperationException($"A user with email '{dto.Email}' already exists.");
        }

        var normalizedNationalId = dto.NationalId.Trim();
        var existingNationalId = await UserRepo.FindAsync(u => u.NationalId == normalizedNationalId, ct);
        if (existingNationalId.Any())
        {
            throw new ConflictException($"A user with National ID '{normalizedNationalId}' is already registered.");
        }

        if (!BloodTypes.IsValid(dto.BloodType))
        {
            throw new ArgumentException($"Invalid blood type '{dto.BloodType}'. Accepted values: {string.Join(", ", BloodTypes.All)}.");
        }

        var hospitalExists = await unitOfWork.Repository<Hospital>().ExistsAsync(dto.HospitalId, ct);
        if (!hospitalExists)
        {
            throw new InvalidOperationException($"Hospital with ID '{dto.HospitalId}' does not exist.");
        }

        var user = new User
        {
            FullName = dto.FullName.Trim(),
            Email = normalizedEmail,
            PhoneNumber = dto.PhoneNumber.Trim(),
            BloodType = BloodTypes.Normalize(dto.BloodType),
            NationalId = normalizedNationalId,
            Role = AppRoles.HospitalAdmin,
            HospitalId = dto.HospitalId
        };

        user.PasswordHash = passwordHasher.HashPassword(user, dto.Password);

        await UserRepo.AddAsync(user, ct);
        await unitOfWork.CompleteAsync(ct);

        return await BuildAuthResponseAsync(user, null, ct);
    }

    public async Task<AuthResponseDto> LoginAsync(LoginDto dto, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var normalizedEmail = dto.Email.Trim().ToLowerInvariant();
        var existingUsers = await UserRepo.FindAsync(u => u.Email == normalizedEmail, ct);
        var user = existingUsers.FirstOrDefault();

        if (user is null)
        {
            throw new UnauthorizedAccessException("Invalid email or password.");
        }

        var result = passwordHasher.VerifyHashedPassword(user, user.PasswordHash, dto.Password);
        if (result == PasswordVerificationResult.Failed)
        {
            throw new UnauthorizedAccessException("Invalid email or password.");
        }

        if (!user.IsActive)
        {
            throw new UnauthorizedAccessException("This account has been deactivated.");
        }

        // Rehash password if algorithm upgraded
        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = passwordHasher.HashPassword(user, dto.Password);
            UserRepo.Update(user);
            await unitOfWork.CompleteAsync(ct);
        }

        return await BuildAuthResponseAsync(user, null, ct);
    }

    public async Task ForgotPasswordAsync(ForgotPasswordDto dto, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var normalizedEmail = dto.Email.Trim().ToLowerInvariant();
        var cooldownKey = $"pwd-reset-cooldown:{normalizedEmail}";
        if (memoryCache.TryGetValue(cooldownKey, out _))
        {
            return;
        }

        var users = await UserRepo.FindAsync(u => u.Email == normalizedEmail, ct);
        var user = users.FirstOrDefault();

        // Prevent User Enumeration: الخروج بسلام ودون إفصاح إذا كان البريد غير مسجل
        if (user is null)
        {
            memoryCache.Set(cooldownKey, true, ForgotPasswordCooldown);
            return;
        }

        // Generate a cryptographically secure 6-digit verification code
        var resetCode = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();

        user.PasswordResetToken = resetCode;
        user.PasswordResetTokenExpiresAt = DateTime.UtcNow.AddMinutes(15);
        user.UpdatedAt = DateTime.UtcNow;

        memoryCache.Set(cooldownKey, true, ForgotPasswordCooldown);
        memoryCache.Remove(GetResetAttemptsCacheKey(normalizedEmail));

        UserRepo.Update(user);
        await unitOfWork.CompleteAsync(ct);

        await emailService.SendPasswordResetCodeAsync(user.Email, resetCode, user.FullName, ct);
    }

    public async Task<bool> VerifyResetCodeAsync(VerifyResetCodeDto dto, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var normalizedEmail = dto.Email.Trim().ToLowerInvariant();
        var attemptsCacheKey = GetResetAttemptsCacheKey(normalizedEmail);
        EnsureResetAttemptsNotExceeded(attemptsCacheKey);

        var users = await UserRepo.FindAsync(u => u.Email == normalizedEmail, ct);
        var user = users.FirstOrDefault();

        if (user is null)
        {
            RecordFailedResetAttempt(attemptsCacheKey);
            throw new InvalidOperationException("Invalid or expired password reset code.");
        }

        var normalizedCode = dto.ResetToken;
        if (string.IsNullOrWhiteSpace(user.PasswordResetToken) || user.PasswordResetToken != normalizedCode)
        {
            RecordFailedResetAttempt(attemptsCacheKey);
            throw new InvalidOperationException("Invalid or expired password reset code.");
        }

        if (!user.PasswordResetTokenExpiresAt.HasValue || DateTime.UtcNow > user.PasswordResetTokenExpiresAt.Value)
        {
            RecordFailedResetAttempt(attemptsCacheKey);
            throw new InvalidOperationException("Invalid or expired password reset code.");
        }

        user.PasswordResetToken = null;
        user.PasswordResetTokenExpiresAt = null;
        user.UpdatedAt = DateTime.UtcNow;
        UserRepo.Update(user);
        await unitOfWork.CompleteAsync(ct);

        memoryCache.Remove(attemptsCacheKey);
        return true;
    }
    public async Task ResetPasswordAsync(ResetPasswordDto dto, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dto);
        var normalizedEmail = dto.Email.Trim().ToLowerInvariant();
        var attemptsCacheKey = GetResetAttemptsCacheKey(normalizedEmail);
        EnsureResetAttemptsNotExceeded(attemptsCacheKey);

        var users = await UserRepo.FindAsync(u => u.Email == normalizedEmail, ct);
        var user = users.FirstOrDefault();

        if (user is null)
        {
            RecordFailedResetAttempt(attemptsCacheKey);
            throw new InvalidOperationException("Invalid or expired password reset code.");
        }

        var normalizedCode = dto.ResetToken;
        if (string.IsNullOrWhiteSpace(user.PasswordResetToken) || user.PasswordResetToken != normalizedCode)
        {
            RecordFailedResetAttempt(attemptsCacheKey);
            throw new InvalidOperationException("Invalid or expired password reset code.");
        }

        if (!user.PasswordResetTokenExpiresAt.HasValue || DateTime.UtcNow > user.PasswordResetTokenExpiresAt.Value)
        {
            RecordFailedResetAttempt(attemptsCacheKey);
            throw new InvalidOperationException("Invalid or expired password reset code.");
        }

        memoryCache.Remove(attemptsCacheKey);

        user.PasswordHash = passwordHasher.HashPassword(user, dto.NewPassword);
        user.PasswordResetToken = null;
        user.PasswordResetTokenExpiresAt = null;
        user.IsRefreshTokenRevoked = true;
        user.RefreshToken = null;
        user.RefreshTokenExpiryTime = null;
        var previousTokenVersion = user.TokenVersion;
        user.TokenVersion++;
        user.UpdatedAt = DateTime.UtcNow;
        memoryCache.Remove($"jwt-valid:{user.Id}:{previousTokenVersion}");

        var activeTokens = await RefreshTokenRepo.FindAsync(
            rt => rt.UserId == user.Id && rt.RevokedAt == null,
            ct);
        foreach (var activeToken in activeTokens)
        {
            activeToken.RevokedAt = DateTime.UtcNow;
            activeToken.ReasonRevoked = "Revoked on password reset";
            activeToken.UpdatedAt = DateTime.UtcNow;
            RefreshTokenRepo.Update(activeToken);
        }

        UserRepo.Update(user);
        await unitOfWork.CompleteAsync(ct);
    }

    private static string GetResetAttemptsCacheKey(string normalizedEmail) =>
        $"pwd-reset-attempts:{normalizedEmail}";

    private void EnsureResetAttemptsNotExceeded(string attemptsCacheKey)
    {
        if (memoryCache.TryGetValue<int>(attemptsCacheKey, out var failedAttempts) &&
            failedAttempts >= MaxFailedResetAttempts)
        {
            throw new InvalidOperationException("Invalid or expired password reset code.");
        }
    }

    private void RecordFailedResetAttempt(string attemptsCacheKey)
    {
        var currentAttempts = memoryCache.TryGetValue<int>(attemptsCacheKey, out var existing) ? existing : 0;
        memoryCache.Set(attemptsCacheKey, currentAttempts + 1, ResetLockoutDuration);
    }

    public async Task<AuthResponseDto> RefreshTokenAsync(RefreshTokenRequestDto dto, string? ipAddress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dto);
        ArgumentException.ThrowIfNullOrWhiteSpace(dto.Token);
        ArgumentException.ThrowIfNullOrWhiteSpace(dto.RefreshToken);

        var principal = GetPrincipalFromExpiredToken(dto.Token);
        if (principal is null)
        {
            throw new SecurityTokenException("Invalid access token.");
        }

        var userIdClaim = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value
                       ?? principal.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;

        if (!int.TryParse(userIdClaim, out var userId))
        {
            throw new SecurityTokenException("Invalid token claims.");
        }

        const int maxAttempts = 3;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var committed = false;
            await unitOfWork.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            try
            {
                var refreshToken = await RefreshTokenRepo.FirstOrDefaultAsync(rt => rt.Token == dto.RefreshToken, ct);

                if (refreshToken is null)
                {
                    throw new SecurityTokenException("Invalid refresh token.");
                }

                if (refreshToken.UserId != userId)
                {
                    throw new SecurityTokenException("Refresh token does not belong to user.");
                }

                var jtiClaim = principal.FindFirst(JwtRegisteredClaimNames.Jti)?.Value;
                if (!string.IsNullOrEmpty(refreshToken.JwtId) &&
                    !string.Equals(refreshToken.JwtId, jtiClaim, StringComparison.Ordinal))
                {
                    throw new SecurityTokenException("Access token does not match refresh token.");
                }

                // If the token is already revoked, potential token reuse/theft!
                if (refreshToken.IsRevoked)
                {
                    // Breach detection: Revoke all active tokens for this user
                    var activeUserTokens = await RefreshTokenRepo.FindAsync(rt => rt.UserId == userId && rt.RevokedAt == null, ct);
                    foreach (var token in activeUserTokens)
                    {
                        token.RevokedAt = DateTime.UtcNow;
                        token.RevokedByIp = ipAddress;
                        token.ReasonRevoked = "Revoked due to attempted reuse of ancestor token";
                        token.UpdatedAt = DateTime.UtcNow;
                        RefreshTokenRepo.Update(token);
                    }
                    await unitOfWork.CompleteAsync(ct);
                    await unitOfWork.CommitTransactionAsync(ct);
                    committed = true;

                    throw new SecurityTokenException("Revoked refresh token detected. All active sessions have been invalidated for security.");
                }

                if (refreshToken.IsExpired)
                {
                    throw new SecurityTokenException("Refresh token has expired. Please log in again.");
                }

                var user = await UserRepo.GetByIdAsync(userId, ct);
                if (user is null)
                {
                    throw new SecurityTokenException("User is inactive or no longer exists.");
                }

                if (!user.IsActive)
                {
                    throw new UnauthorizedAccessException("This account has been deactivated.");
                }

                if (user.IsRefreshTokenRevoked)
                {
                    throw new SecurityTokenException("Refresh token has been revoked. Please log in again.");
                }

                // Generate new Access Token + JTI
                var (newAccessToken, newExpires, newJti) = GenerateJwtTokenDetails(user);

                // Refresh Token Rotation (RTR): issue new refresh token
                var newRefreshToken = new RefreshToken
                {
                    UserId = user.Id,
                    JwtId = newJti,
                    Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(64)),
                    ExpiresAt = DateTime.UtcNow.AddDays(_authSettings.RefreshTokenExpirationDays > 0 ? _authSettings.RefreshTokenExpirationDays : 7),
                    CreatedByIp = ipAddress,
                    CreatedAt = DateTime.UtcNow
                };

                // Revoke the old token and link to the replacement
                refreshToken.RevokedAt = DateTime.UtcNow;
                refreshToken.RevokedByIp = ipAddress;
                refreshToken.ReplacedByToken = newRefreshToken.Token;
                refreshToken.ReasonRevoked = "Replaced by new token (RTR)";
                refreshToken.UpdatedAt = DateTime.UtcNow;

                RefreshTokenRepo.Update(refreshToken);
                await RefreshTokenRepo.AddAsync(newRefreshToken, ct);

                // Keep User entity fields in sync
                user.RefreshToken = newRefreshToken.Token;
                user.RefreshTokenExpiryTime = newRefreshToken.ExpiresAt;
                user.IsRefreshTokenRevoked = false;
                user.UpdatedAt = DateTime.UtcNow;
                UserRepo.Update(user);

                await unitOfWork.CompleteAsync(ct);
                await unitOfWork.CommitTransactionAsync(ct);
                committed = true;

                return new AuthResponseDto(
                    Token: newAccessToken,
                    Email: user.Email,
                    Expiration: newExpires,
                    Role: user.Role,
                    UserId: user.Id,
                    FullName: user.FullName,
                    HospitalId: user.HospitalId,
                    RefreshToken: newRefreshToken.Token,
                    RefreshTokenExpiration: newRefreshToken.ExpiresAt
                );
            }
            catch (Exception ex) when ((ex is SqlException or DbUpdateException) && IsTransientSqlFailure(ex) && attempt < maxAttempts)
            {
                if (!committed)
                {
                    await unitOfWork.RollbackTransactionAsync(ct);
                }
            }
            catch
            {
                if (!committed)
                {
                    await unitOfWork.RollbackTransactionAsync(ct);
                }
                throw;
            }
        }

        throw new InvalidOperationException("Unable to complete refresh token rotation after multiple attempts.");
    }

    private static bool IsTransientSqlFailure(Exception ex)
    {
        for (var current = ex; current is not null; current = current.InnerException)
        {
            if (current is SqlException sqlEx && (sqlEx.Number == 1205 || sqlEx.Number == 3960))
            {
                return true;
            }
        }

        return false;
    }

    public async Task RevokeTokenAsync(RevokeTokenRequestDto dto, string? ipAddress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dto);
        ArgumentException.ThrowIfNullOrWhiteSpace(dto.RefreshToken);

        var matchingTokens = await RefreshTokenRepo.FindAsync(rt => rt.Token == dto.RefreshToken, ct);
        var token = matchingTokens.FirstOrDefault();

        if (token is null)
        {
            throw new InvalidOperationException("Refresh token not found.");
        }

        if (!token.IsActive)
        {
            throw new InvalidOperationException("Refresh token is already inactive or revoked.");
        }

        token.RevokedAt = DateTime.UtcNow;
        token.RevokedByIp = ipAddress;
        token.ReasonRevoked = "Explicitly revoked by user";
        token.UpdatedAt = DateTime.UtcNow;

        RefreshTokenRepo.Update(token);

        // Keep User entity fields in sync
        var user = await UserRepo.GetByIdAsync(token.UserId, ct);
        if (user != null)
        {
            var previousTokenVersion = user.TokenVersion;
            user.TokenVersion++;
            if (user.RefreshToken == token.Token)
            {
                user.IsRefreshTokenRevoked = true;
            }
            user.UpdatedAt = DateTime.UtcNow;
            UserRepo.Update(user);
            memoryCache.Remove($"jwt-valid:{user.Id}:{previousTokenVersion}");
        }

        await unitOfWork.CompleteAsync(ct);
    }

    private (string Token, DateTime Expiration, string Jti) GenerateJwtTokenDetails(User user)
    {
        var role = !string.IsNullOrWhiteSpace(user.Role) ? user.Role : AppRoles.Donor;
        var jti = Guid.NewGuid().ToString();

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(ClaimTypes.Name, user.FullName),
            new(ClaimTypes.Role, role),
            new("role", role),
            new("token_version", user.TokenVersion.ToString()),
            new(JwtRegisteredClaimNames.Jti, jti)
        };

        if (user.HospitalId.HasValue)
        {
            claims.Add(new Claim("hospital_id", user.HospitalId.Value.ToString()));
        }

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_authSettings.SecretKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var expires = _authSettings.AccessTokenExpirationMinutes > 0
            ? DateTime.UtcNow.AddMinutes(_authSettings.AccessTokenExpirationMinutes)
            : DateTime.UtcNow.AddDays(_authSettings.ExpiryInDays);

        var token = new JwtSecurityToken(
            issuer: _authSettings.Issuer,
            audience: _authSettings.Audience,
            claims: claims,
            expires: expires,
            signingCredentials: creds
        );

        var tokenString = new JwtSecurityTokenHandler().WriteToken(token);
        return (tokenString, expires, jti);
    }

    private async Task<RefreshToken> CreateAndSaveRefreshTokenAsync(int userId, string jwtId, string? ipAddress, CancellationToken ct)
    {
        var refreshToken = new RefreshToken
        {
            UserId = userId,
            JwtId = jwtId,
            Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(64)),
            ExpiresAt = DateTime.UtcNow.AddDays(_authSettings.RefreshTokenExpirationDays > 0 ? _authSettings.RefreshTokenExpirationDays : 7),
            CreatedByIp = ipAddress,
            CreatedAt = DateTime.UtcNow
        };

        await RefreshTokenRepo.AddAsync(refreshToken, ct);
        await unitOfWork.CompleteAsync(ct);
        return refreshToken;
    }

    private async Task<AuthResponseDto> BuildAuthResponseAsync(User user, string? ipAddress, CancellationToken ct)
    {
        var (tokenString, expires, jti) = GenerateJwtTokenDetails(user);
        var refreshToken = await CreateAndSaveRefreshTokenAsync(user.Id, jti, ipAddress, ct);

        // Keep User entity properties synchronized
        user.RefreshToken = refreshToken.Token;
        user.RefreshTokenExpiryTime = refreshToken.ExpiresAt;
        user.IsRefreshTokenRevoked = false;
        user.UpdatedAt = DateTime.UtcNow;
        UserRepo.Update(user);
        await unitOfWork.CompleteAsync(ct);

        return new AuthResponseDto(
            Token: tokenString,
            Email: user.Email,
            Expiration: expires,
            Role: user.Role,
            UserId: user.Id,
            FullName: user.FullName,
            HospitalId: user.HospitalId,
            RefreshToken: refreshToken.Token,
            RefreshTokenExpiration: refreshToken.ExpiresAt
        );
    }

    private ClaimsPrincipal? GetPrincipalFromExpiredToken(string token)
    {
        var tokenValidationParameters = new TokenValidationParameters
        {
            ValidateAudience = true,
            ValidAudience = _authSettings.Audience,
            ValidateIssuer = true,
            ValidIssuer = _authSettings.Issuer,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_authSettings.SecretKey)),
            ValidateLifetime = false, // Critical: Allow reading claims from expired access token
            ClockSkew = TimeSpan.Zero
        };

        var tokenHandler = new JwtSecurityTokenHandler();
        var principal = tokenHandler.ValidateToken(token, tokenValidationParameters, out var securityToken);

        if (securityToken is not JwtSecurityToken jwtSecurityToken ||
            !jwtSecurityToken.Header.Alg.Equals(SecurityAlgorithms.HmacSha256, StringComparison.InvariantCultureIgnoreCase))
        {
            throw new SecurityTokenException("Invalid token signature or algorithm.");
        }

        return principal;
    }
}
