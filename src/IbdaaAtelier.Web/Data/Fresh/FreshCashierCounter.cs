using System.Data;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed partial class FreshProductService
{
    // Internal FK compatibility only. One stable counter per authenticated cashier,
    // provisioned inside the operation's existing serializable transaction.
    private static async Task<string> ResolveCashierCounterAsync(SqlConnection conn,SqlTransaction tx,FreshAuthIdentity actor,CancellationToken ct)
    {
        var code="USER-"+actor.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await using var cmd=new SqlCommand("""
            IF NOT EXISTS(SELECT 1 FROM dbo.PosTerminals WITH(UPDLOCK,HOLDLOCK) WHERE TerminalCode=@code)
                INSERT dbo.PosTerminals(TerminalCode,TerminalName,PaperType,IsActive)
                VALUES(@code,@name,1,1);
            """,conn,tx);
        cmd.Parameters.Add("@code",SqlDbType.VarChar,20).Value=code;
        cmd.Parameters.Add("@name",SqlDbType.NVarChar,100).Value="Cashier "+actor.UserId;
        await cmd.ExecuteNonQueryAsync(ct);
        return code;
    }
}
