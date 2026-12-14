namespace IbdaaAtelier.Web.Data.Alteration;

public sealed record AlterationBookingOption(int Id,string Name,string NameAr,byte PriceType,decimal Price,int WorkMinutes,List<AlterationMeasurement> Measurements,string Version)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string? ImageName { get; init; }
    public bool HasImage => ImageName is not null;
}
public sealed record AlterationEnteredValue(int Index,decimal? Current,decimal? Target);
public sealed record AlterationDraftLine(int ServiceId,string Version,int Quantity,decimal Price,string? Garment,string? Instructions,List<AlterationEnteredValue> Measurements,[property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? TailorId=null);
public sealed record AlterationBookedValue(string Name,string NameAr,string Unit,bool IsRequired,decimal? Current,decimal? Target);
public sealed record AlterationBookedLine(string Name,string NameAr,decimal Price,int Quantity,int WorkMinutes,string? Garment,string? Instructions,List<AlterationBookedValue> Measurements);
public sealed record AlterationDeliveryPolicyPreview(string Region,int? WorkingDays,DateOnly? PolicyDate,bool? AutomaticAssignment,DateOnly? CapacityCompletion=null,DateOnly? EstimatedDelivery=null,string CapacityStatus="not-configured");
public sealed record AlterationDraft(long Id,string CustomerName,string Mobile,decimal Total,long WorkMinutes,List<AlterationBookedLine> Lines)
{
    public AlterationDeliveryPolicyPreview? DeliveryPolicy {get;init;}
}
