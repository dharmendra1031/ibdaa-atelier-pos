using System.Data;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed class FreshProductConflictException:Exception { }
public sealed partial class FreshProductService
{
    private readonly string cs;
    public FreshProductService(string connectionString)
    {
        FreshSqlConnection.Validate(connectionString);
        cs=connectionString;
    }
    public static bool CanManage(FreshAuthIdentity a)=>
        (a.Role is FreshRole.Owner or FreshRole.Admin) && FreshAuthorization.Can(a,FreshPermission.ManageCatalog);
    private static async Task Check(SqlConnection conn,SqlTransaction tx,FreshAuthIdentity actor,CancellationToken ct)
    {
        if(!CanManage(actor))throw new UnauthorizedAccessException();
        await FreshAuthorization.RequireCurrentIdentityAsync(conn,tx,actor,ct);
    }
    private static void Id(SqlCommand cmd,string name,int? id)=>cmd.Parameters.Add(name,SqlDbType.Int).Value=(object?)id??DBNull.Value;
}
