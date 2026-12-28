using Ecoeex_Academy_Api.Data;
using Microsoft.EntityFrameworkCore;
using System.Globalization;

namespace Ecoex_Academy_Api.Services.Admin
{
    /// <summary>
    /// The "conducted on ..." line of a certificate. It comes from the course's sessions (tb_CourseSessions):
    /// the first start date to the last end date of the sessions that are switched on. Times there are India time.
    /// </summary>
    public static class CertificateDates
    {
        /// <summary>For example "conducted on 12-13 Sep 2026". Null when the course has no session dates.</summary>
        public static async Task<string?> TextAsync(AppDbContext context, int courseId, CancellationToken cancellationToken)
        {
            var sessions = await context.tb_CourseSessions.AsNoTracking()
                .Where(s => s.CourseID == courseId && s.IsActive)
                .Select(s => new { s.StartAt, s.EndAt })
                .ToListAsync(cancellationToken);

            if (sessions.Count == 0)
            {
                // The first two courses were run before sessions were kept here; their old dates stay.
                return courseId switch
                {
                    1 => "conducted on 19-20 Sep 2026",
                    2 => "conducted on 12-13 Sep 2026",
                    _ => null
                };
            }

            var first = sessions.Min(s => s.StartAt).Date;
            var last = sessions.Max(s => s.EndAt).Date;
            if (last < first) last = first;
            return "conducted on " + Range(first, last);
        }

        public static string Range(DateTime first, DateTime last)
        {
            var c = CultureInfo.InvariantCulture;
            if (first == last) return first.ToString("d MMM yyyy", c);
            if (first.Year == last.Year && first.Month == last.Month) return $"{first.Day}-{last.ToString("d MMM yyyy", c)}";
            if (first.Year == last.Year) return $"{first.ToString("d MMM", c)} - {last.ToString("d MMM yyyy", c)}";
            return $"{first.ToString("d MMM yyyy", c)} - {last.ToString("d MMM yyyy", c)}";
        }
    }
}
