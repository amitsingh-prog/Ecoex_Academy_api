using Ecoeex_Academy_Api.Data;
using Ecoeex_Academy_Api.Model;
using Ecoeex_Academy_Api.Services;
using Ecoex_Academy_Api.Model;
using Ecoex_Academy_Api.Models;
using Ecoex_Academy_Api.Services.Academy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QRCoder;
using System.Security.Claims;
using System.Text.RegularExpressions;

namespace Ecoex_Academy_Api.Controllers.Academy
{
    // Moved from the Academy site's page handlers. The JSON returned is unchanged.
    // No [ApiController]: the handlers give their own messages for missing values.
    [Route("api/academy")]
    [AllowAnonymous]
    public class AcademyCatalogController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly ILogger<AcademyCatalogController> _logger;

        public AcademyCatalogController(AppDbContext context, ILogger<AcademyCatalogController> logger)
        {
            _context = context;
            _logger = logger;
        }

        private string ApiOrigin => $"{Request.Scheme}://{Request.Host}";

        [HttpGet("courses")]
        public async Task<IActionResult> Courses()
        {
            var origin = ApiOrigin;
            var courses = await _context.tb_Courses
                .OrderByDescending(s => s.CourseID)
                .Select(x => new
                {
                    courseId = x.CourseID,
                    courseCode = x.CourseCode,

                    name = x.Name,
                    description = x.Description,
                    price = x.Price,
                    oldPrice = x.OldPrice,
                    thumbnailUrl = CourseImage.Url(origin, x.ThumbnailUrl),
                    batchStartDate = x.BatchStartDate,
                    status = x.Status,
                    intrested = x.Intrested == 2 ? 2 : 1
                })
                .ToListAsync();

            return new JsonResult(courses);
        }

        [HttpGet("courses/recent")]
        public async Task<IActionResult> RecentCourses(int currentCourseId)
        {
            var origin = ApiOrigin;
            var courses = await _context.tb_Courses
                .Where(x => x.IsActive && x.CourseID != currentCourseId)
                .OrderByDescending(x => x.CreatedAt)
                .Take(2)
                .Select(x => new
                {
                    x.CourseID,
                    x.Name,
                    x.Price,
                    x.OldPrice,
                    ThumbnailUrl = CourseImage.Url(origin, x.ThumbnailUrl)
                })
                .ToListAsync();

            return new JsonResult(new
            {
                success = true,
                data = courses
            });
        }

        [HttpGet("courses/{courseId:int}")]
        public async Task<IActionResult> Course(int courseId)
        {
            var origin = ApiOrigin;


            var course = await _context.tb_Courses
                .Where(x => x.CourseID == courseId && x.IsActive)
                .Select(x => new
                {
                    x.CourseID,
                    x.CourseCode,
                    x.Name,
                    x.Description,
                    x.Price,
                    x.OldPrice,
                    ThumbnailUrl = CourseImage.Url(origin, x.ThumbnailUrl),
                    x.BatchStartDate,
                    //   x.ZoomMeetingId,
                    x.IsActive,
                    x.CreatedAt,
                    Intrested = x.Intrested == 2 ? 2 : 1
                })
                .FirstOrDefaultAsync();

            if (course == null)
            {
                return new JsonResult(new
                {
                    success = false,
                    message = "Course not found."
                });
            }

            return new JsonResult(new
            {
                success = true,
                data = course
            });
        }

        /// <summary>The detail page's text. Same rule as the course itself: active courses only.</summary>
        [HttpGet("courses/{courseId:int}/details")]
        public async Task<IActionResult> CourseDetails(int courseId)
        {
            var details = await (
                from d in _context.tb_CourseDetails.AsNoTracking()
                join c in _context.tb_Courses on d.CourseID equals c.CourseID
                where d.CourseID == courseId && c.IsActive
                select new
                {
                    d.Level, d.Duration, d.Language, d.Format, d.Certificate,
                    d.OverviewTitle, d.Overview, d.OfferTitle, d.OfferText, d.Highlights,
                    d.AudienceTitle, d.Audience, d.Tags, d.CtaTitle, d.CtaText
                }).FirstOrDefaultAsync();

            // No details is not an error: the page then shows only what the course itself has.
            return new JsonResult(new { success = true, data = details });
        }

        [HttpGet("certificates/verify")]
        public async Task<IActionResult> VerifyCertificate(
            string certificateLast6)
        {
            // Validate input
            if (string.IsNullOrWhiteSpace(certificateLast6) ||
                !Regex.IsMatch(certificateLast6, @"^[a-zA-Z0-9]{6}$"))
            {
                return new JsonResult(new
                {
                    found = false,
                    message = "Please enter exactly 6 alphanumeric characters of the Certificate ID."
                });
            }

            try
            {
                certificateLast6 = certificateLast6.Trim();

                // Verify certificate using JOIN
                var result = await (
                    from c in _context.tb_Certificate.AsNoTracking()

                    join s in _context.tb_SessionParticipant.AsNoTracking()
                     on c.ParticipantId equals s.Id

                    join u in _context.tb_Users.AsNoTracking()
                        on s.UserID equals u.UserId

                    where c.CertificateId.EndsWith(certificateLast6)

                    select new
                    {
                        name = u.Name,
                        certificateId = c.CertificateId
                    }

                ).FirstOrDefaultAsync();

                // Certificate not found
                if (result == null)
                {
                    return new JsonResult(new
                    {
                        found = false,
                        message = "Certificate not found. Please check your Certificate ID."
                    });
                }

                // Certificate verified
                return new JsonResult(new
                {
                    found = true,
                    name = result.name,
                    certificateId = result.certificateId
                });
            }
            catch (Exception ex)
            {
                // Log exception here if ILogger is injected
                _logger.LogError(ex, "An error occurred while verifying the certificate.");
                _logger.LogError(ex.Message, "An error occurred while verifying the certificate.");
                _logger.LogError(ex.InnerException.Message, "An error occurred while verifying the certificate.");
                return new ObjectResult(new
                {
                    found = false,
                    message = "An error occurred while verifying the certificate."
                })
                {
                    StatusCode = 500
                };
            }
        }
    }
}
