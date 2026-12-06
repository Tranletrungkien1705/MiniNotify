using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MiniNotify.Data;
using MiniNotify.Models;

namespace MiniNotify.Services;

public record SendResult(bool ok, string msg, int id, string status);
public record BatchSendResult(int total, int sent, int failed, List<int> ids);
public record NotifyDash(int Total, int Sent, int Delivered, int Failed, Dictionary<Channel, int> ByChannel, List<Notification> Recent);

public interface INotifyService
{
    Task<List<Template>> TemplatesAsync();
    Task<Template?> GetTemplateAsync(int id);
    Task<(bool ok, string msg, int id)> SaveTemplateAsync(Template t);
    Task<List<Notification>> NotificationsAsync(NotiStatus? status, Channel? channel);
    Task<Notification?> GetNotificationAsync(int id);
    Task<SendResult> SendByTemplateAsync(string code, string to, Dictionary<string, string> data);
    Task<SendResult> SendDirectAsync(Channel channel, string to, string subject, string body);
    Task<BatchSendResult> SendBatchAsync(string? templateCode, Channel channel, List<string> recipients, string subject, string body, Dictionary<string, string>? data);
    Task<(bool ok, string msg)> RetryAsync(int id);
    Task<(bool ok, string msg)> MarkDeliveredAsync(int id);
    Task<NotifyDash> DashboardAsync();
    string Render(string tpl, Dictionary<string, string> data);
    bool IsSafeWebhookUrl(string url, out string? reason);
}

