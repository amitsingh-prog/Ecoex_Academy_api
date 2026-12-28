using Ecoex_Academy_Api.Model;
using Ecoex_Academy_Api.Models;
using Ecoeex_Academy_Api.Data;
using Ecoeex_Academy_Api.Model;
using Ecoeex_Academy_Api.Services;
using Ecoex_Academy_Api.Enums;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using static Ecoeex_Academy_Api.Services.Email_Services;

namespace Ecoex_Academy_Api.Services.Admin
{
    public static class SessionQueries
    {
        /// <summary>
        /// Everyone with a paid order for the course: the payer, and every member of a paid group order.
        /// </summary>
        public static IQueryable<User> PaidUsers(this AppDbContext db, int courseId) =>
            db.tb_Users.Where(u => db.tb_Orders.Any(o =>
                o.Status == "Paid" &&
                o.OrderCourses.Any(c => c.CourseID == courseId) &&
                (o.PayerUserId == u.UserId ||
                 (o.GroupId != null && db.tb_RegistrationGroupMembers.Any(m => m.GroupId == o.GroupId && m.MemberUserId == u.UserId)))));

        /// <summary>The next session of a course that has not ended.</summary>
        public static Task<CourseSession?> UpcomingSessionAsync(this AppDbContext db, int courseId)
        {
            var now = SessionText.NowInIndia();
            return db.tb_CourseSessions
                .Include(s => s.Course)
                .Where(s => s.CourseID == courseId && s.IsActive && s.EndAt >= now)
                .OrderBy(s => s.StartAt)
                .FirstOrDefaultAsync();
        }
    }

    /// <summary>Queues the session emails and sends them one by one in the background.</summary>
    public class SessionMailer
    {
        public const string Zoom = "Zoom";
        public const string Reminder = "Reminder";

        private readonly AppDbContext _context;
        private readonly IEmail_Services _email;
        private readonly IBackgroundJobClient _jobs;

        public SessionMailer(AppDbContext context, IEmail_Services email, IBackgroundJobClient jobs)
        {
            _context = context;
            _email = email;
            _jobs = jobs;
        }

        /// <summary>onlyUserIds empty (null) means everyone who has paid; otherwise only those of them who are listed.</summary>
        public async Task<(int Queued, int Skipped)> QueueZoomAsync(int sessionId, int courseId, bool resend, IReadOnlyCollection<int>? onlyUserIds = null)
        {
            var paid = _context.PaidUsers(courseId);
            if (onlyUserIds != null) paid = paid.Where(u => onlyUserIds.Contains(u.UserId));
            var userIds = await paid.Select(u => u.UserId).ToListAsync();
            var existing = await _context.tb_EmailDispatches
                .Where(d => d.SessionId == sessionId && d.MailType == Zoom)
                .ToDictionaryAsync(d => d.UserId);

            var queue = new List<EmailDispatch>();
            var skipped = 0;
            var stuck = DateTime.UtcNow.AddMinutes(-15);

            foreach (var userId in userIds)
            {
                if (!existing.TryGetValue(userId, out var dispatch))
                {
                    dispatch = new EmailDispatch { MailType = Zoom, UserId = userId, SessionId = sessionId, CreatedAt = DateTime.UtcNow };
                    _context.tb_EmailDispatches.Add(dispatch);
                }
                else if ((dispatch.Status == "Sent" && !resend) || (dispatch.Status == "Queued" && dispatch.CreatedAt > stuck))
                {
                    skipped++;
                    continue;
                }
                else
                {
                    (dispatch.Status, dispatch.Response, dispatch.SentAt, dispatch.CreatedAt) = ("Queued", null, null, DateTime.UtcNow);
                }
                queue.Add(dispatch);
            }

            await _context.SaveChangesAsync();
            foreach (var dispatch in queue)
            {
                var id = dispatch.DispatchId;
                _jobs.Enqueue<SessionMailer>(mailer => mailer.SendAsync(id));
            }

            return (queue.Count, skipped);
        }

        /// <summary>sendAtUtc empty means now. The job is kept on the server, so no one has to stay signed in.</summary>
        public async Task<ReminderSchedule> ScheduleReminderAsync(int sessionId, DateTime? sendAtUtc, string adminEmail, int[]? onlyUserIds = null)
        {
            var now = DateTime.UtcNow;
            var schedule = new ReminderSchedule
            {
                SessionId = sessionId,
                SendAtUtc = sendAtUtc ?? now,
                CreatedBy = adminEmail,
                CreatedAt = now
            };
            _context.tb_ReminderSchedules.Add(schedule);
            await _context.SaveChangesAsync();

            var id = schedule.ScheduleId;
            // Chosen people are kept in the job itself, so no table or column is needed for them.
            schedule.HangfireJobId = onlyUserIds != null
                ? (sendAtUtc == null
                    ? _jobs.Enqueue<SessionMailer>(mailer => mailer.RunSelectedReminderAsync(id, onlyUserIds))
                    : _jobs.Schedule<SessionMailer>(mailer => mailer.RunSelectedReminderAsync(id, onlyUserIds), new DateTimeOffset(sendAtUtc.Value, TimeSpan.Zero)))
                : sendAtUtc == null
                    ? _jobs.Enqueue<SessionMailer>(mailer => mailer.RunReminderAsync(id))
                    : _jobs.Schedule<SessionMailer>(mailer => mailer.RunReminderAsync(id), new DateTimeOffset(sendAtUtc.Value, TimeSpan.Zero));
            await _context.SaveChangesAsync();

            return schedule;
        }

        /// <summary>Background job: queues one email for every user who has paid by now.</summary>
        public Task RunReminderAsync(int scheduleId) => RunAsync(scheduleId, null);

