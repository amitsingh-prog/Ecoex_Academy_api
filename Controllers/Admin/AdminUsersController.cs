using Ecoex_Academy_Api.Services.Access;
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
            new("Mobile", true, "Mobile number, exactly 10 digits.", "9876543210")
        };

        private readonly AppDbContext _context;
        private readonly IBackgroundJobClient _jobs;

        public AdminUsersController(AppDbContext context, IBackgroundJobClient jobs)
        {
            _context = context;
            _jobs = jobs;
        }

        public record NewUserRequest(string? Name, string? Email, string? Mobile, bool SendEmail = true);
        public record EditUserRequest(string? Name, string? Email, string? Mobile);

        [Permit("users.add")]
        [HttpPost]
        public async Task<IActionResult> Create(NewUserRequest request)
        {
            var problem = AdminUserRules.Check(request.Name, request.Email, request.Mobile);
            if (problem != null) return BadRequest(new { message = problem });

            var email = AdminUserRules.Email(request.Email);
            if (request.SendEmail && !HttpContext.Access().Can("users.send"))
                return PermissionFilter.Refused("You do not have permission to send the welcome email.");

            using var hold = await AdminSaveLock.EnterAsync();
            if (await _context.tb_Users.AnyAsync(u => u.Email == email))
                return Conflict(new { message = "Email already registered." });

            var user = AdminUserRules.NewUser(request.Name!, email, request.Mobile);
            _context.tb_Users.Add(user);
            await _context.SaveChangesAsync();

            if (request.SendEmail) QueueWelcome(user.Email, user.Name);

            return Ok(new { userId = user.UserId, message = "User added." });
        }

        /// <summary>Changes a user's name, email or mobile number. The same rules as adding apply to what changes.</summary>
        [Permit("users.edit")]
        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, EditUserRequest request)
        {
            using var hold = await AdminSaveLock.EnterAsync();

            var user = await _context.tb_Users.FirstOrDefaultAsync(u => u.UserId == id);
            if (user == null) return NotFound(new { message = "User not found." });

            var name = (request.Name ?? "").Trim();
            var email = AdminUserRules.Email(request.Email);
            var mobile = AdminUserRules.Digits(request.Mobile);

            var emailChanged = !string.Equals(email, user.Email?.Trim(), StringComparison.OrdinalIgnoreCase);
            var mobileChanged = mobile != AdminUserRules.Digits(user.Mobile);

            // Only what is being changed is checked, so an older record with an odd mobile format can still get a new name.
            var problem = AdminUserRules.Check(name, email, mobileChanged ? mobile : null, mobileRequired: false);
            if (problem != null) return BadRequest(new { message = problem });

            if (emailChanged)
            {
                if (string.Equals(user.AuthProvider, "Google", StringComparison.OrdinalIgnoreCase))
                    return BadRequest(new { message = "This user signs in with Google, so the email cannot be changed." });
                if (await _context.tb_Users.AnyAsync(u => u.UserId != id && u.Email == email))
                    return Conflict(new { message = "Email already registered." });
            }

            if (mobileChanged && mobile.Length > 0)
            {
                var key = AdminUserRules.MobileKey(mobile);
                if (await _context.tb_Users.AnyAsync(u => u.UserId != id && u.Mobile != null && u.Mobile.Replace(" ", "").Replace("-", "").EndsWith(key)))
                    return Conflict(new { message = "Mobile number already registered." });
            }

            user.Name = name;
            if (emailChanged) user.Email = email;
            if (mobileChanged) user.Mobile = mobile;
            await _context.SaveChangesAsync();

            return Ok(new { userId = user.UserId, message = "User saved." });
        }

        /// <summary>
        /// Deletes a user who has no history. A user with purchases, enrollments, group membership, sessions or sent emails
        /// is kept, so no records are lost or left pointing at nobody.
        /// </summary>
        [Permit("users.delete")]
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id)
        {
            using var hold = await AdminSaveLock.EnterAsync();

            var user = await _context.tb_Users.FirstOrDefaultAsync(u => u.UserId == id);
            if (user == null) return NotFound(new { message = "User not found." });

            var used = new List<string>();
            if (await _context.tb_Orders.AnyAsync(o => o.PayerUserId == id)) used.Add("purchases");
            if (await _context.tb_Enrollments.AnyAsync(e => e.UserId == id)) used.Add("enrollments");
            if (await _context.tb_RegistrationGroupMembers.AnyAsync(m => m.MemberUserId == id || m.PrimaryUserId == id)) used.Add("group registrations");
            if (await _context.tb_SessionParticipant.AnyAsync(p => p.UserID == id)) used.Add("session records");
            if (await _context.tb_ZoomAccess.AnyAsync(z => z.UserId == id)) used.Add("Zoom access");
            if (await _context.tb_RecordingAccess.AnyAsync(r => r.UserId == id)) used.Add("recording access");
            if (await _context.tb_EmailDispatches.AnyAsync(d => d.UserId == id)) used.Add("sent emails");

            if (used.Count > 0)
                return Conflict(new { message = $"This user has {string.Join(", ", used)}, so it cannot be deleted. Deleting would lose that history." });

            // The courses they asked about go with them (the database removes those rows).
            var interests = await _context.UserInterestedCourses.AsNoTracking().Where(i => i.UserId == id).ToListAsync();
            RecycleBin.Keep(_context, RecycleBin.User, id, $"{user.Name} ({user.Email})", HttpContext.Access().Email,
                new object[] { user }.Concat(interests));
            _context.tb_Users.Remove(user);
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                _context.ChangeTracker.Clear();
                return Conflict(new { message = "This user is used by other records, so it cannot be deleted." });
            }

            return Ok(new { message = "User moved to the Recycle Bin." });
        }

        [Permit("users.add")]
        [HttpGet("template")]
        public IActionResult Template() => File(
            ExcelSheet.Template("Users", Columns, "Nothing is saved until every row is correct.",
                "Each email and mobile number must be new, and used only once in the file. The mobile number must be exactly 10 digits."),
            ExcelSheet.ContentType, "users-template.xlsx");

        /// <summary>
        /// Every row is checked first. If any row has a problem nothing is saved; otherwise all rows are saved
        /// together. dryRun=true only checks the file.
        /// </summary>
        [Permit("users.add")]
        [HttpPost("import")]
        [RequestSizeLimit(ExcelSheet.MaxBytes + 64 * 1024)]
        public async Task<IActionResult> Import(IFormFile? file, [FromQuery] bool dryRun = true, [FromForm] bool sendEmail = true)
        {
            if (!dryRun && sendEmail && !HttpContext.Access().Can("users.send"))
                return PermissionFilter.Refused("You do not have permission to send the welcome email.");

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
                var invalid = AdminUserRules.Check(row["Name"], row["Email"], row["Mobile"], mobileRequired: true);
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
            _jobs.Enqueue<Ecoex_Academy_Api.Services.Mailing.MailJobs>(job => job.Welcome(email, name));
    }
}
