using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace IbdaaAtelier.Web.Data.Fresh;

// CI-only read projections. Request fingerprint intentionally excluded.
// Financial and customer data require application-level authorization before runtime exposure.
[Table("Orders", Schema = "dbo")]
public sealed class FreshOrder
{
    [Key]
    public long OrderId { get; set; }
    public long InvoiceSerial { get; set; }
    [Column(TypeName = "varchar(30)")]
    public string InvoiceNumber { get; set; } = null!;
    public long CreationRequestId { get; set; }
    public byte CreationRequestType { get; set; }
    public long CustomerId { get; set; }
    public byte CountryId { get; set; }
    [Column(TypeName = "nvarchar(120)")]
    public string CustomerName { get; set; } = null!;
    [Column(TypeName = "nvarchar(120)")]
    public string? CustomerNameAr { get; set; }
    [Column(TypeName = "varchar(16)")]
    public string CustomerMobile { get; set; } = null!;
    public byte SalesChannel { get; set; }
    [Column(TypeName = "varchar(100)")]
    public string? WebsiteOrderRef { get; set; }
    public int TerminalId { get; set; }
    public int CashierId { get; set; }
    [Column(TypeName = "date")]
    public DateOnly DeliveryDate { get; set; }
    [Column(TypeName = "nvarchar(4000)")]
    public string? DeliveryAddressJson { get; set; }
    [Column(TypeName = "nvarchar(500)")]
    public string? DeliveryNotes { get; set; }
    public byte FulfillmentType { get; set; }
    public byte OrderStatus { get; set; }
    [Column(TypeName = "decimal(18,3)")]
    public decimal Subtotal { get; set; }
    [Column(TypeName = "decimal(18,3)")]
    public decimal DiscountAmount { get; set; }
    [Column(TypeName = "decimal(18,3)")]
    public decimal ShippingCharge { get; set; }
    [Column(TypeName = "decimal(18,3)")]
    public decimal GrandTotal { get; set; }
    public bool IsCOD { get; set; }
    [Column(TypeName = "nvarchar(max)")]
    public string InvoiceSnapshotJson { get; set; } = null!;
    [Column(TypeName = "datetime2(0)")]
    public DateTime CreatedAtUtc { get; set; }
    [Timestamp]
    [Column(TypeName = "rowversion")]
    public byte[] RowVersion { get; set; } = [];
}

[Table("OrderItems", Schema = "dbo")]
public sealed class FreshOrderItem
{
    [Key]
    public long OrderItemId { get; set; }
    public long OrderId { get; set; }
    public int ProductId { get; set; }
    public int CategoryId { get; set; }
    [Column(TypeName = "varchar(20)")]
    public string ProductCode { get; set; } = null!;
    [Column(TypeName = "nvarchar(150)")]
    public string ProductName { get; set; } = null!;
    [Column(TypeName = "nvarchar(150)")]
    public string ProductNameAr { get; set; } = null!;
    public byte ProductType { get; set; }
    public int? SizeOptionId { get; set; }
    public int? ColorOptionId { get; set; }
    public byte SizeOptionType { get; set; }
    public byte ColorOptionType { get; set; }
    [Column(TypeName = "nvarchar(100)")]
    public string? SizeName { get; set; }
    [Column(TypeName = "nvarchar(100)")]
    public string? SizeNameAr { get; set; }
    [Column(TypeName = "nvarchar(100)")]
    public string? ColorName { get; set; }
    [Column(TypeName = "nvarchar(100)")]
    public string? ColorNameAr { get; set; }
    public int Quantity { get; set; }
    [Column(TypeName = "decimal(18,3)")]
    public decimal UnitPrice { get; set; }
    [Column(TypeName = "decimal(18,3)")]
    public decimal LineTotal { get; set; }
    public int? AssignedTailorId { get; set; }
    public byte ProductionStatus { get; set; }
    public int? RequiredWorkMinutes { get; set; }
    [Column(TypeName = "date")]
    public DateOnly DeliveryDate { get; set; }
    public int? QcByUserId { get; set; }
    [Column(TypeName = "datetime2(0)")]
    public DateTime? QcAtUtc { get; set; }
    [Column(TypeName = "nvarchar(1000)")]
    public string? Notes { get; set; }
    [Timestamp]
    [Column(TypeName = "rowversion")]
    public byte[] RowVersion { get; set; } = [];
}

[Table("OrderItemMeasurements", Schema = "dbo")]
[PrimaryKey(nameof(OrderItemId), nameof(MeasurementId))]
public sealed class FreshOrderItemMeasurement
{
    public long OrderItemId { get; set; }
    public int MeasurementId { get; set; }
    [Column(TypeName = "nvarchar(100)")]
    public string MeasurementName { get; set; } = null!;
    [Column(TypeName = "nvarchar(100)")]
    public string MeasurementNameAr { get; set; } = null!;
    [Column(TypeName = "varchar(10)")]
    public string? Unit { get; set; }
    [Column(TypeName = "varchar(10)")]
    public string? EntryUnit { get; set; }
    public byte? MeasurementMethod { get; set; }
    public byte InputType { get; set; }
    [Column(TypeName = "decimal(9,2)")]
    public decimal? NumericValue { get; set; }
    [Column(TypeName = "nvarchar(500)")]
    public string? TextValue { get; set; }
}

[Table("TransactionRequests", Schema = "dbo")]
public sealed class FreshTransactionRequest
{
    [Key]
    public long RequestId { get; set; }
    public Guid RequestKey { get; set; }
    public byte RequestType { get; set; }
    public int UserId { get; set; }
    [Column(TypeName = "datetime2(0)")]
    public DateTime CreatedAtUtc { get; set; }
}

[Table("FinancialTransactions", Schema = "dbo")]
public sealed class FreshFinancialTransaction
{
    [Key]
    public long TransactionId { get; set; }
    public long RequestId { get; set; }
    public short LineNo { get; set; }
    public long? OrderId { get; set; }
    public long? RegisterSessionId { get; set; }
    public byte TransactionType { get; set; }
    public byte PaymentMethod { get; set; }
    [Column(TypeName = "decimal(18,3)")]
    public decimal Amount { get; set; }
    [Column(TypeName = "decimal(18,3)")]
    public decimal? TenderedAmount { get; set; }
    [Column(TypeName = "decimal(18,3)")]
    public decimal? ChangeAmount { get; set; }
    public long? ReversalOfTransactionId { get; set; }
    public int? ApprovedByUserId { get; set; }
    [Column(TypeName = "varchar(100)")]
    public string? ExternalReference { get; set; }
    [Column(TypeName = "nvarchar(500)")]
    public string? Remarks { get; set; }
    [Column(TypeName = "datetime2(0)")]
    public DateTime CreatedAtUtc { get; set; }
}
