using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace IbdaaAtelier.Web.Models.Catalog;

[Table("SizeGuides", Schema = "dbo")]
public sealed class SizeGuide
{
    [Key] public int SizeGuideId { get; set; }
    [Required, MaxLength(100)] public string SourceSlug { get; set; } = "";
    [Required] public string ColumnsJson { get; set; } = "[]";
    [Required] public string RowsJson { get; set; } = "[]";
    public bool IsDefault { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
