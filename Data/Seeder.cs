using Microsoft.EntityFrameworkCore;
using MiniNotify.Models;

namespace MiniNotify.Data;

public static class Seeder
{
    public static readonly Guid SecondaryOrgId = new("eeeeeeee-1111-4000-8000-000000000002");

    public static async Task SeedAsync(AppDbContext db)
    {
        await db.Database.EnsureCreatedAsync();
        await MigrateSqliteAutoAsync(db);
        await MigratePostgresAsync(db);

        if (!await db.Orgs.AnyAsync(o => o.Id == TenantContext.DefaultOrgId))
        {
            db.Orgs.Add(new Org
            {
                Id = TenantContext.DefaultOrgId,
                Code = "VNC-NOTIFY",
                Name = "Demo Thông báo",
                TaxCode = "0108998877",
                PlanTier = "Enterprise",
                RateLimitPerSec = 120,
                CreditBalanceVnd = 25_000_000m,
                ApiKey = TenantContext.DefaultApiKey,
                IsActive = true
            });
            await db.SaveChangesAsync();
        }
        else
        {
            var defOrg = await db.Orgs.FirstAsync(o => o.Id == TenantContext.DefaultOrgId);
            if (string.IsNullOrWhiteSpace(defOrg.Code))
            {
                defOrg.Code = "VNC-NOTIFY";
                defOrg.TaxCode ??= "0108998877";
                defOrg.PlanTier = string.IsNullOrWhiteSpace(defOrg.PlanTier) ? "Enterprise" : defOrg.PlanTier;
                if (defOrg.RateLimitPerSec <= 0) defOrg.RateLimitPerSec = 120;
                if (defOrg.CreditBalanceVnd <= 0) defOrg.CreditBalanceVnd = 25_000_000m;
                await db.SaveChangesAsync();
            }
        }

        if (!await db.Orgs.AnyAsync(o => o.Id == SecondaryOrgId))
        {
            db.Orgs.Add(new Org
            {
                Id = SecondaryOrgId,
                Code = "VNC-LOGISTICS",
                Name = "VinaCore Logistics Hub",
                TaxCode = "0316889900",
                PlanTier = "Business",
                RateLimitPerSec = 80,
                CreditBalanceVnd = 12_500_000m,
                ApiKey = "logistics-notify",
                IsActive = true
            });
            await db.SaveChangesAsync();
        }

        await SeedRichEnterpriseDataAsync(db);
    }

