using System.Data;
using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Alteration;

public sealed record AlterationSettingsModel(bool? Automatic,int? KuwaitDays,int? GccDays,string Version);
public sealed class AlterationSettingsConflictException : Exception { }

public sealed class AlterationSettingsService
{
    private readonly string cs;
    public AlterationSettingsService(string connectionString){FreshSqlConnection.Validate(connectionString);cs=connectionString;}
    public static bool CanManage(FreshAuthIdentity actor)=>(actor.Role is FreshRole.Owner or FreshRole.Admin)&&FreshAuthorization.Can(actor,FreshPermission.ManageSettings);
    private static void Guard(FreshAuthIdentity actor){if(!CanManage(actor))throw new UnauthorizedAccessException();}
    private static void Actor(SqlCommand cmd,FreshAuthIdentity actor)
    {
        cmd.Parameters.Add("@actor",SqlDbType.Int).Value=actor.UserId;
        cmd.Parameters.Add("@version",SqlDbType.Int).Value=actor.AuthVersion;
    }
    public async Task<AlterationSettingsModel> ReadAsync(FreshAuthIdentity actor,CancellationToken ct)
    {
        Guard(actor);
        await using var db=new SqlConnection(cs);await db.OpenAsync(ct);
        await using var cmd=new SqlCommand("dbo.AlterationSettingsRead",db){CommandType=CommandType.StoredProcedure};
        Actor(cmd,actor);
        try
        {
            await using var rd=await cmd.ExecuteReaderAsync(ct);
            if(!await rd.ReadAsync(ct))throw new AlterationSettingsConflictException();
            return new(rd.IsDBNull(0)?null:rd.GetBoolean(0),rd.IsDBNull(1)?null:rd.GetInt16(1),rd.IsDBNull(2)?null:rd.GetInt16(2),Convert.ToHexString(rd.GetFieldValue<byte[]>(3)));
        }
        catch(SqlException e) when(e.Number==54631){throw new UnauthorizedAccessException();}
    }
    public async Task SaveAsync(FreshAuthIdentity actor,string? expected,bool? automatic,int? kuwait,int? gcc,CancellationToken ct)
    {
        Guard(actor);
        if(expected is null||expected.Length!=16||!expected.All(Uri.IsHexDigit)||automatic is null||kuwait is null or <1 or >180||gcc is null or <1 or >180)
            throw new ArgumentException("Invalid alteration settings.");
        await using var db=new SqlConnection(cs);await db.OpenAsync(ct);
        await using var cmd=new SqlCommand("dbo.AlterationSettingsSave",db){CommandType=CommandType.StoredProcedure};
        Actor(cmd,actor);
        cmd.Parameters.Add("@expected",SqlDbType.Binary,8).Value=Convert.FromHexString(expected);
        cmd.Parameters.Add("@automatic",SqlDbType.Bit).Value=automatic.Value;
        cmd.Parameters.Add("@kuwait",SqlDbType.SmallInt).Value=(short)kuwait.Value;
        cmd.Parameters.Add("@gcc",SqlDbType.SmallInt).Value=(short)gcc.Value;
        try{await cmd.ExecuteNonQueryAsync(ct);}
        catch(SqlException e) when(e.Number==54631){throw new UnauthorizedAccessException();}
        catch(SqlException e) when(e.Number==54632){throw new ArgumentException("Invalid alteration settings.");}
        catch(SqlException e) when(e.Number is 54633 or 1205){throw new AlterationSettingsConflictException();}
    }
}
