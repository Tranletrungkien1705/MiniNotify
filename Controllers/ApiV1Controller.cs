using Microsoft.AspNetCore.Mvc;
using MiniNotify.Data;
using MiniNotify.Models;
using MiniNotify.Services;

namespace MiniNotify.Controllers;

[ApiController]
[Route("api/v1")]
[Produces("application/json")]
public class ApiV1Controller(INotifyService svc, ICache cache, ITenantContext tenant) : ControllerBase
{
    [HttpGet("dashboard")]
    public async Task<IActionResult> Dashboard()
    {
        var key = $"noti:dash:{tenant.OrgId}";
        var hit = await cache.GetAsync<DashDto>(key);
        if (hit != null) { Response.Headers["X-Cache"] = "HIT"; return Ok(hit); }
        var d = await svc.DashboardAsync();
        var bi = await svc.NotifyBiAsync();
        var dto = new DashDto(
            d.Total, d.Sent, d.Delivered, d.Failed,
            d.ByChannel.Select(kv => new ByChannelDto(Ui.Chan(kv.Key).text, kv.Value)).ToList(),
            bi.DlqActiveCount,
            bi.FallbackRescueRatePct,
            bi.TotalCostVnd,
            bi.ZnsSavingsVnd);
        await cache.SetAsync(key, dto, TimeSpan.FromSeconds(30));
        Response.Headers["X-Cache"] = "MISS";
        return Ok(dto);
    }

    // ── Templates, Versioning & Variable Tester ─────────────────────────────
    [HttpGet("templates")]
    public async Task<IActionResult> Templates([FromQuery] string? q = null, [FromQuery] Channel? channel = null, [FromQuery] int? page = null, [FromQuery] int? pageSize = null)
    {
        var all = (await svc.TemplatesAsync())
            .Where(t => !channel.HasValue || t.Channel == channel.Value)
            .Where(t => string.IsNullOrWhiteSpace(q) || t.Code.Contains(q, StringComparison.OrdinalIgnoreCase) || t.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || t.Body.Contains(q, StringComparison.OrdinalIgnoreCase))
            .Select(ToTemplateDto)
            .ToList();
        return page.HasValue ? Ok(NotifyService.Paginate(all, page.Value, pageSize ?? 15)) : Ok(all);
    }

    [HttpPost("templates")]
    public async Task<IActionResult> SaveTemplate([FromBody] TemplateReq r)
    {
        var (ok, msg, id) = await svc.SaveTemplateAsync(new Template
        {
            Id = r.Id, Code = r.Code ?? "", Name = r.Name, Channel = (Channel)r.Channel,
            Category = r.Category ?? "Transactional", Subject = r.Subject ?? "", Body = r.Body ?? "",
            ExternalTemplateId = r.ExternalTemplateId, SampleDataJson = r.SampleDataJson ?? "{}",
            ApprovalStatus = r.ApprovalStatus ?? "Active", Active = r.Active
        });
        if (ok) await cache.RemoveByPrefixAsync($"noti:dash:{tenant.OrgId}");
        return ok ? Ok(new { ok, id, msg }) : BadRequest(new { error = msg });
    }

    [HttpPut("templates/{id:int}")]
    public async Task<IActionResult> UpdateTemplate(int id, [FromBody] TemplateReq r)
    {
        r.Id = id;
        return await SaveTemplate(r);
    }

    [HttpDelete("templates/{id:int}")]
    public async Task<IActionResult> DeleteTemplate(int id)
    {
        var (ok, msg) = await svc.DeleteTemplateAsync(id);
        if (ok) await cache.RemoveByPrefixAsync($"noti:dash:{tenant.OrgId}");
        return ok ? Ok(new { ok, msg }) : BadRequest(new { error = msg });
    }

    [HttpGet("templates/{id:int}/versions")]
    public async Task<IActionResult> TemplateVersions(int id)
        => Ok(await svc.TemplateVersionsAsync(id));

