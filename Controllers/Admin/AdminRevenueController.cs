using ClosedXML.Excel;
using Ecoeex_Academy_Api.Data;
using Ecoex_Academy_Api.Services.Academy;
using Ecoex_Academy_Api.Services.Access;
using Ecoex_Academy_Api.Services.Activity;
using Ecoex_Academy_Api.Services.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecoex_Academy_Api.Controllers.Admin
{
    /// <summary>
    /// The order pages behind the dashboard's money boxes, with filters. "list" says which orders:
    /// "revenue" (paid and approved, the default), "claimed" (payment waiting for approval) or "abandoned"
    /// (not paid). Each uses the same rule as its box. It only reads. The amount of an order includes GST.
    /// </summary>
    [ApiController]
    [Route("api/admin/revenue")]
    [Authorize(Roles = "Admin")]
    public class AdminRevenueController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly ActivityLogger _log;

        public AdminRevenueController(AppDbContext context, ActivityLogger log)
        {
            _context = context;
            _log = log;
        }

        public sealed class Filter
        {
            public string? List { get; set; }
            public DateOnly? From { get; set; }
            public DateOnly? To { get; set; }
            public int? CourseId { get; set; }
            public string? Type { get; set; }
            public string? State { get; set; }
            public string? Search { get; set; }
        }

        public sealed record CourseOption(int CourseId, string Name);

        public sealed class Row
        {
            public int OrderId { get; set; }
            public DateTime CreatedAt { get; set; }
            public string Payer { get; set; } = "";
            public string Email { get; set; } = "";
            public string Mobile { get; set; } = "";
            public string Courses { get; set; } = "";
            public string OrderType { get; set; } = "";
            public string State { get; set; } = "";
            public string Utr { get; set; } = "";
            public string Status { get; set; } = "";
            public decimal WithoutGst { get; set; }
            public decimal Gst { get; set; }
            public decimal WithGst { get; set; }
        }

        public sealed class Answer
        {
            public decimal WithoutGst { get; set; }
            public decimal Gst { get; set; }
            public decimal WithGst { get; set; }

            // What can be chosen in the filters.
            public List<CourseOption> Courses { get; set; } = new();
            public List<string> Types { get; set; } = new();
            public List<string> States { get; set; } = new();

            public List<Row> Items { get; set; } = new();
        }

        [Permit("dashboard.view")]
        [HttpGet]
        public async Task<IActionResult> Get([FromQuery] Filter filter) => Ok(await ReadAsync(filter));

        /// <summary>amount is "all", "with" (with GST only) or "without" (without GST only).</summary>
        [Permit("dashboard.export")]
        [HttpGet("export")]
        public async Task<IActionResult> Export([FromQuery] Filter filter, [FromQuery] string? amount)
        {
            var data = await ReadAsync(filter);
            var list = ListName(filter.List);
            var title = char.ToUpperInvariant(list[0]) + list[1..];
            var withGst = amount != "without";
            var withoutGst = amount != "with";
            var parts = amount is not ("with" or "without");

            var columns = new List<(string Header, double Width, Func<Row, XLCellValue> Value, decimal? Total)>
            {
                ("Order ID", 10, x => x.OrderId, null),
                ("Date", 21, x => x.CreatedAt, null),
                ("Payer", 26, x => x.Payer, null),
                ("Email", 32, x => x.Email, null),
                ("Mobile", 14, x => x.Mobile, null),
                ("Courses", 44, x => x.Courses, null),
                ("Type", 12, x => x.OrderType, null),
                ("State", 18, x => x.State, null),
                ("UTR", 24, x => x.Utr, null)
            };
            if (list != "revenue") columns.Add(("Status", 20, x => x.Status, null));
            if (withoutGst) columns.Add(("Amount without GST", 20, x => x.WithoutGst, data.WithoutGst));
            if (parts) columns.Add(("GST", 14, x => x.Gst, data.Gst));
            if (withGst) columns.Add(("Amount with GST", 18, x => x.WithGst, data.WithGst));

            using var book = new XLWorkbook();
            var sheet = book.Worksheets.Add(title);
            sheet.SheetView.FreezeRows(1);
            sheet.Row(1).Style.Font.Bold = true;

            var totalRow = data.Items.Count + 2;
            for (var c = 0; c < columns.Count; c++)
            {
                var column = columns[c];
                sheet.Cell(1, c + 1).Value = column.Header;
                sheet.Column(c + 1).Width = column.Width;

                // Text is stored as text, never as a formula.
                for (var r = 0; r < data.Items.Count; r++) sheet.Cell(r + 2, c + 1).Value = column.Value(data.Items[r]);

                if (column.Header == "Date") sheet.Column(c + 1).Style.DateFormat.Format = "dd mmm yyyy hh:mm AM/PM";
                if (column.Total is { } total)
                {
                    sheet.Column(c + 1).Style.NumberFormat.Format = "#,##0.00";
                    sheet.Cell(totalRow, c + 1).Value = total;
                }
            }
            sheet.Cell(totalRow, 1).Value = "Total";
            sheet.Row(totalRow).Style.Font.Bold = true;

            using var memory = new MemoryStream();
            book.SaveAs(memory);

            await _log.WriteAsync("Export", "dashboard", true, $"{title} list, {data.Items.Count} rows");
            return File(memory.ToArray(), ExcelSheet.ContentType, $"{list}.xlsx");
        }

        private static string ListName(string? list) => list is "claimed" or "abandoned" ? list : "revenue";

        private async Task<Answer> ReadAsync(Filter filter)
        {
            var all = _context.tb_Orders.AsNoTracking();

            // The same rules as the dashboard's boxes.
            var chosen = ListName(filter.List) switch
            {
                "claimed" => all.Where(o => o.Payment != null && o.Payment.Status != null
                    && o.Payment.Status.ToLower() == "pending verification"),
                "abandoned" => all.Where(o => o.Status != null && o.Status.ToLower() == "pending"),
                _ => all.Where(o => o.Status != null && o.Status.ToLower() == "paid"
                    && o.Payment != null && o.Payment.Status != null && o.Payment.Status.ToLower() == "approved")
            };

            var orders = await chosen
                .OrderByDescending(o => o.CreatedAt)
                .Select(o => new
                {
                    o.OrderId,
                    o.CreatedAt,
                    o.OrderType,
                    o.TotalAmount,
                    o.GstAmount,
                    Payer = o.PayerUser.Name,
                    o.PayerUser.Email,
                    o.PayerUser.Mobile,
                    o.Status,
                    Utr = o.Payment != null ? o.Payment.Utr : null,
                    State = o.Payment != null ? o.Payment.State : null
                })
                .ToListAsync();

            var lines = (await (
                    from line in _context.tb_OrderCourses.AsNoTracking()
                    join course in _context.tb_Courses.AsNoTracking() on line.CourseID equals course.CourseID
                    orderby line.OrderId, line.CourseID
                    select new { line.OrderId, line.CourseID, course.Name })
                .ToListAsync())
                .ToLookup(x => x.OrderId);

            var answer = new Answer
            {
                Courses = orders.SelectMany(o => lines[o.OrderId])
                    .GroupBy(x => x.CourseID)
                    .Select(g => new CourseOption(g.Key, g.First().Name ?? "Unknown"))
                    .OrderBy(x => x.Name)
                    .ToList(),
                Types = orders.Select(o => o.OrderType).Where(x => !string.IsNullOrWhiteSpace(x))
                    .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList(),
                States = orders.Select(o => o.State?.Trim() ?? "").Where(x => x.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList()
            };

            var first = filter.From?.ToDateTime(TimeOnly.MinValue);
            var end = filter.To?.ToDateTime(TimeOnly.MinValue).AddDays(1);
            var wanted = filter.Search?.Trim() ?? "";
            decimal total = 0, gst = 0;

            foreach (var order in orders)
            {
                var courses = lines[order.OrderId].ToList();

                if (first != null && order.CreatedAt < first) continue;
                if (end != null && order.CreatedAt >= end) continue;
                if (filter.CourseId != null && courses.All(x => x.CourseID != filter.CourseId)) continue;
                if (!string.IsNullOrEmpty(filter.Type) && !string.Equals(order.OrderType, filter.Type, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(filter.State) && !string.Equals(order.State?.Trim(), filter.State, StringComparison.OrdinalIgnoreCase)) continue;
                if (wanted.Length > 0 && !new[] { order.OrderId.ToString(), order.Payer, order.Email, order.Mobile, order.Utr }
                        .Any(x => x != null && x.Contains(wanted, StringComparison.OrdinalIgnoreCase))) continue;

                var amount = order.TotalAmount;
                var tax = CoursePricing.GstIn(order.TotalAmount, order.GstAmount);

                // For one course, an order of several courses counts only that course's share, as the dashboard does.
                if (filter.CourseId != null && courses.Count > 1)
                {
                    amount /= courses.Count;
                    tax /= courses.Count;
                }

                total += amount;
                gst += tax;

                var shownAmount = decimal.Round(amount, 2);
                var shownTax = decimal.Round(tax, 2);
                answer.Items.Add(new Row
                {
                    OrderId = order.OrderId,
                    CreatedAt = order.CreatedAt,
                    Payer = order.Payer ?? "",
                    Email = order.Email ?? "",
                    Mobile = order.Mobile ?? "",
                    Courses = string.Join(", ", courses.Select(x => x.Name)),
                    OrderType = order.OrderType ?? "",
                    State = order.State?.Trim() ?? "",
                    Utr = order.Utr ?? "",
                    Status = order.Status ?? "",
                    WithGst = shownAmount,
                    Gst = shownTax,
                    WithoutGst = shownAmount - shownTax
                });
            }

            // Rounded once, at the end, so the figures equal the dashboard's.
            answer.WithGst = decimal.Round(total, 2);
            answer.WithoutGst = decimal.Round(total - gst, 2);
            answer.Gst = answer.WithGst - answer.WithoutGst;
            return answer;
        }
    }
}
