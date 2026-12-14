using Jellystat_API_Core;
using Jellystat_API_Core.Attributes;
using Jellystat_API_Core.Converters;
using Jellystat_API_Core.Data;
using Jellystat_API_Core.Enums;
using Jellystat_API_Core.Extensions;
using Jellystat_API_Core.Helpers;
using Jellystat_API_Core.Services.API;
using Jellystat_API_Core.Services.Reports;
using Jellystat_API_Core.Services.Reports.Datasets;
using Jellystat_API_Core.Services.Reports.Delivery;
using Jellystat_API_Core.Services.Reports.Query;
using Jellystat_API_Core.Services.Reports.Rendering;
using Jellystat_API_Core.Services.TaskLogging;
using Jellystat_API_Core.Services.Tasks;
using Jellystat_API_Core.Services.Updates;
using Jellystat_API_Core.Services.Webhooks;
using Jellystat_API_Core.Services.WebSocket;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.IdentityModel.Tokens;
using NextjsStaticHosting.AspNetCore;
using Scalar.AspNetCore;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;

// A Windows service starts in C:\Windows\System32, so anchor the content root to the install folder
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = WindowsServiceHelpers.IsWindowsService() ? AppContext.BaseDirectory : default
});
builder.Host.UseWindowsService(options => options.ServiceName = "Jellystat");

// Native installs keep their settings (DB_HOST, JWT_KEY, ...) in jellystat.json next to the app.
// Environment variables and command line args are added again after it so they still take precedence, as in Docker.
builder.Configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "jellystat.json"), optional: true, reloadOnChange: false);
builder.Configuration.AddEnvironmentVariables();
builder.Configuration.AddCommandLine(args);

// Add services to the container.
// Build connection string from environment variables with defaults
string? dbHost = builder.Configuration["DB_HOST"];
string dbPort = builder.Configuration["DB_PORT"] ?? "5432";
string dbName = builder.Configuration["DB_NAME"] ?? "jellystat";
string? dbUsername = builder.Configuration["DB_USERNAME"];
string? dbPassword = builder.Configuration["DB_PASSWORD"];
double CompletionThreshold = builder.Configuration.GetValue<double?>("COMPLETION_THRESHOLD_PERCENTAGE") ?? Global.CompletionThreshold;
int NewWatchThresholdHours = builder.Configuration.GetValue<int?>("NEW_WATCH_EVENT_THRESHOLD_HOURS") ?? Global.NewWatchThresholdHours;
int MinimumDurationThreshold = builder.Configuration.GetValue<int?>("MINIMUM_SECONDS_TO_INCLUDE_PLAYBACK") ?? Global.MinimumDurationThreshold;
string UiURI = builder.Configuration["UI_URI"] ?? "";
bool AllowUnauthenticatedPasswordReset = builder.Configuration.GetValue<bool?>("ALLOW_UNAUTHENTICATED_PASSWORD_RESET") ?? Global.AllowUnauthenticatedPasswordReset;
// Same variable names as Jellystat v1 so existing deployments keep working
string? geoLiteAccountId = builder.Configuration["JS_GEOLITE_ACCOUNT_ID"];
string? geoLiteLicenseKey = builder.Configuration["JS_GEOLITE_LICENSE_KEY"];
bool RejectSelfSignedCertificates = builder.Configuration.GetValue<bool?>("REJECT_SELF_SIGNED_CERTIFICATES") ?? Global.RejectSelfSignedCertificates;


var jwtKey = builder.Configuration["JWT_KEY"];

if (string.IsNullOrWhiteSpace(jwtKey))
{
    // No fixed fallback: a key published in source code would let anyone sign their own admin tokens.
    // A fresh random key is used instead, so existing sessions end (everyone signs in again) on every restart.
    jwtKey = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(64));
    Console.WriteLine("WARNING: JWT_KEY is not set. Using a random signing key for this run; users will need to sign in again after every restart. Set JWT_KEY (32+ characters) to keep sessions across restarts.");
}
else if (jwtKey.Length < 32)
{
    throw new InvalidOperationException("JWT key must be at least 32 characters (256 bits) for HS256.");
}

