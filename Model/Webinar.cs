using System.ComponentModel.DataAnnotations;

namespace Ecoex_Academy_Api.Model
{
    public static class WebinarStatus
    {
        public const string NotSent = "Not sent";
        public const string Sending = "Sending";
        public const string Sent = "Sent";
        public const string Failed = "Failed";
        /// <summary>An address that asked for no more webinar mails.</summary>
        public const string Unsubscribed = "Unsubscribed";
    }

    /// <summary>One webinar invitation: the mail that goes out and the meeting it is about.</summary>
    public class Webinar
    {
        [Key]
        public int WebinarId { get; set; }
        public string Subject { get; set; } = "";
        /// <summary>The name shown as the sender; null for a mail saved before there was one.</summary>
        public string? SenderName { get; set; }
        public string BodyFileName { get; set; } = "";
        public string BodyHtml { get; set; } = "";
        /// <summary>The blocks of the mail as JSON; null for a mail that is only the uploaded page.</summary>
        public string? BodyBlocks { get; set; }
        public string ZoomLink { get; set; } = "";
        public string MeetingId { get; set; } = "";
        public string Passcode { get; set; } = "";
        /// <summary>India time, like session times.</summary>
        public DateTime WebinarDate { get; set; }
        public string Status { get; set; } = WebinarStatus.NotSent;
        public DateTime? SentAt { get; set; }
        public string? Response { get; set; }
        public string CreatedBy { get; set; } = "";
        public DateTime CreatedAt { get; set; }
        /// <summary>Also the time a mail was queued, so one that never ran can be sent again.</summary>
        public DateTime? UpdatedAt { get; set; }

        public List<WebinarRecipient> Recipients { get; set; } = new();
    }

    /// <summary>One address on a webinar mail. Kind is "to", "cc" or "bcc".</summary>
    public class WebinarRecipient
    {
        [Key]
        public int RecipientId { get; set; }
        public int WebinarId { get; set; }
        public string Email { get; set; } = "";
        public string Kind { get; set; } = "to";
        public string Status { get; set; } = WebinarStatus.NotSent;
        public DateTime? SentAt { get; set; }
    }
}
