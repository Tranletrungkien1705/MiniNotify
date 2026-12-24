using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using MiniNotify.Data;
using MiniNotify.Models;
using MiniNotify.Services;
using Xunit;

namespace MiniNotify.Tests;

/// <summary>
/// Hai tiến trình cùng sống lúc deploy: mỗi khách chỉ nhận một tin. Mặc định chạy trên tệp SQLite;
/// đặt CLAIM_TEST_PG (chuỗi kết nối không có Database) để chạy trên PostgreSQL.
/// </summary>
public sealed class TwoProcessCampaignTests : IAsyncLifetime
{
    // Program.cs bật công tắc này trước khi dùng Npgsql; test tự dựng dịch vụ nên phải bật giống app.
    static TwoProcessCampaignTests() => AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

    private static readonly DateTime Noon = new(2030, 5, 6, 12, 0, 0);
    private readonly string _name = $"claim_{Guid.NewGuid():N}";
    private readonly string? _pg = Environment.GetEnvironmentVariable("CLAIM_TEST_PG");
    private ServiceProvider _sp = null!;
    private string SqlitePath => Path.Combine(Path.GetTempPath(), _name + ".db");
    private IServiceScopeFactory Scopes => _sp.GetRequiredService<IServiceScopeFactory>();

    public async Task InitializeAsync()
    {
        var sc = new ServiceCollection();
        sc.AddDbContext<AppDbContext>(o => { if (_pg != null) o.UseNpgsql($"{_pg};Database={_name}"); else o.UseSqlite($"Data Source={SqlitePath}"); });
        sc.AddScoped<ITenantContext, TenantContext>(); sc.AddScoped<INotifyService, NotifyService>();
        _sp = sc.BuildServiceProvider();
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (_pg != null) await db.GetService<IRelationalDatabaseCreator>().CreateAsync();
        await Seeder.SeedAsync(db);
    }

    public async Task DisposeAsync()
    {
        if (_pg != null) { using var scope = _sp.CreateScope(); await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureDeletedAsync(); }
        await _sp.DisposeAsync();
        if (_pg == null) { SqliteConnection.ClearAllPools(); File.Delete(SqlitePath); }
    }

    private async Task<T> Do<T>(Func<AppDbContext, INotifyService, Task<T>> work)
    {
        using var scope = _sp.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<AppDbContext>(), scope.ServiceProvider.GetRequiredService<INotifyService>());
    }

    private Task<int> Add(string status, DateTime? startedAt = null) => Do(async (db, _) =>
    {
        var seg = await db.AudienceSegments.FirstAsync(s => s.Code == "SEG-VIP-COD");
        var c = new Campaign { OrgId = TenantContext.DefaultOrgId, Code = "CAMP-THU", Name = "Thử", SegmentId = seg.Id, TemplateCode = "ZNS_COD_CONFIRM", Channel = Channel.Zalo, Status = status, ScheduledAt = Noon.AddMinutes(-1), StartedAt = startedAt };
        db.Campaigns.Add(c); await db.SaveChangesAsync();
        return c.Id;
    });

    private Task<List<string>> Sent(int id) => Do((db, _) => db.Notifications.AsNoTracking().Where(n => n.CampaignId == id).Select(n => n.ToAddress).ToListAsync());

    [Fact]
    public async Task TwoSchedulersAndOneClick_RunTheCampaignOnce()
    {
        var id = await Add("Scheduled");
        var ran = await Task.WhenAll(
            Task.Run(() => CampaignScheduler.RunDueAsync(Scopes, Noon)),
            Task.Run(() => CampaignScheduler.RunDueAsync(Scopes, Noon)),
            Task.Run(() => Do(async (_, svc) => (await svc.ExecuteCampaignAsync(id)).ok ? 1 : 0)));
        Assert.Equal(1, ran.Sum());
        var to = await Sent(id);
        Assert.NotEmpty(to);
        Assert.Equal(to.Count, to.Distinct().Count());
    }

    [Fact]
    public async Task Scheduler_WithStaleList_DoesNotStartAPausedCampaign()
    {
        var id = await Add("Paused");
        Assert.False(await Do(async (_, svc) => (await svc.ExecuteCampaignAsync(id, scheduledOnly: true)).ok));
        Assert.Empty(await Sent(id));
    }

    [Fact]
    public async Task CampaignLeftRunningByDeadProcess_IsPausedThenResumesWithoutDuplicates()
    {
        var id = await Add("Running", DateTime.UtcNow.AddHours(-1));
        var first = await Do(async (db, _) =>
        {
            var seg = await db.AudienceSegments.FirstAsync(s => s.Code == "SEG-VIP-COD");
            var phone = await db.AudienceContacts.Where(c => c.SegmentId == seg.Id && c.OptInZalo && !c.IsSuppressed && c.Phone != null).Select(c => c.Phone!).FirstAsync();
            db.Notifications.Add(new Notification { OrgId = TenantContext.DefaultOrgId, CampaignId = id, Channel = Channel.Zalo, ToAddress = phone.Trim(), Status = NotiStatus.Sent, CreatedAt = DateTime.UtcNow.AddMinutes(-5) });
            await db.SaveChangesAsync();
            return phone.Trim();
        });
        Assert.Equal(0, await CampaignScheduler.ReleaseAbandonedAsync(Scopes, DateTime.UtcNow)); // còn tin mới trong 15 phút: vẫn sống
        Assert.Equal(1, await CampaignScheduler.ReleaseAbandonedAsync(Scopes, DateTime.UtcNow.AddMinutes(11)));
        Assert.Equal(("Paused", 1), await Do((db, _) => db.Campaigns.AsNoTracking().Where(c => c.Id == id).Select(c => new ValueTuple<string, int>(c.Status, c.SentCount)).SingleAsync()));

        Assert.True(await Do(async (_, svc) => (await svc.ExecuteCampaignAsync(id)).ok));
        Assert.Single(await Sent(id), x => x == first);
    }

    [Fact]
    public async Task ChannelWithoutProvider_IsNeverShownAsSent()
    {
        var id = await Add("Scheduled");
        await CampaignScheduler.RunDueAsync(Scopes, Noon);
        var rows = await Do((db, _) => db.Notifications.AsNoTracking().Where(n => n.CampaignId == id && n.Status == NotiStatus.Sent).ToListAsync());
        Assert.NotEmpty(rows);
        Assert.All(rows, n => Assert.Equal("Chỉ lưu, chưa gửi", Ui.Stat(n).text));
    }
}
