using IbdaaAtelier.Web.Models.Orders;

namespace IbdaaAtelier.Web.Models.Masters;

public sealed class CustomerHistoryPage
{
    public Customer Customer { get; init; } = new();
    public int TotalOrders { get; init; }
    public List<CustomerOrderHistory> Orders { get; init; } = [];
    public List<CustomerMeasurementHistory> Measurements { get; init; } = [];
}

public sealed class CustomerOrderHistory
{
    public Order Order { get; init; } = new();
    public decimal Paid { get; init; }
    public decimal Balance { get; init; }
}

public sealed class CustomerMeasurementHistory
{
    public long OrderId { get; init; }
    public string ItemName { get; init; } = "";
    public string ItemNameAr { get; init; } = "";
    public string Name { get; init; } = "";
    public string NameAr { get; init; } = "";
    public string Unit { get; init; } = "";
    public decimal? Value { get; init; }
    public string? TextValue { get; init; }
}
