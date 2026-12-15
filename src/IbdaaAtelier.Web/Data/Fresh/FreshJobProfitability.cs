using System.Data;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed record FreshJobProfitabilityRow(long Id,string Invoice,string Product,string ProductAr,byte Kind,
    string Tailor,string TailorAr,FreshJobFinancialSummary Costs);
public sealed record FreshJobProfitabilityPage(DateTime From,DateTime To,int? Tailor,byte? Kind,string? Search,byte? Costing,
    IReadOnlyList<FreshReportTailor> Tailors,IReadOnlyList<FreshJobProfitabilityRow> Rows,bool Truncated)
{
    public int RecordedCount=>Rows.Count(x=>x.Costs.RecordedDirectBalance.HasValue);
    public int PendingCount=>Rows.Count-RecordedCount;
    public decimal GrossRevenue=>Rows.Sum(x=>x.Costs.Revenue);
    public decimal RecordedRevenue=>Rows.Where(x=>x.Costs.RecordedDirectBalance.HasValue).Sum(x=>x.Costs.Revenue);
    public decimal RecordedDirectCost=>Rows.Where(x=>x.Costs.RecordedDirectBalance.HasValue).Sum(x=>x.Costs.MaterialCost!.Value+x.Costs.LabourCost!.Value);
    public decimal RecordedBalance=>RecordedRevenue-RecordedDirectCost;
    public static string KindLabel(byte kind,bool ar)=>kind==2?(ar?"خياطة":"Tailoring"):(ar?"تعديل":"Alteration");
    public static string StatusLabel(FreshJobFinancialSummary costs,bool ar)=>costs.RecordedDirectBalance.HasValue?(ar?"مسجلة":"Recorded"):(ar?"قيد التسجيل":"Pending");
}

public sealed partial class FreshProductService
{
    public static bool CanViewJobProfitability(FreshAuthIdentity actor)=>FreshJobCardService.CanViewCosts(actor);
    public async Task<FreshJobProfitabilityPage> JobProfitabilityAsync(FreshAuthIdentity actor,DateTime? from,DateTime? to,
        int? tailor,byte? kind,string? search,byte? costing,CancellationToken ct)
    {
        if(!CanViewJobProfitability(actor))throw new UnauthorizedAccessException();
        var end=to?.Date??DateTime.UtcNow.AddHours(3).Date;
        var start=from?.Date??(end.Year>=1900?end.AddDays(-29):end);
        search=string.IsNullOrWhiteSpace(search)?null:search.Trim();
        if(start.Year<1900||end.Year>9998||start>end||(end-start).TotalDays>365||
            tailor is <=0||kind is not (null or 2 or 3)||costing is not (null or 1 or 2)||search?.Length>120)
            throw new ArgumentException("Invalid report filters.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshJobProfitabilityReport",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);Id(cmd,"@tailor",tailor);
            cmd.Parameters.Add("@from",SqlDbType.Date).Value=start;cmd.Parameters.Add("@to",SqlDbType.Date).Value=end;
            cmd.Parameters.Add("@kind",SqlDbType.TinyInt).Value=(object?)kind??DBNull.Value;
            cmd.Parameters.Add("@search",SqlDbType.NVarChar,120).Value=(object?)search??DBNull.Value;
            cmd.Parameters.Add("@costing",SqlDbType.TinyInt).Value=(object?)costing??DBNull.Value;
            var rows=new List<FreshJobProfitabilityRow>();var tailors=new List<FreshReportTailor>();
            await using(var r=await cmd.ExecuteReaderAsync(ct))
            {
                while(await r.ReadAsync(ct))rows.Add(new(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetByte(4),r.GetString(5),r.GetString(6),
                    new(r.GetDecimal(7),r.IsDBNull(8)?null:r.GetDecimal(8),r.IsDBNull(9)?null:r.GetDecimal(9),r.GetBoolean(10))));
                await r.NextResultAsync(ct);
                while(await r.ReadAsync(ct))tailors.Add(new(r.GetInt32(0),r.GetString(1),r.GetString(2)));
            }
            await tx.CommitAsync(ct);
            return new(start,end,tailor,kind,search,costing,tailors,rows.Take(1000).ToArray(),rows.Count>1000);
        }
        catch(SqlException ex) when(ex.Number==53921){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==53922){throw new ArgumentException("Invalid report filters.");}
    }
}
