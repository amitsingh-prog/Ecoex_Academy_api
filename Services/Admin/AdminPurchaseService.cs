using Ecoeex_Academy_Api.Data;
using Ecoeex_Academy_Api.Model;
using Ecoeex_Academy_Api.Services;
using Ecoex_Academy_Api.Services.Academy;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Ecoex_Academy_Api.Services.Admin
{
    public record PurchaseInput(
        string? Email,
        string? Name,
        string? Mobile,
        IReadOnlyList<string> CourseCodes,
        string? Amount,
        string? PaymentReference,
        string? PaymentDate);

    /// <summary>
    /// Records a purchase an Admin took outside the website: the same order, order courses and payment
    /// rows as the Academy checkout, already marked as paid and approved.
    /// </summary>
    public class AdminPurchaseService
    {
        private static readonly string[] DateFormats = { "yyyy-MM-dd", "d-M-yyyy", "d/M/yyyy" };

        private readonly AppDbContext _context;
        private readonly IBackgroundJobClient _jobs;

        // What earlier rows of the same file have planned, so a check of the file matches the real import.
        private readonly HashSet<(string Email, int CourseId)> _plannedCourses = new();
        private readonly HashSet<string> _plannedUsers = new();
        private readonly HashSet<string> _plannedReferences = new(StringComparer.OrdinalIgnoreCase);
        private List<Course>? _courses;

        public AdminPurchaseService(AppDbContext context, IBackgroundJobClient jobs)
        {
            _context = context;
            _jobs = jobs;
        }

        /// <summary>Starts again, after a whole file was checked and before it is saved.</summary>
        public void ForgetPlanned()
        {
            _plannedCourses.Clear();
            _plannedUsers.Clear();
            _plannedReferences.Clear();
        }

        /// <param name="locked">The caller already holds AdminSaveLock.</param>
        public async Task<ImportRowResult> AddAsync(PurchaseInput input, string adminEmail, bool dryRun, bool sendEmail, bool locked = false)
        {
            var email = AdminUserRules.Email(input.Email);
            var result = new ImportRowResult { Email = email, Name = input.Name?.Trim() ?? "" };

            ImportRowResult Fail(string message) { (result.Status, result.Message) = ("failed", message); return result; }
            ImportRowResult Skip(string message) { (result.Status, result.Message) = ("skipped", message); return result; }

            if (email.Length == 0) return Fail("Email is required.");

            // Held from the "already bought" check until the order is saved.
            using var hold = dryRun || locked ? null : await AdminSaveLock.EnterAsync();

            // Courses
            _courses ??= await _context.tb_Courses.AsNoTracking().Where(c => c.IsActive).ToListAsync();
            var codes = input.CourseCodes.Select(c => c.Trim()).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            result.Course = string.Join(", ", codes);
            if (codes.Count == 0) return Fail("Course code is required.");

            var courses = new List<Course>();
            foreach (var code in codes)
            {
                var course = _courses.FirstOrDefault(c => string.Equals(c.CourseCode, code, StringComparison.OrdinalIgnoreCase));
                if (course == null) return Fail($"Course '{code}' was not found or is not active.");
                courses.Add(course);
            }
            result.Course = string.Join(", ", courses.Select(c => c.CourseCode));

            // User: an unknown email is added at once, without OTP.
            var user = await _context.tb_Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == email);
            var isNew = user == null && !_plannedUsers.Contains(email);
            if (isNew)
            {
                var problem = AdminUserRules.Check(input.Name, email, input.Mobile);
                if (problem != null) return Fail("New user: " + problem);
            }
            result.Name = user?.Name ?? result.Name;

            // Already bought, or already waiting for payment
            var ids = courses.Select(c => c.CourseID).ToList();
            if (ids.Any(id => _plannedCourses.Contains((email, id))))
                return Skip("The same purchase appears earlier in this file.");

            if (user != null)
            {
                var existing = await _context.tb_Orders
                    .Where(o => (o.Status == "Paid" || o.Status == "Pending") &&
                                o.OrderCourses.Any(c => ids.Contains(c.CourseID)) &&
                                (o.PayerUserId == user.UserId ||
                                 (o.Status == "Paid" && o.GroupId != null &&
                                  _context.tb_RegistrationGroupMembers.Any(m => m.GroupId == o.GroupId && m.MemberUserId == user.UserId))))
                    .Select(o => o.Status)
                    .ToListAsync();

                if (existing.Contains("Paid")) return Skip("Already purchased.");
                if (existing.Count > 0) return Skip("A pending order already exists for this course. Review it in Payment Approvals.");
            }

            // Amount: the website's price with GST, unless the Admin typed what was actually paid.
            var perPerson = courses.Sum(c => CoursePricing.EffectivePrice(c.Price));
            var discount = CoursePricing.CourseDiscount(CoursePricing.IsSpaStudent(email), courses.Count);
            var taxable = Math.Max(0, perPerson - discount);
            var total = taxable + taxable * CoursePricing.GstPercent / 100;

            if (!string.IsNullOrWhiteSpace(input.Amount))
            {
                if (!decimal.TryParse(input.Amount.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out total) || total < 0 || total > 10_000_000)
                    return Fail("Amount is not a valid number.");
            }
            result.Amount = Math.Round(total, 2);

            var reference = input.PaymentReference?.Trim() ?? "";
            if (reference.Length > 0)
            {
                if (!Regex.IsMatch(reference, "^[A-Za-z0-9]{6,50}$"))
                    return Fail("Payment reference must be 6 to 50 letters or numbers.");
                if (_plannedReferences.Contains(reference) || await _context.tb_Payments.AnyAsync(p => p.Utr == reference))
                    return Fail("This UTR / Transaction ID has already been submitted.");
            }

            var paidOn = DateTime.UtcNow;
            if (!string.IsNullOrWhiteSpace(input.PaymentDate))
            {
                if (!DateTime.TryParseExact(input.PaymentDate.Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out paidOn))
                    return Fail("Payment date must be like 25-12-2026.");
                if (paidOn.Date > DateTime.Today)
                    return Fail("Payment date cannot be in the future.");
            }

            foreach (var id in ids) _plannedCourses.Add((email, id));
            if (user == null) _plannedUsers.Add(email);
            if (reference.Length > 0) _plannedReferences.Add(reference);

            var who = user == null && isNew ? " for a new user" : "";
            if (dryRun)
            {
                (result.Status, result.Message) = ("ready", $"Will be added{who}.");
                return result;
            }

            User? created = null;
            var paymentId = 0;
            try
            {
                // All rows of one purchase are saved together or not at all.
                await _context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
                {
                    _context.ChangeTracker.Clear();
                    await using var transaction = await _context.Database.BeginTransactionAsync();

                    var payer = await _context.tb_Users.FirstOrDefaultAsync(u => u.Email == email);
                    created = null;
                    if (payer == null)
                    {
                        payer = created = AdminUserRules.NewUser(input.Name!, email, input.Mobile);
                        _context.tb_Users.Add(payer);
                        await _context.SaveChangesAsync();
                    }

                    var order = new Order
                    {
                        PayerUserId = payer.UserId,
                        OrderType = "Individual",
                        GroupSizeAtPurchase = 1,
                        PerPersonAmount = perPerson,
                        DiscountPercentApplied = 0,
                        TotalAmount = total,
                        Status = "Paid",
                        CreatedAt = DateTime.Now
                    };
                    _context.tb_Orders.Add(order);
                    await _context.SaveChangesAsync();

                    foreach (var id in ids)
                        _context.tb_OrderCourses.Add(new OrderCourse { OrderId = order.OrderId, CourseID = id });

                    var payment = new Payment
                    {
                        OrderId = order.OrderId,
                        Utr = reference.Length > 0 ? reference : $"ADMIN-{DateTime.Now:yyyyMMdd}-{order.OrderId}",
                        Status = "Approved",
                        SubmittedAt = paidOn,
                        ReviewedByAdminEmail = adminEmail,
                        ReviewedAt = DateTime.UtcNow,
                        State = "",
                        PaymentImage = ""
                    };
                    _context.tb_Payments.Add(payment);
                    await _context.SaveChangesAsync();

                    await transaction.CommitAsync();
                    paymentId = payment.PaymentId;
                });
            }
            catch (DbUpdateException)
            {
                _context.ChangeTracker.Clear();
                return Fail("Could not be saved.");
            }

            if (sendEmail)
            {
                if (created != null)
                {
                    var (to, name) = (created.Email, created.Name);
                    _jobs.Enqueue<IEmail_Services>(mail => mail.SendRegistrationSuccessEmailAsync(to, name));
                }
                _jobs.Enqueue<IEmail_Services>(mail => mail.SendPaymentApprovedEmailAsync(paymentId));
            }

            (result.Status, result.Message) = ("created", created != null ? "User and purchase added." : "Purchase added.");
            return result;
        }
    }
}
