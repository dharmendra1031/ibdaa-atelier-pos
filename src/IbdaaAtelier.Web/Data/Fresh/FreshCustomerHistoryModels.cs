namespace IbdaaAtelier.Web.Data.Fresh;

public sealed record FreshHistoryOrder(long Id,string Invoice,byte Channel,byte Status,DateTime CreatedUtc,DateOnly Delivery);
public sealed record FreshHistoryPage(long CustomerId,string Name,IReadOnlyList<FreshHistoryOrder> Orders,long? Before);
public sealed record FreshHistoryItem(long Id,string Product,string ProductAr,int Quantity,string? Size,string? Color,byte Status);
public sealed record FreshHistoryOrderPage(long CustomerId,FreshHistoryOrder Order,IReadOnlyList<FreshHistoryItem> Items,long? After);
public sealed record FreshHistoryMeasurement(string Name,string NameAr,string? Unit,string? EntryUnit,byte? Method,decimal? Numeric,string? Text);
public sealed record FreshHistoryMeasurementPage(long CustomerId,long OrderId,FreshHistoryItem Item,IReadOnlyList<FreshHistoryMeasurement> Measurements,int? After);
