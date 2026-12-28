using System.ComponentModel.DataAnnotations;

namespace Ecoeex_Academy_Api.Model
{
    // Tables added for the admin bulk features (db/admin_bulk.sql).

    public class CourseSession
    {
        [Key]
        public int SessionId { get; set; }
        public int CourseID { get; set; }
        public string Title { get; set; } = null!;

        // India time, as printed in the email.
        public DateTime StartAt { get; set; }
        public DateTime EndAt { get; set; }

        public string ZoomLink { get; set; } = null!;
        public string MeetingId { get; set; } = null!;
        public string Passcode { get; set; } = null!;
        public string? ChatLink { get; set; }
        public bool IsActive { get; set; } = true;
        public string CreatedBy { get; set; } = null!;
        public DateTime CreatedAt { get; set; }
        public string? UpdatedBy { get; set; }
        public DateTime? UpdatedAt { get; set; }

        public Course? Course { get; set; }
    }

    public class ReminderSchedule
    {
        [Key]
        public int ScheduleId { get; set; }
        public int SessionId { get; set; }
        public DateTime SendAtUtc { get; set; }
        public string Status { get; set; } = "Scheduled";
        // The id of the queued job. The column keeps its old name, so the table does not change.
        public string? HangfireJobId { get; set; }
        public string CreatedBy { get; set; } = null!;
        public DateTime CreatedAt { get; set; }
        public DateTime? CompletedAt { get; set; }

        public CourseSession? Session { get; set; }
    }

    public class EmailDispatch
    {
        [Key]
        public int DispatchId { get; set; }
        public string MailType { get; set; } = null!;
        public int UserId { get; set; }
        public int? OrderId { get; set; }
        public int? SessionId { get; set; }
        public int? ScheduleId { get; set; }
        public string Status { get; set; } = "Queued";
        public string? Response { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? SentAt { get; set; }

        public User? User { get; set; }
    }
}
