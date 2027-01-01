using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Hangfire;
using Hangfire.SqlServer;
using LifeLink.API.Extensions;
using LifeLink.API.Filters;
using LifeLink.API.Middleware;
using LifeLink.API.Services;
using LifeLink.BLL.Hubs;
using LifeLink.BLL.Services;
using LifeLink.Core.Common;
using LifeLink.Core.Entities;
using LifeLink.Core.Enums;
using LifeLink.Core.Interfaces;
using LifeLink.DAL.Data;
using LifeLink.DAL.Repositories;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Scalar.AspNetCore;
var builder = WebApplication.CreateBuilder(args);
// ───── Database Context ─────
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(connectionString));
// ───── CORS Configuration ─────
// Allowed origins are read from configuration (Cors:AllowedOrigins).
// Populate via environment variables (e.g., Cors__AllowedOrigins__0) or an appsettings.Production.json file.
var allowedOrigins = builder.Configuration
    .GetSection("Cors:AllowedOrigins")
    .Get<string[]>() ?? [];
// In Production we enforce a strict whitelist – the list must not be empty.
if (!builder.Environment.IsDevelopment() && allowedOrigins.Length == 0)
{
    throw new InvalidOperationException(
        "CORS configuration missing. In production you must provide at least one allowed origin via configuration or environment variables.");
}
builder.Services.AddCors(options =>
{
    options.AddPolicy("StrictCors", policy =>
    {
        if (allowedOrigins.Length > 0)
        {
            policy.WithOrigins(allowedOrigins)
                  .AllowAnyHeader()
                  .AllowAnyMethod()
                  .AllowCredentials();   // Required for SignalR
        }
        else
        {
            // Fallback: Dev-only open policy — never reached in prod if origins are configured
            policy.AllowAnyHeader()
                  .AllowAnyMethod()
                  .SetIsOriginAllowed(_ => builder.Environment.IsDevelopment())
                  .AllowCredentials();
        }
    });
});

// ───── Reverse Proxy / Load Balancer Headers ─────
// Rate limiter partitions use RemoteIpAddress; only trust explicitly configured proxies/networks
// (loopback is trusted by default in ASP.NET Core for local development/testing).
var configuredKnownProxies = builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [];
var configuredKnownNetworks = builder.Configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [];

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    foreach (var proxyIp in configuredKnownProxies)
    {
        if (System.Net.IPAddress.TryParse(proxyIp, out var ip))
        {
            options.KnownProxies.Add(ip);
        }
    }
    foreach (var cidr in configuredKnownNetworks)
    {
        if (System.Net.IPNetwork.TryParse(cidr, out var network))
        {
            options.KnownIPNetworks.Add(network);
        }
    }
});

// ───── Exception Handling & ProblemDetails (.NET 10) ─────
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();

// ───── Repository & Unit of Work ─────
builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();
builder.Services.AddScoped(typeof(IGenericRepository<>), typeof(GenericRepository<>));

// ───── Auth Settings & Password Hasher ─────
builder.Services.AddMemoryCache();
var authSection = builder.Configuration.GetSection(AuthSettings.SectionName);
var authSettings = authSection.Get<AuthSettings>() ?? new AuthSettings();
var generatedEphemeralDevKey = false;

if (string.IsNullOrWhiteSpace(authSettings.SecretKey))
{
    if (builder.Environment.IsDevelopment())
    {
        authSettings.SecretKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        generatedEphemeralDevKey = true;
    }
    else
    {
        throw new InvalidOperationException(
            "JWT SecretKey is not configured. Please set 'AuthSettings:SecretKey' via .NET User Secrets or the 'AuthSettings__SecretKey' environment variable.");
    }
}
else if (!builder.Environment.IsDevelopment() && authSettings.SecretKey.Length < 32)
{
    throw new InvalidOperationException(
        $"JWT SecretKey ('AuthSettings:SecretKey') is too short ({authSettings.SecretKey.Length} characters). " +
        "It must be at least 32 characters long.");
}

builder.Services.Configure<AuthSettings>(options =>
{
    authSection.Bind(options);
    options.SecretKey = authSettings.SecretKey;
});

builder.Services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddScoped<IAuthService, AuthService>();

