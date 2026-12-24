using Ecoeex_Academy_Api.Data;
using Ecoex_Academy_Api.Services.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Ecoex_Academy_Api.Controllers.Admin
{
    /// <summary>Users who asked about a course.</summary>
    [ApiController]
    [Route("api/admin/interests")]
    [Authorize(Roles = "Admin")]
    public class AdminInterestsController : ControllerBase
    {
        private const int PageSize = 20;
        private static readonly TimeSpan India = new(5, 30, 0);

        private readonly AppDbContext _context;

        public AdminInterestsController(AppDbContext context) => _context = context;

        /// <summary>From and To are whole days in India time, both included. Left out, they mean today.</summary>
        [HttpGet]
        public async Task<IActionResult> List(
            [FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] int? courseId, [FromQuery] int page = 1)
        {
            var today = SessionText.NowInIndia().Date;
            var first = (from ?? today).Date;
            var last = (to ?? today).Date;
            if (first > last) return BadRequest(new { message = "The From date must be on or before the To date." });
            if (first.Year < 2000 || last.Year > 2100) return BadRequest(new { message = "Enter a valid date." });

            var start = first - India;
            var end = last.AddDays(1) - India;
            // Only courses that are set to "Interested" now. Older rows stay saved and come back if it is set again.
            var query = _context.user_intrested_courses.AsNoTracking()
                .Where(x => x.Course!.Intrested == 2)
                .Where(x => x.CreatedAt >= start && x.CreatedAt < end && (courseId == null || x.CourseID == courseId));

            var total = await query.CountAsync();
            var rows = await query
                .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
                .Skip((Math.Max(1, page) - 1) * PageSize).Take(PageSize)
                .Select(x => new
                {
                    x.Id,
                    userName = x.User!.Name,
                    email = x.User.Email,
                    mobile = x.User.Mobile,
                    courseName = x.Course!.Name,
                    x.CreatedAt,
                    x.UpdatedAt
                })
                .ToListAsync();

            return Ok(new
            {
                total,
                pageSize = PageSize,
                items = rows.Select(x => new
                {
                    x.Id,
                    x.userName,
                    x.email,
                    x.mobile,
                    x.courseName,
                    // Marked as UTC so the browser can show India time.
                    createdAt = DateTime.SpecifyKind(x.CreatedAt, DateTimeKind.Utc),
                    updatedAt = DateTime.SpecifyKind(x.UpdatedAt, DateTimeKind.Utc)
                })
            });
        }

        /// <summary>The courses for the filter: only those set to "Interested".</summary>
        [HttpGet("courses")]
        public async Task<IActionResult> Courses() => Ok(await _context.tb_Courses.AsNoTracking()
            .Where(c => c.Intrested == 2)
            .OrderBy(c => c.Name)
            .Select(c => new { courseId = c.CourseID, name = c.Name })
            .ToListAsync());
    }
}
