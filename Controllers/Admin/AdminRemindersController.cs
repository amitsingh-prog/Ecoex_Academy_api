using Ecoex_Academy_Api.Services.Access;
using Ecoeex_Academy_Api.Data;
using Ecoex_Academy_Api.Services.Admin;
using Hangfire;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Ecoex_Academy_Api.Controllers.Admin
{
    [ApiController]
    [Route("api/admin")]
    [Authorize(Roles = "Admin")]
    public class AdminRemindersController : ControllerBase
    {
        private const int PageSize = 20;
        private const int SendNowGapMinutes = 5;

        private readonly AppDbContext _context;
        private readonly SessionMailer _mailer;
        private readonly IBackgroundJobClient _jobs;

        public AdminRemindersController(AppDbContext context, SessionMailer mailer, IBackgroundJobClient jobs)
        {
            _context = context;
            _mailer = mailer;
            _jobs = jobs;
        }

        /// <summary>SendAt is India time. Leave it empty to send now.</summary>
        public record ReminderRequest(DateTime? SendAt, List<int>? UserIds = null);

        private string AdminEmail => User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name ?? "Admin";

        [Permit("reminders.send")]
        [HttpPost("sessions/{sessionId:int}/reminders")]
        public async Task<IActionResult> Create(int sessionId, ReminderRequest request)
        {
            var session = await _context.tb_CourseSessions.AsNoTracking().FirstOrDefaultAsync(s => s.SessionId == sessionId);
            if (session == null) return NotFound(new { message = "Session not found." });
            if (!session.IsActive) return BadRequest(new { message = "This session is switched off." });
            if (session.EndAt < SessionText.NowInIndia()) return BadRequest(new { message = "This session has already ended." });

            if (request.UserIds != null && request.UserIds.Count == 0) return BadRequest(new { message = "Select at least one person." });

            DateTime? sendAtUtc = null;
            if (request.SendAt != null)
            {
                var local = DateTime.SpecifyKind(request.SendAt.Value, DateTimeKind.Unspecified);
                if (local <= SessionText.NowInIndia()) return BadRequest(new { message = "Choose a time in the future." });
                if (local >= session.EndAt) return BadRequest(new { message = "Choose a time before the session ends." });
                sendAtUtc = TimeZoneInfo.ConvertTimeToUtc(local, TimeZoneInfo.FindSystemTimeZoneById("India Standard Time"));
            }

            using var hold = await AdminSaveLock.EnterAsync();
            var reminders = _context.tb_ReminderSchedules.Where(r => r.SessionId == sessionId && r.Status != "Cancelled");
            // Different people may be chosen one after another, so these repeat checks are for "everyone" only.
            if (request.UserIds == null)
            {
                if (sendAtUtc != null)
                {
                    if (await reminders.AnyAsync(r => r.SendAtUtc == sendAtUtc))
                        return Conflict(new { message = "A reminder for this session is already set for this time." });
                }
                else
                {
                    var now = DateTime.UtcNow;
                    var recent = now.AddMinutes(-SendNowGapMinutes);
                    if (await reminders.AnyAsync(r => r.SendAtUtc > recent && r.SendAtUtc <= now))
                        return Conflict(new { message = $"A reminder for this session was sent in the last {SendNowGapMinutes} minutes." });
                }
            }

            var schedule = await _mailer.ScheduleReminderAsync(sessionId, sendAtUtc, AdminEmail, request.UserIds?.Distinct().ToArray());

            return Ok(new { schedule.ScheduleId, message = sendAtUtc == null ? "The reminder is being sent." : "Reminder scheduled." });
        }

        [Permit("reminders.view")]
        [HttpGet("reminders")]
        public async Task<IActionResult> List([FromQuery] int page = 1)
        {
            var total = await _context.tb_ReminderSchedules.CountAsync();
            var schedules = await _context.tb_ReminderSchedules.AsNoTracking()
                .Include(s => s.Session!).ThenInclude(s => s.Course)
                .OrderByDescending(s => s.ScheduleId)
                .Skip((Math.Max(1, page) - 1) * PageSize).Take(PageSize)
                .ToListAsync();

            var ids = schedules.Select(s => s.ScheduleId).ToList();
            var counts = await _context.tb_EmailDispatches
                .Where(d => d.ScheduleId != null && ids.Contains(d.ScheduleId.Value))
                .GroupBy(d => new { ScheduleId = d.ScheduleId!.Value, d.Status })
                .Select(g => new { g.Key.ScheduleId, g.Key.Status, Count = g.Count() })
                .ToListAsync();
            int Count(int id, string status) => counts.Where(c => c.ScheduleId == id && c.Status == status).Sum(c => c.Count);

            return Ok(new
            {
                total,
                pageSize = PageSize,
                items = schedules.Select(s => new
                {
                    s.ScheduleId,
                    s.SessionId,
                    title = s.Session!.Title,
                    courseCode = s.Session.Course!.CourseCode,
                    sendAtUtc = DateTime.SpecifyKind(s.SendAtUtc, DateTimeKind.Utc),
                    s.Status,
                    sent = Count(s.ScheduleId, "Sent"),
                    failed = Count(s.ScheduleId, "Failed"),
                    waiting = Count(s.ScheduleId, "Queued")
                })
            });
        }

        [Permit("reminders.delete")]
        [HttpDelete("reminders/{id:int}")]
        public async Task<IActionResult> Cancel(int id)
        {
            var schedule = await _context.tb_ReminderSchedules.FindAsync(id);
            if (schedule == null) return NotFound(new { message = "Reminder not found." });
            if (schedule.Status != "Scheduled") return BadRequest(new { message = "Only a scheduled reminder can be cancelled." });

            if (schedule.HangfireJobId != null) _jobs.Delete(schedule.HangfireJobId);
            (schedule.Status, schedule.CompletedAt) = ("Cancelled", DateTime.UtcNow);
            await _context.SaveChangesAsync();

            return Ok(new { message = "Reminder cancelled." });
        }
    }
}
