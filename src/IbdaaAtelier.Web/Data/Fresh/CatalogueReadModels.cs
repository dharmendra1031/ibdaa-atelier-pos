using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace IbdaaAtelier.Web.Data.Fresh;

// Read models for the accepted fresh SQL catalogue; not a migration model.
[Table("Categories", Schema = "dbo")]
public sealed class FreshCategory
{
    [Key]
    public int CategoryId { get; set; }
    public int? ParentCategoryId { get; set; }
    public byte CategoryType { get; set; }
    [Column(TypeName = "nvarchar(100)")]
    public string Name { get; set; } = null!;
    [Column(TypeName = "nvarchar(100)")]
    public string NameAr { get; set; } = null!;
    [Column(TypeName = "nvarchar(1000)")]
    public string? Description { get; set; }
    [Column(TypeName = "nvarchar(1000)")]
    public string? DescriptionAr { get; set; }
    [Column(TypeName = "nvarchar(260)")]
    public string? ImagePath { get; set; }
    public short DisplayOrder { get; set; }
    public bool IsActive { get; set; }
}

[Table("Products", Schema = "dbo")]
public sealed class FreshProduct
{
    [Key]
    public int ProductId { get; set; }
    public int CategoryId { get; set; }
    public byte CategoryType { get; set; }
    [Column(TypeName = "varchar(20)")]
    public string ProductCode { get; set; } = null!;
    public byte ProductType { get; set; }
    [Column(TypeName = "nvarchar(150)")]
    public string Name { get; set; } = null!;
    [Column(TypeName = "nvarchar(150)")]
    public string NameAr { get; set; } = null!;
    [Column(TypeName = "nvarchar(2000)")]
    public string? Description { get; set; }
    [Column(TypeName = "nvarchar(2000)")]
    public string? DescriptionAr { get; set; }
    [Column(TypeName = "decimal(18,3)")]
    public decimal RegularPrice { get; set; }
    [Column(TypeName = "decimal(18,3)")]
    public decimal? DiscountPrice { get; set; }
    public short? EstimatedMinutes { get; set; }
    public int? SizeGuideId { get; set; }
    public short DisplayOrder { get; set; }
    public bool IsActive { get; set; }
    [Timestamp]
    [Column(TypeName = "rowversion")]
    public byte[] RowVersion { get; set; } = [];
}

[Table("ProductImages", Schema = "dbo")]
public sealed class FreshProductImage
{
    [Key]
    public int ImageId { get; set; }
    public int ProductId { get; set; }
    [Column(TypeName = "nvarchar(260)")]
    public string ImagePath { get; set; } = null!;
    public short DisplayOrder { get; set; }
    public bool IsPrimary { get; set; }
    public bool IsActive { get; set; }
}

[Table("ProductOptions", Schema = "dbo")]
public sealed class FreshProductOption
{
    [Key]
    public int OptionId { get; set; }
    public int ProductId { get; set; }
    public byte OptionType { get; set; }
    [Column(TypeName = "nvarchar(100)")]
    public string Name { get; set; } = null!;
    [Column(TypeName = "nvarchar(100)")]
    public string NameAr { get; set; } = null!;
    [Column(TypeName = "char(7)")]
    public string? HexCode { get; set; }
    public short DisplayOrder { get; set; }
    public bool IsActive { get; set; }
}

[Table("MeasurementDefinitions", Schema = "dbo")]
public sealed class FreshMeasurementDefinition
{
    [Key]
    public int MeasurementId { get; set; }
    public int? CategoryId { get; set; }
    public int? ProductId { get; set; }
    [Column(TypeName = "varchar(40)")]
    public string FieldCode { get; set; } = null!;
    [Column(TypeName = "nvarchar(100)")]
    public string Name { get; set; } = null!;
    [Column(TypeName = "nvarchar(100)")]
    public string NameAr { get; set; } = null!;
    [Column(TypeName = "varchar(10)")]
    public string? Unit { get; set; }
    public byte InputType { get; set; }
    [Column(TypeName = "decimal(9,2)")]
    public decimal? MinValue { get; set; }
    [Column(TypeName = "decimal(9,2)")]
    public decimal? MaxValue { get; set; }
    [Column(TypeName = "nvarchar(4000)")]
    public string? OptionsJson { get; set; }
    public bool IsRequired { get; set; }
    public short DisplayOrder { get; set; }
    public bool IsActive { get; set; }
}

[Table("SizeGuides", Schema = "dbo")]
public sealed class FreshSizeGuide
{
    [Key]
    public int SizeGuideId { get; set; }
    [Column(TypeName = "nvarchar(100)")]
    public string Name { get; set; } = null!;
    [Column(TypeName = "nvarchar(max)")]
    public string GuideJson { get; set; } = null!;
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; }
}

[Table("SizeChartValues", Schema = "dbo")]
[PrimaryKey(nameof(SizeOptionId), nameof(MeasurementId))]
public sealed class FreshSizeChartValue
{
    public int SizeOptionId { get; set; }
    public int ProductId { get; set; }
    public byte OptionType { get; set; }
    public int MeasurementId { get; set; }
    public byte InputType { get; set; }
    [Column(TypeName = "decimal(9,2)")]
    public decimal Value { get; set; }
}

[Table("Countries", Schema = "dbo")]
public sealed class FreshCountry
{
    [Key]
    public byte CountryId { get; set; }
    [Column(TypeName = "char(2)")]
    public string CountryCode { get; set; } = null!;
    [Column(TypeName = "nvarchar(60)")]
    public string Name { get; set; } = null!;
    [Column(TypeName = "nvarchar(60)")]
    public string NameAr { get; set; } = null!;
    [Column(TypeName = "varchar(6)")]
    public string PhoneCode { get; set; } = null!;
    public short DeliveryDays { get; set; }
    [Column(TypeName = "decimal(18,3)")]
    public decimal? ShippingCharge { get; set; }
    [Column(TypeName = "nvarchar(4000)")]
    public string AddressRulesJson { get; set; } = null!;
    public bool IsActive { get; set; }
}
