using System.Globalization;

namespace Ecoex_Academy_Api.Services.Admin
{
    /// <summary>How a session's date and time are written in the emails.</summary>
    public static class SessionText
    {
        private static readonly CultureInfo English = CultureInfo.InvariantCulture;

        public static string Dates(DateTime start, DateTime end)
        {
            if (start.Date == end.Date) return start.ToString("d MMMM yyyy", English);
            if (start.Year == end.Year && start.Month == end.Month)
                return $"{start.Day}–{end.ToString("d MMMM yyyy", English)}";

            var from = start.ToString(start.Year == end.Year ? "d MMMM" : "d MMMM yyyy", English);
            return $"{from} – {end.ToString("d MMMM yyyy", English)}";
        }

        public static string Times(DateTime start, DateTime end) =>
            $"{start.ToString("h:mm tt", English)} – {end.ToString("h:mm tt", English)} (IST)";

        public static string Attendance(DateTime start, DateTime end) =>
            ((end.Date - start.Date).Days + 1) switch
            {
                1 => "Attendance is required to be eligible for the certificate.",
                2 => "Attendance across both days is required to be eligible for the certificate.",
                _ => "Attendance on all days is required to be eligible for the certificate."
            };

        /// <summary>The time now in India, which is how session times are entered.</summary>
        public static DateTime NowInIndia() =>
            TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("India Standard Time"));
    }
}
