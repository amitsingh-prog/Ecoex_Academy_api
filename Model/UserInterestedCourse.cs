using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Ecoeex_Academy_Api.Model
{
    /// <summary>A user who asked about a course (db/interested_courses.sql). Times are UTC.</summary>
    public class UserInterestedCourse
    {
        [Key, Column("id")]
        public int Id { get; set; }

        [Column("user_id")]
        public int UserId { get; set; }

        [Column("course_id")]
        public int CourseID { get; set; }

        [Column("created_at")]
        public DateTime CreatedAt { get; set; }

        [Column("updated_at")]
        public DateTime UpdatedAt { get; set; }

        public User? User { get; set; }
        public Course? Course { get; set; }
    }
}
