using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniNotify.Controllers;
using MiniNotify.Data;
using MiniNotify.Services;
using VinaCore.Core.Consent;
using VinaCore.Core.Copilot;
using Xunit;

namespace MiniNotify.Tests;

public sealed class CopilotAndConsentTests
{
    private sealed class PlatformTestHost : IAsyncDisposable
    {
        private readonly string _dbPath;
        public WebApplication App { get; }
        public HttpClient Client { get; }

        private PlatformTestHost(string dbPath, WebApplication app, HttpClient client)
        {
            _dbPath = dbPath;
            App = app;
            Client = client;
        }

        public static async Task<PlatformTestHost> CreateAsync()
        {
            var dbPath = Path.Combine(Path.GetTempPath(), $"mnotify_copilot_{Guid.NewGuid():N}.db");
            var connStr = $"Data Source={dbPath}";

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlite(connStr));
            builder.Services.AddScoped<ITenantContext, TenantContext>();
            builder.Services.AddScoped<INotifyService, NotifyService>();
            builder.Services.AddScoped<INotifyExportService, NotifyExportService>();
            builder.Services.AddSingleton<ICache, TestCache>();
            builder.Services.AddMiniNotifyVinaPlatform(connStr);
            builder.Services.AddControllers().AddApplicationPart(typeof(ApiV1Controller).Assembly);

            var app = builder.Build();
            using (var scope = app.Services.CreateScope())
            {
                await Seeder.SeedAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>());
            }

            app.MapPost("/api/v1/auth/workspace-session", (WorkspaceReq req, HttpContext http, IDataProtectionProvider dp) =>
            {
                var token = NotifyActorAuth.ProtectSessionCookie(dp, req.UserId, null, req.UserId, req.Role);
                http.Response.Cookies.Append(NotifyActorAuth.SessionCookieName, token, new CookieOptions { Path = "/" });
                return Results.Ok(new { ok = true });
            });
            app.MapControllers();
            app.MapVinaConsentEndpoints();
            app.MapVinaCopilotEndpoints("/api/v1/copilot", NotifyActorAuth.ResolveActor);
            await app.StartAsync();