if ((dbHost == null || dbUsername == null || dbPassword == null))
{
    throw new InvalidOperationException("Database configuration is incomplete. Please set DB_HOST, DB_USERNAME, and DB_PASSWORD environment variables (or in jellystat.json next to the app on native installs).");
}

Global.CompletionThreshold = CompletionThreshold;
Global.NewWatchThresholdHours = NewWatchThresholdHours;
Global.MinimumDurationThreshold = MinimumDurationThreshold;

Global.JwtKey = jwtKey;

Global.AllowUnauthenticatedPasswordReset = AllowUnauthenticatedPasswordReset;
if (AllowUnauthenticatedPasswordReset)
{
    // Recovery mode for a locked-out admin. While on, anyone who can reach the API and knows a local user's id
    // can change that user's username and password, so make sure it doesn't get left on by accident.
    Console.WriteLine("WARNING: ALLOW_UNAUTHENTICATED_PASSWORD_RESET is enabled. Anyone who can reach Jellystat can reset local user passwords. Turn it off and restart as soon as you have recovered access.");
}

Global.RejectSelfSignedCertificates = RejectSelfSignedCertificates;
if (!RejectSelfSignedCertificates)
{
    Console.WriteLine("WARNING: REJECT_SELF_SIGNED_CERTIFICATES is false. Certificate errors from the media server are ignored.");
}

Global.GeoLiteAccountId = geoLiteAccountId;
Global.GeoLiteLicenseKey = geoLiteLicenseKey;


var connectionString = $"Host={dbHost};Port={dbPort};Database={dbName};Username={dbUsername};Password={dbPassword}";

// Configure Npgsql to use System.Text.Json with dynamic JSON support
var jsonOptions = new JsonSerializerOptions
{
    Converters = { new PostgresDateTimeConverter() }
};

var dataSourceBuilder = new Npgsql.NpgsqlDataSourceBuilder(connectionString);
dataSourceBuilder.ConfigureJsonOptions(jsonOptions);
dataSourceBuilder.EnableDynamicJson();
var dataSource = dataSourceBuilder.Build();

builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseNpgsql(dataSource, npgsqlOptions =>
    {
        npgsqlOptions.CommandTimeout(120); // Set command timeout to 120 seconds
    })); // Scoped by default - each scope gets its own instance


// Register repositories

builder.Services.AddMemoryCache();
builder.Services.AddOutputCache(options => options.AddPolicy(UserScopedCachePolicy.Name, new UserScopedCachePolicy()));
builder.Services.AddSingleton<ITaskLogging, TaskLogging>();
builder.Services.AddSingleton<ITaskSchedulerService, TaskSchedulerService>();
builder.Services.AddHostedService<TaskSchedulerHostedService>();
builder.Services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
builder.Services.AddSingleton<IAPIInstanceManager, APIInstanceManager>();
builder.Services.AddSingleton<IWebSocketClientService, WebSocketClientService>();
builder.Services.AddSingleton<IWebSocketServerService, WebSocketServerService>();

// Custom reports: datasets, EF Core queries, server-side rendering, webhook delivery
if (builder.Configuration.GetValue<int?>("REPORTS_MAX_ROWS") is int maxReportRows && maxReportRows > 0)
{
    ReportQueryExecutor.MaxLimit = maxReportRows;
}
builder.Services.AddSingleton<IReportDatasetRegistry, ReportDatasetRegistry>();
builder.Services.AddScoped<IReportQueryExecutor, ReportQueryExecutor>();
builder.Services.AddScoped<IReportService, ReportService>();
builder.Services.AddSingleton<IReportFontRegistry, ReportFontRegistry>();
builder.Services.AddSingleton<IReportTextMeasurer, SkiaTextMeasurer>();
builder.Services.AddSingleton<SvgReportRenderer>();
builder.Services.AddSingleton<IReportImageResolver, ReportImageResolver>();
builder.Services.AddSingleton<IReportExporter, ReportExporter>();
builder.Services.AddSingleton<IReportWebhookSender, ReportWebhookSender>();
builder.Services.AddScoped<IReportScheduleRunner, ReportScheduleRunner>();
builder.Services.AddHostedService<ReportScheduleHostedService>();
builder.Services.AddHttpClient(ReportWebhookSender.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(60));

