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
public record PagedResult<T>(List<T> Items, int TotalCount, int Page, int PageSize, int TotalPages);

public record MessageAnalysis(
    string Encoding,
    int CharCount,
    int Segments,
    int SingleSegmentLimit,
    int ConcatSegmentLimit,
    decimal EstimatedCostVnd);

public record TemplatePreviewResult(
    string RenderedSubject,
    string RenderedBody,
    List<string> Variables,
    string Encoding,
    int CharCount,
    int Segments,
    int SingleSegmentLimit,
    int ConcatSegmentLimit,
    decimal EstimatedCostVnd);

public sealed record SmartSendRequest(
    string? EventType,
    string? TemplateCode,
    Channel? PreferredChannel,
    string? To,
    Dictionary<string, string>? Targets,
    string? Subject,
    string? Body,
    Dictionary<string, string>? Data,
    bool SimulatePrimaryFail = false,
    string? SimulatedErrorCode = null);

public sealed record SmartAttemptLog(string Channel, string Provider, string ToAddress, string Status, string Code, string Detail, decimal CostVnd);

public sealed record SmartSendResult(
    bool Ok,
    string Msg,
    int PrimaryId,
    int FinalId,
    string FinalChannel,
    string FinalStatus,
    bool FallbackUsed,
    string? RuleCode,
    decimal TotalCostVnd,
    List<SmartAttemptLog> Attempts);

public sealed record BulkDlqResult(int Total, int Succeeded, int Failed, List<int> SucceededIds);

public interface INotifyService
{
    Task<List<Template>> TemplatesAsync();
    Task<Template?> GetTemplateAsync(int id);
    Task<(bool ok, string msg, int id)> SaveTemplateAsync(Template t);
    Task<(bool ok, string msg)> DeleteTemplateAsync(int id);
    Task<List<TemplateVersion>> TemplateVersionsAsync(int templateId);
    Task<(bool ok, string msg)> PublishTemplateVersionAsync(int templateId, int versionId, string? actor = null);
    Task<TemplatePreviewResult> PreviewTemplateAsync(int? id, Channel channel, string? subject, string? body, Dictionary<string, string>? data);

    Task<List<Notification>> NotificationsAsync(NotiStatus? status, Channel? channel);
    Task<Notification?> GetNotificationAsync(int id);
    Task<(bool ok, string msg)> DeleteNotificationAsync(int id);

    Task<SendResult> SendByTemplateAsync(string code, string to, Dictionary<string, string> data);
    Task<SendResult> SendDirectAsync(Channel channel, string to, string subject, string body);
    Task<BatchSendResult> SendBatchAsync(string? templateCode, Channel channel, List<string> recipients, string subject, string body, Dictionary<string, string>? data);
    Task<SmartSendResult> SendSmartAsync(SmartSendRequest req);

    Task<(bool ok, string msg)> RetryAsync(int id);
    Task<(bool ok, string msg)> MarkDeliveredAsync(int id);

    // Dead-Letter Queue (DLQ)
    Task<List<Notification>> DlqNotificationsAsync(Channel? channel, string? q, bool includeResolved = false);
    Task<(bool ok, string msg)> RequeueDlqAsync(int id, Channel? channel, string? toAddress, string? subject, string? body);
    Task<BulkDlqResult> BulkRetryDlqAsync(List<int> ids);
    Task<(bool ok, string msg)> ResolveDlqAsync(int id, string? note);

    // Routing Rules
    Task<List<RoutingRule>> RoutingRulesAsync();
    Task<(bool ok, string msg, int id)> SaveRoutingRuleAsync(RoutingRule r);
    Task<(bool ok, string msg)> DeleteRoutingRuleAsync(int id);

    // Orgs
    Task<List<Org>> OrgsAsync();
    Task<(bool ok, string msg, Org? org)> CreateOrgAsync(Org o);
    Task<(bool ok, string msg, Org? org)> UpdateOrgAsync(Guid id, Org o);
    Task<(bool ok, string msg)> DeleteOrgAsync(Guid id);
    Task<(bool ok, string msg, Org? org)> RotateOrgKeyAsync(Guid id);

    // Dashboard & BI
    Task<NotifyDash> DashboardAsync();
    Task<NotifyBiReport> NotifyBiAsync();

    string Render(string tpl, Dictionary<string, string> data);
    bool IsSafeWebhookUrl(string url, out string? reason);
}

public sealed record BiChannelRow(
    string Channel,
    int Total,
    int Sent,
    int Delivered,
    int Failed,
    int Dlq,
    double DeliveryRatePct,
    double ConfirmedRatePct,
    int TotalSegments,
    decimal TotalCostVnd,
    decimal AvgCostVnd);

public sealed record BiErrorReasonRow(string Code, string Reason, string Channel, int Count);
public sealed record BiTemplateRow(string Code, string Name, string Channel, int Volume, int Delivered, int Failed, double DeliveryRatePct, decimal TotalCostVnd);

public sealed record NotifyBiReport(
    int Total,
    int Sent,
    int Delivered,
    int Failed,
    int Queued,
    int DlqActiveCount,
    int DlqResolvedCount,
    double AcceptanceRatePct,
    double ConfirmedDeliveryRatePct,
    int FallbackCount,
    int FallbackDeliveredCount,
    double FallbackRescueRatePct,
    decimal TotalCostVnd,
    decimal AvgCostVnd,
    decimal SmsZnsCostVnd,
    decimal EmailOtherCostVnd,
    decimal ZnsSavingsVnd,
    int SmsZnsCount,
    int EmailOtherCount,
    List<BiChannelRow> ByChannel,
    List<BiErrorReasonRow> ErrorReasons,
    List<BiTemplateRow> TopTemplates);

