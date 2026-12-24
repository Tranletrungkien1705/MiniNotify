using System.Globalization;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using MiniNotify.Data;
using MiniNotify.Models;

namespace MiniNotify.Services;

public sealed record ExportColumnDto(string Header, string Key, int Width = 20, string? Align = null);

public sealed record TableExportRequest(
    string? Title,
    string? Subtitle,
    string? SheetName,
    string? FileName,
    List<ExportColumnDto>? Columns,
    List<Dictionary<string, object?>>? Rows,
    string? Orientation = null);

public interface INotifyExportService
{
    Task<byte[]> ExportNotificationsXlsxAsync(NotiStatus? status = null, Channel? channel = null, CancellationToken ct = default);
    Task<byte[]> ExportNotificationsPdfAsync(NotiStatus? status = null, Channel? channel = null, CancellationToken ct = default);
    Task<byte[]> ExportBiXlsxAsync(CancellationToken ct = default);
    Task<byte[]> ExportBiPdfAsync(CancellationToken ct = default);
    byte[] ExportTableXlsx(TableExportRequest req);
    byte[] ExportTablePdf(TableExportRequest req);
}

public sealed class NotifyExportService(AppDbContext db, ITenantContext? tenant = null) : INotifyExportService
{
    private static readonly XLColor TealBg = XLColor.FromHtml("#0F766E");
    private static readonly XLColor ZebraBg = XLColor.FromHtml("#F8FAFC");
    private static readonly XLColor BorderClr = XLColor.FromHtml("#CBD5E1");

