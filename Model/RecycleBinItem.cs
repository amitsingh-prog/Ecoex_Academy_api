using System.ComponentModel.DataAnnotations;

namespace Ecoex_Academy_Api.Model
{
    /// <summary>
    /// A deleted record that can still be put back (tb_RecycleBin). Data holds the deleted rows; for a
    /// knowledge card or section, which stay in their own tables, it holds only what was deleted with it.
    /// </summary>
    public class RecycleBinItem
    {
        [Key]
        public int Id { get; set; }
        public string ItemType { get; set; } = "";
        public int ItemId { get; set; }
        public string Title { get; set; } = "";
        public string? Data { get; set; }
        public string? DeletedBy { get; set; }
        public DateTime DeletedAt { get; set; }
    }
}
