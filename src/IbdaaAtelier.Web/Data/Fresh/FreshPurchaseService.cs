using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
namespace IbdaaAtelier.Web.Data.Fresh;

public sealed record FreshPurchaseLine(int? MaterialId,int? ProductId,int? SizeId,int? ColourId,decimal Quantity,decimal UnitPrice,string? ItemName=null,string? UnitCode=null,string? SizeName=null,string? ColourName=null);
public sealed record FreshPurchaseDraft(int? Id,string? Version,DateOnly PurchaseDate,int SupplierId,string? SupplierName,string InvoiceReference,byte PurchaseKind,string Currency,decimal ExchangeRate,decimal AgentFeeKwd,decimal ShippingKwd,decimal OtherKwd,string? Notes,byte Status,decimal TotalKwd,IReadOnlyList<FreshPurchaseLine> Lines);
public sealed record FreshPurchaseSupplier(int Id,string Name,string Currency);
public sealed record FreshPurchaseMaterial(int Id,string Code,string Name,string UnitCode,byte DecimalPlaces,byte TrackingType);
public sealed record FreshPurchaseProduct(int Id,string Code,string Name);
public sealed record FreshPurchaseOption(int ProductId,int Id,string Name);
public sealed record FreshPurchaseReferences(IReadOnlyList<FreshPurchaseSupplier> Suppliers,IReadOnlyList<FreshPurchaseMaterial> Materials,IReadOnlyList<FreshPurchaseProduct> Products,IReadOnlyList<FreshPurchaseOption> Sizes,IReadOnlyList<FreshPurchaseOption> Colours);
public sealed record FreshPurchaseEditor(FreshPurchaseDraft Draft,FreshPurchaseReferences References);
public sealed record FreshPurchasePage(IReadOnlyList<FreshPurchaseDraft> Rows,int? NextBefore);
public sealed record FreshStockReceipt(long Id,int PurchaseId,int LineNumber,string InvoiceReference,DateOnly PurchaseDate,int? MaterialId,int? ProductId,int? SizeId,int? ColourId,string ItemName,string UnitCode,string? SizeName,string? ColourName,byte TrackingType,decimal Quantity,decimal ValueKwd);
public sealed record FreshStockBalance(int? MaterialId,int? ProductId,int? SizeId,int? ColourId,string ItemName,string UnitCode,string? SizeName,string? ColourName,byte TrackingType,decimal Quantity,decimal ValueKwd,decimal AvailableQuantity);
public sealed record FreshStockPage(int? PurchaseId,long? NextBefore,IReadOnlyList<FreshStockReceipt> Rows,IReadOnlyList<FreshStockBalance> Balances);
public sealed record FreshOpeningStockRow(long Id,string ItemName,string UnitCode,string? SizeName,string? ColourName,byte TrackingType,decimal Quantity,decimal ValueKwd,string? Notes,DateTime CreatedAtUtc);
public sealed record FreshOpeningStockPage(FreshPurchaseReferences References,IReadOnlyList<FreshOpeningStockRow> Rows,long? NextBefore,Guid RequestKey);
public sealed record FreshMaterialSource(byte Kind,long Id,string Name,string Unit,byte TrackingType,decimal Available,byte DecimalPlaces);
public sealed record FreshMaterialUsageRow(long Id,byte Kind,long SourceId,string Name,string Unit,decimal Taken,decimal Returned,decimal Wasted,decimal Consumed,decimal? CostKwd,string? Notes,DateTime CreatedAtUtc,byte MovementKind);
public sealed record FreshOpenMaterialIssue(long Id,string Name,string Unit,decimal Remaining,byte DecimalPlaces);
public sealed record FreshMaterialUsagePage(long Item,string Invoice,string ProductName,byte Stage,byte OrderStatus,IReadOnlyList<FreshMaterialSource> Sources,IReadOnlyList<FreshMaterialUsageRow> Rows,long? NextBefore,Guid Key,IReadOnlyList<FreshOpenMaterialIssue> Issues,bool CanViewCost);
public sealed record FreshMaterialRequirement(int MaterialId,string Name,string Unit,decimal Quantity);
public sealed record FreshMaterialRequirementInput(int MaterialId,decimal Quantity);
public sealed record FreshMaterialRequirementsPage(int ProductId,string ProductName,string Version,IReadOnlyList<FreshMaterialRequirement> Rows,IReadOnlyList<FreshPurchaseMaterial> Materials);
public sealed record FreshSupplierBalance(int SupplierId,string Name,decimal InvoiceKwd,decimal PaidKwd,decimal OutstandingKwd);
public sealed record FreshSupplierInvoiceBalance(int Id,int SupplierId,string SupplierName,string Invoice,DateOnly Date,decimal InvoiceKwd,decimal LandedKwd,decimal PaidKwd,decimal OutstandingKwd);
public sealed record FreshSupplierPaymentRow(long Id,byte Method,decimal Amount,string? Reference,string? Reason,long? ReversalOf,DateTime CreatedUtc,bool CanReverse);
public sealed record FreshSupplierPaymentPage(int? PurchaseId,int? SupplierId,IReadOnlyList<FreshSupplierBalance> Suppliers,IReadOnlyList<FreshSupplierInvoiceBalance> Invoices,IReadOnlyList<FreshSupplierPaymentRow> Payments,long? NextBefore,Guid Key);
public sealed class FreshPurchaseConflictException:Exception { }
public sealed class FreshPurchaseDuplicateException:Exception { }