    /// <summary>Backfill mẫu thông báo đa kênh, phiên bản mẫu, luật định tuyến và nhật ký gửi thực tế — 100% idempotent.</summary>
    public static async Task SeedRichEnterpriseDataAsync(AppDbContext db)
    {
        var orgId = TenantContext.DefaultOrgId;

        var templateDefs = new (string Code, string Name, Channel Channel, string Category, string Subject, string Body, string? ExtId, string SampleJson)[]
        {
            ("INV_ISSUED", "HĐĐT đã phát hành", Channel.Email, "Transactional",
                "Hóa đơn {{invoiceNo}} đã phát hành",
                "Kính gửi {{name}},\nHóa đơn {{invoiceNo}} trị giá {{total}} đã được phát hành. Mã tra cứu: {{code}}.",
                "SES-INV-01", "{\"name\":\"Anh Nam\",\"invoiceNo\":\"1C26TAA-00000002\",\"total\":\"250.000.000đ\",\"code\":\"HD2026\"}"),
            ("OTP", "Mã OTP", Channel.Sms, "OTP", "",
                "Ma OTP cua ban la {{otp}}, hieu luc 5 phut.",
                "SMS-OTP-01", "{\"otp\":\"482910\"}"),
            ("PROMO", "Khuyến mãi", Channel.Zalo, "Marketing", "",
                "{{name}} ơi, quét mã tem để quay trúng thưởng tại {{link}}!",
                "ZNS-401291", "{\"name\":\"Minh Anh\",\"link\":\"https://stamp.vinacore.vn/q/2604\"}"),
            ("ORDER_WEBHOOK", "Webhook đơn hàng", Channel.Webhook, "Transactional", "order.paid",
                "{\"event\":\"order.paid\",\"orderCode\":\"{{code}}\",\"amount\":\"{{total}}\"}",
                "WHK-ORD-01", "{\"code\":\"DH-2604-1099\",\"total\":\"1450000\"}"),

            ("ZNS_COD_CONFIRM", "ZNS Xác nhận đơn COD >500k", Channel.Zalo, "Transactional", "Xác nhận đơn COD {{orderCode}}",
                "Chào {{name}}, đơn hàng {{orderCode}} trị giá {{codAmount}}đ (COD) đang chờ xuất kho. Vui lòng xác nhận hoặc chuyển VietQR để giảm 15.000đ.",
                "ZNS-318902", "{\"name\":\"Nguyễn Hoàng Nam\",\"orderCode\":\"DH-2604-1012\",\"codAmount\":\"1.450.000\"}"),
            ("ZNS_DELIVERED_QR", "ZNS Giao hàng + Kích hoạt QR MiniStamp", Channel.Zalo, "Transactional", "Giao thành công {{orderCode}}",
                "Đơn {{orderCode}} đã giao thành công tới {{name}}. Quét mã QR MiniStamp trên tem hộp để kích hoạt bảo hành và nhận quà: {{stampUrl}}",
                "ZNS-318944", "{\"orderCode\":\"DH-2604-0988\",\"name\":\"Phạm Bảo Ngọc\",\"stampUrl\":\"https://stamp.vn/988\"}"),
            ("ZNS_SVC_REMIND", "ZNS Nhắc lịch bảo dưỡng MiniBooking", Channel.Zalo, "Transactional", "Nhắc lịch bảo dưỡng {{plateNo}}",
                "Kính gửi {{name}}, xe {{plateNo}} sắp đến kỳ bảo dưỡng {{kmMilestone}}km. Đặt lịch tại {{branchName}} qua MiniBooking: {{bookingUrl}}",
                "ZNS-319102", "{\"name\":\"Hoàng Văn Dũng\",\"plateNo\":\"30K-686.88\",\"kmMilestone\":\"20.000\",\"branchName\":\"Giải Phóng\",\"bookingUrl\":\"https://book.vn/gp\"}"),
            ("EMAIL_VAT_QINVOICE", "Email Hóa đơn VAT QinvoiceLite", Channel.Email, "Transactional", "[QinvoiceLite] Hóa đơn GTGT {{serial}}-{{invoiceNo}}",
                "Kính gửi Quý khách {{companyName}} (MST: {{taxCode}}),\nĐính kèm hóa đơn GTGT ký số QinvoiceLite số {{serial}}-{{invoiceNo}}, tổng thanh toán {{total}}đ. Mã CQT: {{cqtCode}}.",
                "SES-VAT-78", "{\"companyName\":\"Công ty CP Sao Việt\",\"taxCode\":\"0105678912\",\"serial\":\"1C26TAA\",\"invoiceNo\":\"00000182\",\"total\":\"148.500.000\",\"cqtCode\":\"M1-26-0098\"}"),
            ("SMS_OTP_MINISIGN", "SMS OTP Ký hợp đồng MiniSign", Channel.Sms, "OTP", "",
                "MiniSign: Ma OTP ky hop dong dien tu {{contractNo}} la {{otp}}. Hieu luc 3 phut. Khong chia se ma nay.",
                "SMS-SIGN-02", "{\"contractNo\":\"HDKT-2026-041\",\"otp\":\"739204\"}"),
            ("PUSH_WMS_LOWSTOCK", "Push Cảnh báo tồn kho thấp MiniWMS", Channel.Push, "Transactional", "Cảnh báo tồn kho thấp: {{sku}}",
                "Kho {{warehouse}} chỉ còn {{qty}} {{unit}} mã {{sku}} (dưới ngưỡng an toàn {{minQty}}). Vui lòng tạo phiếu đề xuất nhập hàng.",
                "FCM-WMS-01", "{\"warehouse\":\"Thủ Đức\",\"qty\":\"14\",\"unit\":\"cái\",\"sku\":\"PT-LOCNHOT-09\",\"minQty\":\"30\"}"),
            ("ZNS_WARRANTY_ACT", "ZNS Kích hoạt bảo hành MiniCare", Channel.Zalo, "Transactional", "Bảo hành điện tử {{serialNo}}",
                "Sản phẩm {{productName}} (Serial: {{serialNo}}) của {{name}} đã kích hoạt bảo hành 24 tháng đến {{expireDate}}.",
                "ZNS-320118", "{\"productName\":\"Camera hành trình 4K\",\"serialNo\":\"SN-2604-8812\",\"name\":\"Huỳnh Minh Khôi\",\"expireDate\":\"07/12/2028\"}"),
            ("EMAIL_B2B_QUOTE", "Email Báo giá B2B & Hợp đồng khung", Channel.Email, "Transactional", "Báo giá đơn hàng B2B #{{quoteNo}} — {{companyName}}",
                "Kính gửi Anh/Chị {{contactName}},\nGửi Quý công ty {{companyName}} bảng báo giá lô {{qty}} sản phẩm trị giá {{total}}đ, hiệu lực đến {{validUntil}}.",
                "SES-B2B-11", "{\"quoteNo\":\"BG-2604-019\",\"companyName\":\"Đại Phát\",\"contactName\":\"Trần Minh Quân\",\"qty\":\"50\",\"total\":\"325.000.000\",\"validUntil\":\"30/12/2026\"}"),
            ("SMS_VIETQR_PAID", "SMS Xác nhận thanh toán VietQR", Channel.Sms, "Transactional", "",
                "Thanh toan VietQR thanh cong {{amount}}d cho don hang {{orderCode}}. Cam on quy khach da su dung dich vu.",
                "SMS-VQR-01", "{\"amount\":\"1.435.000\",\"orderCode\":\"DH-2604-1012\"}"),
            ("PUSH_FORM_APPROVAL", "Push Nhắc duyệt hồ sơ MiniForm", Channel.Push, "Transactional", "Chờ duyệt: {{submissionCode}}",
                "{{submitter}} vừa gửi {{formTitle}} ({{submissionCode}}). Nhấn để kiểm tra và phê duyệt ngay.",
                "FCM-FRM-01", "{\"submitter\":\"Nguyễn Minh Tú\",\"formTitle\":\"Đề xuất nhập lô 1688\",\"submissionCode\":\"SUB-2026-0021\"}"),
            ("ZNS_KOC_PAYOUT", "ZNS Đối soát hoa hồng KOC/Affiliate", Channel.Zalo, "Transactional", "Đối soát hoa hồng kỳ {{period}}",
                "Chúc mừng {{kocName}}, hoa hồng Affiliate kỳ {{period}} từ {{ordersCount}} đơn thành công là {{commission}}đ sẽ được chi trả ngày {{payDate}}.",
                "ZNS-325009", "{\"period\":\"2026-11\",\"kocName\":\"Đặng Thu Trang\",\"ordersCount\":\"142\",\"commission\":\"18.450.000\",\"payDate\":\"10/12/2026\"}"),
            ("EMAIL_HR_PAYSLIP", "Email Phiếu lương tháng MiniHR", Channel.Email, "Transactional", "Phiếu lương tháng {{period}} — {{empCode}}",
                "Chào {{fullName}},\nPhiếu lương kỳ {{period}} đã phát hành. Thực lĩnh: {{netSalary}}đ (đã khấu trừ BHXH & thuế TNCN).",
                "SES-HR-05", "{\"period\":\"2026-11\",\"empCode\":\"NV0001\",\"fullName\":\"Nguyễn Văn An\",\"netSalary\":\"23.420.000\"}"),
            ("WEBHOOK_SHIP_STATUS", "Webhook Trạng thái vận đơn 3PL", Channel.Webhook, "Transactional", "shipment.updated",
                "{\"event\":\"shipment.updated\",\"trackingNo\":\"{{trackingNo}}\",\"status\":\"{{shipStatus}}\",\"hub\":\"{{hubCode}}\"}",
                "WHK-3PL-01", "{\"trackingNo\":\"GHN-VN26040091\",\"shipStatus\":\"PICKED_UP\",\"hubCode\":\"79KH01\"}")
        };

        var tplMap = new Dictionary<string, Template>(StringComparer.OrdinalIgnoreCase);
        bool addedTpl = false;
        foreach (var td in templateDefs)
        {
            var existing = await db.Templates.IgnoreQueryFilters()
                .FirstOrDefaultAsync(t => t.OrgId == orgId && t.Code == td.Code);
            if (existing == null)
            {
                existing = new Template
                {
                    OrgId = orgId,
                    Code = td.Code,
                    Name = td.Name,
                    Channel = td.Channel,
                    Category = td.Category,
                    Subject = td.Subject,
                    Body = td.Body,
                    Version = 1,
                    ApprovalStatus = "Active",
                    ExternalTemplateId = td.ExtId,
                    SampleDataJson = td.SampleJson,
                    Active = true
                };
                db.Templates.Add(existing);
                addedTpl = true;
            }
            else if (string.IsNullOrWhiteSpace(existing.SampleDataJson) || existing.SampleDataJson == "{}")
            {
                existing.Category = td.Category;
                existing.ExternalTemplateId ??= td.ExtId;
                existing.SampleDataJson = td.SampleJson;
                addedTpl = true;
            }
            tplMap[td.Code] = existing;
        }
        if (addedTpl) await db.SaveChangesAsync();

        // Backfill TemplateVersion v1 cho từng mẫu chưa có lịch sử version
        var existingVerTplIds = (await db.TemplateVersions.IgnoreQueryFilters()
            .Where(v => v.OrgId == orgId)
            .Select(v => v.TemplateId)
            .ToListAsync()).ToHashSet();
        bool addedVer = false;
        foreach (var tpl in tplMap.Values)
        {
            if (existingVerTplIds.Contains(tpl.Id)) continue;
            db.TemplateVersions.Add(new TemplateVersion
            {
                OrgId = orgId,
                TemplateId = tpl.Id,
                Version = Math.Max(1, tpl.Version),
                Subject = tpl.Subject,
                Body = tpl.Body,
                ChangeNote = "Phiên bản khởi tạo chuẩn hệ thống",
                ChangedBy = "System Seeder",
                IsPublished = true,
                CreatedAt = tpl.CreatedAt
            });
            addedVer = true;
        }
        if (addedVer) await db.SaveChangesAsync();

        // Backfill RoutingRules mặc định
        var ruleDefs = new (string Code, string Name, string EventType, int Priority, Channel Primary, string Chain, string? FallbackTpl, int MaxRetries, decimal CostPrimary, decimal CostFallback)[]
        {
            ("ROUTE-COD-ZNS", "Xác nhận COD ZNS ưu tiên -> SMS -> Email", "COD_CONFIRM", 1, Channel.Zalo, "Zalo -> SMS -> Email", "SMS_VIETQR_PAID", 2, 220m, 750m),
            ("ROUTE-OTP-P0", "Mã xác thực OTP P0 Realtime", "OTP", 0, Channel.Sms, "SMS -> Zalo -> Email", null, 2, 750m, 220m),
            ("ROUTE-VAT-EMAIL", "Hóa đơn VAT & Chứng từ điện tử", "VAT_INVOICE", 2, Channel.Email, "Email -> Zalo -> SMS", "ZNS_DELIVERED_QR", 3, 25m, 220m),
            ("ROUTE-WARRANTY", "Kích hoạt bảo hành & Hậu mãi", "WARRANTY_ACT", 3, Channel.Zalo, "Zalo -> SMS -> Email", null, 2, 220m, 850m),
            ("ROUTE-WMS-ALERT", "Cảnh báo tồn kho tức thời", "WMS_ALERT", 1, Channel.Push, "Push -> Zalo -> SMS", null, 2, 0m, 220m),
            ("ROUTE-SHIP-HOOK", "Đồng bộ vận đơn Webhook 3PL", "SHIP_STATUS", 2, Channel.Webhook, "Webhook -> Email", null, 3, 0m, 25m)
        };
        bool addedRules = false;
        foreach (var rd in ruleDefs)
        {
            var exists = await db.RoutingRules.IgnoreQueryFilters().AnyAsync(r => r.OrgId == orgId && r.Code == rd.Code);
            if (exists) continue;
            db.RoutingRules.Add(new RoutingRule
            {
                OrgId = orgId,
                Code = rd.Code,
                Name = rd.Name,
                EventType = rd.EventType,
                Priority = rd.Priority,
                PrimaryChannel = rd.Primary,
                FallbackChain = rd.Chain,
                FallbackTemplateCode = rd.FallbackTpl,
                MaxRetries = rd.MaxRetries,
                CostPerPrimaryVnd = rd.CostPrimary,
                CostPerFallbackVnd = rd.CostFallback,
                Active = true
            });
            addedRules = true;
        }
        if (addedRules) await db.SaveChangesAsync();

        var now = DateTime.UtcNow;
        const string logDelivered = "[{\"action\":\"Gửi lần đầu\",\"status\":\"Sent\",\"code\":\"200\",\"detail\":\"Accepted by provider\"},{\"action\":\"Callback xác nhận\",\"status\":\"Delivered\",\"code\":\"200\",\"detail\":\"Đã giao tới thiết bị người nhận\"}]";
        const string logRetriedDelivered = "[{\"action\":\"Gửi lần đầu\",\"status\":\"Failed\",\"code\":\"504\",\"detail\":\"Provider timeout\"},{\"action\":\"Thử lại #1\",\"status\":\"Sent\",\"code\":\"200\",\"detail\":\"Accepted after retry\"},{\"action\":\"Webhook xác nhận\",\"status\":\"Delivered\",\"code\":\"200\",\"detail\":\"Delivered\"}]";
        const string logSent = "[{\"action\":\"Gửi lần đầu\",\"status\":\"Sent\",\"code\":\"202\",\"detail\":\"Đã đẩy sang nhà cung cấp, chờ callback\"}]";
        const string logQueued = "[{\"action\":\"Xếp hàng\",\"status\":\"Queued\",\"code\":\"0\",\"detail\":\"Đang chờ worker xử lý theo lô\"}]";
        const string logFailed = "[{\"action\":\"Gửi lần đầu\",\"status\":\"Failed\",\"code\":\"400\",\"detail\":\"Sai định dạng hoặc thuê bao không hợp lệ\"},{\"action\":\"Thử lại #1\",\"status\":\"Failed\",\"code\":\"422\",\"detail\":\"Từ chối vĩnh viễn từ nhà mạng\"}]";
        const string logFallback = "[{\"action\":\"Thử kênh chính (Zalo)\",\"status\":\"Failed\",\"code\":\"-124\",\"detail\":\"Thuê bao chưa kích hoạt Zalo cá nhân\"},{\"action\":\"Auto-Fallback SMS\",\"status\":\"Sent\",\"code\":\"200\",\"detail\":\"SMSBrand đã tiếp nhận dự phòng\"},{\"action\":\"Callback xác nhận\",\"status\":\"Delivered\",\"code\":\"200\",\"detail\":\"Giao thành công qua kênh SMS fallback\"}]";

        var notifDefs = new (string? TplCode, string? EventType, Channel Channel, string To, string Subject, string Body, NotiStatus Status, string Provider, string? Code, string? Err, int RetryCount, int MaxRetries, bool IsDlq, string? DlqReason, int Segments, decimal Cost, bool FallbackUsed, Channel? FallbackFrom, string Logs, int CreatedMinsAgo, int? SentMinsAgo, int? DeliveredMinsAgo)[]
        {
            ("INV_ISSUED", "VAT_INVOICE", Channel.Email, "kh@dongdo.vn", "Hóa đơn 1C26TAA-00000001 đã phát hành",
                "Kính gửi Nguyễn Văn A,\nHóa đơn 1C26TAA-00000001 trị giá 550.000.000đ đã được phát hành.",
                NotiStatus.Delivered, "SMTP", "200", null, 0, 3, false, null, 1, 25m, false, null,
                "[{\"action\":\"Gửi lần đầu\",\"status\":\"Sent\",\"code\":\"200\",\"detail\":\"SMTP accepted\"},{\"action\":\"Webhook xác nhận\",\"status\":\"Delivered\",\"code\":\"200\",\"detail\":\"Người nhận đã mở\"}]",
                32, 30, 29),
            ("OTP", "OTP", Channel.Sms, "090", "", "Ma OTP cua ban la 482910, hieu luc 5 phut.",
                NotiStatus.Failed, "SMSBrand", "400", "Số điện thoại không hợp lệ", 0, 2, true, "Số điện thoại 090 sai định dạng E.164", 1, 0m, false, null,
                "[{\"action\":\"Gửi lần đầu\",\"status\":\"Failed\",\"code\":\"400\",\"detail\":\"Số điện thoại không hợp lệ\"}]",
                25, null, null),

            ("ZNS_COD_CONFIRM", "COD_CONFIRM", Channel.Zalo, "0903112233", "Xác nhận đơn COD DH-2604-1012",
                "Chào Nguyễn Hoàng Nam, đơn hàng DH-2604-1012 trị giá 1.450.000đ (COD) đang chờ xuất kho. Vui lòng xác nhận hoặc chuyển VietQR để giảm 15.000đ.",
                NotiStatus.Delivered, "ZaloOA", "0", null, 0, 2, false, null, 1, 220m, false, null, logDelivered, 240, 239, 238),
            ("ZNS_COD_CONFIRM", "COD_CONFIRM", Channel.Zalo, "0912889900", "Xác nhận đơn COD DH-2604-1015",
                "Chào Trần Minh Anh, đơn hàng DH-2604-1015 trị giá 890.000đ (COD) đang chờ xuất kho. Vui lòng xác nhận hoặc chuyển VietQR để giảm 15.000đ.",
                NotiStatus.Delivered, "ZaloOA", "0", null, 1, 2, false, null, 1, 220m, false, null, logRetriedDelivered, 210, 208, 207),
            ("ZNS_COD_CONFIRM", "COD_CONFIRM", Channel.Zalo, "0988776655", "Xác nhận đơn COD DH-2604-1019",
                "Chào Lê Thị Hương, đơn hàng DH-2604-1019 trị giá 2.350.000đ (COD) đang chờ xuất kho.",
                NotiStatus.Failed, "ZaloOA", "-124", "Thuê bao chưa kích hoạt Zalo cá nhân", 2, 2, true, "Zalo OA trả mã -124 (chưa kích hoạt ZNS), hết lượt retry", 1, 0m, false, null, logFailed, 195, 194, null),

            ("ZNS_DELIVERED_QR", "DELIVERED_QR", Channel.Zalo, "0934112201", "Giao thành công DH-2604-0988",
                "Đơn DH-2604-0988 đã giao thành công tới Phạm Bảo Ngọc. Quét mã QR MiniStamp trên tem hộp để kích hoạt bảo hành và nhận quà.",
                NotiStatus.Delivered, "ZaloOA", "0", null, 0, 2, false, null, 1, 220m, false, null, logDelivered, 180, 179, 178),
            ("ZNS_DELIVERED_QR", "DELIVERED_QR", Channel.Zalo, "0977223344", "Giao thành công DH-2604-0991",
                "Đơn DH-2604-0991 đã giao thành công tới Đỗ Gia Huy. Quét mã QR MiniStamp trên tem hộp để kích hoạt bảo hành.",
                NotiStatus.Delivered, "ZaloOA", "0", null, 0, 2, false, null, 1, 220m, false, null, logDelivered, 165, 164, 163),

            ("ZNS_SVC_REMIND", "SVC_REMIND", Channel.Zalo, "0902334455", "Nhắc lịch bảo dưỡng 30K-686.88",
                "Kính gửi Hoàng Văn Dũng, xe 30K-686.88 sắp đến kỳ bảo dưỡng 20.000km. Đặt lịch tại Xưởng Giải Phóng qua MiniBooking.",
                NotiStatus.Delivered, "ZaloOA", "0", null, 0, 2, false, null, 1, 220m, false, null, logDelivered, 150, 149, 148),
            ("ZNS_SVC_REMIND", "SVC_REMIND", Channel.Zalo, "0919667788", "Nhắc lịch bảo dưỡng 51K-345.67",
                "Kính gửi Lý Thị Mai, xe 51K-345.67 sắp đến kỳ bảo dưỡng 10.000km. Đặt lịch tại Xưởng Thủ Đức qua MiniBooking.",
                NotiStatus.Sent, "ZaloOA", "202", null, 0, 2, false, null, 1, 220m, false, null, logSent, 20, 19, null),

            ("EMAIL_VAT_QINVOICE", "VAT_INVOICE", Channel.Email, "ketoan@saoviet-trans.vn", "[QinvoiceLite] Hóa đơn GTGT 1C26TAA-00000182",
                "Kính gửi Quý khách Công ty CP Vận tải Sao Việt (MST: 0105678912),\nĐính kèm hóa đơn GTGT ký số QinvoiceLite số 1C26TAA-00000182, tổng thanh toán 148.500.000đ.",
                NotiStatus.Delivered, "SMTP", "200", null, 0, 3, false, null, 1, 25m, false, null, logDelivered, 140, 139, 138),
            ("EMAIL_VAT_QINVOICE", "VAT_INVOICE", Channel.Email, "finance@anphatlog.vn", "[QinvoiceLite] Hóa đơn GTGT 1C26TAA-00000183",
                "Kính gửi Quý khách Công ty TNHH Logistics An Phát (MST: 0312345678),\nĐính kèm hóa đơn GTGT ký số QinvoiceLite số 1C26TAA-00000183, tổng thanh toán 64.200.000đ.",
                NotiStatus.Delivered, "SMTP", "200", null, 1, 3, false, null, 1, 25m, false, null, logRetriedDelivered, 130, 128, 127),
            ("EMAIL_VAT_QINVOICE", "VAT_INVOICE", Channel.Email, "invalid-mailbox@no-mx-domain.invalid", "[QinvoiceLite] Hóa đơn GTGT 1C26TAA-00000184",
                "Kính gửi Quý khách Công ty TNHH Minh Tâm,\nĐính kèm hóa đơn GTGT ký số QinvoiceLite số 1C26TAA-00000184.",
                NotiStatus.Failed, "SMTP", "550", "550 5.1.1 User unknown / Bounce", 2, 2, true, "550 Hard Bounce từ mail server đích", 1, 0m, false, null, logFailed, 120, 119, null),

            ("SMS_OTP_MINISIGN", "OTP", Channel.Sms, "0901223388", "",
                "MiniSign: Ma OTP ky hop dong dien tu HDKT-2026-041 la 739204. Hieu luc 3 phut. Khong chia se ma nay.",
                NotiStatus.Delivered, "SMSBrand", "200", null, 0, 2, false, null, 1, 750m, false, null, logDelivered, 110, 110, 109),
            ("SMS_OTP_MINISIGN", "OTP", Channel.Sms, "0913556699", "",
                "MiniSign: Ma OTP ky hop dong dien tu HDKT-2026-042 la 615892. Hieu luc 3 phut. Khong chia se ma nay.",
                NotiStatus.Delivered, "SMSBrand", "200", null, 0, 2, false, null, 1, 750m, false, null, logDelivered, 100, 100, 99),
            ("SMS_OTP_MINISIGN", "OTP", Channel.Sms, "0982110099", "",
                "MiniSign: Ma OTP ky hop dong dien tu HDKT-2026-043 la 394811. Hieu luc 3 phut. Khong chia se ma nay.",
                NotiStatus.Sent, "SMSBrand", "202", null, 0, 2, false, null, 1, 750m, false, null, logSent, 12, 11, null),

            ("PUSH_WMS_LOWSTOCK", "WMS_ALERT", Channel.Push, "fcm:wms-thuduc-mgr-01", "Cảnh báo tồn kho thấp: PT-LOCNHOT-09",
                "Kho Thủ Đức chỉ còn 14 cái mã PT-LOCNHOT-09 (dưới ngưỡng an toàn 30). Vui lòng tạo phiếu đề xuất nhập hàng.",
                NotiStatus.Delivered, "FCM", "200", null, 0, 2, false, null, 1, 0m, false, null, logDelivered, 95, 95, 94),
            ("PUSH_WMS_LOWSTOCK", "WMS_ALERT", Channel.Push, "fcm:wms-longbien-mgr-02", "Cảnh báo tồn kho thấp: PK-CAM4K-26",
                "Kho Long Biên chỉ còn 6 bộ mã PK-CAM4K-26 (dưới ngưỡng an toàn 20). Vui lòng tạo phiếu đề xuất nhập hàng.",
                NotiStatus.Delivered, "FCM", "200", null, 0, 2, false, null, 1, 0m, false, null, logDelivered, 85, 85, 84),
            ("PUSH_WMS_LOWSTOCK", "WMS_ALERT", Channel.Push, "fcm:wms-danang-old-token", "Cảnh báo tồn kho thấp: PT-MA-PHANH-04",
                "Kho Đà Nẵng chỉ còn 9 bộ mã PT-MA-PHANH-04 (dưới ngưỡng an toàn 25).",
                NotiStatus.Failed, "FCM", "410", "NotRegistered — FCM device token hết hạn", 1, 2, true, "FCM Token hết hạn (410 NotRegistered)", 1, 0m, false, null, logFailed, 80, 79, null),

            ("ZNS_WARRANTY_ACT", "WARRANTY_ACT", Channel.Zalo, "0906771122", "Bảo hành điện tử SN-2604-8812",
                "Sản phẩm Camera hành trình 4K Pro (Serial: SN-2604-8812) của Huỳnh Minh Khôi đã kích hoạt bảo hành 24 tháng đến 07/12/2028.",
                NotiStatus.Delivered, "ZaloOA", "0", null, 0, 2, false, null, 1, 220m, false, null, logDelivered, 75, 74, 73),
            ("EMAIL_B2B_QUOTE", "B2B_QUOTE", Channel.Email, "muasam@dai-phat.vn", "Báo giá đơn hàng B2B #BG-2604-019 — Công ty TNHH TM Đại Phát",
                "Kính gửi Anh/Chị Trần Minh Quân,\nGửi Quý công ty báo giá lô 50 thiết bị trị giá 325.000.000đ, hiệu lực đến 30/12/2026.",
                NotiStatus.Delivered, "SMTP", "200", null, 0, 3, false, null, 1, 25m, false, null, logDelivered, 70, 69, 68),
            ("SMS_VIETQR_PAID", "VIETQR_PAID", Channel.Sms, "0918445566", "",
                "Thanh toan VietQR thanh cong 1.435.000d cho don hang DH-2604-1012. Cam on quy khach da su dung dich vu.",
                NotiStatus.Delivered, "SMSBrand", "200", null, 0, 2, false, null, 1, 750m, false, null, logDelivered, 65, 65, 64),
            ("SMS_VIETQR_PAID", "VIETQR_PAID", Channel.Sms, "0945778899", "",
                "Thanh toan VietQR thanh cong 2.185.000d cho don hang DH-2604-1024. Cam on quy khach da su dung dich vu.",
                NotiStatus.Queued, "SMSBrand", null, null, 0, 2, false, null, 1, 750m, false, null, logQueued, 5, null, null),

            ("PUSH_FORM_APPROVAL", "FORM_APPROVAL", Channel.Push, "fcm:director-bgd-01", "Chờ duyệt: SUB-2026-0021",
                "Nguyễn Minh Tú vừa gửi Phiếu Đề xuất Nhập Lô Hàng 1688 (SUB-2026-0021). Nhấn để kiểm tra và phê duyệt ngay.",
                NotiStatus.Delivered, "FCM", "200", null, 0, 2, false, null, 1, 0m, false, null, logDelivered, 55, 55, 54),
            ("PUSH_FORM_APPROVAL", "FORM_APPROVAL", Channel.Push, "fcm:sales-mgr-02", "Chờ duyệt: SUB-2026-0028",
                "Phạm Thu Hà vừa gửi Phiếu Duyệt Chiết khấu Bán hàng MiniHTC (SUB-2026-0028). Nhấn để kiểm tra và phê duyệt ngay.",
                NotiStatus.Queued, "FCM", null, null, 0, 2, false, null, 1, 0m, false, null, logQueued, 3, null, null),

            ("ZNS_KOC_PAYOUT", "KOC_PAYOUT", Channel.Zalo, "0937998811", "Đối soát hoa hồng kỳ 2026-11",
                "Chúc mừng Đặng Thu Trang (KOC), hoa hồng Affiliate kỳ 2026-11 từ 142 đơn thành công là 18.450.000đ sẽ được chi trả ngày 10/12/2026.",
                NotiStatus.Delivered, "ZaloOA", "0", null, 0, 2, false, null, 1, 220m, false, null, logDelivered, 45, 44, 43),
            ("EMAIL_HR_PAYSLIP", "HR_PAYSLIP", Channel.Email, "an.nv@vinacore.vn", "Phiếu lương tháng 2026-11 — NV0001",
                "Chào Nguyễn Văn An,\nPhiếu lương kỳ 2026-11 đã phát hành. Thực lĩnh: 23.420.000đ (đã khấu trừ BHXH & thuế TNCN).",
                NotiStatus.Queued, "SMTP", null, null, 0, 3, false, null, 1, 25m, false, null, logQueued, 2, null, null),
            ("WEBHOOK_SHIP_STATUS", "SHIP_STATUS", Channel.Webhook, "https://oms.minishop.vn/hooks/3pl", "shipment.updated",
                "{\"event\":\"shipment.updated\",\"trackingNo\":\"GHN-VN26040091\",\"status\":\"PICKED_UP\",\"hub\":\"79KH01\"}",
                NotiStatus.Delivered, "WebhookHTTP", "200", null, 1, 3, false, null, 1, 0m, false, null, logRetriedDelivered, 40, 39, 38),

            // Bản ghi minh họa Auto-Fallback & DLQ nâng cao
            ("SMS_VIETQR_PAID", "COD_CONFIRM", Channel.Sms, "0909554433", "Auto-Fallback từ ZNS -> SMS",
                "Don hang DH-2604-1035 tri gia 1.890.000d dang cho xac nhan giao hang COD.",
                NotiStatus.Delivered, "SMSBrand", "200", null, 0, 2, false, null, 1, 750m, true, Channel.Zalo, logFallback, 18, 17, 16),
            ("ZNS_COD_CONFIRM", "COD_CONFIRM", Channel.Sms, "0978661122", "Fallback SMS sau lỗi ZNS -124",
                "Don hang DH-2604-1040 COD 3.120.000d: vui long xac nhan voi shipper truoc 17h.",
                NotiStatus.Delivered, "SMSBrand", "200", null, 0, 2, false, null, 1, 750m, true, Channel.Zalo, logFallback, 15, 14, 13),
            ("WEBHOOK_SHIP_STATUS", "SHIP_STATUS", Channel.Webhook, "https://legacy-3pl.invalid/webhook", "shipment.delivered",
                "{\"event\":\"shipment.delivered\",\"trackingNo\":\"VTP-8821004\",\"status\":\"DELIVERED\",\"hub\":\"01HN02\"}",
                NotiStatus.Failed, "WebhookHTTP", "504", "Gateway Timeout sau 3 lần thử lại", 3, 3, true, "Webhook endpoint timeout liên tiếp 3 lần (504)", 1, 0m, false, null, logFailed, 10, 9, null)
        };

        bool addedNotif = false;
        foreach (var nd in notifDefs)
        {
            var existing = await db.Notifications.IgnoreQueryFilters().FirstOrDefaultAsync(n =>
                n.OrgId == orgId &&
                n.Channel == nd.Channel &&
                n.ToAddress == nd.To &&
                n.Subject == nd.Subject &&
                n.Body == nd.Body);
            if (existing == null)
            {
                Template? tpl = null;
                if (nd.TplCode != null) tplMap.TryGetValue(nd.TplCode, out tpl);

                db.Notifications.Add(new Notification
                {
                    OrgId = orgId,
                    TemplateId = tpl?.Id,
                    TemplateName = tpl?.Name,
                    TemplateVersion = tpl?.Version ?? 1,
                    EventType = nd.EventType,
                    Priority = nd.EventType == "OTP" ? "P0_OTP" : "Normal",
                    Channel = nd.Channel,
                    ToAddress = nd.To,
                    Subject = nd.Subject,
                    Body = nd.Body,
                    Status = nd.Status,
                    Provider = nd.Provider,
                    ResultCode = nd.Code,
                    Error = nd.Err,
                    RetryCount = nd.RetryCount,
                    MaxRetries = nd.MaxRetries,
                    RetryLogsJson = nd.Logs,
                    IsDeadLetter = nd.IsDlq,
                    DlqReason = nd.DlqReason,
                    SegmentsCount = nd.Segments,
                    UnitCostVnd = nd.Cost,
                    FallbackUsed = nd.FallbackUsed,
                    FallbackFromChannel = nd.FallbackFrom,
                    CreatedAt = now.AddMinutes(-nd.CreatedMinsAgo),
                    SentAt = nd.SentMinsAgo.HasValue ? now.AddMinutes(-nd.SentMinsAgo.Value) : null,
                    DeliveredAt = nd.DeliveredMinsAgo.HasValue ? now.AddMinutes(-nd.DeliveredMinsAgo.Value) : null
                });
                addedNotif = true;
            }
            else if (existing.UnitCostVnd == 0m && nd.Cost > 0m)
            {
                existing.EventType ??= nd.EventType;
                existing.SegmentsCount = nd.Segments;
                existing.UnitCostVnd = nd.Cost;
                existing.MaxRetries = nd.MaxRetries;
                if (nd.IsDlq && !existing.DlqResolved)
                {
                    existing.IsDeadLetter = true;
                    existing.DlqReason ??= nd.DlqReason;
                }
                addedNotif = true;
            }
        }
        if (addedNotif) await db.SaveChangesAsync();

        // Seed tối thiểu cho Org thứ 2 (VinaCore Logistics Hub) để test Org Switcher ngay
        var hasSecTpl = await db.Templates.IgnoreQueryFilters().AnyAsync(t => t.OrgId == SecondaryOrgId);
        if (!hasSecTpl)
        {
            var t1 = new Template
            {
                OrgId = SecondaryOrgId, Code = "LOG_POD_ZNS", Name = "ZNS Xác nhận giao nhận POD",
                Channel = Channel.Zalo, Category = "Transactional", Subject = "Biên bản giao hàng {{waybillNo}}",
                Body = "Kiện hàng {{waybillNo}} đã bàn giao tới {{receiver}} lúc {{time}}.",
                SampleDataJson = "{\"waybillNo\":\"VNL-99012\",\"receiver\":\"Kho Bình Dương\",\"time\":\"14:20\"}"
            };
            var t2 = new Template
            {
                OrgId = SecondaryOrgId, Code = "LOG_ALERT_SMS", Name = "SMS Cảnh báo trễ chuyến",
                Channel = Channel.Sms, Category = "Transactional", Subject = "",
                Body = "Chuyen xe {{plate}} giao van don {{waybillNo}} du kien tre {{mins}} phut.",
                SampleDataJson = "{\"plate\":\"51C-882.10\",\"waybillNo\":\"VNL-99012\",\"mins\":\"35\"}"
            };
            db.Templates.AddRange(t1, t2);
            await db.SaveChangesAsync();

            db.TemplateVersions.AddRange(
                new TemplateVersion { OrgId = SecondaryOrgId, TemplateId = t1.Id, Version = 1, Subject = t1.Subject, Body = t1.Body, ChangeNote = "Khởi tạo", ChangedBy = "System" },
                new TemplateVersion { OrgId = SecondaryOrgId, TemplateId = t2.Id, Version = 1, Subject = t2.Subject, Body = t2.Body, ChangeNote = "Khởi tạo", ChangedBy = "System" }
            );
            db.RoutingRules.Add(new RoutingRule
            {
                OrgId = SecondaryOrgId, Code = "LOG-POD-ROUTE", Name = "Định tuyến POD ZNS -> SMS",
                EventType = "POD_SIGNED", Priority = 1, PrimaryChannel = Channel.Zalo, FallbackChain = "Zalo -> SMS -> Email",
                MaxRetries = 2, CostPerPrimaryVnd = 220m, CostPerFallbackVnd = 750m
            });
            db.Notifications.AddRange(
                new Notification { OrgId = SecondaryOrgId, TemplateId = t1.Id, TemplateName = t1.Name, EventType = "POD_SIGNED", Channel = Channel.Zalo, ToAddress = "0908111222", Subject = "Biên bản giao hàng VNL-99012", Body = "Kiện hàng VNL-99012 đã bàn giao tới Kho Bình Dương lúc 14:20.", Status = NotiStatus.Delivered, Provider = "ZaloOA", ResultCode = "0", UnitCostVnd = 220m, SentAt = now.AddMinutes(-30), DeliveredAt = now.AddMinutes(-29) },
                new Notification { OrgId = SecondaryOrgId, TemplateId = t2.Id, TemplateName = t2.Name, EventType = "TRIP_DELAY", Channel = Channel.Sms, ToAddress = "0907333444", Subject = "", Body = "Chuyen xe 51C-882.10 giao van don VNL-99015 du kien tre 35 phut.", Status = NotiStatus.Failed, Provider = "SMSBrand", ResultCode = "504", Error = "Nhà mạng timeout", RetryCount = 2, MaxRetries = 2, IsDeadLetter = true, DlqReason = "Timeout nhà mạng SMSBrand" }
            );
            await db.SaveChangesAsync();
        }
    }