    public async Task<byte[]> ExportNotificationsXlsxAsync(NotiStatus? status = null, Channel? channel = null, CancellationToken ct = default)
    {
        var q = db.Notifications.AsNoTracking().AsQueryable();
        if (status.HasValue) q = q.Where(n => n.Status == status.Value);
        if (channel.HasValue) q = q.Where(n => n.Channel == channel.Value);

        var logs = await q.OrderByDescending(n => n.Id).Take(5000).ToListAsync(ct);
        var templates = await db.Templates.AsNoTracking().OrderBy(t => t.Code).ToListAsync(ct);

        using var wb = new XLWorkbook();

        var wsLogs = wb.Worksheets.Add("Nhật ký Thông báo");
        var logHeaders = new (string Title, double Width)[]
        {
            ("ID", 9),
            ("Kênh", 12),
            ("Người nhận", 28),
            ("Mẫu sử dụng", 22),
            ("Tiêu đề", 30),
            ("Nội dung", 45),
            ("Nhà cung cấp", 16),
            ("Mã kết quả", 14),
            ("Trạng thái", 15),
            ("Retry", 9),
            ("Cước (VNĐ)", 14),
            ("Gửi lúc", 19),
            ("Nhận lúc", 19),
            ("Tạo lúc", 19),
            ("Lỗi gần nhất", 28)
        };
        WriteHeaderRow(wsLogs, logHeaders);

        for (var i = 0; i < logs.Count; i++)
        {
            var r = i + 2;
            var n = logs[i];
            wsLogs.Cell(r, 1).Value = n.Id;
            wsLogs.Cell(r, 2).Value = Ui.Chan(n.Channel).text;
            wsLogs.Cell(r, 3).Value = n.ToAddress;
            wsLogs.Cell(r, 4).Value = n.TemplateName ?? "Trực tiếp";
            wsLogs.Cell(r, 5).Value = n.Subject;
            wsLogs.Cell(r, 6).Value = Truncate(n.Body, 500);
            wsLogs.Cell(r, 7).Value = n.Provider ?? "";
            wsLogs.Cell(r, 8).Value = n.ResultCode ?? "";
            wsLogs.Cell(r, 9).Value = Ui.Stat(n).text;
            wsLogs.Cell(r, 10).Value = n.RetryCount;
            wsLogs.Cell(r, 11).Value = n.UnitCostVnd;
            wsLogs.Cell(r, 11).Style.NumberFormat.Format = "#,##0";
            wsLogs.Cell(r, 12).Value = FmtDt(n.SentAt);
            wsLogs.Cell(r, 13).Value = FmtDt(n.DeliveredAt);
            wsLogs.Cell(r, 14).Value = FmtDt(n.CreatedAt);
            wsLogs.Cell(r, 15).Value = n.Error ?? "";
            StyleDataRow(wsLogs, r, logHeaders.Length, i % 2 == 1);
        }

        var wsTpl = wb.Worksheets.Add("Mẫu Thông báo");
        var tplHeaders = new (string Title, double Width)[]
        {
            ("ID", 9),
            ("Mã mẫu", 20),
            ("Tên mẫu", 30),
            ("Kênh", 12),
            ("Phân loại", 14),
            ("Phiên bản", 10),
            ("Tiêu đề", 32),
            ("Nội dung mẫu", 50),
            ("Trạng thái", 15),
            ("Ngày tạo", 19)
        };
        WriteHeaderRow(wsTpl, tplHeaders);

        for (var i = 0; i < templates.Count; i++)
        {
            var r = i + 2;
            var t = templates[i];
            wsTpl.Cell(r, 1).Value = t.Id;
            wsTpl.Cell(r, 2).Value = t.Code;
            wsTpl.Cell(r, 3).Value = t.Name;
            wsTpl.Cell(r, 4).Value = Ui.Chan(t.Channel).text;
            wsTpl.Cell(r, 5).Value = t.Category;
            wsTpl.Cell(r, 6).Value = $"v{t.Version}";
            wsTpl.Cell(r, 7).Value = t.Subject;
            wsTpl.Cell(r, 8).Value = Truncate(t.Body, 500);
            wsTpl.Cell(r, 9).Value = t.Active ? "Hoạt động" : "Tạm tắt";
            wsTpl.Cell(r, 10).Value = FmtDt(t.CreatedAt);
            StyleDataRow(wsTpl, r, tplHeaders.Length, i % 2 == 1);
        }

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public async Task<byte[]> ExportNotificationsPdfAsync(NotiStatus? status = null, Channel? channel = null, CancellationToken ct = default)
    {
        var orgName = await ResolveOrgNameAsync(ct);
        var q = db.Notifications.AsNoTracking().AsQueryable();
        if (status.HasValue) q = q.Where(n => n.Status == status.Value);
        if (channel.HasValue) q = q.Where(n => n.Channel == channel.Value);

        var logs = await q.OrderByDescending(n => n.Id).Take(300).ToListAsync(ct);
        var templatesCount = await db.Templates.AsNoTracking().CountAsync(ct);

        var total = logs.Count;
        var sent = logs.Count(n => n.Status == NotiStatus.Sent);
        var delivered = logs.Count(n => n.Status == NotiStatus.Delivered);
        var failed = logs.Count(n => n.Status == NotiStatus.Failed);
        var totalCost = logs.Sum(n => n.UnitCostVnd);

        var byChannel = logs.GroupBy(n => n.Channel)
            .Select(g => $"{Ui.Chan(g.Key).text}: {g.Count()} (Nhận {g.Count(x => x.Status == NotiStatus.Delivered)}, Lỗi {g.Count(x => x.Status == NotiStatus.Failed)})")
            .ToList();

        var filterNotes = new List<string>();
        if (channel.HasValue) filterNotes.Add($"Kênh: {Ui.Chan(channel.Value).text}");
        if (status.HasValue) filterNotes.Add($"Trạng thái: {Ui.Stat(status.Value).text}");
        var subtitle = $"Đơn vị: {orgName} · " + (filterNotes.Count > 0 ? string.Join(" · ", filterNotes) : "Tất cả kênh (Zalo / SMS / Email / Push / Webhook)");

        using var pdf = new LowMemPdfWriter(
            "MININOTIFY HUB · BÁO CÁO ĐỐI SOÁT GỬI THÔNG BÁO ĐA KÊNH",
            "NHẬT KÝ VẬN HÀNH & GIAO NHẬN THÔNG BÁO",
            subtitle,
            $"Xuất lúc: {DateTime.Now:dd/MM/yyyy HH:mm}",
            $"MiniNotify Hub · {orgName}",
            landscape: true);

        pdf.AddKpiRow(
        [
            ("Tổng thông báo", total.ToString("N0", CultureInfo.InvariantCulture)),
            ("Đã gửi (Sent)", sent.ToString("N0", CultureInfo.InvariantCulture)),
            ("Đã nhận (Delivered)", delivered.ToString("N0", CultureInfo.InvariantCulture)),
            ("Thất bại (Failed)", failed.ToString("N0", CultureInfo.InvariantCulture)),
            ("Tổng cước (VNĐ)", $"{totalCost:N0}đ · {templatesCount} mẫu")
        ]);

        if (byChannel.Count > 0)
            pdf.AddNoteBox("Phân bổ sản lượng theo kênh gửi", string.Join("   |   ", byChannel));

        pdf.AddSectionHeading($"DANH SÁCH THÔNG BÁO ({logs.Count} BẢN GHI GẦN NHẤT)");
        pdf.AddTable(
            ["ID", "Kênh", "Người nhận", "Tiêu đề / Mẫu", "Nội dung", "Nhà CC", "Trạng thái", "Thời gian"],
            [0.5, 0.8, 1.5, 1.6, 2.2, 0.9, 0.9, 1.1],
            logs.Select(n =>
            {
                var subjOrTpl = !string.IsNullOrWhiteSpace(n.Subject) ? n.Subject : (n.TemplateName ?? "Gửi trực tiếp");
                return (IReadOnlyList<string>)new[]
                {
                    $"#{n.Id}",
                    Ui.Chan(n.Channel).text,
                    n.ToAddress,
                    Truncate(subjOrTpl, 55),
                    Truncate(n.Body, 85),
                    n.Provider ?? "—",
                    Ui.Stat(n).text,
                    FmtDt(n.SentAt ?? n.CreatedAt)
                };
            }).ToList(),
            "Không có dữ liệu thông báo phù hợp bộ lọc.");

        return pdf.Finish();
    }

    public async Task<byte[]> ExportBiXlsxAsync(CancellationToken ct = default)
    {
        var bi = await new NotifyService(db, tenant).NotifyBiAsync();
        using var wb = new XLWorkbook();

        var ws1 = wb.Worksheets.Add("ThongKe_Kenh_ChiPhi");
        WriteHeaderRow(ws1,
        [
            ("Kênh gửi", 16), ("Tổng tin", 12), ("Đã gửi", 12), ("Đã nhận", 12),
            ("Thất bại", 12), ("DLQ tồn", 12), ("Tỷ lệ tiếp nhận (%)", 18), ("Tỷ lệ giao nhận (%)", 18),
            ("Tổng Segment", 14), ("Tổng cước (VNĐ)", 18), ("TB/tin (VNĐ)", 16), ("Cước / Tin đạt (VNĐ)", 18)
        ]);
        for (int i = 0; i < bi.ByChannel.Count; i++)
        {
            var r = i + 2;
            var c = bi.ByChannel[i];
            ws1.Cell(r, 1).Value = c.Channel;
            ws1.Cell(r, 2).Value = c.Total;
            ws1.Cell(r, 3).Value = c.Sent;
            ws1.Cell(r, 4).Value = c.Delivered;
            ws1.Cell(r, 5).Value = c.Failed;
            ws1.Cell(r, 6).Value = c.Dlq;
            ws1.Cell(r, 7).Value = c.DeliveryRatePct;
            ws1.Cell(r, 8).Value = c.ConfirmedRatePct;
            ws1.Cell(r, 9).Value = c.TotalSegments;
            ws1.Cell(r, 10).Value = c.TotalCostVnd;
            ws1.Cell(r, 10).Style.NumberFormat.Format = "#,##0";
            ws1.Cell(r, 11).Value = c.AvgCostVnd;
            ws1.Cell(r, 11).Style.NumberFormat.Format = "#,##0";
            ws1.Cell(r, 12).Value = c.CostPerDeliveredVnd;
            ws1.Cell(r, 12).Style.NumberFormat.Format = "#,##0";
            StyleDataRow(ws1, r, 12, i % 2 == 1);
        }

        var ws2 = wb.Worksheets.Add("PhanTich_Loi_Mau");
        WriteHeaderRow(ws2,
        [
            ("Mã mẫu", 22), ("Tên mẫu", 30), ("Kênh", 12), ("Sản lượng", 12),
            ("Thành công", 12), ("Thất bại", 12), ("Tỷ lệ đạt (%)", 14), ("Chi phí (VNĐ)", 16)
        ]);
        for (int i = 0; i < bi.TopTemplates.Count; i++)
        {
            var r = i + 2;
            var t = bi.TopTemplates[i];
            ws2.Cell(r, 1).Value = t.Code;
            ws2.Cell(r, 2).Value = t.Name;
            ws2.Cell(r, 3).Value = t.Channel;
            ws2.Cell(r, 4).Value = t.Volume;
            ws2.Cell(r, 5).Value = t.Delivered;
            ws2.Cell(r, 6).Value = t.Failed;
            ws2.Cell(r, 7).Value = t.DeliveryRatePct;
            ws2.Cell(r, 8).Value = t.TotalCostVnd;
            ws2.Cell(r, 8).Style.NumberFormat.Format = "#,##0";
            StyleDataRow(ws2, r, 8, i % 2 == 1);
        }

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public async Task<byte[]> ExportBiPdfAsync(CancellationToken ct = default)
    {
        var orgName = await ResolveOrgNameAsync(ct);
        var bi = await new NotifyService(db, tenant).NotifyBiAsync();

        using var pdf = new LowMemPdfWriter(
            "MININOTIFY BI · PHÂN TÍCH TỶ LỆ GIAO NHẬN & CHI PHÍ VIỄN THÔNG",
            "BÁO CÁO HIỆU SUẤT ĐA KÊNH, AUTO-FALLBACK & CHI PHÍ ZNS / SMS / EMAIL",
            $"Đơn vị: {orgName} · Tổng tin: {bi.Total} · Tỷ lệ tiếp nhận: {bi.AcceptanceRatePct:0.0}%",
            $"Xuất lúc: {DateTime.Now:dd/MM/yyyy HH:mm}",
            $"MiniNotify BI · {orgName}",
            landscape: true);

        pdf.AddKpiRow(
        [
            ("Tỷ lệ tiếp nhận", $"{bi.AcceptanceRatePct:0.0}%"),
            ("Đã xác nhận (Delivered)", $"{bi.ConfirmedDeliveryRatePct:0.0}% ({bi.Delivered})"),
            ("Fallback Rescue", $"{bi.FallbackRescueRatePct:0.0}% ({bi.FallbackDeliveredCount}/{bi.FallbackCount})"),
            ("Tổng cước viễn thông", $"{bi.TotalCostVnd:N0}đ (TB {bi.AvgCostVnd:N0}đ)"),
            ("Tiết kiệm ZNS vs SMS", $"{bi.ZnsSavingsVnd:N0}đ")
        ]);

        pdf.AddNoteBox(
            "So sánh cơ cấu chi phí SMS/ZNS vs Email/Khác",
            $"Kênh SMS & Zalo ZNS: {bi.SmsZnsCount} tin — Chi phí: {bi.SmsZnsCostVnd:N0}đ | Kênh Email/Push/Webhook: {bi.EmailOtherCount} tin — Chi phí: {bi.EmailOtherCostVnd:N0}đ | DLQ tồn chưa xử lý: {bi.DlqActiveCount} bản ghi.");

        pdf.AddSectionHeading("1. HIỆU SUẤT & CHI PHÍ TRÊN MỖI TIN GIAO THÀNH CÔNG (COST-PER-DELIVERY)");
        pdf.AddTable(
            ["Kênh", "Tổng tin", "Sent", "Delivered", "Failed", "DLQ", "Đạt (%)", "Tổng cước", "TB/tin", "Cước/Tin đạt"],
            [1.0, 0.7, 0.6, 0.8, 0.7, 0.5, 0.7, 1.1, 0.9, 1.0],
            bi.ByChannel.Select(c => (IReadOnlyList<string>)new[]
            {
                c.Channel, c.Total.ToString(), c.Sent.ToString(), c.Delivered.ToString(), c.Failed.ToString(),
                c.Dlq.ToString(), $"{c.DeliveryRatePct:0.0}%",
                $"{c.TotalCostVnd:N0}đ", $"{c.AvgCostVnd:N0}đ", $"{c.CostPerDeliveredVnd:N0}đ"
            }).ToList());

        if (bi.ProviderSlaRows is { Count: > 0 })
        {
            pdf.AddSectionHeading("2. SỨC KHỎE NHÀ CUNG CẤP (SLA & CIRCUIT BREAKER)");
            pdf.AddTable(
                ["Nhà cung cấp", "Kênh", "Trạng thái Circuit", "Latency / SLA (ms)", "Tỷ lệ đạt (%)"],
                [1.3, 1.0, 1.2, 1.4, 1.0],
                bi.ProviderSlaRows.Select(p => (IReadOnlyList<string>)new[]
                {
                    p.ProviderCode, p.Channel, p.CircuitState, $"{p.AvgLatencyMs} / {p.SlaTargetMs} ms", $"{p.SuccessRatePct:0.0}%"
                }).ToList());
        }

        if (bi.ErrorReasons.Count > 0)
        {
            pdf.AddSectionHeading("2. THỐNG KÊ NGUYÊN NHÂN LỖI & BOUNCE");
            pdf.AddTable(
                ["Kênh", "Mã lỗi", "Nguyên nhân lỗi chi tiết", "Số lượng"],
                [1.0, 0.8, 3.6, 0.8],
                bi.ErrorReasons.Select(e => (IReadOnlyList<string>)new[]
                {
                    e.Channel, e.Code, e.Reason, e.Count.ToString()
                }).ToList());
        }

        return pdf.Finish();
    }

    public byte[] ExportTableXlsx(TableExportRequest req)
    {
        var cols = ResolveColumns(req);
        var rows = req.Rows ?? [];
        using var wb = new XLWorkbook();
        var sheetName = SanitizeSheetName(string.IsNullOrWhiteSpace(req.SheetName) ? "Dữ liệu" : req.SheetName);
        var ws = wb.Worksheets.Add(sheetName);

        var headers = cols.Select(c => (c.Header, (double)Math.Clamp(c.Width, 10, 65))).ToArray();
        WriteHeaderRow(ws, headers);

        for (var i = 0; i < rows.Count; i++)
        {
            var r = i + 2;
            var rowDict = rows[i];
            for (var c = 0; c < cols.Count; c++)
            {
                var raw = GetCellValue(rowDict, cols[c].Key);
                var cell = ws.Cell(r, c + 1);
                SetCellValue(cell, raw);
            }
            StyleDataRow(ws, r, cols.Count, i % 2 == 1);
        }

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public byte[] ExportTablePdf(TableExportRequest req)
    {
        var cols = ResolveColumns(req);
        var rows = req.Rows ?? [];
        var title = string.IsNullOrWhiteSpace(req.Title) ? "BÁO CÁO DỮ LIỆU MININOTIFY" : req.Title.Trim();
        var subtitle = string.IsNullOrWhiteSpace(req.Subtitle) ? $"Tổng cộng {rows.Count} bản ghi" : req.Subtitle.Trim();
        var landscape = !string.Equals(req.Orientation, "portrait", StringComparison.OrdinalIgnoreCase);

        using var pdf = new LowMemPdfWriter(
            "MININOTIFY HUB · XUẤT DỮ LIỆU BẢNG",
            title.ToUpperInvariant(),
            subtitle,
            $"Xuất lúc: {DateTime.Now:dd/MM/yyyy HH:mm}",
            "MiniNotify Omnichannel Hub",
            landscape);

        var headers = cols.Select(c => c.Header).ToArray();
        var weights = cols.Select(c => (double)Math.Clamp(c.Width, 8, 50)).ToArray();
        var strRows = rows
            .Select(r => (IReadOnlyList<string>)cols.Select(c => Truncate(FormatVal(GetCellValue(r, c.Key)), 140)).ToArray())
            .ToList();

        pdf.AddTable(headers, weights, strRows, "Không có dữ liệu để xuất.");
        return pdf.Finish();
    }

    private async Task<string> ResolveOrgNameAsync(CancellationToken ct)
    {
        if (tenant == null) return "MiniNotify Hub";
        var org = await db.Orgs.AsNoTracking().FirstOrDefaultAsync(o => o.Id == tenant.OrgId, ct);
        return org?.Name ?? "MiniNotify Hub";
    }

    private static void WriteHeaderRow(IXLWorksheet ws, (string Title, double Width)[] headers)
    {
        ws.SheetView.FreezeRows(1);
        ws.Row(1).Height = 24;
        for (var i = 0; i < headers.Length; i++)
        {
            var colIdx = i + 1;
            ws.Column(colIdx).Width = headers[i].Width;
            var cell = ws.Cell(1, colIdx);
            cell.Value = headers[i].Title;
            cell.Style.Fill.BackgroundColor = TealBg;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Font.Bold = true;
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            cell.Style.Border.OutsideBorderColor = BorderClr;
        }
    }

    private static void StyleDataRow(IXLWorksheet ws, int row, int colCount, bool zebra)
    {
        for (var c = 1; c <= colCount; c++)
        {
            var cell = ws.Cell(row, c);
            if (zebra) cell.Style.Fill.BackgroundColor = ZebraBg;
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
            cell.Style.Border.BottomBorderColor = BorderClr;
        }
    }

    private static List<ExportColumnDto> ResolveColumns(TableExportRequest req)
    {
        if (req.Columns is { Count: > 0 }) return req.Columns;
        var first = req.Rows?.FirstOrDefault();
        if (first is null || first.Count == 0)
            return [new ExportColumnDto("Dữ liệu", "value", 25)];
        return first.Keys.Select(k => new ExportColumnDto(k, k, 22)).ToList();
    }

    private static object? GetCellValue(Dictionary<string, object?>? row, string? key)
    {
        if (row is null || key is null) return null;
        if (row.TryGetValue(key, out var val)) return val;
        foreach (var kv in row)
        {
            if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)) return kv.Value;
        }
        return null;
    }

    private static void SetCellValue(IXLCell cell, object? raw)
    {
        if (raw is null) { cell.Value = ""; return; }
        if (raw is JsonElement je)
        {
            switch (je.ValueKind)
            {
                case JsonValueKind.Number when je.TryGetDouble(out var d):
                    cell.Value = d; return;
                case JsonValueKind.True:
                    cell.Value = "Có"; return;
                case JsonValueKind.False:
                    cell.Value = "Không"; return;
                case JsonValueKind.Null:
                case JsonValueKind.Undefined:
                    cell.Value = ""; return;
                default:
                    cell.Value = Truncate(je.ToString(), 500); return;
            }
        }
        if (raw is int iv) { cell.Value = iv; return; }
        if (raw is long lv) { cell.Value = lv; return; }
        if (raw is decimal mv) { cell.Value = mv; return; }
        if (raw is double dv) { cell.Value = dv; return; }
        if (raw is bool bv) { cell.Value = bv ? "Có" : "Không"; return; }
        cell.Value = Truncate(raw.ToString() ?? "", 500);
    }

    private static string FormatVal(object? raw)
    {
        if (raw is null) return "—";
        if (raw is JsonElement je)
        {
            return je.ValueKind switch
            {
                JsonValueKind.Null or JsonValueKind.Undefined => "—",
                JsonValueKind.True => "Có",
                JsonValueKind.False => "Không",
                _ => je.ToString()
            };
        }
        if (raw is bool b) return b ? "Có" : "Không";
        return raw.ToString() ?? "—";
    }

    private static string FmtDt(DateTime? dt) => dt.HasValue ? dt.Value.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture) : "—";
    private static string Truncate(string? s, int max) => string.IsNullOrEmpty(s) ? "" : (s.Length <= max ? s : s[..max] + "…");
    private static string SanitizeSheetName(string name)
    {
        foreach (var ch in new[] { ':', '\\', '/', '?', '*', '[', ']' }) name = name.Replace(ch, '_');
        return name.Length > 31 ? name[..31] : name;
    }
}
