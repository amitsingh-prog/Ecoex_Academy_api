using Ecoeex_Academy_Api.Data;
using Ecoeex_Academy_Api.Services;
using Ecoex_Academy_Api.Services.Admin;
using Hangfire;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecoex_Academy_Api.Controllers.Admin
{
    [ApiController]
    [Route("api/admin/users")]
    [Authorize(Roles = "Admin")]
    public class AdminUsersController : ControllerBase
    {
        private static readonly ExcelColumn[] Columns =
        {
            new("Name", true, "Full name of the person.", "Asha Sharma"),
            new("Email", true, "Used to sign in on the Academy site.", "asha@example.com"),
            new("Mobile", false, "Mobile number.", "9876543210")
        };

        private readonly AppDbContext _context;
        private readonly IBackgroundJobClient _jobs;

        public AdminUsersController(AppDbContext context, IBackgroundJobClient jobs)
        {
            _context = context;
            _jobs = jobs;
        }

        public record NewUserRequest(string? Name, string? Email, string? Mobile, bool SendEmail = true);

        [HttpPost]
        public async Task<IActionResult> Create(NewUserRequest request)
        {
            var problem = AdminUserRules.Check(request.Name, request.Email, request.Mobile);
            if (problem != null) return BadRequest(new { message = problem });

            var email = AdminUserRules.Email(request.Email);
            using var hold = await AdminSaveLock.EnterAsync();
            if (await _context.tb_Users.AnyAsync(u => u.Email == email))
                return Conflict(new { message = "Email already registered." });

            var user = AdminUserRules.NewUser(request.Name!, email, request.Mobile);
            _context.tb_Users.Add(user);
            await _context.SaveChangesAsync();

            if (request.SendEmail) QueueWelcome(user.Email, user.Name);

            return Ok(new { userId = user.UserId, message = "User added." });
        }

        [HttpGet("template")]
        public IActionResult Template() => File(
            ExcelSheet.Template("Users", Columns, "Nothing is saved until every row is correct.",
                "Each email and mobile number must be new, and used only once in the file."),
            ExcelSheet.ContentType, "users-template.xlsx");

        /// <summary>
        /// Every row is checked first. If any row has a problem nothing is saved; otherwise all rows are saved
        /// together. dryRun=true only checks the file.
        /// </summary>
        [HttpPost("import")]
        [RequestSizeLimit(ExcelSheet.MaxBytes + 64 * 1024)]
        public async Task<IActionResult> Import(IFormFile? file, [FromQuery] bool dryRun = true, [FromForm] bool sendEmail = true)
        {
            var (rows, error) = ExcelSheet.Read(file, Columns);
            if (error != null) return BadRequest(new { message = error });

            // A real import holds the lock from the checks until the rows are saved.
            using var hold = dryRun ? null : await AdminSaveLock.EnterAsync();

            var emails = rows.Select(r => AdminUserRules.Email(r["Email"])).Distinct().ToList();
            var registered = (await _context.tb_Users.Where(u => emails.Contains(u.Email)).Select(u => u.Email).ToListAsync())
                .Select(AdminUserRules.Email)
                .ToHashSet();
            var registeredMobiles = (await _context.tb_Users.Select(u => u.Mobile).ToListAsync())
                .Select(AdminUserRules.MobileKey)
                .Where(m => m.Length > 0)
                .ToHashSet();

            var sameEmail = AdminUserRules.Repeated(rows.Select(r => (r.Number, AdminUserRules.Email(r["Email"]))));
            var sameMobile = AdminUserRules.Repeated(rows.Select(r => (r.Number, AdminUserRules.MobileKey(r["Mobile"]))));

            var report = new ImportReport { DryRun = dryRun };
            foreach (var row in rows)
            {
                var result = new ImportRowResult { Row = row.Number, Name = row["Name"], Email = AdminUserRules.Email(row["Email"]) };
                report.Rows.Add(result);

                var problems = new List<string>();
                var invalid = AdminUserRules.Check(row["Name"], row["Email"], row["Mobile"]);
                if (invalid != null) problems.Add(invalid);

                var emailRepeated = sameEmail.TryGetValue(result.Email, out var emailRows);
                var emailTaken = registered.Contains(result.Email);
                if (emailRepeated) problems.Add($"Duplicate email in rows {emailRows}.");
                if (emailTaken) problems.Add("Email already registered.");
                if (emailRepeated || emailTaken) report.DuplicateEmails++;

                var mobile = AdminUserRules.MobileKey(row["Mobile"]);
                var mobileRepeated = sameMobile.TryGetValue(mobile, out var mobileRows);
                var mobileTaken = registeredMobiles.Contains(mobile);
                if (mobileRepeated) problems.Add($"Duplicate mobile number in rows {mobileRows}.");
                if (mobileTaken) problems.Add("Mobile number already registered.");
                if (mobileRepeated || mobileTaken) report.DuplicateMobiles++;

                (result.Status, result.Message) = problems.Count > 0
                    ? ("failed", string.Join(" ", problems))
                    : ("ready", "Will be added.");
            }

            if (dryRun || report.Failed > 0) return Ok(report);

            // One save: all the rows are stored, or none.
            var users = rows.Select(r => AdminUserRules.NewUser(r["Name"], r["Email"], r["Mobile"])).ToList();
            _context.tb_Users.AddRange(users);
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                _context.ChangeTracker.Clear();
                foreach (var result in report.Rows) (result.Status, result.Message) = ("failed", "Could not be saved.");
                return Ok(report);
            }

            foreach (var result in report.Rows) (result.Status, result.Message) = ("created", "User added.");
            if (sendEmail)
                foreach (var user in users) QueueWelcome(user.Email, user.Name);

            return Ok(report);
        }

        // Sent in the background, so a large file does not keep the Admin waiting.
        private void QueueWelcome(string email, string name) =>
            _jobs.Enqueue<IEmail_Services>(mail => mail.SendRegistrationSuccessEmailAsync(email, name));
    }
}
