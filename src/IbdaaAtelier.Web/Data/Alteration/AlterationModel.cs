using System.ComponentModel.DataAnnotations;

namespace IbdaaAtelier.Web.Data.Alteration;

public sealed class AlterationMeasurement
{
    [Required,StringLength(100)] public string Name { get; set; } = "";
    [Required,StringLength(100)] public string NameAr { get; set; } = "";
    public string Unit { get; set; } = "cm";
    public bool IsRequired { get; set; } = true;
}

public sealed class AlterationModel
{
    public int? Id { get; set; }
    public string? Version { get; set; }
    public string Code => Id.HasValue ? $"ALT-{Id.Value}" : "";
    [Required,StringLength(150)] public string Name { get; set; } = "";
    [Required,StringLength(150)] public string NameAr { get; set; } = "";
    [Range(1,2)] public byte PriceType { get; set; } = 1;
    [Required,StringLength(25)] public string Price { get; set; } = "";
    [Range(1,int.MaxValue)] public int? WorkMinutes { get; set; }
    [StringLength(500)] public string? Description { get; set; }
    [Microsoft.AspNetCore.Mvc.ModelBinding.BindNever] public string? ImageName { get; set; }
    public bool IsActive { get; set; }
    public List<AlterationMeasurement> Measurements { get; set; } = [];
}