        /// <summary>Same, but only for the listed people (those of them who have paid).</summary>
        public Task RunSelectedReminderAsync(int scheduleId, int[] userIds) => RunAsync(scheduleId, userIds);

        private async Task RunAsync(int scheduleId, int[]? onlyUserIds)
        {
            var schedule = await _context.tb_ReminderSchedules.Include(s => s.Session)
                .FirstOrDefaultAsync(s => s.ScheduleId == scheduleId);
            if (schedule == null || schedule.Status != "Scheduled") return;

            var session = schedule.Session!;
            if (!session.IsActive || session.EndAt < SessionText.NowInIndia())
            {
                (schedule.Status, schedule.CompletedAt) = ("Skipped", DateTime.UtcNow);
                await _context.SaveChangesAsync();
                return;
            }

            var done = await _context.tb_EmailDispatches.Where(d => d.ScheduleId == scheduleId).Select(d => d.UserId).ToListAsync();
            var paid = _context.PaidUsers(session.CourseID);
            if (onlyUserIds != null) paid = paid.Where(u => onlyUserIds.Contains(u.UserId));
            var queue = (await paid.Select(u => u.UserId).ToListAsync())
                .Except(done)
                .Select(userId => new EmailDispatch
                {
                    MailType = Reminder,
                    UserId = userId,
                    SessionId = session.SessionId,
                    ScheduleId = scheduleId,
                    CreatedAt = DateTime.UtcNow
                })
                .ToList();

            _context.tb_EmailDispatches.AddRange(queue);
            (schedule.Status, schedule.CompletedAt) = ("Sent", DateTime.UtcNow);
            await _context.SaveChangesAsync();

            foreach (var dispatch in queue)
            {
                var id = dispatch.DispatchId;
                _jobs.Enqueue<SessionMailer>(mailer => mailer.SendAsync(id));
            }
        }

        /// <summary>Background job: sends one queued email, if the person still has a paid order.</summary>
        [AutomaticRetry(Attempts = 0)]
        public async Task SendAsync(int dispatchId)
        {
            var dispatch = await _context.tb_EmailDispatches.FirstOrDefaultAsync(d => d.DispatchId == dispatchId);
            if (dispatch == null || dispatch.Status != "Queued" || dispatch.SessionId == null) return;

            var session = await _context.tb_CourseSessions.Include(s => s.Course)
                .FirstOrDefaultAsync(s => s.SessionId == dispatch.SessionId);
            var user = await _context.tb_Users.FirstOrDefaultAsync(u => u.UserId == dispatch.UserId);

            if (session == null || !session.IsActive || user == null ||
                !await _context.PaidUsers(session.CourseID).AnyAsync(u => u.UserId == dispatch.UserId))
            {
                (dispatch.Status, dispatch.Response) = ("Skipped", "No longer a paid participant, or the session is switched off.");
                await _context.SaveChangesAsync();
                return;
            }

            var result = dispatch.MailType == Zoom
                ? await SendZoomAsync(user, session)
                : await SendReminderAsync(user, session);

            dispatch.Status = result.Success ? "Sent" : "Failed";
            dispatch.Response = result.Message.Length > 1000 ? result.Message[..1000] : result.Message;
            dispatch.SentAt = result.Success ? DateTime.UtcNow : null;
            await _context.SaveChangesAsync();
        }

        /// <summary>
        /// Sends the Zoom details and keeps tb_SessionParticipants up to date, which certificates also use.
        /// </summary>
        public async Task<Response> SendZoomAsync(User user, CourseSession session)
        {
            var participant = await ParticipantAsync(user.UserId, session);
            participant.ZoomLink = session.ZoomLink;
            participant.ZoomEmailStatus = ZoomEmailStatus.Processing;
            participant.ZoomEmailSentAt = null;
            participant.ZoomEmailResponse = null;
            await _context.SaveChangesAsync();

            var result = await _email.SendSessionZoomEmail(user.UserId, session, session.Course!.Name);

            participant.ZoomEmailStatus = result.Success ? ZoomEmailStatus.Sent : ZoomEmailStatus.Failed;
            participant.ZoomEmailSentAt = result.Success ? DateTime.UtcNow : null;
            participant.ZoomEmailResponse = result.Message;
            participant.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            return result;
        }

        public async Task<Response> SendReminderAsync(User user, CourseSession session)
        {
            var participant = await ParticipantAsync(user.UserId, session);
            await _context.SaveChangesAsync();

            var result = await _email.SendSessionReminderEmail(user.UserId, session, session.Course!.Name);

            participant.ReminderEmailStatus = result.Success ? ZoomEmailStatus.Sent : ZoomEmailStatus.Failed;
            participant.ReminderEmailSentAt = result.Success ? DateTime.UtcNow : null;
            participant.ReminderEmailResponse = result.Message;
            participant.UpdatedAt = DateTime.UtcNow;
            _context.tb_joining_reminder.Add(new tb_joining_reminder
            {
                SessionParticipantID = participant.Id,
                ReminderEmailStatus = participant.ReminderEmailStatus.Value,
                ReminderSentAt = participant.ReminderEmailSentAt,
                ReminderEmailResponse = result.Message
            });
            await _context.SaveChangesAsync();

            return result;
        }

        private async Task<SessionParticipant> ParticipantAsync(int userId, CourseSession session)
        {
            var participant = await _context.tb_SessionParticipant
                .FirstOrDefaultAsync(x => x.UserID == userId && x.CourseID == session.CourseID);

            if (participant == null)
            {
                participant = new SessionParticipant { UserID = userId, CourseID = session.CourseID, CreatedAt = DateTime.UtcNow };
                _context.tb_SessionParticipant.Add(participant);
            }

            participant.StartDateTime = session.StartAt;
            participant.EndDateTime = session.EndAt;
            return participant;
        }
    }
}
