using Microsoft.EntityFrameworkCore;
using MiniNotify.Data;
using MiniNotify.Models;

namespace MiniNotify.Services;

/// <summary>Chạy chiến dịch đã hẹn khi tới giờ. Quá hẹn hơn 12 giờ thì không tự phát, người dùng tự quyết.</summary>
public sealed class CampaignScheduler(IServiceScopeFactory scopes, ILogger<CampaignScheduler> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try { await ReleaseAbandonedAsync(scopes, DateTime.UtcNow, ct); await RunDueAsync(scopes, NotifyService.VnNow(), ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Chưa chạy được chiến dịch đến hẹn."); }
        }
    }

    /// <summary>
    /// Tiến trình chết giữa chừng để lại chiến dịch "đang chạy" mà không có tin mới. Chuyển sang tạm dừng để người dùng chạy tiếp:
    /// ai đã có tin thì được bỏ qua, và nếu bên kia chỉ chậm chứ chưa chết thì nó cũng tự dừng khi thấy trạng thái này.
    /// </summary>
    public static async Task<int> ReleaseAbandonedAsync(IServiceScopeFactory scopes, DateTime utcNow, CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var before = utcNow.AddMinutes(-15);
        return await db.Campaigns.IgnoreQueryFilters()
            .Where(c => c.Status == "Running" && c.StartedAt < before
                && !db.Notifications.IgnoreQueryFilters().Any(n => n.CampaignId == c.Id && n.CreatedAt >= before))
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.Status, "Paused")
                .SetProperty(c => c.SentCount, c => db.Notifications.IgnoreQueryFilters().Count(n => n.CampaignId == c.Id && (n.Status == NotiStatus.Sent || n.Status == NotiStatus.Delivered)))
                .SetProperty(c => c.FailedCount, c => db.Notifications.IgnoreQueryFilters().Count(n => n.CampaignId == c.Id && n.Status == NotiStatus.Failed)), ct);
    }

    public static async Task<int> RunDueAsync(IServiceScopeFactory scopes, DateTime vnNow, CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var from = vnNow.AddHours(-12);
        var due = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Campaigns.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.Status == "Scheduled" && c.ScheduledAt <= vnNow && c.ScheduledAt > from)
            .Select(c => new { c.Id, c.OrgId, c.RespectQuietHours }).ToListAsync(ct);
        var ran = 0;
        foreach (var c in due.Where(c => !c.RespectQuietHours || !NotifyService.InQuietHours(vnNow)))
        {
            using var one = scopes.CreateScope();
            one.ServiceProvider.GetRequiredService<ITenantContext>().OrgId = c.OrgId; // đặt trước khi mở DbContext
            if ((await one.ServiceProvider.GetRequiredService<INotifyService>().ExecuteCampaignAsync(c.Id, scheduledOnly: true)).ok) ran++;
        }
        return ran;
    }
}