public class NotifyService(AppDbContext db, ITenantContext? tenant = null) : INotifyService
{
    private static readonly Regex Ph = new(@"\{\{\s*(\w+)\s*\}\}", RegexOptions.Compiled);
    private static readonly Regex EmailRx = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);

    private const string Gsm7ExtendedChars =
        "@£$¥èéùìòÇ\nØø\rÅåΔ_ΦΓΛΩΠΨΣΘΞ\x1BÆæßÉ !\"#¤%&'()*+,-./0123456789:;<=>?¡ABCDEFGHIJKLMNOPQRSTUVWXYZÄÖÑÜ§¿abcdefghijklmnopqrstuvwxyzäöñüà^{}\\[~]|€";

    public static int NormalizePageSize(int? size) => size is 15 or 25 or 50 ? size.Value : 15;

    public static PagedResult<T> Paginate<T>(IReadOnlyList<T> all, int page, int pageSize)
    {
        var ps = NormalizePageSize(pageSize);
        var total = all.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)ps));
        var p = Math.Clamp(page, 1, totalPages);
        var items = all.Skip((p - 1) * ps).Take(ps).ToList();
        return new PagedResult<T>(items, total, p, ps, totalPages);
    }

    public static MessageAnalysis AnalyzeMessage(Channel channel, string? body)
    {
        var text = body ?? "";
        var len = text.Length;
        bool isGsm7 = IsGsm7(text);
        int singleLimit = isGsm7 ? 160 : 70;
        int concatLimit = isGsm7 ? 153 : 67;
        string encoding = channel == Channel.Sms
            ? (isGsm7 ? "GSM-7 (Không dấu)" : "UCS-2 (Unicode)")
            : (isGsm7 ? "UTF-8 / ASCII" : "UTF-8 (Unicode)");

        int segments = channel == Channel.Sms
            ? (len <= 0 ? 1 : len <= singleLimit ? 1 : (int)Math.Ceiling(len / (double)concatLimit))
            : 1;

        decimal unitPrice = channel switch
        {
            Channel.Sms => isGsm7 ? 750m : 850m,
            Channel.Zalo => 220m,
            Channel.Email => 25m,
            Channel.Push => 0m,
            Channel.Webhook => 0m,
            _ => 0m
        };

        return new MessageAnalysis(encoding, len, segments, singleLimit, concatLimit, segments * unitPrice);
    }

    private static bool IsGsm7(string text)
    {
        foreach (var ch in text)
        {
            if (Gsm7ExtendedChars.IndexOf(ch) < 0) return false;
        }
        return true;
    }

    // ── Templates & Versioning ──────────────────────────────────────────────
    public Task<List<Template>> TemplatesAsync() => db.Templates.OrderBy(t => t.Channel).ThenBy(t => t.Name).ToListAsync();
    public Task<Template?> GetTemplateAsync(int id) => db.Templates.FirstOrDefaultAsync(t => t.Id == id);

    public async Task<(bool ok, string msg, int id)> SaveTemplateAsync(Template t)
    {
        if (string.IsNullOrWhiteSpace(t.Name)) return (false, "Cần tên mẫu.", 0);
        if (string.IsNullOrWhiteSpace(t.Code)) t.Code = "TPL" + (await db.Templates.CountAsync() + 1).ToString("D3");
        t.Code = t.Code.Trim();
        t.Name = t.Name.Trim();
        t.Category = string.IsNullOrWhiteSpace(t.Category) ? "Transactional" : t.Category.Trim();
        t.ApprovalStatus = string.IsNullOrWhiteSpace(t.ApprovalStatus) ? "Active" : t.ApprovalStatus.Trim();
        t.SampleDataJson = string.IsNullOrWhiteSpace(t.SampleDataJson) ? "{}" : t.SampleDataJson.Trim();

        if (t.Id == 0)
        {
            if (await db.Templates.AnyAsync(x => x.Code == t.Code)) return (false, "Mã mẫu đã tồn tại.", 0);
            t.Version = Math.Max(1, t.Version);
            t.UpdatedAt = DateTime.UtcNow;
            db.Templates.Add(t);
            await db.SaveChangesAsync();

            db.TemplateVersions.Add(new TemplateVersion
            {
                OrgId = t.OrgId,
                TemplateId = t.Id,
                Version = t.Version,
                Subject = t.Subject,
                Body = t.Body,
                ChangeNote = "Khởi tạo mẫu mới",
                ChangedBy = "Operator",
                IsPublished = true
            });
            await db.SaveChangesAsync();
            return (true, "Đã tạo mẫu và lưu phiên bản v1.", t.Id);
        }

        var ex = await db.Templates.FirstOrDefaultAsync(x => x.Id == t.Id);
        if (ex == null) return (false, "Không tìm thấy mẫu.", 0);

        bool contentChanged = ex.Subject != t.Subject || ex.Body != t.Body;
        ex.Name = t.Name;
        ex.Channel = t.Channel;
        ex.Category = t.Category;
        ex.Subject = t.Subject;
        ex.Body = t.Body;
        ex.ExternalTemplateId = t.ExternalTemplateId;
        ex.SampleDataJson = t.SampleDataJson;
        ex.ApprovalStatus = t.ApprovalStatus;
        ex.Active = t.Active;
        ex.UpdatedAt = DateTime.UtcNow;

        if (contentChanged)
        {
            var prevMax = await db.TemplateVersions
                .Where(v => v.TemplateId == ex.Id)
                .Select(v => (int?)v.Version)
                .MaxAsync() ?? ex.Version;
            ex.Version = Math.Max(ex.Version, prevMax) + 1;
            db.TemplateVersions.Add(new TemplateVersion
            {
                OrgId = ex.OrgId,
                TemplateId = ex.Id,
                Version = ex.Version,
                Subject = ex.Subject,
                Body = ex.Body,
                ChangeNote = "Cập nhật nội dung mẫu",
                ChangedBy = "Operator",
                IsPublished = true
            });
        }

        await db.SaveChangesAsync();
        return (true, contentChanged ? $"Đã lưu mẫu (phiên bản v{ex.Version})." : "Đã cập nhật mẫu.", ex.Id);
    }

    public async Task<(bool ok, string msg)> DeleteTemplateAsync(int id)
    {
        var ex = await db.Templates.FirstOrDefaultAsync(x => x.Id == id);
        if (ex == null) return (false, "Không tìm thấy mẫu.");
        var versions = await db.TemplateVersions.Where(v => v.TemplateId == id).ToListAsync();
        if (versions.Count > 0) db.TemplateVersions.RemoveRange(versions);
        db.Templates.Remove(ex);
        await db.SaveChangesAsync();
        return (true, $"Đã xóa mẫu {ex.Code}.");
    }

    public Task<List<TemplateVersion>> TemplateVersionsAsync(int templateId) =>
        db.TemplateVersions.Where(v => v.TemplateId == templateId).OrderByDescending(v => v.Version).ToListAsync();

    public async Task<(bool ok, string msg)> PublishTemplateVersionAsync(int templateId, int versionId, string? actor = null)
    {
        var tpl = await db.Templates.FirstOrDefaultAsync(t => t.Id == templateId);
        if (tpl == null) return (false, "Không tìm thấy mẫu.");
        var ver = await db.TemplateVersions.FirstOrDefaultAsync(v => v.Id == versionId && v.TemplateId == templateId);
        if (ver == null) return (false, "Không tìm thấy phiên bản mẫu.");

        var allVers = await db.TemplateVersions.Where(v => v.TemplateId == templateId).ToListAsync();
        foreach (var v in allVers) v.IsPublished = v.Id == ver.Id;

        tpl.Subject = ver.Subject;
        tpl.Body = ver.Body;
        tpl.Version = ver.Version;
        tpl.ApprovalStatus = "Active";
        tpl.Active = true;
        tpl.UpdatedAt = DateTime.UtcNow;

        await db.SaveChangesAsync();
        return (true, $"Đã kích hoạt phiên bản v{ver.Version} cho mẫu {tpl.Code}.");
    }

    public async Task<TemplatePreviewResult> PreviewTemplateAsync(int? id, Channel channel, string? subject, string? body, Dictionary<string, string>? data)
    {
        string subj = subject ?? "";
        string bd = body ?? "";
        Channel ch = channel;
        var mergedData = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (id is > 0)
        {
            var tpl = await db.Templates.FirstOrDefaultAsync(t => t.Id == id.Value);
            if (tpl != null)
            {
                ch = tpl.Channel;
                if (string.IsNullOrWhiteSpace(subj)) subj = tpl.Subject;
                if (string.IsNullOrWhiteSpace(bd)) bd = tpl.Body;
                try
                {
                    var sample = JsonSerializer.Deserialize<Dictionary<string, string>>(tpl.SampleDataJson);
                    if (sample != null)
                        foreach (var kv in sample) mergedData[kv.Key] = kv.Value;
                }
                catch { /* bỏ qua JSON mẫu lỗi */ }
            }
        }

        if (data != null)
            foreach (var kv in data) mergedData[kv.Key] = kv.Value;

        var vars = Ph.Matches($"{subj} {bd}")
            .Select(m => m.Groups[1].Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var renderedSubject = Render(subj, mergedData);
        var renderedBody = Render(bd, mergedData);
        var analysis = AnalyzeMessage(ch, renderedBody);

        return new TemplatePreviewResult(
            renderedSubject,
            renderedBody,
            vars,
            analysis.Encoding,
            analysis.CharCount,
            analysis.Segments,
            analysis.SingleSegmentLimit,
            analysis.ConcatSegmentLimit,
            analysis.EstimatedCostVnd);
    }

    // ── Notifications ───────────────────────────────────────────────────────
    public Task<List<Notification>> NotificationsAsync(NotiStatus? status, Channel? channel)
    {
        var q = db.Notifications.AsQueryable();
        if (status.HasValue) q = q.Where(n => n.Status == status.Value);
        if (channel.HasValue) q = q.Where(n => n.Channel == channel.Value);
        return q.OrderByDescending(n => n.Id).Take(500).ToListAsync();
    }

    public Task<Notification?> GetNotificationAsync(int id) => db.Notifications.FirstOrDefaultAsync(n => n.Id == id);

    public async Task<(bool ok, string msg)> DeleteNotificationAsync(int id)
    {
        var n = await db.Notifications.FirstOrDefaultAsync(x => x.Id == id);
        if (n == null) return (false, "Không tìm thấy thông báo.");
        db.Notifications.Remove(n);
        await db.SaveChangesAsync();
        return (true, $"Đã xóa nhật ký #{id}.");
    }

    public async Task<SendResult> SendByTemplateAsync(string code, string to, Dictionary<string, string> data)
    {
        var t = await db.Templates.FirstOrDefaultAsync(x => x.Code == (code ?? "").Trim());
        if (t == null) return new(false, "Không tìm thấy mẫu.", 0, "");
        if (!t.Active) return new(false, "Mẫu đang tắt.", 0, "");
        var subject = Render(t.Subject, data);
        var body = Render(t.Body, data);
        return await CreateAndSendAsync(t.Channel, to, subject, body, t.Id, t.Name, t.Version, null, t.Category == "OTP" ? "P0_OTP" : "Normal");
    }

    public async Task<SendResult> SendDirectAsync(Channel channel, string to, string subject, string body)
    {
        if (!Enum.IsDefined(channel)) return new(false, "Kênh gửi không hợp lệ.", 0, "Failed");
        return await CreateAndSendAsync(channel, to, subject, body, null, null, 1, null, "Normal");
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

    // ── Smart Omnichannel Routing & Auto-Fallback (ZNS -> SMS -> Email) ──────
    public async Task<SmartSendResult> SendSmartAsync(SmartSendRequest req)
    {
        var eventType = (req.EventType ?? "").Trim();
        RoutingRule? rule = null;
        if (!string.IsNullOrWhiteSpace(eventType))
        {
            rule = await db.RoutingRules
                .Where(r => r.Active && (r.EventType == eventType || r.EventType == "*"))
                .OrderBy(r => r.EventType == eventType ? 0 : 1)
                .ThenBy(r => r.Priority)
                .FirstOrDefaultAsync();
        }

        Template? primaryTpl = null;
        if (!string.IsNullOrWhiteSpace(req.TemplateCode))
            primaryTpl = await db.Templates.FirstOrDefaultAsync(t => t.Code == req.TemplateCode.Trim() && t.Active);

        var chain = ParseFallbackChain(rule?.FallbackChain, req.PreferredChannel ?? primaryTpl?.Channel ?? rule?.PrimaryChannel ?? Channel.Zalo);
        var data = req.Data ?? new();

        string baseSubject = primaryTpl != null ? Render(primaryTpl.Subject, data) : (req.Subject ?? "");
        string baseBody = primaryTpl != null ? Render(primaryTpl.Body, data) : (req.Body ?? "");
        if (string.IsNullOrWhiteSpace(baseBody))
            baseBody = "Thông báo vận hành từ MiniNotify Hub.";

        var attempts = new List<SmartAttemptLog>();
        int primaryId = 0;
        int finalId = 0;
        Channel finalChannel = chain[0];
        NotiStatus finalStatus = NotiStatus.Failed;
        bool fallbackUsed = false;
        decimal totalCost = 0m;
        Notification? primaryNotif = null;

        for (int idx = 0; idx < chain.Count; idx++)
        {
            var ch = chain[idx];
            var targetTo = ResolveTargetForChannel(ch, req.To, req.Targets);

            string subj = baseSubject;
            string body = baseBody;
            int? tplId = idx == 0 ? primaryTpl?.Id : null;
            string? tplName = idx == 0 ? primaryTpl?.Name : null;
            int tplVer = idx == 0 ? (primaryTpl?.Version ?? 1) : 1;

            if (idx > 0 && !string.IsNullOrWhiteSpace(rule?.FallbackTemplateCode))
            {
                var fbTpl = await db.Templates.FirstOrDefaultAsync(t => t.Code == rule.FallbackTemplateCode && t.Active && t.Channel == ch);
                if (fbTpl != null)
                {
                    tplId = fbTpl.Id;
                    tplName = fbTpl.Name;
                    tplVer = fbTpl.Version;
                    subj = Render(fbTpl.Subject, data);
                    body = Render(fbTpl.Body, data);
                }
            }

            var analysis = AnalyzeMessage(ch, body);
            var n = new Notification
            {
                TemplateId = tplId,
                TemplateName = tplName,
                TemplateVersion = tplVer,
                EventType = string.IsNullOrWhiteSpace(eventType) ? "SMART_ROUTING" : eventType,
                Priority = eventType == "OTP" ? "P0_OTP" : "P1_High",
                Channel = ch,
                ToAddress = targetTo,
                Subject = subj,
                Body = body,
                Status = NotiStatus.Queued,
                MaxRetries = rule?.MaxRetries ?? 2,
                SegmentsCount = analysis.Segments,
                FallbackUsed = idx > 0,
                FallbackFromChannel = idx > 0 ? chain[0] : null,
                ParentNotificationId = idx > 0 && primaryId > 0 ? primaryId : null
            };
            db.Notifications.Add(n);
            await db.SaveChangesAsync();

            if (idx == 0)
            {
                primaryId = n.Id;
                primaryNotif = n;
            }

            bool forceFail = idx == 0 && req.SimulatePrimaryFail;
            if (forceFail)
            {
                var simCode = string.IsNullOrWhiteSpace(req.SimulatedErrorCode) ? (ch == Channel.Zalo ? "-124" : "504") : req.SimulatedErrorCode.Trim();
                var simReason = simCode == "-124"
                    ? "Zalo OA (-124): Thuê bao chưa kích hoạt Zalo cá nhân — kích hoạt Auto-Fallback"
                    : $"Nhà cung cấp {ProviderFor(ch)} lỗi {simCode} — kích hoạt Auto-Fallback";
                n.Provider = ProviderFor(ch);
                n.Status = NotiStatus.Failed;
                n.ResultCode = simCode;
                n.Error = simReason;
                n.UnitCostVnd = 0m;
                n.IsDeadLetter = chain.Count == 1;
                n.DlqReason = chain.Count == 1 ? simReason : null;
                AppendLog(n, $"Smart Route #{idx + 1} ({ch})", "Failed", simCode, simReason);
                await db.SaveChangesAsync();
                attempts.Add(new SmartAttemptLog(Ui.Chan(ch).text, n.Provider, targetTo, "Failed", simCode, simReason, 0m));
                continue;
            }

            Dispatch(n, idx == 0 ? "Smart Route (Kênh chính)" : $"Auto-Fallback từ {Ui.Chan(chain[0]).text}");
            if (n.Status == NotiStatus.Sent)
            {
                n.UnitCostVnd = analysis.EstimatedCostVnd;
                totalCost += n.UnitCostVnd;
                if (idx > 0 && primaryNotif != null)
                {
                    fallbackUsed = true;
                    primaryNotif.IsDeadLetter = false;
                    primaryNotif.DlqReason = $"Đã chuyển kênh dự phòng sang {Ui.Chan(ch).text} (#{n.Id})";
                    AppendLog(primaryNotif, "Auto-Fallback hoàn tất", "Rerouted", "200", $"Đã phát thành công qua {Ui.Chan(ch).text} (#{n.Id})");
                }
                await db.SaveChangesAsync();

                finalId = n.Id;
                finalChannel = ch;
                finalStatus = n.Status;
                attempts.Add(new SmartAttemptLog(Ui.Chan(ch).text, n.Provider ?? "?", targetTo, n.Status.ToString(), n.ResultCode ?? "200", "Đã gửi thành công", n.UnitCostVnd));

                return new SmartSendResult(
                    true,
                    fallbackUsed
                        ? $"Kênh chính {Ui.Chan(chain[0]).text} thất bại → Auto-Fallback thành công qua {Ui.Chan(ch).text} (#{n.Id})."
                        : $"Đã gửi thành công qua kênh chính {Ui.Chan(ch).text} (#{n.Id}).",
                    primaryId,
                    finalId,
                    Ui.Chan(finalChannel).text,
                    finalStatus.ToString(),
                    fallbackUsed,
                    rule?.Code,
                    totalCost,
                    attempts);
            }
            else
            {
                n.IsDeadLetter = idx == chain.Count - 1;
                if (n.IsDeadLetter) n.DlqReason = n.Error ?? "Thất bại toàn chuỗi Fallback";
                await db.SaveChangesAsync();
                finalId = n.Id;
                finalChannel = ch;
                attempts.Add(new SmartAttemptLog(Ui.Chan(ch).text, n.Provider ?? "?", targetTo, "Failed", n.ResultCode ?? "400", n.Error ?? "Lỗi gửi", 0m));
            }
        }

        if (primaryNotif != null && !primaryNotif.IsDeadLetter)
        {
            primaryNotif.IsDeadLetter = true;
            primaryNotif.DlqReason = "Toàn bộ chuỗi Fallback thất bại — chuyển vào Dead-Letter Queue";
            await db.SaveChangesAsync();
        }

        return new SmartSendResult(
            false,
            $"Toàn bộ chuỗi định tuyến ({string.Join(" → ", chain.Select(c => Ui.Chan(c).text))}) đều thất bại. Đã đẩy vào DLQ.",
            primaryId,
            finalId,
            Ui.Chan(finalChannel).text,
            "Failed",
            chain.Count > 1,
            rule?.Code,
            totalCost,
            attempts);
    }

    private static List<Channel> ParseFallbackChain(string? chainText, Channel primary)
    {
        var list = new List<Channel> { primary };
        if (!string.IsNullOrWhiteSpace(chainText))
        {
            foreach (var part in chainText.Split(["->", ",", ">", "|"], StringSplitOptions.RemoveEmptyEntries))
            {
                var p = part.Trim();
                if (p.Equals("ZNS", StringComparison.OrdinalIgnoreCase)) p = "Zalo";
                if (Enum.TryParse<Channel>(p, true, out var ch) && !list.Contains(ch))
                    list.Add(ch);
            }
        }
        else
        {
            if (primary == Channel.Zalo) { list.Add(Channel.Sms); list.Add(Channel.Email); }
            else if (primary == Channel.Sms) { list.Add(Channel.Zalo); list.Add(Channel.Email); }
            else if (primary == Channel.Email) { list.Add(Channel.Zalo); list.Add(Channel.Sms); }
        }
        return list;
    }

    private static string ResolveTargetForChannel(Channel ch, string? fallbackTo, Dictionary<string, string>? targets)
    {
        if (targets != null)
        {
            var key = ch.ToString().ToLowerInvariant();
            if (targets.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v)) return v.Trim();
            if (ch is Channel.Sms or Channel.Zalo && targets.TryGetValue("phone", out var ph) && !string.IsNullOrWhiteSpace(ph)) return ph.Trim();
            if (ch == Channel.Zalo && targets.TryGetValue("zns", out var zv) && !string.IsNullOrWhiteSpace(zv)) return zv.Trim();
        }
        return (fallbackTo ?? "").Trim();
    }

    private async Task<SendResult> CreateAndSendAsync(Channel channel, string to, string subject, string body, int? tplId, string? tplName, int tplVersion, string? eventType, string priority)
    {
        var analysis = AnalyzeMessage(channel, body);
        var n = new Notification
        {
            Channel = channel,
            ToAddress = (to ?? "").Trim(),
            Subject = subject ?? "",
            Body = body ?? "",
            TemplateId = tplId,
            TemplateName = tplName,
            TemplateVersion = tplVersion,
            EventType = eventType,
            Priority = priority,
            SegmentsCount = analysis.Segments,
            Status = NotiStatus.Queued
        };
        db.Notifications.Add(n);
        await db.SaveChangesAsync();
        Dispatch(n, "Gửi lần đầu");
        if (n.Status == NotiStatus.Sent) n.UnitCostVnd = analysis.EstimatedCostVnd;
        await db.SaveChangesAsync();
        return new(n.Status != NotiStatus.Failed, n.Status == NotiStatus.Failed ? n.Error ?? "Gửi thất bại" : "Đã gửi.", n.Id, n.Status.ToString());
    }

    private static string ProviderFor(Channel c) => c switch
    {
        Channel.Email => "SMTP",
        Channel.Sms => "SMSBrand",
        Channel.Zalo => "ZaloOA",
        Channel.Push => "FCM",
        Channel.Webhook => "WebhookHTTP",
        _ => "?"
    };

    // Validate địa chỉ / URL SSRF-safe theo kênh → Sent / Failed + ghi nhật ký thử lại.
    private void Dispatch(Notification n, string action)
    {
        n.Provider = ProviderFor(n.Channel);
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
            var analysis = AnalyzeMessage(n.Channel, n.Body);
            n.SegmentsCount = analysis.Segments;
            n.UnitCostVnd = analysis.EstimatedCostVnd;
            n.Status = NotiStatus.Sent;
            n.ResultCode = "200";
            n.SentAt = DateTime.UtcNow;
            n.Error = null;
            n.IsDeadLetter = false;
            AppendLog(n, action, "Sent", "200", $"{n.Provider} đã tiếp nhận");
        }
        else
        {
            n.Status = NotiStatus.Failed;
            n.ResultCode = "400";
            n.Error = err;
            n.UnitCostVnd = 0m;
            if (n.RetryCount >= n.MaxRetries)
            {
                n.IsDeadLetter = true;
                n.DlqReason = err;
            }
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
        n.Status = NotiStatus.Delivered;
        n.DeliveredAt = DateTime.UtcNow;
        n.IsDeadLetter = false;
        AppendLog(n, "Xác nhận nhận", "Delivered", "200", "Đã giao đến thiết bị người nhận");
        await db.SaveChangesAsync();
        return (true, "Đã xác nhận đến người nhận.");
    }

    // ── Dead-Letter Queue (DLQ) ─────────────────────────────────────────────
    public async Task<List<Notification>> DlqNotificationsAsync(Channel? channel, string? q, bool includeResolved = false)
    {
        var query = db.Notifications.Where(n => n.IsDeadLetter || (n.Status == NotiStatus.Failed && n.DlqResolved));
        if (!includeResolved)
            query = query.Where(n => !n.DlqResolved);
        if (channel.HasValue)
            query = query.Where(n => n.Channel == channel.Value);

        var items = await query.OrderByDescending(n => n.Id).ToListAsync();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            items = items.Where(n =>
                n.ToAddress.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                n.Subject.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                n.Body.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (n.Error?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (n.DlqReason?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();
        }
        return items;
    }

    public async Task<(bool ok, string msg)> RequeueDlqAsync(int id, Channel? channel, string? toAddress, string? subject, string? body)
    {
        var n = await db.Notifications.FirstOrDefaultAsync(x => x.Id == id);
        if (n == null) return (false, "Không tìm thấy thông báo trong DLQ.");

        if (channel.HasValue && Enum.IsDefined(channel.Value)) n.Channel = channel.Value;
        if (toAddress != null) n.ToAddress = toAddress.Trim();
        if (subject != null) n.Subject = subject;
        if (body != null) n.Body = body;

        n.IsDeadLetter = false;
        n.DlqResolved = false;
        n.DlqResolvedAt = null;
        n.DlqReason = null;
        n.RetryCount++;
        Dispatch(n, $"Requeue từ DLQ (#{n.RetryCount})");
        if (n.Status == NotiStatus.Failed)
        {
            n.IsDeadLetter = true;
            n.DlqReason = n.Error ?? "Requeue từ DLQ thất bại";
        }
        await db.SaveChangesAsync();

        return n.Status != NotiStatus.Failed
            ? (true, $"Đã gửi lại thành công bản ghi #{n.Id} từ DLQ.")
            : (false, $"Gửi lại thất bại: {n.Error}");
    }

    public async Task<BulkDlqResult> BulkRetryDlqAsync(List<int> ids)
    {
        var distinct = (ids ?? new()).Distinct().Take(100).ToList();
        int succeeded = 0, failed = 0;
        var okIds = new List<int>();
        foreach (var id in distinct)
        {
            var (ok, _) = await RequeueDlqAsync(id, null, null, null, null);
            if (ok) { succeeded++; okIds.Add(id); }
            else failed++;
        }
        return new BulkDlqResult(distinct.Count, succeeded, failed, okIds);
    }

    public async Task<(bool ok, string msg)> ResolveDlqAsync(int id, string? note)
    {
        var n = await db.Notifications.FirstOrDefaultAsync(x => x.Id == id);
        if (n == null) return (false, "Không tìm thấy thông báo.");
        n.IsDeadLetter = false;
        n.DlqResolved = true;
        n.DlqResolvedAt = DateTime.UtcNow;
        var detail = string.IsNullOrWhiteSpace(note) ? "Đã xác nhận đóng/bỏ qua khỏi hàng đợi DLQ" : note.Trim();
        n.DlqReason = detail;
        AppendLog(n, "Xử lý thủ công DLQ", "Resolved", "200", detail);
        await db.SaveChangesAsync();
        return (true, $"Đã đánh dấu đã xử lý DLQ #{id}.");
    }

    // ── Routing Rules CRUD ──────────────────────────────────────────────────
    public Task<List<RoutingRule>> RoutingRulesAsync() =>
        db.RoutingRules.OrderBy(r => r.Priority).ThenBy(r => r.Code).ToListAsync();

    public async Task<(bool ok, string msg, int id)> SaveRoutingRuleAsync(RoutingRule r)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) return (false, "Cần tên luật định tuyến.", 0);
        r.Code = string.IsNullOrWhiteSpace(r.Code)
            ? "RULE-" + (await db.RoutingRules.CountAsync() + 1).ToString("D3")
            : r.Code.Trim().ToUpperInvariant();
        r.Name = r.Name.Trim();
        r.EventType = string.IsNullOrWhiteSpace(r.EventType) ? "*" : r.EventType.Trim();
        r.FallbackChain = string.IsNullOrWhiteSpace(r.FallbackChain) ? $"{Ui.Chan(r.PrimaryChannel).text} -> SMS -> Email" : r.FallbackChain.Trim();
        r.MaxRetries = Math.Clamp(r.MaxRetries, 1, 10);
        r.UpdatedAt = DateTime.UtcNow;

        if (r.Id == 0)
        {
            if (await db.RoutingRules.AnyAsync(x => x.Code == r.Code))
                return (false, "Mã luật định tuyến đã tồn tại.", 0);
            db.RoutingRules.Add(r);
            await db.SaveChangesAsync();
            return (true, "Đã thêm luật định tuyến.", r.Id);
        }

        var ex = await db.RoutingRules.FirstOrDefaultAsync(x => x.Id == r.Id);
        if (ex == null) return (false, "Không tìm thấy luật định tuyến.", 0);
        ex.Code = r.Code;
        ex.Name = r.Name;
        ex.EventType = r.EventType;
        ex.Priority = r.Priority;
        ex.PrimaryChannel = r.PrimaryChannel;
        ex.FallbackChain = r.FallbackChain;
        ex.FallbackTemplateCode = r.FallbackTemplateCode;
        ex.MaxRetries = r.MaxRetries;
        ex.CostPerPrimaryVnd = r.CostPerPrimaryVnd;
        ex.CostPerFallbackVnd = r.CostPerFallbackVnd;
        ex.Active = r.Active;
        ex.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return (true, "Đã cập nhật luật định tuyến.", ex.Id);
    }

    public async Task<(bool ok, string msg)> DeleteRoutingRuleAsync(int id)
    {
        var ex = await db.RoutingRules.FirstOrDefaultAsync(x => x.Id == id);
        if (ex == null) return (false, "Không tìm thấy luật định tuyến.");
        db.RoutingRules.Remove(ex);
        await db.SaveChangesAsync();
        return (true, $"Đã xóa luật {ex.Code}.");
    }

    // ── Orgs CRUD ───────────────────────────────────────────────────────────
    public Task<List<Org>> OrgsAsync() => db.Orgs.OrderBy(o => o.CreatedAt).ToListAsync();

    public async Task<(bool ok, string msg, Org? org)> CreateOrgAsync(Org o)
    {
        if (string.IsNullOrWhiteSpace(o.Name)) return (false, "Cần tên tổ chức.", null);
        o.Id = o.Id == Guid.Empty ? Guid.NewGuid() : o.Id;
        o.Code = string.IsNullOrWhiteSpace(o.Code) ? "ORG-" + Guid.NewGuid().ToString("N")[..5].ToUpperInvariant() : o.Code.Trim().ToUpperInvariant();
        o.Name = o.Name.Trim();
        o.ApiKey = string.IsNullOrWhiteSpace(o.ApiKey) ? "ntf_" + Guid.NewGuid().ToString("N") : o.ApiKey.Trim();
        if (await db.Orgs.AnyAsync(x => x.ApiKey == o.ApiKey))
            o.ApiKey = "ntf_" + Guid.NewGuid().ToString("N");
        db.Orgs.Add(o);
        await db.SaveChangesAsync();
        return (true, $"Đã tạo tổ chức {o.Name}.", o);
    }

    public async Task<(bool ok, string msg, Org? org)> UpdateOrgAsync(Guid id, Org o)
    {
        var ex = await db.Orgs.FirstOrDefaultAsync(x => x.Id == id);
        if (ex == null) return (false, "Không tìm thấy tổ chức.", null);
        if (string.IsNullOrWhiteSpace(o.Name)) return (false, "Cần tên tổ chức.", null);
        if (!string.IsNullOrWhiteSpace(o.Code)) ex.Code = o.Code.Trim().ToUpperInvariant();
        ex.Name = o.Name.Trim();
        ex.TaxCode = o.TaxCode?.Trim();
        ex.PlanTier = string.IsNullOrWhiteSpace(o.PlanTier) ? ex.PlanTier : o.PlanTier.Trim();
        ex.WebhookCallbackUrl = o.WebhookCallbackUrl?.Trim();
        ex.RateLimitPerSec = o.RateLimitPerSec > 0 ? o.RateLimitPerSec : ex.RateLimitPerSec;
        if (o.CreditBalanceVnd >= 0) ex.CreditBalanceVnd = o.CreditBalanceVnd;
        ex.IsActive = o.IsActive;
        await db.SaveChangesAsync();
        return (true, $"Đã cập nhật tổ chức {ex.Name}.", ex);
    }

    public async Task<(bool ok, string msg)> DeleteOrgAsync(Guid id)
    {
        if (id == TenantContext.DefaultOrgId) return (false, "Không thể xóa tổ chức mặc định của hệ thống.");
        if (tenant != null && id == tenant.OrgId) return (false, "Không thể xóa tổ chức đang thao tác hiện tại.");
        var ex = await db.Orgs.FirstOrDefaultAsync(x => x.Id == id);
        if (ex == null) return (false, "Không tìm thấy tổ chức.");
        db.Orgs.Remove(ex);
        await db.SaveChangesAsync();
        return (true, $"Đã xóa tổ chức {ex.Name}.");
    }

    public async Task<(bool ok, string msg, Org? org)> RotateOrgKeyAsync(Guid id)
    {
        var ex = await db.Orgs.FirstOrDefaultAsync(x => x.Id == id);
        if (ex == null) return (false, "Không tìm thấy tổ chức.", null);
        ex.ApiKey = "ntf_" + Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync();
        return (true, $"Đã xoay vòng API Key cho {ex.Name}.", ex);
    }

    // ── Dashboard & Delivery/Cost BI ────────────────────────────────────────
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

    public async Task<NotifyBiReport> NotifyBiAsync()
    {
        var all = await db.Notifications.AsNoTracking().ToListAsync();
        var tpls = await db.Templates.AsNoTracking().ToListAsync();
        var tplMap = tpls.ToDictionary(t => t.Id, t => t);

        int total = all.Count;
        int sent = all.Count(n => n.Status == NotiStatus.Sent);
        int delivered = all.Count(n => n.Status == NotiStatus.Delivered);
        int failed = all.Count(n => n.Status == NotiStatus.Failed);
        int queued = all.Count(n => n.Status == NotiStatus.Queued);
        int dlqActive = all.Count(n => n.IsDeadLetter && !n.DlqResolved);
        int dlqResolved = all.Count(n => n.DlqResolved);

        double acceptRate = total > 0 ? Math.Round((sent + delivered) * 100.0 / total, 1) : 0;
        double confirmedRate = total > 0 ? Math.Round(delivered * 100.0 / total, 1) : 0;

        var fallbacks = all.Where(n => n.FallbackUsed).ToList();
        int fbCount = fallbacks.Count;
        int fbDelivered = fallbacks.Count(n => n.Status == NotiStatus.Delivered || n.Status == NotiStatus.Sent);
        double fbRescueRate = fbCount > 0 ? Math.Round(fbDelivered * 100.0 / fbCount, 1) : 0;

        decimal totalCost = all.Sum(n => n.UnitCostVnd);
        decimal avgCost = total > 0 ? Math.Round(totalCost / total, 0) : 0m;

        var smsZns = all.Where(n => n.Channel is Channel.Sms or Channel.Zalo).ToList();
        var emailOther = all.Where(n => n.Channel is Channel.Email or Channel.Push or Channel.Webhook).ToList();
        decimal smsZnsCost = smsZns.Sum(n => n.UnitCostVnd);
        decimal emailOtherCost = emailOther.Sum(n => n.UnitCostVnd);
        int znsDelivered = all.Count(n => n.Channel == Channel.Zalo && n.Status is NotiStatus.Sent or NotiStatus.Delivered);
        decimal znsSavings = znsDelivered * (750m - 220m);

        var byChannel = Enum.GetValues<Channel>()
            .Select(ch =>
            {
                var items = all.Where(n => n.Channel == ch).ToList();
                int cnt = items.Count;
                int cSent = items.Count(x => x.Status == NotiStatus.Sent);
                int cDel = items.Count(x => x.Status == NotiStatus.Delivered);
                int cFail = items.Count(x => x.Status == NotiStatus.Failed);
                int cDlq = items.Count(x => x.IsDeadLetter && !x.DlqResolved);
                decimal chCost = items.Sum(x => x.UnitCostVnd);
                return new BiChannelRow(
                    Ui.Chan(ch).text,
                    cnt, cSent, cDel, cFail, cDlq,
                    cnt > 0 ? Math.Round((cSent + cDel) * 100.0 / cnt, 1) : 0,
                    cnt > 0 ? Math.Round(cDel * 100.0 / cnt, 1) : 0,
                    items.Sum(x => Math.Max(1, x.SegmentsCount)),
                    chCost,
                    cnt > 0 ? Math.Round(chCost / cnt, 0) : 0m);
            })
            .Where(x => x.Total > 0)
            .OrderByDescending(x => x.Total)
            .ToList();

        var errReasons = all
            .Where(n => n.Status == NotiStatus.Failed || !string.IsNullOrWhiteSpace(n.Error))
            .GroupBy(n => new { Code = n.ResultCode ?? "ERR", Reason = n.Error ?? "Lỗi gửi không xác định", Ch = Ui.Chan(n.Channel).text })
            .Select(g => new BiErrorReasonRow(g.Key.Code, g.Key.Reason, g.Key.Ch, g.Count()))
            .OrderByDescending(x => x.Count)
            .ToList();

        var topTemplates = all
            .Where(n => n.TemplateId.HasValue)
            .GroupBy(n => n.TemplateId!.Value)
            .Select(g =>
            {
                tplMap.TryGetValue(g.Key, out var t);
                int vol = g.Count();
                int del = g.Count(x => x.Status == NotiStatus.Delivered || x.Status == NotiStatus.Sent);
                int fail = g.Count(x => x.Status == NotiStatus.Failed);
                return new BiTemplateRow(
                    t?.Code ?? $"TPL-{g.Key}",
                    t?.Name ?? g.First().TemplateName ?? "Mẫu tin",
                    t != null ? Ui.Chan(t.Channel).text : Ui.Chan(g.First().Channel).text,
                    vol,
                    del,
                    fail,
                    vol > 0 ? Math.Round(del * 100.0 / vol, 1) : 0,
                    g.Sum(x => x.UnitCostVnd));
            })
            .OrderByDescending(x => x.Volume)
            .Take(10)
            .ToList();

        return new NotifyBiReport(
            total, sent, delivered, failed, queued, dlqActive, dlqResolved,
            acceptRate, confirmedRate,
            fbCount, fbDelivered, fbRescueRate,
            totalCost, avgCost, smsZnsCost, emailOtherCost, znsSavings,
            smsZns.Count, emailOther.Count,
            byChannel, errReasons, topTemplates);
    }

    // ── Helpers ─────────────────────────────────────────────────────────────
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

    public string Render(string tpl, Dictionary<string, string> data) =>
        Ph.Replace(tpl ?? "", m => data != null && data.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);

    private static bool IsPhone(string s)
    {
        var d = new string((s ?? "").Where(char.IsDigit).ToArray());
        return d.Length is >= 9 and <= 11;
    }
}
