using System.Data;
using Microsoft.Data.SqlClient;
namespace IbdaaAtelier.Web.Data.Fresh;

public sealed record FreshOrderRegisterRow(long Id,string Invoice,string Customer,string CustomerAr,string Mobile,DateTime Created,DateTime Due,byte Channel,byte Status,decimal Total,decimal Received,bool Ready)
{
    public bool Urgent {get;init;}
    public string? Version {get;init;}
    public bool CanUrgent {get;init;}
    public bool CanCancel {get;init;}
    public decimal Balance=>Status==7?0:Math.Max(0,Total-Received);
}
public sealed record FreshOrderRegisterPage(string Search,DateTime? From,DateTime? To,byte? Status,long? Next,bool Contact,IReadOnlyList<FreshOrderRegisterRow> Rows,byte? Channel=null,byte? Payment=null);

public sealed partial class FreshProductService
{
    // Viewing the order register is not authorization to collect money.
    public static bool CanViewOrderRegister(FreshAuthIdentity actor)=>
        CanCollect(actor)||((actor.Role is FreshRole.Owner or FreshRole.Admin)&&
            FreshAuthorization.Can(actor,FreshPermission.ViewAllOrders)&&FreshAuthorization.Can(actor,FreshPermission.ViewPricesPayments));

    public static bool CanCancelOrder(FreshAuthIdentity actor)=>
        actor.Role is FreshRole.Owner or FreshRole.Admin &&
        FreshAuthorization.Can(actor,FreshPermission.CancelOrder)&&FreshAuthorization.Can(actor,FreshPermission.ViewAllOrders)&&FreshAuthorization.Can(actor,FreshPermission.ViewPricesPayments);

    public async Task CancelUnpaidOrderAsync(FreshAuthIdentity actor,long order,string? expected,string? reason,CancellationToken ct)
    {
        if(!CanCancelOrder(actor))throw new UnauthorizedAccessException();
        reason=reason?.Trim();
        if(order<=0||expected?.Length!=16||string.IsNullOrWhiteSpace(reason)||reason.Length>300)throw new ArgumentException("Invalid cancellation details.");
        byte[] version;
        try{version=Convert.FromHexString(expected);}catch(FormatException){throw new ArgumentException("Invalid order version.");}
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshCancelUnpaidOrder",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
            cmd.Parameters.Add("@order",SqlDbType.BigInt).Value=order;
            cmd.Parameters.Add("@expected",SqlDbType.Binary,8).Value=version;
            cmd.Parameters.Add("@reason",SqlDbType.NVarChar,300).Value=reason;
            await cmd.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch(SqlException ex) when(ex.Number==53812){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number is 53813 or 1205){throw new FreshBookingConflictException();}
        catch(SqlException ex) when(ex.Number is 53811 or 53814 or 53815){throw new ArgumentException(ex.Number==53814?"Order has payment history. Settle it before cancellation.":ex.Number==53815?"Order has started work or shipment.":"Invalid cancellation details.");}
    }

    public async Task<FreshOrderRegisterPage> OrderRegisterAsync(FreshAuthIdentity actor,string? search,DateTime? from,DateTime? to,byte? status,long? before,CancellationToken ct,byte? channel=null,byte? payment=null)
    {
        if(!CanViewOrderRegister(actor))throw new UnauthorizedAccessException();
        search=search?.Trim()??"";
        if(search.Length>100||before is <=0||status is <1 or >7||channel is <1 or >3||payment is <1 or >3||from?.Year<1900||to?.Year<1900||from?.Year>9998||to?.Year>9998||from>to)throw new ArgumentException("Invalid order filter.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshOrderRegister",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
            cmd.Parameters.Add("@search",SqlDbType.NVarChar,100).Value=search;
            cmd.Parameters.Add("@from",SqlDbType.Date).Value=(object?)from?.Date??DBNull.Value;
            cmd.Parameters.Add("@to",SqlDbType.Date).Value=(object?)to?.Date??DBNull.Value;
            cmd.Parameters.Add("@status",SqlDbType.TinyInt).Value=(object?)status??DBNull.Value;
            cmd.Parameters.Add("@before",SqlDbType.BigInt).Value=(object?)before??DBNull.Value;
            cmd.Parameters.Add("@channel",SqlDbType.TinyInt).Value=(object?)channel??DBNull.Value;
            cmd.Parameters.Add("@payment",SqlDbType.TinyInt).Value=(object?)payment??DBNull.Value;
            var rows=new List<FreshOrderRegisterRow>();
            await using(var r=await cmd.ExecuteReaderAsync(ct))while(await r.ReadAsync(ct))
                rows.Add(new(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetDateTime(5),r.GetDateTime(6),r.GetByte(7),r.GetByte(8),r.GetDecimal(9),r.GetDecimal(10),r.GetBoolean(11))
                {Urgent=r.FieldCount>=15&&r.GetBoolean(12),Version=r.FieldCount>=15?Convert.ToHexString((byte[])r.GetValue(13)):null,CanUrgent=r.FieldCount>=15&&r.GetBoolean(14),CanCancel=r.FieldCount>=16&&r.GetBoolean(15)});
            await tx.CommitAsync(ct);
            long? next=rows.Count>25?rows[24].Id:null;
            return new(search,from,to,status,next,FreshAuthorization.Can(actor,FreshPermission.ViewCustomerContact),rows.Take(25).ToArray(),channel,payment);
        }
        catch(SqlException ex) when(ex.Number==53801){throw new UnauthorizedAccessException();}
    }
}
