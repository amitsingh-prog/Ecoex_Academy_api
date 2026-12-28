namespace Ecoeex_Academy_Api.Model
{
    // Table from db/activity.sql. Rows are only ever added.
    public class ActivityLog
    {
        public long ActivityId { get; set; }
        public DateTime OccurredAtUtc { get; set; }
        public string ActorType { get; set; } = null!;
        public int? ActorId { get; set; }
        public string? ActorEmail { get; set; }
        public string? RoleName { get; set; }
        public string Action { get; set; } = null!;
        public string Module { get; set; } = null!;
        public string? RecordType { get; set; }
        public string? RecordId { get; set; }
        public string? OldValues { get; set; }
        public string? NewValues { get; set; }
        public bool Success { get; set; }
        public string? Detail { get; set; }
        public string? IpAddress { get; set; }
    }
}
