using System.Data;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;
public sealed record FreshPaymentItem(string Name,string NameAr,string Size,string Colour,int Quantity,decimal Total,byte Stage);
public sealed record FreshPaymentEntry(byte Kind,byte Method,decimal Amount,DateTime At,long Id=0,decimal Refundable=0,bool IsCollectionReversal=false)
{
    public decimal SignedAmount=>Kind==2||IsCollectionReversal?-Amount:Amount;
}
public sealed record FreshPaymentOrder(long Id,string Invoice,decimal Total,decimal Received,decimal Outstanding,byte Status,byte Fulfillment,bool AllReady)
{
    public IReadOnlyList<FreshPaymentItem> Items {get;init;}=[];
    public IReadOnlyList<FreshPaymentEntry> Payments {get;init;}=[];
}
public sealed record FreshCheckoutPayment(Guid Key,decimal Amount,byte Method,decimal? Tendered,string? Reference);
public sealed record FreshPaymentResult(long TransactionId,string Invoice,decimal Total,decimal Received,decimal Outstanding,bool Replayed);
public sealed record FreshRecoveredTransaction(long OrderId,string Invoice);
public sealed partial class FreshProductService
{
    public static bool CanCollect(FreshAuthIdentity actor)=>
        (actor.Role is FreshRole.Owner or FreshRole.Admin or FreshRole.Cashier)&&
        FreshAuthorization.Can(actor,FreshPermission.CollectPayment)&&FreshAuthorization.Can(actor,FreshPermission.ViewPricesPayments);

