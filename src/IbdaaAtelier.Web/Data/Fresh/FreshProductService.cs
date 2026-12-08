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
        await using var cmd=new SqlCommand("""
            SELECT UserName,Role,PermissionMask,GrantablePermissionMask,AuthVersion,IsActive,LockedUntilUtc
            FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@id;
            """,conn,tx);
        cmd.Parameters.Add("@id",SqlDbType.Int).Value=actor.UserId;
        await using var rd=await cmd.ExecuteReaderAsync(ct);
        if(!await rd.ReadAsync(ct)||!rd.GetBoolean(5)||(!rd.IsDBNull(6)&&rd.GetDateTime(6)>DateTime.UtcNow)||
            new FreshAuthIdentity(actor.UserId,rd.GetString(0),(FreshRole)rd.GetByte(1),(FreshPermission)rd.GetInt64(2),
                (FreshPermission)rd.GetInt64(3),rd.GetInt32(4))!=actor)throw new UnauthorizedAccessException();
    }
    private static void Id(SqlCommand cmd,string name,int? id)=>cmd.Parameters.Add(name,SqlDbType.Int).Value=(object?)id??DBNull.Value;
}
