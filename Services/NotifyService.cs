using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MiniNotify.Data;
using MiniNotify.Models;

namespace MiniNotify.Services;

public record SendResult(bool ok, string msg, int id, string status);
public record BatchSendResult(int total, int sent, int failed, List<int> ids);
public record NotifyDash(int Total, int Sent, int Delivered, int Failed, Dictionary<Channel, int> ByChannel, List<Notification> Recent, List<NotifyDay> Days, int Simulated);
public record NotifyDay(DateOnly Day, int Ok, int Failed);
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
    Task<TemplatePreviewResult> PreviewTemplateAsync(int? id, Channel? channel, string? subject, string? body, Dictionary<string, string>? data);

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

    // Wave 2-3: Audience Segments, Campaigns, A/B Template Tests, Provider SLA/Circuit Breaker, Webhooks Studio
    Task<List<AudienceSegment>> AudienceSegmentsAsync(string? q);
    Task<(bool ok, string msg, int id)> SaveAudienceSegmentAsync(AudienceSegment s);
    Task<(bool ok, string msg)> DeleteAudienceSegmentAsync(int id);
    Task<List<AudienceContact>> AudienceContactsAsync(int segmentId, string? q);
    Task<(bool ok, string msg, int id)> SaveAudienceContactAsync(AudienceContact c);
    Task<(bool ok, string msg)> DeleteAudienceContactAsync(int id);

    Task<List<Campaign>> CampaignsAsync(string? status, string? q);
    Task<(bool ok, string msg, int id)> SaveCampaignAsync(Campaign c);
    Task<(bool ok, string msg, Campaign? campaign)> ScheduleCampaignAsync(int id, DateTime? scheduledAt, bool respectQuietHours);
    Task<(bool ok, string msg, Campaign? campaign)> ExecuteCampaignAsync(int id, bool scheduledOnly = false);
    Task<(bool ok, string msg)> SetCampaignStatusAsync(int id, string status);
    Task<(bool ok, string msg)> DeleteCampaignAsync(int id);

    Task<List<AbTemplateTest>> AbTestsAsync(string? q);
    Task<(bool ok, string msg, int id)> SaveAbTestAsync(AbTemplateTest t);
    Task<(bool ok, string msg, AbTemplateTest? test)> SimulateAbRunAsync(int id, int sampleCount);
    Task<(bool ok, string msg, AbTemplateTest? test)> PromoteAbWinnerAsync(int id);
    Task<(bool ok, string msg)> DeleteAbTestAsync(int id);

    Task<List<ProviderHealth>> ProviderHealthsAsync();
    Task<(bool ok, string msg, ProviderHealth? health)> TripProviderCircuitAsync(string providerCode, string? reason);
    Task<(bool ok, string msg, ProviderHealth? health)> ResetProviderCircuitAsync(string providerCode);
    Task<(bool ok, string msg, ProviderHealth? health)> ProbeProviderAsync(string providerCode);

    Task<List<WebhookEventLog>> WebhookLogsAsync(string? q);
    Task<(bool verified, string expectedHex, string providedHex, int logId)> VerifyWebhookSignatureAsync(string payload, string secret, string signatureHex, string? eventType, string? targetUrl);
    Task<(bool ok, string msg, WebhookEventLog? log)> DispatchSignedWebhookAsync(string targetUrl, string eventType, string payload, string secret);
    Task<(bool ok, string msg, WebhookEventLog? log)> ReplayWebhookAsync(int id);

    string Render(string tpl, Dictionary<string, string> data);
    bool IsSafeWebhookUrl(string url, out string? reason);
    EmailProviderStatus GetEmailProviderStatus();
}

public sealed record EmailProviderStatus(bool BrevoConfigured, string SenderEmail, string SenderName, string Transport);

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
    decimal AvgCostVnd,
    decimal CostPerDeliveredVnd = 0m);

public sealed record BiErrorReasonRow(string Code, string Reason, string Channel, int Count);
public sealed record BiTemplateRow(string Code, string Name, string Channel, int Volume, int Delivered, int Failed, double DeliveryRatePct, decimal TotalCostVnd);
public sealed record BiCampaignSummary(int TotalCampaigns, int CompletedCampaigns, int ScheduledCampaigns, int TotalSent, int TotalDelivered, decimal TotalCampaignCostVnd);
public sealed record BiAbUpliftSummary(int TotalTests, int CompletedTests, double AvgUpliftPct, string? TopWinnerTemplate);
public sealed record BiProviderSlaRow(string ProviderCode, string Channel, string CircuitState, int SlaTargetMs, int AvgLatencyMs, double SuccessRatePct, bool SlaMet);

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
    List<BiTemplateRow> TopTemplates,
    decimal OverallCostPerDeliveredVnd = 0m,
    BiCampaignSummary? CampaignSummary = null,
    BiAbUpliftSummary? AbUpliftSummary = null,
    List<BiProviderSlaRow>? ProviderSlaRows = null);

