using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed record PurchaseSource(int Id,string Code,string Name,string Country,byte Type);
public sealed record PurchaseItem(string Key,string Code,string Name,byte Unit,string? Colour);
public sealed record PurchaseHeader(long Id,string Invoice,DateTime Date,string Supplier,string Country,decimal Total);
public sealed record PurchaseLot(long Id,string Invoice,string Code,string Name,byte Unit,decimal Received,decimal Available,decimal LandedTotal,decimal LandedUnit);
public sealed record PurchaseDraftSummary(long Id,string Invoice,string Supplier,DateTime Date);
public sealed record PurchaseDraft(long Id,Guid Key,string Version,int Supplier,int? Agent,string Invoice,DateTime Date,List<PurchaseLineInput> Lines);
public sealed record PurchasePage(IReadOnlyList<PurchaseSource> Sources,IReadOnlyList<PurchaseItem> Items,IReadOnlyList<PurchaseHeader> Purchases,IReadOnlyList<PurchaseLot> Lots,IReadOnlyList<PurchaseDraftSummary> Drafts,PurchaseDraft? Draft);
public sealed record SupplierComparisonMaterial(int Id,string Code,string Name,string? Colour);
public sealed record SupplierComparisonRate(string Supplier,string Country,string Invoice,DateTime Date,string? Colour,byte Unit,decimal Quantity,decimal PurchaseRate,decimal LandedRate);
public sealed record SupplierComparisonPage(int? Material,IReadOnlyList<SupplierComparisonMaterial> Materials,IReadOnlyList<SupplierComparisonRate> Rates);
public sealed class PurchaseLineInput
{
    public string? Item {get;set;}
    public decimal? Quantity {get;set;}
    public decimal? PurchaseAmount {get;set;}
    public decimal? AgentFee {get;set;}
    public decimal? Shipping {get;set;}
    public decimal? Transport {get;set;}
    public decimal? OtherExpense {get;set;}
}
public sealed partial class FreshProductService
{
    public async Task<PurchasePage> PurchasesAsync(FreshAuthIdentity actor,CancellationToken ct,long? draftId=null)
    {
        if(!CanManagePurchases(actor))throw new UnauthorizedAccessException();
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshPurchasePage",conn,tx){CommandType=CommandType.StoredProcedure};
            if(!MaterialManagementEnabled)cmd.Parameters.Add("@readyOnly",SqlDbType.Bit).Value=true;
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);MasterParam(cmd,"@draftId",SqlDbType.BigInt,8,draftId);
            var drafts=new List<PurchaseDraftSummary>();PurchaseDraft? draft=null;
            var sources=new List<PurchaseSource>();var items=new List<PurchaseItem>();var headers=new List<PurchaseHeader>();var lots=new List<PurchaseLot>();
            await using(var rd=await cmd.ExecuteReaderAsync(ct))
            {
                while(await rd.ReadAsync(ct))sources.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.GetString(3),rd.GetByte(4)));
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))items.Add(new(rd.GetString(0),rd.GetString(1),rd.GetString(2),rd.GetByte(3),MasterNullable(rd,4)));
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))headers.Add(new(rd.GetInt64(0),rd.GetString(1),rd.GetDateTime(2),rd.GetString(3),rd.GetString(4),rd.GetDecimal(5)));
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))lots.Add(new(rd.GetInt64(0),rd.GetString(1),rd.GetString(2),rd.GetString(3),rd.GetByte(4),rd.GetDecimal(5),rd.GetDecimal(6),rd.GetDecimal(7),rd.GetDecimal(8)));
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))drafts.Add(new(rd.GetInt64(0),rd.GetString(1),rd.GetString(2),rd.GetDateTime(3)));
                await rd.NextResultAsync(ct);
                if(await rd.ReadAsync(ct))draft=new(rd.GetInt64(0),rd.GetGuid(1),Convert.ToHexString(rd.GetFieldValue<byte[]>(2)),rd.GetInt32(3),rd.IsDBNull(4)?null:rd.GetInt32(4),rd.GetString(5),rd.GetDateTime(6),new());
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))draft!.Lines.Add(new(){Item=rd.GetString(0),Quantity=rd.GetDecimal(1),PurchaseAmount=rd.GetDecimal(2),AgentFee=rd.GetDecimal(3),Shipping=rd.GetDecimal(4),Transport=rd.GetDecimal(5),OtherExpense=rd.GetDecimal(6)});
            }
            await tx.CommitAsync(ct);return new(sources,items,headers,lots,drafts,draft);
        }
        catch(SqlException ex) when(ex.Number==53202){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==53201){throw new ArgumentException("Draft unavailable.");}
    }

    public async Task<SupplierComparisonPage> SupplierComparisonAsync(FreshAuthIdentity actor,int? material,CancellationToken ct)
    {
        if(!CanManagePurchases(actor))throw new UnauthorizedAccessException();
        if(material is <=0)throw new ArgumentException("Invalid material.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshSupplierComparison",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);Id(cmd,"@material",material);
            var materials=new List<SupplierComparisonMaterial>();
            var rates=new List<SupplierComparisonRate>();
            await using(var rd=await cmd.ExecuteReaderAsync(ct))
            {
                while(await rd.ReadAsync(ct))materials.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),MasterNullable(rd,3)));
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))rates.Add(new(rd.GetString(0),rd.GetString(1),rd.GetString(2),rd.GetDateTime(3),MasterNullable(rd,4),rd.GetByte(5),rd.GetDecimal(6),rd.GetDecimal(7),rd.GetDecimal(8)));
            }
            await tx.CommitAsync(ct);return new(material,materials,rates);
        }
        catch(SqlException ex) when(ex.Number==53202){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==53201){throw new ArgumentException("Unknown material.");}
    }

    public async Task<long> ReceivePurchaseAsync(FreshAuthIdentity actor,Guid key,int supplier,int? agent,string invoice,DateOnly date,IReadOnlyList<PurchaseLineInput> input,CancellationToken ct,bool draft=false,long? draftId=null,string? expected=null)
    {
        if(!CanManagePurchases(actor))throw new UnauthorizedAccessException();
        invoice=MasterText(invoice,100)??throw new ArgumentException("Invoice reference required.");
        if(key==Guid.Empty||supplier<=0||agent is <=0||input.Count>50||date==default||draftId is <=0||draftId.HasValue!=(expected is not null)||expected is not null&&(expected.Length!=16||!expected.All(Uri.IsHexDigit)))throw new ArgumentException("Invalid purchase.");
        var lines=new List<object>();
        foreach(var row in input)
        {
            if(string.IsNullOrWhiteSpace(row.Item)&&!row.Quantity.HasValue&&!row.PurchaseAmount.HasValue&&!row.AgentFee.HasValue&&!row.Shipping.HasValue&&!row.Transport.HasValue&&!row.OtherExpense.HasValue)continue;
            var item=row.Item??"";
            if(item.Length<3||item[1]!=':'||item[0] is not ('M' or 'P')||!int.TryParse(item.AsSpan(2),out int id)||id<=0||row.Quantity is null or <=0||row.PurchaseAmount is null)
                throw new ArgumentException("Select an item, quantity and line purchase amount.");
            if(!MaterialManagementEnabled&&item[0]=='M')throw new ArgumentException("Only ready-made products may be received while material management is disabled.");
            decimal q=row.Quantity.Value,cost=row.PurchaseAmount.Value,fee=row.AgentFee??0,ship=row.Shipping??0,transport=row.Transport??0,other=row.OtherExpense??0;
            if(new[]{q,cost,fee,ship,transport,other}.Any(v=>!ValidMoney(v))||!ValidMoney(cost+fee+ship+transport+other))throw new ArgumentException("Use nonnegative KWD amounts and valid quantities (three decimals).");
            lines.Add(new{materialId=item[0]=='M'?(int?)id:null,productId=item[0]=='P'?(int?)id:null,quantity=q,purchaseAmount=cost,agentFee=fee,shipping=ship,transport,otherExpense=other});
        }
        if(lines.Count==0)throw new ArgumentException("Enter at least one item.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshPurchaseReceive",conn,tx){CommandType=CommandType.StoredProcedure};
            if(!MaterialManagementEnabled)cmd.Parameters.Add("@readyOnly",SqlDbType.Bit).Value=true;
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);Id(cmd,"@supplier",supplier);Id(cmd,"@agent",agent);
            MasterParam(cmd,"@key",SqlDbType.UniqueIdentifier,16,key);MasterParam(cmd,"@invoice",SqlDbType.NVarChar,100,invoice);
            MasterParam(cmd,"@date",SqlDbType.Date,3,date.ToDateTime(TimeOnly.MinValue));
            MasterParam(cmd,"@payload",SqlDbType.NVarChar,-1,JsonSerializer.Serialize(lines));
            MasterParam(cmd,"@draft",SqlDbType.Bit,1,draft);MasterParam(cmd,"@draftId",SqlDbType.BigInt,8,draftId);MasterParam(cmd,"@expected",SqlDbType.Binary,8,expected is null?null:Convert.FromHexString(expected));
            long purchase;
            await using(var rd=await cmd.ExecuteReaderAsync(ct))
            {if(!await rd.ReadAsync(ct))throw new InvalidOperationException("Purchase result missing.");purchase=rd.GetInt64(0);}
            await tx.CommitAsync(ct);return purchase;
        }
        catch(SqlException ex) when(ex.Number==53202){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number is 53203 or 2601 or 2627 or 1205){throw new FreshProductConflictException();}
        catch(SqlException ex) when(ex.Number is 53201 or 8115 or 13609){throw new ArgumentException("Invalid purchase data.");}
    }

    public async Task CancelPurchaseDraftAsync(FreshAuthIdentity actor,long id,string expected,CancellationToken ct)
    {
        if(!CanManagePurchases(actor))throw new UnauthorizedAccessException();
        if(id<=0||expected is null||expected.Length!=16||!expected.All(Uri.IsHexDigit))throw new ArgumentException("Invalid draft.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshCancelPurchaseDraft",conn,tx){CommandType=CommandType.StoredProcedure};
            if(!MaterialManagementEnabled)cmd.Parameters.Add("@readyOnly",SqlDbType.Bit).Value=true;
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
            MasterParam(cmd,"@id",SqlDbType.BigInt,8,id);MasterParam(cmd,"@expected",SqlDbType.Binary,8,Convert.FromHexString(expected));
            await cmd.ExecuteNonQueryAsync(ct);await tx.CommitAsync(ct);
        }
        catch(SqlException ex) when(ex.Number==53202){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number is 53203 or 1205){throw new FreshProductConflictException();}
        catch(SqlException ex) when(ex.Number==53201){throw new ArgumentException("Invalid draft.");}
    }

    public async Task ReturnPurchaseAsync(FreshAuthIdentity actor,Guid key,long line,decimal qty,string reason,CancellationToken ct)
    {
        if(!CanManagePurchases(actor))throw new UnauthorizedAccessException();
        reason=MasterText(reason,300)??throw new ArgumentException("Reason required.");
        if(key==Guid.Empty||line<=0||qty<=0||!ValidMoney(qty))throw new ArgumentException("Invalid return.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshPurchaseReturn",conn,tx){CommandType=CommandType.StoredProcedure};
            if(!MaterialManagementEnabled)cmd.Parameters.Add("@readyOnly",SqlDbType.Bit).Value=true;
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
            MasterParam(cmd,"@key",SqlDbType.UniqueIdentifier,16,key);MasterParam(cmd,"@line",SqlDbType.BigInt,8,line);
            MasterDecimal(cmd,"@qty",qty);MasterParam(cmd,"@reason",SqlDbType.NVarChar,300,reason);
            await cmd.ExecuteNonQueryAsync(ct);await tx.CommitAsync(ct);
        }
        catch(SqlException ex) when(ex.Number==53202){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number is 53203 or 53204 or 2601 or 2627 or 1205){throw new FreshProductConflictException();}
        catch(SqlException ex) when(ex.Number==53201){throw new ArgumentException("Invalid return data.");}
    }
}
