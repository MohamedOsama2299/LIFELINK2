using System.IdentityModel.Tokens.Jwt;
using System.Text;
using Hangfire.Dashboard;
using LifeLink.API.Extensions;
using LifeLink.Core.Common;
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
            return user.IsInRole(AppRoles.Admin) || user.IsAdmin();
        }

        // Support token passed via query string or Authorization header when not already authenticated
        var token = httpContext.Request.Query["access_token"].ToString();
        if (string.IsNullOrWhiteSpace(token))
        {
            string? authHeader = httpContext.Request.Headers.Authorization;
            if (!string.IsNullOrWhiteSpace(authHeader) &&
                authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                token = authHeader["Bearer ".Length..].Trim();
            }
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
            return principal.IsInRole(AppRoles.Admin) || principal.IsAdmin();
        }
        catch
        {
            return false;
        }
    }
}

