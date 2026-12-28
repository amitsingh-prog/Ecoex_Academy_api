using System.ComponentModel.DataAnnotations;

namespace Ecoeex_Academy_Api.Model
{
    /// <summary>The text of a course's detail page (tb_CourseDetails), one row per course.</summary>
    public class CourseDetail
    {
        [Key]
        public int CourseDetailId { get; set; }
        public int CourseID { get; set; }
        public string? Level { get; set; }
        public string? Duration { get; set; }
        public string? Language { get; set; }
        public string? Format { get; set; }
        public string? Certificate { get; set; }
        public string? OverviewTitle { get; set; }
        public string? Overview { get; set; }
        public string? OfferTitle { get; set; }
        public string? OfferText { get; set; }
        public string? Highlights { get; set; }
        public string? AudienceTitle { get; set; }
        public string? Audience { get; set; }
        public string? Tags { get; set; }
        public string? CtaTitle { get; set; }
        public string? CtaText { get; set; }
        public DateTime UpdatedAt { get; set; }
        /// <summary>Text saved but not yet "Final Saved", as JSON. The user site never reads it.</summary>
        public string? DraftJson { get; set; }
    }
}
