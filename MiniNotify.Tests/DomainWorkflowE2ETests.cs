using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniNotify.Controllers;
using MiniNotify.Data;
using MiniNotify.Models;
using MiniNotify.Services;
using Xunit;

namespace MiniNotify.Tests;

public sealed class DomainWorkflowE2ETests
{
    private sealed class E2EHost : IAsyncDisposable
    {
        private readonly string _dbPath;
        public WebApplication App { get; }
        public HttpClient GuestClient { get; }
        public HttpClient AuthedClient { get; }

        private E2EHost(string dbPath, WebApplication app, HttpClient guestClient, HttpClient authedClient)
        {
            _dbPath = dbPath;
            App = app;
            GuestClient = guestClient;
            AuthedClient = authedClient;
        }

        public static async Task<E2EHost> CreateAsync()
        {
            var dbPath = Path.Combine(Path.GetTempPath(), $"mnotify_e2e_{Guid.NewGuid():N}.db");
            var connStr = $"Data Source={dbPath}";

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlite(connStr));
            builder.Services.AddScoped<ITenantContext, TenantContext>();
            builder.Services.AddScoped<INotifyService, NotifyService>();
            builder.Services.AddScoped<INotifyExportService, NotifyExportService>();
            builder.Services.AddSingleton<ICache, TestCache>();

            var accessPolicy = new AuthorizationPolicyBuilder()
                .RequireAssertion(c =>
                {
                    if (c.User.Identity?.IsAuthenticated == true) return true;
                    var http = c.Resource switch
                    {
                        HttpContext h => h,
                        Microsoft.AspNetCore.Mvc.Filters.AuthorizationFilterContext f => f.HttpContext,
                        _ => null
                    };
                    return http != null && http.Items.ContainsKey("MiniNotify.ApiKeyOrgId");
                })
                .Build();

            builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
            builder.Services.AddAuthorization(o =>
            {
                o.DefaultPolicy = accessPolicy;
                o.FallbackPolicy = accessPolicy;
            });
            builder.Services.AddControllers(o => o.Filters.Add(new AuthorizeFilter(accessPolicy)))
                .AddApplicationPart(typeof(ApiV1Controller).Assembly);

            var app = builder.Build();
            string apiKey;
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                await Seeder.SeedAsync(db);
                apiKey = (await db.Orgs.FirstAsync(o => o.IsActive)).ApiKey;
            }

