using System.ComponentModel.DataAnnotations.Schema;

namespace Ecoeex_Academy_Api.Model
{
    public static class KnowledgeStatus
    {
        public const string Active = "active";
        public const string Inactive = "inactive";

        public static bool IsValid(string? status) => status is Active or Inactive;
    }

    [Table("knowledge_settings")]
    public class KnowledgeSettings
    {
        [Column("id")] public int Id { get; set; }
        [Column("logo_url")] public string? LogoUrl { get; set; }
        [Column("header_title")] public string? HeaderTitle { get; set; }
        [Column("header_description")] public string? HeaderDescription { get; set; }
        [Column("header_image_url")] public string? HeaderImageUrl { get; set; }
        [Column("updated_at")] public DateTime? UpdatedAt { get; set; }
    }

    [Table("knowledge_master")]
    public class KnowledgeMaster
    {
        [Column("id")] public int Id { get; set; }
        [Column("title")] public string Title { get; set; } = "";
        [Column("slug")] public string Slug { get; set; } = "";
        [Column("short_description")] public string? ShortDescription { get; set; }
        [Column("image_url")] public string? ImageUrl { get; set; }
        [Column("sort_order")] public int SortOrder { get; set; }
        [Column("status")] public string Status { get; set; } = KnowledgeStatus.Inactive;
        [Column("is_deleted")] public bool IsDeleted { get; set; }
        [Column("created_at")] public DateTime CreatedAt { get; set; }
        [Column("updated_at")] public DateTime? UpdatedAt { get; set; }
        [Column("created_by")] public int? CreatedBy { get; set; }
        [Column("page_json")] public string? PageJson { get; set; }
    }

    [Table("knowledge_master_details")]
    public class KnowledgeDetail
    {
        [Column("id")] public int Id { get; set; }
        [Column("knowledge_master_id")] public int KnowledgeMasterId { get; set; }
        [Column("section_title")] public string SectionTitle { get; set; } = "";
        [Column("menu_name")] public string MenuName { get; set; } = "";
        [Column("card_text")] public string? CardText { get; set; }
        [Column("label")] public string? Label { get; set; }
        [Column("description")] public string? Description { get; set; }
        [Column("image_url")] public string? ImageUrl { get; set; }
        [Column("blocks_json")] public string? BlocksJson { get; set; }
        [Column("sort_order")] public int SortOrder { get; set; }
        [Column("status")] public string Status { get; set; } = KnowledgeStatus.Inactive;
        [Column("is_deleted")] public bool IsDeleted { get; set; }
        [Column("created_at")] public DateTime CreatedAt { get; set; }
        [Column("updated_at")] public DateTime? UpdatedAt { get; set; }
    }
}