    [HttpPost("templates/{id:int}/versions/{versionId:int}/publish")]
    public async Task<IActionResult> PublishTemplateVersion(int id, int versionId)
    {
        var (ok, msg) = await svc.PublishTemplateVersionAsync(id, versionId);
        return ok ? Ok(new { ok, msg }) : BadRequest(new { error = msg });
    }

    [HttpPost("templates/{id:int}/preview")]
    public async Task<IActionResult> PreviewTemplateById(int id, [FromBody] TemplatePreviewReq? r)
    {
        var res = await svc.PreviewTemplateAsync(id, (Channel)(r?.Channel ?? 0), r?.Subject, r?.Body, r?.Data);
        return Ok(res);
    }

    [HttpPost("templates/preview")]
    public async Task<IActionResult> PreviewTemplateAdhoc([FromBody] TemplatePreviewReq r)
    {
        var res = await svc.PreviewTemplateAsync(r.Id > 0 ? r.Id : null, (Channel)r.Channel, r.Subject, r.Body, r.Data);
        return Ok(res);
    }

    // ── Notifications CRUD & Operations ─────────────────────────────────────
    [HttpGet("notifications")]
    public async Task<IActionResult> Notifications([FromQuery] NotiStatus? status, [FromQuery] Channel? channel, [FromQuery] string? q = null, [FromQuery] string? provider = null, [FromQuery] int? page = null, [FromQuery] int? pageSize = null)
    {
        var list = (await svc.NotificationsAsync(status, channel))
            .Where(n => string.IsNullOrWhiteSpace(provider) || string.Equals(n.Provider, provider, StringComparison.OrdinalIgnoreCase))
            .Where(n => string.IsNullOrWhiteSpace(q)
                || n.ToAddress.Contains(q, StringComparison.OrdinalIgnoreCase)
                || n.Subject.Contains(q, StringComparison.OrdinalIgnoreCase)
                || n.Body.Contains(q, StringComparison.OrdinalIgnoreCase)
                || (n.TemplateName?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
                || (n.Error?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false))
            .Select(ToDto)
            .ToList();
        return page.HasValue ? Ok(NotifyService.Paginate(list, page.Value, pageSize ?? 15)) : Ok(list);
    }

    [HttpGet("notifications/{id:int}")]
    public async Task<IActionResult> Notification(int id)
    {
        var n = await svc.GetNotificationAsync(id);
        return n == null ? NotFound(new { error = "Không tìm thấy." }) : Ok(ToDto(n));
    }

    [HttpDelete("notifications/{id:int}")]
    public async Task<IActionResult> DeleteNotification(int id)
    {
        var (ok, msg) = await svc.DeleteNotificationAsync(id);
        if (ok) await cache.RemoveByPrefixAsync($"noti:dash:{tenant.OrgId}");
        return ok ? Ok(new { ok, msg }) : BadRequest(new { error = msg });
    }

    [HttpPost("send")]
    public async Task<IActionResult> Send([FromBody] SendReq r)
    {
        var res = await svc.SendDirectAsync((Channel)r.Channel, r.To ?? "", r.Subject ?? "", r.Body ?? "");
        await cache.RemoveByPrefixAsync($"noti:dash:{tenant.OrgId}");
        return res.ok ? Ok(new { id = res.id, status = res.status, msg = res.msg }) : BadRequest(new { error = res.msg });
    }

    [HttpPost("send-template")]
    public async Task<IActionResult> SendTemplate([FromBody] SendTemplateReq r)
    {
        var res = await svc.SendByTemplateAsync(r.Code ?? "", r.To ?? "", r.Data ?? new());
        await cache.RemoveByPrefixAsync($"noti:dash:{tenant.OrgId}");
        return res.ok ? Ok(new { id = res.id, status = res.status, msg = res.msg }) : BadRequest(new { error = res.msg });
    }

    [HttpPost("send-batch")]
    public async Task<IActionResult> SendBatch([FromBody] SendBatchReq r)
    {
        var res = await svc.SendBatchAsync(r.TemplateCode, (Channel)r.Channel, r.Recipients ?? new(), r.Subject ?? "", r.Body ?? "", r.Data);
        await cache.RemoveByPrefixAsync($"noti:dash:{tenant.OrgId}");
        return Ok(res);
    }

    [HttpPost("send-smart")]
    public async Task<IActionResult> SendSmart([FromBody] SmartSendReq r)
    {
        var res = await svc.SendSmartAsync(new SmartSendRequest(
            r.EventType, r.TemplateCode,
            r.PreferredChannel.HasValue ? (Channel)r.PreferredChannel.Value : null,
            r.To, r.Targets, r.Subject, r.Body, r.Data,
            r.SimulatePrimaryFail, r.SimulatedErrorCode));
        await cache.RemoveByPrefixAsync($"noti:dash:{tenant.OrgId}");
        return res.Ok ? Ok(res) : BadRequest(new { error = res.Msg, result = res });
    }

    [HttpPost("notifications/{id:int}/retry")]
    public async Task<IActionResult> Retry(int id)
    {
        var (ok, msg) = await svc.RetryAsync(id);
        await cache.RemoveByPrefixAsync($"noti:dash:{tenant.OrgId}");
        return ok ? Ok(new { ok, msg }) : BadRequest(new { ok, error = msg });
    }

    [HttpPost("notifications/{id:int}/delivered")]
    public async Task<IActionResult> Delivered(int id)
    {
        var (ok, msg) = await svc.MarkDeliveredAsync(id);
        if (ok) await cache.RemoveByPrefixAsync($"noti:dash:{tenant.OrgId}");
        return ok ? Ok(new { ok, msg }) : BadRequest(new { ok, error = msg });
    }

    // ── Dead-Letter Queue (DLQ) Workbench ───────────────────────────────────
    [HttpGet("dlq")]
    public async Task<IActionResult> Dlq([FromQuery] Channel? channel = null, [FromQuery] string? q = null, [FromQuery] bool includeResolved = false, [FromQuery] int? page = null, [FromQuery] int? pageSize = null)
    {
        var all = (await svc.DlqNotificationsAsync(channel, q, includeResolved)).Select(ToDto).ToList();
        return page.HasValue ? Ok(NotifyService.Paginate(all, page.Value, pageSize ?? 15)) : Ok(all);
    }

    [HttpPost("dlq/{id:int}/requeue")]
    public async Task<IActionResult> RequeueDlq(int id, [FromBody] RequeueDlqReq? r)
    {
        var (ok, msg) = await svc.RequeueDlqAsync(
            id,
            r?.Channel.HasValue == true ? (Channel)r.Channel.Value : null,
            r?.ToAddress,
            r?.Subject,
            r?.Body);
        await cache.RemoveByPrefixAsync($"noti:dash:{tenant.OrgId}");
        return ok ? Ok(new { ok, msg }) : BadRequest(new { ok, error = msg });
    }

    [HttpPost("dlq/bulk-retry")]
    public async Task<IActionResult> BulkRetryDlq([FromBody] BulkDlqReq r)
    {
        var res = await svc.BulkRetryDlqAsync(r.Ids ?? new());
        await cache.RemoveByPrefixAsync($"noti:dash:{tenant.OrgId}");
        return Ok(res);
    }

    [HttpPost("dlq/{id:int}/resolve")]
    public async Task<IActionResult> ResolveDlq(int id, [FromBody] ResolveDlqReq? r)
    {
        var (ok, msg) = await svc.ResolveDlqAsync(id, r?.Note);
        await cache.RemoveByPrefixAsync($"noti:dash:{tenant.OrgId}");
        return ok ? Ok(new { ok, msg }) : BadRequest(new { ok, error = msg });
    }

    // ── Routing Rules CRUD ──────────────────────────────────────────────────
    [HttpGet("routing-rules")]
    public async Task<IActionResult> RoutingRules([FromQuery] string? q = null, [FromQuery] int? page = null, [FromQuery] int? pageSize = null)
    {
        var all = (await svc.RoutingRulesAsync())
            .Where(r => string.IsNullOrWhiteSpace(q)
                || r.Code.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.EventType.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.FallbackChain.Contains(q, StringComparison.OrdinalIgnoreCase))
            .Select(r => new
            {
                r.Id, r.Code, r.Name, r.EventType, r.Priority,
                primaryChannel = (int)r.PrimaryChannel, primaryChannelText = Ui.Chan(r.PrimaryChannel).text,
                r.FallbackChain, r.FallbackTemplateCode, r.MaxRetries,
                r.CostPerPrimaryVnd, r.CostPerFallbackVnd, r.Active, r.UpdatedAt
            }).ToList();
        return page.HasValue ? Ok(NotifyService.Paginate(all, page.Value, pageSize ?? 15)) : Ok(all);
    }

    [HttpPost("routing-rules")]
    public async Task<IActionResult> CreateRoutingRule([FromBody] RoutingRuleReq r)
    {
        var (ok, msg, id) = await svc.SaveRoutingRuleAsync(new RoutingRule
        {
            Id = r.Id, Code = r.Code ?? "", Name = r.Name ?? "", EventType = r.EventType ?? "*",
            Priority = r.Priority, PrimaryChannel = (Channel)r.PrimaryChannel,
            FallbackChain = r.FallbackChain ?? "", FallbackTemplateCode = r.FallbackTemplateCode,
            MaxRetries = r.MaxRetries, CostPerPrimaryVnd = r.CostPerPrimaryVnd, CostPerFallbackVnd = r.CostPerFallbackVnd,
            Active = r.Active
        });
        return ok ? Ok(new { ok, msg, id }) : BadRequest(new { error = msg });
    }

    [HttpPut("routing-rules/{id:int}")]
    public async Task<IActionResult> UpdateRoutingRule(int id, [FromBody] RoutingRuleReq r)
    {
        r.Id = id;
        return await CreateRoutingRule(r);
    }

    [HttpDelete("routing-rules/{id:int}")]
    public async Task<IActionResult> DeleteRoutingRule(int id)
    {
        var (ok, msg) = await svc.DeleteRoutingRuleAsync(id);
        return ok ? Ok(new { ok, msg }) : BadRequest(new { error = msg });
    }

    // ── Orgs & Multi-Tenant Switcher ────────────────────────────────────────
    [HttpGet("orgs")]
    public async Task<IActionResult> Orgs([FromQuery] string? q = null, [FromQuery] int? page = null, [FromQuery] int? pageSize = null)
    {
        var all = (await svc.OrgsAsync())
            .Where(o => string.IsNullOrWhiteSpace(q) || o.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || o.Code.Contains(q, StringComparison.OrdinalIgnoreCase) || (o.TaxCode?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false))
            .Select(o => new
            {
                o.Id, o.Code, o.Name, o.TaxCode, o.PlanTier, o.WebhookCallbackUrl,
                o.RateLimitPerSec, o.CreditBalanceVnd, apiKeyMasked = MaskKey(o.ApiKey),
                o.IsActive, o.CreatedAt, current = o.Id == tenant.OrgId
            }).ToList();
        return page.HasValue ? Ok(NotifyService.Paginate(all, page.Value, pageSize ?? 15)) : Ok(new { currentOrgId = tenant.OrgId, items = all });
    }

    [HttpPost("orgs")]
    public async Task<IActionResult> CreateOrg([FromBody] OrgReq r)
    {
        var (ok, msg, org) = await svc.CreateOrgAsync(new Org
        {
            Code = r.Code ?? "", Name = r.Name ?? "", TaxCode = r.TaxCode,
            PlanTier = r.PlanTier ?? "Business", WebhookCallbackUrl = r.WebhookCallbackUrl,
            RateLimitPerSec = r.RateLimitPerSec > 0 ? r.RateLimitPerSec : 50,
            CreditBalanceVnd = r.CreditBalanceVnd >= 0 ? r.CreditBalanceVnd : 10_000_000m,
            IsActive = r.IsActive
        });
        return ok ? Ok(new { ok, msg, id = org!.Id, apiKey = org.ApiKey, apiKeyMasked = MaskKey(org.ApiKey) }) : BadRequest(new { error = msg });
    }

    [HttpPut("orgs/{id:guid}")]
    public async Task<IActionResult> UpdateOrg(Guid id, [FromBody] OrgReq r)
    {
        var (ok, msg, org) = await svc.UpdateOrgAsync(id, new Org
        {
            Code = r.Code ?? "", Name = r.Name ?? "", TaxCode = r.TaxCode,
            PlanTier = r.PlanTier ?? "Business", WebhookCallbackUrl = r.WebhookCallbackUrl,
            RateLimitPerSec = r.RateLimitPerSec, CreditBalanceVnd = r.CreditBalanceVnd, IsActive = r.IsActive
        });
        return ok ? Ok(new { ok, msg, id = org!.Id }) : BadRequest(new { error = msg });
    }

    [HttpDelete("orgs/{id:guid}")]
    public async Task<IActionResult> DeleteOrg(Guid id)
    {
        var (ok, msg) = await svc.DeleteOrgAsync(id);
        return ok ? Ok(new { ok, msg }) : BadRequest(new { error = msg });
    }

    [HttpPost("orgs/{id:guid}/switch")]
    public async Task<IActionResult> SwitchOrg(Guid id)
    {
        var org = (await svc.OrgsAsync()).FirstOrDefault(o => o.Id == id && o.IsActive);
        if (org == null) return NotFound(new { error = "Không tìm thấy tổ chức hoạt động." });
        var opts = new CookieOptions { IsEssential = true, HttpOnly = false, SameSite = SameSiteMode.Lax, Path = "/", Expires = DateTimeOffset.UtcNow.AddDays(30) };
        Response.Cookies.Append(TenantContext.CookieName, org.ApiKey, opts);
        Response.Cookies.Append("org_name", org.Name, opts);
        return Ok(new { ok = true, msg = $"Đã chuyển sang {org.Name}.", orgId = org.Id, orgName = org.Name });
    }

    [HttpPost("orgs/{id:guid}/rotate-key")]
    public async Task<IActionResult> RotateOrgKey(Guid id)
    {
        var (ok, msg, org) = await svc.RotateOrgKeyAsync(id);
        return ok ? Ok(new { ok, msg, apiKey = org!.ApiKey, apiKeyMasked = MaskKey(org.ApiKey) }) : BadRequest(new { error = msg });
    }

    // ── Delivery & Cost BI Report ───────────────────────────────────────────
    [HttpGet("reports/notify-bi")]
    public async Task<IActionResult> NotifyBi() => Ok(await svc.NotifyBiAsync());

    private static string MaskKey(string key) => string.IsNullOrEmpty(key) ? "" : key.Length <= 8 ? "****" : $"{key[..7]}****{key[^4..]}";

    private static object ToTemplateDto(Template t) => new
    {
        t.Id, t.Code, t.Name, channel = (int)t.Channel, channelText = Ui.Chan(t.Channel).text,
        t.Category, t.Subject, t.Body, t.Version, t.ApprovalStatus, t.ExternalTemplateId,
        t.SampleDataJson, t.Active, t.CreatedAt, t.UpdatedAt
    };

    private static object ToDto(Notification n) => new
    {
        n.Id, channel = (int)n.Channel, channelText = Ui.Chan(n.Channel).text, n.ToAddress, n.Subject, n.Body,
        status = (int)n.Status, statusText = Ui.Stat(n.Status).text, statusCss = Ui.Stat(n.Status).css,
        n.Provider, n.ResultCode, n.Error, n.RetryCount, n.MaxRetries, n.RetryLogsJson,
        n.IsDeadLetter, n.DlqReason, n.DlqResolved, n.DlqResolvedAt,
        n.SegmentsCount, n.UnitCostVnd, n.FallbackUsed,
        fallbackFromChannelText = n.FallbackFromChannel.HasValue ? Ui.Chan(n.FallbackFromChannel.Value).text : null,
        n.ParentNotificationId, n.EventType, n.Priority, n.TemplateVersion,
        n.SentAt, n.DeliveredAt, n.CreatedAt, template = n.TemplateName
    };
}

public record DashDto(
    int Total,
    int Sent,
    int Delivered,
    int Failed,
    List<ByChannelDto> ByChannel,
    int DlqActiveCount = 0,
    double FallbackRescueRatePct = 0,
    decimal TotalCostVnd = 0,
    decimal ZnsSavingsVnd = 0);
public record ByChannelDto(string Channel, int Count);

public class TemplateReq { public int Id { get; set; } public string? Code { get; set; } public string Name { get; set; } = ""; public int Channel { get; set; } public string? Category { get; set; } public string? Subject { get; set; } public string? Body { get; set; } public string? ExternalTemplateId { get; set; } public string? SampleDataJson { get; set; } public string? ApprovalStatus { get; set; } public bool Active { get; set; } = true; }
public class TemplatePreviewReq { public int Id { get; set; } public int Channel { get; set; } public string? Subject { get; set; } public string? Body { get; set; } public Dictionary<string, string>? Data { get; set; } }
public class SendReq { public int Channel { get; set; } public string? To { get; set; } public string? Subject { get; set; } public string? Body { get; set; } }
public class SendTemplateReq { public string? Code { get; set; } public string? To { get; set; } public Dictionary<string, string>? Data { get; set; } }
public class SendBatchReq { public string? TemplateCode { get; set; } public int Channel { get; set; } public List<string>? Recipients { get; set; } public string? Subject { get; set; } public string? Body { get; set; } public Dictionary<string, string>? Data { get; set; } }
public class SmartSendReq { public string? EventType { get; set; } public string? TemplateCode { get; set; } public int? PreferredChannel { get; set; } public string? To { get; set; } public Dictionary<string, string>? Targets { get; set; } public string? Subject { get; set; } public string? Body { get; set; } public Dictionary<string, string>? Data { get; set; } public bool SimulatePrimaryFail { get; set; } public string? SimulatedErrorCode { get; set; } }
public class RequeueDlqReq { public int? Channel { get; set; } public string? ToAddress { get; set; } public string? Subject { get; set; } public string? Body { get; set; } }
public class BulkDlqReq { public List<int>? Ids { get; set; } }
public class ResolveDlqReq { public string? Note { get; set; } }
public class RoutingRuleReq { public int Id { get; set; } public string? Code { get; set; } public string? Name { get; set; } public string? EventType { get; set; } public int Priority { get; set; } = 10; public int PrimaryChannel { get; set; } = 2; public string? FallbackChain { get; set; } public string? FallbackTemplateCode { get; set; } public int MaxRetries { get; set; } = 3; public decimal CostPerPrimaryVnd { get; set; } = 220m; public decimal CostPerFallbackVnd { get; set; } = 850m; public bool Active { get; set; } = true; }
public class OrgReq { public string? Code { get; set; } public string? Name { get; set; } public string? TaxCode { get; set; } public string? PlanTier { get; set; } public string? WebhookCallbackUrl { get; set; } public int RateLimitPerSec { get; set; } = 50; public decimal CreditBalanceVnd { get; set; } = 10_000_000m; public bool IsActive { get; set; } = true; }
