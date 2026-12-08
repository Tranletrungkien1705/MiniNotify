using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MiniNotify.Controllers;
using MiniNotify.Data;
using MiniNotify.Models;
using MiniNotify.Services;
using Xunit;

namespace MiniNotify.Tests;

public class Wave23NotifyTests
{
    private static async Task<(AppDbContext db, NotifyService svc, ApiV1Controller ctrl, SqliteConnection conn)> NewEnvAsync()
    {
        var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        var opt = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        var tenant = new TenantContext { OrgId = TenantContext.DefaultOrgId };
        var db = new AppDbContext(opt, tenant);
        await Seeder.SeedAsync(db);
        var svc = new NotifyService(db, tenant);
        var ctrl = new ApiV1Controller(svc, new TestCache(), tenant) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        return (db, svc, ctrl, conn);
    }

    [Fact]
    public async Task CampaignScheduler_RespectsQuietHours_And_ExecuteFiltersDncAndCreditsCost()
    {
        var (db, svc, _, conn) = await NewEnvAsync();
        using (conn)
        {
            var seg = await db.AudienceSegments.FirstAsync(s => s.Code == "SEG-VIP-COD");
            var (okSave, _, campId) = await svc.SaveCampaignAsync(new Campaign
            {
                Code = "CMP-NIGHT-TEST",
                Name = "Test Quiet Hours & Execute",
                SegmentId = seg.Id,
                TemplateCode = "ZNS_COD_CONFIRM",
                Channel = Channel.Zalo,
                RespectQuietHours = true
            });
            Assert.True(okSave);

            // Schedule at 23:30 -> must auto-shift to 07:05 next morning per ND 91/2020
            var nightTime = new DateTime(2026, 12, 10, 23, 30, 0);
            var (okSched, schedMsg, schedCamp) = await svc.ScheduleCampaignAsync(campId, nightTime, true);
            Assert.True(okSched);
            Assert.Contains("07:05", schedMsg);
            Assert.Equal(7, schedCamp!.ScheduledAt!.Value.Hour);
            Assert.Equal(5, schedCamp.ScheduledAt!.Value.Minute);

            // Execute -> sends to non-suppressed Zalo opt-in contacts, skips DNC contact
            var (okExec, _, execCamp) = await svc.ExecuteCampaignAsync(campId);
            Assert.True(okExec);
            Assert.Equal("Completed", execCamp!.Status);
            Assert.True(execCamp.SentCount >= 3);
            Assert.True(execCamp.ActualCostVnd > 0m);
        }
    }

    [Fact]
    public async Task AbTemplateTest_SimulateRun_And_PromoteWinner_UpdateRoutingRule()
    {
        var (db, svc, _, conn) = await NewEnvAsync();
        using (conn)
        {
            var (okAdd, _, abId) = await svc.SaveAbTestAsync(new AbTemplateTest
            {
                Code = "AB-TEST-WARRANTY",
                Name = "So sánh ZNS Bảo hành A vs B",
                EventType = "WARRANTY_ACT",
                Channel = Channel.Zalo,
                VariantATemplateCode = "ZNS_WARRANTY_ACT",
                VariantBTemplateCode = "ZNS_DELIVERED_QR",
                SplitPctA = 50
            });
            Assert.True(okAdd);

            var (okSim, _, sim) = await svc.SimulateAbRunAsync(abId, 200);
            Assert.True(okSim);
            Assert.Equal(100, sim!.SentA);
            Assert.Equal(100, sim.SentB);
            Assert.False(string.IsNullOrWhiteSpace(sim.WinnerVariant));

            var (okProm, _, promoted) = await svc.PromoteAbWinnerAsync(abId);
            Assert.True(okProm);
            Assert.Equal("Completed", promoted!.Status);

            var rule = await db.RoutingRules.FirstAsync(r => r.EventType == "WARRANTY_ACT");
            Assert.Equal(promoted.WinnerVariant == "B" ? "ZNS_DELIVERED_QR" : "ZNS_WARRANTY_ACT", rule.FallbackTemplateCode);
        }
    }

    [Fact]
    public async Task ProviderCircuitBreaker_OpenTripsAutoFallback_And_ResetRecovers()
    {
        var (_, svc, _, conn) = await NewEnvAsync();
        using (conn)
        {
            var (okTrip, _, tripped) = await svc.TripProviderCircuitAsync("ZaloOA", "Bảo trì cổng OA");
            Assert.True(okTrip);
            Assert.Equal("Open", tripped!.CircuitState);

            // Smart Routing for COD_CONFIRM normally starts with Zalo -> Open circuit must fail fast with 503 and fallback to SMS
            var smart = await svc.SendSmartAsync(new SmartSendRequest(
                EventType: "COD_CONFIRM",
                TemplateCode: "ZNS_COD_CONFIRM",
                PreferredChannel: Channel.Zalo,
                To: "0903112233",
                Targets: new() { ["zalo"] = "0903112233", ["sms"] = "0903112233", ["email"] = "test@dongdo.vn" },
                Subject: "COD",
                Body: "Đơn COD 1.000.000đ",
                Data: new() { ["name"] = "An", ["orderCode"] = "DH-01", ["codAmount"] = "1.000.000" },
                SimulatePrimaryFail: false));

            Assert.True(smart.Ok);
            Assert.True(smart.FallbackUsed);
            Assert.Equal("SMS", smart.FinalChannel);
            Assert.Equal("503", smart.Attempts[0].Code);

            var (okReset, _, reset) = await svc.ResetProviderCircuitAsync("ZaloOA");
            Assert.True(okReset);
            Assert.Equal("Closed", reset!.CircuitState);
        }
    }

    [Fact]
    public async Task WebhookHmacVerify_Replay_And_CostPerDeliveredBi_Work()
    {
        var (_, svc, ctrl, conn) = await NewEnvAsync();
        using (conn)
        {
            const string secret = "whsec_unit_test_2026";
            const string payload = "{\"event\":\"order.paid\",\"amount\":990000}";

            var bad = await svc.VerifyWebhookSignatureAsync(payload, secret, "deadbeef0000", "order.paid", "https://oms.minishop.vn/hook");
            Assert.False(bad.verified);

            var good = await svc.VerifyWebhookSignatureAsync(payload, secret, bad.expectedHex, "order.paid", "https://oms.minishop.vn/hook");
            Assert.True(good.verified);

            var logs = await svc.WebhookLogsAsync(null);
            var failedHook = logs.First(w => w.HttpStatus == 504);
            var (okReplay, _, replayed) = await svc.ReplayWebhookAsync(failedHook.Id);
            Assert.True(okReplay);
            Assert.Equal(200, replayed!.HttpStatus);
            Assert.NotNull(replayed.ReplayedAt);

            var biRes = Assert.IsType<OkObjectResult>(await ctrl.NotifyBi());
            var json = JsonDocument.Parse(JsonSerializer.Serialize(biRes.Value)).RootElement;
            Assert.True(json.GetProperty("OverallCostPerDeliveredVnd").GetDecimal() > 0m);
            Assert.True(json.GetProperty("CampaignSummary").GetProperty("TotalCampaigns").GetInt32() >= 3);
            Assert.True(json.GetProperty("ProviderSlaRows").GetArrayLength() >= 5);
        }
    }

    private sealed class TestCache : ICache
    {
        public bool Enabled => false;
        public Task<T?> GetAsync<T>(string key) => Task.FromResult<T?>(default);
        public Task SetAsync<T>(string key, T value, TimeSpan ttl) => Task.CompletedTask;
        public Task RemoveByPrefixAsync(string prefix) => Task.CompletedTask;
    }
}
