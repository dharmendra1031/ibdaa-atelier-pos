using System.Data;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed record FreshRegisterState(long Id,decimal Opening,decimal Expected,decimal? Counted,DateTime OpenedUtc,DateTime? ClosedUtc);
public sealed record FreshRegisterPage(FreshRegisterState? Session,bool CanManage);

public sealed partial class FreshProductService
{
    public static bool CanViewRegister(FreshAuthIdentity actor)=>
        (actor.Role is FreshRole.Owner or FreshRole.Admin or FreshRole.Cashier)&&FreshAuthorization.Can(actor,FreshPermission.ViewOwnRegister);
    public static bool CanManageRegister(FreshAuthIdentity actor)=>
        CanViewRegister(actor)&&FreshAuthorization.Can(actor,FreshPermission.ManageOwnRegister);
    public async Task<FreshRegisterState?> RegisterAsync(FreshAuthIdentity actor,string? terminal,byte operation,Guid? key,long? session,decimal? cash,CancellationToken ct)
    {
        if(!CanViewRegister(actor)||(operation!=0&&!CanManageRegister(actor)))throw new UnauthorizedAccessException();
        if(string.IsNullOrWhiteSpace(terminal)||terminal.Length>20||operation>2||
           (operation!=0&&(key is null||key==Guid.Empty||cash is null||cash<0||cash>999999999999999.999m||decimal.Round(cash.Value,3)!=cash.Value||
            (operation==1&&session.HasValue)||(operation==2&&session is not >0))))throw new ArgumentException("Invalid register details.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try{
            await using var cmd=new SqlCommand("dbo.FreshRegister",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
            cmd.Parameters.Add("@terminalCode",SqlDbType.VarChar,20).Value=terminal;
            cmd.Parameters.Add("@operation",SqlDbType.TinyInt).Value=operation;
            cmd.Parameters.Add("@key",SqlDbType.UniqueIdentifier).Value=(object?)key??DBNull.Value;
            cmd.Parameters.Add("@session",SqlDbType.BigInt).Value=(object?)session??DBNull.Value;
            var money=cmd.Parameters.Add("@cash",SqlDbType.Decimal);money.Precision=18;money.Scale=3;money.Value=(object?)cash??DBNull.Value;
            FreshRegisterState? result=null;
            if(operation==0){
                await using var rd=await cmd.ExecuteReaderAsync(ct);
                if(await rd.ReadAsync(ct))result=new(rd.GetInt64(0),rd.GetDecimal(1),rd.GetDecimal(2),rd.IsDBNull(3)?null:rd.GetDecimal(3),rd.GetDateTime(4),rd.IsDBNull(5)?null:rd.GetDateTime(5));
            }else await cmd.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);return result;
        }
        catch(SqlException ex) when(ex.Number==52702){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==52703){throw new FreshBookingConflictException();}
        catch(SqlException ex) when(ex.Number==52701){throw new ArgumentException("Register or terminal not ready.");}
    }
}
