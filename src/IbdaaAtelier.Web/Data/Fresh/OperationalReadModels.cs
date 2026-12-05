using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace IbdaaAtelier.Web.Data.Fresh;

// Operational metadata for isolated read acceptance only. Shipment request keys,
// address snapshots, audit remarks/change JSON, and job request keys, payloads,
// claim tokens and error text are deliberately not mapped or granted.
[Table("CashRegisterSessions", Schema = "dbo")]
public sealed class FreshCashRegisterSession
{
    [Key]
    public long SessionId { get; set; }
    public int TerminalId { get; set; }
    public int OpenedByUserId { get; set; }
    [Column(TypeName = "decimal(18,3)")]
    public decimal OpeningCash { get; set; }
    [Column(TypeName = "decimal(18,3)")]
    public decimal? ExpectedCash { get; set; }
    [Column(TypeName = "decimal(18,3)")]
    public decimal? CountedCash { get; set; }
    [Column(TypeName = "datetime2(0)")]
    public DateTime OpenedAtUtc { get; set; }
    [Column(TypeName = "datetime2(0)")]
    public DateTime? ClosedAtUtc { get; set; }
    public int? ClosedByUserId { get; set; }
    public int? ApprovedByUserId { get; set; }
    [Column(TypeName = "datetime2(0)")]
    public DateTime? ApprovedAtUtc { get; set; }
}

[Table("TailorSkills", Schema = "dbo")]
[PrimaryKey(nameof(TailorId), nameof(CategoryId))]
public sealed class FreshTailorSkill
{
    public int TailorId { get; set; }
    public int CategoryId { get; set; }
    public short? MinutesPerPiece { get; set; }
    public bool IsActive { get; set; }
}

[Table("ProductionReservations", Schema = "dbo")]
public sealed class FreshProductionReservation
{
    [Key]
    public long ReservationId { get; set; }
    public long OrderItemId { get; set; }
    public int TailorId { get; set; }
    [Column(TypeName = "date")]
    public DateOnly WorkDate { get; set; }
    public short ReservedMinutes { get; set; }
    public byte Status { get; set; }
    [Column(TypeName = "datetime2(0)")]
    public DateTime CreatedAtUtc { get; set; }
}

[Table("Shipments", Schema = "dbo")]
public sealed class FreshShipment
{
    [Key]
    public long ShipmentId { get; set; }
    public long OrderId { get; set; }
    public byte CountryId { get; set; }
    [Column(TypeName = "varchar(100)")]
    public string? CourierReference { get; set; }
    [Column(TypeName = "varchar(100)")]
    public string? TrackingNumber { get; set; }
    [Column(TypeName = "decimal(9,3)")]
    public decimal Weight { get; set; }
    public int Pieces { get; set; }
    [Column(TypeName = "decimal(18,3)")]
    public decimal ShippingCost { get; set; }
    [Column(TypeName = "decimal(18,3)")]
    public decimal CODAmount { get; set; }
    public byte Status { get; set; }
    [Column(TypeName = "nvarchar(260)")]
    public string? WaybillPath { get; set; }
    [Column(TypeName = "datetime2(0)")]
    public DateTime CreatedAtUtc { get; set; }
    [Column(TypeName = "datetime2(0)")]
    public DateTime? ShippedAtUtc { get; set; }
    [Column(TypeName = "datetime2(0)")]
    public DateTime? DeliveredAtUtc { get; set; }
    [Column(TypeName = "datetime2(0)")]
    public DateTime? LastSyncAtUtc { get; set; }
    [Timestamp]
    [Column(TypeName = "rowversion")]
    public byte[] RowVersion { get; set; } = [];
}

[Table("ActivityLogs", Schema = "dbo")]
public sealed class FreshActivityLog
{
    [Key]
    public long LogId { get; set; }
    public int? UserId { get; set; }
    public short EventType { get; set; }
    public byte EntityType { get; set; }
    public long? EntityId { get; set; }
    public long? OrderId { get; set; }
    public long? OrderItemId { get; set; }
    public byte? OldStatus { get; set; }
    public byte? NewStatus { get; set; }
    [Column(TypeName = "datetime2(0)")]
    public DateTime CreatedAtUtc { get; set; }
}

[Table("BackgroundJobs", Schema = "dbo")]
public sealed class FreshBackgroundJob
{
    [Key]
    public long JobId { get; set; }
    public byte JobType { get; set; }
    public long OrderId { get; set; }
    public long? OrderItemId { get; set; }
    public int? TerminalId { get; set; }
    public byte Status { get; set; }
    public short Attempts { get; set; }
    [Column(TypeName = "datetime2(0)")]
    public DateTime NextAttemptAtUtc { get; set; }
    [Column(TypeName = "datetime2(0)")]
    public DateTime? LeaseUntilUtc { get; set; }
    [Column(TypeName = "varchar(150)")]
    public string? ExternalReference { get; set; }
    [Column(TypeName = "datetime2(0)")]
    public DateTime CreatedAtUtc { get; set; }
    [Column(TypeName = "datetime2(0)")]
    public DateTime? CompletedAtUtc { get; set; }
}