    // A recovery lookup never creates or retries a financial transaction.
    public async Task<FreshRecoveredTransaction?> RecoverTransactionAsync(FreshAuthIdentity actor,Guid key,byte kind,CancellationToken ct)
    {
        if(key==Guid.Empty||kind is <1 or >2)throw new ArgumentException("Invalid recovery request.");
        if(kind==1?(!CanBook(actor)||!FreshCustomerService.CanRead(actor)):!CanCollect(actor))throw new UnauthorizedAccessException();
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshTransactionRecovery",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
            cmd.Parameters.Add("@key",SqlDbType.UniqueIdentifier).Value=key;
            cmd.Parameters.Add("@kind",SqlDbType.TinyInt).Value=kind;
            FreshRecoveredTransaction? result=null;
            await using(var rd=await cmd.ExecuteReaderAsync(ct))
            {
                if(await rd.ReadAsync(ct))result=new(rd.GetInt64(0),rd.GetString(1));
            }
            await tx.CommitAsync(ct);return result;
        }
        catch(SqlException ex) when(ex.Number==52601){throw new UnauthorizedAccessException();}
    }

    public static bool CanApprovePosRecovery(FreshAuthIdentity actor)=>
        (actor.Role is FreshRole.Owner or FreshRole.Admin)&&
        FreshAuthorization.Can(actor,FreshPermission.ViewAllOrders)&&FreshAuthorization.Can(actor,FreshPermission.ApproveRefund);

    public async Task SealPosRequestAsync(FreshAuthIdentity actor,FreshAuthIdentity approver,Guid key,byte kind,CancellationToken ct)
    {
        if(key==Guid.Empty||kind is <1 or >2)throw new ArgumentException("Invalid recovery request.");
        if(!CanApprovePosRecovery(approver)||(kind==1?(!CanBook(actor)||!FreshCustomerService.CanRead(actor)):!CanCollect(actor)))
            throw new UnauthorizedAccessException();
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshSealPosRequest",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
            Id(cmd,"@approver",approver.UserId);Id(cmd,"@approverVersion",approver.AuthVersion);
            cmd.Parameters.Add("@key",SqlDbType.UniqueIdentifier).Value=key;
            cmd.Parameters.Add("@kind",SqlDbType.TinyInt).Value=kind;
            await cmd.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch(SqlException ex) when(ex.Number==52601){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number is 52603 or 1205){throw new FreshBookingConflictException();}
    }

    public static bool CanHandover(FreshAuthIdentity actor)=>CanCollect(actor)&&FreshAuthorization.Can(actor,FreshPermission.ShopHandover);
    public async Task<string> HandoverAsync(FreshAuthIdentity actor,long order,CancellationToken ct)
    {
        if(!CanHandover(actor))throw new UnauthorizedAccessException();
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshShopHandover",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
            cmd.Parameters.Add("@order",SqlDbType.BigInt).Value=order;
            var invoice=(string?)await cmd.ExecuteScalarAsync(ct)??throw new InvalidOperationException("Missing handover result.");
            await tx.CommitAsync(ct);return invoice;
        }
        catch(SqlException ex) when(ex.Number==52601){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number is 52603 or 1205){throw new FreshBookingConflictException();}
    }

    public async Task<FreshPaymentOrder?> PaymentOrderAsync(FreshAuthIdentity actor,string invoice,CancellationToken ct)
    {
        if(!CanCollect(actor))throw new UnauthorizedAccessException();
        if(string.IsNullOrWhiteSpace(invoice)||invoice.Length>30)throw new ArgumentException("Invalid invoice.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await using var cmd=new SqlCommand("dbo.FreshPaymentOrder",conn,tx){CommandType=CommandType.StoredProcedure};
        Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
        cmd.Parameters.Add("@invoice",SqlDbType.VarChar,30).Value=invoice.Trim().ToUpperInvariant();
        FreshPaymentOrder? row=null;
        await using(var rd=await cmd.ExecuteReaderAsync(ct))
        {
            if(await rd.ReadAsync(ct))
            {
                row=new(rd.GetInt64(0),rd.GetString(1),rd.GetDecimal(2),rd.GetDecimal(3),rd.GetDecimal(4),rd.GetByte(5),rd.GetByte(6),rd.GetBoolean(7));
                var items=new List<FreshPaymentItem>();var payments=new List<FreshPaymentEntry>();
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))items.Add(new(rd.GetString(0),rd.GetString(1),rd.GetString(2),rd.GetString(3),rd.GetInt32(4),rd.GetDecimal(5),rd.GetByte(6)));
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))payments.Add(new(rd.GetByte(0),rd.GetByte(1),rd.GetDecimal(2),rd.GetDateTime(3),rd.FieldCount>=6?rd.GetInt64(4):0,rd.FieldCount>=6?rd.GetDecimal(5):0,rd.FieldCount>=7&&rd.GetBoolean(6)));
                row=row with{Items=items,Payments=payments};
            }
        }
        await tx.CommitAsync(ct);return row;
    }
    public static bool CanRefund(FreshAuthIdentity actor)=>
        (actor.Role is FreshRole.Owner or FreshRole.Admin)&&CanCollect(actor)&&FreshAuthorization.Can(actor,FreshPermission.ViewAllOrders)&&FreshAuthorization.Can(actor,FreshPermission.ApproveRefund);

    public async Task<string> RefundAsync(FreshAuthIdentity actor,Guid key,long order,long original,decimal amount,string? reason,string? reference,CancellationToken ct,bool reverse=false)
    {
        if(!CanRefund(actor))throw new UnauthorizedAccessException();
        reason=reason?.Trim();reference=string.IsNullOrWhiteSpace(reference)?null:reference.Trim().ToUpperInvariant();
        if(key==Guid.Empty||order<=0||original<=0||amount<=0||amount>999999999999999.999m||decimal.Round(amount,3)!=amount||string.IsNullOrWhiteSpace(reason)||reason.Length>300||(reference is not null&&(reference.Length>100||reference.Any(ch=>ch<33||ch>126))))throw new ArgumentException("Invalid refund details.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshRefundPayment",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
            cmd.Parameters.Add("@key",SqlDbType.UniqueIdentifier).Value=key;
            cmd.Parameters.Add("@order",SqlDbType.BigInt).Value=order;cmd.Parameters.Add("@original",SqlDbType.BigInt).Value=original;
            cmd.Parameters.Add("@reverse",SqlDbType.Bit).Value=reverse;
            var money=cmd.Parameters.Add("@amount",SqlDbType.Decimal);money.Precision=18;money.Scale=3;money.Value=amount;
            cmd.Parameters.Add("@reason",SqlDbType.NVarChar,300).Value=reason;
            cmd.Parameters.Add("@reference",SqlDbType.VarChar,100).Value=(object?)reference??DBNull.Value;
            var invoice=(string?)await cmd.ExecuteScalarAsync(ct)??throw new InvalidOperationException("Missing refund result.");
            await tx.CommitAsync(ct);return invoice;
        }
        catch(SqlException ex) when(ex.Number==52611){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number is 52613 or 1205){throw new FreshBookingConflictException();}
        catch(SqlException ex) when(ex.Number==52614){throw new InvalidOperationException(reverse?"Original cash register is closed.":"Open your cash register and check available cash.");}
        catch(SqlException ex) when(ex.Number==52612){throw new ArgumentException("Refund is invalid or exceeds available amount.");}
    }

    public async Task<FreshPaymentResult> CollectAsync(FreshAuthIdentity actor,Guid key,long order,decimal amount,byte method,decimal? tendered,string? reference,CancellationToken ct)
    {
        if(order<=0)throw new ArgumentException("Invalid order.");
        var payment=ValidateCheckoutPayment(actor,new(key,amount,method,tendered,reference));
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        var result=await CollectInTransactionAsync(conn,tx,actor,order,payment,ct);
        await tx.CommitAsync(ct);return result;
    }

    private static FreshCheckoutPayment ValidateCheckoutPayment(FreshAuthIdentity actor,FreshCheckoutPayment payment)
    {
        if(!CanCollect(actor))throw new UnauthorizedAccessException();
        var reference=string.IsNullOrWhiteSpace(payment.Reference)?null:payment.Reference.Trim().ToUpperInvariant();
        static bool Money(decimal value)=>value>=0&&value<=999999999999999.999m&&decimal.Round(value,3)==value;
        var amount=payment.Amount;var method=payment.Method;var tendered=payment.Tendered;
        if(payment.Key==Guid.Empty||!Money(amount)||amount<=0||method is <1 or >6||
           (method==1&&(tendered is null||!Money(tendered.Value)||tendered.Value<amount||reference is not null))||
           (method!=1&&(tendered is not null||reference is null||reference.Length>100||reference.Any(c=>c<33||c>126))))
            throw new ArgumentException("Invalid payment details.");
        return payment with{Reference=reference};
    }

    private static async Task<FreshPaymentResult> CollectInTransactionAsync(SqlConnection conn,SqlTransaction tx,FreshAuthIdentity actor,long order,FreshCheckoutPayment payment,CancellationToken ct)
    {
        var (key,amount,method,tendered,reference)=payment;
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshCollectPayment",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
            cmd.Parameters.Add("@key",SqlDbType.UniqueIdentifier).Value=key;
            cmd.Parameters.Add("@order",SqlDbType.BigInt).Value=order;
            cmd.Parameters.Add("@method",SqlDbType.TinyInt).Value=method;
            cmd.Parameters.Add("@reference",SqlDbType.VarChar,100).Value=(object?)reference??DBNull.Value;
            void AddMoney(string name,decimal? value){var p=cmd.Parameters.Add(name,SqlDbType.Decimal);p.Precision=18;p.Scale=3;p.Value=(object?)value??DBNull.Value;}
            AddMoney("@amount",amount);AddMoney("@tendered",tendered);
            FreshPaymentResult row;
            await using(var rd=await cmd.ExecuteReaderAsync(ct)){
                if(!await rd.ReadAsync(ct))throw new InvalidOperationException("Payment result unavailable.");
                row=new(rd.GetInt64(0),rd.GetString(1),rd.GetDecimal(2),rd.GetDecimal(3),rd.GetDecimal(4),rd.GetBoolean(5));
            }
            return row;
        }
        catch(SqlException ex) when(ex.Number==52601){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==52603){throw new FreshBookingConflictException();}
        catch(SqlException ex) when(ex.Number==52605){throw new ArgumentException("Payment method disabled. Reload the page to review enabled methods.");}
        catch(SqlException ex) when(ex.Number is 52602 or 52604){throw new ArgumentException(ex.Number==52604?"Open your cash register first.":"Payment exceeds outstanding or is invalid.");}
    }
}