    private static async Task MigrateSqliteAutoAsync(AppDbContext db)
    {
        if (!db.Database.IsSqlite()) return;
        var sql = new[]
        {
            "CREATE TABLE IF NOT EXISTS \"TemplateVersions\" (\"Id\" INTEGER PRIMARY KEY AUTOINCREMENT, \"OrgId\" TEXT NOT NULL, \"TemplateId\" INTEGER NOT NULL, \"Version\" INTEGER NOT NULL DEFAULT 1, \"Subject\" TEXT NOT NULL DEFAULT '', \"Body\" TEXT NOT NULL DEFAULT '', \"ChangeNote\" TEXT NULL, \"ChangedBy\" TEXT NOT NULL DEFAULT 'System', \"IsPublished\" INTEGER NOT NULL DEFAULT 1, \"CreatedAt\" TEXT NOT NULL DEFAULT '2026-01-01')",
            "CREATE TABLE IF NOT EXISTS \"RoutingRules\" (\"Id\" INTEGER PRIMARY KEY AUTOINCREMENT, \"OrgId\" TEXT NOT NULL, \"Code\" TEXT NOT NULL DEFAULT '', \"Name\" TEXT NOT NULL DEFAULT '', \"EventType\" TEXT NOT NULL DEFAULT '*', \"Priority\" INTEGER NOT NULL DEFAULT 10, \"PrimaryChannel\" INTEGER NOT NULL DEFAULT 2, \"FallbackChain\" TEXT NOT NULL DEFAULT 'Zalo -> SMS -> Email', \"FallbackTemplateCode\" TEXT NULL, \"MaxRetries\" INTEGER NOT NULL DEFAULT 3, \"CostPerPrimaryVnd\" TEXT NOT NULL DEFAULT '220', \"CostPerFallbackVnd\" TEXT NOT NULL DEFAULT '850', \"Active\" INTEGER NOT NULL DEFAULT 1, \"UpdatedAt\" TEXT NOT NULL DEFAULT '2026-01-01')",
            "ALTER TABLE \"Orgs\" ADD COLUMN \"Code\" TEXT NOT NULL DEFAULT ''",
            "ALTER TABLE \"Orgs\" ADD COLUMN \"TaxCode\" TEXT NULL",
            "ALTER TABLE \"Orgs\" ADD COLUMN \"PlanTier\" TEXT NOT NULL DEFAULT 'Business'",
            "ALTER TABLE \"Orgs\" ADD COLUMN \"WebhookCallbackUrl\" TEXT NULL",
            "ALTER TABLE \"Orgs\" ADD COLUMN \"RateLimitPerSec\" INTEGER NOT NULL DEFAULT 50",
            "ALTER TABLE \"Orgs\" ADD COLUMN \"CreditBalanceVnd\" TEXT NOT NULL DEFAULT '10000000'",
            "ALTER TABLE \"Orgs\" ADD COLUMN \"IsActive\" INTEGER NOT NULL DEFAULT 1",
            "ALTER TABLE \"Templates\" ADD COLUMN \"Category\" TEXT NOT NULL DEFAULT 'Transactional'",
            "ALTER TABLE \"Templates\" ADD COLUMN \"Version\" INTEGER NOT NULL DEFAULT 1",
            "ALTER TABLE \"Templates\" ADD COLUMN \"ApprovalStatus\" TEXT NOT NULL DEFAULT 'Active'",
            "ALTER TABLE \"Templates\" ADD COLUMN \"ExternalTemplateId\" TEXT NULL",
            "ALTER TABLE \"Templates\" ADD COLUMN \"SampleDataJson\" TEXT NOT NULL DEFAULT '{}'",
            "ALTER TABLE \"Templates\" ADD COLUMN \"UpdatedAt\" TEXT NOT NULL DEFAULT '2026-01-01'",
            "ALTER TABLE \"Notifications\" ADD COLUMN \"TemplateVersion\" INTEGER NOT NULL DEFAULT 1",
            "ALTER TABLE \"Notifications\" ADD COLUMN \"EventType\" TEXT NULL",
            "ALTER TABLE \"Notifications\" ADD COLUMN \"Priority\" TEXT NOT NULL DEFAULT 'Normal'",
            "ALTER TABLE \"Notifications\" ADD COLUMN \"MaxRetries\" INTEGER NOT NULL DEFAULT 3",
            "ALTER TABLE \"Notifications\" ADD COLUMN \"RetryLogsJson\" TEXT NOT NULL DEFAULT '[]'",
            "ALTER TABLE \"Notifications\" ADD COLUMN \"IsDeadLetter\" INTEGER NOT NULL DEFAULT 0",
            "ALTER TABLE \"Notifications\" ADD COLUMN \"DlqReason\" TEXT NULL",
            "ALTER TABLE \"Notifications\" ADD COLUMN \"DlqResolved\" INTEGER NOT NULL DEFAULT 0",
            "ALTER TABLE \"Notifications\" ADD COLUMN \"DlqResolvedAt\" TEXT NULL",
            "ALTER TABLE \"Notifications\" ADD COLUMN \"SegmentsCount\" INTEGER NOT NULL DEFAULT 1",
            "ALTER TABLE \"Notifications\" ADD COLUMN \"UnitCostVnd\" TEXT NOT NULL DEFAULT '0'",
            "ALTER TABLE \"Notifications\" ADD COLUMN \"FallbackUsed\" INTEGER NOT NULL DEFAULT 0",
            "ALTER TABLE \"Notifications\" ADD COLUMN \"FallbackFromChannel\" INTEGER NULL",
            "ALTER TABLE \"Notifications\" ADD COLUMN \"ParentNotificationId\" INTEGER NULL"
        };
        foreach (var s in sql)
        {
            try { await db.Database.ExecuteSqlRawAsync(s); }
            catch (Exception ex) { Serilog.Log.Debug("MigrateSqliteAutoAsync skipped: {Msg}", ex.Message); }
        }
    }