// Event webhooks: tasks publish playback and new-media events, a background queue delivers them
builder.Services.AddSingleton<IWebhookSender, WebhookSender>();
builder.Services.AddSingleton<WebhookDispatcher>();
builder.Services.AddSingleton<IWebhookPublisher>(sp => sp.GetRequiredService<WebhookDispatcher>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<WebhookDispatcher>());
builder.Services.AddHttpClient(WebhookSender.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(15));

// Update checks: a background timer polls GitHub and caches the result, so /Api/Version never hits GitHub per request
builder.Services.AddSingleton<UpdateCheckService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<UpdateCheckService>());


builder.Services.AddSingleton<IAuthorizationPolicyProvider, DefaultAccessTokenPolicyProvider>();

builder.Services.AddControllers();
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer<OpenApiSecurityTransformer>();
    options.AddOperationTransformer<OpenApiSecurityTransformer>();
});

builder.Services.AddAuthorization(options =>
{
    foreach (var permission in Enum.GetValues(typeof(PermissionTypes)).Cast<PermissionTypes>())
    {
        var permissionKey = permission.ToString();
        options.AddPolicy($"Permission:{permissionKey}", policy =>
            policy.Requirements.Add(new PermissionRequirement(permissionKey)));
    }
    options.AddPolicy("AccessTokenOnly", policy =>
    policy.RequireAssertion(context =>
        context.User.HasClaim(c => c.Type == "type" && c.Value == "access")));
    // Admins and API keys, including read-only ones, but not remote (Jellyfin/Emby) logins
    options.AddPolicy("NoRemoteLogins", policy =>
    policy.RequireAssertion(context =>
        context.User.IsAccessToken() && context.User.GetScopedUserId() == null));
    options.AddPolicy("RefreshTokenOnly", policy =>
    policy.RequireAssertion(context =>
        context.User.HasClaim(c => c.Type == "type" && c.Value == "refresh")));

});

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = ApiKeyDefaults.PolicyScheme;
    options.DefaultChallengeScheme = ApiKeyDefaults.PolicyScheme;
})
// Requests carrying an x-api-token header are authenticated as API keys, everything else as JWT
.AddPolicyScheme(ApiKeyDefaults.PolicyScheme, "JWT or API key", options =>
{
    options.ForwardDefaultSelector = context =>
        context.Request.Headers.ContainsKey(ApiKeyDefaults.HeaderName)
            ? ApiKeyDefaults.Scheme
            : JwtBearerDefaults.AuthenticationScheme;
})
.AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyDefaults.Scheme, null)
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = false,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = Global.JwtIssuer,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey))
    };

    // Allow token from query string for WebSocket connections
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            var token = context.Request.Query["token"];
            var path = context.HttpContext.Request.Path;

            // If the request is for our WebSocket endpoint and has a token in query string
            if (!string.IsNullOrEmpty(token) && path.StartsWithSegments("/WebSocket"))
            {
                context.Token = token;
            }

            return Task.CompletedTask;
        }
    };
});

// Login attempts are limited per client IP. This is a rate limit, not an account lockout, so an attacker
// can't lock the real admin out by guessing wrong on purpose. Applied with [EnableRateLimiting("login")].
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("login", httpContext =>
        RateLimitPartition.GetSlidingWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(5),
                SegmentsPerWindow = 5,
                QueueLimit = 0
            }));
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("DefaultCors", policy =>
    {
        if (builder.Environment.IsDevelopment() || string.IsNullOrEmpty(UiURI))
        {
            policy.AllowAnyOrigin()
                  .AllowAnyHeader()
                  .AllowAnyMethod();
        }
        else
        {
            policy.WithOrigins(UiURI)
                  .AllowAnyHeader()
                  .AllowAnyMethod();
        }

        // Browsers hide response headers outside the CORS safelist; /UserData sends versions as ETags
        policy.WithExposedHeaders("ETag");
    });
});


//nextjs static routing


builder.Services.Configure<NextjsStaticHostingOptions>(options =>
{
    options.RootPath = "wwwroot";
});
builder.Services.AddNextjsStaticHosting();
//

var app = builder.Build();

Global.WebUIDirectory = builder.Environment.IsDevelopment()
    ? Path.Combine(builder.Environment.ContentRootPath, "wwwroot")
    : Path.Combine(AppContext.BaseDirectory, "wwwroot");