            var addr = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            var handler = new HttpClientHandler { CookieContainer = new CookieContainer(), UseCookies = true };
            var client = new HttpClient(handler) { BaseAddress = new Uri(addr) };
            return new PlatformTestHost(dbPath, app, client);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await App.StopAsync();
            await App.DisposeAsync();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(_dbPath)) File.Delete(_dbPath);
        }
    }

    private sealed record WorkspaceReq(string UserId, string Role);

    private sealed class TestCache : ICache
    {
        public bool Enabled => false;
        public Task<T?> GetAsync<T>(string key) => Task.FromResult<T?>(default);
        public Task SetAsync<T>(string key, T value, TimeSpan ttl) => Task.CompletedTask;
        public Task RemoveByPrefixAsync(string prefix) => Task.CompletedTask;
    }

    [Fact]
    public async Task ConsentEndpoints_EnforceTier1_PersistAndExport()
    {
        await using var host = await PlatformTestHost.CreateAsync();

        var policy = await host.Client.GetAsync("/api/v1/consent/policy");
        Assert.Equal(HttpStatusCode.OK, policy.StatusCode);

        var bad = await host.Client.PostAsJsonAsync("/api/v1/consent/accept", new
        {
            userId = "ops-01",
            email = "ops@mininotify.vn",
            fullName = "Phạm Tuấn Anh",
            consentProfileAndLogin = false
        });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var ok = await host.Client.PostAsJsonAsync("/api/v1/consent/accept", new
        {
            userId = "ops-01",
            email = "ops@mininotify.vn",
            fullName = "Phạm Tuấn Anh",
            role = "Vận hành ZNS/SMS/Email",
            consentProfileAndLogin = true,
            consentPreferencesAndAiHistory = true
        });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Contains("MiniNotify", await ok.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task NotifyCopilot_Meta_ReadTools_Rbac_And_SendTestConfirm_WorkAgainstRealDb()
    {
        await using var host = await PlatformTestHost.CreateAsync();

        // 1. Unauthenticated Guest receives 0 tools in meta and 401 Unauthorized on chat
        var meta = await host.Client.GetFromJsonAsync<JsonElement>("/api/v1/copilot/meta");
        Assert.Equal("NotifyCopilot", meta.GetProperty("persona").GetProperty("botName").GetString());
        Assert.Equal(0, meta.GetProperty("allowedTools").GetArrayLength());

        var guestSlaBlocked = await host.Client.PostAsJsonAsync("/api/v1/copilot/chat", new { message = "Kiểm tra trạng thái Provider SLA và Circuit Breaker" });
        Assert.Equal(HttpStatusCode.Unauthorized, guestSlaBlocked.StatusCode);

        var guestDlqBlocked = await host.Client.PostAsJsonAsync("/api/v1/copilot/chat", new { message = "Danh sách tin nhắn lỗi trong Dead-Letter Queue DLQ" });
        Assert.Equal(HttpStatusCode.Unauthorized, guestDlqBlocked.StatusCode);

        // 2. Marketing can inspect provider SLA & view ZNS cost savings BI, but blocked from DLQ & send_test_notification_draft!
        await host.Client.PostAsJsonAsync("/api/v1/auth/workspace-session", new WorkspaceReq("mkt-01", "Marketing"));
        var sla = await host.Client.PostAsJsonAsync("/api/v1/copilot/chat", new { message = "Kiểm tra trạng thái Provider SLA và Circuit Breaker" });
        Assert.Equal(HttpStatusCode.OK, sla.StatusCode);
        var slaJson = await sla.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("get_provider_sla_and_circuit_status", slaJson.GetProperty("toolExecuted").GetString());
        Assert.True(slaJson.GetProperty("table").GetProperty("rows").GetArrayLength() > 0);

        var bi = await host.Client.PostAsJsonAsync("/api/v1/copilot/chat", new { message = "Báo cáo BI chi phí và mức tiết kiệm nhờ ZNS" });
        Assert.Equal(HttpStatusCode.OK, bi.StatusCode);
        Assert.Equal("get_zns_cost_savings_bi", (await bi.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("toolExecuted").GetString());

        var mktDlqBlocked = await host.Client.PostAsJsonAsync("/api/v1/copilot/chat", new { message = "Danh sách tin nhắn lỗi trong Dead-Letter Queue DLQ" });
        Assert.Equal(HttpStatusCode.Forbidden, mktDlqBlocked.StatusCode);

        var mktSendBlocked = await host.Client.PostAsJsonAsync("/api/v1/copilot/chat", new { message = "Gửi thử thông báo Zalo tới 0901234567 nội dung Kiểm tra vận hành" });
        Assert.Equal(HttpStatusCode.Forbidden, mktSendBlocked.StatusCode);

        // 3. Vận hành ZNS/SMS/Email can view DLQ & stage send_test_notification_draft -> confirm creates Notification in DB!
        await host.Client.PostAsJsonAsync("/api/v1/auth/workspace-session", new WorkspaceReq("ops-01", "Vận hành ZNS/SMS/Email"));
        var dlq = await host.Client.PostAsJsonAsync("/api/v1/copilot/chat", new { message = "Danh sách tin nhắn lỗi trong Dead-Letter Queue DLQ" });
        Assert.Equal(HttpStatusCode.OK, dlq.StatusCode);
        Assert.Equal("list_dlq_failed_messages", (await dlq.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("toolExecuted").GetString());

        int notiBefore;
        using (var s1 = host.App.Services.CreateScope())
        {
            notiBefore = await s1.ServiceProvider.GetRequiredService<AppDbContext>().Notifications.CountAsync();
        }

        var draft = await host.Client.PostAsJsonAsync("/api/v1/copilot/chat", new { message = "Gửi thử thông báo Zalo tới 0901234567 nội dung Kiểm tra vận hành ZNS" });
        Assert.Equal(HttpStatusCode.OK, draft.StatusCode);
        var actionId = (await draft.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("pendingAction").GetProperty("actionId").GetString()!;

        using (var s2 = host.App.Services.CreateScope())
        {
            Assert.Equal(notiBefore, await s2.ServiceProvider.GetRequiredService<AppDbContext>().Notifications.CountAsync());
        }

        var confirm = await host.Client.PostAsync($"/api/v1/copilot/confirm/{actionId}", null);
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        var confirmJson = await confirm.Content.ReadFromJsonAsync<JsonElement>();
        var entityCode = confirmJson.GetProperty("entityCode").GetString()!;
        Assert.StartsWith("NTF-", entityCode);

        using (var s3 = host.App.Services.CreateScope())
        {
            var db = s3.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(notiBefore + 1, await db.Notifications.CountAsync());
            var latest = await db.Notifications.OrderByDescending(n => n.Id).FirstAsync();
            Assert.Equal("0901234567", latest.ToAddress);
        }
    }
}
