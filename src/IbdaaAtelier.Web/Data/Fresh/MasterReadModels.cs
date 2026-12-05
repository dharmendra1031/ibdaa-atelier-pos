using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace IbdaaAtelier.Web.Data.Fresh;

// Read projections intentionally omit password hashes, encrypted national IDs,
// employee mobile numbers and terminal token hashes. Never serialize these
// models directly to a public endpoint. Application authorization is separate.
[Table("Customers", Schema = "dbo")]
public sealed class FreshCustomer
{
    [Key]
    public long CustomerId { get; set; }
    [Column(TypeName = "nvarchar(120)")]
    public string Name { get; set; } = null!;
    [Column(TypeName = "nvarchar(120)")]
    public string? NameAr { get; set; }
    [Column(TypeName = "varchar(16)")]
    public string Mobile { get; set; } = null!;
    [Column(TypeName = "varchar(16)")]
    public string? AlternateMobile { get; set; }
    public byte CountryId { get; set; }
    [Column(TypeName = "nvarchar(4000)")]
    public string? AddressJson { get; set; }
    [Column(TypeName = "nvarchar(500)")]
    public string? Notes { get; set; }
    [Column(TypeName = "datetime2(0)")]
    public DateTime CreatedAtUtc { get; set; }
    [Timestamp]
    [Column(TypeName = "rowversion")]
    public byte[] RowVersion { get; set; } = [];
}

[Table("Users", Schema = "dbo")]
public sealed class FreshUser
{
    [Key]
    public int UserId { get; set; }
    [Column(TypeName = "varchar(20)")]
    public string EmployeeCode { get; set; } = null!;
    [Column(TypeName = "nvarchar(60)")]
    public string UserName { get; set; } = null!;
    [Column(TypeName = "nvarchar(120)")]
    public string Name { get; set; } = null!;
    [Column(TypeName = "nvarchar(120)")]
    public string? NameAr { get; set; }
    public byte Role { get; set; }
    public long PermissionMask { get; set; }
    public long GrantablePermissionMask { get; set; }
    public short? DailyWorkMinutes { get; set; }
    public byte WeeklyOffMask { get; set; }
    [Column(TypeName = "nvarchar(max)")]
    public string? LeaveJson { get; set; }
    public int FailedLoginCount { get; set; }
    [Column(TypeName = "datetime2(0)")]
    public DateTime? LockedUntilUtc { get; set; }
    public int AuthVersion { get; set; }
    public bool IsActive { get; set; }
    [Column(TypeName = "datetime2(0)")]
    public DateTime CreatedAtUtc { get; set; }
    [Timestamp]
    [Column(TypeName = "rowversion")]
    public byte[] RowVersion { get; set; } = [];
}

[Table("ShopSettings", Schema = "dbo")]
public sealed class FreshShopSettings
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int SettingsId { get; set; }
    [Column(TypeName = "varchar(20)")]
    public string StoreCode { get; set; } = null!;
    [Column(TypeName = "nvarchar(150)")]
    public string BusinessName { get; set; } = null!;
    [Column(TypeName = "nvarchar(150)")]
    public string? BusinessNameAr { get; set; }
    [Column(TypeName = "nvarchar(500)")]
    public string? Address { get; set; }
    [Column(TypeName = "nvarchar(500)")]
    public string? AddressAr { get; set; }
    [Column(TypeName = "varchar(20)")]
    public string? Mobile { get; set; }
    [Column(TypeName = "varchar(20)")]
    public string? WhatsApp { get; set; }
    [Column(TypeName = "nvarchar(150)")]
    public string? Email { get; set; }
    [Column(TypeName = "nvarchar(260)")]
    public string? LogoPath { get; set; }
    [Column(TypeName = "varchar(250)")]
    public string? WebsiteUrl { get; set; }
    public bool EnableCashRegister { get; set; }
    public bool EnableDiscount { get; set; }
    public byte WorkingDaysMask { get; set; }
    public short AlertBeforeDays { get; set; }
    [Column(TypeName = "nvarchar(max)")]
    public string SettingsJson { get; set; } = null!;
    [Timestamp]
    [Column(TypeName = "rowversion")]
    public byte[] RowVersion { get; set; } = [];
}

[Table("PosTerminals", Schema = "dbo")]
public sealed class FreshPosTerminal
{
    [Key]
    public int TerminalId { get; set; }
    [Column(TypeName = "varchar(20)")]
    public string TerminalCode { get; set; } = null!;
    [Column(TypeName = "nvarchar(100)")]
    public string TerminalName { get; set; } = null!;
    [Column(TypeName = "nvarchar(150)")]
    public string? PrinterName { get; set; }
    public byte PaperType { get; set; }
    public bool IsActive { get; set; }
}
