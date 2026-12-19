using Ecoeex_Academy_Api.Data;
using Ecoeex_Academy_Api.Model;
using Ecoex_Academy_Api.Services.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Ecoex_Academy_Api.Controllers.Admin
{
    [ApiController]
    [Route("api/admin/sessions")]
    [Authorize(Roles = "Admin")]
    public class AdminSessionsController : ControllerBase
    {
        private const int PageSize = 20;

        private readonly AppDbContext _context;
        private readonly SessionMailer _mailer;

        public AdminSessionsController(AppDbContext context, SessionMailer mailer)
        {
            _context = context;
            _mailer = mailer;
        }

        /// <summary>StartAt and EndAt are India time, exactly as printed in the email.</summary>
        public record SessionRequest(
            int CourseId, string? Title, DateTime? StartAt, DateTime? EndAt,
            string? ZoomLink, string? MeetingId, string? Passcode, string? ChatLink, bool IsActive = true);

        private string AdminEmail => User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name ?? "Admin";

        [HttpGet]
        public async Task<IActionResult> List([FromQuery] int page = 1, [FromQuery] int? courseId = null)
        {
            var query = _context.tb_CourseSessions.AsNoTracking().Include(s => s.Course)
                .Where(s => courseId == null || s.CourseID == courseId);
            var total = await query.CountAsync();
            var sessions = await query
                .OrderByDescending(s => s.StartAt).ThenByDescending(s => s.SessionId)
                .Skip((Math.Max(1, page) - 1) * PageSize).Take(PageSize)
                .ToListAsync();

            var items = new List<object>();
            foreach (var s in sessions)
                items.Add(await ViewAsync(s));

            return Ok(new { items, total, pageSize = PageSize });
        }

        /// <summary>The course's next switched-on session that has not ended: the one "send to all" uses.</summary>
        [HttpGet("upcoming")]
        public async Task<IActionResult> Upcoming([FromQuery] int courseId)
        {
            var session = await _context.UpcomingSessionAsync(courseId);
            return Ok(new { session = session == null ? null : await ViewAsync(session) });
        }

        private async Task<object> ViewAsync(CourseSession s) => new
        {
            s.SessionId,
            courseId = s.CourseID,
            courseCode = s.Course!.CourseCode,
            courseName = s.Course.Name,
            s.Title,
            s.StartAt,
            s.EndAt,
            s.ZoomLink,
            s.MeetingId,
            s.Passcode,
            s.ChatLink,
            s.IsActive,
            paidUsers = await _context.PaidUsers(s.CourseID).CountAsync(),
            zoomSent = await _context.tb_EmailDispatches.CountAsync(d =>
                d.SessionId == s.SessionId && d.MailType == SessionMailer.Zoom && d.Status == "Sent")
        };

        /// <summary>How many users have paid for each active course.</summary>
        [HttpGet("paid-users/courses")]
        public async Task<IActionResult> PaidCounts()
        {
            var courses = await _context.tb_Courses.AsNoTracking()
                .Where(c => c.IsActive).OrderBy(c => c.CourseCode)
                .Select(c => new { c.CourseID, c.CourseCode, c.Name })
                .ToListAsync();

            var counts = new List<object>();
            foreach (var c in courses)
            {
                var paidUsers = await _context.PaidUsers(c.CourseID).CountAsync();
                counts.Add(new { courseId = c.CourseID, courseCode = c.CourseCode, name = c.Name, paidUsers });
            }

            return Ok(counts);
        }

        /// <summary>
        /// Everyone with a paid order, newest first: the person who paid and, on a group order, its members.
        /// The amount belongs to the order, so it is shown only against the person who paid.
        /// </summary>
        [HttpGet("paid-users")]
        public async Task<IActionResult> PaidUserList([FromQuery] int page = 1, [FromQuery] int? courseId = null)
        {
            var paid = _context.tb_Orders.AsNoTracking().Where(o => o.Status == "Paid" &&
                (courseId == null || o.OrderCourses.Any(c => c.CourseID == courseId)));
            var buyers =
                from o in paid
                join u in _context.tb_Users on o.PayerUserId equals u.UserId
                select new { o.OrderId, u.UserId, u.Name, u.Email, u.Mobile, IsPayer = true };
            var members =
                from o in paid
                join m in _context.tb_RegistrationGroupMembers on o.GroupId equals (int?)m.GroupId
                join u in _context.tb_Users on m.MemberUserId equals u.UserId
                where m.MemberUserId != o.PayerUserId
                select new { o.OrderId, u.UserId, u.Name, u.Email, u.Mobile, IsPayer = false };
            var everyone = buyers.Union(members);

            var total = await everyone.CountAsync();
            var rows = await everyone
                .OrderByDescending(r => r.OrderId).ThenByDescending(r => r.IsPayer).ThenBy(r => r.UserId)
                .Skip((Math.Max(1, page) - 1) * PageSize).Take(PageSize)
                .ToListAsync();

            var ids = rows.Select(r => r.OrderId).Distinct().ToList();
            var orders = await paid.Where(o => ids.Contains(o.OrderId))
                .Select(o => new
                {
                    o.OrderId,
                    o.TotalAmount,
                    Payer = o.PayerUser.Name,
                    Courses = o.OrderCourses.Select(c => c.Course.Name).ToList()
                })
                .ToDictionaryAsync(o => o.OrderId);

            return Ok(new
            {
                total,
                pageSize = PageSize,
                items = rows.Select(r => new
                {
                    r.OrderId,
                    r.UserId,
                    r.Name,
                    r.Email,
                    r.Mobile,
                    courses = string.Join(", ", orders[r.OrderId].Courses),
                    amount = r.IsPayer ? orders[r.OrderId].TotalAmount : (decimal?)null,
                    paidBy = r.IsPayer ? null : orders[r.OrderId].Payer
                })
            });
        }

        [HttpPost]
        public async Task<IActionResult> Create(SessionRequest request)
        {
            var problem = await CheckAsync(request);
            if (problem != null) return BadRequest(new { message = problem });

            using var hold = await AdminSaveLock.EnterAsync();
            if (await IsCopyAsync(request, 0)) return Conflict(new { message = SameSession });

            var session = new CourseSession { CreatedBy = AdminEmail, CreatedAt = DateTime.UtcNow };
            Apply(session, request);
            _context.tb_CourseSessions.Add(session);
            await _context.SaveChangesAsync();

            return Ok(new { session.SessionId, message = "Session saved." });
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, SessionRequest request)
        {
            var session = await _context.tb_CourseSessions.FindAsync(id);
            if (session == null) return NotFound(new { message = "Session not found." });

            var problem = await CheckAsync(request);
            if (problem != null) return BadRequest(new { message = problem });
            if (request.CourseId != session.CourseID &&
                await _context.tb_EmailDispatches.AnyAsync(d => d.SessionId == id))
                return BadRequest(new { message = "Emails were already sent for this session, so its course cannot change." });

            using var hold = await AdminSaveLock.EnterAsync();
            if (await IsCopyAsync(request, id)) return Conflict(new { message = SameSession });

            Apply(session, request);
            (session.UpdatedBy, session.UpdatedAt) = (AdminEmail, DateTime.UtcNow);
            await _context.SaveChangesAsync();

            return Ok(new { session.SessionId, message = "Session saved." });
        }

        /// <summary>Paid users of the session's course, with what has been sent to each.</summary>
        [HttpGet("{id:int}/recipients")]
        public async Task<IActionResult> Recipients(int id)
        {
            var session = await _context.tb_CourseSessions.AsNoTracking().FirstOrDefaultAsync(s => s.SessionId == id);
            if (session == null) return NotFound(new { message = "Session not found." });

            var users = await _context.PaidUsers(session.CourseID)
                .OrderBy(u => u.Name)
                .Select(u => new { u.UserId, u.Name, u.Email })
                .ToListAsync();
            var zoom = await _context.tb_EmailDispatches.AsNoTracking()
                .Where(d => d.SessionId == id && d.MailType == SessionMailer.Zoom)
                .ToDictionaryAsync(d => d.UserId);

            return Ok(users.Select(u =>
            {
                var sent = zoom.GetValueOrDefault(u.UserId);
                return new
                {
                    u.UserId,
                    u.Name,
                    u.Email,
                    zoomStatus = sent?.Status,
                    zoomSentAt = sent?.SentAt == null ? (DateTime?)null : DateTime.SpecifyKind(sent.SentAt.Value, DateTimeKind.Utc),
                    response = sent?.Status == "Failed" ? sent.Response : null
                };
            }));
        }

        [HttpPost("{id:int}/send-zoom")]
        public async Task<IActionResult> SendZoom(int id, [FromQuery] bool resend = false)
        {
            var session = await _context.tb_CourseSessions.AsNoTracking().FirstOrDefaultAsync(s => s.SessionId == id);
            if (session == null) return NotFound(new { message = "Session not found." });
            if (!session.IsActive) return BadRequest(new { message = "This session is switched off." });
            if (session.EndAt < SessionText.NowInIndia()) return BadRequest(new { message = "This session has already ended." });

            var (queued, skipped) = await _mailer.QueueZoomAsync(id, session.CourseID, resend);
            var message = queued == 0 && skipped == 0
                ? "No user has a paid order for this course."
                : $"{queued} email(s) are being sent, {skipped} skipped because already sent or waiting.";

            return Ok(new { queued, skipped, message });
        }

        private const string SameSession = "A session for this course with this start time already exists.";

        private Task<bool> IsCopyAsync(SessionRequest r, int ownId)
        {
            var start = DateTime.SpecifyKind(r.StartAt!.Value, DateTimeKind.Unspecified);
            return _context.tb_CourseSessions.AnyAsync(s => s.SessionId != ownId && s.CourseID == r.CourseId && s.StartAt == start);
        }

        private async Task<string?> CheckAsync(SessionRequest r)
        {
            if (!await _context.tb_Courses.AnyAsync(c => c.CourseID == r.CourseId)) return "Please select a course.";
            if (string.IsNullOrWhiteSpace(r.Title) || r.Title.Trim().Length > 200) return "Title is required (200 characters at most).";
            if (r.StartAt == null || r.EndAt == null) return "Start and end date and time are required.";
            if (r.EndAt <= r.StartAt) return "End must be after start.";
            if (!IsWebLink(r.ZoomLink)) return "Zoom link must be a full https:// address.";
            if (string.IsNullOrWhiteSpace(r.MeetingId) || r.MeetingId.Trim().Length > 50) return "Meeting ID is required (50 characters at most).";
            if (string.IsNullOrWhiteSpace(r.Passcode) || r.Passcode.Trim().Length > 100) return "Passcode is required (100 characters at most).";
            if (!string.IsNullOrWhiteSpace(r.ChatLink) && !IsWebLink(r.ChatLink)) return "Meeting chat link must be a full https:// address.";
            return null;
        }

        private static bool IsWebLink(string? value) =>
            value != null && value.Trim().Length <= 1000 &&
            Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

        private static void Apply(CourseSession session, SessionRequest r)
        {
            session.CourseID = r.CourseId;
            session.Title = r.Title!.Trim();
            session.StartAt = DateTime.SpecifyKind(r.StartAt!.Value, DateTimeKind.Unspecified);
            session.EndAt = DateTime.SpecifyKind(r.EndAt!.Value, DateTimeKind.Unspecified);
            session.ZoomLink = r.ZoomLink!.Trim();
            session.MeetingId = r.MeetingId!.Trim();
            session.Passcode = r.Passcode!.Trim();
            session.ChatLink = string.IsNullOrWhiteSpace(r.ChatLink) ? null : r.ChatLink.Trim();
            session.IsActive = r.IsActive;
        }
    }
}
