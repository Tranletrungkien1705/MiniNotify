using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MiniNotify.Data;
using MiniNotify.Models;
using MiniNotify.Services;
using Xunit;

namespace MiniNotify.Tests;

public class Phase2HWorkflowTests
{
    private static (AppDbContext db, NotifyService svc, NotifyExportService exp, SqliteConnection conn) NewEnv()
    {
        var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        var opt = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        var tenant = new TenantContext { OrgId = TenantContext.DefaultOrgId };
        var db = new AppDbContext(opt, tenant);
        db.Database.EnsureCreated();
        return (db, new NotifyService(db, tenant), new NotifyExportService(db, tenant), conn);
    }

    [Fact]
    public async Task TemplateVersioning_And_Preview_CalculatesGsm7AndUcs2Segments()
    {
        var (db, svc, _, conn) = NewEnv();
        using (conn)
        {
            await Seeder.SeedAsync(db);

            // Tạo mẫu mới -> tự động có Version 1
            var (ok1, _, id) = await svc.SaveTemplateAsync(new Template
            {
                Code = "TEST_VER_SMS",
                Name = "Test SMS Versioning",
                Channel = Channel.Sms,
                Category = "OTP",
                Subject = "",
                Body = "Ma OTP cua ban la {{otp}}"
            });
            Assert.True(ok1);

            // Sửa nội dung -> tự tăng lên Version 2
            var (ok2, _, _) = await svc.SaveTemplateAsync(new Template
            {
                Id = id,
                Code = "TEST_VER_SMS",
                Name = "Test SMS Versioning",
                Channel = Channel.Sms,
                Category = "OTP",
                Subject = "",
                Body = "Mã OTP có dấu tiếng Việt của bạn là {{otp}} — vui lòng không chia sẻ cho bất kỳ ai kể cả nhân viên hỗ trợ kỹ thuật."
            });
            Assert.True(ok2);

            var versions = await svc.TemplateVersionsAsync(id);
            Assert.Equal(2, versions.Count);
            Assert.Equal(2, versions[0].Version);

            // Preview với chuỗi Unicode dài > 70 ký tự -> phải chia >= 2 segments UCS-2
            var previewUcs2 = await svc.PreviewTemplateAsync(id, Channel.Sms, null, null, new() { ["otp"] = "998877" });
            Assert.Contains("UCS-2", previewUcs2.Encoding);
            Assert.True(previewUcs2.Segments >= 2);
            Assert.Equal(70, previewUcs2.SingleSegmentLimit);
            Assert.Contains("998877", previewUcs2.RenderedBody);

            // Rollback / Publish lại v1 (GSM-7 ngắn -> 1 segment)
            var v1 = versions.First(v => v.Version == 1);
            var (pubOk, _) = await svc.PublishTemplateVersionAsync(id, v1.Id);
            Assert.True(pubOk);

            var previewGsm7 = await svc.PreviewTemplateAsync(id, Channel.Sms, null, null, new() { ["otp"] = "123456" });
            Assert.Contains("GSM-7", previewGsm7.Encoding);
            Assert.Equal(1, previewGsm7.Segments);
            Assert.Equal(160, previewGsm7.SingleSegmentLimit);
        }
    }

    [Fact]
    public async Task SmartRouting_ZaloPrimaryFails_AutoFallbacksToSms_AndLogsBoth()
    {
        var (db, svc, _, conn) = NewEnv();
        using (conn)
        {
            await Seeder.SeedAsync(db);

            // Rule mặc định COD_CONFIRM là Zalo -> SMS -> Email
            var rules = await svc.RoutingRulesAsync();
            Assert.Contains(rules, r => r.EventType == "COD_CONFIRM");

            var res = await svc.SendSmartAsync(new SmartSendRequest(
                EventType: "COD_CONFIRM",
                TemplateCode: "ZNS_COD_CONFIRM",
                PreferredChannel: Channel.Zalo,
                To: "0903112233",
                Targets: new() { ["zalo"] = "0903112233", ["sms"] = "0903112233", ["email"] = "kh@dongdo.vn" },
                Subject: "Xác nhận COD",
                Body: "Đơn COD 1.500.000đ",
                Data: new() { ["name"] = "Nam", ["orderCode"] = "DH-999", ["codAmount"] = "1.500.000" },
                SimulatePrimaryFail: true,
                SimulatedErrorCode: "-124"));

            Assert.True(res.Ok);
            Assert.True(res.FallbackUsed);
            Assert.Equal("SMS", res.FinalChannel);
            Assert.Equal(2, res.Attempts.Count);
            Assert.Equal("Failed", res.Attempts[0].Status);
            Assert.Equal("-124", res.Attempts[0].Code);
            Assert.Equal("Sent", res.Attempts[1].Status);

            var child = await svc.GetNotificationAsync(res.FinalId);
            Assert.NotNull(child);
            Assert.True(child!.FallbackUsed);
            Assert.Equal(Channel.Zalo, child.FallbackFromChannel);
            Assert.Equal(res.PrimaryId, child.ParentNotificationId);
            Assert.True(child.UnitCostVnd > 0);
        }
    }

