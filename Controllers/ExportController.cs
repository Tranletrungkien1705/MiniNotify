using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MiniNotify.Models;
using MiniNotify.Services;

namespace MiniNotify.Controllers;

[Authorize]
[ApiController]
[Route("api/v1/export")]
public class ExportController(INotifyExportService exportSvc) : ControllerBase
{
    private const string XlsxMime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private const string PdfMime = "application/pdf";

    [HttpGet("notifications.xlsx")]
    public async Task<IActionResult> NotificationsXlsx([FromQuery] NotiStatus? status, [FromQuery] Channel? channel, CancellationToken ct)
    {
        var bytes = await exportSvc.ExportNotificationsXlsxAsync(status, channel, ct);
        return File(bytes, XlsxMime, $"thong-bao-da-kenh-{DateTime.Now:yyyyMMdd-HHmm}.xlsx");
    }

    [HttpGet("notifications.pdf")]
    public async Task<IActionResult> NotificationsPdf([FromQuery] NotiStatus? status, [FromQuery] Channel? channel, CancellationToken ct)
    {
        var bytes = await exportSvc.ExportNotificationsPdfAsync(status, channel, ct);
        return File(bytes, PdfMime, $"bao-cao-thong-bao-{DateTime.Now:yyyyMMdd-HHmm}.pdf");
    }

    [HttpGet("bi.xlsx")]
    public async Task<IActionResult> BiXlsx(CancellationToken ct)
    {
        var bytes = await exportSvc.ExportBiXlsxAsync(ct);
        return File(bytes, XlsxMime, $"MiniNotify-BI-{DateTime.Now:yyyyMMdd}.xlsx");
    }

    [HttpGet("bi.pdf")]
    public async Task<IActionResult> BiPdf(CancellationToken ct)
    {
        var bytes = await exportSvc.ExportBiPdfAsync(ct);
        return File(bytes, PdfMime, $"MiniNotify-BI-{DateTime.Now:yyyyMMdd}.pdf");
    }

    [HttpPost("table.xlsx")]
    public IActionResult TableXlsx([FromBody] TableExportRequest req)
    {
        var bytes = exportSvc.ExportTableXlsx(req);
        var fname = EnsureExt(req.FileName, "du-lieu-thong-bao", ".xlsx");
        return File(bytes, XlsxMime, fname);
    }

    [HttpPost("table.pdf")]
    public IActionResult TablePdf([FromBody] TableExportRequest req)
    {
        var bytes = exportSvc.ExportTablePdf(req);
        var fname = EnsureExt(req.FileName, "bao-cao-thong-bao", ".pdf");
        return File(bytes, PdfMime, fname);
    }

    private static string EnsureExt(string? raw, string fallback, string ext)
    {
        var baseName = string.IsNullOrWhiteSpace(raw) ? fallback : Path.GetFileNameWithoutExtension(raw.Trim());
        return string.IsNullOrWhiteSpace(baseName) ? fallback + ext : baseName + ext;
    }
}
