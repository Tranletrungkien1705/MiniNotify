using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using MiniNotify.Data;
using MiniNotify.Models;
using MiniNotify.Services;
using Serilog;
using VinaCore.Core.Auth;
using VinaCore.Core.Consent;
using VinaCore.Core.Copilot;

JwtSecurityTokenHandler.DefaultMapInboundClaims = false;
LowMemPdfWriter.EnsureFontResolver();
AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
FleetObs.ConfigureLogger("mininotify");

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseSerilog();
builder.WebHost.UseUrls($"http://0.0.0.0:{Environment.GetEnvironmentVariable("PORT") ?? "8080"}");

var conn = Environment.GetEnvironmentVariable("CONNECTION_STRING")
    ?? builder.Configuration.GetConnectionString("DefaultConnection") ?? "Data Source=mininotify.db";
var usePostgres = DbUtil.IsPostgres(conn);
builder.Services.AddDbContext<AppDbContext>(o =>
{
    if (usePostgres) o.UseNpgsql(DbUtil.ToNpgsql(conn));
    else o.UseSqlite(conn);
});
builder.Services.AddScoped<ITenantContext, TenantContext>();
builder.Services.AddScoped<INotifyService, NotifyService>();
builder.Services.AddScoped<INotifyExportService, NotifyExportService>();
builder.Services.AddMiniNotifyVinaPlatform(conn);
builder.Services.AddHttpClient();
var ssoAuthority = Environment.GetEnvironmentVariable("SSO_AUTHORITY") ?? "https://minisso-pw2f.onrender.com";
var ssoClientSecret = Environment.GetEnvironmentVariable("SSO_CLIENT_SECRET") ?? "";

static HttpContext? ResolveHttpContext(object? resource) => resource switch
{
    HttpContext h => h,
    Microsoft.AspNetCore.Mvc.Filters.AuthorizationFilterContext f => f.HttpContext,
    _ => null
};

static bool IsAnonymousPath(PathString p)
{
    if (!p.StartsWithSegments("/api")) return true; // static files + SPA fallback
    return p.StartsWithSegments("/api/auth")
        || p.StartsWithSegments("/api/v1/auth")
        || p.StartsWithSegments("/api/v1/consent")
        || p.StartsWithSegments("/api/v1/copilot");
}

var accessPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
    .RequireAssertion(c =>
    {
        var http = ResolveHttpContext(c.Resource);
        if (http != null && IsAnonymousPath(http.Request.Path)) return true;
        if (c.User.Identity?.IsAuthenticated == true) return true;
        return http != null && http.Items.ContainsKey("MiniNotify.ApiKeyOrgId");
    })
    .Build();

builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .SetIsOriginAllowed(origin =>
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var u)) return false;
        if (u.Host == "localhost" || u.Host == "127.0.0.1") return true;
        return u.Scheme == "https" && u.Host.EndsWith(".onrender.com", StringComparison.OrdinalIgnoreCase);
    })
    .AllowAnyHeader().AllowAnyMethod().AllowCredentials()));
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.Authority = ssoAuthority;
    o.RequireHttpsMetadata = ssoAuthority.StartsWith("https");
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuer = ssoAuthority,
        ValidateAudience = false,
        ValidateLifetime = true,
        NameClaimType = "name",
        RoleClaimType = "role"
    };
    o.Events = new JwtBearerEvents
    {
        OnMessageReceived = ctx =>
        {
            if (string.IsNullOrEmpty(ctx.Token) && ctx.Request.Cookies.TryGetValue("vc_access_token", out var cookieToken))
                ctx.Token = cookieToken;
            return Task.CompletedTask;
        }
    };
});
builder.Services.AddAuthorization(o =>
{
    o.DefaultPolicy = accessPolicy;
    o.FallbackPolicy = accessPolicy;
});
builder.Services.AddSingleton<StartupSeedState>();
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    o.KnownNetworks.Clear();
    o.KnownProxies.Clear();
});
builder.Services.AddFleetObs();
builder.Services.AddControllers(o => o.Filters.Add(new Microsoft.AspNetCore.Mvc.Authorization.AuthorizeFilter(accessPolicy)));

