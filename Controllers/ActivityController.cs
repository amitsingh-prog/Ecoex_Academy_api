using ClosedXML.Excel;
using Ecoeex_Academy_Api.Data;
using Ecoeex_Academy_Api.Model;
using Ecoex_Academy_Api.Services.Access;
using Ecoex_Academy_Api.Services.Activity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecoex_Academy_Api.Controllers
{
    /// <summary>Reading the activity log. There is no endpoint that changes or removes an entry.</summary>
    [ApiController]
    [Route("api/activity")]
    [Authorize(Roles = "Admin")]
    [Permit("activity.view")]
    public class ActivityController : ControllerBase
    {
        private const int MaxExport = 50000;

        private readonly AppDbContext _context;
        private readonly ActivityLogger _log;

        public ActivityController(AppDbContext context, ActivityLogger log)
        {
            _context = context;
            _log = log;
        }

        public class Filter
        {
            /// <summary>Times in UTC.</summary>
            public DateTime? From { get; set; }
            public DateTime? To { get; set; }
            public string? Search { get; set; }
            public string? Module { get; set; }
            public string? Action { get; set; }
            public bool? Success { get; set; }
        }

        public record ExportedRequest(string? Module, string? File, int Rows);

        [HttpGet]
        public async Task<IActionResult> List([FromQuery] Filter filter, [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
        {
            pageSize = Math.Clamp(pageSize, 1, 200);
            page = Math.Max(1, page);

            var query = Matching(filter);
            var total = await query.CountAsync();
            var items = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
            foreach (var item in items)
                item.OccurredAtUtc = DateTime.SpecifyKind(item.OccurredAtUtc, DateTimeKind.Utc);

            return Ok(new { total, page, pageSize, items });
        }

        /// <summary>The values to choose from in the filters.</summary>
        [HttpGet("filters")]
        public async Task<IActionResult> Filters() => Ok(new
        {
            modules = await _context.tb_ActivityLog.Select(a => a.Module).Distinct().OrderBy(m => m).ToListAsync(),
            actions = await _context.tb_ActivityLog.Select(a => a.Action).Distinct().OrderBy(a => a).ToListAsync()
        });

        [HttpGet("export")]
        [Permit("activity.export")]
        public async Task<IActionResult> Export([FromQuery] Filter filter)
        {
            var rows = await Matching(filter).Take(MaxExport).ToListAsync();

            using var book = new XLWorkbook();
            var sheet = book.Worksheets.Add("Activity");
            string[] headers = { "Time (UTC)", "User", "Type", "Role", "Action", "Module", "Record", "Record ID", "Result", "Details", "IP address", "Old values", "New values" };
            for (var i = 0; i < headers.Length; i++) sheet.Cell(1, i + 1).Value = headers[i];
            sheet.Row(1).Style.Font.Bold = true;
            sheet.SheetView.FreezeRows(1);

            for (var r = 0; r < rows.Count; r++)
            {
                var a = rows[r];
                var row = r + 2;
                sheet.Cell(row, 1).Value = a.OccurredAtUtc;
                sheet.Cell(row, 1).Style.DateFormat.Format = "dd mmm yyyy hh:mm:ss";
                string?[] text =
                {
                    a.ActorEmail, a.ActorType, a.RoleName, a.Action, a.Module, a.RecordType, a.RecordId,
                    a.Success ? "Success" : "Failure", a.Detail, a.IpAddress, a.OldValues, a.NewValues
                };
                // Text is stored as text, never as a formula. A cell holds at most 32,767 characters.
                for (var i = 0; i < text.Length; i++)
                    sheet.Cell(row, i + 2).Value = text[i] is { Length: > 32000 } value ? value[..32000] : text[i] ?? "";
            }

            double[] widths = { 21, 30, 11, 14, 18, 13, 18, 12, 10, 50, 16, 50, 50 };
            for (var i = 0; i < widths.Length; i++) sheet.Column(i + 1).Width = widths[i];

            using var memory = new MemoryStream();
            book.SaveAs(memory);

            await _log.WriteAsync("Export", "activity", true, $"Activity log, {rows.Count} rows");
            return File(memory.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "activity-log.xlsx");
        }

        /// <summary>The web app builds some exports itself and reports them here.</summary>
        [HttpPost("exported")]
        [AnyAdmin]
        public async Task<IActionResult> Exported(ExportedRequest request)
        {
            var permission = $"{request.Module}.export";
            if (!Permissions.All.Contains(permission) || !HttpContext.Access().Can(permission))
                return PermissionFilter.Refused("You do not have permission to export this.");

            await _log.WriteAsync("Export", request.Module!, true, $"{request.File}, {request.Rows} rows");
            return Ok(new { message = "Recorded." });
        }

        private IQueryable<ActivityLog> Matching(Filter filter)
        {
            var query = _context.tb_ActivityLog.AsNoTracking();

            if (filter.From != null) query = query.Where(a => a.OccurredAtUtc >= filter.From.Value.ToUniversalTime());
            if (filter.To != null) query = query.Where(a => a.OccurredAtUtc < filter.To.Value.ToUniversalTime());
            if (!string.IsNullOrWhiteSpace(filter.Module)) query = query.Where(a => a.Module == filter.Module);
            if (!string.IsNullOrWhiteSpace(filter.Action)) query = query.Where(a => a.Action == filter.Action);
            if (filter.Success != null) query = query.Where(a => a.Success == filter.Success);
            if (!string.IsNullOrWhiteSpace(filter.Search))
            {
                var q = filter.Search.Trim();
                query = query.Where(a =>
                    a.ActorEmail!.Contains(q) || a.RecordId == q || a.RecordType!.Contains(q) || a.Detail!.Contains(q) ||
                    a.IpAddress!.Contains(q) || a.OldValues!.Contains(q) || a.NewValues!.Contains(q));
            }

            // Newest first. The entry number follows the time and needs no sort in the database.
            return query.OrderByDescending(a => a.ActivityId);
        }
    }
}
