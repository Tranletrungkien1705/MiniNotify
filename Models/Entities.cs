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
    public string? LegalName { get; set; }
    public string? Address { get; set; }
    public string? Representative { get; set; }
    public string? NetworkGroup { get; set; }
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
    public string? MediaUrls { get; set; }                  // địa chỉ ảnh, video, PDF trong kho tệp, mỗi dòng một tệp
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
    public int? CampaignId { get; set; }
    public DateTime? SentAt { get; set; }
    public DateTime? DeliveredAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// Nhóm đối tượng nhận tin (Audience Segment) & Danh bạ liên hệ
public class AudienceSegment : IOrgOwned
{
    public int Id { get; set; }
    public Guid OrgId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string FilterRuleJson { get; set; } = "{}";
    public string? Description { get; set; }
    public int EstimatedContacts { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class AudienceContact : IOrgOwned
{
    public int Id { get; set; }
    public Guid OrgId { get; set; }
    public int SegmentId { get; set; }
    public string FullName { get; set; } = "";
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? DeviceToken { get; set; }
    public string Tags { get; set; } = "";
    public bool OptInZalo { get; set; } = true;
    public bool OptInSms { get; set; } = true;
    public bool OptInEmail { get; set; } = true;
    public bool IsSuppressed { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// Chiến dịch gửi tin đa kênh theo lịch hẹn & Giờ im lặng NĐ 91/2020 (22h-7h)
public class Campaign : IOrgOwned
{
    public int Id { get; set; }
    public Guid OrgId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public int? SegmentId { get; set; }
    public string TemplateCode { get; set; } = "";
    public Channel Channel { get; set; } = Channel.Zalo;
    public string Status { get; set; } = "Draft";          // Draft, Scheduled, Running, Paused, Completed, Cancelled
    public DateTime? ScheduledAt { get; set; }
    public bool RespectQuietHours { get; set; } = true;
    public int TotalTargetCount { get; set; }
    public int SentCount { get; set; }
    public int DeliveredCount { get; set; }
    public int FailedCount { get; set; }
    public decimal EstimatedCostVnd { get; set; }
    public decimal ActualCostVnd { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
}

// A/B Test hiệu quả chuyển đổi & tỷ lệ giao nhận theo 2 phiên bản Mẫu tin
public class AbTemplateTest : IOrgOwned
{
    public int Id { get; set; }
    public Guid OrgId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string EventType { get; set; } = "COD_CONFIRM";
    public Channel Channel { get; set; } = Channel.Zalo;
    public string VariantATemplateCode { get; set; } = "";
    public string VariantBTemplateCode { get; set; } = "";
    public int SplitPctA { get; set; } = 50;
    public int SentA { get; set; }
    public int DeliveredA { get; set; }
    public int ClickedA { get; set; }
    public int SentB { get; set; }
    public int DeliveredB { get; set; }
    public int ClickedB { get; set; }
    public string? WinnerVariant { get; set; }
    public string Status { get; set; } = "Draft";          // Draft, Running, Completed
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// Sức khỏe Nhà cung cấp Viễn thông & Circuit Breaker (ZaloOA / SMSBrand / SMTP / FCM / WebhookHTTP)
public class ProviderHealth : IOrgOwned
{
    public int Id { get; set; }
    public Guid OrgId { get; set; }
    public string ProviderCode { get; set; } = "";         // ZaloOA, SMSBrand, SMTP, FCM, WebhookHTTP
    public Channel Channel { get; set; }
    public string CircuitState { get; set; } = "Closed";   // Closed, HalfOpen, Open
    public int SlaTargetMs { get; set; } = 1500;
    public int AvgLatencyMs { get; set; } = 240;
    public double SuccessRatePct { get; set; } = 99.2;
    public int FailureCount { get; set; }
    public DateTime? LastFailureAt { get; set; }
    public string? LastErrorCode { get; set; }
    public string? LastErrorReason { get; set; }
    public DateTime? TrippedAt { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// Nhật ký Ký số Webhook HMAC-SHA256 & Replay Studio
public class WebhookEventLog : IOrgOwned
{
    public int Id { get; set; }
    public Guid OrgId { get; set; }
    public string TargetUrl { get; set; } = "";
    public string EventType { get; set; } = "";
    public string PayloadJson { get; set; } = "{}";
    public string SignatureHex { get; set; } = "";
    public bool Verified { get; set; }
    public int HttpStatus { get; set; } = 200;
    public int AttemptCount { get; set; } = 1;
    public string? ResponseBody { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReplayedAt { get; set; }
}