    [Fact]
    public async Task SmartRouting_AllChannelsFail_MovesIntoDlq()
    {
        var (db, svc, _, conn) = NewEnv();
        using (conn)
        {
            await Seeder.SeedAsync(db);

            // Tạo rule chỉ gồm Zalo -> SMS với địa chỉ sai toàn bộ
            var (okRule, _, _) = await svc.SaveRoutingRuleAsync(new RoutingRule
            {
                Code = "TEST-FAIL-ALL",
                Name = "Test DLQ Exhaustion",
                EventType = "FAIL_ALL_EVENT",
                Priority = 1,
                PrimaryChannel = Channel.Zalo,
                FallbackChain = "Zalo -> SMS",
                MaxRetries = 2
            });
            Assert.True(okRule);

            var res = await svc.SendSmartAsync(new SmartSendRequest(
                EventType: "FAIL_ALL_EVENT",
                TemplateCode: null,
                PreferredChannel: Channel.Zalo,
                To: "bad",
                Targets: null,
                Subject: "Test",
                Body: "Body",
                Data: null));

            Assert.False(res.Ok);
            var dlqItems = await svc.DlqNotificationsAsync(null, "bad");
            Assert.Contains(dlqItems, d => d.Id == res.PrimaryId || d.Id == res.FinalId);
        }
    }

    [Fact]
    public async Task DlqWorkbench_RequeueFix_BulkRetry_And_Resolve()
    {
        var (db, svc, _, conn) = NewEnv();
        using (conn)
        {
            await Seeder.SeedAsync(db);

            var dlqBefore = await svc.DlqNotificationsAsync(null, null);
            Assert.True(dlqBefore.Count >= 3);

            // Sửa SĐT hỏng "090" thành SĐT chuẩn & Requeue
            var badSms = dlqBefore.First(x => x.Channel == Channel.Sms && x.ToAddress == "090");
            var (rqOk, _) = await svc.RequeueDlqAsync(badSms.Id, Channel.Sms, "0903888999", null, null);
            Assert.True(rqOk);

            var reloaded = await svc.GetNotificationAsync(badSms.Id);
            Assert.Equal(NotiStatus.Sent, reloaded!.Status);
            Assert.False(reloaded.IsDeadLetter);

            // Resolve một bản ghi hard bounce 550
            var bounce = dlqBefore.First(x => x.ResultCode == "550");
            var (resOk, _) = await svc.ResolveDlqAsync(bounce.Id, "Đã xóa email sai khỏi CRM");
            Assert.True(resOk);

            var activeAfter = await svc.DlqNotificationsAsync(null, null, includeResolved: false);
            Assert.DoesNotContain(activeAfter, x => x.Id == badSms.Id);
            Assert.DoesNotContain(activeAfter, x => x.Id == bounce.Id);

            // BulkRetry với ID còn lỗi (không sửa địa chỉ vẫn trả kết quả có thống kê)
            var remainingIds = activeAfter.Take(2).Select(x => x.Id).ToList();
            if (remainingIds.Count > 0)
            {
                var bulk = await svc.BulkRetryDlqAsync(remainingIds);
                Assert.Equal(remainingIds.Count, bulk.Total);
            }
        }
    }

    [Fact]
    public async Task OrgCrud_Pagination_And_BiAnalyticsExports_WorkEndToEnd()
    {
        var (db, svc, exp, conn) = NewEnv();
        using (conn)
        {
            await Seeder.SeedAsync(db);

            // Org CRUD + Rotate Key
            var orgs = await svc.OrgsAsync();
            Assert.True(orgs.Count >= 2);

            var (cOk, _, created) = await svc.CreateOrgAsync(new Org
            {
                Code = "VNC-TEST",
                Name = "Chi nhánh Miền Trung",
                TaxCode = "0401234567",
                PlanTier = "Business",
                CreditBalanceVnd = 5_000_000m
            });
            Assert.True(cOk);
            Assert.NotNull(created);

            var oldKey = created!.ApiKey;
            var (rotOk, _, rotated) = await svc.RotateOrgKeyAsync(created.Id);
            Assert.True(rotOk);
            Assert.NotEqual(oldKey, rotated!.ApiKey);

            var (delOk, _) = await svc.DeleteOrgAsync(created.Id);
            Assert.True(delOk);

            // Pagination chuẩn 15 / 25 / 50
            var allNotifs = await svc.NotificationsAsync(null, null);
            var p15 = NotifyService.Paginate(allNotifs, 1, 15);
            Assert.Equal(15, p15.Items.Count);
            Assert.Equal(allNotifs.Count, p15.TotalCount);
            Assert.Equal(2, p15.TotalPages);

            var p25 = NotifyService.Paginate(allNotifs, 1, 25);
            Assert.Equal(25, p25.Items.Count);

            var p50 = NotifyService.Paginate(allNotifs, 1, 50);
            Assert.Equal(allNotifs.Count, p50.Items.Count);

            // BI Analytics & Exports (Excel + PdfSharpCore)
            var bi = await svc.NotifyBiAsync();
            Assert.True(bi.Total >= 27);
            Assert.True(bi.TotalCostVnd > 0);
            Assert.True(bi.ByChannel.Count >= 4);
            Assert.True(bi.FallbackCount >= 2);

            var biXlsx = await exp.ExportBiXlsxAsync();
            Assert.Equal(new byte[] { (byte)'P', (byte)'K', 0x03, 0x04 }, biXlsx[..4]);
            using var ms = new MemoryStream(biXlsx);
            using var wb = new XLWorkbook(ms);
            Assert.Equal(2, wb.Worksheets.Count);

            var biPdf = await exp.ExportBiPdfAsync();
            Assert.True(biPdf.Length > 800);
            Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(biPdf, 0, 5));
        }
    }
}
