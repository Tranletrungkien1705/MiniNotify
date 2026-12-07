using Microsoft.EntityFrameworkCore;
using MiniNotify.Models;
namespace MiniNotify.Data;

public static class Seeder
{
    public static async Task SeedAsync(AppDbContext db)
    {
        await db.Database.EnsureCreatedAsync();
        await MigrateSqliteAutoAsync(db);
        await MigratePostgresAsync(db);
        if (!await db.Orgs.AnyAsync(o => o.Id == TenantContext.DefaultOrgId))
        { db.Orgs.Add(new Org { Id = TenantContext.DefaultOrgId, Name = "Demo Thông báo", ApiKey = TenantContext.DefaultApiKey }); await db.SaveChangesAsync(); }

        await SeedRichEnterpriseDataAsync(db);
    }

    /// <summary>Backfill mẫu thông báo đa kênh và nhật ký gửi thực tế — 100% idempotent theo Code &amp; khóa tổ hợp.</summary>
    public static async Task SeedRichEnterpriseDataAsync(AppDbContext db)
    {
        var orgId = TenantContext.DefaultOrgId;

        var templateDefs = new (string Code, string Name, Channel Channel, string Subject, string Body)[]
        {
            ("INV_ISSUED", "HĐĐT đã phát hành", Channel.Email,
                "Hóa đơn {{invoiceNo}} đã phát hành",
                "Kính gửi {{name}},\nHóa đơn {{invoiceNo}} trị giá {{total}} đã được phát hành. Mã tra cứu: {{code}}."),
            ("OTP", "Mã OTP", Channel.Sms, "",
                "Ma OTP cua ban la {{otp}}, hieu luc 5 phut."),
            ("PROMO", "Khuyến mãi", Channel.Zalo, "",
                "{{name}} ơi, quét mã tem để quay trúng thưởng tại {{link}}!"),
            ("ORDER_WEBHOOK", "Webhook đơn hàng", Channel.Webhook, "order.paid",
                "{\"event\":\"order.paid\",\"orderCode\":\"{{code}}\",\"amount\":\"{{total}}\"}"),

            ("ZNS_COD_CONFIRM", "ZNS Xác nhận đơn COD >500k", Channel.Zalo, "Xác nhận đơn COD {{orderCode}}",
                "Chào {{name}}, đơn hàng {{orderCode}} trị giá {{codAmount}}đ (COD) đang chờ xuất kho. Vui lòng xác nhận hoặc chuyển VietQR để giảm 15.000đ."),
            ("ZNS_DELIVERED_QR", "ZNS Giao hàng + Kích hoạt QR MiniStamp", Channel.Zalo, "Giao thành công {{orderCode}}",
                "Đơn {{orderCode}} đã giao thành công tới {{name}}. Quét mã QR MiniStamp trên tem hộp để kích hoạt bảo hành và nhận quà: {{stampUrl}}"),
            ("ZNS_SVC_REMIND", "ZNS Nhắc lịch bảo dưỡng MiniBooking", Channel.Zalo, "Nhắc lịch bảo dưỡng {{plateNo}}",
                "Kính gửi {{name}}, xe {{plateNo}} sắp đến kỳ bảo dưỡng {{kmMilestone}}km. Đặt lịch tại {{branchName}} qua MiniBooking: {{bookingUrl}}"),
            ("EMAIL_VAT_QINVOICE", "Email Hóa đơn VAT QinvoiceLite", Channel.Email, "[QinvoiceLite] Hóa đơn GTGT {{serial}}-{{invoiceNo}}",
                "Kính gửi Quý khách {{companyName}} (MST: {{taxCode}}),\nĐính kèm hóa đơn GTGT ký số QinvoiceLite số {{serial}}-{{invoiceNo}}, tổng thanh toán {{total}}đ. Mã CQT: {{cqtCode}}."),
            ("SMS_OTP_MINISIGN", "SMS OTP Ký hợp đồng MiniSign", Channel.Sms, "",
                "MiniSign: Ma OTP ky hop dong dien tu {{contractNo}} la {{otp}}. Hieu luc 3 phut. Khong chia se ma nay."),
            ("PUSH_WMS_LOWSTOCK", "Push Cảnh báo tồn kho thấp MiniWMS", Channel.Push, "Cảnh báo tồn kho thấp: {{sku}}",
                "Kho {{warehouse}} chỉ còn {{qty}} {{unit}} mã {{sku}} (dưới ngưỡng an toàn {{minQty}}). Vui lòng tạo phiếu đề xuất nhập hàng."),
            ("ZNS_WARRANTY_ACT", "ZNS Kích hoạt bảo hành MiniCare", Channel.Zalo, "Bảo hành điện tử {{serialNo}}",
                "Sản phẩm {{productName}} (Serial: {{serialNo}}) của {{name}} đã kích hoạt bảo hành 24 tháng đến {{expireDate}}."),
            ("EMAIL_B2B_QUOTE", "Email Báo giá B2B & Hợp đồng khung", Channel.Email, "Báo giá đơn hàng B2B #{{quoteNo}} — {{companyName}}",
                "Kính gửi Anh/Chị {{contactName}},\nGửi Quý công ty {{companyName}} bảng báo giá lô {{qty}} sản phẩm trị giá {{total}}đ, hiệu lực đến {{validUntil}}."),
            ("SMS_VIETQR_PAID", "SMS Xác nhận thanh toán VietQR", Channel.Sms, "",
                "Thanh toan VietQR thanh cong {{amount}}d cho don hang {{orderCode}}. Cam on quy khach da su dung dich vu."),
            ("PUSH_FORM_APPROVAL", "Push Nhắc duyệt hồ sơ MiniForm", Channel.Push, "Chờ duyệt: {{submissionCode}}",
                "{{submitter}} vừa gửi {{formTitle}} ({{submissionCode}}). Nhấn để kiểm tra và phê duyệt ngay."),
            ("ZNS_KOC_PAYOUT", "ZNS Đối soát hoa hồng KOC/Affiliate", Channel.Zalo, "Đối soát hoa hồng kỳ {{period}}",
                "Chúc mừng {{kocName}}, hoa hồng Affiliate kỳ {{period}} từ {{ordersCount}} đơn thành công là {{commission}}đ sẽ được chi trả ngày {{payDate}}."),
            ("EMAIL_HR_PAYSLIP", "Email Phiếu lương tháng MiniHR", Channel.Email, "Phiếu lương tháng {{period}} — {{empCode}}",
                "Chào {{fullName}},\nPhiếu lương kỳ {{period}} đã phát hành. Thực lĩnh: {{netSalary}}đ (đã khấu trừ BHXH & thuế TNCN)."),
            ("WEBHOOK_SHIP_STATUS", "Webhook Trạng thái vận đơn 3PL", Channel.Webhook, "shipment.updated",
                "{\"event\":\"shipment.updated\",\"trackingNo\":\"{{trackingNo}}\",\"status\":\"{{shipStatus}}\",\"hub\":\"{{hubCode}}\"}")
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
                    Subject = td.Subject,
                    Body = td.Body,
                    Active = true
                };
                db.Templates.Add(existing);
                addedTpl = true;
            }
            tplMap[td.Code] = existing;
        }
        if (addedTpl) await db.SaveChangesAsync();

        var now = DateTime.UtcNow;
        const string logDelivered = "[{\"action\":\"Gửi lần đầu\",\"status\":\"Sent\",\"code\":\"200\",\"detail\":\"Accepted by provider\"},{\"action\":\"Callback xác nhận\",\"status\":\"Delivered\",\"code\":\"200\",\"detail\":\"Đã giao tới thiết bị người nhận\"}]";
        const string logRetriedDelivered = "[{\"action\":\"Gửi lần đầu\",\"status\":\"Failed\",\"code\":\"504\",\"detail\":\"Provider timeout\"},{\"action\":\"Thử lại #1\",\"status\":\"Sent\",\"code\":\"200\",\"detail\":\"Accepted after retry\"},{\"action\":\"Webhook xác nhận\",\"status\":\"Delivered\",\"code\":\"200\",\"detail\":\"Delivered\"}]";
        const string logSent = "[{\"action\":\"Gửi lần đầu\",\"status\":\"Sent\",\"code\":\"202\",\"detail\":\"Đã đẩy sang nhà cung cấp, chờ callback\"}]";
        const string logQueued = "[{\"action\":\"Xếp hàng\",\"status\":\"Queued\",\"code\":\"0\",\"detail\":\"Đang chờ worker xử lý theo lô\"}]";
        const string logFailed = "[{\"action\":\"Gửi lần đầu\",\"status\":\"Failed\",\"code\":\"400\",\"detail\":\"Sai định dạng hoặc thuê bao không hợp lệ\"},{\"action\":\"Thử lại #1\",\"status\":\"Failed\",\"code\":\"422\",\"detail\":\"Từ chối vĩnh viễn từ nhà mạng\"}]";

        var notifDefs = new (string? TplCode, Channel Channel, string To, string Subject, string Body, NotiStatus Status, string Provider, string? Code, string? Err, int RetryCount, string Logs, int CreatedMinsAgo, int? SentMinsAgo, int? DeliveredMinsAgo)[]
        {
            ("INV_ISSUED", Channel.Email, "kh@dongdo.vn", "Hóa đơn 1C26TAA-00000001 đã phát hành",
                "Kính gửi Nguyễn Văn A,\nHóa đơn 1C26TAA-00000001 trị giá 550.000.000đ đã được phát hành.",
                NotiStatus.Delivered, "SMTP", "200", null, 0,
                "[{\"action\":\"Gửi lần đầu\",\"status\":\"Sent\",\"code\":\"200\",\"detail\":\"SMTP accepted\"},{\"action\":\"Webhook xác nhận\",\"status\":\"Delivered\",\"code\":\"200\",\"detail\":\"Người nhận đã mở\"}]",
                32, 30, 29),
            ("OTP", Channel.Sms, "090", "", "Ma OTP cua ban la 482910, hieu luc 5 phut.",
                NotiStatus.Failed, "SMSBrand", "400", "Số điện thoại không hợp lệ", 0,
                "[{\"action\":\"Gửi lần đầu\",\"status\":\"Failed\",\"code\":\"400\",\"detail\":\"Số điện thoại không hợp lệ\"}]",
                25, null, null),

            ("ZNS_COD_CONFIRM", Channel.Zalo, "0903112233", "Xác nhận đơn COD DH-2604-1012",
                "Chào Nguyễn Hoàng Nam, đơn hàng DH-2604-1012 trị giá 1.450.000đ (COD) đang chờ xuất kho. Vui lòng xác nhận hoặc chuyển VietQR để giảm 15.000đ.",
                NotiStatus.Delivered, "ZaloOA", "0", null, 0, logDelivered, 240, 239, 238),
            ("ZNS_COD_CONFIRM", Channel.Zalo, "0912889900", "Xác nhận đơn COD DH-2604-1015",
                "Chào Trần Minh Anh, đơn hàng DH-2604-1015 trị giá 890.000đ (COD) đang chờ xuất kho. Vui lòng xác nhận hoặc chuyển VietQR để giảm 15.000đ.",
                NotiStatus.Delivered, "ZaloOA", "0", null, 1, logRetriedDelivered, 210, 208, 207),
            ("ZNS_COD_CONFIRM", Channel.Zalo, "0988776655", "Xác nhận đơn COD DH-2604-1019",
                "Chào Lê Thị Hương, đơn hàng DH-2604-1019 trị giá 2.350.000đ (COD) đang chờ xuất kho.",
                NotiStatus.Failed, "ZaloOA", "-124", "Thuê bao chưa kích hoạt Zalo cá nhân", 2, logFailed, 195, 194, null),

            ("ZNS_DELIVERED_QR", Channel.Zalo, "0934112201", "Giao thành công DH-2604-0988",
                "Đơn DH-2604-0988 đã giao thành công tới Phạm Bảo Ngọc. Quét mã QR MiniStamp trên tem hộp để kích hoạt bảo hành và nhận quà.",
                NotiStatus.Delivered, "ZaloOA", "0", null, 0, logDelivered, 180, 179, 178),
            ("ZNS_DELIVERED_QR", Channel.Zalo, "0977223344", "Giao thành công DH-2604-0991",
                "Đơn DH-2604-0991 đã giao thành công tới Đỗ Gia Huy. Quét mã QR MiniStamp trên tem hộp để kích hoạt bảo hành.",
                NotiStatus.Delivered, "ZaloOA", "0", null, 0, logDelivered, 165, 164, 163),

            ("ZNS_SVC_REMIND", Channel.Zalo, "0902334455", "Nhắc lịch bảo dưỡng 30K-686.88",
                "Kính gửi Hoàng Văn Dũng, xe 30K-686.88 sắp đến kỳ bảo dưỡng 20.000km. Đặt lịch tại Xưởng Giải Phóng qua MiniBooking.",
                NotiStatus.Delivered, "ZaloOA", "0", null, 0, logDelivered, 150, 149, 148),
            ("ZNS_SVC_REMIND", Channel.Zalo, "0919667788", "Nhắc lịch bảo dưỡng 51K-345.67",
                "Kính gửi Lý Thị Mai, xe 51K-345.67 sắp đến kỳ bảo dưỡng 10.000km. Đặt lịch tại Xưởng Thủ Đức qua MiniBooking.",
                NotiStatus.Sent, "ZaloOA", "202", null, 0, logSent, 20, 19, null),

            ("EMAIL_VAT_QINVOICE", Channel.Email, "ketoan@saoviet-trans.vn", "[QinvoiceLite] Hóa đơn GTGT 1C26TAA-00000182",
                "Kính gửi Quý khách Công ty CP Vận tải Sao Việt (MST: 0105678912),\nĐính kèm hóa đơn GTGT ký số QinvoiceLite số 1C26TAA-00000182, tổng thanh toán 148.500.000đ.",
                NotiStatus.Delivered, "SMTP", "200", null, 0, logDelivered, 140, 139, 138),
            ("EMAIL_VAT_QINVOICE", Channel.Email, "finance@anphatlog.vn", "[QinvoiceLite] Hóa đơn GTGT 1C26TAA-00000183",
                "Kính gửi Quý khách Công ty TNHH Logistics An Phát (MST: 0312345678),\nĐính kèm hóa đơn GTGT ký số QinvoiceLite số 1C26TAA-00000183, tổng thanh toán 64.200.000đ.",
                NotiStatus.Delivered, "SMTP", "200", null, 1, logRetriedDelivered, 130, 128, 127),
            ("EMAIL_VAT_QINVOICE", Channel.Email, "invalid-mailbox@no-mx-domain.invalid", "[QinvoiceLite] Hóa đơn GTGT 1C26TAA-00000184",
                "Kính gửi Quý khách Công ty TNHH Minh Tâm,\nĐính kèm hóa đơn GTGT ký số QinvoiceLite số 1C26TAA-00000184.",
                NotiStatus.Failed, "SMTP", "550", "550 5.1.1 User unknown / Bounce", 2, logFailed, 120, 119, null),

            ("SMS_OTP_MINISIGN", Channel.Sms, "0901223388", "",
                "MiniSign: Ma OTP ky hop dong dien tu HDKT-2026-041 la 739204. Hieu luc 3 phut. Khong chia se ma nay.",
                NotiStatus.Delivered, "SMSBrand", "200", null, 0, logDelivered, 110, 110, 109),
            ("SMS_OTP_MINISIGN", Channel.Sms, "0913556699", "",
                "MiniSign: Ma OTP ky hop dong dien tu HDKT-2026-042 la 615892. Hieu luc 3 phut. Khong chia se ma nay.",
                NotiStatus.Delivered, "SMSBrand", "200", null, 0, logDelivered, 100, 100, 99),
            ("SMS_OTP_MINISIGN", Channel.Sms, "0982110099", "",
                "MiniSign: Ma OTP ky hop dong dien tu HDKT-2026-043 la 394811. Hieu luc 3 phut. Khong chia se ma nay.",
                NotiStatus.Sent, "SMSBrand", "202", null, 0, logSent, 12, 11, null),

            ("PUSH_WMS_LOWSTOCK", Channel.Push, "fcm:wms-thuduc-mgr-01", "Cảnh báo tồn kho thấp: PT-LOCNHOT-09",
                "Kho Thủ Đức chỉ còn 14 cái mã PT-LOCNHOT-09 (dưới ngưỡng an toàn 30). Vui lòng tạo phiếu đề xuất nhập hàng.",
                NotiStatus.Delivered, "FCM", "200", null, 0, logDelivered, 95, 95, 94),
            ("PUSH_WMS_LOWSTOCK", Channel.Push, "fcm:wms-longbien-mgr-02", "Cảnh báo tồn kho thấp: PK-CAM4K-26",
                "Kho Long Biên chỉ còn 6 bộ mã PK-CAM4K-26 (dưới ngưỡng an toàn 20). Vui lòng tạo phiếu đề xuất nhập hàng.",
                NotiStatus.Delivered, "FCM", "200", null, 0, logDelivered, 85, 85, 84),
            ("PUSH_WMS_LOWSTOCK", Channel.Push, "fcm:wms-danang-old-token", "Cảnh báo tồn kho thấp: PT-MA-PHANH-04",
                "Kho Đà Nẵng chỉ còn 9 bộ mã PT-MA-PHANH-04 (dưới ngưỡng an toàn 25).",
                NotiStatus.Failed, "FCM", "410", "NotRegistered — FCM device token hết hạn", 1, logFailed, 80, 79, null),

            ("ZNS_WARRANTY_ACT", Channel.Zalo, "0906771122", "Bảo hành điện tử SN-2604-8812",
                "Sản phẩm Camera hành trình 4K Pro (Serial: SN-2604-8812) của Huỳnh Minh Khôi đã kích hoạt bảo hành 24 tháng đến 07/12/2028.",
                NotiStatus.Delivered, "ZaloOA", "0", null, 0, logDelivered, 75, 74, 73),
            ("EMAIL_B2B_QUOTE", Channel.Email, "muasam@dai-phat.vn", "Báo giá đơn hàng B2B #BG-2604-019 — Công ty TNHH TM Đại Phát",
                "Kính gửi Anh/Chị Trần Minh Quân,\nGửi Quý công ty báo giá lô 50 thiết bị trị giá 325.000.000đ, hiệu lực đến 30/12/2026.",
                NotiStatus.Delivered, "SMTP", "200", null, 0, logDelivered, 70, 69, 68),
            ("SMS_VIETQR_PAID", Channel.Sms, "0918445566", "",
                "Thanh toan VietQR thanh cong 1.435.000d cho don hang DH-2604-1012. Cam on quy khach da su dung dich vu.",
                NotiStatus.Delivered, "SMSBrand", "200", null, 0, logDelivered, 65, 65, 64),
            ("SMS_VIETQR_PAID", Channel.Sms, "0945778899", "",
                "Thanh toan VietQR thanh cong 2.185.000d cho don hang DH-2604-1024. Cam on quy khach da su dung dich vu.",
                NotiStatus.Queued, "SMSBrand", null, null, 0, logQueued, 5, null, null),

            ("PUSH_FORM_APPROVAL", Channel.Push, "fcm:director-bgd-01", "Chờ duyệt: SUB-2026-0021",
                "Nguyễn Minh Tú vừa gửi Phiếu Đề xuất Nhập Lô Hàng 1688 (SUB-2026-0021). Nhấn để kiểm tra và phê duyệt ngay.",
                NotiStatus.Delivered, "FCM", "200", null, 0, logDelivered, 55, 55, 54),
            ("PUSH_FORM_APPROVAL", Channel.Push, "fcm:sales-mgr-02", "Chờ duyệt: SUB-2026-0028",
                "Phạm Thu Hà vừa gửi Phiếu Duyệt Chiết khấu Bán hàng MiniHTC (SUB-2026-0028). Nhấn để kiểm tra và phê duyệt ngay.",
                NotiStatus.Queued, "FCM", null, null, 0, logQueued, 3, null, null),

            ("ZNS_KOC_PAYOUT", Channel.Zalo, "0937998811", "Đối soát hoa hồng kỳ 2026-11",
                "Chúc mừng Đặng Thu Trang (KOC), hoa hồng Affiliate kỳ 2026-11 từ 142 đơn thành công là 18.450.000đ sẽ được chi trả ngày 10/12/2026.",
                NotiStatus.Delivered, "ZaloOA", "0", null, 0, logDelivered, 45, 44, 43),
            ("EMAIL_HR_PAYSLIP", Channel.Email, "an.nv@vinacore.vn", "Phiếu lương tháng 2026-11 — NV0001",
                "Chào Nguyễn Văn An,\nPhiếu lương kỳ 2026-11 đã phát hành. Thực lĩnh: 23.420.000đ (đã khấu trừ BHXH & thuế TNCN).",
                NotiStatus.Queued, "SMTP", null, null, 0, logQueued, 2, null, null),
            ("WEBHOOK_SHIP_STATUS", Channel.Webhook, "https://oms.minishop.vn/hooks/3pl", "shipment.updated",
                "{\"event\":\"shipment.updated\",\"trackingNo\":\"GHN-VN26040091\",\"status\":\"PICKED_UP\",\"hub\":\"79KH01\"}",
                NotiStatus.Delivered, "WebhookHTTP", "200", null, 1, logRetriedDelivered, 40, 39, 38)
        };

        bool addedNotif = false;
        foreach (var nd in notifDefs)
        {
            var exists = await db.Notifications.IgnoreQueryFilters().AnyAsync(n =>
                n.OrgId == orgId &&
                n.Channel == nd.Channel &&
                n.ToAddress == nd.To &&
                n.Subject == nd.Subject &&
                n.Body == nd.Body);
            if (exists) continue;

            Template? tpl = null;
            if (nd.TplCode != null) tplMap.TryGetValue(nd.TplCode, out tpl);

            db.Notifications.Add(new Notification
            {
                OrgId = orgId,
                TemplateId = tpl?.Id,
                TemplateName = tpl?.Name,
                Channel = nd.Channel,
                ToAddress = nd.To,
                Subject = nd.Subject,
                Body = nd.Body,
                Status = nd.Status,
                Provider = nd.Provider,
                ResultCode = nd.Code,
                Error = nd.Err,
                RetryCount = nd.RetryCount,
                RetryLogsJson = nd.Logs,
                CreatedAt = now.AddMinutes(-nd.CreatedMinsAgo),
                SentAt = nd.SentMinsAgo.HasValue ? now.AddMinutes(-nd.SentMinsAgo.Value) : null,
                DeliveredAt = nd.DeliveredMinsAgo.HasValue ? now.AddMinutes(-nd.DeliveredMinsAgo.Value) : null
            });
            addedNotif = true;
        }
        if (addedNotif) await db.SaveChangesAsync();
    }

    private static async Task MigrateSqliteAutoAsync(AppDbContext db)
    {
        if (!db.Database.IsSqlite()) return;
        var hasCol = false;
        var conn = db.Database.GetDbConnection();
        var wasOpen = conn.State == System.Data.ConnectionState.Open;
        if (!wasOpen) await conn.OpenAsync();
        try
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA table_info(\"Notifications\");";
            using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
                if (string.Equals(r["name"]?.ToString(), "RetryLogsJson", StringComparison.OrdinalIgnoreCase))
                    hasCol = true;
        }
        finally { if (!wasOpen) await conn.CloseAsync(); }

        if (!hasCol)
        {
            try { await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"Notifications\" ADD COLUMN \"RetryLogsJson\" TEXT NOT NULL DEFAULT '[]'"); }
            catch (Exception ex) { Serilog.Log.Debug("MigrateSqliteAutoAsync skipped: {Msg}", ex.Message); }
        }
    }

    private static async Task MigratePostgresAsync(AppDbContext db)
    {
        if (!db.Database.IsNpgsql()) return;
        var def = TenantContext.DefaultOrgId;
        var tables = new[] { "Templates", "Notifications" };
        var sql = new List<string> {
            "CREATE TABLE IF NOT EXISTS mininotify.\"Orgs\" (\"Id\" uuid PRIMARY KEY, \"Name\" text NOT NULL DEFAULT '', \"ApiKey\" text NOT NULL DEFAULT '', \"CreatedAt\" timestamp NOT NULL DEFAULT now())",
            "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_Orgs_ApiKey\" ON mininotify.\"Orgs\" (\"ApiKey\")",
            "ALTER TABLE mininotify.\"Notifications\" ADD COLUMN IF NOT EXISTS \"RetryLogsJson\" text NOT NULL DEFAULT '[]'" };
        foreach (var t in tables) sql.Add($"ALTER TABLE mininotify.\"{t}\" ADD COLUMN IF NOT EXISTS \"OrgId\" uuid NOT NULL DEFAULT '{def}'");
        foreach (var s in sql)
        {
            try { await db.Database.ExecuteSqlRawAsync(s); }
            catch (Exception ex) { Serilog.Log.Debug("MigratePostgresAsync skipped statement: {Msg}", ex.Message); }
        }
    }
}
