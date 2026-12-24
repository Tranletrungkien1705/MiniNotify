using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using MiniNotify.Data;
using MiniNotify.Models;
using VinaCore.Core;
using VinaCore.Core.Copilot;

namespace MiniNotify.Services;

public static class NotifyPlatformRegistration
{
    public static IServiceCollection AddMiniNotifyVinaPlatform(this IServiceCollection services, string connectionString)
    {
        services.AddDataProtection();
        services.AddSingleton<IVinaCopilotTool, NotifyGetProviderSlaAndCircuitTool>();
        services.AddSingleton<IVinaCopilotTool, NotifyListDlqFailedMessagesTool>();
        services.AddSingleton<IVinaCopilotTool, NotifySendTestNotificationDraftTool>();
        services.AddSingleton<IVinaCopilotTool, NotifyGetZnsCostSavingsBiTool>();

        services.AddVinaCorePlatform(opts =>
        {
            opts.ConnectionString = connectionString;
            opts.SystemCode = "MiniNotify";
            opts.GeminiModel = VinaGeminiOpenAiClient.DefaultGeminiModel;
            opts.Persona = new VinaCopilotPersona(
                BotName: "NotifyCopilot",
                SystemCode: "MiniNotify",
                RoleTitle: "Trợ lý Vận hành ZNS/SMS/Email, Marketing & SLA",
                WelcomeMessage: "Xin chào! Tôi là NotifyCopilot — trợ lý điều phối thông báo đa kênh MiniNotify. Tôi hỗ trợ kiểm tra sức khỏe Provider SLA & Circuit Breaker, rà soát hàng đợi lỗi Dead-Letter Queue (DLQ), phân tích BI tiết kiệm chi phí ZNS và gửi thông báo thử nghiệm (luôn có Thẻ Xác Nhận trước khi phát tin).",
                SuggestedPrompts:
                [
                    "Kiểm tra trạng thái Provider SLA và Circuit Breaker hiện tại",
                    "Báo cáo BI chi phí và mức tiết kiệm nhờ ZNS",
                    "Danh sách tin nhắn lỗi trong Dead-Letter Queue (DLQ)",
                    "Gửi thử thông báo Zalo tới 0901234567 nội dung Kiểm tra vận hành ZNS"
                ],
                SystemInstruction: "Luôn gọi tool nghiệp vụ MiniNotify để kiểm tra sức khỏe nhà cung cấp SLA/Circuit Breaker, danh sách DLQ, báo cáo tiết kiệm chi phí ZNS BI hoặc gửi thử thông báo (luôn qua Confirm Card).");
            opts.ResolveActor = NotifyActorAuth.ResolveActor;
        });

        return services;
    }
}

public static class NotifyActorAuth
{
    public const string SessionCookieName = "vc_notify_session";
    private const string SessionPurpose = "MiniNotify.WorkspaceSession.v1";

    private sealed record NotifyWorkspaceSession(string UserId, string? Email, string FullName, string Role, long Exp);

