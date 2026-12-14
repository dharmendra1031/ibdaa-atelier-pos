using System.Data;
using System.Globalization;
using System.Text.Json;
using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Alteration;

public sealed record AlterationCapacityStaff(int Id,string Code,string Name,string NameAr,int? DailyMinutes,int WeeklyOffMask,string Leave,int[] ServiceIds,string? Version);
public sealed record AlterationCapacitySkill(int Id,string Name,string NameAr,bool Active);
public sealed record AlterationCapacityPage(IReadOnlyList<AlterationCapacityStaff> Staff,IReadOnlyList<AlterationCapacitySkill> Skills,int? SelectedId);
public sealed class AlterationCapacityConflictException : Exception { }

public sealed class AlterationCapacityService
{
    private readonly string cs;
    public AlterationCapacityService(string connectionString){FreshSqlConnection.Validate(connectionString);cs=connectionString;}
    public static bool CanManage(FreshAuthIdentity actor)=>(actor.Role is FreshRole.Owner or FreshRole.Admin)&&FreshAuthorization.Can(actor,FreshPermission.ManageTailorCalendar);
    private static void Guard(FreshAuthIdentity actor){if(!CanManage(actor))throw new UnauthorizedAccessException();}
    private static void Param(SqlCommand cmd,string name,SqlDbType type,object? value,int size=0)
    {
        var p=size==0?cmd.Parameters.Add(name,type):cmd.Parameters.Add(name,type,size);
        p.Value=value??DBNull.Value;
    }
    private static void Actor(SqlCommand cmd,FreshAuthIdentity actor)
    {
        Param(cmd,"@actor",SqlDbType.Int,actor.UserId);Param(cmd,"@version",SqlDbType.Int,actor.AuthVersion);
    }
    public async Task<AlterationCapacityPage> ReadAsync(FreshAuthIdentity actor,int? id,CancellationToken ct)
    {
        Guard(actor);
        await using var db=new SqlConnection(cs);await db.OpenAsync(ct);
        await using var cmd=new SqlCommand("dbo.AlterationCapacityRead",db){CommandType=CommandType.StoredProcedure};
        Actor(cmd,actor);
        try
        {
            var staff=new List<AlterationCapacityStaff>();
            var skills=new List<AlterationCapacitySkill>();
            await using var rd=await cmd.ExecuteReaderAsync(ct);
            while(await rd.ReadAsync(ct))staff.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.GetString(3),
                rd.IsDBNull(4)?null:rd.GetInt16(4),rd.IsDBNull(5)?0:rd.GetByte(5),
                rd.IsDBNull(6)?"":string.Join("\n",JsonSerializer.Deserialize<string[]>(rd.GetString(6))??[]),
                rd.IsDBNull(7)?[]:JsonSerializer.Deserialize<int[]>(rd.GetString(7))??[],
                rd.IsDBNull(8)?null:Convert.ToHexString(rd.GetFieldValue<byte[]>(8))));
            await rd.NextResultAsync(ct);
            while(await rd.ReadAsync(ct))skills.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.GetBoolean(3)));
            return new(staff,skills,id);
        }
        catch(SqlException e) when(e.Number==54621){throw new UnauthorizedAccessException();}
    }
    public async Task SaveAsync(FreshAuthIdentity actor,int id,string? expected,int daily,int[] off,string? leave,int[] skills,CancellationToken ct)
    {
        Guard(actor);
        if(id<=0||daily is <1 or >1440||off.Length>6||off.Any(d=>d<0||d>6)||off.Distinct().Count()!=off.Length
            ||skills.Length>500||skills.Any(x=>x<=0)||skills.Distinct().Count()!=skills.Length
            ||(!string.IsNullOrEmpty(expected)&&(expected.Length!=16||!expected.All(Uri.IsHexDigit)))||leave?.Length>4000)
            throw new ArgumentException("Invalid capacity.");
        var dates=(leave??"").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        if(dates.Length>180||dates.Distinct().Count()!=dates.Length||dates.Any(d=>!DateOnly.TryParseExact(d,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _)))
            throw new ArgumentException("Invalid leave dates.");
        await using var db=new SqlConnection(cs);await db.OpenAsync(ct);
        await using var cmd=new SqlCommand("dbo.AlterationCapacitySave",db){CommandType=CommandType.StoredProcedure};
        Actor(cmd,actor);Param(cmd,"@tailor",SqlDbType.Int,id);Param(cmd,"@expected",SqlDbType.Binary,string.IsNullOrEmpty(expected)?null:Convert.FromHexString(expected),8);
        Param(cmd,"@daily",SqlDbType.SmallInt,(short)daily);Param(cmd,"@off",SqlDbType.TinyInt,(byte)off.Sum(x=>1<<x));
        Param(cmd,"@leave",SqlDbType.NVarChar,JsonSerializer.Serialize(dates),-1);
        Param(cmd,"@skills",SqlDbType.NVarChar,JsonSerializer.Serialize(skills),-1);
        try{await cmd.ExecuteNonQueryAsync(ct);}
        catch(SqlException e) when(e.Number==54621){throw new UnauthorizedAccessException();}
        catch(SqlException e) when(e.Number==54622){throw new ArgumentException("Invalid capacity.");}
        catch(SqlException e) when(e.Number is 54623 or 1205){throw new AlterationCapacityConflictException();}
    }
}
