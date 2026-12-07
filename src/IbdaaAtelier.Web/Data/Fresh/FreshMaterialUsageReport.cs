using System.Data;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed record MaterialReportOption(string Code,string Name,string? NameAr);
public sealed record MaterialReportTotal(string Code,string Name,string? NameAr,byte Unit,decimal Consumed,decimal Returned,decimal Wasted,decimal Balance)
{
    public decimal Net=>Consumed-Returned;
}
public sealed record MaterialReportMovement(long Id,string Code,string Name,string? NameAr,byte Unit,byte Kind,decimal Delta,DateTime At,string PurchaseInvoice,string? OrderInvoice,long? ItemId,string? Reason);
public sealed record MaterialUsageReport(string? Code,DateOnly? From,DateOnly? To,IReadOnlyList<MaterialReportOption> Options,IReadOnlyList<MaterialReportTotal> Totals,IReadOnlyList<MaterialReportMovement> Movements,long? Next);
public sealed partial class FreshProductService
{
    public async Task<MaterialUsageReport> MaterialUsageReportAsync(FreshAuthIdentity actor,string? code,DateOnly? from,DateOnly? to,long? before,CancellationToken ct)
    {
        if(!CanManagePurchases(actor))throw new UnauthorizedAccessException();
        code=string.IsNullOrWhiteSpace(code)?null:code.Trim().ToUpperInvariant();
        if(before is <=0||code?.Length>30||from==DateOnly.MinValue||to==DateOnly.MinValue||to==DateOnly.MaxValue||(from.HasValue&&to.HasValue&&from.Value>to.Value))throw new ArgumentException("Invalid report filters.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshMaterialUsageReport",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
            cmd.Parameters.Add("@code",SqlDbType.VarChar,30).Value=(object?)code??DBNull.Value;
            cmd.Parameters.Add("@before",SqlDbType.BigInt).Value=(object?)before??DBNull.Value;
            cmd.Parameters.Add("@from",SqlDbType.Date).Value=from.HasValue?from.Value.ToDateTime(TimeOnly.MinValue):DBNull.Value;
            cmd.Parameters.Add("@to",SqlDbType.Date).Value=to.HasValue?to.Value.ToDateTime(TimeOnly.MinValue):DBNull.Value;
            var options=new List<MaterialReportOption>();var totals=new List<MaterialReportTotal>();var rows=new List<MaterialReportMovement>();
            await using(var rd=await cmd.ExecuteReaderAsync(ct))
            {
                while(await rd.ReadAsync(ct))options.Add(new(rd.GetString(0),rd.GetString(1),MasterNullable(rd,2)));
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))totals.Add(new(rd.GetString(0),rd.GetString(1),MasterNullable(rd,2),rd.GetByte(3),rd.GetDecimal(4),rd.GetDecimal(5),rd.GetDecimal(6),rd.GetDecimal(7)));
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))rows.Add(new(rd.GetInt64(0),rd.GetString(1),rd.GetString(2),MasterNullable(rd,3),rd.GetByte(4),rd.GetByte(5),rd.GetDecimal(6),rd.GetDateTime(7),rd.GetString(8),MasterNullable(rd,9),rd.IsDBNull(10)?null:rd.GetInt64(10),MasterNullable(rd,11)));
            }
            long? next=null;if(rows.Count>100){rows.RemoveAt(100);next=rows[^1].Id;}
            await tx.CommitAsync(ct);return new(code,from,to,options,totals,rows,next);
        }
        catch(SqlException ex) when(ex.Number==53302){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==53301){throw new ArgumentException("Invalid report filters.");}
    }
}