public sealed class FreshPurchaseService
{
    private readonly string cs;
    public FreshPurchaseService(string connectionString){FreshSqlConnection.Validate(connectionString);cs=connectionString;}
    public static bool CanManage(FreshAuthIdentity actor)=>actor.Role==FreshRole.Owner&&FreshAuthorization.Can(actor,FreshPermission.ViewFullFinancialReports);
    private static void Guard(FreshAuthIdentity actor){if(!CanManage(actor))throw new UnauthorizedAccessException();}
    private static void Param(SqlCommand c,string n,SqlDbType t,object? v,int size=0){var p=size==0?c.Parameters.Add(n,t):c.Parameters.Add(n,t,size);p.Value=v??DBNull.Value;}
    private static void Number(SqlCommand c,string n,decimal value,byte scale){var p=c.Parameters.Add(n,SqlDbType.Decimal);p.Precision=18;p.Scale=scale;p.Value=value;}
    private static void Actor(SqlCommand c,FreshAuthIdentity actor){Param(c,"@actor",SqlDbType.Int,actor.UserId);Param(c,"@version",SqlDbType.Int,actor.AuthVersion);}
    private static byte[]? Version(int? id,string? version)
    {
        if(id is <=0||(!id.HasValue&&!string.IsNullOrEmpty(version))||(id.HasValue&&(version is null||version.Length!=16||!version.All(Uri.IsHexDigit))))throw new ArgumentException("Invalid draft version.");
        return id.HasValue?Convert.FromHexString(version!):null;
    }
    public async Task<FreshPurchasePage> ReadAsync(FreshAuthIdentity actor,int? id,int? before,CancellationToken ct)
    {
        Guard(actor);if(id is <=0||before is <=0)throw new ArgumentException("Invalid purchase filter.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await using var c=new SqlCommand("dbo.FreshPurchaseDrafts",conn,tx){CommandType=CommandType.StoredProcedure};
        Actor(c,actor);Param(c,"@id",SqlDbType.Int,id);Param(c,"@before",SqlDbType.Int,before);
        try
        {
            var rows=new List<FreshPurchaseDraft>();var lines=new List<FreshPurchaseLine>();
            await using(var rd=await c.ExecuteReaderAsync(ct))
            {
                while(await rd.ReadAsync(ct))rows.Add(new(rd.GetInt32(0),Convert.ToHexString(rd.GetFieldValue<byte[]>(14)),DateOnly.FromDateTime(rd.GetDateTime(1)),rd.GetInt32(2),rd.GetString(3),rd.GetString(4),rd.GetByte(5),rd.GetString(6),rd.GetDecimal(7),rd.GetDecimal(8),rd.GetDecimal(9),rd.GetDecimal(10),rd.IsDBNull(11)?null:rd.GetString(11),rd.GetByte(12),rd.GetDecimal(13),lines));
                if(id.HasValue&&await rd.NextResultAsync(ct))while(await rd.ReadAsync(ct))
                    lines.Add(new(rd.IsDBNull(0)?null:rd.GetInt32(0),rd.IsDBNull(1)?null:rd.GetInt32(1),rd.IsDBNull(2)?null:rd.GetInt32(2),rd.IsDBNull(3)?null:rd.GetInt32(3),rd.GetDecimal(4),rd.GetDecimal(5),rd.GetString(6),rd.GetString(7),rd.IsDBNull(8)?null:rd.GetString(8),rd.IsDBNull(9)?null:rd.GetString(9)));
            }
            await tx.CommitAsync(ct);return new(rows.Take(25).ToArray(),rows.Count>25?rows[24].Id:null);
        }
        catch(SqlException ex) when(ex.Number==53961){throw new UnauthorizedAccessException();}
    }
    public async Task<FreshPurchaseReferences> ReferencesAsync(FreshAuthIdentity actor,CancellationToken ct)
    {
        Guard(actor);await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await using var c=new SqlCommand("dbo.FreshPurchaseReferences",conn,tx){CommandType=CommandType.StoredProcedure};Actor(c,actor);
        try
        {
            var suppliers=new List<FreshPurchaseSupplier>();var materials=new List<FreshPurchaseMaterial>();var products=new List<FreshPurchaseProduct>();var sizes=new List<FreshPurchaseOption>();var colours=new List<FreshPurchaseOption>();
            await using(var rd=await c.ExecuteReaderAsync(ct))
            {
                while(await rd.ReadAsync(ct))suppliers.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2)));
                if(await rd.NextResultAsync(ct))while(await rd.ReadAsync(ct))materials.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.GetString(3),rd.GetByte(4),rd.GetByte(5)));
                if(await rd.NextResultAsync(ct))while(await rd.ReadAsync(ct))products.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2)));
                if(await rd.NextResultAsync(ct))while(await rd.ReadAsync(ct))sizes.Add(new(rd.GetInt32(0),rd.GetInt32(1),rd.GetString(2)));
                if(await rd.NextResultAsync(ct))while(await rd.ReadAsync(ct))colours.Add(new(rd.GetInt32(0),rd.GetInt32(1),rd.GetString(2)));
            }
            await tx.CommitAsync(ct);return new(suppliers,materials,products,sizes,colours);
        }
        catch(SqlException ex) when(ex.Number==53961){throw new UnauthorizedAccessException();}
    }
    public async Task<int> SaveAsync(FreshAuthIdentity actor,FreshPurchaseDraft form,CancellationToken ct)
    {
        Guard(actor);var expected=Version(form.Id,form.Version);
        static bool Valid(decimal n,int places,decimal max,bool positive=false)=>n>=0&&(!positive||n>0)&&n<=max&&decimal.Round(n,places)==n;
        if(form.SupplierId<=0||string.IsNullOrWhiteSpace(form.InvoiceReference)||form.InvoiceReference.Trim().Length>100||form.PurchaseDate==default||form.PurchaseKind is <1 or >2||
            form.Currency is null||!FreshSupplierService.CurrencyCodes.Contains(form.Currency)||!Valid(form.ExchangeRate,8,10000,true)||(form.Currency=="KWD"&&form.ExchangeRate!=1)||
            !Valid(form.AgentFeeKwd,3,1000000000)||!Valid(form.ShippingKwd,3,1000000000)||!Valid(form.OtherKwd,3,1000000000)||form.Notes?.Length>500||
            form.Lines is null||form.Lines.Count is <1 or >200||form.Lines.Any(l=>l is null||!Valid(l.Quantity,3,1000000,true)||!Valid(l.UnitPrice,6,1000000,true)))
            throw new ArgumentException("Invalid purchase details or precision.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await using var c=new SqlCommand("dbo.FreshSavePurchaseDraft",conn,tx){CommandType=CommandType.StoredProcedure};Actor(c,actor);
        Param(c,"@id",SqlDbType.Int,form.Id);Param(c,"@expected",SqlDbType.Binary,expected,8);Param(c,"@supplier",SqlDbType.Int,form.SupplierId);Param(c,"@date",SqlDbType.Date,form.PurchaseDate.ToDateTime(TimeOnly.MinValue));
        Param(c,"@invoice",SqlDbType.NVarChar,form.InvoiceReference.Trim(),100);Param(c,"@kind",SqlDbType.TinyInt,form.PurchaseKind);Param(c,"@currency",SqlDbType.Char,form.Currency,3);Number(c,"@rate",form.ExchangeRate,8);
        Number(c,"@agent",form.AgentFeeKwd,3);Number(c,"@shipping",form.ShippingKwd,3);Number(c,"@other",form.OtherKwd,3);Param(c,"@notes",SqlDbType.NVarChar,form.Notes,500);
        Param(c,"@lines",SqlDbType.NVarChar,JsonSerializer.Serialize(form.Lines,new JsonSerializerOptions(JsonSerializerDefaults.Web)),-1);
        try{var id=(int)(await c.ExecuteScalarAsync(ct))!;await tx.CommitAsync(ct);return id;}
        catch(SqlException ex) when(ex.Number==53961){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number is 53962 or 53964){throw new ArgumentException("Check supplier, product variant, unit and amounts.");}
        catch(SqlException ex) when(ex.Number==53963){throw new FreshPurchaseConflictException();}
        catch(SqlException ex) when(ex.Number is 53965 or 2601 or 2627){throw new FreshPurchaseDuplicateException();}
    }
    public async Task PostAsync(FreshAuthIdentity actor,int id,string version,CancellationToken ct)
    {
        Guard(actor);var expected=Version(id,version);
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await using var c=new SqlCommand("dbo.FreshPostPurchase",conn,tx){CommandType=CommandType.StoredProcedure};
        Actor(c,actor);Param(c,"@id",SqlDbType.Int,id);Param(c,"@expected",SqlDbType.Binary,expected,8);
        try{await c.ExecuteNonQueryAsync(ct);await tx.CommitAsync(ct);}
        catch(SqlException ex) when(ex.Number==53961){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==53963){throw new FreshPurchaseConflictException();}
        catch(SqlException ex) when(ex.Number is 53962 or 53964){throw new ArgumentException("Purchase references or cost allocation invalid.");}
    }
    public async Task<FreshStockPage> StockAsync(FreshAuthIdentity actor,int? purchase,long? before,CancellationToken ct)
    {
        Guard(actor);if(purchase is <=0||before is <=0)throw new ArgumentException("Invalid stock filter.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await using var c=new SqlCommand("dbo.FreshStockReceipts",conn,tx){CommandType=CommandType.StoredProcedure};
        Actor(c,actor);Param(c,"@purchase",SqlDbType.Int,purchase);Param(c,"@before",SqlDbType.BigInt,before);
        try
        {
            var rows=new List<FreshStockReceipt>();var balances=new List<FreshStockBalance>();
            await using(var rd=await c.ExecuteReaderAsync(ct))
            {
                int? I(int i)=>rd.IsDBNull(i)?null:rd.GetInt32(i);
                string? S(int i)=>rd.IsDBNull(i)?null:rd.GetString(i);
                while(await rd.ReadAsync(ct))rows.Add(new(rd.GetInt64(0),rd.GetInt32(1),rd.GetInt32(2),rd.GetString(3),DateOnly.FromDateTime(rd.GetDateTime(4)),I(5),I(6),I(7),I(8),rd.GetString(9),rd.GetString(10),S(11),S(12),rd.GetByte(13),rd.GetDecimal(14),rd.GetDecimal(15)));
                if(await rd.NextResultAsync(ct))while(await rd.ReadAsync(ct))balances.Add(new(I(0),I(1),I(2),I(3),rd.GetString(4),rd.GetString(5),S(6),S(7),rd.GetByte(8),rd.GetDecimal(9),rd.GetDecimal(10),rd.GetDecimal(11)));
            }
            await tx.CommitAsync(ct);return new(purchase,rows.Count>25?rows[24].Id:null,rows.Take(25).ToArray(),balances);
        }
        catch(SqlException ex) when(ex.Number==53961){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==53962){throw new ArgumentException("Invalid stock filter.");}
    }
    public async Task<FreshOpeningStockPage> OpeningStockAsync(FreshAuthIdentity actor,long? before,CancellationToken ct,Guid? request=null)
    {
        Guard(actor);if(before is <=0)throw new ArgumentException("Invalid opening filter.");
        var refs=await ReferencesAsync(actor,ct);
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await using var c=new SqlCommand("dbo.FreshOpeningStock",conn,tx){CommandType=CommandType.StoredProcedure};
        Actor(c,actor);Param(c,"@before",SqlDbType.BigInt,before);
        try
        {
            var rows=new List<FreshOpeningStockRow>();
            await using(var rd=await c.ExecuteReaderAsync(ct))
                while(await rd.ReadAsync(ct))rows.Add(new(rd.GetInt64(0),rd.GetString(1),rd.GetString(2),rd.IsDBNull(3)?null:rd.GetString(3),rd.IsDBNull(4)?null:rd.GetString(4),rd.GetByte(5),rd.GetDecimal(6),rd.GetDecimal(7),rd.IsDBNull(8)?null:rd.GetString(8),rd.GetDateTime(9)));
            await tx.CommitAsync(ct);return new(refs,rows.Take(25).ToArray(),rows.Count>25?rows[24].Id:null,request??Guid.NewGuid());
        }
        catch(SqlException ex) when(ex.Number==53961){throw new UnauthorizedAccessException();}
    }
    public async Task<long> SaveOpeningStockAsync(FreshAuthIdentity actor,Guid key,int? material,int? product,int? size,int? colour,decimal quantity,decimal value,string? notes,CancellationToken ct)
    {
        Guard(actor);
        if(key==Guid.Empty||(material.HasValue==product.HasValue)||material is <=0||product is <=0||size is <=0||colour is <=0||(material.HasValue&&(size.HasValue||colour.HasValue))||
            quantity<=0||quantity>1000000||decimal.Round(quantity,3)!=quantity||value<0||value>1000000000||decimal.Round(value,3)!=value||notes?.Length>300)throw new ArgumentException("Invalid opening stock.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await using var c=new SqlCommand("dbo.FreshSaveOpeningStock",conn,tx){CommandType=CommandType.StoredProcedure};
        Actor(c,actor);Param(c,"@request",SqlDbType.UniqueIdentifier,key);Param(c,"@material",SqlDbType.Int,material);Param(c,"@product",SqlDbType.Int,product);
        Param(c,"@size",SqlDbType.Int,size);Param(c,"@colour",SqlDbType.Int,colour);Number(c,"@quantity",quantity,6);Number(c,"@value",value,6);Param(c,"@notes",SqlDbType.NVarChar,notes,300);
        try{var id=(long)(await c.ExecuteScalarAsync(ct))!;await tx.CommitAsync(ct);return id;}
        catch(SqlException ex) when(ex.Number==53961){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number is 53962 or 53964){throw new ArgumentException("Invalid opening quantity, cost or variant.");}
        catch(SqlException ex) when(ex.Number is 53963 or 2601 or 2627 or 1205){throw new FreshPurchaseConflictException();}
    }
    public static bool CanRecordUsage(FreshAuthIdentity actor)=>(CanManage(actor)&&FreshAuthorization.Can(actor,FreshPermission.ViewAllOrders))||(actor.Role==FreshRole.Tailor&&FreshAuthorization.Can(actor,FreshPermission.ViewAssignedItems)&&FreshAuthorization.Can(actor,FreshPermission.UpdateAssignedProduction));
    public async Task<FreshMaterialUsagePage> MaterialUsageAsync(FreshAuthIdentity actor,long item,long? before,CancellationToken ct)
    {
        if(!CanRecordUsage(actor))throw new UnauthorizedAccessException();if(item<=0||before is <=0)throw new ArgumentException("Invalid job.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await using var c=new SqlCommand("dbo.FreshMaterialUsage",conn,tx){CommandType=CommandType.StoredProcedure};
        Actor(c,actor);Param(c,"@item",SqlDbType.BigInt,item);Param(c,"@before",SqlDbType.BigInt,before);
        try
        {
            string invoice,name;byte stage,status;var sources=new List<FreshMaterialSource>();var rows=new List<FreshMaterialUsageRow>();var issues=new List<FreshOpenMaterialIssue>();
            await using(var rd=await c.ExecuteReaderAsync(ct))
            {
                if(!await rd.ReadAsync(ct))throw new KeyNotFoundException();
                invoice=rd.GetString(0);name=rd.GetString(1);stage=rd.GetByte(2);status=rd.GetByte(3);
                if(await rd.NextResultAsync(ct))while(await rd.ReadAsync(ct))sources.Add(new(rd.GetByte(0),rd.GetInt64(1),rd.GetString(2),rd.GetString(3),rd.GetByte(4),rd.GetDecimal(5),rd.GetByte(6)));
                if(await rd.NextResultAsync(ct))while(await rd.ReadAsync(ct))rows.Add(new(rd.GetInt64(0),rd.GetByte(1),rd.GetInt64(2),rd.GetString(3),rd.GetString(4),rd.GetDecimal(5),rd.GetDecimal(6),rd.GetDecimal(7),rd.GetDecimal(8),rd.IsDBNull(9)?null:rd.GetDecimal(9),rd.IsDBNull(10)?null:rd.GetString(10),rd.GetDateTime(11),rd.GetByte(12)));
                if(await rd.NextResultAsync(ct))while(await rd.ReadAsync(ct))issues.Add(new(rd.GetInt64(0),rd.GetString(1),rd.GetString(2),rd.GetDecimal(3),rd.GetByte(4)));
            }
            await tx.CommitAsync(ct);return new(item,invoice,name,stage,status,sources,rows.Take(25).ToArray(),rows.Count>25?rows[24].Id:null,Guid.NewGuid(),issues,CanManage(actor));
        }
        catch(SqlException ex) when(ex.Number==53961){throw new UnauthorizedAccessException();}
    }
    public async Task<long> SaveMaterialUsageAsync(FreshAuthIdentity actor,Guid key,long item,byte kind,long source,decimal taken,decimal returned,decimal wasted,string? notes,CancellationToken ct,byte movement=0,long? issue=null)
    {
        if(!CanRecordUsage(actor)||(movement==0&&!CanManage(actor)))throw new UnauthorizedAccessException();
        if(key==Guid.Empty||item<=0||movement>3||taken<0||taken>1000000||returned<0||returned>1000000||wasted<0||wasted>1000000||decimal.Round(taken,3)!=taken||decimal.Round(returned,3)!=returned||decimal.Round(wasted,3)!=wasted||notes?.Length>300||(wasted>0&&string.IsNullOrWhiteSpace(notes))||
            (movement<=1&&(kind is <1 or >2||source<=0||issue.HasValue||taken<=0||returned+wasted>taken))||(movement==1&&(returned!=0||wasted!=0))||
            (movement==2&&(!issue.HasValue||issue<=0||taken!=0||returned<=0||wasted!=0))||(movement==3&&(!issue.HasValue||issue<=0||taken!=0||returned!=0||wasted<=0)))throw new ArgumentException("Invalid material usage.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await using var c=new SqlCommand("dbo.FreshSaveMaterialUsage",conn,tx){CommandType=CommandType.StoredProcedure};
        Actor(c,actor);Param(c,"@key",SqlDbType.UniqueIdentifier,key);Param(c,"@item",SqlDbType.BigInt,item);Param(c,"@sourceKind",SqlDbType.TinyInt,kind);Param(c,"@source",SqlDbType.BigInt,source);
        Number(c,"@taken",taken,6);Number(c,"@returned",returned,6);Number(c,"@wasted",wasted,6);Param(c,"@notes",SqlDbType.NVarChar,notes,300);Param(c,"@movement",SqlDbType.TinyInt,movement);Param(c,"@issue",SqlDbType.BigInt,issue);
        try{var id=(long)(await c.ExecuteScalarAsync(ct))!;await tx.CommitAsync(ct);return id;}
        catch(SqlException ex) when(ex.Number==53961){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number is 53962 or 53964){throw new ArgumentException("Invalid job, stock or material quantities.");}
        catch(SqlException ex) when(ex.Number is 53963 or 2601 or 2627 or 1205){throw new FreshPurchaseConflictException();}
    }
    public static bool CanManageRequirements(FreshAuthIdentity actor)=>CanManage(actor)&&FreshAuthorization.Can(actor,FreshPermission.ManageCatalog);
    public async Task<FreshMaterialRequirementsPage> RequirementsAsync(FreshAuthIdentity actor,int product,CancellationToken ct)
    {
        if(!CanManageRequirements(actor))throw new UnauthorizedAccessException();
        if(product<=0)throw new ArgumentException("Invalid product.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await using var c=new SqlCommand("dbo.FreshProductMaterialRequirements",conn,tx){CommandType=CommandType.StoredProcedure};
        Actor(c,actor);Param(c,"@product",SqlDbType.Int,product);
        try
        {
            string name,version;var rows=new List<FreshMaterialRequirement>();var materials=new List<FreshPurchaseMaterial>();
            await using(var rd=await c.ExecuteReaderAsync(ct))
            {
                if(!await rd.ReadAsync(ct))throw new KeyNotFoundException();
                name=rd.GetString(0);version=Convert.ToHexString(rd.GetFieldValue<byte[]>(1));
                if(await rd.NextResultAsync(ct))while(await rd.ReadAsync(ct))rows.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.GetDecimal(3)));
                if(await rd.NextResultAsync(ct))while(await rd.ReadAsync(ct))materials.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.GetString(3),rd.GetByte(4),rd.GetByte(5)));
            }
            await tx.CommitAsync(ct);return new(product,name,version,rows,materials);
        }
        catch(SqlException ex) when(ex.Number==53961){throw new UnauthorizedAccessException();}
    }
    public async Task SaveRequirementAsync(FreshAuthIdentity actor,int product,string version,int material,decimal quantity,CancellationToken ct)
    {
        if(!CanManageRequirements(actor))throw new UnauthorizedAccessException();
        if(product<=0||material<=0||quantity<0||quantity>1000000||decimal.Round(quantity,3)!=quantity)throw new ArgumentException("Invalid requirement.");
        var expected=Version(product,version);
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await using var c=new SqlCommand("dbo.FreshSaveProductMaterialRequirement",conn,tx){CommandType=CommandType.StoredProcedure};
        Actor(c,actor);Param(c,"@product",SqlDbType.Int,product);Param(c,"@expected",SqlDbType.Binary,expected,8);Param(c,"@material",SqlDbType.Int,material);Number(c,"@quantity",quantity,6);
        try{await c.ExecuteNonQueryAsync(ct);await tx.CommitAsync(ct);}
        catch(SqlException ex) when(ex.Number==53961){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number is 53962 or 53964){throw new ArgumentException("Invalid material or quantity.");}
        catch(SqlException ex) when(ex.Number is 53963 or 1205){throw new FreshPurchaseConflictException();}
    }
    public async Task SaveRequirementsAsync(FreshAuthIdentity actor,int product,string version,IReadOnlyList<FreshMaterialRequirementInput> rows,CancellationToken ct)
    {
        if(!CanManageRequirements(actor))throw new UnauthorizedAccessException();
        var expected=Version(product,version);
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await SaveRequirementsInTransactionAsync(conn,tx,actor,product,expected!,rows,ct);
        await tx.CommitAsync(ct);
    }
    internal static async Task SaveRequirementsInTransactionAsync(SqlConnection conn,SqlTransaction tx,FreshAuthIdentity actor,int product,byte[] expected,IReadOnlyList<FreshMaterialRequirementInput> rows,CancellationToken ct)
    {
        if(!CanManageRequirements(actor))throw new UnauthorizedAccessException();
        if(product<=0||expected.Length!=8||rows is null||rows.Count>200||rows.Any(x=>x is null||x.MaterialId<=0||x.Quantity<=0||x.Quantity>1000000||decimal.Round(x.Quantity,3)!=x.Quantity)||rows.Select(x=>x.MaterialId).Distinct().Count()!=rows.Count)
            throw new ArgumentException("Invalid material requirements.");
        await using var cmd=new SqlCommand("dbo.FreshSaveProductMaterialRequirements",conn,tx){CommandType=CommandType.StoredProcedure};
        Actor(cmd,actor);Param(cmd,"@product",SqlDbType.Int,product);Param(cmd,"@expected",SqlDbType.Binary,expected,8);
        Param(cmd,"@rows",SqlDbType.NVarChar,JsonSerializer.Serialize(rows,new JsonSerializerOptions(JsonSerializerDefaults.Web)),-1);
        try{await cmd.ExecuteNonQueryAsync(ct);}
        catch(SqlException ex) when(ex.Number==53961){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number is 53962 or 53964){throw new ArgumentException("Invalid material or quantity.");}
        catch(SqlException ex) when(ex.Number is 53963 or 1205){throw new FreshPurchaseConflictException();}
    }
    public async Task<FreshSupplierPaymentPage> SupplierPaymentsAsync(FreshAuthIdentity actor,int? id,int? supplier,long? before,CancellationToken ct)
    {
        Guard(actor);if(id is <=0||supplier is <=0||before is <=0||(id.HasValue&&supplier.HasValue))throw new ArgumentException("Invalid supplier payment filter.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await using var c=new SqlCommand("dbo.FreshSupplierPaymentRegister",conn,tx){CommandType=CommandType.StoredProcedure};
        Actor(c,actor);Param(c,"@id",SqlDbType.Int,id);Param(c,"@supplier",SqlDbType.Int,supplier);Param(c,"@before",SqlDbType.BigInt,before);
        try
        {
            var suppliers=new List<FreshSupplierBalance>();var invoices=new List<FreshSupplierInvoiceBalance>();var payments=new List<FreshSupplierPaymentRow>();
            await using(var rd=await c.ExecuteReaderAsync(ct))
            {
                while(await rd.ReadAsync(ct))suppliers.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetDecimal(2),rd.GetDecimal(3),rd.GetDecimal(4)));
                if(await rd.NextResultAsync(ct))while(await rd.ReadAsync(ct))invoices.Add(new(rd.GetInt32(0),rd.GetInt32(1),rd.GetString(2),rd.GetString(3),DateOnly.FromDateTime(rd.GetDateTime(4)),rd.GetDecimal(5),rd.GetDecimal(6),rd.GetDecimal(7),rd.GetDecimal(8)));
                if(id.HasValue&&await rd.NextResultAsync(ct))while(await rd.ReadAsync(ct))payments.Add(new(rd.GetInt64(0),rd.GetByte(1),rd.GetDecimal(2),rd.IsDBNull(3)?null:rd.GetString(3),rd.IsDBNull(4)?null:rd.GetString(4),rd.IsDBNull(5)?null:rd.GetInt64(5),rd.GetDateTime(6),rd.GetBoolean(7)));
            }
            if(id.HasValue&&invoices.Count==0)throw new KeyNotFoundException();
            await tx.CommitAsync(ct);long? next=id.HasValue?(payments.Count>25?payments[24].Id:null):(invoices.Count>25?invoices[24].Id:null);
            return new(id,supplier,suppliers,invoices.Take(25).ToArray(),payments.Take(25).ToArray(),next,Guid.NewGuid());
        }
        catch(SqlException ex) when(ex.Number==53961){throw new UnauthorizedAccessException();}
    }
    public async Task<long> SaveSupplierPaymentAsync(FreshAuthIdentity actor,Guid key,int id,byte method,decimal amount,string? reference,long? reverse,string? reason,CancellationToken ct)
    {
        Guard(actor);
        if(key==Guid.Empty||id<=0||reference?.Length>100||reason?.Length>300||
           (!reverse.HasValue&&(method is not (1 or 5)||amount<=0||amount>1000000000||decimal.Round(amount,3)!=amount||(method==5&&string.IsNullOrWhiteSpace(reference))))||
           (reverse.HasValue&&(reverse<=0||method!=0||amount!=0||!string.IsNullOrWhiteSpace(reference)||string.IsNullOrWhiteSpace(reason))))throw new ArgumentException("Invalid supplier payment.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await using var c=new SqlCommand("dbo.FreshSaveSupplierPayment",conn,tx){CommandType=CommandType.StoredProcedure};
        Actor(c,actor);Param(c,"@key",SqlDbType.UniqueIdentifier,key);Param(c,"@id",SqlDbType.Int,id);Param(c,"@method",SqlDbType.TinyInt,method);Number(c,"@amount",amount,6);Param(c,"@reference",SqlDbType.NVarChar,reference,100);Param(c,"@reverse",SqlDbType.BigInt,reverse);Param(c,"@reason",SqlDbType.NVarChar,reason,300);
        try{var payment=(long)(await c.ExecuteScalarAsync(ct))!;await tx.CommitAsync(ct);return payment;}
        catch(SqlException ex) when(ex.Number==53961){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number is 53962 or 53964){throw new ArgumentException("Check invoice outstanding, register cash and payment reference.");}
        catch(SqlException ex) when(ex.Number is 53963 or 2601 or 2627 or 1205){throw new FreshPurchaseConflictException();}
    }
    public async Task CancelAsync(FreshAuthIdentity actor,int id,string version,CancellationToken ct)
    {
        Guard(actor);var expected=Version(id,version);
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await using var c=new SqlCommand("dbo.FreshCancelPurchaseDraft",conn,tx){CommandType=CommandType.StoredProcedure};Actor(c,actor);Param(c,"@id",SqlDbType.Int,id);Param(c,"@expected",SqlDbType.Binary,expected,8);
        try{await c.ExecuteNonQueryAsync(ct);await tx.CommitAsync(ct);}
        catch(SqlException ex) when(ex.Number==53961){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==53963){throw new FreshPurchaseConflictException();}
    }
}