    public static CopilotActorContext ResolveActor(HttpContext http)
    {
        var tenantId = http.RequestServices.GetService<ITenantContext>()?.OrgId.ToString()
            ?? TenantContext.DefaultOrgId.ToString();

        var user = http.User;
        if (user.Identity?.IsAuthenticated == true)
        {
            var uid = user.FindFirstValue("sub")
                ?? user.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? user.FindFirstValue("email")
                ?? user.Identity.Name
                ?? "authenticated-user";
            var email = user.FindFirstValue("email") ?? user.FindFirstValue(ClaimTypes.Email);
            var fullName = user.FindFirstValue("name") ?? user.FindFirstValue(ClaimTypes.Name) ?? email ?? uid;
            var rawRoles = user.FindAll(ClaimTypes.Role)
                .Concat(user.FindAll("role"))
                .Concat(user.FindAll("roles"))
                .SelectMany(c => c.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var mappedRoles = rawRoles.Count > 0
                ? rawRoles.SelectMany(MapRole).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                : ["User"];

            return new CopilotActorContext(
                UserId: uid,
                Email: email,
                FullName: fullName,
                Roles: mappedRoles,
                TenantId: tenantId,
                IpAddress: http.Connection.RemoteIpAddress?.ToString());
        }

        if (http.Request.Cookies.TryGetValue(SessionCookieName, out var token) && !string.IsNullOrWhiteSpace(token))
        {
            try
            {
                var dp = http.RequestServices.GetService<IDataProtectionProvider>()
                    ?? DataProtectionProvider.Create("MiniNotify");
                var json = dp.CreateProtector(SessionPurpose).Unprotect(token);
                var payload = JsonSerializer.Deserialize<NotifyWorkspaceSession>(json);
                if (payload is not null && payload.Exp > DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                {
                    return new CopilotActorContext(
                        UserId: payload.UserId,
                        Email: payload.Email,
                        FullName: payload.FullName,
                        Roles: MapRole(payload.Role),
                        TenantId: tenantId,
                        IpAddress: http.Connection.RemoteIpAddress?.ToString());
                }
            }
            catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("[VinaCore] Suppressed error: {0}", ex.Message); }
        }

        return new CopilotActorContext(
            UserId: "guest",
            Email: null,
            FullName: "Khách truy cập",
            Roles: ["Guest"],
            TenantId: tenantId,
            IpAddress: http.Connection.RemoteIpAddress?.ToString());
    }

    public static string ProtectSessionCookie(IDataProtectionProvider provider, string userId, string? email, string fullName, string role)
    {
        var payload = new NotifyWorkspaceSession(
            userId,
            email,
            fullName,
            role,
            DateTimeOffset.UtcNow.AddHours(12).ToUnixTimeSeconds());
        return provider.CreateProtector(SessionPurpose).Protect(JsonSerializer.Serialize(payload));
    }

    public static IReadOnlyList<string> MapRole(string? role) => (role ?? "").Trim().ToLowerInvariant() switch
    {
        "admin" => ["Admin", "Vận hành ZNS/SMS/Email", "Marketing"],
        "vận hành zns/sms/email" or "van hanh zns/sms/email" or "vận hành" or "van hanh" or "ops" => ["Vận hành ZNS/SMS/Email", "Marketing"],
        "marketing" or "mkt" => ["Marketing"],
        _ => ["Guest"]
    };
}

internal static partial class NotifyToolHelpers
{
    public static void ApplyTenant(IServiceScope scope, CopilotActorContext actor)
    {
        if (Guid.TryParse(actor.TenantId, out var orgId))
        {
            scope.ServiceProvider.GetRequiredService<ITenantContext>().OrgId = orgId;
        }
    }

    public static string Arg(IReadOnlyDictionary<string, object?> args, params string[] keys)
    {
        foreach (var k in keys)
        {
            if (args.TryGetValue(k, out var val) && val is not null)
            {
                var s = val.ToString()?.Trim();
                if (!string.IsNullOrWhiteSpace(s)) return s;
            }
        }
        return string.Empty;
    }

    public static string? ExtractPhone(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var m = PhoneRegex().Match(raw);
        return m.Success ? m.Value : null;
    }

    public static string? ExtractEmail(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var m = EmailRegex().Match(raw);
        return m.Success ? m.Value : null;
    }

    public static string? ExtractTemplateCode(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var m = TemplateCodeRegex().Match(raw);
        return m.Success ? m.Value.ToUpperInvariant() : null;
    }

