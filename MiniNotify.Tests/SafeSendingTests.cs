using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniNotify.Data;
using MiniNotify.Models;
using MiniNotify.Services;
using Xunit;

namespace MiniNotify.Tests;

/// <summary>Khách không nhận trùng tin, chiến dịch hẹn giờ tự chạy, webhook và kênh chưa nối báo đúng sự thật.</summary>
public class SafeSendingTests
{
    private static async Task<(AppDbContext db, NotifyService svc, SqliteConnection conn)> NewAsync(IHttpClientFactory? http = null)
    {
        var conn = new SqliteConnection("DataSource=:memory:"); conn.Open();
        var tenant = new TenantContext { OrgId = TenantContext.DefaultOrgId };
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options, tenant);
        await Seeder.SeedAsync(db);
        return (db, new NotifyService(db, tenant, http), conn);
    }

    [Fact]
    public async Task Campaign_RunsOnce_AndNeverSendsTheSameAddressTwice()
    {
        var (db, svc, conn) = await NewAsync(); using (conn)
        {
            var seg = await db.AudienceSegments.FirstAsync(s => s.Code == "SEG-VIP-COD");
            var (_, _, id) = await svc.SaveCampaignAsync(new Campaign { Name = "Chạy một lần", SegmentId = seg.Id, TemplateCode = "ZNS_COD_CONFIRM", Channel = Channel.Zalo });
            var (ok, _, first) = await svc.ExecuteCampaignAsync(id);
            Assert.True(ok);
            var sent = first!.SentCount;
            Assert.Equal(0, first.DeliveredCount); // chưa có xác nhận nhận tin thì không tính là đã nhận

            var (again, msg, _) = await svc.ExecuteCampaignAsync(id);
            Assert.False(again);
            Assert.Contains("không chạy lại", msg);
            Assert.False((await svc.SetCampaignStatusAsync(id, "Paused")).ok);
            Assert.False((await svc.DeleteCampaignAsync(id)).ok);

            await db.Campaigns.Where(c => c.Id == id).ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, "Paused"));
            db.ChangeTracker.Clear();
            await svc.ExecuteCampaignAsync(id); // chạy tiếp: ai đã nhận rồi thì bỏ qua
            Assert.Equal(sent, await db.Notifications.CountAsync(n => n.CampaignId == id));
        }
    }

    [Fact]
    public async Task Campaign_WithoutAudience_IsRefused()
    {
        var (_, svc, conn) = await NewAsync(); using (conn)
        {
            var (_, _, id) = await svc.SaveCampaignAsync(new Campaign { Name = "Không có nhóm nhận", TemplateCode = "ZNS_COD_CONFIRM", Channel = Channel.Zalo });
            Assert.False((await svc.ExecuteCampaignAsync(id)).ok);
            Assert.False((await svc.ScheduleCampaignAsync(id, null, true)).ok);
        }
    }

    [Fact]
    public async Task Scheduler_RunsOnlyDueCampaigns()
    {
        using var conn = new SqliteConnection("DataSource=:memory:"); conn.Open();
        var sc = new ServiceCollection();
        sc.AddDbContext<AppDbContext>(o => o.UseSqlite(conn)); sc.AddScoped<ITenantContext, TenantContext>(); sc.AddScoped<INotifyService, NotifyService>();
        using var sp = sc.BuildServiceProvider(); using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>(); await Seeder.SeedAsync(db);
        var noon = new DateTime(2030, 5, 6, 12, 0, 0); var seg = await db.AudienceSegments.FirstAsync();
        Campaign Make(string code, DateTime at) => new() { OrgId = TenantContext.DefaultOrgId, Code = code, Name = code, SegmentId = seg.Id, TemplateCode = "ZNS_COD_CONFIRM", Channel = Channel.Zalo, Status = "Scheduled", ScheduledAt = at };
        db.Campaigns.AddRange(Make("DUE", noon.AddMinutes(-3)), Make("LATER", noon.AddHours(1)), Make("STALE", noon.AddDays(-2))); await db.SaveChangesAsync();

        Assert.Equal(1, await CampaignScheduler.RunDueAsync(sp.GetRequiredService<IServiceScopeFactory>(), noon));
        var status = await db.Campaigns.AsNoTracking().ToDictionaryAsync(c => c.Code, c => c.Status);
        Assert.Equal(("Completed", "Scheduled", "Scheduled"), (status["DUE"], status["LATER"], status["STALE"]));
    }

    [Fact]
    public async Task Requeue_RefusesMessagesThatWereSent()
    {
        var (_, svc, conn) = await NewAsync(); using (conn)
        {
            var sent = await svc.SendDirectAsync(Channel.Sms, "0903112233", "", "xin chào");
            Assert.Contains("chưa nối nhà cung cấp", sent.msg);
            Assert.False((await svc.RequeueDlqAsync(sent.id, null, null, null, null)).ok);
            Assert.False((await svc.ResolveDlqAsync(sent.id, null)).ok);
        }
    }

    [Fact]
    public async Task Webhook_ReportsTheRealAnswer_AndKeepsTheAddress()
    {
        var http = new FakeHttp(System.Net.HttpStatusCode.InternalServerError);
        var (db, svc, conn) = await NewAsync(http); using (conn)
        {
            var (ok, msg, log) = await svc.DispatchSignedWebhookAsync("https://hooks.example.com/a", "order.paid", "{}", "s");
            Assert.False(ok); Assert.Contains("500", msg); Assert.Equal(500, log!.HttpStatus);
            Assert.False((await svc.ReplayWebhookAsync(log.Id)).ok);
            Assert.Equal("https://hooks.example.com/a", (await db.WebhookEventLogs.AsNoTracking().FirstAsync(w => w.Id == log.Id)).TargetUrl);
            Assert.Equal(2, http.Calls);
        }
    }

    [Fact]
    public async Task OrgId_FromTheCaller_IsIgnored()
    {
        var (db, svc, conn) = await NewAsync(); using (conn)
        {
            var other = Guid.NewGuid();
            var row = new AudienceSegment { OrgId = other, Code = "SEG-LA", Name = "Tự khai tổ chức" };
            db.AudienceSegments.Add(row); await db.SaveChangesAsync();
            row.OrgId = other; row.Name = "Đổi tên"; await db.SaveChangesAsync();
            Assert.Equal(TenantContext.DefaultOrgId, (await db.AudienceSegments.IgnoreQueryFilters().AsNoTracking().FirstAsync(s => s.Code == "SEG-LA")).OrgId);
        }
    }

    [Fact]
    public void Codes_DoNotRepeatAfterDelete_AndTimesCarryUtc()
    {
        Assert.Equal("TPL005", NotifyService.NextCode("TPL", "D3", ["TPL004", "TPL001", "KHAC"]));
        var o = new JsonSerializerOptions(); o.Converters.Add(new UtcDateTimeConverter());
        Assert.EndsWith("Z\"", JsonSerializer.Serialize(new DateTime(2026, 12, 1, 3, 0, 0), o));
    }

    private sealed class FakeHttp(System.Net.HttpStatusCode code) : HttpMessageHandler, IHttpClientFactory
    {
        public int Calls;
        public HttpClient CreateClient(string name) => new(this, false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) { Calls++; return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent("lỗi") }); }
    }
}
