using System.Data;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed record FreshDashboardOrder(string Invoice,DateTime Due,byte Status,byte Channel,bool Ready);
public sealed record FreshDashboard(bool AllOrders,long? TodayOrders,long? OpenOrders,long? DueOrders,long? ReadyOrders,long? AssignedJobs,long? QcJobs,decimal? TodayNetCollection,decimal? Outstanding,IReadOnlyList<FreshDashboardOrder> Recent,long? NewJobs,long? Approaching,long? Overdue,IReadOnlyList<FreshDashboardOrder> DueAlerts,int AlertDays,long? ReceivedJobs=null,long? TailoringJobs=null,long? UrgentJobs=null,long? OverdueJobs=null,long? DueTodayJobs=null,long? ReworkJobs=null);

public sealed partial class FreshProductService
{
    public async Task<FreshDashboard> DashboardAsync(FreshAuthIdentity actor,CancellationToken ct)
    {
        if(!FreshAuthorization.Valid(actor))throw new UnauthorizedAccessException();
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshDashboard",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
            var rows=new List<FreshDashboardOrder>();var alerts=new List<FreshDashboardOrder>();
            FreshDashboard result;
            await using(var reader=await cmd.ExecuteReaderAsync(ct))
            {
                if(!await reader.ReadAsync(ct))throw new InvalidOperationException("Missing dashboard summary.");
                long? Count(int i)=>reader.IsDBNull(i)?null:reader.GetInt64(i);
                decimal? Money(int i)=>reader.IsDBNull(i)?null:reader.GetDecimal(i);
                result=new(reader.GetBoolean(0),Count(1),Count(2),Count(3),Count(4),Count(5),Count(6),Money(7),Money(8),rows,Count(9),Count(10),Count(11),alerts,reader.GetInt32(12),Count(13),Count(14),Count(15),Count(16),Count(17),Count(18));
                await reader.NextResultAsync(ct);
                while(await reader.ReadAsync(ct))rows.Add(new(reader.GetString(0),reader.GetDateTime(1),reader.GetByte(2),reader.GetByte(3),reader.GetBoolean(4)));
                await reader.NextResultAsync(ct);
                while(await reader.ReadAsync(ct))alerts.Add(new(reader.GetString(0),reader.GetDateTime(1),reader.GetByte(2),reader.GetByte(3),reader.GetBoolean(4)));
            }
            await tx.CommitAsync(ct);return result;
        }
        catch(SqlException ex) when(ex.Number==53701){throw new UnauthorizedAccessException();}
    }
}
