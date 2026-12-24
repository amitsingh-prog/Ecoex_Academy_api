using Ecoeex_Academy_Api.Data;
using Ecoeex_Academy_Api.Model;
using Ecoeex_Academy_Api.Services;
using Ecoex_Academy_Api.Services.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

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
            DateTime? BatchStartDate, string? ZoomMeetingId, bool IsActive, bool IsCompleted, int? Intrested);

        [HttpGet("all")]
        public async Task<IActionResult> All()
        {
            var courses = await _context.tb_Courses.AsNoTracking().OrderBy(c => c.CourseCode).ToListAsync();
            return Ok(courses.Select(View));
        }

        [HttpGet("{id:int}")]
        public async Task<IActionResult> One(int id)
        {
            var course = await _context.tb_Courses.AsNoTracking().FirstOrDefaultAsync(c => c.CourseID == id);
            return course == null ? Missing() : Ok(View(course));
        }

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

        [HttpPut("{id:int}/active")]
        public async Task<IActionResult> SetActive(int id, [FromQuery] bool value)
        {
            var course = await _context.tb_Courses.FirstOrDefaultAsync(c => c.CourseID == id);
            if (course == null) return Missing();

            course.IsActive = value;
            await _context.SaveChangesAsync();
            return Ok(new { message = value ? "Course is now active." : "Course is now inactive." });
        }

        /// <summary>Only a course nobody has used can be deleted, so no order or registration is lost.</summary>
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
                await _context.user_intrested_courses.AnyAsync(x => x.CourseID == id))
                return inUse;

            try
            {
                _context.tb_Courses.Remove(course);
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // Something else in the database still points at this course.
                return inUse;
            }

            return Ok(new { message = "Course deleted." });
        }

        private IActionResult Missing() => NotFound(new { message = "Course not found." });

        private static object View(Course c) => new
        {
            courseId = c.CourseID,
            c.CourseCode,
            c.Name,
            c.Description,
            c.Price,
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
            if (r.ZoomMeetingId?.Trim().Length > 50) return "Zoom meeting ID can be up to 50 characters.";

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
