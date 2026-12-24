using System.ComponentModel.DataAnnotations;

namespace Ecoeex_Academy_Api.Model
{
    public class Course
    {
        [Key]
        public int CourseID { get; set; }
        public string CourseCode { get; set; } = null!;
        public string Name { get; set; } = null!;
        public string? Description { get; set; }
        public decimal Price { get; set; }
        public string? ThumbnailUrl { get; set; }
        public DateTime? BatchStartDate { get; set; }
        public string? ZoomMeetingId { get; set; }
        public bool IsActive { get; set; }
        public DateTime CreatedAt { get; set; }
        public string? Status { get; set; }
        /// <summary>2: the site shows "Interested" instead of selling the course. Anything else behaves as 1.</summary>
        public int? Intrested { get; set; }

        public ICollection<OrderCourse> OrderCourses { get; set; } = new List<OrderCourse>();
        public ICollection<Enrollment> Enrollments { get; set; } = new List<Enrollment>();
        //public ICollection<Certificate> Certificates { get; set; } = new List<Certificate>();
        public ICollection<RecordingAccess> RecordingAccesses { get; set; } = new List<RecordingAccess>();
    }
}