    private static async Task MigratePostgresAsync(AppDbContext db)
    {
        if (!db.Database.IsNpgsql()) return;
        var def = TenantContext.DefaultOrgId;
        var tables = new[] { "Templates", "Notifications", "TemplateVersions", "RoutingRules" };
        var sql = new List<string>
        {
            "CREATE SCHEMA IF NOT EXISTS mininotify",
            "CREATE TABLE IF NOT EXISTS mininotify.\"Orgs\" (\"Id\" uuid PRIMARY KEY, \"Code\" text NOT NULL DEFAULT '', \"Name\" text NOT NULL DEFAULT '', \"TaxCode\" text NULL, \"PlanTier\" text NOT NULL DEFAULT 'Business', \"WebhookCallbackUrl\" text NULL, \"RateLimitPerSec\" integer NOT NULL DEFAULT 50, \"CreditBalanceVnd\" numeric(18,2) NOT NULL DEFAULT 10000000, \"ApiKey\" text NOT NULL DEFAULT '', \"IsActive\" boolean NOT NULL DEFAULT true, \"CreatedAt\" timestamp NOT NULL DEFAULT now())",
            "CREATE TABLE IF NOT EXISTS mininotify.\"Templates\" (\"Id\" serial PRIMARY KEY, \"OrgId\" uuid NOT NULL DEFAULT '" + def + "', \"Code\" text NOT NULL DEFAULT '', \"Name\" text NOT NULL DEFAULT '', \"Channel\" integer NOT NULL DEFAULT 0, \"Category\" text NOT NULL DEFAULT 'Transactional', \"Subject\" text NOT NULL DEFAULT '', \"Body\" text NOT NULL DEFAULT '', \"Version\" integer NOT NULL DEFAULT 1, \"ApprovalStatus\" text NOT NULL DEFAULT 'Active', \"ExternalTemplateId\" text NULL, \"SampleDataJson\" text NOT NULL DEFAULT '{}', \"Active\" boolean NOT NULL DEFAULT true, \"CreatedAt\" timestamp NOT NULL DEFAULT now(), \"UpdatedAt\" timestamp NOT NULL DEFAULT now())",
            $"CREATE TABLE IF NOT EXISTS mininotify.\"Notifications\" (\"Id\" serial PRIMARY KEY, \"OrgId\" uuid NOT NULL DEFAULT '{def}', \"TemplateId\" integer NULL, \"TemplateName\" text NULL, \"TemplateVersion\" integer NOT NULL DEFAULT 1, \"EventType\" text NULL, \"Priority\" text NOT NULL DEFAULT 'Normal', \"Channel\" integer NOT NULL DEFAULT 0, \"ToAddress\" text NOT NULL DEFAULT '', \"Subject\" text NOT NULL DEFAULT '', \"Body\" text NOT NULL DEFAULT '', \"Status\" integer NOT NULL DEFAULT 0, \"Provider\" text NULL, \"ResultCode\" text NULL, \"Error\" text NULL, \"RetryCount\" integer NOT NULL DEFAULT 0, \"MaxRetries\" integer NOT NULL DEFAULT 3, \"RetryLogsJson\" text NOT NULL DEFAULT '[]', \"IsDeadLetter\" boolean NOT NULL DEFAULT false, \"DlqReason\" text NULL, \"DlqResolved\" boolean NOT NULL DEFAULT false, \"DlqResolvedAt\" timestamp NULL, \"SegmentsCount\" integer NOT NULL DEFAULT 1, \"UnitCostVnd\" numeric(18,2) NOT NULL DEFAULT 0, \"FallbackUsed\" boolean NOT NULL DEFAULT false, \"FallbackFromChannel\" integer NULL, \"ParentNotificationId\" integer NULL, \"SentAt\" timestamp NULL, \"DeliveredAt\" timestamp NULL, \"CreatedAt\" timestamp NOT NULL DEFAULT now())",
            "ALTER TABLE mininotify.\"Orgs\" ADD COLUMN IF NOT EXISTS \"Code\" text NOT NULL DEFAULT ''",
            "ALTER TABLE mininotify.\"Orgs\" ADD COLUMN IF NOT EXISTS \"TaxCode\" text NULL",
            "ALTER TABLE mininotify.\"Orgs\" ADD COLUMN IF NOT EXISTS \"PlanTier\" text NOT NULL DEFAULT 'Business'",
            "ALTER TABLE mininotify.\"Orgs\" ADD COLUMN IF NOT EXISTS \"WebhookCallbackUrl\" text NULL",
            "ALTER TABLE mininotify.\"Orgs\" ADD COLUMN IF NOT EXISTS \"RateLimitPerSec\" integer NOT NULL DEFAULT 50",
            "ALTER TABLE mininotify.\"Orgs\" ADD COLUMN IF NOT EXISTS \"CreditBalanceVnd\" numeric(18,2) NOT NULL DEFAULT 10000000",
            "ALTER TABLE mininotify.\"Orgs\" ADD COLUMN IF NOT EXISTS \"IsActive\" boolean NOT NULL DEFAULT true",
            "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_Orgs_ApiKey\" ON mininotify.\"Orgs\" (\"ApiKey\")",
            "ALTER TABLE mininotify.\"Templates\" ADD COLUMN IF NOT EXISTS \"Category\" text NOT NULL DEFAULT 'Transactional'",
            "ALTER TABLE mininotify.\"Templates\" ADD COLUMN IF NOT EXISTS \"Version\" integer NOT NULL DEFAULT 1",
            "ALTER TABLE mininotify.\"Templates\" ADD COLUMN IF NOT EXISTS \"ApprovalStatus\" text NOT NULL DEFAULT 'Active'",
            "ALTER TABLE mininotify.\"Templates\" ADD COLUMN IF NOT EXISTS \"ExternalTemplateId\" text NULL",
            "ALTER TABLE mininotify.\"Templates\" ADD COLUMN IF NOT EXISTS \"SampleDataJson\" text NOT NULL DEFAULT '{}'",
            "ALTER TABLE mininotify.\"Templates\" ADD COLUMN IF NOT EXISTS \"UpdatedAt\" timestamp NOT NULL DEFAULT now()",
            "ALTER TABLE mininotify.\"Notifications\" ADD COLUMN IF NOT EXISTS \"TemplateVersion\" integer NOT NULL DEFAULT 1",
            "ALTER TABLE mininotify.\"Notifications\" ADD COLUMN IF NOT EXISTS \"EventType\" text NULL",
            "ALTER TABLE mininotify.\"Notifications\" ADD COLUMN IF NOT EXISTS \"Priority\" text NOT NULL DEFAULT 'Normal'",
            "ALTER TABLE mininotify.\"Notifications\" ADD COLUMN IF NOT EXISTS \"MaxRetries\" integer NOT NULL DEFAULT 3",
            "ALTER TABLE mininotify.\"Notifications\" ADD COLUMN IF NOT EXISTS \"RetryLogsJson\" text NOT NULL DEFAULT '[]'",
            "ALTER TABLE mininotify.\"Notifications\" ADD COLUMN IF NOT EXISTS \"IsDeadLetter\" boolean NOT NULL DEFAULT false",
            "ALTER TABLE mininotify.\"Notifications\" ADD COLUMN IF NOT EXISTS \"DlqReason\" text NULL",
            "ALTER TABLE mininotify.\"Notifications\" ADD COLUMN IF NOT EXISTS \"DlqResolved\" boolean NOT NULL DEFAULT false",
            "ALTER TABLE mininotify.\"Notifications\" ADD COLUMN IF NOT EXISTS \"DlqResolvedAt\" timestamp NULL",
            "ALTER TABLE mininotify.\"Notifications\" ADD COLUMN IF NOT EXISTS \"SegmentsCount\" integer NOT NULL DEFAULT 1",
            "ALTER TABLE mininotify.\"Notifications\" ADD COLUMN IF NOT EXISTS \"UnitCostVnd\" numeric(18,2) NOT NULL DEFAULT 0",
            "ALTER TABLE mininotify.\"Notifications\" ADD COLUMN IF NOT EXISTS \"FallbackUsed\" boolean NOT NULL DEFAULT false",
            "ALTER TABLE mininotify.\"Notifications\" ADD COLUMN IF NOT EXISTS \"FallbackFromChannel\" integer NULL",
            "ALTER TABLE mininotify.\"Notifications\" ADD COLUMN IF NOT EXISTS \"ParentNotificationId\" integer NULL",
            $"CREATE TABLE IF NOT EXISTS mininotify.\"TemplateVersions\" (\"Id\" serial PRIMARY KEY, \"OrgId\" uuid NOT NULL DEFAULT '{def}', \"TemplateId\" integer NOT NULL, \"Version\" integer NOT NULL DEFAULT 1, \"Subject\" text NOT NULL DEFAULT '', \"Body\" text NOT NULL DEFAULT '', \"ChangeNote\" text NULL, \"ChangedBy\" text NOT NULL DEFAULT 'System', \"IsPublished\" boolean NOT NULL DEFAULT true, \"CreatedAt\" timestamp NOT NULL DEFAULT now())",
            $"CREATE TABLE IF NOT EXISTS mininotify.\"RoutingRules\" (\"Id\" serial PRIMARY KEY, \"OrgId\" uuid NOT NULL DEFAULT '{def}', \"Code\" text NOT NULL DEFAULT '', \"Name\" text NOT NULL DEFAULT '', \"EventType\" text NOT NULL DEFAULT '*', \"Priority\" integer NOT NULL DEFAULT 10, \"PrimaryChannel\" integer NOT NULL DEFAULT 2, \"FallbackChain\" text NOT NULL DEFAULT 'Zalo -> SMS -> Email', \"FallbackTemplateCode\" text NULL, \"MaxRetries\" integer NOT NULL DEFAULT 3, \"CostPerPrimaryVnd\" numeric(18,2) NOT NULL DEFAULT 220, \"CostPerFallbackVnd\" numeric(18,2) NOT NULL DEFAULT 850, \"Active\" boolean NOT NULL DEFAULT true, \"UpdatedAt\" timestamp NOT NULL DEFAULT now())",
            "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_RoutingRules_OrgId_Code\" ON mininotify.\"RoutingRules\" (\"OrgId\", \"Code\")"
        };
        foreach (var t in tables) sql.Add($"ALTER TABLE mininotify.\"{t}\" ADD COLUMN IF NOT EXISTS \"OrgId\" uuid NOT NULL DEFAULT '{def}'");
        var conn = db.Database.GetDbConnection();
        var wasOpen = conn.State == System.Data.ConnectionState.Open;
        if (!wasOpen) await conn.OpenAsync();
        try
        {
            foreach (var s in sql)
            {
                try
                {
                    await using var cmd = conn.CreateCommand();
                    cmd.CommandText = s;
                    await cmd.ExecuteNonQueryAsync();
                }
                catch (Exception ex)
                {
                    Serilog.Log.Warning("MigratePostgresAsync skipped statement ({Msg}): {Sql}", ex.Message, s);
                }
            }
        }
        finally
        {
            if (!wasOpen) await conn.CloseAsync();
        }
    }
}
