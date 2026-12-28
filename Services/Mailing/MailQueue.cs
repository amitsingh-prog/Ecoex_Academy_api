using System.Linq.Expressions;
using Ecoeex_Academy_Api.Data;
using Ecoeex_Academy_Api.Model;
using Ecoeex_Academy_Api.Services;
using Ecoex_Academy_Api.DTO;
using Ecoex_Academy_Api.Enums;
using Ecoex_Academy_Api.Model;
using Ecoex_Academy_Api.Models;
using Ecoex_Academy_Api.Services.Admin;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using static Ecoeex_Academy_Api.Services.Email_Services;

namespace Ecoex_Academy_Api.Services.Mailing
{
    /// <summary>
    /// Puts an email on the background queue (Hangfire, kept in SQL Server). If queuing is switched off
    /// ("Mail:QueueAll") or the queue cannot be reached, it is sent straight away instead.
    /// </summary>
    public sealed class MailQueue
    {
        private readonly IBackgroundJobClient _jobs;
        private readonly IConfiguration _config;
        private readonly ILogger<MailQueue> _logger;

        public MailQueue(IBackgroundJobClient jobs, IConfiguration config, ILogger<MailQueue> logger)
            => (_jobs, _config, _logger) = (jobs, config, logger);

        public async Task<Response> SendAsync(Expression<Func<MailJobs, Task>> job,
            Func<Task<Response>> direct, string queuedMessage)
            => TryQueue(job) ? new Response { Success = true, Message = queuedMessage } : await direct();

        /// <summary>False when the caller has to send the email itself.</summary>
        public bool TryQueue(Expression<Func<MailJobs, Task>> job)
        {
            if (!_config.GetValue<bool>("Mail:QueueAll")) return false;
            try
            {
                _jobs.Enqueue(job);
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "The mail queue could not be reached; sending now");
                return false;
            }
        }
    }

    /// <summary>
    /// The queued emails. A job holds only an address, a name or an id: never a password, OTP or token.
    /// The senders report a failure instead of throwing; throwing here lets Hangfire show it and try again.
    /// </summary>
    public sealed class MailJobs
    {
        private readonly IEmail_Services _mail;
        private readonly AppDbContext _context;
        private readonly SessionMailer _sessions;
        private readonly ICertificateServices _certificates;

        public MailJobs(IEmail_Services mail, AppDbContext context, SessionMailer sessions, ICertificateServices certificates)
            => (_mail, _context, _sessions, _certificates) = (mail, context, sessions, certificates);

        // Session and certificate emails of the old SessionParticipant routes. No retry, so nobody is emailed twice.
        [AutomaticRetry(Attempts = 0)]
        public async Task SessionZoom(int userId, int sessionId, string? baseUrl)
        {
            var (user, session) = await FindAsync(userId, sessionId, baseUrl);
            if (user == null || session == null) return;
            // Sent already, for example because the route was called twice.
            if (await _context.tb_SessionParticipant.AnyAsync(x => x.UserID == userId && x.CourseID == session.CourseID &&
                    x.ZoomEmailStatus == ZoomEmailStatus.Sent)) return;
            await Check(_sessions.SendZoomAsync(user, session));
        }

        [AutomaticRetry(Attempts = 0)]
        public async Task SessionReminder(int userId, int sessionId, string? baseUrl)
        {
            var (user, session) = await FindAsync(userId, sessionId, baseUrl);
            if (user != null && session != null) await Check(_sessions.SendReminderAsync(user, session));
        }

        [AutomaticRetry(Attempts = 0)]
        public Task CourseCertificates(int courseId, string? baseUrl)
        {
            EmailFooterService.JobBaseUrl.Value = baseUrl;
            return _certificates.SendCertificatesAsync(courseId, CancellationToken.None);
        }

        [AutomaticRetry(Attempts = 0)]
        public Task Certificate(int courseId, Get_Participants person, string? baseUrl)
        {
            EmailFooterService.JobBaseUrl.Value = baseUrl;
            return _certificates.SendCertificates_userAsync(courseId, new List<Get_Participants> { person }, CancellationToken.None);
        }

        private async Task<(User? User, CourseSession? Session)> FindAsync(int userId, int sessionId, string? baseUrl)
        {
            EmailFooterService.JobBaseUrl.Value = baseUrl;
            return (await _context.tb_Users.FirstOrDefaultAsync(u => u.UserId == userId),
                    await _context.tb_CourseSessions.Include(s => s.Course).FirstOrDefaultAsync(s => s.SessionId == sessionId));
        }

        // The OTP is made inside the job, so it is never stored in the queue. Its own queue: it never waits behind a large send.
        [Queue("otp"), AutomaticRetry(Attempts = 0)]
        public Task Otp(string email, string purpose) => Check(_mail.SendOtpAsync(email, purpose, "Email"));

        [AutomaticRetry(Attempts = 3)]
        public Task Welcome(string email, string name) => Check(_mail.SendRegistrationSuccessEmailAsync(email, name));

        [AutomaticRetry(Attempts = 3)]
        public Task PaymentReceived(int paymentId) => Check(_mail.SendPaymentSuccessEmailAsync(paymentId));

        // baseUrl: the address the admin used, so footer links are the same as when the mail went out at once.
        [AutomaticRetry(Attempts = 3)]
        public Task PaymentApproved(int paymentId, string? baseUrl)
        {
            EmailFooterService.JobBaseUrl.Value = baseUrl;
            return Check(_mail.SendPaymentApprovedEmailAsync(paymentId));
        }

        [AutomaticRetry(Attempts = 3)]
        public Task PaymentRejected(int paymentId, string? baseUrl)
        {
            EmailFooterService.JobBaseUrl.Value = baseUrl;
            return Check(_mail.SendPaymentRejectEmailAsync(paymentId));
        }

        private static async Task Check(Task<Response> sending)
        {
            var result = await sending;
            if (!result.Success) throw new InvalidOperationException(result.Message);
        }
    }
}
