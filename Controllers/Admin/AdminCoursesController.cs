using Ecoex_Academy_Api.Services.Access;
using Ecoeex_Academy_Api.Data;
using Ecoeex_Academy_Api.Model;
using Ecoeex_Academy_Api.Services;
using Ecoex_Academy_Api.Services.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace Ecoex_Academy_Api.Controllers.Admin
{
    /// <summary>Add, change, switch on or off and delete the courses in tb_Courses.</summary>
    [ApiController]
    [Route("api/admin/courses")]
    [Authorize(Roles = "Admin")]
    public class AdminCoursesController : ControllerBase
    {
        private const string Completed = "Completed";
        private const string SameCode = "Another course already uses this course code.";

        private readonly AppDbContext _context;

        public AdminCoursesController(AppDbContext context) => _context = context;

        public record CourseRequest(
            string? CourseCode, string? Name, string? Description, decimal? Price, string? ThumbnailUrl,
            DateTime? BatchStartDate, string? ZoomMeetingId, bool IsActive, bool IsCompleted, decimal? OldPrice = null, int? Intrested = null);

        [Permit("courses.view")]
        [HttpGet("all")]
        public async Task<IActionResult> All()
        {
            var courses = await _context.tb_Courses.AsNoTracking().OrderBy(c => c.CourseCode).ToListAsync();
            return Ok(courses.Select(View));
        }

        [Permit("courses.view")]
        [HttpGet("{id:int}")]
        public async Task<IActionResult> One(int id)
        {
            var course = await _context.tb_Courses.AsNoTracking().FirstOrDefaultAsync(c => c.CourseID == id);
            return course == null ? Missing() : Ok(View(course));
        }

        [Permit("courses.add")]
        [HttpPost]
        public async Task<IActionResult> Create(CourseRequest request)
        {
            using var hold = await AdminSaveLock.EnterAsync();
            var problem = Check(request, null);
            if (problem != null) return BadRequest(new { message = problem });
            if (await CodeTakenAsync(request, 0)) return Conflict(new { message = SameCode });

            var course = new Course { CreatedAt = DateTime.UtcNow };
            Apply(course, request);
            _context.tb_Courses.Add(course);
            await _context.SaveChangesAsync();
            return Ok(new { message = "Course added.", courseId = course.CourseID });
        }

        [Permit("courses.edit")]
        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, CourseRequest request)
        {
            using var hold = await AdminSaveLock.EnterAsync();
            var course = await _context.tb_Courses.FirstOrDefaultAsync(c => c.CourseID == id);
            if (course == null) return Missing();
            var problem = Check(request, course);
            if (problem != null) return BadRequest(new { message = problem });
            if (await CodeTakenAsync(request, id)) return Conflict(new { message = SameCode });

            Apply(course, request);
            await _context.SaveChangesAsync();
            return Ok(new { message = "Course saved." });
        }

        [Permit("courses.edit")]
        [HttpPut("{id:int}/active")]
        public async Task<IActionResult> SetActive(int id, [FromQuery] bool value)
        {
            var course = await _context.tb_Courses.FirstOrDefaultAsync(c => c.CourseID == id);
            if (course == null) return Missing();

            course.IsActive = value;
            await _context.SaveChangesAsync();
            return Ok(new { message = value ? "Course is now active." : "Course is now inactive." });
        }

        public record DetailsRequest(
            string? Level, string? Duration, string? Language, string? Format, string? Certificate,
            string? OverviewTitle, string? Overview, string? OfferTitle, string? OfferText, string? Highlights,
            string? AudienceTitle, string? Audience, string? Tags, string? CtaTitle, string? CtaText);

        /// <summary>
        /// The text of the course's detail page: what was saved last, which may not be on the user site yet
        /// (hasDraft). A course with none yet gives empty fields.
        /// </summary>
        [Permit("courses.view")]
        [HttpGet("{id:int}/details")]
        public async Task<IActionResult> Details(int id)
        {
            var course = await _context.tb_Courses.AsNoTracking().FirstOrDefaultAsync(c => c.CourseID == id);
            if (course == null) return Missing();

            var d = await _context.tb_CourseDetails.AsNoTracking().FirstOrDefaultAsync(x => x.CourseID == id) ?? new CourseDetail();
            var draft = Draft(d);
            var shown = draft ?? Published(d);
            return Ok(new
            {
                courseId = course.CourseID,
                course.CourseCode,
                courseName = course.Name,
                course.IsActive,
                hasDraft = draft != null,
                shown.Level, shown.Duration, shown.Language, shown.Format, shown.Certificate,
                shown.OverviewTitle, shown.Overview, shown.OfferTitle, shown.OfferText, shown.Highlights,
                shown.AudienceTitle, shown.Audience, shown.Tags, shown.CtaTitle, shown.CtaText
            });
        }

        /// <summary>Keeps the text without showing it on the user site; Final Save (publish) does that.</summary>
        [Permit("courses.edit")]
        [HttpPut("{id:int}/details")]
        public async Task<IActionResult> SaveDetails(int id, DetailsRequest r)
        {
            using var hold = await AdminSaveLock.EnterAsync();
            if (!await _context.tb_Courses.AnyAsync(c => c.CourseID == id)) return Missing();
            var problem = CheckDetails(r);
            if (problem != null) return BadRequest(new { message = problem });

            var d = await _context.tb_CourseDetails.FirstOrDefaultAsync(x => x.CourseID == id);
            if (d == null) _context.tb_CourseDetails.Add(d = new CourseDetail { CourseID = id });

            static string? Text(string? value) =>
                string.IsNullOrWhiteSpace(value) ? null : value.Replace("\r\n", "\n").Trim();

            var typed = new DetailsRequest(
                Text(r.Level), Text(r.Duration), Text(r.Language), Text(r.Format), Text(r.Certificate),
                Text(r.OverviewTitle), Text(r.Overview), Text(r.OfferTitle), Text(r.OfferText), Text(r.Highlights),
                Text(r.AudienceTitle), Text(r.Audience), Text(r.Tags), Text(r.CtaTitle), Text(r.CtaText));

            // Text that is already on the site leaves nothing waiting.
            var waiting = typed != Published(d);
            d.DraftJson = waiting ? JsonSerializer.Serialize(typed) : null;
            d.UpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();
            return Ok(new { message = waiting ? "Saved. Click Final Save to show it on the user site." : "Saved. The user site already shows this." });
        }

        /// <summary>Final Save: puts the saved text on the user site.</summary>
        [Permit("courses.edit")]
        [HttpPost("{id:int}/details/publish")]
        public async Task<IActionResult> PublishDetails(int id)
        {
            using var hold = await AdminSaveLock.EnterAsync();
            if (!await _context.tb_Courses.AnyAsync(c => c.CourseID == id)) return Missing();

            var d = await _context.tb_CourseDetails.FirstOrDefaultAsync(x => x.CourseID == id);
            var draft = d == null ? null : Draft(d);
            if (d == null || draft == null) return BadRequest(new { message = "There is nothing new to show. Save your changes first." });

            (d.Level, d.Duration, d.Language, d.Format, d.Certificate) = (draft.Level, draft.Duration, draft.Language, draft.Format, draft.Certificate);
            (d.OverviewTitle, d.Overview, d.OfferTitle, d.OfferText, d.Highlights) = (draft.OverviewTitle, draft.Overview, draft.OfferTitle, draft.OfferText, draft.Highlights);
            (d.AudienceTitle, d.Audience, d.Tags, d.CtaTitle, d.CtaText) = (draft.AudienceTitle, draft.Audience, draft.Tags, draft.CtaTitle, draft.CtaText);
            d.DraftJson = null;
            d.UpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();
            return Ok(new { message = "Final Save done. The user site now shows these details." });
        }

        private static DetailsRequest Published(CourseDetail d) => new(
            d.Level, d.Duration, d.Language, d.Format, d.Certificate,
            d.OverviewTitle, d.Overview, d.OfferTitle, d.OfferText, d.Highlights,
            d.AudienceTitle, d.Audience, d.Tags, d.CtaTitle, d.CtaText);

        private static DetailsRequest? Draft(CourseDetail d) =>
            string.IsNullOrEmpty(d.DraftJson) ? null : JsonSerializer.Deserialize<DetailsRequest>(d.DraftJson);

        private static string? CheckDetails(DetailsRequest r)
        {
            var limits = new (string Label, string? Value, int Max)[]
            {
                ("Level", r.Level, 50), ("Duration", r.Duration, 50), ("Language", r.Language, 50),
                ("Format", r.Format, 50), ("Certificate", r.Certificate, 50),
                ("Overview heading", r.OverviewTitle, 200), ("Overview", r.Overview, 4000),
                ("Offer title", r.OfferTitle, 200), ("Offer text", r.OfferText, 1000),
                ("Course highlights", r.Highlights, 4000), ("Who should attend heading", r.AudienceTitle, 200),
                ("Who should attend", r.Audience, 4000), ("Tags", r.Tags, 500),
                ("Bottom banner heading", r.CtaTitle, 200), ("Bottom banner text", r.CtaText, 500)
            };
            var over = limits.FirstOrDefault(x => x.Value?.Trim().Length > x.Max);
            return over.Label == null ? null : $"{over.Label} can be up to {over.Max} characters.";
        }

        /// <summary>Only a course nobody has used can be deleted, so no order or registration is lost.</summary>
        [Permit("courses.delete")]
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id)
        {
            var course = await _context.tb_Courses.FirstOrDefaultAsync(c => c.CourseID == id);
            if (course == null) return Missing();

            var inUse = Conflict(new { message = "This course has orders, registrations, sessions or interested users, so it cannot be deleted. Make it inactive instead." });
            if (await _context.tb_OrderCourses.AnyAsync(x => x.CourseID == id) ||
                await _context.tb_Enrollments.AnyAsync(x => x.CourseID == id) ||
                await _context.tb_RecordingAccess.AnyAsync(x => x.CourseID == id) ||
                await _context.tb_SessionParticipant.AnyAsync(x => x.CourseID == id) ||
                await _context.tb_Certificate.AnyAsync(x => x.CourseID == id) ||
                await _context.UserInterestedCourses.AnyAsync(x => x.CourseID == id))
                return inUse;

            try
            {
                // Its page text goes with it, in the same save, so both are in the activity log.
                var details = await _context.tb_CourseDetails.Where(x => x.CourseID == id).ToListAsync();
                RecycleBin.Keep(_context, RecycleBin.Course, id, $"{course.CourseCode} - {course.Name}", HttpContext.Access().Email,
                    new object[] { course }.Concat(details));
                _context.tb_CourseDetails.RemoveRange(details);
                _context.tb_Courses.Remove(course);
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // Something else in the database still points at this course.
                return inUse;
            }

            return Ok(new { message = "Course moved to the Recycle Bin." });
        }

        private IActionResult Missing() => NotFound(new { message = "Course not found." });

        private static object View(Course c) => new
        {
            courseId = c.CourseID,
            c.CourseCode,
            c.Name,
            c.Description,
            c.Price,
            c.OldPrice,
            c.ThumbnailUrl,
            c.BatchStartDate,
            c.ZoomMeetingId,
            c.IsActive,
            isCompleted = c.Status == Completed,
            intrested = c.Intrested == 2 ? 2 : 1
        };

        private Task<bool> CodeTakenAsync(CourseRequest r, int ownId)
        {
            var code = r.CourseCode!.Trim();
            return _context.tb_Courses.AnyAsync(c => c.CourseID != ownId && c.CourseCode == code);
        }

        private static string? Check(CourseRequest r, Course? current)
        {
            if (string.IsNullOrWhiteSpace(r.CourseCode)) return "Course code is required.";
            if (r.CourseCode.Trim().Length > 20) return "Course code can be up to 20 characters.";
            if (string.IsNullOrWhiteSpace(r.Name)) return "Course name is required.";
            if (r.Name.Trim().Length > 150) return "Course name can be up to 150 characters.";
            if (r.Description?.Length > 4000) return "Description can be up to 4000 characters.";
            if (r.Price is null or < 0 or > 1000000) return "Enter a price from 0 to 10,00,000.";
            // 0 or empty means the course has no old price.
            if (r.OldPrice is < 0 or > 1000000) return "Enter an old price up to 10,00,000, or leave it empty.";
            if (r.OldPrice > 0 && r.OldPrice <= r.Price) return "Old price must be higher than the price, or left empty.";
            // The admin form no longer edits this; a value already on the course is sent back unchanged.
            if (r.ZoomMeetingId?.Trim().Length > 50 && r.ZoomMeetingId != current?.ZoomMeetingId) return "Zoom meeting ID can be up to 50 characters.";

            if (r.Intrested is not (null or 1 or 2)) return "Interested must be 1 or 2.";

            // A picture already on the course is kept as it is; a new one must be uploaded or be a web link.
            var picture = r.ThumbnailUrl?.Trim();
            if (!string.IsNullOrEmpty(picture) && picture != current?.ThumbnailUrl &&
                (picture.Length > 500 || !(KnowledgeContent.IsUploadedImage(picture) || IsWebLink(picture))))
                return "Upload a picture for the course.";

            return null;
        }

        private static bool IsWebLink(string value) =>
            Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == "https" || uri.Scheme == "http");

        private static void Apply(Course course, CourseRequest r)
        {
            static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

            course.CourseCode = r.CourseCode!.Trim();
            course.Name = r.Name!.Trim();
            course.Description = Text(r.Description);
            course.Price = r.Price!.Value;
            course.OldPrice = r.OldPrice > 0 ? r.OldPrice : null;
            course.ThumbnailUrl = Text(r.ThumbnailUrl);
            course.BatchStartDate = r.BatchStartDate?.Date;
            course.ZoomMeetingId = Text(r.ZoomMeetingId);
            course.IsActive = r.IsActive;
            // Left out of the request: keep what the course has, 1 for a new one.
            course.Intrested = r.Intrested ?? course.Intrested ?? 1;
            // The user site shows "Course Completed" for this value. Any other status is left alone.
            if (r.IsCompleted) course.Status = Completed;
            else if (course.Status == Completed) course.Status = null;
        }
    }
}
