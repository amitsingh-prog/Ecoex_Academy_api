using Ecoex_Academy_Api.Services.Access;
using Ecoeex_Academy_Api.Data;
using Ecoeex_Academy_Api.Model;
using Ecoex_Academy_Api.Enums;
using Ecoex_Academy_Api.Services.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Ecoex_Academy_Api.Controllers.Admin
{
    [ApiController]
    [Route("api/admin/sessions")]
    [Permit("sessions.view")]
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
        public async Task<IActionResult> PaidUserList([FromQuery] int page = 1, [FromQuery] int? courseId = null,
            [FromQuery] string? search = null, [FromQuery] string? zoom = null, [FromQuery] string? reminder = null)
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

            // Search and filters are applied before counting and paging.
            var text = search?.Trim();
            if (!string.IsNullOrEmpty(text))
                everyone = everyone.Where(r => r.Name.Contains(text) || r.Email.Contains(text) || (r.Mobile != null && r.Mobile.Contains(text)));

            var orderCourses = _context.tb_OrderCourses.Where(c => courseId == null || c.CourseID == courseId);
            if (zoom is "sent" or "notsent")
            {
                var wanted = zoom == "sent";
                everyone = everyone.Where(r => (
                    _context.tb_SessionParticipant.Any(p => p.UserID == r.UserId && p.ZoomEmailStatus == ZoomEmailStatus.Sent &&
                        orderCourses.Any(c => c.OrderId == r.OrderId && c.CourseID == p.CourseID)) ||
                    _context.tb_EmailDispatches.Any(d => d.UserId == r.UserId && d.MailType == SessionMailer.Zoom && d.Status == "Sent" &&
                        _context.tb_CourseSessions.Any(s => (int?)s.SessionId == d.SessionId &&
                            orderCourses.Any(c => c.OrderId == r.OrderId && c.CourseID == s.CourseID)))) == wanted);
            }
            if (reminder is "sent" or "notsent")
            {
                var wanted = reminder == "sent";
                everyone = everyone.Where(r => _context.tb_joining_reminder.Any(j => j.ReminderEmailStatus == ZoomEmailStatus.Sent &&
                    _context.tb_SessionParticipant.Any(p => p.Id == j.SessionParticipantID && p.UserID == r.UserId &&
                        orderCourses.Any(c => c.OrderId == r.OrderId && c.CourseID == p.CourseID))) == wanted);
            }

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
                    Courses = o.OrderCourses.Select(c => new { c.CourseID, c.Course.Name }).ToList()
                })
                .ToDictionaryAsync(o => o.OrderId);

            // What has been sent to the people on this page. Every Zoom send, old or new, is kept on the
            // participant row; the Sessions page keeps it in tb_EmailDispatches too.
            var userIds = rows.Select(r => r.UserId).Distinct().ToList();
            var participants = await _context.tb_SessionParticipant.AsNoTracking()
                .Where(p => userIds.Contains(p.UserID))
                .Select(p => new { p.Id, p.UserID, p.CourseID, p.ZoomEmailStatus, p.ZoomEmailSentAt })
                .ToListAsync();
            var dispatched = await (
                from d in _context.tb_EmailDispatches
                join s in _context.tb_CourseSessions on d.SessionId equals (int?)s.SessionId
                where d.MailType == SessionMailer.Zoom && d.Status == "Sent" && userIds.Contains(d.UserId)
                select new { d.UserId, s.CourseID, d.SentAt }).ToListAsync();
            var participantIds = participants.Select(p => p.Id).ToList();
            var reminders = await _context.tb_joining_reminder.AsNoTracking()
                .Where(r => r.ReminderEmailStatus == ZoomEmailStatus.Sent && participantIds.Contains(r.SessionParticipantID))
                .GroupBy(r => r.SessionParticipantID)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToDictionaryAsync(g => g.Key, g => g.Count);

            return Ok(new
            {
                total,
                pageSize = PageSize,
                items = rows.Select(r =>
                {
                    var order = orders[r.OrderId];
                    var courseIds = order.Courses.Select(c => c.CourseID)
                        .Where(c => courseId == null || c == courseId).ToList();
                    var mine = participants.Where(p => p.UserID == r.UserId && courseIds.Contains(p.CourseID)).ToList();
                    var zoom = mine.Where(p => p.ZoomEmailStatus == ZoomEmailStatus.Sent)
                        .Select(p => (p.CourseID, SentAt: p.ZoomEmailSentAt))
                        .Concat(dispatched.Where(d => d.UserId == r.UserId && courseIds.Contains(d.CourseID))
                            .Select(d => (d.CourseID, SentAt: d.SentAt)))
                        .ToList();
                    var lastZoom = zoom.Max(z => z.SentAt);

                    return new
                    {
                        r.OrderId,
                        r.UserId,
                        r.Name,
                        r.Email,
                        r.Mobile,
                        courses = string.Join(", ", order.Courses.Select(c => c.Name)),
                        amount = r.IsPayer ? order.TotalAmount : (decimal?)null,
                        paidBy = r.IsPayer ? null : order.Payer,
                        courseCount = courseIds.Count,
                        zoomSentCourses = zoom.Select(z => z.CourseID).Distinct().Count(),
                        zoomSentAt = lastZoom == null ? (DateTime?)null : DateTime.SpecifyKind(lastZoom.Value, DateTimeKind.Utc),
                        reminders = mine.Sum(p => reminders.GetValueOrDefault(p.Id))
                    };
                })
            });
        }

        [Permit("sessions.add")]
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

        [Permit("sessions.edit")]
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

        /// <summary>Only a session with no email history and no waiting reminder can be deleted, so no record of what was sent is lost.</summary>
        [Permit("sessions.delete")]
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id)
        {
            using var hold = await AdminSaveLock.EnterAsync();
            var session = await _context.tb_CourseSessions.FirstOrDefaultAsync(s => s.SessionId == id);
            if (session == null) return NotFound(new { message = "Session not found." });

            if (await _context.tb_ReminderSchedules.AnyAsync(r => r.SessionId == id && r.Status == "Scheduled"))
                return Conflict(new { message = "A reminder is waiting for this session. Cancel it on the Reminders page first." });
            var kept = Conflict(new { message = "Emails were already queued or sent for this session, so it cannot be deleted. Switch it off instead (Edit)." });
            if (await _context.tb_EmailDispatches.AnyAsync(d => d.SessionId == id)) return kept;

            try
            {
                // Its cancelled or skipped reminders, which sent nothing, go with it.
                var reminders = await _context.tb_ReminderSchedules.Where(r => r.SessionId == id).ToListAsync();
                RecycleBin.Keep(_context, RecycleBin.Session, id, $"{session.Title} - {session.StartAt:dd MMM yyyy, hh:mm tt}", AdminEmail,
                    new object[] { session }.Concat(reminders));
                _context.tb_ReminderSchedules.RemoveRange(reminders);
                _context.tb_CourseSessions.Remove(session);
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // Something was queued for it just now.
                return kept;
            }

            return Ok(new { message = "Session moved to the Recycle Bin." });
        }

        /// <summary>Paid users of the session's course, with what has been sent to each.</summary>
        [HttpGet("{id:int}/recipients")]
        public async Task<IActionResult> Recipients(int id)
        {
            var session = await _context.tb_CourseSessions.AsNoTracking().FirstOrDefaultAsync(s => s.SessionId == id);
            if (session == null) return NotFound(new { message = "Session not found." });

            var users = await _context.PaidUsers(session.CourseID)
                .OrderByDescending(u => u.CreatedAt)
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

        /// <summary>UserIds empty (null) means everyone who has paid; otherwise only the listed people.</summary>
        public record SelectionRequest(List<int>? UserIds);

        [Permit("sessions.send")]
        [HttpPost("{id:int}/send-zoom")]
        public async Task<IActionResult> SendZoom(int id, [FromQuery] bool resend = false, [FromBody] SelectionRequest? body = null)
        {
            if (body?.UserIds != null && body.UserIds.Count == 0) return BadRequest(new { message = "Select at least one person." });
            var session = await _context.tb_CourseSessions.AsNoTracking().FirstOrDefaultAsync(s => s.SessionId == id);
            if (session == null) return NotFound(new { message = "Session not found." });
            if (!session.IsActive) return BadRequest(new { message = "This session is switched off." });
            if (session.EndAt < SessionText.NowInIndia()) return BadRequest(new { message = "This session has already ended." });

            var (queued, skipped) = await _mailer.QueueZoomAsync(id, session.CourseID, resend, body?.UserIds);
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