// Initialize Global static references
using (var scope = app.Services.CreateScope())
{
    Global.WebSocketClientService = scope.ServiceProvider.GetRequiredService<IWebSocketClientService>();
    Global.APIInstanceManager = scope.ServiceProvider.GetRequiredService<IAPIInstanceManager>();
    Global.WebSocketServerService = scope.ServiceProvider.GetRequiredService<IWebSocketServerService>();

}


// Apply migrations automatically
using (var scope = app.Services.CreateScope())
{
    var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    var apiManager = scope.ServiceProvider.GetRequiredService<IAPIInstanceManager>();
    var taskSchedulerService = scope.ServiceProvider.GetRequiredService<ITaskSchedulerService>();

    try
    {
        logger.LogInformation("Applying database migrations...");
        await context.Database.MigrateAsync();
        logger.LogInformation("Database migrations applied successfully.");
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Failed to apply database migrations. Please ensure the database server is accessible.");
        throw;
    }

    logger.LogInformation("Fetching Configured Servers");
    List<Jellystat_API_Core.Models.Jellystat.Server> serverConfigs = (await context.Servers.ToListAsync()).Select(s => new Jellystat_API_Core.Models.Jellystat.Server() { Id = s.Id, Name = s.Name, URL = s.URL, ExternalURL = s.ExternalURL, APIKey = s.APIKey, Type = s.Type, TaskSettings = s.TaskSettings, AllowRemoteAuth = s.AllowRemoteAuth }).ToList();
    foreach (Jellystat_API_Core.Models.Jellystat.Server config in serverConfigs)
    {
        logger.LogInformation($"Fetched: {config.Id}");
        await apiManager.RegisterInstanceAsync(config);
    }

    await taskSchedulerService.RegisterGlobalTasks();


    var enumValues = Enum.GetNames(typeof(PermissionTypes));
    var existingKeys = await context.Permissions.Select(p => p.PermissionKey).ToHashSetAsync();

    bool hasChanges = false;
    foreach (var key in enumValues)
    {
        if (!existingKeys.Contains(key))
        {
            hasChanges = true;
            context.Permissions.Add(new Jellystat_API_Core.Data.Schema.Permissions
            {
                PermissionKey = key,
                Description = key!.ToDisplayString(),
                Active = true
            });
        }
    }
    if (hasChanges)
    {
        await context.SaveChangesAsync();
    }


    await ConfigurationHelper.CheckIsConfiguredAsync(context);
    //await UpdateHelper.GetLatestUITag();

}

app.MapOpenApi();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/openapi/v1.json", "v1");
});

app.MapScalarApiReference();

// Enable WebSocket support
app.UseWebSockets();

app.UseHttpsRedirection();

app.UseCors("DefaultCors");

app.UseAuthentication();

app.UseAuthorization();

app.UseRateLimiter();

// After authorization, so cached responses are only served to callers allowed to request them
app.UseOutputCache();


// Server wwwroot

//app.UseDefaultFiles();
//var provider = new FileExtensionContentTypeProvider();
//app.UseStaticFiles(new StaticFileOptions
//{
//    FileProvider = new PhysicalFileProvider(
//        Path.Combine(builder.Environment.ContentRootPath, "wwwroot")),
//    ContentTypeProvider = provider,
//    ServeUnknownFileTypes = true, // Allows files without extensions generated by Next.js
//});


app.MapNextjsStaticHtmls();
app.UseNextjsStaticHosting();
///

app.MapControllers();

// For Docker healthchecks and monitoring tools
app.MapGet("/health", async (ApplicationDbContext db, CancellationToken cancellationToken) =>
    await db.Database.CanConnectAsync(cancellationToken)
        ? Results.Ok(new { status = "ok" })
        : Results.Json(new { status = "database unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable))
    .AllowAnonymous();

// Stop the activity monitors on shutdown so plays in progress are saved instead of lost
app.Lifetime.ApplicationStopping.Register(() =>
{
    try
    {
        app.Services.GetRequiredService<IAPIInstanceManager>().ClearAsync().GetAwaiter().GetResult();
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Failed to save plays in progress on shutdown.");
    }
});

//app.MapFallbackToFile("index.html");

app.Run();