    public static string ExtractTestBody(string prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt)) return "Thông báo kiểm tra vận hành từ NotifyCopilot.";
        var m = BodyAfterKeywordRegex().Match(prompt);
        if (m.Success && !string.IsNullOrWhiteSpace(m.Groups[1].Value))
        {
            return m.Groups[1].Value.Trim();
        }
        return $"[NotifyCopilot Test] {prompt.Trim()}";
    }

    [GeneratedRegex(@"\b0[35789]\d{8}\b")]
    private static partial Regex PhoneRegex();

    [GeneratedRegex(@"\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\b")]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"\b(?:ZNS|SMS|INV|ORDER)[_-][A-Z0-9_]+\b", RegexOptions.IgnoreCase)]
    private static partial Regex TemplateCodeRegex();

    [GeneratedRegex(@"(?:nội dung|noi dung|body)\s*[:=]?\s*(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex BodyAfterKeywordRegex();
}

public sealed class NotifyGetProviderSlaAndCircuitTool(IServiceScopeFactory scopeFactory) : IVinaCopilotTool
{
    public string Name => "get_provider_sla_and_circuit_status";
    public string DisplayName => "Trạng thái Provider SLA & Circuit Breaker";
    public string Description => "Kiểm tra độ trễ trung bình, ngưỡng SLA, tỷ lệ thành công và trạng thái cầu dao Circuit Breaker (Closed/HalfOpen/Open) của ZaloOA, SMSBrand, SMTP, FCM, WebhookHTTP.";
    public CopilotAccessMode AccessMode => CopilotAccessMode.ReadOnly;
    public IReadOnlyList<string> AllowedRoles => ["Vận hành ZNS/SMS/Email", "Marketing", "Admin", "Guest"];
    public IReadOnlyList<VinaCopilotParameter> Parameters =>
    [
        new("query", "string", "Tên nhà cung cấp hoặc kênh (tùy chọn)", false)
    ];
    public IReadOnlyList<string> VietnameseKeywords =>
        ["provider", "nha cung cap", "sla", "circuit", "cau dao", "ngat mach", "suc khoe", "zalooa", "smsbrand", "smtp"];

    public async Task<CopilotToolResult> ExecuteAsync(
        IReadOnlyDictionary<string, object?> arguments,
        CopilotActorContext actor,
        CancellationToken ct = default)
    {
        using var scope = scopeFactory.CreateScope();
        NotifyToolHelpers.ApplyTenant(scope, actor);
        var svc = scope.ServiceProvider.GetRequiredService<INotifyService>();

        var providers = await svc.ProviderHealthsAsync();
        var openCount = providers.Count(p => p.CircuitState != "Closed");
        var slaMetCount = providers.Count(p => p.AvgLatencyMs <= p.SlaTargetMs && p.CircuitState == "Closed");

        var rows = providers.Select(p => (IReadOnlyList<string>)
        [
            p.ProviderCode,
            Ui.Chan(p.Channel).text,
            p.CircuitState,
            $"{p.AvgLatencyMs} / {p.SlaTargetMs} ms",
            $"{p.SuccessRatePct:N1}%",
            p.FailureCount.ToString(CultureInfo.InvariantCulture),
            p.AvgLatencyMs <= p.SlaTargetMs && p.CircuitState == "Closed" ? "Đạt SLA" : (p.LastErrorReason ?? "Cảnh báo SLA")
        ]).ToList();

        return new CopilotToolResult(
            Summary: $"Giám sát {providers.Count} nhà cung cấp viễn thông: **{slaMetCount}/{providers.Count}** đạt SLA, **{openCount}** Circuit Breaker đang mở/nửa mở.",
            Table: rows.Count > 0
                ? new CopilotTableData("Sức khỏe Provider SLA & Circuit Breaker", ["Provider", "Kênh", "Circuit", "Latency / SLA", "Tỷ lệ OK", "Lỗi", "Đánh giá"], rows)
                : null,
            ExportLinks:
            [
                new CopilotExportLink("Xuất Excel BI", "xlsx", "/api/v1/export/bi.xlsx"),
                new CopilotExportLink("In PDF BI", "pdf", "/api/v1/export/bi.pdf")
            ]);
    }
}

public sealed class NotifyListDlqFailedMessagesTool(IServiceScopeFactory scopeFactory) : IVinaCopilotTool
{
    public string Name => "list_dlq_failed_messages";
    public string DisplayName => "Danh sách tin lỗi Dead-Letter Queue (DLQ)";
    public string Description => "Liệt kê các thông báo thất bại đang nằm trong hàng đợi Dead-Letter Queue (DLQ) cần xử lý hoặc requeue.";
    public CopilotAccessMode AccessMode => CopilotAccessMode.ReadOnly;
    public IReadOnlyList<string> AllowedRoles => ["Vận hành ZNS/SMS/Email", "Admin"];
    public IReadOnlyList<VinaCopilotParameter> Parameters =>
    [
        new("query", "string", "Số điện thoại, email hoặc lý do lỗi (tùy chọn)", false)
    ];
    public IReadOnlyList<string> VietnameseKeywords =>
        ["dlq", "dead letter", "dead-letter", "tin loi", "that bai", "failed", "hang doi loi", "xu ly loi"];

    public async Task<CopilotToolResult> ExecuteAsync(
        IReadOnlyDictionary<string, object?> arguments,
        CopilotActorContext actor,
        CancellationToken ct = default)
    {
        using var scope = scopeFactory.CreateScope();
        NotifyToolHelpers.ApplyTenant(scope, actor);
        var svc = scope.ServiceProvider.GetRequiredService<INotifyService>();

        var query = NotifyToolHelpers.Arg(arguments, "query");
        var norm = VinaVietnameseIntentRouter.Normalize(query);
        var isGeneric = string.IsNullOrWhiteSpace(norm)
            || ((norm.Contains("dlq") || norm.Contains("dead letter") || norm.Contains("tin loi") || norm.Contains("that bai"))
                && !norm.Contains('@') && !Regex.IsMatch(norm, @"\d{6,}"));

        var activeDlq = await svc.DlqNotificationsAsync(null, isGeneric ? null : query, includeResolved: false);
        var list = activeDlq;
        var modeNote = "đang chờ xử lý";

        if (list.Count == 0)
        {
            list = await svc.DlqNotificationsAsync(null, isGeneric ? null : query, includeResolved: true);
            modeNote = "gần nhất (hiện 0 tin DLQ chưa xử lý)";
        }

        var rows = list.Take(12).Select(n => (IReadOnlyList<string>)
        [
            $"#{n.Id}",
            Ui.Chan(n.Channel).text,
            n.ToAddress,
            n.DlqReason ?? n.Error ?? "Lỗi gửi",
            $"{n.RetryCount}/{n.MaxRetries}",
            n.DlqResolved ? "Đã xử lý" : "Chờ DLQ"
        ]).ToList();

        return new CopilotToolResult(
            Summary: $"Dead-Letter Queue: có **{activeDlq.Count}** thông báo lỗi chưa xử lý (đang hiển thị {rows.Count} bản ghi {modeNote}).",
            Table: rows.Count > 0
                ? new CopilotTableData("Hàng đợi lỗi Dead-Letter Queue (DLQ)", ["ID", "Kênh", "Người nhận", "Lý do lỗi", "Retry", "Trạng thái"], rows)
                : null,
            ExportLinks:
            [
                new CopilotExportLink("Xuất Excel Nhật ký", "xlsx", "/api/v1/export/notifications.xlsx"),
                new CopilotExportLink("In PDF Nhật ký", "pdf", "/api/v1/export/notifications.pdf")
            ]);
    }
}

public sealed class NotifySendTestNotificationDraftTool(IServiceScopeFactory scopeFactory) : IVinaCopilotTool
{
    public string Name => "send_test_notification_draft";
    public string DisplayName => "Gửi thử thông báo đa kênh (ZNS / SMS / Email)";
    public string Description => "Thực thi gửi 1 thông báo kiểm thử thật qua kênh Zalo ZNS, SMS, Email hoặc theo Template (luôn yêu cầu Thẻ Xác Nhận).";
    public CopilotAccessMode AccessMode => CopilotAccessMode.Mutating;
    public IReadOnlyList<string> AllowedRoles => ["Vận hành ZNS/SMS/Email", "Admin"];
    public IReadOnlyList<VinaCopilotParameter> Parameters =>
    [
        new("channel", "string", "Kênh gửi: Zalo, Sms, Email, Push", false, ["Zalo", "Sms", "Email", "Push"]),
        new("to", "string", "Số điện thoại (09...) hoặc Email người nhận", true),
        new("templateCode", "string", "Mã mẫu thông báo (tùy chọn, VD: ZNS_COD_CONFIRM)", false),
        new("subject", "string", "Tiêu đề thông báo (cho Email/Push)", false),
        new("body", "string", "Nội dung tin nhắn kiểm thử", false),
        new("query", "string", "Yêu cầu gửi thử đầy đủ", false)
    ];
    public IReadOnlyList<string> VietnameseKeywords =>
        ["gui thu", "gui thong bao", "send test", "gui tin", "gui zns", "test zns", "test sms", "test email", "phat tin"];

    public async Task<CopilotToolResult> ExecuteAsync(
        IReadOnlyDictionary<string, object?> arguments,
        CopilotActorContext actor,
        CancellationToken ct = default)
    {
        using var scope = scopeFactory.CreateScope();
        NotifyToolHelpers.ApplyTenant(scope, actor);
        var svc = scope.ServiceProvider.GetRequiredService<INotifyService>();

        var query = NotifyToolHelpers.Arg(arguments, "query");
        var norm = VinaVietnameseIntentRouter.Normalize(query);

        var rawTo = NotifyToolHelpers.Arg(arguments, "to", "phone", "email");
        var extractedEmail = NotifyToolHelpers.ExtractEmail(rawTo) ?? NotifyToolHelpers.ExtractEmail(query);
        var extractedPhone = NotifyToolHelpers.ExtractPhone(rawTo) ?? NotifyToolHelpers.ExtractPhone(query);

        var channelArg = NotifyToolHelpers.Arg(arguments, "channel");
        Channel channel;
        if (Enum.TryParse<Channel>(channelArg, true, out var parsedCh))
        {
            channel = parsedCh;
        }
        else if (channelArg.Equals("ZNS", StringComparison.OrdinalIgnoreCase))
        {
            channel = Channel.Zalo;
        }
        else if (!string.IsNullOrWhiteSpace(extractedEmail) || norm.Contains("email") || norm.Contains("smtp"))
        {
            channel = Channel.Email;
        }
        else if (norm.Contains("sms"))
        {
            channel = Channel.Sms;
        }
        else if (norm.Contains("push"))
        {
            channel = Channel.Push;
        }
        else
        {
            channel = Channel.Zalo;
        }

        var target = !string.IsNullOrWhiteSpace(rawTo)
            ? rawTo
            : channel == Channel.Email
                ? (extractedEmail ?? "ops@mininotify.vn")
                : channel == Channel.Push
                    ? "fcm-device-demo-01"
                    : (extractedPhone ?? "0901234567");

        var tplCode = NotifyToolHelpers.Arg(arguments, "templateCode");
        if (string.IsNullOrWhiteSpace(tplCode))
        {
            tplCode = NotifyToolHelpers.ExtractTemplateCode(query) ?? string.Empty;
        }

        var subject = NotifyToolHelpers.Arg(arguments, "subject");
        if (string.IsNullOrWhiteSpace(subject))
        {
            subject = $"[Test {Ui.Chan(channel).text}] Thông báo kiểm thử MiniNotify";
        }

        var body = NotifyToolHelpers.Arg(arguments, "body");
        if (string.IsNullOrWhiteSpace(body))
        {
            body = NotifyToolHelpers.ExtractTestBody(query);
        }

        SendResult res;
        if (!string.IsNullOrWhiteSpace(tplCode))
        {
            res = await svc.SendByTemplateAsync(tplCode, target, new Dictionary<string, string>
            {
                ["name"] = actor.FullName ?? "Khách hàng",
                ["orderCode"] = "DH-TEST-01",
                ["codAmount"] = "550.000",
                ["otp"] = "482910"
            });
        }
        else
        {
            res = await svc.SendDirectAsync(channel, target, subject, body);
        }

        var entityCode = $"NTF-{res.id}";
        var saved = res.id > 0 ? await svc.GetNotificationAsync(res.id) : null;

        return new CopilotToolResult(
            Summary: res.ok
                ? $"{(saved?.ResultCode == NotifyService.SimCode ? "Chưa gửi tới khách, chỉ lưu" : "Đã gửi thử")} thông báo **{entityCode}** qua kênh **{Ui.Chan(saved?.Channel ?? channel).text}** tới `{target}` (Trạng thái: {res.status}, Chi phí: {(saved?.UnitCostVnd ?? 0m):N0}đ)."
                : $"Gửi thử thông báo #{res.id} thất bại ({res.status}): {res.msg}",
            Table: new CopilotTableData(
                "Kết quả gửi thử thông báo",
                ["Mã tin", "Kênh / Provider", "Người nhận", "Trạng thái", "Chi phí (VNĐ)", "Chi tiết"],
                [[
                    entityCode,
                    $"{Ui.Chan(saved?.Channel ?? channel).text} ({saved?.Provider ?? "—"})",
                    target,
                    res.status,
                    $"{(saved?.UnitCostVnd ?? 0m):N0}đ",
                    res.msg
                ]]),
            ExportLinks:
            [
                new CopilotExportLink("Xuất Excel Nhật ký", "xlsx", "/api/v1/export/notifications.xlsx"),
                new CopilotExportLink("In PDF Nhật ký", "pdf", "/api/v1/export/notifications.pdf")
            ],
            EntityCode: entityCode);
    }
}

public sealed class NotifyGetZnsCostSavingsBiTool(IServiceScopeFactory scopeFactory) : IVinaCopilotTool
{
    public string Name => "get_zns_cost_savings_bi";
    public string DisplayName => "Báo cáo BI Chi phí & Tiết kiệm ZNS";
    public string Description => "Phân tích tỷ lệ tiếp nhận/xác nhận giao, hiệu quả Auto-Fallback và tổng chi phí tiết kiệm được khi ưu tiên Zalo ZNS thay SMS.";
    public CopilotAccessMode AccessMode => CopilotAccessMode.ReadOnly;
    public IReadOnlyList<string> AllowedRoles => ["Vận hành ZNS/SMS/Email", "Marketing", "Admin"];
    public IReadOnlyList<VinaCopilotParameter> Parameters =>
    [
        new("query", "string", "Phạm vi báo cáo BI (tùy chọn)", false)
    ];
    public IReadOnlyList<string> VietnameseKeywords =>
        ["tiet kiem zns", "chi phi zns", "hieu qua zns", "bao cao zns", "tiet kiem", "chi phi", "cost", "bi", "ty le giao", "delivery rate", "bao cao", "savings"];

    public async Task<CopilotToolResult> ExecuteAsync(
        IReadOnlyDictionary<string, object?> arguments,
        CopilotActorContext actor,
        CancellationToken ct = default)
    {
        using var scope = scopeFactory.CreateScope();
        NotifyToolHelpers.ApplyTenant(scope, actor);
        var svc = scope.ServiceProvider.GetRequiredService<INotifyService>();

        var bi = await svc.NotifyBiAsync();
        var rows = bi.ByChannel.Select(c => (IReadOnlyList<string>)
        [
            c.Channel,
            c.Total.ToString(CultureInfo.InvariantCulture),
            $"{c.DeliveryRatePct:N1}%",
            $"{c.ConfirmedRatePct:N1}%",
            $"{c.TotalCostVnd:N0}đ",
            $"{c.AvgCostVnd:N0}đ"
        ]).ToList();

        rows.Add([
            "TỔNG HỢP / TIẾT KIỆM ZNS",
            bi.Total.ToString(CultureInfo.InvariantCulture),
            $"{bi.AcceptanceRatePct:N1}%",
            $"{bi.ConfirmedDeliveryRatePct:N1}%",
            $"{bi.TotalCostVnd:N0}đ",
            $"Tiết kiệm: {bi.ZnsSavingsVnd:N0}đ"
        ]);

        return new CopilotToolResult(
            Summary: $"BI MiniNotify: tổng **{bi.Total}** lượt gửi (Tiếp nhận {bi.AcceptanceRatePct:N1}%, Auto-Fallback cứu {bi.FallbackRescueRatePct:N1}%), tổng chi phí **{bi.TotalCostVnd:N0}đ**, ước tính tiết kiệm nhờ ZNS thay SMS: **{bi.ZnsSavingsVnd:N0}đ**.",
            Table: new CopilotTableData("Báo cáo BI Hiệu quả & Chi phí Kênh gửi", ["Kênh", "Lượt gửi", "Tiếp nhận %", "Đã giao %", "Tổng chi phí", "Đơn giá TB / Tiết kiệm"], rows),
            ExportLinks:
            [
                new CopilotExportLink("Xuất Excel BI", "xlsx", "/api/v1/export/bi.xlsx"),
                new CopilotExportLink("In PDF BI", "pdf", "/api/v1/export/bi.pdf")
            ]);
    }
}
