using Ecoex_Academy_Api.Services.Access;
using Ecoeex_Academy_Api.Data;
using Ecoeex_Academy_Api.Services;
using Ecoex_Academy_Api.Services.Academy;
using Ecoex_Academy_Api.Services.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Security.Claims;

namespace Ecoex_Academy_Api.Controllers.Admin
{
    [ApiController]
    [Route("api/admin")]
    [Authorize(Roles = "Admin")]
    public class AdminPurchasesController : ControllerBase
    {
        private static readonly ExcelColumn[] Columns =
        {
            new("Email", true, "Email of the buyer. It must already be registered.", "asha@example.com"),
            new("CourseCode", true, "Course code. Several codes separated by commas make one order.", "SWM-01"),
            new("Name", false, "Not used. The registered name is kept.", "Asha Sharma"),
            new("Mobile", false, "Optional. If given: exactly 10 digits, and the mobile registered for this email.", "9876543210"),
            new("State", true, "State or Union Territory of the buyer. Choose it from the drop-down list.", "Maharashtra", IndianStates.All),
            new("Amount", false, "Amount paid. Empty uses the website price with GST.", "5898.82"),
            new("PaymentReference", false, "UTR or transaction ID, 6 to 50 letters or numbers.", "UTR123456789"),
            new("PaymentDate", false, "Day the money was paid (dd-mm-yyyy). Empty means today.", "25-11-2026")
        };

        private readonly AppDbContext _context;
        private readonly AdminPurchaseService _purchases;

        public AdminPurchasesController(AppDbContext context, AdminPurchaseService purchases)
        {
            _context = context;
            _purchases = purchases;
        }

        public record NewPurchaseRequest(
            string? Email, string? Name, string? Mobile, List<int>? CourseIds,
            decimal? Amount, string? PaymentReference, string? PaymentDate, bool SendEmail = true, string? State = null);

        private string AdminEmail => User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name ?? "Admin";

        /// <summary>Active courses with the price charged today.</summary>
        [Permit("purchases.view", "sessions.view")]
        [HttpGet("courses")]
        public async Task<IActionResult> Courses()
        {
            var courses = await _context.tb_Courses.AsNoTracking()
                .Where(c => c.IsActive)
                .OrderBy(c => c.CourseCode)
                .Select(c => new { c.CourseID, c.CourseCode, c.Name, c.Price })
                .ToListAsync();

            return Ok(courses.Select(c => new
            {
                courseId = c.CourseID,
                courseCode = c.CourseCode,
                name = c.Name,
                price = CoursePricing.EffectivePrice(c.Price)
            }));
        }

        /// <summary>dryRun=true only returns what would be saved, including the amount.</summary>
        [Permit("purchases.add")]
        [HttpPost("purchases")]
        public async Task<IActionResult> Create(NewPurchaseRequest request, [FromQuery] bool dryRun = false)
        {
            if (!dryRun && request.SendEmail && !HttpContext.Access().Can("purchases.send"))
                return PermissionFilter.Refused("You do not have permission to email the buyer.");

            var ids = request.CourseIds ?? new List<int>();
            var codes = await _context.tb_Courses.AsNoTracking()
                .Where(c => ids.Contains(c.CourseID) && c.IsActive)
                .Select(c => c.CourseCode)
                .ToListAsync();
            if (codes.Count == 0 || codes.Count != ids.Distinct().Count())
                return BadRequest(new { message = "Please select at least one course." });

            var input = new PurchaseInput(request.Email, request.Name, request.Mobile, codes,
                request.Amount?.ToString(CultureInfo.InvariantCulture), request.PaymentReference, request.PaymentDate, request.State);
            var result = await _purchases.AddAsync(input, AdminEmail, dryRun, request.SendEmail);

            return result.Status switch
            {
                "failed" => BadRequest(new { message = result.Message }),
                "skipped" => Conflict(new { message = result.Message }),
                _ => Ok(result)
            };
        }

        /// <summary>The optional payment screenshot of a purchase added here. It is shown in Payment Approvals.</summary>
        [Permit("purchases.add")]
        [HttpPost("purchases/{paymentId:int}/screenshot")]
        [RequestSizeLimit(6 * 1024 * 1024)]
        public async Task<IActionResult> Screenshot(int paymentId, IFormFile? file, [FromServices] IFileUploadService uploads)
        {
            using var hold = await AdminSaveLock.EnterAsync();
            // Only a payment an Admin recorded and that has no screenshot yet: nothing sent by a buyer is replaced.
            var payment = await _context.tb_Payments.FirstOrDefaultAsync(p => p.PaymentId == paymentId && p.ReviewedByAdminEmail != null);
            if (payment == null) return NotFound(new { message = "Payment not found." });
            if (!string.IsNullOrEmpty(payment.PaymentImage)) return Conflict(new { message = "This payment already has a screenshot." });
            if (file == null) return BadRequest(new { message = "Choose a screenshot." });

            try
            {
                payment.PaymentImage = await uploads.SavePaymentImageAsync(file);
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { message = ex.Message });
            }