// ───── JWT Authentication & Authorization ─────
builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme    = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    // Only skip HTTPS enforcement in Development; always require it in Production.
    options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
    options.SaveToken = true;
    options.TokenValidationParameters = new TokenValidationParameters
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

    options.Events = new JwtBearerEvents
    {
        // Support token authentication over WebSockets for SignalR NotificationHub
        OnMessageReceived = context =>
        {
            var accessToken = context.Request.Query["access_token"];
            var path        = context.HttpContext.Request.Path;
            if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs"))
            {
                context.Token = accessToken;
            }
            return Task.CompletedTask;
        },

        // Reject tokens for deactivated accounts and tokens issued before a revocation/role change.
        OnTokenValidated = async context =>
        {
            var principal = context.Principal;
            var userIdClaim = principal?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                              ?? principal?.FindFirst("sub")?.Value;
            var tokenVersionClaim = principal?.FindFirst("token_version")?.Value;

            if (principal is null ||
                !int.TryParse(userIdClaim, out var userId) ||
                !int.TryParse(tokenVersionClaim, out var tokenVersion))
            {
                context.Fail("Token is missing required identity claims.");
                return;
            }

            var cache = context.HttpContext.RequestServices.GetRequiredService<IMemoryCache>();
            var cacheKey = $"jwt-valid:{userId}:{tokenVersion}";
            if (cache.TryGetValue(cacheKey, out bool isValid) && isValid)
            {
                return;
            }

            var unitOfWork = context.HttpContext.RequestServices.GetRequiredService<IUnitOfWork>();
            var user = await unitOfWork.Repository<User>()
                .GetByIdAsync(userId, context.HttpContext.RequestAborted);

            if (user is null || !user.IsActive || user.TokenVersion != tokenVersion)
            {
                context.Fail("Token is no longer valid for this account.");
                return;
            }

            cache.Set(cacheKey, true, TimeSpan.FromMinutes(5));
        }
    };
});

builder.Services.AddAuthorization();

// ───── Rate Limiting ─────
// Fixed-window limiter per client IP for authentication endpoints: 10 requests per minute.
builder.Services.AddRateLimiter(limiterOptions =>
{
    limiterOptions.AddPolicy("auth-limiter", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                Window = TimeSpan.FromMinutes(1),
                PermitLimit = 10,
                QueueLimit = 0
            }));

    limiterOptions.AddPolicy("ai-chat-limiter", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.User.GetUserId()?.ToString()
                          ?? httpContext.Connection.RemoteIpAddress?.ToString()
                          ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                Window = TimeSpan.FromMinutes(1),
                PermitLimit = 20,
                QueueLimit = 0
            }));

    // Prevent a single requester from flooding the donation-request broadcast pipeline.
    // Placed after UseAuthentication(), so authenticated users are partitioned by user ID.
    limiterOptions.AddPolicy("request-create-limiter", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: $"request-create:{httpContext.User.GetUserId()?.ToString() ?? httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                Window = TimeSpan.FromMinutes(1),
                PermitLimit = 5,
                QueueLimit = 0
            }));

    // Return 429 with a JSON body instead of the default plain-text response
    limiterOptions.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.StatusCode  = StatusCodes.Status429TooManyRequests;
        context.HttpContext.Response.ContentType = "application/json";
        await context.HttpContext.Response.WriteAsync(
            "{\"message\":\"Too many requests. Please try again later.\"}",
            cancellationToken);
    };
});

// ───── Real-Time Notifications (SignalR) ─────
builder.Services.AddSignalR();

// ───── Background Jobs (Hangfire) ─────
builder.Services.AddHangfire(configuration => configuration
    .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
    .UseSimpleAssemblyNameTypeSerializer()
    .UseRecommendedSerializerSettings()
    .UseSqlServerStorage(connectionString, new SqlServerStorageOptions
    {
        CommandBatchMaxTimeout      = TimeSpan.FromMinutes(5),
        SlidingInvisibilityTimeout  = TimeSpan.FromMinutes(5),
        QueuePollInterval           = TimeSpan.Zero,
        UseRecommendedIsolationLevel = true,
        DisableGlobalLocks          = true
    }));

