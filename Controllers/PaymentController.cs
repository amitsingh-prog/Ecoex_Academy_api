using Ecoex_Academy_Api.Services.Activity;
using Ecoex_Academy_Api.Services.Access;
using Ecoex_Academy_Api.Services.Admin;
using Ecoex_Academy_Api.Services.Mailing;
using ClosedXML.Excel;
using System.Text.RegularExpressions;
using Ecoeex_Academy_Api.Data;
using Ecoeex_Academy_Api.Model;
using Ecoeex_Academy_Api.Services;

using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecoeex_Academy_Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class PaymentController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly IEmail_Services _emailService;

        private readonly ActivityLogger _activity;
        private readonly MailQueue _queue;

        private static readonly TimeSpan India = new(5, 30, 0);

        public PaymentController(AppDbContext context, IEmail_Services emailService,
            ActivityLogger activity, MailQueue queue)
        {
            _queue = queue;
            _activity = activity;
            _context = context;
            _emailService = emailService;
        }

        [Permit("payments.view")]
        [HttpGet]
        public async Task<IActionResult> GetAll()
        {
            var payments = await _context.tb_Payments
                .Include(p => p.Order)
                    .ThenInclude(o => o.PayerUser)
                .AsNoTracking()
                .Select(p => new
                {
                    p.PaymentId,
                    p.OrderId,
                    p.Utr,
                    p.Status,
                    p.SubmittedAt,
                    p.ReviewedByAdminEmail,
                    p.ReviewedAt,
                    p.RejectionReason,
                    p.PaymentImage,
                    Order = new
                    {
                        p.Order.OrderId,
                        p.Order.TotalAmount,
                        p.Order.Status,
                        Payer = new
                        {
                            p.Order.PayerUser.UserId,
                            p.Order.PayerUser.Name,
                            p.Order.PayerUser.Email,
                            p.Order.PayerUser.Mobile
                        }
                    }
                })
                .ToListAsync();

            return Ok(payments);
        }

        // Payment screenshot sent from the Academy site. Admins only; the files are not in the public web folder.
        // Older screenshots ("/uploads/...") are on the Academy server; the panel loads those from there.
        [Permit("payments.view")]
        [HttpGet("{paymentId:int}/screenshot")]
        public async Task<IActionResult> Screenshot(int paymentId, [FromServices] IWebHostEnvironment environment)
        {
            var path = await _context.tb_Payments
                .Where(p => p.PaymentId == paymentId)
                .Select(p => p.PaymentImage)
                .FirstOrDefaultAsync();

            const string prefix = "/private/payments/";
            if (path == null || !path.StartsWith(prefix))
                return NotFound(new { message = "Screenshot not found." });

            var file = Path.Combine(environment.ContentRootPath, "App_Data", "payments", Path.GetFileName(path));
            if (!System.IO.File.Exists(file))
                return NotFound(new { message = "Screenshot not found." });

            var type = file.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg";
            await LogAsync("View", paymentId, $"Payment screenshot, payment #{paymentId}");
            return PhysicalFile(file, type);
        }

        // The receipt that goes with the approval mail, for viewing.
        [Permit("payments.view")]
        [HttpGet("{paymentId:int}/receipt")]
        public async Task<IActionResult> Receipt(int paymentId)
        {
            var receipt = await _emailService.GetPaymentReceiptAsync(paymentId);
            if (receipt == null)
                return NotFound(new { message = "There is a receipt only for an approved payment." });

            await LogAsync("View", paymentId, $"Payment receipt, payment #{paymentId}");
            return File(receipt, "application/pdf");
        }

        // Whether each approved payment's mail, with the receipt, went out. From the activity log.
        [Permit("payments.view")]
        [HttpGet("receipts")]
        public async Task<IActionResult> Receipts()
        {
            var mails = await ReceiptMailsAsync();
            return Ok(mails.Select(m => new { orderId = m.Key, sent = m.Value.Sent, at = m.Value.At }));
        }

        [Permit("payments.export")]
        [HttpGet("export")]
        public async Task<IActionResult> Export([FromQuery] DateOnly? from, [FromQuery] DateOnly? to)
        {
            // Days are India days, today when none is given.
            var first = from ?? DateOnly.FromDateTime(DateTime.UtcNow + India);
            var last = to ?? first;
            var start = first.ToDateTime(TimeOnly.MinValue) - India;
            var end = last.ToDateTime(TimeOnly.MinValue).AddDays(1) - India;

            var payments = await _context.tb_Payments
                .AsNoTracking()
                .Include(p => p.Order)
                    .ThenInclude(o => o.PayerUser)
                .Where(p => p.SubmittedAt >= start && p.SubmittedAt < end)
                .OrderByDescending(p => p.SubmittedAt)
                .ToListAsync();

            var orderIds = payments.Select(p => p.OrderId).ToList();
            var courses = (await (
                    from line in _context.tb_OrderCourses.AsNoTracking()
                    join course in _context.tb_Courses.AsNoTracking() on line.CourseID equals course.CourseID
                    where orderIds.Contains(line.OrderId)
                    select new { line.OrderId, course.Name })
                .ToListAsync())
                .ToLookup(x => x.OrderId, x => x.Name);
            var mails = await ReceiptMailsAsync();

            using var book = new XLWorkbook();
            var sheet = book.Worksheets.Add("Payments");
            string[] headers =
            {
                "No.", "Payment ID", "Order ID", "Payer", "Email", "Mobile", "Courses", "Amount", "UTR", "State",
                "Submitted on (IST)", "Status", "Reviewed by", "Reviewed on (IST)", "Rejection reason", "Receipt mail", "Receipt mail on (IST)"
            };
            for (var i = 0; i < headers.Length; i++) sheet.Cell(1, i + 1).Value = headers[i];
            sheet.Row(1).Style.Font.Bold = true;
            sheet.SheetView.FreezeRows(1);

            for (var r = 0; r < payments.Count; r++)
            {
                var x = payments[r];
                var payer = x.Order.PayerUser;
                var row = r + 2;
                sheet.Cell(row, 1).Value = r + 1;
                sheet.Cell(row, 2).Value = x.PaymentId;
                sheet.Cell(row, 3).Value = x.OrderId;
                // Text is stored as text, never as a formula.
                Text(4, payer?.Name); Text(5, payer?.Email); Text(6, payer?.Mobile); Text(7, string.Join(", ", courses[x.OrderId]));
                sheet.Cell(row, 8).Value = x.Order.TotalAmount;
                sheet.Cell(row, 8).Style.NumberFormat.Format = "#,##0.00";
                Text(9, x.Utr); Text(10, x.State); Date(11, x.SubmittedAt + India); Text(12, x.Status);
                Text(13, x.ReviewedByAdminEmail); Date(14, x.ReviewedAt + India); Text(15, x.RejectionReason);
                if (x.Status == "Approved")
                {
                    if (mails.TryGetValue(x.OrderId, out var mail))
                    {
                        Text(16, mail.Sent ? "Sent" : "Failed");
                        Date(17, mail.At + India);
                    }
                    else Text(16, "No mail record");
                }

                void Text(int column, string? value) => sheet.Cell(row, column).Value = value ?? "";
                void Date(int column, DateTime? value)
                {
                    if (value == null) return;
                    sheet.Cell(row, column).Value = value.Value;
                    sheet.Cell(row, column).Style.DateFormat.Format = "dd mmm yyyy hh:mm AM/PM";
                }
            }

            double[] widths = { 6, 11, 10, 26, 32, 14, 40, 12, 24, 18, 21, 20, 28, 21, 30, 16, 21 };
            for (var i = 0; i < widths.Length; i++) sheet.Column(i + 1).Width = widths[i];

            using var memory = new MemoryStream();
            book.SaveAs(memory);

            await _activity.WriteAsync("Export", "payments", true,
                $"Payments {first:yyyy-MM-dd} to {last:yyyy-MM-dd}, {payments.Count} rows");
            return File(memory.ToArray(), ExcelSheet.ContentType, "payments.xlsx");
        }

        // For each order: the last mail that went out, or else the last that failed.
        private async Task<Dictionary<int, (bool Sent, DateTime At)>> ReceiptMailsAsync()
        {
            var entries = await _context.tb_ActivityLog
                .AsNoTracking()
                .Where(a => a.Module == "email" && a.Action == "Email" && a.Detail!.Contains(": " + Email_Services.ReceiptSubject))
                .Select(a => new { a.Detail, a.Success, a.OccurredAtUtc })
                .ToListAsync();

            var mails = new Dictionary<int, (bool Sent, DateTime At)>();
            foreach (var entry in entries.OrderBy(e => e.Success).ThenBy(e => e.OccurredAtUtc))
            {
                var order = Regex.Match(entry.Detail!, Regex.Escape(Email_Services.ReceiptSubject) + @"(\d+)");
                if (order.Success && int.TryParse(order.Groups[1].Value, out var id))
                    mails[id] = (entry.Success, DateTime.SpecifyKind(entry.OccurredAtUtc, DateTimeKind.Utc));
            }
            return mails;
        }

        private async Task LogAsync(string action, int paymentId, string detail)
        {
            var entry = _activity.New(action, "payments", true, detail);
            entry.RecordType = "Payment";
            entry.RecordId = paymentId.ToString();
            await _activity.WriteAsync(entry);
        }

        [Permit("payments.view")]
        [HttpGet("order/{orderId:int}")]
        public async Task<IActionResult> GetByOrderId(int orderId)
        {
            var payment = await _context.tb_Payments
                .Include(p => p.Order)
                    .ThenInclude(o => o.PayerUser)
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.OrderId == orderId);

            if (payment == null)
            {
                return NotFound(new { message = "Payment not found for the specified order." });
            }

            return Ok(new
            {
                payment.PaymentId,
                payment.OrderId,
                payment.Utr,
                payment.Status,
                payment.SubmittedAt,
                payment.ReviewedByAdminEmail,
                payment.ReviewedAt,
                payment.RejectionReason,
                Order = new
                {
                    payment.Order.OrderId,
                    payment.Order.TotalAmount,
                    payment.Order.Status,
                    Payer = new
                    {
                        payment.Order.PayerUser.UserId,
                        payment.Order.PayerUser.Name,
                        payment.Order.PayerUser.Email,
                        payment.Order.PayerUser.Mobile
                    }
                }
            });
        }



        [Permit("payments.edit")]
        [HttpPost("{paymentId:int}/approve")]
        public async Task<IActionResult> Approve(int paymentId, ReviewPaymentRequest request)
        {
            var payment = await _context.tb_Payments.FindAsync(paymentId);

            if (payment == null)
            {
                return NotFound(new { message = "Payment not found." });
            }

            if (payment.Status == "Approved")
            {
                return BadRequest(new { message = "Payment already approved." });
            }

            payment.Status = "Approved";
            payment.ReviewedByAdminEmail = request.AdminEmail;
            payment.ReviewedAt = DateTime.UtcNow;
            payment.RejectionReason = null;

            // Optionally update order status
            var order = await _context.tb_Orders.FindAsync(payment.OrderId);
            if (order != null)
            {
                // IMPORTANT:
                // CK_Orders_Status only allows:
                // Pending, Paid, Cancelled
                order.Status = "Paid";
            }

            await _context.SaveChangesAsync();

            var logged = _activity.New("Approve", "payments", true, $"Payment #{paymentId}, order #{payment.OrderId}");
            logged.RecordType = "Payment";
            logged.RecordId = paymentId.ToString();
            HttpContext.Items[ActivityLogger.Logged] = true;
            await _activity.WriteAsync(logged);



            var baseUrl = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            var emailResponse = await _queue.SendAsync(
                job => job.PaymentApproved(paymentId, baseUrl),
                () => _emailService.SendPaymentApprovedEmailAsync(paymentId),
                "Payment approval email queued.");


            if (!emailResponse.Success)
            {
                return Ok(new
                {
                    message = "Payment approved, but approval email could not be sent.",
                    emailMessage = emailResponse.Message
                });


            }
            return Ok(new { message = "Payment approved." });
        }


        [Permit("payments.edit")]
        [HttpPost("{paymentId:int}/reject")]
        public async Task<IActionResult> Reject(int paymentId, ReviewPaymentRequest request)
        {
            var payment = await _context.tb_Payments.FindAsync(paymentId);

            if (payment == null)
            {
                return NotFound(new { message = "Payment not found." });
            }

            if (payment.Status == "Rejected")
            {
                return BadRequest(new { message = "Payment already rejected." });
            }

            payment.Status = "Rejected";
            payment.ReviewedByAdminEmail = request.AdminEmail;
            payment.ReviewedAt = DateTime.UtcNow;
            payment.RejectionReason = request.RejectionReason?.Trim();

            // Optionally update order status
            var order = await _context.tb_Orders.FindAsync(payment.OrderId);
            if (order != null)
            {
                // IMPORTANT:
                // CK_Orders_Status only allows:
                // Pending, Paid, Cancelled
                order.Status = "Cancelled";
            }

            await _context.SaveChangesAsync();

            var logged = _activity.New("Reject", "payments", true, $"Payment #{paymentId}, order #{payment.OrderId}");
            logged.RecordType = "Payment";
            logged.RecordId = paymentId.ToString();
            HttpContext.Items[ActivityLogger.Logged] = true;
            await _activity.WriteAsync(logged);



            var baseUrl = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            var emailResponse = await _queue.SendAsync(
                job => job.PaymentRejected(paymentId, baseUrl),
                () => _emailService.SendPaymentRejectEmailAsync(paymentId),
                "Payment rejection email queued.");


            if (!emailResponse.Success)
            {
                return Ok(new
                {
                    message = "Payment rejected, but rejection email could not be sent.",
                    emailMessage = emailResponse.Message
                });


            }



            return Ok(new { message = "Payment rejected." });
        }
    }



    public class ReviewPaymentRequest
    {
        public string AdminEmail { get; set; } = null!;
        public string? RejectionReason { get; set; }
    }
}