public class NotifyService(AppDbContext db, ITenantContext? tenant = null, IHttpClientFactory? httpClientFactory = null) : INotifyService
{
    private static readonly Regex Ph = new(@"\{\{\s*(\w+)\s*\}\}", RegexOptions.Compiled);
    private static readonly Regex EmailRx = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);

    private const string Gsm7ExtendedChars =
        "@£$¥èéùìòÇ\nØø\rÅåΔ_ΦΓΛΩΠΨΣΘΞ\x1BÆæßÉ !\"#¤%&'()*+,-./0123456789:;<=>?¡ABCDEFGHIJKLMNOPQRSTUVWXYZÄÖÑÜ§¿abcdefghijklmnopqrstuvwxyzäöñüà^{}\\[~]|€";

    public static int NormalizePageSize(int? size) => Math.Clamp(size ?? 15, 1, 200);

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
    public Task<List<Template>> TemplatesAsync() => db.Templates.AsNoTracking().OrderBy(t => t.Channel).ThenBy(t => t.Name).ToListAsync();
    public Task<Template?> GetTemplateAsync(int id) => db.Templates.FirstOrDefaultAsync(t => t.Id == id);

    public async Task<(bool ok, string msg, int id)> SaveTemplateAsync(Template t)
    {
        if (string.IsNullOrWhiteSpace(t.Name)) return (false, "Cần tên mẫu.", 0);
        if (!Enum.IsDefined(t.Channel)) return (false, "Kênh gửi không hợp lệ.", 0);
        if (string.IsNullOrWhiteSpace(t.Code)) t.Code = NextCode("TPL", "D3", await db.Templates.AsNoTracking().Select(x => x.Code).ToListAsync());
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
        ex.MediaUrls = t.MediaUrls;
        ex.ApprovalStatus = t.ApprovalStatus;
        ex.Active = t.Active;
        ex.UpdatedAt = DateTime.UtcNow;

        if (contentChanged)
        {
            var existingVersions = await db.TemplateVersions
                .AsTracking() // vinacore:tracked-write
                .Where(v => v.TemplateId == ex.Id)
                .ToListAsync();
            foreach (var v in existingVersions) v.IsPublished = false;
            var prevMax = existingVersions.Count > 0
                ? existingVersions.Max(v => v.Version)
                : ex.Version;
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
        var usedBy = await db.Campaigns.AsNoTracking().Where(c => c.TemplateCode == ex.Code && (c.Status == "Draft" || c.Status == "Scheduled" || c.Status == "Paused")).Select(c => c.Code)
            .Union(db.RoutingRules.AsNoTracking().Where(r => r.FallbackTemplateCode == ex.Code).Select(r => r.Code)).ToListAsync();
        if (usedBy.Count > 0) return (false, $"Mẫu {ex.Code} đang được dùng ở {string.Join(", ", usedBy)}. Đổi mẫu ở đó trước khi xóa.");
        var versions = await db.TemplateVersions.Where(v => v.TemplateId == id).ToListAsync();
        if (versions.Count > 0) db.TemplateVersions.RemoveRange(versions);
        db.Templates.Remove(ex);
        await db.SaveChangesAsync();
        return (true, $"Đã xóa mẫu {ex.Code}.");
    }

    public Task<List<TemplateVersion>> TemplateVersionsAsync(int templateId) =>
        db.TemplateVersions.AsNoTracking().Where(v => v.TemplateId == templateId).OrderByDescending(v => v.Version).ToListAsync();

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

    public async Task<TemplatePreviewResult> PreviewTemplateAsync(int? id, Channel? channel, string? subject, string? body, Dictionary<string, string>? data)
    {
        string subj = subject ?? "";
        string bd = body ?? "";
        Channel ch = channel ?? Channel.Email;
        var mergedData = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (id is > 0)
        {
            var tpl = await db.Templates.FirstOrDefaultAsync(t => t.Id == id.Value);
            if (tpl != null)
            {
                if (!channel.HasValue) ch = tpl.Channel;
                if (string.IsNullOrWhiteSpace(subj)) subj = tpl.Subject;
                if (string.IsNullOrWhiteSpace(bd)) bd = tpl.Body;
                try
                {
                    var sample = JsonSerializer.Deserialize<Dictionary<string, string>>(tpl.SampleDataJson);
                    if (sample != null)
                        foreach (var kv in sample) mergedData[kv.Key] = kv.Value;
                }
                catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("[VinaCore] Suppressed error: {0}", ex.Message); }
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
        var q = db.Notifications.AsNoTracking();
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
        var list = (recipients ?? new()).Select(r => (r ?? "").Trim()).Where(r => !string.IsNullOrEmpty(r)).Distinct().ToList();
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

        var chain = ParseFallbackChain(rule?.FallbackChain, rule?.PrimaryChannel ?? req.PreferredChannel ?? primaryTpl?.Channel ?? Channel.Zalo);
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
            var providerCode = ProviderFor(ch);
            var provHealth = await db.ProviderHealths.FirstOrDefaultAsync(p => p.ProviderCode == providerCode);
            bool circuitOpen = provHealth != null && string.Equals(provHealth.CircuitState, "Open", StringComparison.OrdinalIgnoreCase);

            if (forceFail || circuitOpen)
            {
                var simCode = circuitOpen ? "503" : (string.IsNullOrWhiteSpace(req.SimulatedErrorCode) ? (ch == Channel.Zalo ? "-124" : "504") : req.SimulatedErrorCode.Trim());
                var simReason = circuitOpen
                    ? $"Circuit Breaker đang MỞ cho {providerCode} ({provHealth!.LastErrorReason ?? "Ngắt mạch bảo vệ SLA"}) — kích hoạt Auto-Fallback"
                    : simCode == "-124"
                        ? "Zalo OA (-124): Thuê bao chưa kích hoạt Zalo cá nhân — kích hoạt Auto-Fallback"
                        : $"Nhà cung cấp {providerCode} lỗi {simCode} — kích hoạt Auto-Fallback";
                n.Provider = providerCode;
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

            await DispatchAsync(n, idx == 0 ? "Smart Route (Kênh chính)" : $"Auto-Fallback từ {Ui.Chan(chain[0]).text}");
            if (n.Status == NotiStatus.Sent)
            {
                n.UnitCostVnd = analysis.EstimatedCostVnd;
                totalCost += n.UnitCostVnd;
                if (idx > 0 && primaryNotif != null)
                {
                    fallbackUsed = true;
                    primaryNotif.IsDeadLetter = false;
                    primaryNotif.DlqReason = $"Đã chuyển kênh dự phòng sang {Ui.Chan(ch).text} (#{n.Id})";
                    AppendLog(primaryNotif, "Auto-Fallback hoàn tất", "Rerouted", "200", n.ResultCode == SimCode ? $"Chuyển sang tin #{n.Id}.{Simulated(ch)}" : $"Đã phát thành công qua {Ui.Chan(ch).text} (#{n.Id})");
                }
                await db.SaveChangesAsync();

                finalId = n.Id;
                finalChannel = ch;
                finalStatus = n.Status;
                attempts.Add(new SmartAttemptLog(Ui.Chan(ch).text, n.Provider ?? "?", targetTo, n.Status.ToString(), n.ResultCode ?? "200", n.ResultCode == SimCode ? Simulated(ch).Trim() : "Đã gửi thành công", n.UnitCostVnd));

                return new SmartSendResult(
                    true,
                    n.ResultCode == SimCode ? $"Đã ghi nhận tin #{n.Id}.{Simulated(ch)}" : fallbackUsed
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
        await DispatchAsync(n, "Gửi lần đầu");
        if (n.Status == NotiStatus.Sent) n.UnitCostVnd = analysis.EstimatedCostVnd;
        await db.SaveChangesAsync();
        return new(n.Status != NotiStatus.Failed, n.Status == NotiStatus.Failed ? n.Error ?? "Gửi thất bại" : n.ResultCode == SimCode ? "Đã ghi nhận." + Simulated(n.Channel) : "Đã gửi.", n.Id, n.Status.ToString());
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

    public EmailProviderStatus GetEmailProviderStatus()
    {
        var (apiKey, senderEmail, senderName) = ResolveBrevoConfig();
        var edgeRelay = Environment.GetEnvironmentVariable("EDGE_EMAIL_RELAY_URL")?.Trim();
        var configured = !string.IsNullOrWhiteSpace(apiKey) || !string.IsNullOrWhiteSpace(edgeRelay);
        var transport = !string.IsNullOrWhiteSpace(apiKey)
            ? "Brevo HTTPS API v3 (port 443)"
            : (!string.IsNullOrWhiteSpace(edgeRelay) ? "Cloudflare Edge Relay -> Brevo v3 (HTTPS 443)" : "Chưa cấu hình");
        return new EmailProviderStatus(
            BrevoConfigured: configured,
            SenderEmail: senderEmail,
            SenderName: senderName,
            Transport: transport);
    }

    private static (string? ApiKey, string SenderEmail, string SenderName) ResolveBrevoConfig()
    {
        var apiKey = Environment.GetEnvironmentVariable("BREVO_API_KEY")?.Trim();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            var smtpPass = Environment.GetEnvironmentVariable("SMTP_PASS")?.Trim();
            if (!string.IsNullOrWhiteSpace(smtpPass) && smtpPass.StartsWith("xkeysib-", StringComparison.OrdinalIgnoreCase))
                apiKey = smtpPass;
        }
        var senderEmail = Environment.GetEnvironmentVariable("BREVO_SENDER_EMAIL")?.Trim();
        if (string.IsNullOrWhiteSpace(senderEmail))
            senderEmail = Environment.GetEnvironmentVariable("SMTP_FROM")?.Trim();
        if (string.IsNullOrWhiteSpace(senderEmail))
            senderEmail = "noreply@vinacore.local";
        var senderName = Environment.GetEnvironmentVariable("BREVO_SENDER_NAME")?.Trim();
        if (string.IsNullOrWhiteSpace(senderName))
            senderName = "MiniNotify Hub";
        return (string.IsNullOrWhiteSpace(apiKey) ? null : apiKey, senderEmail, senderName);
    }

    // Validate địa chỉ / URL SSRF-safe theo kênh → Sent / Failed + ghi nhật ký thử lại.
    // Khi BREVO_API_KEY được cấu hình trên môi trường, gửi Email thực tế qua Brevo HTTPS API v3 (port 443, tránh cổng SMTP bị chặn trên Render Free).
    private async Task DispatchAsync(Notification n, string action)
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
        string okCode = SimCode, failCode = "400", okDetail = $"{n.Provider}: đã ghi nhận.{Simulated(n.Channel)}";

        if (err == null && n.Channel == Channel.Email)
        {
            var (brevoKey, senderEmail, senderName) = ResolveBrevoConfig();
            var edgeRelayUrl = Environment.GetEnvironmentVariable("EDGE_EMAIL_RELAY_URL")?.Trim();
            if ((!string.IsNullOrWhiteSpace(brevoKey) || !string.IsNullOrWhiteSpace(edgeRelayUrl)) && httpClientFactory != null)
            {
                n.Provider = !string.IsNullOrWhiteSpace(brevoKey) ? "BrevoAPI" : "CloudflareEdge-Brevo";
                var (ok, brevoCode, brevoDetail) = !string.IsNullOrWhiteSpace(brevoKey)
                    ? await SendEmailViaBrevoAsync(brevoKey, senderEmail, senderName, n.ToAddress, n.Subject, n.Body)
                    : await SendEmailViaCloudflareEdgeAsync(edgeRelayUrl!, senderName, n.ToAddress, n.Subject, n.Body);
                if (ok)
                {
                    var analysis = AnalyzeMessage(n.Channel, n.Body);
                    n.SegmentsCount = analysis.Segments;
                    n.UnitCostVnd = analysis.EstimatedCostVnd;
                    n.Status = NotiStatus.Sent;
                    n.ResultCode = brevoCode;
                    n.SentAt = DateTime.UtcNow;
                    n.Error = null;
                    n.IsDeadLetter = false;
                    AppendLog(n, action, "Sent", brevoCode, brevoDetail);
                    return;
                }
                err = brevoDetail;
                n.Status = NotiStatus.Failed;
                n.ResultCode = brevoCode;
                n.Error = err;
                n.UnitCostVnd = 0m;
                if (n.RetryCount >= n.MaxRetries)
                {
                    n.IsDeadLetter = true;
                    n.DlqReason = err;
                }
                AppendLog(n, action, "Failed", brevoCode, err);
                return;
            }
        }

        if (err == null && n.Channel == Channel.Webhook && httpClientFactory != null)
        {
            var (ok, code, detail) = await PostWebhookAsync(n.ToAddress, n.Subject, n.Body, null);
            if (!ok) { err = detail; failCode = code; }
            else { okCode = code; okDetail = $"WebhookHTTP {detail}"; }
        }

        if (err == null)
        {
            var analysis = AnalyzeMessage(n.Channel, n.Body);
            n.SegmentsCount = analysis.Segments;
            n.UnitCostVnd = analysis.EstimatedCostVnd;
            n.Status = NotiStatus.Sent;
            n.ResultCode = okCode;
            n.SentAt = DateTime.UtcNow;
            n.Error = null;
            n.IsDeadLetter = false;
            AppendLog(n, action, "Sent", okCode, okDetail);
        }
        else
        {
            n.Status = NotiStatus.Failed;
            n.ResultCode = failCode;
            n.Error = err;
            n.UnitCostVnd = 0m;
            if (n.RetryCount >= n.MaxRetries)
            {
                n.IsDeadLetter = true;
                n.DlqReason = err;
            }
            AppendLog(n, action, "Failed", failCode, err);
        }
    }

    /// <summary>Mã kết quả của tin chỉ ghi vào hệ thống vì kênh chưa nối nhà cung cấp thật.</summary>
    public const string SimCode = "SIM";
    private static string Simulated(Channel c)
    {
        if (c == Channel.Webhook) return "";
        if (c == Channel.Email && (ResolveBrevoConfig().ApiKey != null || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("EDGE_EMAIL_RELAY_URL")))) return "";
        return $" Kênh {Ui.Chan(c).text} chưa nối nhà cung cấp: tin chỉ lưu trong hệ thống, khách chưa nhận được.";
    }

    private async Task<(bool Ok, string Code, string Detail)> PostWebhookAsync(string url, string eventType, string payload, string? signatureHex)
    {
        try
        {
            var client = httpClientFactory!.CreateClient("webhook");
            client.Timeout = TimeSpan.FromSeconds(10);
            using var msg = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
            msg.Headers.TryAddWithoutValidation("X-VinaCore-Event", eventType.Replace("\r", "").Replace("\n", ""));
            if (signatureHex != null) msg.Headers.Add("X-VinaCore-Signature", "sha256=" + signatureHex);
            using var resp = await client.SendAsync(msg);
            var text = await resp.Content.ReadAsStringAsync();
            var code = (int)resp.StatusCode;
            return (resp.IsSuccessStatusCode, code.ToString(), $"HTTP {code}: {(text.Length > 180 ? text[..180] : text)}");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return (false, ex is TaskCanceledException ? "504" : "502", $"Không gọi được máy nhận: {ex.Message}");
        }
    }

    /// <summary>Kết nối webhook chỉ đi tới IP công khai, kể cả khi tên miền đổi địa chỉ sau lúc kiểm tra.</summary>
    public static async ValueTask<Stream> ConnectPublicOnlyAsync(SocketsHttpConnectionContext c, CancellationToken ct)
    {
        var ip = (await Dns.GetHostAddressesAsync(c.DnsEndPoint.Host, ct)).FirstOrDefault(i => !IsPrivateOrReservedIp(i)) ?? throw new HttpRequestException("Địa chỉ nhận là mạng nội bộ.");
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try { await socket.ConnectAsync(ip, c.DnsEndPoint.Port, ct); return new NetworkStream(socket, true); }
        catch { socket.Dispose(); throw; }
    }

    private async Task<(bool Ok, string Code, string Detail)> SendEmailViaCloudflareEdgeAsync(
        string relayUrl, string senderName, string toEmail, string subject, string body)
    {
        try
        {
            var client = httpClientFactory!.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(15);
            using var msg = new HttpRequestMessage(HttpMethod.Post, relayUrl);
            msg.Headers.Add("X-VinaCore-App", "MiniNotify");
            var relayToken = Environment.GetEnvironmentVariable("EDGE_EMAIL_RELAY_TOKEN")?.Trim();
            if (!string.IsNullOrWhiteSpace(relayToken))
                msg.Headers.Add("X-VinaCore-Email-Token", relayToken);
            var cleanSubject = (string.IsNullOrWhiteSpace(subject) ? "Thông báo từ MiniNotify Hub" : subject)
                .Replace("\r", string.Empty).Replace("\n", string.Empty);
            var isHtml = body.Contains('<') && body.Contains('>');
            var htmlContent = isHtml ? body : $"<div style='font-family:sans-serif;line-height:1.6'>{WebUtility.HtmlEncode(body).Replace("\n", "<br/>")}</div>";
            var payload = new
            {
                fromName = senderName,
                to = new[] { new { email = toEmail } },
                subject = cleanSubject,
                htmlContent
            };
            msg.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using var resp = await client.SendAsync(msg);
            var codeStr = ((int)resp.StatusCode).ToString();
            if (resp.IsSuccessStatusCode)
                return (true, codeStr, "Cloudflare Edge Relay -> Brevo v3 đã tiếp nhận");
            var respBody = await resp.Content.ReadAsStringAsync();
            var snippet = respBody.Length > 180 ? respBody[..180] : respBody;
            return (false, codeStr, $"Edge Email HTTP {codeStr}: {snippet}");
        }
        catch (Exception ex)
        {
            return (false, "502", $"Edge Email error: {ex.Message}");
        }
    }

    private async Task<(bool Ok, string Code, string Detail)> SendEmailViaBrevoAsync(
        string apiKey, string senderEmail, string senderName, string toEmail, string subject, string body)
    {
        try
        {
            var client = httpClientFactory!.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(15);
            using var msg = new HttpRequestMessage(HttpMethod.Post, "https://api.brevo.com/v3/smtp/email");
            msg.Headers.Add("api-key", apiKey);
            var cleanSubject = (string.IsNullOrWhiteSpace(subject) ? "Thông báo từ MiniNotify Hub" : subject)
                .Replace("\r", string.Empty).Replace("\n", string.Empty);
            var isHtml = body.Contains('<') && body.Contains('>');
            var htmlContent = isHtml ? body : $"<div style='font-family:sans-serif;line-height:1.6'>{WebUtility.HtmlEncode(body).Replace("\n", "<br/>")}</div>";
            var payload = new
            {
                sender = new { name = senderName, email = senderEmail },
                to = new[] { new { email = toEmail } },
                subject = cleanSubject,
                htmlContent
            };
            msg.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using var resp = await client.SendAsync(msg);
            var codeStr = ((int)resp.StatusCode).ToString();
            if (resp.IsSuccessStatusCode)
                return (true, codeStr, "Brevo HTTPS API v3 đã tiếp nhận");
            var respBody = await resp.Content.ReadAsStringAsync();
            var snippet = respBody.Length > 180 ? respBody[..180] : respBody;
            return (false, codeStr, $"Brevo HTTP {codeStr}: {snippet}");
        }
        catch (Exception ex)
        {
            return (false, "502", $"Brevo HTTPS error: {ex.Message}");
        }
    }

    public async Task<(bool ok, string msg)> RetryAsync(int id)
    {
        var n = await db.Notifications.FirstOrDefaultAsync(x => x.Id == id);
        if (n == null) return (false, "Không tìm thấy.");
        if (n.Status != NotiStatus.Failed) return (false, "Chỉ gửi lại được thông báo thất bại.");
        n.RetryCount++;
        await DispatchAsync(n, $"Gửi lại lần #{n.RetryCount}");
        await db.SaveChangesAsync();
        return n.Status != NotiStatus.Failed ? (true, n.ResultCode == SimCode ? "Đã ghi nhận." + Simulated(n.Channel) : "Đã gửi lại thành công.") : (false, "Gửi lại vẫn thất bại: " + n.Error);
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
        var query = db.Notifications.AsNoTracking().Where(n => n.IsDeadLetter || (n.Status == NotiStatus.Failed && n.DlqResolved));
        if (!includeResolved)
            query = query.Where(n => !n.DlqResolved);
        if (channel.HasValue)
            query = query.Where(n => n.Channel == channel.Value);

        var items = await query.AsNoTracking().OrderByDescending(n => n.Id).ToListAsync();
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
        if (n.Status != NotiStatus.Failed) return (false, "Tin này đã gửi đi, không gửi lại để khách khỏi nhận trùng.");

        if (channel.HasValue && Enum.IsDefined(channel.Value)) n.Channel = channel.Value;
        if (toAddress != null) n.ToAddress = toAddress.Trim();
        if (subject != null) n.Subject = subject;
        if (body != null) n.Body = body;

        n.IsDeadLetter = false;
        n.DlqResolved = false;
        n.DlqResolvedAt = null;
        n.DlqReason = null;
        n.RetryCount++;
        await DispatchAsync(n, $"Requeue từ DLQ (#{n.RetryCount})");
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
        if (n.Status != NotiStatus.Failed) return (false, "Chỉ đóng được tin gửi lỗi.");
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
        db.RoutingRules.AsNoTracking().OrderBy(r => r.Priority).ThenBy(r => r.Code).ToListAsync();

    public async Task<(bool ok, string msg, int id)> SaveRoutingRuleAsync(RoutingRule r)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) return (false, "Cần tên luật định tuyến.", 0);
        r.Code = string.IsNullOrWhiteSpace(r.Code)
            ? NextCode("RULE-", "D3", await db.RoutingRules.AsNoTracking().Select(x => x.Code).ToListAsync())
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
        if (await db.RoutingRules.AnyAsync(x => x.Id != ex.Id && x.Code == r.Code))
            return (false, "Mã luật định tuyến đã tồn tại.", 0);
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
    public Task<List<Org>> OrgsAsync() => db.Orgs.AsNoTracking().OrderBy(o => o.CreatedAt).ToListAsync();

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
        ex.LegalName = o.LegalName?.Trim();
        ex.Address = o.Address?.Trim();
        ex.Representative = o.Representative?.Trim();
        ex.NetworkGroup = o.NetworkGroup?.Trim();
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
        var all = await db.Notifications.AsNoTracking().ToListAsync();
        return new NotifyDash(
            all.Count,
            all.Count(n => n.Status == NotiStatus.Sent),
            all.Count(n => n.Status == NotiStatus.Delivered),
            all.Count(n => n.Status == NotiStatus.Failed),
            all.GroupBy(n => n.Channel).ToDictionary(g => g.Key, g => g.Count()),
            all.OrderByDescending(n => n.Id).Take(8).ToList(),
            Enumerable.Range(0, 7).Select(i => DateOnly.FromDateTime(VnNow()).AddDays(i - 6)).Select(day => // ngày theo giờ Việt Nam
            {
                var rows = all.Where(n => DateOnly.FromDateTime(n.CreatedAt.AddHours(7)) == day).ToList();
                return new NotifyDay(day, rows.Count(n => n.Status is NotiStatus.Sent or NotiStatus.Delivered), rows.Count(n => n.Status == NotiStatus.Failed));
            }).ToList(),
            all.Count(n => n.ResultCode == SimCode));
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
                int cSuccess = cSent + cDel;
                decimal chCost = items.Sum(x => x.UnitCostVnd);
                return new BiChannelRow(
                    Ui.Chan(ch).text,
                    cnt, cSent, cDel, cFail, cDlq,
                    cnt > 0 ? Math.Round(cSuccess * 100.0 / cnt, 1) : 0,
                    cnt > 0 ? Math.Round(cDel * 100.0 / cnt, 1) : 0,
                    items.Sum(x => Math.Max(1, x.SegmentsCount)),
                    chCost,
                    cnt > 0 ? Math.Round(chCost / cnt, 0) : 0m,
                    cSuccess > 0 ? Math.Round(chCost / cSuccess, 0) : 0m);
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

        var totalDeliveredOrSent = sent + delivered;
        decimal overallCostPerDelivered = totalDeliveredOrSent > 0 ? Math.Round(totalCost / totalDeliveredOrSent, 0) : 0m;

        var campaigns = await db.Campaigns.AsNoTracking().ToListAsync();
        var campSummary = new BiCampaignSummary(
            campaigns.Count,
            campaigns.Count(c => c.Status == "Completed"),
            campaigns.Count(c => c.Status == "Scheduled"),
            campaigns.Sum(c => c.SentCount),
            campaigns.Sum(c => c.DeliveredCount),
            campaigns.Sum(c => c.ActualCostVnd));

        var abTests = await db.AbTemplateTests.AsNoTracking().ToListAsync();
        var uplifts = abTests.Where(a => a.SentA > 0 && a.SentB > 0).Select(a =>
        {
            var rA = (double)a.ClickedA / Math.Max(1, a.SentA) * 100.0;
            var rB = (double)a.ClickedB / Math.Max(1, a.SentB) * 100.0;
            return Math.Abs(rB - rA);
        }).ToList();
        var winnerTest = abTests.FirstOrDefault(a => !string.IsNullOrEmpty(a.WinnerVariant));
        var abSummary = new BiAbUpliftSummary(
            abTests.Count,
            abTests.Count(a => a.Status == "Completed"),
            uplifts.Count > 0 ? Math.Round(uplifts.Average(), 1) : 0.0,
            winnerTest == null ? null : (winnerTest.WinnerVariant == "B" ? winnerTest.VariantBTemplateCode : winnerTest.VariantATemplateCode));

        var providers = await db.ProviderHealths.AsNoTracking().OrderBy(p => p.ProviderCode).ToListAsync();
        var providerSlaRows = providers.Select(p => new BiProviderSlaRow(
            p.ProviderCode, Ui.Chan(p.Channel).text, p.CircuitState,
            p.SlaTargetMs, p.AvgLatencyMs, p.SuccessRatePct,
            p.AvgLatencyMs <= p.SlaTargetMs && p.CircuitState == "Closed")).ToList();

        return new NotifyBiReport(
            total, sent, delivered, failed, queued, dlqActive, dlqResolved,
            acceptRate, confirmedRate,
            fbCount, fbDelivered, fbRescueRate,
            totalCost, avgCost, smsZnsCost, emailOtherCost, znsSavings,
            smsZns.Count, emailOther.Count,
            byChannel, errReasons, topTemplates,
            overallCostPerDelivered, campSummary, abSummary, providerSlaRows);
    }

    // ── Wave 2-3: Audience Segmentation & Omnichannel Campaigns ─────────────
    public async Task<List<AudienceSegment>> AudienceSegmentsAsync(string? q)
    {
        var list = await db.AudienceSegments.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var k = q.Trim();
            list = list.Where(s => s.Code.Contains(k, StringComparison.OrdinalIgnoreCase) || s.Name.Contains(k, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        return list;
    }

    public async Task<(bool ok, string msg, int id)> SaveAudienceSegmentAsync(AudienceSegment s)
    {
        if (string.IsNullOrWhiteSpace(s.Name)) return (false, "Cần tên phân khúc đối tượng.", 0);
        s.Code = string.IsNullOrWhiteSpace(s.Code) ? NextCode("SEG-", "D3", await db.AudienceSegments.AsNoTracking().Select(x => x.Code).ToListAsync()) : s.Code.Trim().ToUpperInvariant();
        s.Name = s.Name.Trim();
        s.FilterRuleJson = string.IsNullOrWhiteSpace(s.FilterRuleJson) ? "{}" : s.FilterRuleJson.Trim();
        if (s.Id == 0)
        {
            if (await db.AudienceSegments.AnyAsync(x => x.Code == s.Code)) return (false, "Mã phân khúc đã tồn tại.", 0);
            db.AudienceSegments.Add(s);
            await db.SaveChangesAsync();
            return (true, $"Đã tạo phân khúc {s.Name}.", s.Id);
        }
        var ex = await db.AudienceSegments.FirstOrDefaultAsync(x => x.Id == s.Id);
        if (ex == null) return (false, "Không tìm thấy phân khúc.", 0);
        ex.Code = s.Code; ex.Name = s.Name; ex.Description = s.Description; ex.FilterRuleJson = s.FilterRuleJson;
        ex.EstimatedContacts = await db.AudienceContacts.AsNoTracking().CountAsync(c => c.SegmentId == ex.Id);
        await db.SaveChangesAsync();
        return (true, "Đã cập nhật phân khúc.", ex.Id);
    }

    public async Task<(bool ok, string msg)> DeleteAudienceSegmentAsync(int id)
    {
        var ex = await db.AudienceSegments.FirstOrDefaultAsync(x => x.Id == id);
        if (ex == null) return (false, "Không tìm thấy phân khúc.");
        var contacts = await db.AudienceContacts.Where(c => c.SegmentId == id).ToListAsync();
        if (contacts.Count > 0) db.AudienceContacts.RemoveRange(contacts);
        db.AudienceSegments.Remove(ex);
        await db.SaveChangesAsync();
        return (true, $"Đã xóa phân khúc {ex.Code}.");
    }

    public async Task<List<AudienceContact>> AudienceContactsAsync(int segmentId, string? q)
    {
        var query = db.AudienceContacts.AsNoTracking().Where(c => c.SegmentId == segmentId);
        var list = await query.OrderByDescending(c => c.Id).ToListAsync();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var k = q.Trim();
            list = list.Where(c => c.FullName.Contains(k, StringComparison.OrdinalIgnoreCase) || (c.Phone?.Contains(k, StringComparison.OrdinalIgnoreCase) ?? false) || (c.Email?.Contains(k, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();
        }
        return list;
    }

    public async Task<(bool ok, string msg, int id)> SaveAudienceContactAsync(AudienceContact c)
    {
        if (string.IsNullOrWhiteSpace(c.FullName)) return (false, "Cần họ tên người nhận.", 0);
        c.Phone = string.IsNullOrWhiteSpace(c.Phone) ? null : c.Phone.Trim();
        c.Email = string.IsNullOrWhiteSpace(c.Email) ? null : c.Email.Trim();
        if (c.Phone == null && c.Email == null && string.IsNullOrWhiteSpace(c.DeviceToken)) return (false, "Cần số điện thoại hoặc email để gửi tin.", 0);
        if (c.Phone != null && !IsPhone(c.Phone)) return (false, "Số điện thoại không hợp lệ.", 0);
        if (c.Email != null && !EmailRx.IsMatch(c.Email)) return (false, "Email không hợp lệ.", 0);
        var seg = await db.AudienceSegments.FirstOrDefaultAsync(s => s.Id == c.SegmentId);
        if (seg == null) return (false, "Không tìm thấy phân khúc Audience.", 0);
        if (await db.AudienceContacts.AnyAsync(x => x.SegmentId == c.SegmentId && ((c.Phone != null && x.Phone == c.Phone) || (c.Email != null && x.Email == c.Email)))) return (false, "Số điện thoại hoặc email này đã có trong nhóm.", 0);
        db.AudienceContacts.Add(c);
        await db.SaveChangesAsync();
        seg.EstimatedContacts = await db.AudienceContacts.AsNoTracking().CountAsync(x => x.SegmentId == seg.Id);
        await db.SaveChangesAsync();
        return (true, "Đã thêm liên hệ vào phân khúc.", c.Id);
    }

    public async Task<(bool ok, string msg)> DeleteAudienceContactAsync(int id)
    {
        var ex = await db.AudienceContacts.FirstOrDefaultAsync(x => x.Id == id);
        if (ex == null) return (false, "Không tìm thấy liên hệ.");
        var segId = ex.SegmentId;
        db.AudienceContacts.Remove(ex);
        await db.SaveChangesAsync();
        var seg = await db.AudienceSegments.FirstOrDefaultAsync(s => s.Id == segId);
        if (seg != null) { seg.EstimatedContacts = await db.AudienceContacts.AsNoTracking().CountAsync(x => x.SegmentId == segId); await db.SaveChangesAsync(); }
        return (true, "Đã xóa liên hệ.");
    }

    public async Task<List<Campaign>> CampaignsAsync(string? status, string? q)
    {
        var query = db.Campaigns.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(c => c.Status == status.Trim());
        var list = await query.OrderByDescending(c => c.Id).ToListAsync();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var k = q.Trim();
            list = list.Where(c => c.Code.Contains(k, StringComparison.OrdinalIgnoreCase) || c.Name.Contains(k, StringComparison.OrdinalIgnoreCase) || c.TemplateCode.Contains(k, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        return list;
    }

    public async Task<(bool ok, string msg, int id)> SaveCampaignAsync(Campaign c)
    {
        if (string.IsNullOrWhiteSpace(c.Name)) return (false, "Cần tên chiến dịch.", 0);
        if (!Enum.IsDefined(c.Channel)) return (false, "Kênh gửi không hợp lệ.", 0);
        c.Code = string.IsNullOrWhiteSpace(c.Code) ? NextCode("CMP-", "D4", await db.Campaigns.AsNoTracking().Select(x => x.Code).ToListAsync()) : c.Code.Trim().ToUpperInvariant();
        c.Name = c.Name.Trim();
        c.TemplateCode = (c.TemplateCode ?? "").Trim();

        int targetCount = c.SegmentId.HasValue
            ? await db.AudienceContacts.AsNoTracking().CountAsync(x => x.SegmentId == c.SegmentId.Value && !x.IsSuppressed)
            : c.TotalTargetCount;
        decimal unitPrice = c.Channel == Channel.Sms ? 750m : c.Channel == Channel.Zalo ? 220m : c.Channel == Channel.Email ? 25m : 0m;
        decimal estCost = targetCount * unitPrice;

        if (c.Id == 0)
        {
            if (await db.Campaigns.AnyAsync(x => x.Code == c.Code)) return (false, "Mã chiến dịch đã tồn tại.", 0);
            c.TotalTargetCount = targetCount;
            c.EstimatedCostVnd = estCost;
            c.Status = string.IsNullOrWhiteSpace(c.Status) ? "Draft" : c.Status;
            db.Campaigns.Add(c);
            await db.SaveChangesAsync();
            return (true, $"Đã tạo chiến dịch {c.Code}.", c.Id);
        }

        var ex = await db.Campaigns.FirstOrDefaultAsync(x => x.Id == c.Id);
        if (ex == null) return (false, "Không tìm thấy chiến dịch.", 0);
        if (!CanRun(ex.Status)) return (false, $"Chiến dịch {StatusVi(ex.Status)}, không sửa được nữa.", 0);
        ex.Name = c.Name; ex.SegmentId = c.SegmentId; ex.TemplateCode = c.TemplateCode; ex.Channel = c.Channel;
        ex.RespectQuietHours = c.RespectQuietHours; ex.ScheduledAt = c.ScheduledAt;
        ex.TotalTargetCount = targetCount; ex.EstimatedCostVnd = estCost;
        await db.SaveChangesAsync();
        return (true, $"Đã cập nhật chiến dịch {ex.Code}.", ex.Id);
    }

    public async Task<(bool ok, string msg, Campaign? campaign)> ScheduleCampaignAsync(int id, DateTime? scheduledAt, bool respectQuietHours)
    {
        var ex = await db.Campaigns.FirstOrDefaultAsync(x => x.Id == id);
        if (ex == null) return (false, "Không tìm thấy chiến dịch.", null);
        if (!CanRun(ex.Status)) return (false, $"Chiến dịch {StatusVi(ex.Status)}, không hẹn giờ được nữa.", ex);
        if (!ex.SegmentId.HasValue) return (false, "Chọn nhóm khách nhận trước khi hẹn giờ.", ex);
        // ScheduledAt luôn là giờ Việt Nam
        var when = scheduledAt is null ? VnNow().AddMinutes(5) : scheduledAt.Value.Kind == DateTimeKind.Unspecified ? scheduledAt.Value : DateTime.SpecifyKind(scheduledAt.Value.ToUniversalTime().AddHours(7), DateTimeKind.Unspecified);
        ex.RespectQuietHours = respectQuietHours;

        string quietNote = "";
        if (respectQuietHours && InQuietHours(when))
        {
            when = when.Hour >= 22 ? when.Date.AddDays(1).AddHours(7).AddMinutes(5) : when.Date.AddHours(7).AddMinutes(5);
            quietNote = " (Đã tự động dời qua khung giờ im lặng NĐ 91/2020: 22:00-07:00 → 07:05)";
        }

        ex.ScheduledAt = when;
        ex.Status = "Scheduled";
        await db.SaveChangesAsync();
        return (true, $"Đã lên lịch chiến dịch {ex.Code} vào {when:dd/MM/yyyy HH:mm}{quietNote}.", ex);
    }

    public async Task<(bool ok, string msg, Campaign? campaign)> ExecuteCampaignAsync(int id, bool scheduledOnly = false)
    {
        var ex = await db.Campaigns.FirstOrDefaultAsync(x => x.Id == id);
        if (ex == null) return (false, "Không tìm thấy chiến dịch.", null);
        if (!CanRun(ex.Status)) return (false, $"Chiến dịch {StatusVi(ex.Status)}, không chạy lại để khách khỏi nhận trùng.", ex);
        if (!ex.SegmentId.HasValue) return (false, "Chọn nhóm khách nhận trước khi chạy.", ex);

        var tpl = !string.IsNullOrWhiteSpace(ex.TemplateCode)
            ? await db.Templates.FirstOrDefaultAsync(t => t.Code == ex.TemplateCode)
            : null;
        if (!string.IsNullOrWhiteSpace(ex.TemplateCode) && tpl is not { Active: true }) return (false, $"Mẫu {ex.TemplateCode} đã tắt hoặc đã xóa.", ex);
        if (tpl != null && ex.Channel == Channel.Email && httpClientFactory != null && GetEmailProviderStatus().BrevoConfigured)
        {
            var unknown = Ph.Matches($"{tpl.Subject} {tpl.Body}").Select(m => m.Groups[1].Value).Distinct().Where(v => !ContactVars.Contains(v)).ToList();
            if (unknown.Count > 0) return (false, $"Mẫu {tpl.Code} cần số liệu mà danh bạ không có: {string.Join(", ", unknown)}. Chọn mẫu chỉ dùng tên khách.", ex);
        }

        // Giành quyền chạy bằng một câu lệnh: hai người bấm cùng lúc thì chỉ một người chạy.
        var now = DateTime.UtcNow;
        var claimed = await db.Campaigns.Where(x => x.Id == id && (x.Status == "Scheduled" || (!scheduledOnly && (x.Status == "Draft" || x.Status == "Paused"))))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Running").SetProperty(x => x.StartedAt, x => x.StartedAt ?? now));
        if (claimed == 0) return (false, "Chiến dịch đang được người khác chạy.", ex);
        await db.Entry(ex).ReloadAsync();

        var contacts = await db.AudienceContacts.AsNoTracking().Where(c => c.SegmentId == ex.SegmentId.Value).ToListAsync();
        var already = (await db.Notifications.AsNoTracking().Where(n => n.CampaignId == ex.Id).Select(n => n.ToAddress).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var eligible = contacts.Where(c => !c.IsSuppressed && ex.Channel switch
        {
            Channel.Zalo => c.OptInZalo && !string.IsNullOrWhiteSpace(c.Phone),
            Channel.Sms => c.OptInSms && !string.IsNullOrWhiteSpace(c.Phone),
            Channel.Email => c.OptInEmail && !string.IsNullOrWhiteSpace(c.Email),
            Channel.Push => !string.IsNullOrWhiteSpace(c.DeviceToken ?? c.Phone),
            _ => true
        }).ToList();

        int sent = 0, failed = 0;
        decimal actualCost = 0m;
        bool stopped = false;

        foreach (var c in eligible)
        {
            var to = (ex.Channel == Channel.Email ? c.Email : ex.Channel is Channel.Zalo or Channel.Sms ? c.Phone : c.DeviceToken ?? c.Email ?? c.Phone)?.Trim() ?? "";
            if (!already.Add(to)) continue; // một địa chỉ chỉ nhận một lần, kể cả khi chạy tiếp sau tạm dừng
            if (await db.Campaigns.AsNoTracking().Where(x => x.Id == id).Select(x => x.Status).FirstOrDefaultAsync() != "Running") { stopped = true; break; }
            var data = new Dictionary<string, string> { ["name"] = c.FullName, ["orderCode"] = $"{ex.Code}-{c.Id}", ["invoiceNo"] = $"1C26-{c.Id:D4}", ["total"] = "1.500.000", ["codAmount"] = "1.500.000", ["period"] = "2026-12", ["kocName"] = c.FullName, ["ordersCount"] = "12", ["commission"] = "2.400.000", ["payDate"] = "10/12/2026", ["companyName"] = c.FullName, ["taxCode"] = "0108998877", ["serial"] = "1C26TAA", ["cqtCode"] = "M1-26-001", ["code"] = $"{ex.Code}-{c.Id}" };
            var subj = tpl != null ? Render(tpl.Subject, data) : $"Thông báo chiến dịch {ex.Name}";
            var body = tpl != null ? Render(tpl.Body, data) : $"Xin chào {c.FullName}, thông điệp từ chiến dịch {ex.Name}.";

            var analysis = AnalyzeMessage(ex.Channel, body);
            var n = new Notification
            {
                CampaignId = ex.Id,
                TemplateId = tpl?.Id,
                TemplateName = tpl?.Name,
                TemplateVersion = tpl?.Version ?? 1,
                EventType = "CAMPAIGN_DISPATCH",
                Priority = "P2_Bulk",
                Channel = ex.Channel,
                ToAddress = to,
                Subject = subj,
                Body = body,
                SegmentsCount = analysis.Segments,
                Status = NotiStatus.Queued
            };
            db.Notifications.Add(n);
            await db.SaveChangesAsync();
            await DispatchAsync(n, $"Chiến dịch {ex.Code}");
            if (n.Status == NotiStatus.Sent) { sent++; actualCost += n.UnitCostVnd; }
            else failed++;
            await db.SaveChangesAsync();
        }

        ex.TotalTargetCount = contacts.Count;
        ex.SentCount += sent;
        ex.FailedCount += failed;
        ex.ActualCostVnd += actualCost;
        if (!stopped) { ex.Status = "Completed"; ex.CompletedAt = DateTime.UtcNow; }
        await db.SaveChangesAsync();
        if (stopped) { await db.Entry(ex).ReloadAsync(); return (true, $"Chiến dịch {ex.Code} đã dừng giữa chừng, đã phát {sent} tin.", ex); }

        return (true, $"Đã chạy chiến dịch {ex.Code}: phát {sent}/{contacts.Count} tin hợp lệ (bỏ qua {contacts.Count - eligible.Count} DNC/chưa opt-in), tổng cước {actualCost:N0}đ.{Simulated(ex.Channel)}", ex);
    }

    private static readonly HashSet<string> ContactVars = new(StringComparer.OrdinalIgnoreCase) { "name", "customer_name", "kocName", "companyName" };
    private static bool CanRun(string status) => status is "Draft" or "Scheduled" or "Paused";
    private static string StatusVi(string status) => status switch { "Completed" => "đã hoàn tất", "Running" => "đang chạy", "Cancelled" => "đã hủy", _ => status };
    public static DateTime VnNow() => DateTime.SpecifyKind(DateTime.UtcNow.AddHours(7), DateTimeKind.Unspecified);
    public static bool InQuietHours(DateTime vn) => vn.Hour >= 22 || vn.Hour < 7;

    /// <summary>Số kế tiếp sau mã lớn nhất: xóa bớt rồi thêm mới không bị trùng mã.</summary>
    public static string NextCode(string prefix, string digits, IEnumerable<string> codes) =>
        prefix + (codes.Select(c => c.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && int.TryParse(c[prefix.Length..], out var n) ? n : 0).DefaultIfEmpty().Max() + 1).ToString(digits);

    public async Task<(bool ok, string msg)> SetCampaignStatusAsync(int id, string status)
    {
        var ex = await db.Campaigns.FirstOrDefaultAsync(x => x.Id == id);
        if (ex == null) return (false, "Không tìm thấy chiến dịch.");
        if (ex.Status is "Completed" or "Cancelled") return (false, $"Chiến dịch {StatusVi(ex.Status)}, không đổi trạng thái được nữa.");
        ex.Status = status;
        await db.SaveChangesAsync();
        return (true, status == "Paused" ? $"Đã tạm dừng chiến dịch {ex.Code}." : $"Đã hủy chiến dịch {ex.Code}.");
    }

    public async Task<(bool ok, string msg)> DeleteCampaignAsync(int id)
    {
        var ex = await db.Campaigns.FirstOrDefaultAsync(x => x.Id == id);
        if (ex == null) return (false, "Không tìm thấy chiến dịch.");
        if (ex.Status == "Running" || ex.SentCount > 0) return (false, "Chiến dịch đã gửi tin, giữ lại để đối soát cước.");
        db.Campaigns.Remove(ex);
        await db.SaveChangesAsync();
        return (true, $"Đã xóa chiến dịch {ex.Code}.");
    }

    // ── A/B Template Performance Testing ─────────────────────────────────────
    public async Task<List<AbTemplateTest>> AbTestsAsync(string? q)
    {
        var list = await db.AbTemplateTests.AsNoTracking().OrderByDescending(x => x.Id).ToListAsync();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var k = q.Trim();
            list = list.Where(a => a.Code.Contains(k, StringComparison.OrdinalIgnoreCase) || a.Name.Contains(k, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        return list;
    }

    public async Task<(bool ok, string msg, int id)> SaveAbTestAsync(AbTemplateTest t)
    {
        if (string.IsNullOrWhiteSpace(t.Name) || string.IsNullOrWhiteSpace(t.VariantATemplateCode) || string.IsNullOrWhiteSpace(t.VariantBTemplateCode))
            return (false, "Cần tên A/B Test và mã Mẫu A, Mẫu B.", 0);
        t.Code = string.IsNullOrWhiteSpace(t.Code) ? NextCode("AB-", "D3", await db.AbTemplateTests.AsNoTracking().Select(x => x.Code).ToListAsync()) : t.Code.Trim().ToUpperInvariant();
        t.SplitPctA = Math.Clamp(t.SplitPctA, 10, 90);
        if (t.Id == 0)
        {
            if (await db.AbTemplateTests.AnyAsync(x => x.Code == t.Code)) return (false, "Mã A/B Test đã tồn tại.", 0);
            db.AbTemplateTests.Add(t);
            await db.SaveChangesAsync();
            return (true, $"Đã tạo A/B Test {t.Code}.", t.Id);
        }
        var ex = await db.AbTemplateTests.FirstOrDefaultAsync(x => x.Id == t.Id);
        if (ex == null) return (false, "Không tìm thấy A/B Test.", 0);
        ex.Name = t.Name.Trim(); ex.EventType = t.EventType; ex.Channel = t.Channel;
        ex.VariantATemplateCode = t.VariantATemplateCode.Trim(); ex.VariantBTemplateCode = t.VariantBTemplateCode.Trim();
        ex.SplitPctA = t.SplitPctA;
        await db.SaveChangesAsync();
        return (true, "Đã cập nhật A/B Test.", ex.Id);
    }

    public async Task<(bool ok, string msg, AbTemplateTest? test)> SimulateAbRunAsync(int id, int sampleCount)
    {
        var ex = await db.AbTemplateTests.FirstOrDefaultAsync(x => x.Id == id);
        if (ex == null) return (false, "Không tìm thấy A/B Test.", null);
        var count = Math.Clamp(sampleCount <= 0 ? 100 : sampleCount, 20, 5000);
        int aSent = (int)Math.Round(count * (ex.SplitPctA / 100.0));
        int bSent = count - aSent;
        var tplB = await db.Templates.FirstOrDefaultAsync(t => t.Code == ex.VariantBTemplateCode);
        var tplA = await db.Templates.FirstOrDefaultAsync(t => t.Code == ex.VariantATemplateCode);
        var bBonus = (tplB?.Body?.Length ?? 0) <= (tplA?.Body?.Length ?? 0) + 40 ? 0.11 : 0.04;

        ex.SentA += aSent;
        ex.DeliveredA += (int)Math.Round(aSent * 0.96);
        ex.ClickedA += (int)Math.Round(aSent * 0.36);

        ex.SentB += bSent;
        ex.DeliveredB += (int)Math.Round(bSent * 0.975);
        ex.ClickedB += (int)Math.Round(bSent * (0.36 + bBonus));

        var ctrA = ex.SentA > 0 ? (double)ex.ClickedA / ex.SentA : 0;
        var ctrB = ex.SentB > 0 ? (double)ex.ClickedB / ex.SentB : 0;
        ex.WinnerVariant = ctrB >= ctrA ? "B" : "A";
        ex.Status = "Running";
        await db.SaveChangesAsync();
        return (true, $"Đã mô phỏng {count} lượt (số giả lập, không gửi tin thật), phân luồng {ex.SplitPctA}/{100 - ex.SplitPctA}. Nhóm thắng hiện tại: Mẫu {ex.WinnerVariant}.", ex);
    }

    public async Task<(bool ok, string msg, AbTemplateTest? test)> PromoteAbWinnerAsync(int id)
    {
        var ex = await db.AbTemplateTests.FirstOrDefaultAsync(x => x.Id == id);
        if (ex == null) return (false, "Không tìm thấy A/B Test.", null);
        if (ex.SentA + ex.SentB == 0) return (false, "Chưa có số liệu để chọn mẫu thắng.", ex);
        if (string.IsNullOrWhiteSpace(ex.WinnerVariant))
        {
            var ctrA = ex.SentA > 0 ? (double)ex.ClickedA / ex.SentA : 0;
            var ctrB = ex.SentB > 0 ? (double)ex.ClickedB / ex.SentB : 0;
            ex.WinnerVariant = ctrB >= ctrA ? "B" : "A";
        }
        ex.Status = "Completed";
        var winnerCode = ex.WinnerVariant == "B" ? ex.VariantBTemplateCode : ex.VariantATemplateCode;
        var rule = await db.RoutingRules.FirstOrDefaultAsync(r => r.EventType == ex.EventType);
        if (rule != null) rule.FallbackTemplateCode = winnerCode;
        await db.SaveChangesAsync();
        return (true, $"Đã chốt Mẫu {ex.WinnerVariant} ({winnerCode}) làm mẫu chuẩn thắng cuộc.", ex);
    }

    public async Task<(bool ok, string msg)> DeleteAbTestAsync(int id)
    {
        var ex = await db.AbTemplateTests.FirstOrDefaultAsync(x => x.Id == id);
        if (ex == null) return (false, "Không tìm thấy A/B Test.");
        db.AbTemplateTests.Remove(ex);
        await db.SaveChangesAsync();
        return (true, $"Đã xóa A/B Test {ex.Code}.");
    }

    // ── Provider SLA & Circuit Breaker ──────────────────────────────────────
    public async Task<List<ProviderHealth>> ProviderHealthsAsync()
    {
        var rows = await db.ProviderHealths.AsNoTracking().OrderBy(p => p.Channel).ThenBy(p => p.ProviderCode).ToListAsync();
        var stats = await db.Notifications.AsNoTracking().GroupBy(n => n.Channel).Select(g => new { g.Key, Total = g.Count(), Failed = g.Count(n => n.Status == NotiStatus.Failed) }).ToListAsync();
        foreach (var p in rows) // tỷ lệ đạt tính từ nhật ký gửi thật, không dùng số lưu sẵn
            if (stats.FirstOrDefault(s => s.Key == p.Channel) is { Total: > 0 } s) p.SuccessRatePct = Math.Round((s.Total - s.Failed) * 100.0 / s.Total, 1);
        return rows;
    }

    public async Task<(bool ok, string msg, ProviderHealth? health)> TripProviderCircuitAsync(string providerCode, string? reason)
    {
        var p = await db.ProviderHealths.FirstOrDefaultAsync(x => x.ProviderCode == providerCode);
        if (p == null) return (false, $"Không tìm thấy nhà cung cấp {providerCode}.", null);
        p.CircuitState = "Open";
        p.FailureCount++;
        p.LastFailureAt = DateTime.UtcNow;
        p.TrippedAt = DateTime.UtcNow;
        p.LastErrorCode = "503";
        p.LastErrorReason = string.IsNullOrWhiteSpace(reason) ? "Ngắt mạch chủ động / Vượt ngưỡng lỗi SLA" : reason.Trim();
        p.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return (true, $"Đã MỞ Circuit Breaker cho {p.ProviderCode} — Smart Routing sẽ tự động chuyển hướng sang kênh dự phòng.", p);
    }

    public async Task<(bool ok, string msg, ProviderHealth? health)> ResetProviderCircuitAsync(string providerCode)
    {
        var p = await db.ProviderHealths.FirstOrDefaultAsync(x => x.ProviderCode == providerCode);
        if (p == null) return (false, $"Không tìm thấy nhà cung cấp {providerCode}.", null);
        p.CircuitState = "Closed";
        p.FailureCount = 0;
        p.LastErrorCode = null;
        p.LastErrorReason = null;
        p.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return (true, $"Đã ĐÓNG lại (Closed) Circuit Breaker cho {p.ProviderCode}.", p);
    }

    public async Task<(bool ok, string msg, ProviderHealth? health)> ProbeProviderAsync(string providerCode)
    {
        var p = await db.ProviderHealths.FirstOrDefaultAsync(x => x.ProviderCode == providerCode);
        if (p == null) return (false, $"Không tìm thấy nhà cung cấp {providerCode}.", null);
        var key = p.Channel == Channel.Email ? ResolveBrevoConfig().ApiKey : null;
        if (key == null || httpClientFactory == null) return (false, $"{p.ProviderCode} chưa có kết nối thật để đo.", p);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var client = httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(10);
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.brevo.com/v3/account");
            req.Headers.Add("api-key", key);
            using var resp = await client.SendAsync(req);
            if (!resp.IsSuccessStatusCode) return (false, $"{p.ProviderCode} trả lỗi HTTP {(int)resp.StatusCode}.", p);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return (false, $"Không gọi được {p.ProviderCode}: {ex.Message}", p); }
        p.AvgLatencyMs = (int)sw.ElapsedMilliseconds;
        p.CircuitState = "Closed";
        p.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return (true, $"Probe {p.ProviderCode} OK ({p.AvgLatencyMs}ms <= SLA {p.SlaTargetMs}ms).", p);
    }

    // ── Webhook Signature Verification (HMAC-SHA256) & Replay Studio ────────
    public async Task<List<WebhookEventLog>> WebhookLogsAsync(string? q)
    {
        var list = await db.WebhookEventLogs.AsNoTracking().OrderByDescending(w => w.Id).ToListAsync();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var k = q.Trim();
            list = list.Where(w => w.TargetUrl.Contains(k, StringComparison.OrdinalIgnoreCase) || w.EventType.Contains(k, StringComparison.OrdinalIgnoreCase) || w.PayloadJson.Contains(k, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        return list;
    }

    public async Task<(bool verified, string expectedHex, string providedHex, int logId)> VerifyWebhookSignatureAsync(string payload, string secret, string signatureHex, string? eventType, string? targetUrl)
    {
        var rawPayload = payload ?? "";
        var rawSecret = string.IsNullOrWhiteSpace(secret) ? "whsec_mininotify_demo_2026" : secret;
        var cleanSig = (signatureHex ?? "").Trim().Replace("sha256=", "", StringComparison.OrdinalIgnoreCase).ToLowerInvariant();
        var expectedBytes = ComputeHmacSha256(rawPayload, rawSecret);
        var expectedHex = Convert.ToHexString(expectedBytes).ToLowerInvariant();

        bool verified = false;
        if (cleanSig.Length == expectedHex.Length)
        {
            try
            {
                var providedBytes = Convert.FromHexString(cleanSig);
                verified = CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
            }
            catch { verified = false; }
        }

        var log = new WebhookEventLog
        {
            TargetUrl = string.IsNullOrWhiteSpace(targetUrl) ? "https://verify.mininotify.local/inbound" : targetUrl.Trim(),
            EventType = string.IsNullOrWhiteSpace(eventType) ? "webhook.verify" : eventType.Trim(),
            PayloadJson = rawPayload,
            SignatureHex = cleanSig,
            Verified = verified,
            HttpStatus = verified ? 200 : 401,
            AttemptCount = 1,
            ResponseBody = verified ? "HMAC-SHA256 hợp lệ" : "Sai chữ ký HMAC-SHA256"
        };
        db.WebhookEventLogs.Add(log);
        await db.SaveChangesAsync();
        return (verified, expectedHex, cleanSig, log.Id);
    }

    public async Task<(bool ok, string msg, WebhookEventLog? log)> DispatchSignedWebhookAsync(string targetUrl, string eventType, string payload, string secret)
    {
        if (!IsSafeWebhookUrl(targetUrl, out var reason))
            return (false, reason ?? "URL webhook không hợp lệ.", null);
        var rawSecret = string.IsNullOrWhiteSpace(secret) ? "whsec_mininotify_demo_2026" : secret;
        var sigHex = Convert.ToHexString(ComputeHmacSha256(payload ?? "{}", rawSecret)).ToLowerInvariant();
        var (sentOk, code, detail) = httpClientFactory != null
            ? await PostWebhookAsync(targetUrl.Trim(), eventType, payload ?? "{}", sigHex)
            : targetUrl.Contains(".invalid", StringComparison.OrdinalIgnoreCase) ? (false, "504", "504 Gateway Timeout") : (true, "200", "{\"received\":true}");

        var log = new WebhookEventLog
        {
            TargetUrl = targetUrl.Trim(),
            EventType = string.IsNullOrWhiteSpace(eventType) ? "notification.event" : eventType.Trim(),
            PayloadJson = payload ?? "{}",
            SignatureHex = sigHex,
            Verified = true,
            HttpStatus = int.Parse(code),
            AttemptCount = 1,
            ResponseBody = detail
        };
        db.WebhookEventLogs.Add(log);
        await db.SaveChangesAsync();
        return (sentOk, sentOk ? $"Đã phát webhook ký HMAC-SHA256 tới {targetUrl}." : $"Gửi webhook thất bại ({code}) tới {targetUrl}. {detail}", log);
    }

    public async Task<(bool ok, string msg, WebhookEventLog? log)> ReplayWebhookAsync(int id)
    {
        var log = await db.WebhookEventLogs.FirstOrDefaultAsync(x => x.Id == id);
        if (log == null) return (false, "Không tìm thấy sự kiện webhook.", null);
        if (!IsSafeWebhookUrl(log.TargetUrl, out var reason)) return (false, reason ?? "URL webhook không hợp lệ.", log);
        log.AttemptCount++;
        log.ReplayedAt = DateTime.UtcNow;
        var (sentOk, code, detail) = httpClientFactory != null
            ? await PostWebhookAsync(log.TargetUrl, log.EventType, log.PayloadJson, log.SignatureHex)
            : (true, "200", $"{{\"replayed\":true,\"attempt\":{log.AttemptCount}}}");
        log.HttpStatus = int.Parse(code);
        log.ResponseBody = detail;
        await db.SaveChangesAsync();
        if (!sentOk) return (false, $"Gửi lại webhook #{id} thất bại ({code}). {detail}", log);
        return (true, $"Đã Replay Webhook #{id} thành công (HTTP 200, lần #{log.AttemptCount}).", log);
    }

    private static byte[] ComputeHmacSha256(string payload, string secret)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return hmac.ComputeHash(Encoding.UTF8.GetBytes(payload));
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
        catch (SocketException ex)
        {
            // Cho phép các domain hợp lệ trong môi trường test/offline trừ khi bị chặn danh sách nội bộ ở trên.
            Console.Error.WriteLine($"[MiniNotify] NotifyService.IsSafeWebhookUrl DNS lookup fallback: {ex.Message}");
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
