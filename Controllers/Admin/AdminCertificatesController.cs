using Ecoeex_Academy_Api.Data;
using Ecoex_Academy_Api.DTO;
using Ecoex_Academy_Api.Enums;
using Ecoex_Academy_Api.Model;
using Ecoex_Academy_Api.Models;
using Ecoex_Academy_Api.Services;
using Ecoex_Academy_Api.Services.Access;
using Ecoex_Academy_Api.Services.Admin;
using Hangfire;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecoex_Academy_Api.Controllers.Admin
{
    /// <summary>
    /// Certificates for the people of one course. Nothing is sent to anyone who is not chosen.
    /// It uses the existing tables only: orders (paid users), tb_SessionParticipants, tb_Users, tb_Certificates, tb_EmailDispatches and tb_CourseSessions.
    /// </summary>
    [ApiController]
    [Route("api/admin/certificates")]
    [Authorize(Roles = "Admin")]
    public class AdminCertificatesController : ControllerBase
    {
        // A certificate still "Processing" after this long is treated as stuck and may be sent again.
        private static readonly TimeSpan StuckAfter = TimeSpan.FromMinutes(10);

        private readonly AppDbContext _context;
        private readonly IBackgroundJobClient _jobs;

        public AdminCertificatesController(AppDbContext context, IBackgroundJobClient jobs)
        {
            _context = context;
            _jobs = jobs;
        }

        public record SendRequest(List<int>? UserIds);

        /// <summary>
        /// The paid users of a course with the state of their certificate, and the date the certificates will show.
        /// Being a paid user is the only condition: everyone listed can be sent a certificate.
        /// </summary>
        [Permit("certificates.view")]
        [HttpGet("{courseId:int}/people")]
        public async Task<IActionResult> People(int courseId, CancellationToken cancellationToken)
        {
            var course = await _context.tb_Courses.AsNoTracking().Where(c => c.CourseID == courseId)
                .Select(c => new { c.CourseID, c.CourseCode, c.Name }).FirstOrDefaultAsync(cancellationToken);
            if (course == null) return NotFound(new { message = "Course not found." });

            var dateText = await CertificateDates.TextAsync(_context, courseId, cancellationToken);

            var users = await _context.PaidUsers(courseId).AsNoTracking()
                .OrderBy(u => u.Name).ThenBy(u => u.UserId)
                .Select(u => new { u.UserId, u.Name, u.Email, u.Mobile })
                .ToListAsync(cancellationToken);
            var userIds = users.Select(u => u.UserId).ToList();

            var participants = await _context.tb_SessionParticipant.AsNoTracking()
                .Where(p => p.CourseID == courseId && userIds.Contains(p.UserID))
                .Select(p => new { p.Id, p.UserID })
                .ToListAsync(cancellationToken);

            var participantIds = participants.Select(p => p.Id).ToList();
            var certificates = await _context.tb_Certificate.AsNoTracking()
                .Where(c => c.CourseID == courseId && participantIds.Contains(c.ParticipantId))
                .ToDictionaryAsync(c => c.ParticipantId, cancellationToken);

            var now = DateTime.UtcNow;
            DateTime? Utc(DateTime? value) => value == null ? null : DateTime.SpecifyKind(value.Value, DateTimeKind.Utc);

            return Ok(new
            {
                course,
                dateText,
                people = users.Select(u =>
                {
                    var participant = participants.FirstOrDefault(p => p.UserID == u.UserId);
                    Certificate? certificate = null;
                    if (participant != null) certificates.TryGetValue(participant.Id, out certificate);

                    var status = certificate == null ? "NotSent" : certificate.CertificateEmailStatus switch
                    {
                        CertificateEmailStatus.Sent => "Sent",
                        CertificateEmailStatus.Failed => "Failed",
                        CertificateEmailStatus.Processing => IsStuck(certificate.UpdatedAt ?? certificate.CreatedAt, now) ? "Failed" : "Processing",
                        _ => "NotSent"
                    };

                    return new
                    {
                        userId = u.UserId,
                        name = u.Name,
                        email = u.Email,
                        mobile = u.Mobile,
                        status,
                        sentAt = Utc(certificate?.CertificateEmailSentAt),
                        message = certificate?.CertificateEmailStatus == CertificateEmailStatus.Failed ? certificate.CertificateEmailResponse : null,
                        certificateIdEnd = certificate == null ? null : certificate.CertificateId[^Math.Min(6, certificate.CertificateId.Length)..]
                    };
                })
            });
        }

        /// <summary>
        /// Makes and emails the certificate for each chosen paid user, in the background. A person who already has one gets
        /// it again, because choosing them is the request. Someone whose certificate is being made right now is skipped.
        /// </summary>
        [Permit("certificates.send")]
        [HttpPost("{courseId:int}/send")]
        public async Task<IActionResult> Send(int courseId, SendRequest request, CancellationToken cancellationToken)
        {
            var ids = (request.UserIds ?? new()).Distinct().ToList();
            if (ids.Count == 0) return BadRequest(new { message = "Select at least one person." });
            if (ids.Count > ExcelSheet.MaxRows) return BadRequest(new { message = $"Select {ExcelSheet.MaxRows} people or fewer at a time." });

            if (!await _context.tb_Courses.AnyAsync(c => c.CourseID == courseId, cancellationToken))
                return NotFound(new { message = "Course not found." });

            if (await CertificateDates.TextAsync(_context, courseId, cancellationToken) == null)
                return BadRequest(new { message = "This course has no session dates. Add its sessions first; the certificate shows the session dates." });

            var chosen = await _context.PaidUsers(courseId).AsNoTracking()
                .Where(u => ids.Contains(u.UserId))
                .Select(u => new { u.UserId, u.Name, u.Email })
                .ToListAsync(cancellationToken);

            if (chosen.Count != ids.Count)
                return BadRequest(new { message = "Some of the chosen people are not paid users of this course. Refresh the list and try again." });

            // A certificate hangs on a row of tb_SessionParticipants. A paid user who never got the Zoom link has none yet, so it is created.
            List<(int UserId, int ParticipantId, string Email, string Name)> rows;
            using (var hold = await AdminSaveLock.EnterAsync())
            {
                var first = await _context.tb_CourseSessions.Where(s => s.CourseID == courseId && s.IsActive).MinAsync(s => (DateTime?)s.StartAt, cancellationToken);
                var last = await _context.tb_CourseSessions.Where(s => s.CourseID == courseId && s.IsActive).MaxAsync(s => (DateTime?)s.EndAt, cancellationToken);

                var existing = await _context.tb_SessionParticipant.Where(p => p.CourseID == courseId && ids.Contains(p.UserID)).ToListAsync(cancellationToken);
                foreach (var user in chosen.Where(u => existing.All(p => p.UserID != u.UserId)))
                {
                    var created = new SessionParticipant
                    {
                        UserID = user.UserId,
                        CourseID = courseId,
                        StartDateTime = first ?? DateTime.UtcNow,
                        EndDateTime = last,
                        CreatedAt = DateTime.UtcNow
                    };
                    _context.tb_SessionParticipant.Add(created);
                    existing.Add(created);
                }
                await _context.SaveChangesAsync(cancellationToken);
                rows = chosen.Select(u => (u.UserId, existing.First(p => p.UserID == u.UserId).Id, u.Email, u.Name)).ToList();
            }

            var participantIds = rows.Select(r => r.ParticipantId).ToList();
            var certificates = await _context.tb_Certificate.AsNoTracking()
                .Where(c => c.CourseID == courseId && participantIds.Contains(c.ParticipantId))
                .Select(c => new { c.ParticipantId, c.CertificateEmailStatus, Updated = c.UpdatedAt ?? c.CreatedAt })
                .ToListAsync(cancellationToken);

            var now = DateTime.UtcNow;
            var busy = certificates
                .Where(c => c.CertificateEmailStatus == CertificateEmailStatus.Processing && !IsStuck(c.Updated, now))
                .Select(c => c.ParticipantId).ToHashSet();

            var people = rows.Where(r => !busy.Contains(r.ParticipantId))
                .Select(r => new Get_Participants { UserId = r.UserId, ParticipantId = r.ParticipantId, Email = r.Email, Name = r.Name })
                .ToList();

            if (people.Count == 0)
                return Ok(new { queued = 0, skipped = busy.Count, message = "These certificates are already being made." });

            // One job for each person, so one problem does not stop or repeat the others.
            foreach (var person in people)
            {
                var one = new List<Get_Participants> { person };
                _jobs.Enqueue<ICertificateServices>(service => service.SendCertificates_userAsync(courseId, one, CancellationToken.None));
            }

            return Ok(new
            {
                queued = people.Count,
                skipped = busy.Count,
                message = $"{people.Count} certificate(s) are being made and emailed." + (busy.Count > 0 ? $" {busy.Count} skipped because they are being made already." : "")
            });
        }

        private static bool IsStuck(DateTime? updated, DateTime now) => updated == null || now - updated.Value > StuckAfter;
    }
}
