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
        string? PaymentDate,
        string? State = null);

    /// <summary>
    /// Records a purchase an Admin took outside the website: the same order, order courses and payment
    /// rows as the Academy checkout, already marked as paid and approved. The buyer must already be in tb_Users.
    /// </summary>
    public class AdminPurchaseService
    {
        private static readonly string[] DateFormats = { "yyyy-MM-dd", "d-M-yyyy", "d/M/yyyy" };

        private readonly AppDbContext _context;
        private readonly IBackgroundJobClient _jobs;

        // What earlier rows of the same file have planned, so a check of the file matches the real import.
        private readonly HashSet<(string Email, int CourseId)> _plannedCourses = new();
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

            // The buyer is checked first: a course is never added for an email that is not registered.
            var user = await _context.tb_Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == email);
            if (user == null) return Fail("This email is not registered. Add the user in User Management first.");
            result.Name = user.Name;

            // A mobile number is optional. One that is given must be exactly 10 digits and belong to the same
            // registered user as the email.
            var mobileProblem = AdminUserRules.CheckMobile(input.Mobile, required: false);
            if (mobileProblem != null) return Fail(mobileProblem);
            var mobileKey = AdminUserRules.MobileKey(input.Mobile);
            if (!string.IsNullOrWhiteSpace(input.Mobile) && AdminUserRules.MobileKey(user.Mobile) != mobileKey)
            {
                var registeredElsewhere = await _context.tb_Users.AsNoTracking()
                    .AnyAsync(u => u.Mobile != null && u.Mobile.Replace(" ", "").Replace("-", "").EndsWith(mobileKey));
                return Fail(registeredElsewhere
                    ? "This mobile number belongs to a different user than this email."
                    : "This mobile number is not registered.");
            }

            var state = IndianStates.Match(input.State);
            if (state == null)
                return Fail(string.IsNullOrWhiteSpace(input.State) ? "State is required." : "State is not valid. Use the name of a State or Union Territory, for example Maharashtra.");

            if (codes.Count == 0) return Fail("Course code is required.");

            var courses = new List<Course>();
            foreach (var code in codes)
            {
                var course = _courses.FirstOrDefault(c => string.Equals(c.CourseCode, code, StringComparison.OrdinalIgnoreCase));
                if (course == null) return Fail($"Course '{code}' was not found or is not active.");
                courses.Add(course);
            }
            result.Course = string.Join(", ", courses.Select(c => c.CourseCode));

            // Already bought, or already waiting for payment
            var ids = courses.Select(c => c.CourseID).ToList();
            if (ids.Any(id => _plannedCourses.Contains((email, id))))
                return Skip("The same purchase appears earlier in this file.");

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

            // Amount: what the Admin typed. Left empty, it is the website's price with GST.
            var perPerson = courses.Sum(c => CoursePricing.EffectivePrice(c.Price));
            var discount = CoursePricing.CourseDiscount(CoursePricing.IsSpaStudent(email), courses.Count);
            var taxable = Math.Max(0, perPerson - discount);
            var gst = Math.Round(taxable * CoursePricing.GstPercent / 100, 2, MidpointRounding.AwayFromZero);
            var total = Math.Round(taxable + gst, 2, MidpointRounding.AwayFromZero);

            if (!string.IsNullOrWhiteSpace(input.Amount))
            {
                if (!decimal.TryParse(input.Amount.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var entered) || entered < 0 || entered > 10_000_000)
                    return Fail("Amount is not a valid number.");
                total = Math.Round(entered, 2, MidpointRounding.AwayFromZero);
            }
            result.Amount = total;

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
            if (reference.Length > 0) _plannedReferences.Add(reference);

            if (dryRun)
            {
                (result.Status, result.Message) = ("ready", "Will be added.");
                return result;
            }

            var paymentId = 0;
            try
            {
                // All rows of one purchase are saved together or not at all.
                await _context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
                {
                    _context.ChangeTracker.Clear();
                    await using var transaction = await _context.Database.BeginTransactionAsync();

                    var order = new Order
                    {
                        PayerUserId = user.UserId,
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
                        State = state,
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
                _jobs.Enqueue<Ecoex_Academy_Api.Services.Mailing.MailJobs>(job => job.PaymentApproved(paymentId, null));
            }

            result.PaymentId = paymentId;
            (result.Status, result.Message) = ("created", "Purchase added.");
            return result;
        }
    }
}
