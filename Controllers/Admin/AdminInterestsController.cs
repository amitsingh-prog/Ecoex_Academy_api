using ClosedXML.Excel;
using Ecoeex_Academy_Api.Model;
using Ecoex_Academy_Api.Services.Access;
using Ecoex_Academy_Api.Services.Activity;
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
        private readonly ActivityLogger _log;

        public AdminInterestsController(AppDbContext context, ActivityLogger log)
        {
            _context = context;
            _log = log;
        }

        /// <summary>From and To are whole days in India time, both included. Left out, they mean today.</summary>
        [Permit("interests.view")]
        [HttpGet]
        public async Task<IActionResult> List(
            [FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] int? courseId, [FromQuery] int page = 1)
        {
            var (query, _, _, problem) = Filter(from, to, courseId);
            if (problem != null) return BadRequest(new { message = problem });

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

        /// <summary>The same rows as the list, all of them, as an Excel file.</summary>
        [Permit("interests.export")]
        [HttpGet("export")]
        public async Task<IActionResult> Export(
            [FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] int? courseId)
        {
            var (query, first, last, problem) = Filter(from, to, courseId);
            if (problem != null) return BadRequest(new { message = problem });

            var rows = await query
                .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
                .Select(x => new { x.User!.Name, x.User.Email, x.User.Mobile, Course = x.Course!.Name, x.CreatedAt })
                .ToListAsync();

            using var book = new XLWorkbook();
            var sheet = book.Worksheets.Add("Interested courses");
            string[] headers = { "No.", "User name", "Email", "Mobile", "Course name", "Created date (IST)" };
            for (var i = 0; i < headers.Length; i++) sheet.Cell(1, i + 1).Value = headers[i];
            sheet.Row(1).Style.Font.Bold = true;
            sheet.SheetView.FreezeRows(1);

            for (var r = 0; r < rows.Count; r++)
            {
                var x = rows[r];
                sheet.Cell(r + 2, 1).Value = r + 1;
                sheet.Cell(r + 2, 2).Value = x.Name;
                sheet.Cell(r + 2, 3).Value = x.Email;
                sheet.Cell(r + 2, 4).Value = x.Mobile;
                sheet.Cell(r + 2, 5).Value = x.Course;
                sheet.Cell(r + 2, 6).Value = x.CreatedAt + India;
                sheet.Cell(r + 2, 6).Style.DateFormat.Format = "dd mmm yyyy, h:mm AM/PM";
            }

            // Fixed widths: measuring the text needs fonts that a server may not have.
            double[] widths = { 7, 28, 34, 16, 46, 24 };
            for (var i = 0; i < widths.Length; i++) sheet.Column(i + 1).Width = widths[i];

            using var memory = new MemoryStream();
            book.SaveAs(memory);

            await _log.WriteAsync("Export", "interests", true,
                $"Interested courses from {first:yyyy-MM-dd} to {last:yyyy-MM-dd}, {rows.Count} rows");
            return File(memory.ToArray(), ExcelSheet.ContentType, "interested-courses.xlsx");
        }

        // The rows for the chosen days and course, used by the list and the export alike.
        private (IQueryable<UserInterestedCourse> Query, DateTime First, DateTime Last, string? Problem) Filter(
            DateTime? from, DateTime? to, int? courseId)
        {
            var today = SessionText.NowInIndia().Date;
            var first = (from ?? today).Date;
            var last = (to ?? today).Date;
            var query = _context.UserInterestedCourses.AsNoTracking();
            if (first > last) return (query, first, last, "The From date must be on or before the To date.");
            if (first.Year < 2000 || last.Year > 2100) return (query, first, last, "Enter a valid date.");

            var start = first - India;
            var end = last.AddDays(1) - India;
            // Only courses that are set to "Interested" now. Older rows stay saved and come back if it is set again.
            query = query
                .Where(x => x.Course!.Intrested == 2)
                .Where(x => x.CreatedAt >= start && x.CreatedAt < end && (courseId == null || x.CourseID == courseId));
            return (query, first, last, null);
        }

        /// <summary>The courses for the filter: only those set to "Interested".</summary>
        [Permit("interests.view")]
        [HttpGet("courses")]
        public async Task<IActionResult> Courses() => Ok(await _context.tb_Courses.AsNoTracking()
            .Where(c => c.Intrested == 2)
            .OrderBy(c => c.Name)
            .Select(c => new { courseId = c.CourseID, name = c.Name })
            .ToListAsync());
    }
}
