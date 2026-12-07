using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MiniNotify.Data;
using MiniNotify.Models;
using MiniNotify.Services;
using Xunit;

namespace MiniNotify.Tests;

public class ExportServiceTests
{
    private static (AppDbContext db, INotifyExportService svc, SqliteConnection conn) NewExportSvc()
    {
        var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        var opt = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        var db = new AppDbContext(opt, new TenantContext { OrgId = TenantContext.DefaultOrgId });
        db.Database.EnsureCreated();
        return (db, new NotifyExportService(db), conn);
    }

    [Fact]
    public async Task ExportNotificationsXlsx_ProducesValidWorkbook_WithFrozenTealHeader()
    {
        var (db, svc, conn) = NewExportSvc();
        using (conn)
        {
            await Seeder.SeedAsync(db);
            var bytes = await svc.ExportNotificationsXlsxAsync();

            Assert.True(bytes.Length > 100);
            Assert.Equal((byte)'P', bytes[0]);
            Assert.Equal((byte)'K', bytes[1]);
            Assert.Equal(0x03, bytes[2]);
            Assert.Equal(0x04, bytes[3]);

            using var ms = new MemoryStream(bytes);
            using var wb = new XLWorkbook(ms);
            Assert.Equal(2, wb.Worksheets.Count);
            var ws1 = wb.Worksheet(1);
            Assert.Equal("Nhật ký Thông báo", ws1.Name);
            Assert.Equal(1, ws1.SheetView.SplitRow);
            Assert.True(ws1.Cell(1, 1).Style.Font.Bold);
            Assert.True(ws1.RowsUsed().Count() > 1);
        }
    }

    [Fact]
    public async Task ExportNotificationsPdf_ProducesValidPdfHeader()
    {
        var (db, svc, conn) = NewExportSvc();
        using (conn)
        {
            await Seeder.SeedAsync(db);
            var bytes = await svc.ExportNotificationsPdfAsync();

            Assert.True(bytes.Length > 500);
            var sig = System.Text.Encoding.ASCII.GetString(bytes, 0, 5);
            Assert.Equal("%PDF-", sig);
        }
    }

    [Fact]
    public void ExportTable_UniversalEndpoints_ProduceValidXlsxAndPdf()
    {
        var (_, svc, conn) = NewExportSvc();
        using (conn)
        {
            var req = new TableExportRequest(
                "Bảng kiểm thử thông báo",
                "Dữ liệu mẫu",
                "TestSheet",
                "test.xlsx",
                [new ExportColumnDto("Kênh", "ch", 15), new ExportColumnDto("Số lượng", "cnt", 12, "right")],
                [new() { ["ch"] = "Zalo", ["cnt"] = 42 }, new() { ["ch"] = "Email", ["cnt"] = 18 }]
            );

            var xlsx = svc.ExportTableXlsx(req);
            Assert.Equal(new byte[] { (byte)'P', (byte)'K', 0x03, 0x04 }, xlsx[..4]);
            using var ms = new MemoryStream(xlsx);
            using var wb = new XLWorkbook(ms);
            Assert.Equal("Zalo", wb.Worksheet(1).Cell(2, 1).GetString());

            var pdf = svc.ExportTablePdf(req);
            Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(pdf, 0, 5));
        }
    }
}
