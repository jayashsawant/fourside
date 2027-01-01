using Microsoft.AspNetCore.DataProtection;
using System.Text;
using System.Threading.RateLimiting;
using Api.Data;
using Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Serilog;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;
var services = builder.Services;

builder.Host.UseSerilog((_, log) => log.MinimumLevel.Override("Microsoft",
    Serilog.Events.LogEventLevel.Warning).WriteTo.Console());

builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 2 * 1024 * 1024);
services.AddMemoryCache();
services.AddControllers(o => o.Filters.Add<RequestErrorFilter>())
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
services.AddHttpContextAccessor();
services.AddScoped<RecoveryService>();
services.AddHttpClient("RecoveryMail")
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    .RedactLoggedHeaders(new[] { "api-key", "Authorization" });
services.AddSingleton<ResetMail>();
services.AddSingleton<RecoveryQueue>();
services.AddSingleton<IResetMail>(sp => sp.GetRequiredService<RecoveryQueue>());
services.AddHostedService(sp => sp.GetRequiredService<RecoveryQueue>());
if (builder.Environment.IsProduction())
{
    // Render's local filesystem is ephemeral. Keep Identity reset links valid across deployments.
    services.AddDataProtection().SetApplicationName("Fourside.Production").PersistKeysToDbContext<AppDbContext>();
}
services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromMinutes(30));
services.AddScoped<AccountService>();
services.AddScoped<AccountSafety>();
services.AddScoped<UploadChallenge>();
services.AddSingleton<PublicViews>();
services.AddSingleton<AccountLimits>();
services.AddScoped<RegistrationService>();
services.AddScoped<SiteService>();
services.AddScoped<SeasonService>();
services.AddScoped<MatchDayService>();
services.AddScoped<ClubService>();
services.AddScoped<OperationsService>();
services.AddScoped<CommunityService>();
services.AddScoped<StatisticsService>();
services.AddScoped<DirectoryService>();
services.AddScoped<SquadService>();
services.AddScoped<FixtureService>();
services.AddSingleton<StandingsCache>();
services.AddScoped<StandingsService>();
services.AddSingleton(TimeProvider.System);
services.AddScoped<ScoringService>();
services.AddScoped<ScoreCounterService>();
services.AddSignalR().AddJsonProtocol(o =>
    o.PayloadSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
services.AddSingleton<AuctionBroadcast>();
if (!builder.Environment.IsEnvironment("Testing"))
    services.AddHostedService(sp => sp.GetRequiredService<AuctionBroadcast>());
services.AddScoped<AuctionService>();
services.AddSingleton<AuctionClock>();
if (!builder.Environment.IsEnvironment("Testing"))
    services.AddHostedService(sp => sp.GetRequiredService<AuctionClock>());
services.AddScoped<FranchiseService>();
services.AddProblemDetails();
services.AddDbContext<AppDbContext>(o => o.UseNpgsql(config.GetConnectionString("Default")));
services.AddIdentityCore<AppUser>(o =>
{
    o.User.RequireUniqueEmail = true;
    o.Password.RequiredLength = 10;
}).AddRoles<IdentityRole<Guid>>().AddEntityFrameworkStores<AppDbContext>().AddDefaultTokenProviders();
services.AddScoped<IdentitySeeder>();

services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure(options =>
    {
        var key = Encoding.UTF8.GetBytes(config["Jwt:Key"] ?? "");
        if (key.Length < 32) throw new InvalidOperationException("Jwt:Key requires 32 bytes or more.");
        options.MapInboundClaims = false;
        options.Events.OnTokenValidated = async context =>
        {
            var accounts = context.HttpContext.RequestServices.GetRequiredService<AccountService>();
            if (!await accounts.IsCurrent(context.Principal!))
                context.Fail("Session expired.");
        };
        options.TokenValidationParameters = new()
        {
            ValidIssuer = config["Jwt:Issuer"],
            ValidAudience = config["Jwt:Audience"],
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(key),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            RoleClaimType = "role",
            ClockSkew = TimeSpan.FromSeconds(30)
        };
    }).ValidateOnStart();
services.AddAuthorization(o => o.AddPolicy("AdminOnly", p => p.RequireRole(Roles.Admin)));

var origins = config.GetSection("Cors:Origins").Get<string[]>() ?? [];
if (builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing"))
    origins = ["http://localhost:5174", .. origins];
services.AddCors(o => o.AddDefaultPolicy(policy => policy
    .WithOrigins(origins)
    .AllowCredentials().AllowAnyHeader().AllowAnyMethod()));

services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.OnRejected = (context, _) =>
    {
        context.HttpContext.Response.Headers.RetryAfter = "60";
        return ValueTask.CompletedTask;
    };

    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
        var path = context.Request.Path.Value?.TrimEnd('/').ToLowerInvariant();
        if (HttpMethods.IsPut(context.Request.Method) && path?.StartsWith("/api/fans/choice/") == true)
            return RateLimitPartition.GetFixedWindowLimiter($"poll:{context.Connection.RemoteIpAddress}",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) });
        if (!HttpMethods.IsPost(context.Request.Method) ||
            path is not ("/api/auth/resend" or "/api/auth/verify" or "/api/auth/forgot" or "/api/auth/reset" or "/api/auth/login" or "/api/auth/register-player" or "/api/auth/register-owner"))
            return RateLimitPartition.GetNoLimiter("other");

        var bucket = path switch
        {
            "/api/auth/login" => "login",
            "/api/auth/resend" or "/api/auth/verify" or "/api/auth/forgot" or "/api/auth/reset" => "recovery",
            _ => "registration"
        };
        var cap = bucket == "login" ? config.GetValue("Limits:LoginsPerMinute", 60)
            : config.GetValue("Limits:RegistrationsPerMinute", 30);
        return RateLimitPartition.GetFixedWindowLimiter($"{bucket}:{context.Connection.RemoteIpAddress}",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = cap, Window = TimeSpan.FromMinutes(1) });
    });
});