var app = builder.Build();
app.UseForwardedHeaders();

var seedState = app.Services.GetRequiredService<StartupSeedState>();
if (usePostgres && !app.Environment.IsEnvironment("Testing"))
{
    app.Lifetime.ApplicationStarted.Register(() =>
    {
        _ = Task.Run(async () =>
        {
            for (var attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    using var scope = app.Services.CreateScope();
                    await Seeder.SeedAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>());
                    seedState.MarkReady();
                    Log.Information("MiniNotify PostgreSQL background seeding completed.");
                    break;
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "MiniNotify PostgreSQL seeding attempt {Attempt} failed.", attempt);
                    if (attempt < 3) await Task.Delay(3000);
                    else seedState.MarkFailed(ex);
                }
            }
        });
    });
}
else
{
    using var scope = app.Services.CreateScope();
    await Seeder.SeedAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    seedState.MarkReady();
}

app.UseFleetObs();
FleetObs.ReportLicense(ssoAuthority, "mininotify");
app.UseCors();
app.UseVinaSsoSilentRefresh();
app.UseAuthentication();

app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path.StartsWithSegments("/api") && !ctx.Request.Path.StartsWithSegments("/api/auth"))
        await seedState.EnsureReadyAsync(app.Services, ctx.RequestAborted);
    await next();
});

// Resolve tenant from X-Api-Key (must run before authorization so a valid key satisfies the policy).
app.Use(async (ctx, next) =>
{
    var key = ctx.Request.Headers["X-Api-Key"].FirstOrDefault();
    if (string.IsNullOrWhiteSpace(key)) ctx.Request.Cookies.TryGetValue(TenantContext.CookieName, out key);
    if (!string.IsNullOrWhiteSpace(key) && ctx.Request.Path.StartsWithSegments("/api") && !ctx.Request.Path.StartsWithSegments("/api/auth"))
    {
        using var lookup = app.Services.CreateScope();
        var ldb = lookup.ServiceProvider.GetRequiredService<AppDbContext>();
        var org = await ldb.Orgs.FirstOrDefaultAsync(o => o.ApiKey == key && o.IsActive);
        if (org != null)
        {
            ctx.RequestServices.GetRequiredService<ITenantContext>().OrgId = org.Id;
            ctx.Items["MiniNotify.ApiKeyOrgId"] = org.Id;
        }
    }
    await next();
});

app.UseAuthorization();

// Tạo, sửa, xóa, chuyển tổ chức và đổi khóa API chỉ dành cho quản trị viên.
app.Use(async (ctx, next) =>
{
    if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method) && !HttpMethods.IsOptions(ctx.Request.Method)
        && (ctx.Request.Path.StartsWithSegments("/api/orgs") || ctx.Request.Path.StartsWithSegments("/api/v1/orgs"))
        && !ctx.User.Claims.Any(c => (c.Type is "role" or ClaimTypes.Role) && (c.Value.ToUpperInvariant() is "ADMIN" or "SUPERADMIN" or "SYSTEMTENANTADMIN")))
    {
        ctx.Response.StatusCode = ctx.User.Identities.Any(i => i.IsAuthenticated) ? StatusCodes.Status403Forbidden : StatusCodes.Status401Unauthorized;
        await ctx.Response.WriteAsJsonAsync(new { error = "Chỉ quản trị viên được quản lý tổ chức." });
        return;
    }
    await next();
});

app.MapGet("/api/whoami", (ClaimsPrincipal u) => Results.Ok(new
{
    app = "mininotify",
    sub = u.FindFirst("sub")?.Value,
    name = u.Identity?.Name ?? u.FindFirst("name")?.Value,
    email = u.FindFirst("email")?.Value,
    tenant = u.FindFirst("tenant")?.Value,
    roles = u.FindAll("role").Select(c => c.Value)
})).RequireAuthorization();

app.MapVinaSsoAuthEndpoints(o =>
{
    o.Authority = ssoAuthority;
    o.LegacyPasswordClientSecret = ssoClientSecret;
});

