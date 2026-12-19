using Ecoeex_Academy_Api.Data;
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
            new("Email", true, "Email of the buyer. An unknown email is added as a new user.", "asha@example.com"),
            new("CourseCode", true, "Course code. Several codes separated by commas make one order.", "SWM-01"),
            new("Name", false, "Needed only when the email is new.", "Asha Sharma"),
            new("Mobile", false, "Used only when the email is new.", "9876543210"),
            new("Amount", false, "Amount paid with GST. Empty uses the website price.", "11800"),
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
            decimal? Amount, string? PaymentReference, string? PaymentDate, bool SendEmail = true);

        private string AdminEmail => User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name ?? "Admin";

        /// <summary>Active courses with the price charged today.</summary>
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
        [HttpPost("purchases")]
        public async Task<IActionResult> Create(NewPurchaseRequest request, [FromQuery] bool dryRun = false)
        {
            var ids = request.CourseIds ?? new List<int>();
            var codes = await _context.tb_Courses.AsNoTracking()
                .Where(c => ids.Contains(c.CourseID) && c.IsActive)
                .Select(c => c.CourseCode)
                .ToListAsync();
            if (codes.Count == 0 || codes.Count != ids.Distinct().Count())
                return BadRequest(new { message = "Please select at least one course." });

            var input = new PurchaseInput(request.Email, request.Name, request.Mobile, codes,
                request.Amount?.ToString(CultureInfo.InvariantCulture), request.PaymentReference, request.PaymentDate);
            var result = await _purchases.AddAsync(input, AdminEmail, dryRun, request.SendEmail);

            return result.Status switch
            {
                "failed" => BadRequest(new { message = result.Message }),
                "skipped" => Conflict(new { message = result.Message }),
                _ => Ok(result)
            };
        }

        [HttpGet("purchases/template")]
        public IActionResult Template() => File(
            ExcelSheet.Template("Purchases", Columns,
                "Nothing is saved until every row is correct. A course already bought or pending is an error.",
                "A new user's mobile number must not belong to someone else.",
                "Purchases are saved as Paid and Approved."),
            ExcelSheet.ContentType, "purchases-template.xlsx");

        /// <summary>Every row is checked first. If any row has a problem, nothing is saved.</summary>
        [HttpPost("purchases/import")]
        [RequestSizeLimit(ExcelSheet.MaxBytes + 64 * 1024)]
        public async Task<IActionResult> Import(IFormFile? file, [FromQuery] bool dryRun = true, [FromForm] bool sendEmail = true)
        {
            var (rows, error) = ExcelSheet.Read(file, Columns);
            if (error != null) return BadRequest(new { message = error });

            // A real import holds the lock from the checks until the rows are saved.
            using var hold = dryRun ? null : await AdminSaveLock.EnterAsync();

            var inputs = rows.Select(row => (row.Number, Input: new PurchaseInput(row["Email"], row["Name"], row["Mobile"],
                row["CourseCode"].Split(',', ';'), row["Amount"], row["PaymentReference"], row["PaymentDate"]))).ToList();

            var report = new ImportReport { DryRun = dryRun };
            foreach (var (number, input) in inputs)
            {
                var result = await _purchases.AddAsync(input, AdminEmail, dryRun: true, sendEmail);
                result.Row = number;
                report.Rows.Add(result);
            }
            await MarkDuplicatesAsync(report, inputs);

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
        private async Task MarkDuplicatesAsync(ImportReport report, List<(int Number, PurchaseInput Input)> inputs)
        {
            // Bought before, waiting for review, or repeated in the file
            foreach (var result in report.Rows.Where(r => r.Status == "skipped"))
                result.Status = "failed";

            var samePurchase = AdminUserRules.Repeated(inputs.SelectMany(x =>
                x.Input.CourseCodes.Select(c => c.Trim().ToUpperInvariant()).Where(c => c.Length > 0).Distinct()
                    .Select(code => (x.Number, $"{AdminUserRules.Email(x.Input.Email)}|{code}"))));

            // The mobile number is saved only for a new user, so only those rows are compared.
            var emails = inputs.Select(x => AdminUserRules.Email(x.Input.Email)).Distinct().ToList();
            var registered = (await _context.tb_Users.Where(u => emails.Contains(u.Email)).Select(u => u.Email).ToListAsync())
                .Select(AdminUserRules.Email)
                .ToHashSet();
            var registeredMobiles = (await _context.tb_Users.Select(u => u.Mobile).ToListAsync())
                .Select(AdminUserRules.MobileKey)
                .Where(m => m.Length > 0)
                .ToHashSet();
            var newRows = inputs
                .Where(x => !registered.Contains(AdminUserRules.Email(x.Input.Email)))
                .Select(x => (x.Number, Email: AdminUserRules.Email(x.Input.Email), Mobile: AdminUserRules.MobileKey(x.Input.Mobile)))
                .Where(x => x.Mobile.Length > 0)
                .ToList();
            // The same number is fine on several rows of one person, but not for two different people.
            var sharedMobiles = newRows.GroupBy(x => x.Mobile)
                .Where(g => g.Select(x => x.Email).Distinct().Count() > 1)
                .ToDictionary(g => g.Key, g => string.Join(", ", g.Select(x => x.Number)));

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

                var mine = newRows.FirstOrDefault(x => x.Number == result.Row);
                if (mine.Mobile != null)
                {
                    var taken = registeredMobiles.Contains(mine.Mobile);
                    var shared = sharedMobiles.TryGetValue(mine.Mobile, out var mobileRows);
                    if (shared) problems.Add($"Duplicate mobile number in rows {mobileRows}.");
                    if (taken) problems.Add("Mobile number already registered.");
                    if (shared || taken) report.DuplicateMobiles++;
                }

                if (problems.Count > 0) (result.Status, result.Message) = ("failed", string.Join(" ", problems));
            }
        }
    }
}
