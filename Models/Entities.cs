namespace MiniNotify.Models;

public interface IOrgOwned { Guid OrgId { get; set; } }

public enum Channel { Email = 0, Sms = 1, Zalo = 2, Push = 3, Webhook = 4 }
public enum NotiStatus { Queued = 0, Sent = 1, Delivered = 2, Failed = 3 }

public class Org
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? TaxCode { get; set; }
    public string PlanTier { get; set; } = "Business";
    public string? WebhookCallbackUrl { get; set; }
    public int RateLimitPerSec { get; set; } = 50;
    public decimal CreditBalanceVnd { get; set; } = 10_000_000m;
    public string ApiKey { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// Mẫu thông báo có {{placeholder}} & hỗ trợ quản lý phiên bản
public class Template : IOrgOwned
{
    public int Id { get; set; }
    public Guid OrgId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Channel Channel { get; set; }
    public string Category { get; set; } = "Transactional"; // OTP / Transactional / Marketing
    public string Subject { get; set; } = "";               // (Email/Push có tiêu đề)
    public string Body { get; set; } = "";
    public int Version { get; set; } = 1;
    public string ApprovalStatus { get; set; } = "Active";  // Draft / PendingReview / Active / Archived
    public string? ExternalTemplateId { get; set; }
    public string SampleDataJson { get; set; } = "{}";
    public bool Active { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// Lịch sử phiên bản bất biến của Mẫu thông báo
public class TemplateVersion : IOrgOwned
{
    public int Id { get; set; }
    public Guid OrgId { get; set; }
    public int TemplateId { get; set; }
    public int Version { get; set; }
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public string? ChangeNote { get; set; }
    public string ChangedBy { get; set; } = "System";
    public bool IsPublished { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// Luật định tuyến đa kênh & Auto-Fallback (ZNS -> SMS -> Email)
public class RoutingRule : IOrgOwned
{
    public int Id { get; set; }
    public Guid OrgId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string EventType { get; set; } = "*";
    public int Priority { get; set; } = 10;
    public Channel PrimaryChannel { get; set; } = Channel.Zalo;
    public string FallbackChain { get; set; } = "Zalo -> SMS -> Email";
    public string? FallbackTemplateCode { get; set; }
    public int MaxRetries { get; set; } = 3;
    public decimal CostPerPrimaryVnd { get; set; } = 220m;
    public decimal CostPerFallbackVnd { get; set; } = 850m;
    public bool Active { get; set; } = true;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// Một lần gửi thông báo (hỗ trợ Fallback, DLQ, Segments & Cost BI)
public class Notification : IOrgOwned
{
    public int Id { get; set; }
    public Guid OrgId { get; set; }
    public int? TemplateId { get; set; }
    public string? TemplateName { get; set; }
    public int TemplateVersion { get; set; } = 1;
    public string? EventType { get; set; }
    public string Priority { get; set; } = "Normal";
    public Channel Channel { get; set; }
    public string ToAddress { get; set; } = "";      // email / SĐT / device token
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public NotiStatus Status { get; set; } = NotiStatus.Queued;
    public string? Provider { get; set; }            // SMTP / SMSBrand / ZaloOA / FCM / WebhookHTTP
    public string? ResultCode { get; set; }
    public string? Error { get; set; }
    public int RetryCount { get; set; }
    public int MaxRetries { get; set; } = 3;
    public string RetryLogsJson { get; set; } = "[]";
    public bool IsDeadLetter { get; set; }
    public string? DlqReason { get; set; }
    public bool DlqResolved { get; set; }
    public DateTime? DlqResolvedAt { get; set; }
    public int SegmentsCount { get; set; } = 1;
    public decimal UnitCostVnd { get; set; }
    public bool FallbackUsed { get; set; }
    public Channel? FallbackFromChannel { get; set; }
    public int? ParentNotificationId { get; set; }
    public DateTime? SentAt { get; set; }
    public DateTime? DeliveredAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