app.UseDefaultFiles();
app.UseStaticFiles();
app.MapGet("/healthz", () => Results.Ok(new { status = "ok", seeded = seedState.IsReady, lastError = seedState.LastErrorType })).AllowAnonymous();
app.MapGet("/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
app.MapGet("/api/summary", async (INotifyService svc) =>
{
    var d = await svc.DashboardAsync();
    return Results.Ok(new { total = d.Total, sent = d.Sent, delivered = d.Delivered, failed = d.Failed });
}).RequireAuthorization();

// API gá»­i thĂ´ng bĂ¡o â€” theo máº«u + data, hoáº·c trá»±c tiáº¿p.
app.MapPost("/api/send", async (SendDto dto, INotifyService svc) =>
{
    SendResult r;
    if (!string.IsNullOrWhiteSpace(dto.TemplateCode))
        r = await svc.SendByTemplateAsync(dto.TemplateCode!, dto.To ?? "", dto.Data ?? new());
    else if (Enum.TryParse<Channel>(dto.Channel, true, out var ch))
        r = await svc.SendDirectAsync(ch, dto.To ?? "", dto.Subject ?? "", dto.Body ?? "");
    else return Results.BadRequest(new { error = "Cáº§n templateCode hoáº·c channel há»£p lá»‡." });
    return r.ok ? Results.Ok(new { id = r.id, status = r.status }) : Results.BadRequest(new { id = r.id, status = r.status, error = r.msg });
}).RequireAuthorization();

// Webhook nhĂ  cung cáº¥p bĂ¡o Ä‘Ă£ Ä‘áº¿n ngÆ°á»i nháº­n.
app.MapPost("/api/delivery/callback", async (DeliveryDto dto, INotifyService svc) =>
{
    var (ok, msg) = await svc.MarkDeliveredAsync(dto.Id);
    return ok ? Results.Ok(new { delivered = true }) : Results.BadRequest(new { error = msg });
}).RequireAuthorization();

app.MapPost("/api/orgs/register", async (RegisterOrgDto dto, AppDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(dto.Name)) return Results.BadRequest(new { error = "Cáº§n Name." });
    var org = new Org
    {
        Code = "ORG-" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant(),
        Name = dto.Name.Trim(),
        ApiKey = "ntf_" + Guid.NewGuid().ToString("N"),
        IsActive = true
    };
    db.Orgs.Add(org); await db.SaveChangesAsync();
    return Results.Ok(new { orgId = org.Id, apiKey = org.ApiKey });
}).RequireAuthorization();

// Import máº«u thĂ´ng bĂ¡o (dedupe theo Code)
app.MapPost("/api/import/templates", async (List<ImportTemplateDto> rows, AppDbContext db, ITenantContext tc) =>
{
    if (rows == null || rows.Count == 0) return Results.BadRequest(new { error = "KhĂ´ng cĂ³ dá»¯ liá»‡u." });
    int added = 0, skipped = 0;
    var orgId = tc.OrgId;
    var existCodes = db.Templates.Where(t => t.OrgId == orgId).Select(t => t.Code).ToHashSet();
    foreach (var row in rows)
    {
        if (string.IsNullOrWhiteSpace(row.Code)) { skipped++; continue; }
        if (existCodes.Contains(row.Code.Trim())) { skipped++; continue; }
        db.Templates.Add(new Template
        {
            OrgId = orgId, Code = row.Code.Trim(), Name = row.Name?.Trim() ?? row.Code.Trim(),
            Channel = (Channel)Math.Clamp(row.Channel, 0, 4),
            Subject = row.Subject?.Trim() ?? "", Body = row.Body?.Trim() ?? "", Active = true
        });
        existCodes.Add(row.Code.Trim()); added++;
    }
    await db.SaveChangesAsync();
    return Results.Ok(new { added, skipped, total = added + skipped });
}).RequireAuthorization();

