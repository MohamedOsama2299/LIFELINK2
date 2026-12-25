using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Hangfire.Dashboard;
using LifeLink.API.Extensions;
using LifeLink.Core.Common;
using LifeLink.Core.Entities;
using LifeLink.Core.Interfaces;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace LifeLink.API.Filters;

/// <summary>
/// Hangfire dashboard authorization filter that restricts access to authenticated users with the Admin role.
/// </summary>
public class HangfireAdminAuthorizationFilter : IDashboardAuthorizationFilter
{
    public bool Authorize(DashboardContext context)
    {
        var httpContext = context.GetHttpContext();
        if (httpContext is null)
        {
            return false;
        }

        var user = httpContext.User;
        if (user?.Identity is not null && user.Identity.IsAuthenticated)
        {
            return (user.IsInRole(AppRoles.Admin) || user.IsAdmin()) &&
                   IsAccountActiveAndCurrentVersion(httpContext, user);
        }

        // Support token passed via Authorization header when not already authenticated
        string? token = null;
        string? authHeader = httpContext.Request.Headers.Authorization;
        if (!string.IsNullOrWhiteSpace(authHeader) &&
            authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            token = authHeader["Bearer ".Length..].Trim();
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        try
        {
            var authSettings = httpContext.RequestServices
                .GetService<IOptions<AuthSettings>>()?.Value;

            if (authSettings is null || string.IsNullOrWhiteSpace(authSettings.SecretKey))
            {
                return false;
            }

            var tokenHandler = new JwtSecurityTokenHandler();
            var validationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey         = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(authSettings.SecretKey)),
                ValidateIssuer           = true,
                ValidIssuer              = authSettings.Issuer,
                ValidateAudience         = true,
                ValidAudience            = authSettings.Audience,
                ValidateLifetime         = true,
                ClockSkew                = TimeSpan.Zero
            };

            var principal = tokenHandler.ValidateToken(token, validationParameters, out _);
            return (principal.IsInRole(AppRoles.Admin) || principal.IsAdmin()) &&
                   IsAccountActiveAndCurrentVersion(httpContext, principal);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsAccountActiveAndCurrentVersion(HttpContext httpContext, ClaimsPrincipal principal)
    {
        var userIdClaim = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value
                          ?? principal.FindFirst("sub")?.Value;
        var tokenVersionClaim = principal.FindFirst("token_version")?.Value;

        if (!int.TryParse(userIdClaim, out var userId) ||
            !int.TryParse(tokenVersionClaim, out var tokenVersion))
        {
            return false;
        }

        var unitOfWork = httpContext.RequestServices.GetService<IUnitOfWork>();
        if (unitOfWork is null)
        {
            return false;
        }

        var dbUser = unitOfWork.Repository<User>()
            .GetByIdAsync(userId, httpContext.RequestAborted)
            .GetAwaiter()
            .GetResult();

        return dbUser is not null && dbUser.IsActive && dbUser.TokenVersion == tokenVersion;
    }
}
