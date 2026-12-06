using System.Data;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed record FreshSetupTerminal(int Id,string Code,string Name,string? Printer,byte Paper,bool Active);
public sealed record FreshShopSetupPage(string StoreCode,string Version,bool CalendarConfirmed,bool SetupComplete,string? ConfiguredCode,IReadOnlyList<FreshSetupTerminal> Terminals);

public sealed partial class FreshProductService
{
    public async Task<FreshShopSetupPage?> ShopSetupAsync(FreshAuthIdentity actor,byte operation,string? expected,string? store,string? terminalCode,string? terminalName,string? printer,byte? paper,int? terminalId,string? configuredCode,CancellationToken ct)
    {
        if(!CanManageSettings(actor))throw new UnauthorizedAccessException();
        static bool ValidCode(string? value)=>value is {Length:>=1 and <=20}&&value.All(c=>char.IsAsciiLetterUpper(c)||char.IsAsciiDigit(c)||c is '_' or '-');
        store=store?.Trim().ToUpperInvariant();
        terminalCode=terminalCode?.Trim().ToUpperInvariant();
        terminalName=terminalName?.Trim();
        printer=string.IsNullOrWhiteSpace(printer)?null:printer.Trim();
        if(operation>4||(operation!=0&&(expected is null||expected.Length!=16||!expected.All(Uri.IsHexDigit)))||
           (operation==1&&!ValidCode(store))||(operation==2&&!ValidCode(terminalCode))||
           ((operation is 2 or 3)&&(string.IsNullOrWhiteSpace(terminalName)||terminalName.Length>100||printer?.Length>150||paper is null or <1 or >3))||
           (operation==3&&terminalId is not >0)||(operation==4&&!ValidCode(configuredCode)))
            throw new ArgumentException("Invalid shop or POS configuration.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try{
            await using var cmd=new SqlCommand("dbo.FreshShopSetup",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
            cmd.Parameters.Add("@operation",SqlDbType.TinyInt).Value=operation;
            cmd.Parameters.Add("@expected",SqlDbType.VarBinary,8).Value=operation==0?DBNull.Value:(object)Convert.FromHexString(expected!);
            cmd.Parameters.Add("@store",SqlDbType.VarChar,20).Value=(object?)store??DBNull.Value;
            cmd.Parameters.Add("@terminalCode",SqlDbType.VarChar,20).Value=(object?)terminalCode??DBNull.Value;
            cmd.Parameters.Add("@terminalName",SqlDbType.NVarChar,100).Value=(object?)terminalName??DBNull.Value;
            cmd.Parameters.Add("@printer",SqlDbType.NVarChar,150).Value=(object?)printer??DBNull.Value;
            cmd.Parameters.Add("@paper",SqlDbType.TinyInt).Value=(object?)paper??DBNull.Value;
            cmd.Parameters.Add("@terminalId",SqlDbType.Int).Value=(object?)terminalId??DBNull.Value;
            cmd.Parameters.Add("@configuredCode",SqlDbType.VarChar,20).Value=(object?)configuredCode??DBNull.Value;
            FreshShopSetupPage? result=null;
            if(operation==0){
                await using var rd=await cmd.ExecuteReaderAsync(ct);
                if(!await rd.ReadAsync(ct))throw new ArgumentException("Shop settings missing.");
                var code=rd.GetString(0);var version=Convert.ToHexString(rd.GetFieldValue<byte[]>(1));var confirmed=rd.GetBoolean(2);var complete=rd.GetBoolean(3);
                var terminals=new List<FreshSetupTerminal>();
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))terminals.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.IsDBNull(3)?null:rd.GetString(3),rd.GetByte(4),rd.GetBoolean(5)));
                result=new(code,version,confirmed,complete,configuredCode,terminals);
            }else await cmd.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);return result;
        }
        catch(SqlException ex) when(ex.Number==52902){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==52903){throw new FreshProductConflictException();}
        catch(SqlException ex) when(ex.Number==52901){throw new ArgumentException("Invalid shop setup, calendar or POS configuration.");}
    }
}