            app.UseAuthentication();
            app.Use(async (ctx, next) =>
            {
                var key = ctx.Request.Headers["X-Api-Key"].FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(key) && ctx.Request.Path.StartsWithSegments("/api"))
                {
                    using var lookup = app.Services.CreateScope();
                    var ldb = lookup.ServiceProvider.GetRequiredService<AppDbContext>();
                    var org = await ldb.Orgs.FirstOrDefaultAsync(o => o.ApiKey == key && o.IsActive);
                    if (org != null)
                    {
                        ctx.RequestServices.GetRequiredService<ITenantContext>().OrgId = org.Id;
                        ctx.Items["MiniNotify.ApiKeyOrgId"] = org.Id;
                        ctx.User.AddIdentity(new ClaimsIdentity(new[] { new Claim("org_id", org.Id.ToString()) }, "ApiKey"));
                    }
                }
                await next();
            });
            app.UseAuthorization();
            app.MapControllers();
            await app.StartAsync();

            var addr = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            var guestClient = new HttpClient { BaseAddress = new Uri(addr) };
            var authedClient = new HttpClient { BaseAddress = new Uri(addr) };
            authedClient.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
            return new E2EHost(dbPath, app, guestClient, authedClient);
        }

        public async ValueTask DisposeAsync()
        {
            GuestClient.Dispose();
            AuthedClient.Dispose();
            await App.StopAsync();
            await App.DisposeAsync();
            SqliteConnection.ClearAllPools();
            if (File.Exists(_dbPath)) File.Delete(_dbPath);
        }
    }

    private sealed class TestCache : ICache
    {
        public bool Enabled => false;
        public Task<T?> GetAsync<T>(string key) => Task.FromResult<T?>(default);
        public Task SetAsync<T>(string key, T value, TimeSpan ttl) => Task.CompletedTask;
        public Task RemoveByPrefixAsync(string prefix) => Task.CompletedTask;
    }

    [Fact]
    public async Task Guest_UnauthenticatedRequests_Return401Unauthorized()
    {
        await using var host = await E2EHost.CreateAsync();

        var getTemplates = await host.GuestClient.GetAsync("/api/v1/templates");
        Assert.Equal(HttpStatusCode.Unauthorized, getTemplates.StatusCode);

        var postTemplate = await host.GuestClient.PostAsJsonAsync("/api/v1/templates", new { code = "ANON", name = "Anon", channel = 0, body = "Hi" });
        Assert.Equal(HttpStatusCode.Unauthorized, postTemplate.StatusCode);

        var postSend = await host.GuestClient.PostAsJsonAsync("/api/v1/send-template", new { code = "ZNS_COD_CONFIRM", to = "0901234567" });
        Assert.Equal(HttpStatusCode.Unauthorized, postSend.StatusCode);

        var postRetry = await host.GuestClient.PostAsync("/api/v1/notifications/1/retry", null);
        Assert.Equal(HttpStatusCode.Unauthorized, postRetry.StatusCode);

        var postDelivered = await host.GuestClient.PostAsync("/api/v1/notifications/1/delivered", null);
        Assert.Equal(HttpStatusCode.Unauthorized, postDelivered.StatusCode);

        var postExport = await host.GuestClient.PostAsJsonAsync("/api/v1/export/table.xlsx", new { title = "Test", columns = new[] { new { header = "A", key = "a" } }, rows = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.Unauthorized, postExport.StatusCode);
    }

    [Fact]
    public async Task NotifyBusinessWorkflow_TemplateCreate_Dispatch_DeliveryLogRetry_And_ReadMark()
    {
        await using var host = await E2EHost.CreateAsync();

        // 1. Template Create
        var createTplRes = await host.AuthedClient.PostAsJsonAsync("/api/v1/templates", new
        {
            code = "E2E_ORDER_PAID",
            name = "E2E Xác nhận thanh toán",
            channel = 0, // Email
            category = "Transactional",
            subject = "Đơn {{orderCode}} đã thanh toán",
            body = "Xin chào {{customer}}, đơn hàng {{orderCode}} đã được xác nhận.",
            active = true
        });
        Assert.Equal(HttpStatusCode.OK, createTplRes.StatusCode);
        var tplJson = await createTplRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(tplJson.GetProperty("ok").GetBoolean());
        var tplId = tplJson.GetProperty("id").GetInt32();
        Assert.True(tplId > 0);

        // Verify template appears in list
        var listTpl = await host.AuthedClient.GetFromJsonAsync<JsonElement>("/api/v1/templates?q=E2E_ORDER_PAID");
        Assert.Contains(listTpl.EnumerateArray(), x => x.GetProperty("code").GetString() == "E2E_ORDER_PAID");

        // 2. Notification Dispatch via Template
        var dispatchRes = await host.AuthedClient.PostAsJsonAsync("/api/v1/send-template", new
        {
            code = "E2E_ORDER_PAID",
            to = "khachhang@vinacore.vn",
            data = new Dictionary<string, string>
            {
                ["customer"] = "Nguyễn Văn An",
                ["orderCode"] = "DH-E2E-001"
            }
        });
        Assert.Equal(HttpStatusCode.OK, dispatchRes.StatusCode);
        var dispatchJson = await dispatchRes.Content.ReadFromJsonAsync<JsonElement>();
        var sentId = dispatchJson.GetProperty("id").GetInt32();
        Assert.True(sentId > 0);

        // 3. Delivery Log verification
        var logList = await host.AuthedClient.GetFromJsonAsync<JsonElement>("/api/v1/notifications?q=DH-E2E-001");
        Assert.Contains(logList.EnumerateArray(), n => n.GetProperty("id").GetInt32() == sentId);

        var detail = await host.AuthedClient.GetFromJsonAsync<JsonElement>($"/api/v1/notifications/{sentId}");
        Assert.Contains("Nguyễn Văn An", detail.GetProperty("body").GetString());
        Assert.Contains("DH-E2E-001", detail.GetProperty("subject").GetString());
        Assert.Equal((int)NotiStatus.Sent, detail.GetProperty("status").GetInt32());

        // 4. Read Mark (Mark Delivered)
        var markRes = await host.AuthedClient.PostAsync($"/api/v1/notifications/{sentId}/delivered", null);
        Assert.Equal(HttpStatusCode.OK, markRes.StatusCode);
        var markJson = await markRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(markJson.GetProperty("ok").GetBoolean());

        var afterDelivered = await host.AuthedClient.GetFromJsonAsync<JsonElement>($"/api/v1/notifications/{sentId}");
        Assert.Equal((int)NotiStatus.Delivered, afterDelivered.GetProperty("status").GetInt32());
        Assert.Equal(JsonValueKind.String, afterDelivered.GetProperty("deliveredAt").ValueKind);

        // 5. Retry workflow on failed dispatch -> retry -> requeue rescue -> mark delivered
        var failSendRes = await host.AuthedClient.PostAsJsonAsync("/api/v1/send", new
        {
            channel = 1, // SMS
            to = "090", // invalid phone -> Failed
            subject = "",
            body = "OTP E2E"
        });
        Assert.Equal(HttpStatusCode.BadRequest, failSendRes.StatusCode);

        var failedList = await host.AuthedClient.GetFromJsonAsync<JsonElement>("/api/v1/notifications?status=3&q=090");
        var failedItem = failedList.EnumerateArray().First(n => n.GetProperty("toAddress").GetString() == "090");
        var failedId = failedItem.GetProperty("id").GetInt32();

        var retryRes = await host.AuthedClient.PostAsync($"/api/v1/notifications/{failedId}/retry", null);
        Assert.Equal(HttpStatusCode.BadRequest, retryRes.StatusCode); // Still invalid phone, but retryCount increments

        var afterRetry = await host.AuthedClient.GetFromJsonAsync<JsonElement>($"/api/v1/notifications/{failedId}");
        Assert.True(afterRetry.GetProperty("retryCount").GetInt32() >= 1);

        // Fix phone via DLQ requeue -> transitions to Sent, then Mark Delivered
        var requeueRes = await host.AuthedClient.PostAsJsonAsync($"/api/v1/dlq/{failedId}/requeue", new
        {
            channel = 1,
            toAddress = "0903999888"
        });
        Assert.Equal(HttpStatusCode.OK, requeueRes.StatusCode);

        var rescued = await host.AuthedClient.GetFromJsonAsync<JsonElement>($"/api/v1/notifications/{failedId}");
        Assert.Equal((int)NotiStatus.Sent, rescued.GetProperty("status").GetInt32());

        var rescuedDeliveredRes = await host.AuthedClient.PostAsync($"/api/v1/notifications/{failedId}/delivered", null);
        Assert.Equal(HttpStatusCode.OK, rescuedDeliveredRes.StatusCode);
    }
}