// Import lá»‹ch sá»­ thĂ´ng bĂ¡o
app.MapPost("/api/import/notifications", async (List<ImportNotifDto> rows, AppDbContext db, ITenantContext tc) =>
{
    if (rows == null || rows.Count == 0) return Results.BadRequest(new { error = "KhĂ´ng cĂ³ dá»¯ liá»‡u." });
    int added = 0;
    var orgId = tc.OrgId;
    foreach (var row in rows)
    {
        if (string.IsNullOrWhiteSpace(row.To)) { continue; }
        db.Notifications.Add(new Notification
        {
            OrgId = orgId, Channel = (Channel)Math.Clamp(row.Channel, 0, 4),
            ToAddress = row.To.Trim(), Subject = row.Subject?.Trim() ?? "",
            Body = row.Body?.Trim() ?? "", Status = NotiStatus.Sent,
            Provider = row.Provider ?? "import", SentAt = row.SentAt ?? DateTime.UtcNow,
            DeliveredAt = row.SentAt ?? DateTime.UtcNow
        });
        added++;
    }
    await db.SaveChangesAsync();
    return Results.Ok(new { added, total = added });
}).RequireAuthorization();

app.MapPost("/api/v1/auth/workspace-session", (
    NotifyWorkspaceReq req,
    HttpContext http,
    IDataProtectionProvider dp) =>
{
    // Ngoài Development không cho tự khai vai trò: chỉ trả vai trò thật của phiên SSO.
    if (!app.Environment.IsDevelopment())
    {
        var actor = NotifyActorAuth.ResolveActor(http);
        return Results.Ok(new { ok = true, userId = actor.UserId, fullName = actor.FullName, roles = actor.Roles });
    }
    var role = string.IsNullOrWhiteSpace(req.Role) ? "Váº­n hĂ nh ZNS/SMS/Email" : req.Role.Trim();
    var userId = string.IsNullOrWhiteSpace(req.UserId) ? $"notify-{role.ToLowerInvariant().Replace(" ", "-").Replace("/", "-")}" : req.UserId.Trim();
    var fullName = string.IsNullOrWhiteSpace(req.FullName) ? $"ChuyĂªn viĂªn {role}" : req.FullName.Trim();
    var token = NotifyActorAuth.ProtectSessionCookie(dp, userId, req.Email, fullName, role);
    http.Response.Cookies.Append(NotifyActorAuth.SessionCookieName, token, new CookieOptions
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Lax,
        Secure = http.Request.IsHttps,
        Path = "/",
        Expires = DateTimeOffset.UtcNow.AddHours(12)
    });
    return Results.Ok(new { ok = true, userId, fullName, role, roles = NotifyActorAuth.MapRole(role) });
});

app.MapControllers();
app.MapVinaConsentEndpoints();
app.MapVinaCopilotEndpoints("/api/v1/copilot", NotifyActorAuth.ResolveActor);
app.MapFallbackToFile("index.html").AllowAnonymous();
app.Run();

record SendDto(string? TemplateCode, string? Channel, string? To, string? Subject, string? Body, Dictionary<string, string>? Data);
record DeliveryDto(int Id);
record RegisterOrgDto(string Name);
record ImportTemplateDto(string? Code, string? Name, int Channel, string? Subject, string? Body);
record ImportNotifDto(string? To, int Channel, string? Subject, string? Body, string? Provider, DateTime? SentAt);
record NotifyWorkspaceReq(string? UserId, string? Email, string? FullName, string? Role);

sealed class StartupSeedState
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile bool _isReady;
    public bool IsReady => _isReady;
    public string? LastErrorType { get; private set; }

    public void MarkReady() { _isReady = true; LastErrorType = null; }
    public void MarkFailed(Exception ex) { LastErrorType = $"{ex.GetType().Name}: {ex.Message[..Math.Min(120, ex.Message.Length)]}"; }

    public async Task EnsureReadyAsync(IServiceProvider rootServices, CancellationToken ct)
    {
        if (_isReady) return;
        await _gate.WaitAsync(ct);
        try
        {
            if (_isReady) return;
            using var scope = rootServices.CreateScope();
            await Seeder.SeedAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>());
            MarkReady();
        }
        catch (Exception ex)
        {
            MarkFailed(ex);
            Log.Error(ex, "MiniNotify on-demand DB seed failed.");
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }
}
