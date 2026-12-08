using System.ComponentModel.DataAnnotations;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed record FreshCategoryRow(int Id,int? ParentId,byte Type,string Name,string NameAr,string? ParentName,bool Active);
public sealed record FreshCategoryPage(IReadOnlyList<FreshCategoryRow> Rows,int? Before,string Search="");
public abstract class FreshCategoryForm
{
    [Required,StringLength(100)] public string Name {get;set;}="";
    [Required,StringLength(100)] public string NameAr {get;set;}="";
    [Microsoft.AspNetCore.Mvc.ModelBinding.Validation.ValidateNever] public List<FreshMeasurementCreateForm> Measurements {get;set;}=[];
}
public sealed class FreshCategoryCreateForm:FreshCategoryForm
{
    [Range(1,int.MaxValue)] public int? ParentId {get;set;}
    [Range(1,2)] public byte CategoryType {get;set;}=1;
}
public sealed class FreshCategoryEditForm:FreshCategoryForm
{
    [Range(1,int.MaxValue)] public int CategoryId {get;set;}
    [Required,StringLength(100)] public string OriginalName {get;set;}="";
    [Required,StringLength(100)] public string OriginalNameAr {get;set;}="";
}
public sealed class FreshProductCreateForm
{
    [Range(1,int.MaxValue)] public int CategoryId {get;set;}
    [Range(1,3)] public byte ProductType {get;set;}=1;
    [Required,StringLength(20)] public string ProductCode {get;set;}="";
    [Required,StringLength(150)] public string Name {get;set;}="";
    [Required,StringLength(150)] public string NameAr {get;set;}="";
    [Range(typeof(decimal),"0.001","999999999999999.999")] public decimal RegularPrice {get;set;}
    [Range(typeof(decimal),"0.001","999999999999999.999")] public decimal? DiscountPrice {get;set;}
    [Range(1,32767)] public short? EstimatedMinutes {get;set;}
    public bool Active {get;set;}
    [Microsoft.AspNetCore.Mvc.ModelBinding.Validation.ValidateNever] public List<FreshMeasurementCreateForm> Measurements {get;set;}=[];
    [Microsoft.AspNetCore.Mvc.ModelBinding.Validation.ValidateNever] public List<FreshOptionCreateForm> Options {get;set;}=[];
}
public sealed class FreshCatalogueDuplicateException:Exception {}
