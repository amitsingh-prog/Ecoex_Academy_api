using Ecoex_Academy_Api.Services.Access;
using Ecoex_Academy_Api.Services.Admin;
using Ecoex_Academy_Api.Services.Mailing;
﻿using Ecoeex_Academy_Api.Data;
using Ecoeex_Academy_Api.Model;
using Ecoeex_Academy_Api.Services;
using Ecoex_Academy_Api.DTO;
using Ecoex_Academy_Api.Enums;
using Ecoex_Academy_Api.Model;
using Ecoex_Academy_Api.Models;
using Ecoex_Academy_Api.Services;
using Hangfire;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

//using SixLabors.Fonts;
//using SixLabors.ImageSharp;
//using SixLabors.ImageSharp.Drawing;
//using SixLabors.ImageSharp.Drawing.Processing;
//using SixLabors.ImageSharp.PixelFormats;
//using SixLabors.ImageSharp.Processing;


using SkiaSharp;

namespace Ecoex_Academy_Api.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class SessionParticipantController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly IEmail_Services _emailService;
        private readonly ICertificateServices _certificateServices;
        private readonly SessionMailer _mailer;
        private readonly MailQueue _queue;
        public SessionParticipantController(AppDbContext context, IEmail_Services emailService, ICertificateServices certificateServices, SessionMailer mailer, MailQueue queue)
        {
            _context = context;
            _emailService = emailService;
            _certificateServices = certificateServices;
            _mailer = mailer;
            _queue = queue;
        }

        // The address this request used, so footer links in queued emails are the same as in emails sent at once.
        private string BaseUrl => $"{Request.Scheme}://{Request.Host}{Request.PathBase}";

        // =========================================================
        // GET ALL REGISTERED USERS
        // =========================================================

        [Permit("sessions.view")]
        [HttpGet("Alluser_course1")]
        public async Task<IActionResult> GetAlluser_course1([FromQuery] int Tempc)
        {
            try
            {
                var participants = await (
                    from u in _context.tb_Users
                    where u.temp_c == Tempc
                    select new Get_Participants
                    {
                        UserId = u.UserId,
                        ParticipantId = 0,
                        Email = u.Email,
                        Name = u.Name
                    }
                ).ToListAsync();

                return Ok(participants);
            }
            catch (Exception ex)
            {
                return StatusCode(
                    StatusCodes.Status500InternalServerError,
                    $"Error retrieving registered users: {ex.Message}"
                );
            }
        }


        [Permit("sessions.view")]
        [HttpGet("AllRegistreredUser")]
        public async Task<IActionResult> GetAllUserDetail([FromQuery] int courseID)
        {
            try
            {
                var participants = await (
                    from participant in _context.tb_SessionParticipant
                    join user in _context.tb_Users
                        on participant.UserID equals user.UserId
                    where participant.CourseID == courseID
                    select new Get_Participants
                    {
                        UserId = user.UserId,
                        ParticipantId = participant.Id,
                        Email = user.Email,
                        Name = user.Name
                    }
                ).ToListAsync();

                return Ok(participants);
            }
            catch (Exception ex)
            {
                return StatusCode(
                    StatusCodes.Status500InternalServerError,
                    $"Error retrieving registered users: {ex.Message}"
                );
            }
        }



        // =========================================================
        // SEND ZOOM LINK
        // =========================================================

        [Permit("sessions.send")]
        [HttpPost("send-zoom-link")]
        public async Task<IActionResult> SendZoomLink(
            [FromBody] List<Get_Participants> obj_participants,
            [FromQuery] int courseID)
        {
            if (obj_participants == null ||
                obj_participants.Count == 0)
            {
                return BadRequest("No participants were provided.");
            }

            if (courseID <= 0)
            {
                return BadRequest("Invalid Course ID.");
            }

            try
            {
                var course = await _context.tb_Courses
                    .FirstOrDefaultAsync(x =>
                        x.CourseID == courseID);

                if (course == null)
                {
                    return NotFound(
                        $"Course with ID {courseID} not found."
                    );
                }

                // The Zoom details are the ones the Admin saved under Sessions.
                var session = await _context.UpcomingSessionAsync(courseID);
                if (session == null)
                    return BadRequest($"No upcoming session with Zoom details for course {courseID}. Add it under Sessions.");

                // Only users with a paid order for this course.
                var paid = (await _context.PaidUsers(courseID).Select(u => u.UserId).ToListAsync()).ToHashSet();

                int total = obj_participants.Count;
                int sent = 0;
                int failed = 0;
                int skipped = 0;
                int queued = 0;
                var useQueue = true;
                var seen = new HashSet<int>();
                var baseUrl = BaseUrl;

                foreach (var participant in obj_participants)
                {
                    var user = paid.Contains(participant.UserId) && seen.Add(participant.UserId)
                        ? await _context.tb_Users.FirstOrDefaultAsync(x => x.UserId == participant.UserId)
                        : null;

                    if (user == null || await _context.tb_SessionParticipant.AnyAsync(x =>
                            x.UserID == user.UserId && x.CourseID == courseID &&
                            x.ZoomEmailStatus == ZoomEmailStatus.Sent))
                    {
                        skipped++;
                        continue;
                    }

                    var userId = user.UserId;
                    if (useQueue && (useQueue = _queue.TryQueue(job => job.SessionZoom(userId, session.SessionId, baseUrl))))
                    {
                        queued++;
                        continue;
                    }

                    try
                    {
                        if ((await _mailer.SendZoomAsync(user, session)).Success) sent++;
                        else failed++;
                    }
                    catch (Exception)
                    {
                        failed++;
                    }
                }

                return Ok(new
                {
                    Success = true,
                    Message = queued > 0 ? "Zoom emails queued." : "Zoom email processing completed.",
                    Total = total,
                    Sent = sent,
                    Failed = failed,
                    Skipped = skipped,
                    Queued = queued
                });
            }
            catch (Exception ex)
            {
                return StatusCode(
                    StatusCodes.Status500InternalServerError,
                    $"Error sending Zoom link emails: {ex.Message}"
                );
            }
        }

        // =========================================================
        // SEND ZOOM REMINDER
        // =========================================================

        [Permit("reminders.send")]
        [HttpPost("send-reminder")]
        public async Task<IActionResult> SendReminder([FromQuery] int courseID)
        {
            if (courseID <= 0)
            {
                return BadRequest("Invalid Course ID.");
            }
            try
            {
                // -------------------------------------------------
                // 1. Check Course
                // -------------------------------------------------

                var course = await _context.tb_Courses
                    .FirstOrDefaultAsync(x => x.CourseID == courseID);

                if (course == null)
                {
                    return NotFound($"Course with ID {courseID} not found.");
                }

                // -------------------------------------------------
                // 2. Get all registered users for this course
                // -------------------------------------------------

                var session = await _context.UpcomingSessionAsync(courseID);
                if (session == null)
                    return BadRequest($"No upcoming session for course {courseID}. Add it under Sessions.");

                // Only users with a paid order for this course.
                var users = await _context.PaidUsers(courseID).ToListAsync();
                if (users.Count == 0)
                    return NotFound($"No registered participants found for Course ID {courseID}.");

                int total = users.Count;
                int sent = 0;
                int failed = 0;
                int skipped = 0;
                int queued = 0;
                var useQueue = true;
                var baseUrl = BaseUrl;

                foreach (var user in users)
                {
                    if (string.IsNullOrWhiteSpace(user.Email))
                    {
                        skipped++;
                        continue;
                    }

                    var userId = user.UserId;
                    if (useQueue && (useQueue = _queue.TryQueue(job => job.SessionReminder(userId, session.SessionId, baseUrl))))
                    {
                        queued++;
                        continue;
                    }

                    try
                    {
                        if ((await _mailer.SendReminderAsync(user, session)).Success) sent++;
                        else failed++;
                    }
                    catch (Exception)
                    {
                        failed++;
                    }
                }

                return Ok(new
                {
                    Success = true,
                    Message = queued > 0 ? "Reminder emails queued." : "Reminder email processing completed.",
                    CourseID = courseID,
                    Total = total,
                    Sent = sent,
                    Failed = failed,
                    Skipped = skipped,
                    Queued = queued
                });
            }
            catch (Exception ex)
            {
                return StatusCode(
                    StatusCodes.Status500InternalServerError,
                    $"Error sending reminder emails: {ex.Message}"
                );
            }
        }

        // =========================================================
        // SEND CERTIFICATE
        // =========================================================

        [Permit("certificates.send")]
        [HttpPost("send-certificate")]
        public async Task<IActionResult> SendCertificate(
     [FromQuery] int courseID,
     CancellationToken cancellationToken)
        {
            try
            {
                if (courseID <= 0)
                {
                    return BadRequest("Invalid Course ID.");
                }

                if (await CertificateDates.TextAsync(_context, courseID, cancellationToken) == null)
                {
                    return BadRequest("This course has no session dates. Add its sessions first; the certificate shows the session dates.");
                }

                var baseUrl = BaseUrl;
                var queued = _queue.TryQueue(job => job.CourseCertificates(courseID, baseUrl));
                if (!queued)
                    await _certificateServices.SendCertificatesAsync(
                        courseID,
                        cancellationToken
                    );

                return Ok(new
                {
                    Success = true,
                    Message = queued ? "Certificates queued." : "Certificate processing completed.",
                    CourseID = courseID
                });
            }
            catch (OperationCanceledException)
            {
                return StatusCode(
                    StatusCodes.Status499ClientClosedRequest,
                    "Certificate processing was cancelled."
                );
            }
            catch (Exception ex)
            {
                return StatusCode(
                    StatusCodes.Status500InternalServerError,
                    $"Error sending certificates: {ex.Message}"
                );
            }
        }

        [Permit("certificates.send")]
        [HttpPost("send-certificate_userwise")]
        public async Task<IActionResult> SendCertificate1(
   [FromQuery] int courseID,
      [FromBody] List<Get_Participants> obj_participants,
   CancellationToken cancellationToken)
        {
            try
            {
                if (courseID <= 0)
                {
                    return BadRequest("Invalid Course ID.");
                }

                if (await CertificateDates.TextAsync(_context, courseID, cancellationToken) == null)
                {
                    return BadRequest("This course has no session dates. Add its sessions first; the certificate shows the session dates.");
                }

                // One job for each person, as the Certificates page does.
                var baseUrl = BaseUrl;
                var queued = 0;
                foreach (var person in obj_participants)
                {
                    if (!_queue.TryQueue(job => job.Certificate(courseID, person, baseUrl))) break;
                    queued++;
                }
                if (queued < obj_participants.Count || queued == 0)
                    await _certificateServices.SendCertificates_userAsync(
                        courseID,
                        obj_participants.Skip(queued).ToList(),
                        cancellationToken
                    );

                return Ok(new
                {
                    Success = true,
                    Message = queued > 0 ? "Certificates queued." : "Certificate processing completed.",
                    CourseID = courseID
                });
            }
            catch (OperationCanceledException)
            {
                return StatusCode(
                    StatusCodes.Status499ClientClosedRequest,
                    "Certificate processing was cancelled."
                );
            }
            catch (Exception ex)
            {
                return StatusCode(
                    StatusCodes.Status500InternalServerError,
                    $"Error sending certificates: {ex.Message}"
                );
            }
        }



        [Permit("reminders.send")]
        [HttpPost("schedule-reminder")]
        public async Task<IActionResult> ScheduleReminder(
            [FromQuery] int courseID)
        {
            if (courseID <= 0)
            {
                return BadRequest("Invalid Course ID.");
            }

            if (await _context.UpcomingSessionAsync(courseID) == null)
                return BadRequest($"No upcoming session for course {courseID}. Add it under Sessions.");
            try
            {
                // -----------------------------------------
                // Check Course
                // -----------------------------------------

                var course = await _context.tb_Courses
                    .FirstOrDefaultAsync(x => x.CourseID == courseID);

                if (course == null)
                {
                    return NotFound(
                        $"Course with ID {courseID} not found.");
                }
                // -----------------------------------------
                // Get registered users
                // -----------------------------------------

                var participants = await (
                    from participant in _context.tb_SessionParticipant
                    join user in _context.tb_Users
                        on participant.UserID equals user.UserId
                    where participant.CourseID == courseID
                    select new
                    {
                        UserId = user.UserId,
                        ParticipantId = participant.Id,
                        Email = user.Email
                    }
                ).ToListAsync();

                if (participants.Count == 0)
                {
                    return NotFound(
                        $"No registered participants found for Course ID {courseID}.");
                }

                // -----------------------------------------
                // Calculate reminder times
                // -----------------------------------------

                var indiaTimeZone =
                    TimeZoneInfo.FindSystemTimeZoneById(
                        "India Standard Time");

                var nowIndia = TimeZoneInfo.ConvertTimeFromUtc(
                    DateTime.UtcNow,
                    indiaTimeZone);

                //// Tomorrow 10:00 AM
                //var tomorrow10AM = nowIndia.Date
                //    .AddDays(1)
                //    .AddHours(10);

                //// Day after tomorrow 10:00 AM
                //var dayAfterTomorrow10AM = nowIndia.Date
                //    .AddDays(2)
                //    .AddHours(10);

                // First reminder → 2:22 PM today
                var reminder1 = nowIndia.Date
                    .AddDays(1)
                    .AddHours(10);

                // Second reminder → 2:24 PM today
                var reminder2 = nowIndia.Date
                    .AddDays(2)
                    .AddHours(10);

                // -----------------------------------------
                // Schedule jobs
                // -----------------------------------------

                int scheduled = 0;

                foreach (var participant in participants)
                {
                    if (string.IsNullOrWhiteSpace(participant.Email))
                    {
                        continue;
                    }

                    // Reminder #1 → Session 1
                    BackgroundJob.Schedule<ReminderService>(
                        service => service.SendScheduledReminder(
                            participant.UserId,
                            participant.ParticipantId,
                            courseID,
                            new DateTime(2026, 9, 19, 11, 0, 0),
                            new DateTime(2026, 9, 19, 13, 0, 0)
                        ),
                        reminder1 - nowIndia
                    );

                    // Reminder #2 → Session 2
                    BackgroundJob.Schedule<ReminderService>(
                        service => service.SendScheduledReminder(
                            participant.UserId,
                            participant.ParticipantId,
                            courseID,
                            new DateTime(2026, 9, 20, 11, 0, 0),
                            new DateTime(2026, 9, 20, 13, 0, 0)
                        ),
                        reminder2 - nowIndia
                    );

                    scheduled++;
                }

                return Ok(new
                {
                    Success = true,
                    Message = "Reminder jobs scheduled successfully.",
                    CourseID = courseID,
                    Participants = scheduled,
                    Reminder1 = reminder1,
                    Reminder2 = reminder2
                });
            }
            catch (Exception ex)
            {
                return StatusCode(
                    StatusCodes.Status500InternalServerError,
                    $"Error scheduling reminders: {ex.Message}");
            }
        }

        [Permit("reminders.send")]
        [HttpPost("schedule-reminder_userID")]
        public async Task<IActionResult> ScheduleReminder(
       [FromQuery] int courseID, [FromQuery] int Userid)
        {
            if (courseID <= 0)
            {
                return BadRequest("Invalid Course ID.");
            }

            if (await _context.UpcomingSessionAsync(courseID) == null)
                return BadRequest($"No upcoming session for course {courseID}. Add it under Sessions.");
            try
            {
                // -----------------------------------------
                // Check Course
                // -----------------------------------------

                var course = await _context.tb_Courses
                    .FirstOrDefaultAsync(x => x.CourseID == courseID);

                if (course == null)
                {
                    return NotFound(
                        $"Course with ID {courseID} not found.");
                }

                // -----------------------------------------
                // Get registered users
                // -----------------------------------------

                var participants = await (
                    from participant in _context.tb_SessionParticipant
                    join user in _context.tb_Users
                        on participant.UserID equals user.UserId
                    where participant.CourseID == courseID && participant.UserID == Userid
                    select new
                    {
                        UserId = user.UserId,
                        ParticipantId = participant.Id,
                        Email = user.Email
                    }
                ).ToListAsync();

                if (participants.Count == 0)
                {
                    return NotFound(
                        $"No registered participants found for Course ID {courseID}.");
                }

                // -----------------------------------------
                // Calculate reminder times
                // -----------------------------------------

                var indiaTimeZone =
                    TimeZoneInfo.FindSystemTimeZoneById(
                        "India Standard Time");

                var nowIndia = TimeZoneInfo.ConvertTimeFromUtc(
                    DateTime.UtcNow,
                    indiaTimeZone);

                //// Tomorrow 10:00 AM
                //var tomorrow10AM = nowIndia.Date
                //    .AddDays(1)
                //    .AddHours(10);

                //// Day after tomorrow 10:00 AM
                //var dayAfterTomorrow10AM = nowIndia.Date
                //    .AddDays(2)
                //    .AddHours(10);

                // First reminder → 2:22 PM today
                var reminder1 = nowIndia.Date
                    .AddDays(1)
                    .AddHours(10);

                // Second reminder → 2:24 PM today
                var reminder2 = nowIndia.Date
                    .AddDays(2)
                    .AddHours(10);

                // -----------------------------------------
                // Schedule jobs
                // -----------------------------------------

                int scheduled = 0;

                foreach (var participant in participants)
                {
                    if (string.IsNullOrWhiteSpace(participant.Email))
                    {
                        continue;
                    }

                    // Reminder #1 → Session 1
                    BackgroundJob.Schedule<ReminderService>(
                        service => service.SendScheduledReminder(
                            participant.UserId,
                            participant.ParticipantId,
                            courseID,
                            new DateTime(2026, 9, 19, 11, 0, 0),
                            new DateTime(2026, 9, 19, 13, 0, 0)
                        ),
                        reminder1 - nowIndia
                    );

                    // Reminder #2 → Session 2
                    BackgroundJob.Schedule<ReminderService>(
                        service => service.SendScheduledReminder(
                            participant.UserId,
                            participant.ParticipantId,
                            courseID,
                            new DateTime(2026, 9, 20, 11, 0, 0),
                            new DateTime(2026, 9, 20, 13, 0, 0)
                        ),
                        reminder2 - nowIndia
                    );

                    scheduled++;
                }

                return Ok(new
                {
                    Success = true,
                    Message = "Reminder jobs scheduled successfully.",
                    CourseID = courseID,
                    Participants = scheduled,
                    Reminder1 = reminder1,
                    Reminder2 = reminder2
                });
            }
            catch (Exception ex)
            {
                return StatusCode(
                    StatusCodes.Status500InternalServerError,
                    $"Error scheduling reminders: {ex.Message}");
            }
        }

        //        [HttpPost("send-certificate_Again_To_Sameuser")]
        //        public async Task<IActionResult> SendCertificate2(
        //[FromQuery] int courseID,
        //[FromBody] List<Get_Participants> obj_participants,
        //CancellationToken cancellationToken)
        //        {
        //            try
        //            {
        //                if (courseID <= 0)
        //                {
        //                    return BadRequest("Invalid Course ID.");
        //                }

        //                await _certificateServices.SendCertificates_userAsync(
        //                    courseID,
        //                    obj_participants,
        //                    cancellationToken
        //                );

        //                return Ok(new
        //                {
        //                    Success = true,
        //                    Message = "Certificate processing completed.",
        //                    CourseID = courseID
        //                });
        //            }
        //            catch (OperationCanceledException)
        //            {
        //                return StatusCode(
        //                    StatusCodes.Status499ClientClosedRequest,
        //                    "Certificate processing was cancelled."
        //                );
        //            }
        //            catch (Exception ex)
        //            {
        //                return StatusCode(
        //                    StatusCodes.Status500InternalServerError,
        //                    $"Error sending certificates: {ex.Message}"
        //                );
        //            }
        //        }



    }
}