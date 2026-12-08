using System.Data;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed record InventoryTotal(string Code,string Name,byte Unit,decimal Balance,decimal? Threshold,bool Active);
public sealed record InventoryLot(long Id,string Code,string Name,byte Unit,string Invoice,decimal Received,decimal Balance,long LastMovement);
public sealed record InventoryMovement(long Id,long Lot,string Code,byte Kind,decimal Delta,decimal? CountedFrom,string? Reason,DateTime At);
public sealed record InventoryPage(IReadOnlyList<InventoryTotal> Totals,IReadOnlyList<InventoryLot> Lots,IReadOnlyList<InventoryMovement> Movements,long? Next);
public sealed partial class FreshProductService
{
    public async Task<InventoryPage> InventoryAsync(FreshAuthIdentity actor,long? before,CancellationToken ct)
    {
        if(!CanManagePurchases(actor))throw new UnauthorizedAccessException();
        if(before is <=0)throw new ArgumentException("Invalid page.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshInventoryPage",conn,tx){CommandType=CommandType.StoredProcedure};
            if(!MaterialManagementEnabled)cmd.Parameters.Add("@readyOnly",SqlDbType.Bit).Value=true;
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);MasterParam(cmd,"@before",SqlDbType.BigInt,8,before);
            var totals=new List<InventoryTotal>();var lots=new List<InventoryLot>();var movements=new List<InventoryMovement>();
            await using(var rd=await cmd.ExecuteReaderAsync(ct))
            {
                while(await rd.ReadAsync(ct))totals.Add(new(rd.GetString(0),rd.GetString(1),rd.GetByte(2),rd.GetDecimal(3),rd.IsDBNull(4)?null:rd.GetDecimal(4),rd.GetBoolean(5)));
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))lots.Add(new(rd.GetInt64(0),rd.GetString(1),rd.GetString(2),rd.GetByte(3),rd.GetString(4),rd.GetDecimal(5),rd.GetDecimal(6),rd.GetInt64(7)));
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))movements.Add(new(rd.GetInt64(0),rd.GetInt64(1),rd.GetString(2),rd.GetByte(3),rd.GetDecimal(4),rd.IsDBNull(5)?null:rd.GetDecimal(5),MasterNullable(rd,6),rd.GetDateTime(7)));
            }
            long? next=null;if(lots.Count>100){lots.RemoveAt(100);next=lots[^1].Id;}
            await tx.CommitAsync(ct);return new(totals,lots,movements,next);
        }
        catch(SqlException ex) when(ex.Number==53302){throw new UnauthorizedAccessException();}
    }
    public async Task AdjustStockAsync(FreshAuthIdentity actor,Guid key,long line,long previous,byte kind,decimal qty,string reason,CancellationToken ct)
    {
        if(!CanManagePurchases(actor))throw new UnauthorizedAccessException();
        reason=MasterText(reason,300)??throw new ArgumentException("Reason required.");
        if(key==Guid.Empty||line<=0||previous<=0||kind is not (3 or 4)||!ValidMoney(qty)||kind==3&&qty==0)throw new ArgumentException("Invalid adjustment.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshStockAdjust",conn,tx){CommandType=CommandType.StoredProcedure};
            if(!MaterialManagementEnabled)cmd.Parameters.Add("@readyOnly",SqlDbType.Bit).Value=true;
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
            MasterParam(cmd,"@key",SqlDbType.UniqueIdentifier,16,key);MasterParam(cmd,"@line",SqlDbType.BigInt,8,line);MasterParam(cmd,"@previous",SqlDbType.BigInt,8,previous);
            MasterParam(cmd,"@kind",SqlDbType.TinyInt,1,kind);MasterDecimal(cmd,"@qty",qty);MasterParam(cmd,"@reason",SqlDbType.NVarChar,300,reason);
            await cmd.ExecuteNonQueryAsync(ct);await tx.CommitAsync(ct);
        }
        catch(SqlException ex) when(ex.Number==53302){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number is 53303 or 53304 or 2601 or 2627 or 1205){throw new FreshProductConflictException();}
        catch(SqlException ex) when(ex.Number==53301){throw new ArgumentException("Invalid stock adjustment.");}
    }
}
