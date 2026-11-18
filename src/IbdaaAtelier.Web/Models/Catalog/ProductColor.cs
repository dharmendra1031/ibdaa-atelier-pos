using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace IbdaaAtelier.Web.Models.Catalog;

[Table("ProductColors", Schema = "dbo")]
public sealed class ProductColor
{
    [Key] public int ColorId { get; set; }
    public int ProductId { get; set; }
    [Required, MaxLength(100)] public string Name { get; set; } = "";
    [MaxLength(100)] public string? NameEn { get; set; }
    [MaxLength(7)] public string? HexCode { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;
}