builder.Services.AddHangfireServer();

// ───── Application Services ─────
builder.Services.AddScoped<ILocationService, LocationService>();
builder.Services.AddScoped<IBloodInventoryService, BloodInventoryService>();
builder.Services.AddScoped<IDonationRequestService, DonationRequestService>();
builder.Services.AddScoped<IBloodExchangeService, BloodExchangeService>();
builder.Services.AddScoped<IDashboardService, DashboardService>();
builder.Services.AddScoped<IAdminService, AdminService>();
builder.Services.AddScoped<IAdminPortalService, AdminPortalService>();
builder.Services.AddScoped<ISosService, SosService>();
builder.Services.AddScoped<ICampaignService, CampaignService>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<IBackgroundJobService, BackgroundJobService>();
builder.Services.AddScoped<IEligibilityService, EligibilityService>();
builder.Services.AddScoped<IAiAgentService, AiAgentService>();
builder.Services.AddHttpClient<IChatCompletionService, OpenAiChatCompletionService>();
builder.Services.AddHttpClient<IGeocodingService, NominatimGeocodingService>();
builder.Services.AddScoped<IAiChatService, AiChatService>();

// ───── AI Chat Settings ─────
builder.Services.Configure<AiSettings>(options =>
{
    builder.Configuration.GetSection(AiSettings.SectionName).Bind(options);

    var envKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY")
              ?? builder.Configuration["OPENAI_API_KEY"]
              ?? builder.Configuration["AiSettings:ApiKey"];

    if (!string.IsNullOrWhiteSpace(envKey))
    {
        options.ApiKey = envKey;
    }
});


// ───── Email & Notification Services ─────
builder.Services.Configure<EmailSettings>(options =>
{
    builder.Configuration.GetSection(EmailSettings.SectionName).Bind(options);

    // Retrieve securely from Environment Variables or IConfiguration / User Secrets
    var envAppPassword = Environment.GetEnvironmentVariable("SMTP_APP_PASSWORD")
                      ?? Environment.GetEnvironmentVariable("SMTP_PASSWORD")
                      ?? builder.Configuration["SMTP_APP_PASSWORD"]
                      ?? builder.Configuration["SMTP_PASSWORD"]
                      ?? builder.Configuration["EmailSettings:AppPassword"];

    if (!string.IsNullOrWhiteSpace(envAppPassword))
    {
        options.AppPassword = envAppPassword;
    }

    var envSenderEmail = Environment.GetEnvironmentVariable("SMTP_SENDER_EMAIL")
                      ?? builder.Configuration["SMTP_SENDER_EMAIL"]
                      ?? builder.Configuration["EmailSettings:SenderEmail"];

    if (!string.IsNullOrWhiteSpace(envSenderEmail))
    {
        options.SenderEmail = envSenderEmail;
    }
});
builder.Services.AddScoped<IEmailService, EmailService>();
builder.Services.AddScoped<IBackgroundEmailDispatcher, HangfireEmailDispatcher>();

builder.Services.AddControllers()
    .AddJsonOptions(options =>
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// ───── Swagger Configuration ─────
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "LifeLink API", Version = "v1" });

    // Define JWT Bearer Scheme
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name        = "Authorization",
        Type        = SecuritySchemeType.Http,
        Scheme      = "bearer",
        BearerFormat = "JWT",
        In          = ParameterLocation.Header,
        Description = "Enter your JWT token directly (without typing 'Bearer ')."
    });

    // Require JWT Bearer across protected endpoints
    c.AddSecurityRequirement(_ => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer")] = []
    });
});

var app = builder.Build();

if (generatedEphemeralDevKey)
{
    app.Logger.LogWarning(
        "AuthSettings:SecretKey is not configured. Generated an ephemeral 64-byte signing key for Development; tokens will reset on restart.");
}

// ───── Global Exception Handler (.NET 10 IExceptionHandler) ─────
// Must be registered early so it wraps the entire request pipeline.
app.UseExceptionHandler();

// Trust reverse-proxy headers before rate limiting reads RemoteIpAddress.
app.UseForwardedHeaders();

