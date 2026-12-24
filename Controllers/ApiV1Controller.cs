using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MiniNotify.Data;
using MiniNotify.Models;
using MiniNotify.Services;

namespace MiniNotify.Controllers;

[Authorize]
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
            bi.ZnsSavingsVnd,
            d.Days, d.Simulated);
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
            ExternalTemplateId = r.ExternalTemplateId, SampleDataJson = r.SampleDataJson ?? "{}", MediaUrls = string.IsNullOrWhiteSpace(r.MediaUrls) ? null : r.MediaUrls.Trim(),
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
        var res = await svc.PreviewTemplateAsync(id, r?.Channel.HasValue == true ? (Channel)r.Channel.Value : null, r?.Subject, r?.Body, r?.Data);
        return Ok(res);
    }

    [HttpPost("templates/preview")]
    public async Task<IActionResult> PreviewTemplateAdhoc([FromBody] TemplatePreviewReq r)
    {
        var res = await svc.PreviewTemplateAsync(r.Id > 0 ? r.Id : null, r.Channel.HasValue ? (Channel)r.Channel.Value : null, r.Subject, r.Body, r.Data);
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

    [HttpGet("email/provider-status")]
    public IActionResult EmailProviderStatus()
    {
        var st = svc.GetEmailProviderStatus();
        return Ok(new
        {
            brevoConfigured = st.BrevoConfigured,
            senderEmail = st.SenderEmail,
            senderName = st.SenderName,
            transport = st.Transport
        });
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
        var count = (r.Recipients ?? new()).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct().Count();
        if (count == 0) return BadRequest(new { error = "Cần ít nhất một người nhận." });
        if (count > 200) return BadRequest(new { error = $"Mỗi lần gửi tối đa 200 người nhận, danh sách này có {count}. Chưa gửi tin nào." });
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
        var isAdmin = User.Claims.Any(c => c.Type is "role" or System.Security.Claims.ClaimTypes.Role && c.Value.ToUpperInvariant() is "ADMIN" or "SUPERADMIN" or "SYSTEMTENANTADMIN");
        var all = (await svc.OrgsAsync())
            .Where(o => isAdmin || o.Id == tenant.OrgId) // số dư, mã số thuế của tổ chức khác chỉ quản trị viên xem
            .Where(o => string.IsNullOrWhiteSpace(q) || o.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || o.Code.Contains(q, StringComparison.OrdinalIgnoreCase) || (o.TaxCode?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false))
            .Select(o => new
            {
                o.Id, o.Code, o.Name, o.TaxCode, o.LegalName, o.Address, o.Representative, o.NetworkGroup, o.PlanTier, o.WebhookCallbackUrl,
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
            LegalName = r.LegalName, Address = r.Address, Representative = r.Representative, NetworkGroup = r.NetworkGroup,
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
            LegalName = r.LegalName, Address = r.Address, Representative = r.Representative, NetworkGroup = r.NetworkGroup,
            PlanTier = r.PlanTier ?? "Business", WebhookCallbackUrl = r.WebhookCallbackUrl,
            RateLimitPerSec = r.RateLimitPerSec,CreditBalanceVnd = r.CreditBalanceVnd, IsActive = r.IsActive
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
        var opts = new CookieOptions { IsEssential = true, HttpOnly = true, Secure = Request.IsHttps, SameSite = SameSiteMode.Lax, Path = "/", Expires = DateTimeOffset.UtcNow.AddDays(30) };
        Response.Cookies.Append(TenantContext.CookieName, org.ApiKey, opts);
        Response.Cookies.Append("org_name", org.Name, opts);
        return Ok(new { ok = true, msg = $"Đã chuyển sang {org.Name}.", orgId = org.Id, orgName = org.Name });
    }

    [HttpPost("orgs/{id:guid}/rotate-key")]
    public async Task<IActionResult> RotateOrgKey(Guid id)
    {
        var (ok, msg, org) = await svc.RotateOrgKeyAsync(id);
        if (ok && org != null && id == tenant.OrgId)
        {
            var opts = new CookieOptions { IsEssential = true, HttpOnly = true, Secure = Request.IsHttps, SameSite = SameSiteMode.Lax, Path = "/", Expires = DateTimeOffset.UtcNow.AddDays(30) };
            Response.Cookies.Append(TenantContext.CookieName, org.ApiKey, opts);
        }
        return ok ? Ok(new { ok, msg, apiKey = org!.ApiKey, apiKeyMasked = MaskKey(org.ApiKey) }) : BadRequest(new { error = msg });
    }

    // ── Delivery & Cost BI Report ───────────────────────────────────────────
    [HttpGet("reports/notify-bi")]
    public async Task<IActionResult> NotifyBi() => Ok(await svc.NotifyBiAsync());

    // ── Wave 2-3: Audience Segmentation & Omnichannel Campaigns ─────────────
    [HttpGet("audiences")]
    public async Task<IActionResult> Audiences([FromQuery] string? q = null, [FromQuery] int? page = null, [FromQuery] int? pageSize = null)
    {
        var all = await svc.AudienceSegmentsAsync(q);
        return page.HasValue ? Ok(NotifyService.Paginate(all, page.Value, pageSize ?? 15)) : Ok(all);
    }

    [HttpPost("audiences")]
    public async Task<IActionResult> CreateAudience([FromBody] AudienceSegmentReq r)
    {
        var (ok, msg, id) = await svc.SaveAudienceSegmentAsync(new AudienceSegment
        {
            Id = r.Id, Code = r.Code ?? "", Name = r.Name ?? "", Description = r.Description, FilterRuleJson = r.FilterRuleJson ?? "{}"
        });
        return ok ? Ok(new { ok, msg, id }) : BadRequest(new { error = msg });
    }

    [HttpDelete("audiences/{id:int}")]
    public async Task<IActionResult> DeleteAudience(int id)
    {
        var (ok, msg) = await svc.DeleteAudienceSegmentAsync(id);
        return ok ? Ok(new { ok, msg }) : BadRequest(new { error = msg });
    }

    [HttpGet("audiences/{id:int}/contacts")]
    public async Task<IActionResult> AudienceContacts(int id, [FromQuery] string? q = null)
        => Ok(await svc.AudienceContactsAsync(id, q));

    [HttpPost("audiences/{id:int}/contacts")]
    public async Task<IActionResult> AddAudienceContact(int id, [FromBody] AudienceContactReq r)
    {
        var (ok, msg, cid) = await svc.SaveAudienceContactAsync(new AudienceContact
        {
            SegmentId = id, FullName = r.FullName ?? "", Phone = r.Phone, Email = r.Email, DeviceToken = r.DeviceToken,
            Tags = r.Tags ?? "", OptInZalo = r.OptInZalo, OptInSms = r.OptInSms, OptInEmail = r.OptInEmail, IsSuppressed = r.IsSuppressed
        });
        return ok ? Ok(new { ok, msg, id = cid }) : BadRequest(new { error = msg });
    }

    [HttpDelete("audiences/contacts/{contactId:int}")]
    public async Task<IActionResult> DeleteAudienceContact(int contactId)
    {
        var (ok, msg) = await svc.DeleteAudienceContactAsync(contactId);
        return ok ? Ok(new { ok, msg }) : BadRequest(new { error = msg });
    }

    [HttpGet("campaigns")]
    public async Task<IActionResult> Campaigns([FromQuery] string? status = null, [FromQuery] string? q = null, [FromQuery] int? page = null, [FromQuery] int? pageSize = null)
    {
        var all = (await svc.CampaignsAsync(status, q)).Select(c => new
        {
            c.Id, c.Code, c.Name, c.SegmentId, c.TemplateCode,
            channel = (int)c.Channel, channelText = Ui.Chan(c.Channel).text,
            c.Status, scheduledAt = c.ScheduledAt.HasValue ? new DateTimeOffset(DateTime.SpecifyKind(c.ScheduledAt.Value, DateTimeKind.Unspecified), TimeSpan.FromHours(7)) : (DateTimeOffset?)null, c.RespectQuietHours, c.TotalTargetCount,
            c.SentCount, c.DeliveredCount, c.FailedCount, c.EstimatedCostVnd, c.ActualCostVnd,
            c.CreatedAt, c.StartedAt, c.CompletedAt
        }).ToList();
        return page.HasValue ? Ok(NotifyService.Paginate(all, page.Value, pageSize ?? 15)) : Ok(all);
    }

    [HttpPost("campaigns")]
    public async Task<IActionResult> SaveCampaign([FromBody] CampaignReq r)
    {
        var (ok, msg, id) = await svc.SaveCampaignAsync(new Campaign
        {
            Id = r.Id, Code = r.Code ?? "", Name = r.Name ?? "", SegmentId = r.SegmentId,
            TemplateCode = r.TemplateCode ?? "", Channel = (Channel)r.Channel,
            RespectQuietHours = r.RespectQuietHours, ScheduledAt = r.ScheduledAt
        });
        return ok ? Ok(new { ok, msg, id }) : BadRequest(new { error = msg });
    }

    [HttpPost("campaigns/{id:int}/schedule")]
    public async Task<IActionResult> ScheduleCampaign(int id, [FromBody] ScheduleCampaignReq r)
    {
        var (ok, msg, c) = await svc.ScheduleCampaignAsync(id, r.ScheduledAt, r.RespectQuietHours);
        return ok ? Ok(new { ok, msg, campaign = c }) : BadRequest(new { error = msg });
    }

    [HttpPost("campaigns/{id:int}/execute")]
    public async Task<IActionResult> ExecuteCampaign(int id)
    {
        // Trong giờ im lặng thì dời lịch thay vì phát tin ngay.
        var quiet = NotifyService.InQuietHours(NotifyService.VnNow()) && (await svc.CampaignsAsync(null, null)).FirstOrDefault(x => x.Id == id) is { RespectQuietHours: true };
        var (ok, msg, c) = quiet ? await svc.ScheduleCampaignAsync(id, NotifyService.VnNow(), true) : await svc.ExecuteCampaignAsync(id);
        await cache.RemoveByPrefixAsync($"noti:dash:{tenant.OrgId}");
        return ok ? Ok(new { ok, msg, campaign = c }) : BadRequest(new { error = msg });
    }

    [HttpPost("campaigns/{id:int}/pause")]
    public async Task<IActionResult> PauseCampaign(int id)
    {
        var (ok, msg) = await svc.SetCampaignStatusAsync(id, "Paused");
        return ok ? Ok(new { ok, msg }) : BadRequest(new { error = msg });
    }

    [HttpPost("campaigns/{id:int}/cancel")]
    public async Task<IActionResult> CancelCampaign(int id)
    {
        var (ok, msg) = await svc.SetCampaignStatusAsync(id, "Cancelled");
        return ok ? Ok(new { ok, msg }) : BadRequest(new { error = msg });
    }

    [HttpDelete("campaigns/{id:int}")]
    public async Task<IActionResult> DeleteCampaign(int id)
    {
        var (ok, msg) = await svc.DeleteCampaignAsync(id);
        return ok ? Ok(new { ok, msg }) : BadRequest(new { error = msg });
    }

    // ── A/B Template Testing ────────────────────────────────────────────────
    [HttpGet("ab-tests")]
    public async Task<IActionResult> AbTests([FromQuery] string? q = null, [FromQuery] int? page = null, [FromQuery] int? pageSize = null)
    {
        var all = (await svc.AbTestsAsync(q)).Select(a => new
        {
            a.Id, a.Code, a.Name, a.EventType, channel = (int)a.Channel, channelText = Ui.Chan(a.Channel).text,
            a.VariantATemplateCode, a.VariantBTemplateCode, a.SplitPctA,
            a.SentA, a.DeliveredA, a.ClickedA, a.SentB, a.DeliveredB, a.ClickedB,
            ctrAPct = a.SentA > 0 ? Math.Round(a.ClickedA * 100.0 / a.SentA, 1) : 0,
            ctrBPct = a.SentB > 0 ? Math.Round(a.ClickedB * 100.0 / a.SentB, 1) : 0,
            a.WinnerVariant, a.Status, a.CreatedAt
        }).ToList();
        return page.HasValue ? Ok(NotifyService.Paginate(all, page.Value, pageSize ?? 15)) : Ok(all);
    }

    [HttpPost("ab-tests")]
    public async Task<IActionResult> SaveAbTest([FromBody] AbTestReq r)
    {
        var (ok, msg, id) = await svc.SaveAbTestAsync(new AbTemplateTest
        {
            Id = r.Id, Code = r.Code ?? "", Name = r.Name ?? "", EventType = r.EventType ?? "COD_CONFIRM",
            Channel = (Channel)r.Channel, VariantATemplateCode = r.VariantATemplateCode ?? "",
            VariantBTemplateCode = r.VariantBTemplateCode ?? "", SplitPctA = r.SplitPctA
        });
        return ok ? Ok(new { ok, msg, id }) : BadRequest(new { error = msg });
    }

    [HttpPost("ab-tests/{id:int}/simulate-run")]
    public async Task<IActionResult> SimulateAbTest(int id, [FromBody] AbRunReq? r)
    {
        var (ok, msg, test) = await svc.SimulateAbRunAsync(id, r?.SampleCount ?? 200);
        return ok ? Ok(new { ok, msg, test }) : BadRequest(new { error = msg });
    }

    [HttpPost("ab-tests/{id:int}/promote-winner")]
    public async Task<IActionResult> PromoteAbWinner(int id)
    {
        var (ok, msg, test) = await svc.PromoteAbWinnerAsync(id);
        return ok ? Ok(new { ok, msg, test }) : BadRequest(new { error = msg });
    }

    [HttpDelete("ab-tests/{id:int}")]
    public async Task<IActionResult> DeleteAbTest(int id)
    {
        var (ok, msg) = await svc.DeleteAbTestAsync(id);
        return ok ? Ok(new { ok, msg }) : BadRequest(new { error = msg });
    }

    // ── Provider SLA & Circuit Breaker ──────────────────────────────────────
    [HttpGet("providers/health")]
    public async Task<IActionResult> ProvidersHealth()
    {
        var list = (await svc.ProviderHealthsAsync()).Select(p => new
        {
            p.Id, p.ProviderCode, channel = (int)p.Channel, channelText = Ui.Chan(p.Channel).text,
            p.CircuitState, p.SlaTargetMs, p.AvgLatencyMs, p.SuccessRatePct,
            p.FailureCount, p.LastFailureAt, p.LastErrorCode, p.LastErrorReason, p.TrippedAt, p.UpdatedAt
        }).ToList();
        return Ok(list);
    }

    [HttpPost("providers/{code}/trip")]
    public async Task<IActionResult> TripProvider(string code, [FromBody] TripReq? r)
    {
        var (ok, msg, health) = await svc.TripProviderCircuitAsync(code, r?.Reason);
        return ok ? Ok(new { ok, msg, health }) : BadRequest(new { error = msg });
    }

    [HttpPost("providers/{code}/reset")]
    public async Task<IActionResult> ResetProvider(string code)
    {
        var (ok, msg, health) = await svc.ResetProviderCircuitAsync(code);
        return ok ? Ok(new { ok, msg, health }) : BadRequest(new { error = msg });
    }

    [HttpPost("providers/{code}/probe")]
    public async Task<IActionResult> ProbeProvider(string code)
    {
        var (ok, msg, health) = await svc.ProbeProviderAsync(code);
        return ok ? Ok(new { ok, msg, health }) : BadRequest(new { error = msg });
    }

    // ── Webhook Signature Verification & Replay Studio ──────────────────────
    [HttpGet("webhooks/logs")]
    public async Task<IActionResult> WebhookLogs([FromQuery] string? q = null, [FromQuery] int? page = null, [FromQuery] int? pageSize = null)
    {
        var all = await svc.WebhookLogsAsync(q);
        return page.HasValue ? Ok(NotifyService.Paginate(all, page.Value, pageSize ?? 15)) : Ok(all);
    }

    [HttpPost("webhooks/verify")]
    public async Task<IActionResult> VerifyWebhook([FromBody] WebhookVerifyReq r)
    {
        var (verified, expectedHex, providedHex, logId) = await svc.VerifyWebhookSignatureAsync(r.Payload ?? "", r.Secret ?? "", r.SignatureHex ?? "", r.EventType, r.TargetUrl);
        return Ok(new { verified, expectedHex, providedHex, logId, msg = verified ? "Chữ ký HMAC-SHA256 HỢP LỆ." : "Chữ ký HMAC-SHA256 KHÔNG KHỚP!" });
    }

    [HttpPost("webhooks/dispatch")]
    public async Task<IActionResult> DispatchWebhook([FromBody] WebhookDispatchReq r)
    {
        var (ok, msg, log) = await svc.DispatchSignedWebhookAsync(r.TargetUrl ?? "", r.EventType ?? "notification.event", r.Payload ?? "{}", r.Secret ?? "");
        return ok ? Ok(new { ok, msg, log }) : BadRequest(new { error = msg, log });
    }

    [HttpPost("webhooks/{id:int}/replay")]
    public async Task<IActionResult> ReplayWebhook(int id)
    {
        var (ok, msg, log) = await svc.ReplayWebhookAsync(id);
        return ok ? Ok(new { ok, msg, log }) : BadRequest(new { error = msg });
    }

    private static string MaskKey(string key) => string.IsNullOrEmpty(key) ? "" : key.Length <= 8 ? "****" : $"{key[..7]}****{key[^4..]}";

    private static object ToTemplateDto(Template t) => new
    {
        t.Id, t.Code, t.Name, channel = (int)t.Channel, channelText = Ui.Chan(t.Channel).text,
        t.Category, t.Subject, t.Body, t.Version, t.ApprovalStatus, t.ExternalTemplateId,
        t.SampleDataJson, t.MediaUrls, t.Active, t.CreatedAt, t.UpdatedAt
    };

    private static object ToDto(Notification n) => new
    {
        n.Id, channel = (int)n.Channel, channelText = Ui.Chan(n.Channel).text, n.ToAddress, n.Subject, n.Body,
        status = (int)n.Status, statusText = Ui.Stat(n).text, statusCss = Ui.Stat(n).css,
        n.Provider, n.ResultCode, n.Error, n.RetryCount, n.MaxRetries, n.RetryLogsJson,
        n.IsDeadLetter, n.DlqReason, n.DlqResolved, n.DlqResolvedAt,
        n.SegmentsCount, n.UnitCostVnd, n.FallbackUsed,
        fallbackFromChannelText = n.FallbackFromChannel.HasValue ? Ui.Chan(n.FallbackFromChannel.Value).text : null,
        n.ParentNotificationId, n.CampaignId, n.EventType, n.Priority, n.TemplateVersion,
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
    decimal ZnsSavingsVnd = 0,
    List<NotifyDay>? Days = null,
    int Simulated = 0);
public record ByChannelDto(string Channel, int Count);

public class TemplateReq { public int Id { get; set; } public string? Code { get; set; } public string Name { get; set; } = ""; public int Channel { get; set; } public string? Category { get; set; } public string? Subject { get; set; } public string? Body { get; set; } public string? ExternalTemplateId { get; set; } public string? SampleDataJson { get; set; } public string? MediaUrls { get; set; } public string? ApprovalStatus { get; set; } public bool Active { get; set; } = true; }
public class TemplatePreviewReq { public int Id { get; set; } public int? Channel { get; set; } public string? Subject { get; set; } public string? Body { get; set; } public Dictionary<string, string>? Data { get; set; } }
public class SendReq { public int Channel { get; set; } public string? To { get; set; } public string? Subject { get; set; } public string? Body { get; set; } }
public class SendTemplateReq { public string? Code { get; set; } public string? To { get; set; } public Dictionary<string, string>? Data { get; set; } }
public class SendBatchReq { public string? TemplateCode { get; set; } public int Channel { get; set; } public List<string>? Recipients { get; set; } public string? Subject { get; set; } public string? Body { get; set; } public Dictionary<string, string>? Data { get; set; } }
public class SmartSendReq { public string? EventType { get; set; } public string? TemplateCode { get; set; } public int? PreferredChannel { get; set; } public string? To { get; set; } public Dictionary<string, string>? Targets { get; set; } public string? Subject { get; set; } public string? Body { get; set; } public Dictionary<string, string>? Data { get; set; } public bool SimulatePrimaryFail { get; set; } public string? SimulatedErrorCode { get; set; } }
public class RequeueDlqReq { public int? Channel { get; set; } public string? ToAddress { get; set; } public string? Subject { get; set; } public string? Body { get; set; } }
public class BulkDlqReq { public List<int>? Ids { get; set; } }
public class ResolveDlqReq { public string? Note { get; set; } }
public class RoutingRuleReq { public int Id { get; set; } public string? Code { get; set; } public string? Name { get; set; } public string? EventType { get; set; } public int Priority { get; set; } = 10; public int PrimaryChannel { get; set; } = 2; public string? FallbackChain { get; set; } public string? FallbackTemplateCode { get; set; } public int MaxRetries { get; set; } = 3; public decimal CostPerPrimaryVnd { get; set; } = 220m; public decimal CostPerFallbackVnd { get; set; } = 850m; public bool Active { get; set; } = true; }
public class OrgReq { public string? Code { get; set; } public string? Name { get; set; } public string? TaxCode { get; set; } public string? LegalName { get; set; } public string? Address { get; set; } public string? Representative { get; set; } public string? NetworkGroup { get; set; } public string? PlanTier { get; set; } public string? WebhookCallbackUrl { get; set; } public int RateLimitPerSec { get; set; } = 50; public decimal CreditBalanceVnd { get; set; } = 10_000_000m; public bool IsActive { get; set; } = true; }
public class AudienceSegmentReq { public int Id { get; set; } public string? Code { get; set; } public string? Name { get; set; } public string? Description { get; set; } public string? FilterRuleJson { get; set; } }
public class AudienceContactReq { public string? FullName { get; set; } public string? Phone { get; set; } public string? Email { get; set; } public string? DeviceToken { get; set; } public string? Tags { get; set; } public bool OptInZalo { get; set; } = true; public bool OptInSms { get; set; } = true; public bool OptInEmail { get; set; } = true; public bool IsSuppressed { get; set; } }
public class CampaignReq { public int Id { get; set; } public string? Code { get; set; } public string? Name { get; set; } public int? SegmentId { get; set; } public string? TemplateCode { get; set; } public int Channel { get; set; } = 2; public bool RespectQuietHours { get; set; } = true; public DateTime? ScheduledAt { get; set; } }
public class ScheduleCampaignReq { public DateTime? ScheduledAt { get; set; } public bool RespectQuietHours { get; set; } = true; }
public class AbTestReq { public int Id { get; set; } public string? Code { get; set; } public string? Name { get; set; } public string? EventType { get; set; } public int Channel { get; set; } = 2; public string? VariantATemplateCode { get; set; } public string? VariantBTemplateCode { get; set; } public int SplitPctA { get; set; } = 50; }
public class AbRunReq { public int SampleCount { get; set; } = 200; }
public class TripReq { public string? Reason { get; set; } }
public class WebhookVerifyReq { public string? Payload { get; set; } public string? Secret { get; set; } public string? SignatureHex { get; set; } public string? EventType { get; set; } public string? TargetUrl { get; set; } }
public class WebhookDispatchReq { public string? TargetUrl { get; set; } public string? EventType { get; set; } public string? Payload { get; set; } public string? Secret { get; set; } }