public class NotifyService(AppDbContext db) : INotifyService
{
    private static readonly Regex Ph = new(@"\{\{\s*(\w+)\s*\}\}", RegexOptions.Compiled);
    private static readonly Regex EmailRx = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);

    public Task<List<Template>> TemplatesAsync() => db.Templates.OrderBy(t => t.Channel).ThenBy(t => t.Name).ToListAsync();
    public Task<Template?> GetTemplateAsync(int id) => db.Templates.FirstOrDefaultAsync(t => t.Id == id);

    public async Task<(bool ok, string msg, int id)> SaveTemplateAsync(Template t)
    {
        if (string.IsNullOrWhiteSpace(t.Name)) return (false, "Cần tên mẫu.", 0);
        if (string.IsNullOrWhiteSpace(t.Code)) t.Code = "TPL" + (await db.Templates.CountAsync() + 1).ToString("D3");
        if (t.Id == 0)
        {
            if (await db.Templates.AnyAsync(x => x.Code == t.Code)) return (false, "Mã mẫu đã tồn tại.", 0);
            db.Templates.Add(t);
        }
        else
        {
            var ex = await db.Templates.FirstOrDefaultAsync(x => x.Id == t.Id);
            if (ex == null) return (false, "Không tìm thấy mẫu.", 0);
            ex.Name = t.Name; ex.Channel = t.Channel; ex.Subject = t.Subject; ex.Body = t.Body; ex.Active = t.Active;
        }
        await db.SaveChangesAsync();
        return (true, "Đã lưu mẫu.", t.Id);
    }

    public Task<List<Notification>> NotificationsAsync(NotiStatus? status, Channel? channel)
    {
        var q = db.Notifications.AsQueryable();
        if (status.HasValue) q = q.Where(n => n.Status == status.Value);
        if (channel.HasValue) q = q.Where(n => n.Channel == channel.Value);
        return q.OrderByDescending(n => n.Id).Take(500).ToListAsync();
    }

    public Task<Notification?> GetNotificationAsync(int id) => db.Notifications.FirstOrDefaultAsync(n => n.Id == id);

    public async Task<SendResult> SendByTemplateAsync(string code, string to, Dictionary<string, string> data)
    {
        var t = await db.Templates.FirstOrDefaultAsync(x => x.Code == (code ?? "").Trim());
        if (t == null) return new(false, "Không tìm thấy mẫu.", 0, "");
        if (!t.Active) return new(false, "Mẫu đang tắt.", 0, "");
        var subject = Render(t.Subject, data);
        var body = Render(t.Body, data);
        return await CreateAndSendAsync(t.Channel, to, subject, body, t.Id, t.Name);
    }

    public async Task<SendResult> SendDirectAsync(Channel channel, string to, string subject, string body)
    {
        if (!Enum.IsDefined(channel)) return new(false, "Kênh gửi không hợp lệ.", 0, "Failed");
        return await CreateAndSendAsync(channel, to, subject, body, null, null);
    }

    public async Task<BatchSendResult> SendBatchAsync(string? templateCode, Channel channel, List<string> recipients, string subject, string body, Dictionary<string, string>? data)
    {
        var list = (recipients ?? new()).Select(r => (r ?? "").Trim()).Where(r => !string.IsNullOrEmpty(r)).Distinct().Take(200).ToList();
        int sent = 0, failed = 0;
        var ids = new List<int>();
        foreach (var to in list)
        {
            var r = !string.IsNullOrWhiteSpace(templateCode)
                ? await SendByTemplateAsync(templateCode, to, data ?? new())
                : await SendDirectAsync(channel, to, subject, body);
            if (r.id > 0) ids.Add(r.id);
            if (r.ok) sent++; else failed++;
        }
        return new(list.Count, sent, failed, ids);
    }

    private async Task<SendResult> CreateAndSendAsync(Channel channel, string to, string subject, string body, int? tplId, string? tplName)
    {
        var n = new Notification { Channel = channel, ToAddress = (to ?? "").Trim(), Subject = subject ?? "", Body = body ?? "", TemplateId = tplId, TemplateName = tplName, Status = NotiStatus.Queued };
        db.Notifications.Add(n);
        await db.SaveChangesAsync();
        Dispatch(n, "Gửi lần đầu");
        await db.SaveChangesAsync();
        return new(n.Status != NotiStatus.Failed, n.Status == NotiStatus.Failed ? n.Error ?? "Gửi thất bại" : "Đã gửi.", n.Id, n.Status.ToString());
    }

    // Mô phỏng nhà cung cấp: validate địa chỉ / URL SSRF-safe theo kênh → Sent / Failed + ghi nhật ký thử lại.
    private void Dispatch(Notification n, string action)
    {
        n.Provider = n.Channel switch
        {
            Channel.Email => "SMTP",
            Channel.Sms => "SMSBrand",
            Channel.Zalo => "ZaloOA",
            Channel.Push => "FCM",
            Channel.Webhook => "WebhookHTTP",
            _ => "?"
        };
        string? err = n.Channel switch
        {
            Channel.Email => EmailRx.IsMatch(n.ToAddress) ? null : "Địa chỉ email không hợp lệ",
            Channel.Sms or Channel.Zalo => IsPhone(n.ToAddress) ? null : "Số điện thoại không hợp lệ",
            Channel.Push => string.IsNullOrWhiteSpace(n.ToAddress) ? "Thiếu device token" : null,
            Channel.Webhook => IsSafeWebhookUrl(n.ToAddress, out var why) ? null : why,
            _ => "Kênh không hỗ trợ"
        };
        if (string.IsNullOrEmpty(n.Body)) err ??= "Nội dung rỗng";
        if (err == null)
        {
            n.Status = NotiStatus.Sent; n.ResultCode = "200"; n.SentAt = DateTime.UtcNow; n.Error = null;
            AppendLog(n, action, "Sent", "200", $"{n.Provider} đã tiếp nhận");
        }
        else
        {
            n.Status = NotiStatus.Failed; n.ResultCode = "400"; n.Error = err;
            AppendLog(n, action, "Failed", "400", err);
        }
    }

    public async Task<(bool ok, string msg)> RetryAsync(int id)
    {
        var n = await db.Notifications.FirstOrDefaultAsync(x => x.Id == id);
        if (n == null) return (false, "Không tìm thấy.");
        if (n.Status != NotiStatus.Failed) return (false, "Chỉ gửi lại được thông báo thất bại.");
        n.RetryCount++;
        Dispatch(n, $"Gửi lại lần #{n.RetryCount}");
        await db.SaveChangesAsync();
        return n.Status != NotiStatus.Failed ? (true, "Đã gửi lại thành công.") : (false, "Gửi lại vẫn thất bại: " + n.Error);
    }

    public async Task<(bool ok, string msg)> MarkDeliveredAsync(int id)
    {
        var n = await db.Notifications.FirstOrDefaultAsync(x => x.Id == id);
        if (n == null) return (false, "Không tìm thấy.");
        if (n.Status != NotiStatus.Sent) return (false, "Chỉ xác nhận nhận với thông báo đã gửi.");
        n.Status = NotiStatus.Delivered; n.DeliveredAt = DateTime.UtcNow;
        AppendLog(n, "Xác nhận nhận", "Delivered", "200", "Đã giao đến thiết bị người nhận");
        await db.SaveChangesAsync();
        return (true, "Đã xác nhận đến người nhận.");
    }

    public bool IsSafeWebhookUrl(string url, out string? reason)
    {
        reason = null;
        if (!Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out var uri))
        { reason = "URL webhook không hợp lệ."; return false; }
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        { reason = "Webhook chỉ hỗ trợ giao thức HTTP/HTTPS."; return false; }

        var host = uri.DnsSafeHost.ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(host) || host == "localhost" || host.EndsWith(".local") || host.EndsWith(".internal") || host == "metadata.google.internal")
        { reason = "Từ chối webhook nội bộ (SSRF guard)."; return false; }

        if (IPAddress.TryParse(host, out var literalIp))
        {
            if (IsPrivateOrReservedIp(literalIp))
            { reason = "Từ chối IP nội bộ / metadata (SSRF guard)."; return false; }
            return true;
        }

        try
        {
            var ips = Dns.GetHostAddresses(host);
            if (ips.Any(IsPrivateOrReservedIp))
            { reason = "Tên miền trỏ về IP nội bộ (SSRF guard)."; return false; }
        }
        catch (SocketException)
        {
            // Cho phép các domain hợp lệ trong môi trường test/offline trừ khi bị chặn danh sách nội bộ ở trên.
        }
        return true;
    }

    private static bool IsPrivateOrReservedIp(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.IPv6Loopback))
            return true;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            if (b[0] == 10 || b[0] == 127 || b[0] == 0) return true;
            if (b[0] == 169 && b[1] == 254) return true;
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
            if (b[0] == 192 && b[1] == 168) return true;
            if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return true;
        }
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = ip.GetAddressBytes();
            if ((b[0] & 0xfe) == 0xfc || ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal) return true;
        }
        return false;
    }

    private static void AppendLog(Notification n, string action, string status, string code, string detail)
    {
        List<Dictionary<string, string>> list;
        try { list = JsonSerializer.Deserialize<List<Dictionary<string, string>>>(n.RetryLogsJson) ?? new(); }
        catch (JsonException) { list = new(); }
        list.Add(new()
        {
            ["at"] = DateTime.UtcNow.ToString("O"),
            ["action"] = action,
            ["status"] = status,
            ["code"] = code,
            ["detail"] = detail
        });
        n.RetryLogsJson = JsonSerializer.Serialize(list);
    }

    public async Task<NotifyDash> DashboardAsync()
    {
        var all = await db.Notifications.ToListAsync();
        return new NotifyDash(
            all.Count,
            all.Count(n => n.Status == NotiStatus.Sent),
            all.Count(n => n.Status == NotiStatus.Delivered),
            all.Count(n => n.Status == NotiStatus.Failed),
            all.GroupBy(n => n.Channel).ToDictionary(g => g.Key, g => g.Count()),
            all.OrderByDescending(n => n.Id).Take(8).ToList());
    }

    public string Render(string tpl, Dictionary<string, string> data) =>
        Ph.Replace(tpl ?? "", m => data != null && data.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);

    private static bool IsPhone(string s)
    {
        var d = new string((s ?? "").Where(char.IsDigit).ToArray());
        return d.Length is >= 9 and <= 11;
    }
}