services.AddSwaggerGen(o =>
{
    o.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT"
    });
    o.AddSecurityRequirement(doc => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", doc)] = []
    });
});

var app = builder.Build();
if (args is ["--clean-images", var cup, "preview" or "apply"])
{
    await using var scope = app.Services.CreateAsyncScope();
    await LegacyImages.Run(scope.ServiceProvider.GetRequiredService<AppDbContext>(), Guid.Parse(cup), args[2] == "apply");
    return;
}
if (args is ["--rotate-admin"])
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<IdentitySeeder>().RotateAdminAsync();
    Console.WriteLine("Admin password verified.");
    return;
}
var trusted = config.GetSection("Proxy:TrustedNetworks").Get<string[]>() ?? [];
if (trusted.Length > 0)
{
    var forwarding = new ForwardedHeadersOptions {
        ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor,
        ForwardLimit = Math.Clamp(config.GetValue("Proxy:Hops", 1), 1, 3)
    };
    foreach (var network in trusted) forwarding.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
    app.UseForwardedHeaders(forwarding);
}
app.Use(async (context, next) =>
{
    if (app.Environment.IsProduction())
        context.Response.Headers.StrictTransportSecurity = "max-age=31536000";
    context.Response.Headers["Content-Security-Policy-Report-Only"] =
        "default-src 'self'; script-src 'self' https://challenges.cloudflare.com; frame-src https://challenges.cloudflare.com; object-src 'none'; base-uri 'self'; frame-ancestors 'none'; img-src 'self' blob: data:; worker-src 'self' blob:; style-src 'self' 'unsafe-inline'; connect-src 'self' wss:";
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    await next();
});
app.UseExceptionHandler();
app.UseSerilogRequestLogging();
// Keep the root URL on its original data. Tournament links select an independent
// scope for this request only. Identity and refresh cookies remain site-wide.
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/cup", out var path))
    {
        var parts = path.Value!.Split('/', 3);
        if (parts.Length < 2 || !Guid.TryParseExact(parts[1], "D", out var id) || id == Guid.Empty)
        {
            context.Response.StatusCode = 404;
            return;
        }
        if (parts.Length == 3 && (parts[2].StartsWith("api/", StringComparison.OrdinalIgnoreCase) ||
            parts[2].StartsWith("live-auction", StringComparison.OrdinalIgnoreCase) ||
            parts[2].StartsWith("live-scores", StringComparison.OrdinalIgnoreCase)))
        {
            var db = context.RequestServices.GetRequiredService<AppDbContext>();
            db.CupId = id;
            context.Items["cup"] = id;
            context.Request.Path = "/" + parts[2];
        }
    }
    await next();
});
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
// A combined production build serves the Vite output from this origin.
var serveSite = File.Exists(Path.Combine(app.Environment.ContentRootPath, "wwwroot", "index.html"));
if (serveSite) app.UseStaticFiles(new StaticFileOptions {
    OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl =
        ctx.Context.Request.Path.StartsWithSegments("/assets") ? "public,max-age=31536000,immutable" : "no-cache"
});
app.UseRouting();
app.UseCors();
app.UseRateLimiter();
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        var db = context.RequestServices.GetRequiredService<AppDbContext>();
        if (db.CupId != Guid.Empty && !await db.Settings.AnyAsync())
        {
            context.Response.StatusCode = 404;
            return;
        }
    }
    await next();
});
app.UseAuthentication();
app.UseAuthorization();
app.Use(async (ctx, next) =>
{
    if (ctx.User.IsInRole(Roles.ScoreCounter) && ctx.Request.Path.StartsWithSegments("/api/scoring"))
    {
        var db = ctx.RequestServices.GetRequiredService<AppDbContext>();
        var id = Guid.Parse(ctx.User.FindFirst("sub")!.Value);
        if (!await db.Users.AnyAsync(u => u.Id == id && u.CounterCupId == db.CupId))
        {
            ctx.Response.StatusCode = 403;
            return;
        }
    }
    await next();
    if (!ctx.Request.Path.StartsWithSegments("/api")) return;
    if (ctx.Response.StatusCode >= 500)
        Log.Warning("API failure {Status} {Endpoint} {Trace}", ctx.Response.StatusCode, ctx.GetEndpoint()?.DisplayName, ctx.TraceIdentifier);
    if (ctx.Response.StatusCode >= 300) return;
    if (!HttpMethods.IsGet(ctx.Request.Method) && !ctx.Request.Path.StartsWithSegments("/api/auth/refresh"))
        ctx.RequestServices.GetRequiredService<PublicViews>().Invalidate();
    var path = ctx.Request.Path.Value!;
    if (HttpMethods.IsGet(ctx.Request.Method) && ctx.User.IsInRole(Roles.Admin) &&
        (path.EndsWith("/screenshot",StringComparison.OrdinalIgnoreCase) || path.EndsWith("/export",StringComparison.OrdinalIgnoreCase)))
    {
        var db = ctx.RequestServices.GetRequiredService<AppDbContext>();
        db.Audit.Add(new AuditEntry { Actor = Guid.Parse(ctx.User.FindFirst("sub")!.Value), CupId = db.CupId,
            Action = "GET " + path, At = DateTime.UtcNow });
        await db.SaveChangesAsync();
    }
});
app.MapControllers();
app.MapHub<AuctionHub>("/live-auction");
app.MapHub<ScoreHub>("/live-scores");
if (serveSite)
{
    // Never turn missing API or hub endpoints into successful HTML responses.
    app.MapFallback("{*path:nonfile}", async context =>
    {
        var path = context.Request.Path;
        if (path.StartsWithSegments("/api") || path.StartsWithSegments("/live-scores") ||
            path.StartsWithSegments("/live-auction") || path.StartsWithSegments("/healthz") ||
            !(HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.Headers.CacheControl = "no-cache";
        await context.Response.SendFileAsync(Path.Combine(app.Environment.ContentRootPath, "wwwroot", "index.html"));
    });
}

// Integration tests exercise the HTTP pipeline without contacting Neon.
if (!app.Environment.IsEnvironment("Testing"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<IdentitySeeder>().SeedAsync();
}
await app.RunAsync();

public partial class Program { }