if (app.Environment.IsDevelopment())
{
    // Swagger UI
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "LifeLink API v1");
        c.RoutePrefix = "swagger";
    });

    // Scalar UI with explicit openapi route pattern
    app.MapScalarApiReference(options =>
    {
        options.WithTitle("LifeLink API Reference")
               .WithOpenApiRoutePattern("/swagger/v1/swagger.json")
               .WithTheme(ScalarTheme.Purple);
    });

    // Seed default Admin user in Development if none exists
    using var seedScope = app.Services.CreateScope();
    var seedUnitOfWork = seedScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
    var seedPasswordHasher = seedScope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>();
    var existingAdmin = await seedUnitOfWork.Repository<User>()
        .FirstOrDefaultAsync(u => u.Role == AppRoles.Admin);

    if (existingAdmin is null)
    {
        var adminFullName = app.Configuration["SeedAdmin:FullName"] ?? "System Admin";
        var adminEmail = app.Configuration["SeedAdmin:Email"] ?? "admin@lifelink.local";
        var adminPassword = app.Configuration["SeedAdmin:Password"] ?? "Admin@12345";

        var adminUser = new User
        {
            FullName = adminFullName,
            Email = adminEmail.Trim().ToLowerInvariant(),
            BloodType = "O+",
            Gender = Gender.Male,
            NationalId = "30001011234567",
            DateOfBirth = new DateTime(1990, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            IsActive = true,
            Role = AppRoles.Admin,
            HospitalId = null
        };
        adminUser.PasswordHash = seedPasswordHasher.HashPassword(adminUser, adminPassword);

        await seedUnitOfWork.Repository<User>().AddAsync(adminUser);
        await seedUnitOfWork.CompleteAsync();
        app.Logger.LogInformation("Seeded development admin user: {Email}", adminUser.Email);
    }
}

if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

// ───── Enable CORS ─────
app.UseCors("StrictCors");

app.UseAuthentication();
app.UseAuthorization();

// ───── Rate Limiting ─────
// Runs after authentication so user-scoped policies see ClaimsPrincipal.User.
app.UseRateLimiter();

// ───── Hangfire Dashboard ─────
// Access is restricted to authenticated Admin users only via HangfireAdminAuthorizationFilter.
app.UseHangfireDashboard("/hangfire", new DashboardOptions
{
    DashboardTitle  = "LifeLink Background Jobs",
    Authorization   = [new HangfireAdminAuthorizationFilter()]
});

// Register Recurring Background Jobs
using (var scope = app.Services.CreateScope())
{
    var recurringJobManager = scope.ServiceProvider.GetRequiredService<IRecurringJobManager>();

    // 1. Expired Requests Job: Runs hourly to expire requests past their deadline
    recurringJobManager.AddOrUpdate<IBackgroundJobService>(
        "expired-requests-hourly",
        job => job.CheckAndExpireRequestsAsync(CancellationToken.None),
        Cron.Hourly);

    // 2. Eligibility Reminder Job: Runs daily to notify donors who reached 90 days since their last donation
    recurringJobManager.AddOrUpdate<IBackgroundJobService>(
        "donor-eligibility-reminder-daily",
        job => job.SendDonorEligibilityRemindersAsync(CancellationToken.None),
        Cron.Daily);

    // 3. Pending Donation Verification Reminder Job: Runs every 6 hours
    recurringJobManager.AddOrUpdate<IBackgroundJobService>(
        "pending-donation-verification-6h",
        job => job.NotifyPendingDonationVerificationsAsync(CancellationToken.None),
        "0 */6 * * *");

    // 4. Blood Batch Expiry Job: Runs daily to mark expired batches and recalculate inventory
    recurringJobManager.AddOrUpdate<IBackgroundJobService>(
        "blood-batch-expiry-daily",
        job => job.ExpireBloodBatchesAsync(CancellationToken.None),
        Cron.Daily);
}

// ───── SignalR Hub Mapping ─────
app.MapHub<NotificationHub>("/hubs/notifications");
app.MapHub<LocationHub>("/hubs/location");

app.MapControllers();

app.Run();

/// <summary>
/// Exposes the generated top-level-statement entry point so integration tests can
/// boot the real application through <c>WebApplicationFactory&lt;Program&gt;</c>.
/// </summary>
public partial class Program { }
