using ClosedXML.Excel;
using Ecoeex_Academy_Api.Data;
using Ecoex_Academy_Api.Services.Access;
using Ecoex_Academy_Api.Services.Activity;
using Ecoex_Academy_Api.Services.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecoex_Academy_Api.Controllers.Admin
{
    /// <summary>
    /// The webinar mail report: one row for each address, with everything saved about the webinar and the address.
    /// Who sent it and from which IP address come from the activity log, so only those who may see that log get them.
    /// </summary>
    [ApiController]
    [Route("api/admin/webinars/report")]
    [Authorize(Roles = "Admin")]
    public class AdminWebinarReportController : ControllerBase
    {
        private static readonly TimeSpan India = new(5, 30, 0);

        private readonly AppDbContext _context;
        private readonly ActivityLogger _log;

        public AdminWebinarReportController(AppDbContext context, ActivityLogger log)
        {
            _context = context;
            _log = log;
        }

        public sealed class ReportRow
        {
            public int WebinarId { get; set; }
            public int RecipientId { get; set; }
            public string Subject { get; set; } = "";
            public string? SenderName { get; set; }
            public string Email { get; set; } = "";
            public string Kind { get; set; } = "";
            public string Status { get; set; } = "";
            public DateTime? SentAt { get; set; }
            public string? SentBy { get; set; }
            public string? IpAddress { get; set; }
            public DateTime WebinarDate { get; set; }
            public string ZoomLink { get; set; } = "";
            public string MeetingId { get; set; } = "";
            public string Passcode { get; set; } = "";
            public string BodyFileName { get; set; } = "";
            public string WebinarStatus { get; set; } = "";
            public DateTime? WebinarSentAt { get; set; }
            public string? Response { get; set; }
            public string CreatedBy { get; set; } = "";
            public DateTime CreatedAt { get; set; }
            public DateTime? UpdatedAt { get; set; }
        }

        [Permit("webinars.view")]
        [HttpGet]
        public async Task<IActionResult> Get([FromQuery] DateOnly? from, [FromQuery] DateOnly? to) =>
            Ok(await Rows(from, to));

        [Permit("webinars.export")]
        [HttpGet("export")]
        public async Task<IActionResult> Export([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string? subject)
        {
            var rows = await Rows(from, to);
            if (!string.IsNullOrEmpty(subject)) rows = rows.Where(x => x.Subject == subject).ToList();

            using var book = new XLWorkbook();
            var sheet = book.Worksheets.Add("BulkMails");
            string[] headers =
            {
                "No.", "Recipient ID", "Subject", "Email", "List", "Mail status", "Mail sent on (IST)", "Sent by", "IP address",
                "Webinar date (IST)", "Zoom link", "Meeting ID", "Passcode", "Body file", "BulkMail status", "BulkMail sent on (IST)",
                "Response", "Created by", "Created on (IST)", "Updated on (IST)", "Sender name"
            };
            for (var i = 0; i < headers.Length; i++) sheet.Cell(1, i + 1).Value = headers[i];
            sheet.Row(1).Style.Font.Bold = true;
            sheet.SheetView.FreezeRows(1);

            for (var r = 0; r < rows.Count; r++)
            {
                var x = rows[r];
                var row = r + 2;
                sheet.Cell(row, 1).Value = r + 1;
                sheet.Cell(row, 2).Value = x.RecipientId;
                // Text is stored as text, never as a formula.
                Text(3, x.Subject); Text(4, x.Email); Text(5, x.Kind.ToUpperInvariant()); Text(6, x.Status);
                Date(7, x.SentAt + India); Text(8, x.SentBy); Text(9, x.IpAddress);
                Date(10, x.WebinarDate.Year < 2000 ? null : x.WebinarDate); Text(11, x.ZoomLink); Text(12, x.MeetingId); Text(13, x.Passcode);
                Text(14, x.BodyFileName); Text(15, x.WebinarStatus); Date(16, x.WebinarSentAt + India);
                Text(17, x.Response); Text(18, x.CreatedBy); Date(19, x.CreatedAt + India); Date(20, x.UpdatedAt + India);
                Text(21, x.SenderName);

                void Text(int column, string? value) => sheet.Cell(row, column).Value = value ?? "";
                void Date(int column, DateTime? value)
                {
                    if (value == null) return;
                    sheet.Cell(row, column).Value = value.Value;
                    sheet.Cell(row, column).Style.DateFormat.Format = "dd mmm yyyy hh:mm AM/PM";
                }
            }

            double[] widths = { 6, 12, 34, 30, 6, 12, 21, 28, 15, 21, 40, 16, 12, 24, 15, 21, 30, 28, 21, 21, 24 };
            for (var i = 0; i < widths.Length; i++) sheet.Column(i + 1).Width = widths[i];

            using var memory = new MemoryStream();
            book.SaveAs(memory);

            await _log.WriteAsync("Export", "webinars", true, $"BulkMail report, {rows.Count} rows");
            return File(memory.ToArray(), ExcelSheet.ContentType, "bulkmail-report.xlsx");
        }

        /// <summary>
        /// Days are India days, today when none is given. A row belongs to the day its mail went out, or, when it
        /// has not gone out, the day the webinar was last saved or tried.
        /// </summary>
        private async Task<List<ReportRow>> Rows(DateOnly? from, DateOnly? to)
        {
            var first = from ?? DateOnly.FromDateTime(DateTime.UtcNow + India);
            var last = to ?? first;
            var start = first.ToDateTime(TimeOnly.MinValue) - India;
            var end = last.ToDateTime(TimeOnly.MinValue).AddDays(1) - India;

            var rows = await (
                    from person in _context.tb_WebinarRecipients.AsNoTracking()
                    join webinar in _context.tb_Webinars.AsNoTracking() on person.WebinarId equals webinar.WebinarId
                    let day = person.SentAt ?? webinar.UpdatedAt ?? webinar.CreatedAt
                    where day >= start && day < end
                    orderby day descending, webinar.WebinarId descending, person.RecipientId
                    select new ReportRow
                    {
                        WebinarId = webinar.WebinarId,
                        RecipientId = person.RecipientId,
                        Subject = webinar.Subject,
                        SenderName = webinar.SenderName,
                        Email = person.Email,
                        Kind = person.Kind,
                        Status = person.Status,
                        SentAt = person.SentAt,
                        WebinarDate = webinar.WebinarDate,
                        ZoomLink = webinar.ZoomLink,
                        MeetingId = webinar.MeetingId,
                        Passcode = webinar.Passcode,
                        BodyFileName = webinar.BodyFileName,
                        WebinarStatus = webinar.Status,
                        WebinarSentAt = webinar.SentAt,
                        Response = webinar.Response,
                        CreatedBy = webinar.CreatedBy,
                        CreatedAt = webinar.CreatedAt,
                        UpdatedAt = webinar.UpdatedAt
                    })
                .ToListAsync();

            if (HttpContext.Access().Can("activity.view")) await AddSendersAsync(rows);

            // Stored times are UTC; say so, or they would be read as local time.
            foreach (var row in rows)
            {
                row.SentAt = Utc(row.SentAt);
                row.WebinarSentAt = Utc(row.WebinarSentAt);
                row.CreatedAt = DateTime.SpecifyKind(row.CreatedAt, DateTimeKind.Utc);
                row.UpdatedAt = Utc(row.UpdatedAt);
            }
            return rows;
        }

        // The send request is in the activity log with its sender and address; the mail itself goes out later in
        // the background. So each mail takes the last send request made before it went out.
        private async Task AddSendersAsync(List<ReportRow> rows)
        {
            var ids = rows.Select(r => r.WebinarId.ToString()).Distinct().ToList();
            var sends = await _context.tb_ActivityLog.AsNoTracking()
                .Where(a => a.Module == "webinars" && a.RecordType == "Webinar" && a.Action == "Update"
                    && ids.Contains(a.RecordId!) && a.NewValues!.Contains("\"Status\":\"Sending\""))
                .Select(a => new { a.RecordId, a.OccurredAtUtc, a.ActorEmail, a.IpAddress })
                .ToListAsync();

            foreach (var row in rows.Where(r => r.Status != Model.WebinarStatus.NotSent))
            {
                var id = row.WebinarId.ToString();
                var send = sends.Where(s => s.RecordId == id && (row.SentAt == null || s.OccurredAtUtc <= row.SentAt))
                    .MaxBy(s => s.OccurredAtUtc);
                row.SentBy = send?.ActorEmail;
                row.IpAddress = send?.IpAddress;
            }
        }

        private static DateTime? Utc(DateTime? value) => value == null ? null : DateTime.SpecifyKind(value.Value, DateTimeKind.Utc);
    }
}
