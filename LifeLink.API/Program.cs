using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Hangfire;
using Hangfire.SqlServer;
using LifeLink.API.Filters;
using LifeLink.API.Middleware;
using LifeLink.BLL.Hubs;
using LifeLink.BLL.Services;
using LifeLink.Core.Common;
using LifeLink.Core.Entities;
using LifeLink.Core.Interfaces;
using LifeLink.DAL.Data;
using LifeLink.DAL.Repositories;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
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

// ───── Exception Handling & ProblemDetails (.NET 10) ─────
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();

// ───── Repository & Unit of Work ─────
builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();
builder.Services.AddScoped(typeof(IGenericRepository<>), typeof(GenericRepository<>));

// ───── Auth Settings & Password Hasher ─────
var authSection = builder.Configuration.GetSection(AuthSettings.SectionName);
builder.Services.Configure<AuthSettings>(authSection);
var authSettings = authSection.Get<AuthSettings>() ?? new AuthSettings();

if (string.IsNullOrWhiteSpace(authSettings.SecretKey))
{
    throw new InvalidOperationException(
        "JWT SecretKey is not configured. Please set 'AuthSettings:SecretKey' via .NET User Secrets " +
        "(e.g., dotnet user-secrets set \"AuthSettings:SecretKey\" \"<key>\" --project LifeLink.API) " +
        "or the 'AuthSettings__SecretKey' environment variable.");
}

if (Encoding.UTF8.GetByteCount(authSettings.SecretKey) < 32)
{
    throw new InvalidOperationException(
        $"JWT SecretKey is too short ({Encoding.UTF8.GetByteCount(authSettings.SecretKey)} bytes). " +
        "It must be at least 256 bits (32 bytes) for HMAC-SHA256 signing.");
}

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

    // Support token authentication over WebSockets for SignalR NotificationHub
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            var accessToken = context.Request.Query["access_token"];
            var path        = context.HttpContext.Request.Path;
            if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs"))
            {
                context.Token = accessToken;
            }
            return Task.CompletedTask;
        }
    };
});

builder.Services.AddAuthorization();

// ───── Rate Limiting ─────
// Fixed-window limiter for authentication endpoints: 10 requests per minute per client IP.
builder.Services.AddRateLimiter(limiterOptions =>
{
    limiterOptions.AddFixedWindowLimiter("auth-limiter", windowOptions =>
    {
        windowOptions.Window            = TimeSpan.FromMinutes(1);
        windowOptions.PermitLimit       = 10;
        windowOptions.QueueLimit        = 0;
        windowOptions.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
    });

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
builder.Services.AddScoped<IBloodStockService, BloodStockService>();
builder.Services.AddScoped<IDonationRequestService, DonationRequestService>();
builder.Services.AddScoped<IBloodExchangeService, BloodExchangeService>();
builder.Services.AddScoped<IDashboardService, DashboardService>();
builder.Services.AddScoped<IAdminService, AdminService>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<IBackgroundJobService, BackgroundJobService>();
builder.Services.AddScoped<IEligibilityService, EligibilityService>();
builder.Services.AddScoped<IAiAgentService, AiAgentService>();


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

builder.Services.AddControllers();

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

// ───── Global Exception Handler (.NET 10 IExceptionHandler) ─────
// Must be registered early so it wraps the entire request pipeline.
app.UseExceptionHandler();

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
}

if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

// ───── Enable CORS ─────
app.UseCors("StrictCors");

// ───── Rate Limiting ─────
app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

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