            await _context.SaveChangesAsync();
            return Ok(new { message = "Screenshot saved." });
        }

        [Permit("purchases.add")]
        [HttpGet("purchases/template")]
        public IActionResult Template() => File(
            ExcelSheet.Template("Purchases", Columns,
                "Nothing is saved until every row is correct. A course already bought or pending is an error.",
                "Every email and its mobile number must already be registered, for the same user. Add new users in User Management first.",
                "The mobile number must be exactly 10 digits.",
                "Choose the State from the drop-down list in the State column (the names are also on the States sheet).",
                "Purchases are saved as Paid and Approved."),
            ExcelSheet.ContentType, "purchases-template.xlsx");

        /// <summary>Every row is checked first. If any row has a problem, nothing is saved.</summary>
        [Permit("purchases.add")]
        [HttpPost("purchases/import")]
        [RequestSizeLimit(ExcelSheet.MaxBytes + 64 * 1024)]
        public async Task<IActionResult> Import(IFormFile? file, [FromQuery] bool dryRun = true, [FromForm] bool sendEmail = true)
        {
            if (!dryRun && sendEmail && !HttpContext.Access().Can("purchases.send"))
                return PermissionFilter.Refused("You do not have permission to email the buyer.");

            var (rows, error) = ExcelSheet.Read(file, Columns);
            if (error != null) return BadRequest(new { message = error });

            // A real import holds the lock from the checks until the rows are saved.
            using var hold = dryRun ? null : await AdminSaveLock.EnterAsync();

            var inputs = rows.Select(row => (row.Number, Input: new PurchaseInput(row["Email"], row["Name"], row["Mobile"],
                row["CourseCode"].Split(',', ';'), row["Amount"], row["PaymentReference"], row["PaymentDate"], row["State"]))).ToList();

            var report = new ImportReport { DryRun = dryRun };
            foreach (var (number, input) in inputs)
            {
                var result = await _purchases.AddAsync(input, AdminEmail, dryRun: true, sendEmail);
                result.Row = number;
                report.Rows.Add(result);
            }
            MarkDuplicates(report, inputs);

            if (dryRun || report.Failed > 0) return Ok(report);

            _purchases.ForgetPlanned();
            report.Rows.Clear();
            foreach (var (number, input) in inputs)
            {
                var result = await _purchases.AddAsync(input, AdminEmail, dryRun: false, sendEmail, locked: true);
                result.Row = number;
                report.Rows.Add(result);
            }

            return Ok(report);
        }

        /// <summary>Turns duplicate rows into errors and counts them.</summary>
        private static void MarkDuplicates(ImportReport report, List<(int Number, PurchaseInput Input)> inputs)
        {
            // Bought before, waiting for review, or repeated in the file
            foreach (var result in report.Rows.Where(r => r.Status == "skipped"))
                result.Status = "failed";

            var samePurchase = AdminUserRules.Repeated(inputs.SelectMany(x =>
                x.Input.CourseCodes.Select(c => c.Trim().ToUpperInvariant()).Where(c => c.Length > 0).Distinct()
                    .Select(code => (x.Number, $"{AdminUserRules.Email(x.Input.Email)}|{code}"))));

            foreach (var result in report.Rows)
            {
                var problems = new List<string>();
                if (result.Status == "failed") problems.Add(result.Message);

                var repeated = samePurchase.Where(p => p.Value.Split(", ").Contains(result.Row.ToString()))
                    .Select(p => p.Value).Distinct().ToList();
                if (repeated.Count > 0)
                {
                    problems.Remove("The same purchase appears earlier in this file.");
                    problems.Add($"Duplicate email and course in rows {string.Join("; ", repeated)}.");
                }
                if (repeated.Count > 0 || result.Message.StartsWith("Already purchased") || result.Message.StartsWith("A pending order"))
                    report.DuplicatePurchases++;

                if (problems.Count > 0) (result.Status, result.Message) = ("failed", string.Join(" ", problems));
            }
        }
    }
}
