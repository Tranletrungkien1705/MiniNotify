using System.Globalization;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using MiniNotify.Data;
using MiniNotify.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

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
    byte[] ExportTableXlsx(TableExportRequest req);
    byte[] ExportTablePdf(TableExportRequest req);
}

public sealed class NotifyExportService(AppDbContext db) : INotifyExportService
{
    private static readonly string PdfFont = OperatingSystem.IsLinux() ? "DejaVu Sans" : "Arial";
    private static readonly XLColor TealBg = XLColor.FromHtml("#0F766E");
    private static readonly XLColor ZebraBg = XLColor.FromHtml("#F8FAFC");
    private static readonly XLColor BorderClr = XLColor.FromHtml("#CBD5E1");

    static NotifyExportService()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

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
            wsLogs.Cell(r, 9).Value = Ui.Stat(n.Status).text;
            wsLogs.Cell(r, 10).Value = n.RetryCount;
            wsLogs.Cell(r, 11).Value = FmtDt(n.SentAt);
            wsLogs.Cell(r, 12).Value = FmtDt(n.DeliveredAt);
            wsLogs.Cell(r, 13).Value = FmtDt(n.CreatedAt);
            wsLogs.Cell(r, 14).Value = n.Error ?? "";
            StyleDataRow(wsLogs, r, logHeaders.Length, i % 2 == 1);
        }

        var wsTpl = wb.Worksheets.Add("Mẫu Thông báo");
        var tplHeaders = new (string Title, double Width)[]
        {
            ("ID", 9),
            ("Mã mẫu", 20),
            ("Tên mẫu", 30),
            ("Kênh", 12),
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
            wsTpl.Cell(r, 5).Value = t.Subject;
            wsTpl.Cell(r, 6).Value = Truncate(t.Body, 500);
            wsTpl.Cell(r, 7).Value = t.Active ? "Hoạt động" : "Tạm tắt";
            wsTpl.Cell(r, 8).Value = FmtDt(t.CreatedAt);
            StyleDataRow(wsTpl, r, tplHeaders.Length, i % 2 == 1);
        }

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public async Task<byte[]> ExportNotificationsPdfAsync(NotiStatus? status = null, Channel? channel = null, CancellationToken ct = default)
    {
        var q = db.Notifications.AsNoTracking().AsQueryable();
        if (status.HasValue) q = q.Where(n => n.Status == status.Value);
        if (channel.HasValue) q = q.Where(n => n.Channel == channel.Value);

        var logs = await q.OrderByDescending(n => n.Id).Take(500).ToListAsync(ct);
        var templatesCount = await db.Templates.AsNoTracking().CountAsync(ct);

        var total = logs.Count;
        var sent = logs.Count(n => n.Status == NotiStatus.Sent);
        var delivered = logs.Count(n => n.Status == NotiStatus.Delivered);
        var failed = logs.Count(n => n.Status == NotiStatus.Failed);
        var byChannel = logs.GroupBy(n => n.Channel)
            .Select(g => new { Channel = Ui.Chan(g.Key).text, Count = g.Count(), Delivered = g.Count(x => x.Status == NotiStatus.Delivered), Failed = g.Count(x => x.Status == NotiStatus.Failed) })
            .OrderByDescending(x => x.Count)
            .ToList();

        var filterNotes = new List<string>();
        if (channel.HasValue) filterNotes.Add($"Kênh: {Ui.Chan(channel.Value).text}");
        if (status.HasValue) filterNotes.Add($"Trạng thái: {Ui.Stat(status.Value).text}");
        var subtitle = filterNotes.Count > 0 ? string.Join(" · ", filterNotes) : "Tất cả kênh (Zalo / SMS / Email / Push / Webhook) & trạng thái";

        var doc = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(22);
                page.DefaultTextStyle(x => x.FontFamily(PdfFont).FontSize(8.5f).FontColor(Color.FromHex("#0F172A")));

                page.Header().Element(c => BuildPdfHeader(c, "BÁO CÁO ĐỐI SOÁT GỬI THÔNG BÁO ĐA KÊNH", $"MiniNotify Hub · {subtitle}"));

                page.Content().PaddingTop(10).Column(col =>
                {
                    col.Spacing(10);

                    col.Item().Row(row =>
                    {
                        row.Spacing(8);
                        KpiBox(row.RelativeItem(), "Tổng thông báo", total.ToString("N0", CultureInfo.InvariantCulture), "#0F766E");
                        KpiBox(row.RelativeItem(), "Đã gửi (Sent)", sent.ToString("N0", CultureInfo.InvariantCulture), "#0284C7");
                        KpiBox(row.RelativeItem(), "Đã nhận (Delivered)", delivered.ToString("N0", CultureInfo.InvariantCulture), "#059669");
                        KpiBox(row.RelativeItem(), "Thất bại (Failed)", failed.ToString("N0", CultureInfo.InvariantCulture), "#DC2626");
                        KpiBox(row.RelativeItem(), "Mẫu đang quản lý", templatesCount.ToString("N0", CultureInfo.InvariantCulture), "#475569");
                    });

                    if (byChannel.Count > 0)
                    {
                        col.Item().Background(Color.FromHex("#F8FAFC")).Border(0.5f).BorderColor(Color.FromHex("#CBD5E1")).Padding(8).Row(r =>
                        {
                            r.RelativeItem().Text(t =>
                            {
                                t.Span("Phân bổ kênh: ").Bold().FontColor(Color.FromHex("#0F766E"));
                                t.Span(string.Join("   |   ", byChannel.Select(x => $"{x.Channel}: {x.Count} (Nhận {x.Delivered}, Lỗi {x.Failed})")));
                            });
                        });
                    }

                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.ConstantColumn(34);
                            cols.ConstantColumn(58);
                            cols.RelativeColumn(1.4f);
                            cols.RelativeColumn(1.6f);
                            cols.RelativeColumn(2.1f);
                            cols.ConstantColumn(70);
                            cols.ConstantColumn(68);
                            cols.ConstantColumn(86);
                        });

                        table.Header(h =>
                        {
                            foreach (var hdr in new[] { "ID", "Kênh", "Người nhận", "Tiêu đề / Mẫu", "Nội dung", "Nhà CC", "Trạng thái", "Thời gian" })
                            {
                                h.Cell().Background(Color.FromHex("#0F766E")).Padding(5)
                                    .Text(hdr).FontColor(Colors.White).Bold().FontSize(8);
                            }
                        });

                        if (logs.Count == 0)
                        {
                            table.Cell().ColumnSpan(8).Padding(12).AlignCenter().Text("Không có dữ liệu thông báo phù hợp bộ lọc.").Italic().FontColor(Color.FromHex("#64748B"));
                        }

                        for (var i = 0; i < logs.Count; i++)
                        {
                            var n = logs[i];
                            var bg = i % 2 == 1 ? Color.FromHex("#F8FAFC") : Colors.White;
                            var subjOrTpl = !string.IsNullOrWhiteSpace(n.Subject) ? n.Subject : (n.TemplateName ?? "Gửi trực tiếp");
                            var cells = new[]
                            {
                                $"#{n.Id}",
                                Ui.Chan(n.Channel).text,
                                n.ToAddress,
                                Truncate(subjOrTpl, 60),
                                Truncate(n.Body, 95),
                                n.Provider ?? "—",
                                Ui.Stat(n.Status).text,
                                FmtDt(n.SentAt ?? n.CreatedAt)
                            };
                            foreach (var val in cells)
                            {
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Color.FromHex("#E2E8F0")).Padding(4).Text(val).FontSize(8);
                            }
                        }
                    });
                });

                page.Footer().Element(BuildPdfFooter);
            });
        });

        return doc.GeneratePdf();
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

        var doc = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(landscape ? PageSizes.A4.Landscape() : PageSizes.A4);
                page.Margin(22);
                page.DefaultTextStyle(x => x.FontFamily(PdfFont).FontSize(8.5f).FontColor(Color.FromHex("#0F172A")));

                page.Header().Element(c => BuildPdfHeader(c, title, subtitle));

                page.Content().PaddingTop(10).Table(table =>
                {
                    table.ColumnsDefinition(def =>
                    {
                        foreach (var col in cols)
                        {
                            def.RelativeColumn(Math.Clamp(col.Width, 8, 50));
                        }
                    });

                    table.Header(h =>
                    {
                        foreach (var col in cols)
                        {
                            var cell = h.Cell().Background(Color.FromHex("#0F766E")).Padding(5);
                            var txt = cell.Text(col.Header).FontColor(Colors.White).Bold().FontSize(8);
                            if (string.Equals(col.Align, "right", StringComparison.OrdinalIgnoreCase)) txt.AlignRight();
                        }
                    });

                    if (rows.Count == 0)
                    {
                        table.Cell().ColumnSpan((uint)Math.Max(1, cols.Count)).Padding(14).AlignCenter()
                            .Text("Không có dữ liệu để xuất.").Italic().FontColor(Color.FromHex("#64748B"));
                    }

                    for (var i = 0; i < rows.Count; i++)
                    {
                        var bg = i % 2 == 1 ? Color.FromHex("#F8FAFC") : Colors.White;
                        for (var c = 0; c < cols.Count; c++)
                        {
                            var val = FormatVal(GetCellValue(rows[i], cols[c].Key));
                            var cell = table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Color.FromHex("#E2E8F0")).Padding(4);
                            var txt = cell.Text(Truncate(val, 140)).FontSize(8);
                            if (string.Equals(cols[c].Align, "right", StringComparison.OrdinalIgnoreCase)) txt.AlignRight();
                        }
                    }
                });

                page.Footer().Element(BuildPdfFooter);
            });
        });

        return doc.GeneratePdf();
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

    private static void BuildPdfHeader(IContainer container, string title, string subtitle)
    {
        container.Column(col =>
        {
            col.Item().Background(Color.FromHex("#0F766E")).Padding(10).Row(r =>
            {
                r.RelativeItem().Column(left =>
                {
                    left.Item().Text(title).FontColor(Colors.White).Bold().FontSize(13);
                    left.Item().PaddingTop(2).Text(subtitle).FontColor(Color.FromHex("#CCFBF1")).FontSize(8.5f);
                });
                r.ConstantItem(150).AlignRight().AlignMiddle().Column(right =>
                {
                    right.Item().AlignRight().Text("MiniNotify Hub").FontColor(Colors.White).Bold().FontSize(9);
                    right.Item().AlignRight().Text($"Xuất lúc: {DateTime.Now:dd/MM/yyyy HH:mm}").FontColor(Color.FromHex("#CCFBF1")).FontSize(7.5f);
                });
            });
        });
    }

    private static void BuildPdfFooter(IContainer container)
    {
        container.PaddingTop(6).BorderTop(0.5f).BorderColor(Color.FromHex("#CBD5E1")).Row(row =>
        {
            row.RelativeItem().Text($"MiniNotify · Xuất báo cáo tự động ({DateTime.Now:dd/MM/yyyy HH:mm:ss})").FontSize(7.5f).FontColor(Color.FromHex("#64748B"));
            row.ConstantItem(90).AlignRight().Text(t =>
            {
                t.DefaultTextStyle(s => s.FontSize(7.5f).FontColor(Color.FromHex("#64748B")));
                t.Span("Trang ");
                t.CurrentPageNumber();
                t.Span(" / ");
                t.TotalPages();
            });
        });
    }

    private static void KpiBox(IContainer container, string label, string value, string accentHex)
    {
        container.Border(0.75f).BorderColor(Color.FromHex("#CBD5E1")).Background(Color.FromHex("#FFFFFF")).Padding(7).Column(c =>
        {
            c.Item().Text(label).FontSize(7.5f).FontColor(Color.FromHex("#64748B"));
            c.Item().PaddingTop(2).Text(value).FontSize(13).Bold().FontColor(Color.FromHex(accentHex));
        });
    }

    private static List<ExportColumnDto> ResolveColumns(TableExportRequest req)
    {
        if (req.Columns is { Count: > 0 }) return req.Columns;
        var first = req.Rows?.FirstOrDefault();
        if (first is null || first.Count == 0)
            return [new ExportColumnDto("Dữ liệu", "value", 25)];
        return first.Keys.Select(k => new ExportColumnDto(k, k, 22)).ToList();
    }

    private static object? GetCellValue(Dictionary<string, object?> row, string key)
    {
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
        if (raw is System.Text.Json.JsonElement je)
        {
            switch (je.ValueKind)
            {
                case System.Text.Json.JsonValueKind.Number when je.TryGetDouble(out var d):
                    cell.Value = d; return;
                case System.Text.Json.JsonValueKind.True:
                    cell.Value = "Có"; return;
                case System.Text.Json.JsonValueKind.False:
                    cell.Value = "Không"; return;
                case System.Text.Json.JsonValueKind.Null:
                case System.Text.Json.JsonValueKind.Undefined:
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
        if (raw is System.Text.Json.JsonElement je)
        {
            return je.ValueKind switch
            {
                System.Text.Json.JsonValueKind.Null or System.Text.Json.JsonValueKind.Undefined => "—",
                System.Text.Json.JsonValueKind.True => "Có",
                System.Text.Json.JsonValueKind.False => "Không",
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
