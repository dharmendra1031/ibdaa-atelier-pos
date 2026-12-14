using System.Data;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed record FreshTailorRow(int Id,string Code,string Name,string? NameAr,bool Active);
public sealed record FreshTailorCalendar(int Id,short? Daily,byte Off,string Leave,string Version,bool Active);
public sealed record FreshTailorCategory(int Id,string Name,string NameAr,bool CategoryActive,short? Minutes,bool Configured,bool Active);
public sealed record FreshCategoryCapacity(int Id,string Name,string NameAr,int Skilled,int Capacity,int Booked,int Available,int CategoryBooked,int? EstimatedPieces);
public sealed record FreshTailorDay(int Id,string Code,string Name,string? NameAr,int Capacity,int Booked,int Available,string Status,int Skills,int PastPlannedJobs=0,int ReworkJobs=0);
public sealed record FreshCapacityDay(DateOnly Date,bool Open,int Capacity,int Booked,int Available,IReadOnlyList<FreshCategoryCapacity> Categories)
{
    public IReadOnlyList<FreshTailorDay> Tailors {get;init;}=[];
}
public sealed class FreshTailorSkillEdit
{
    public int CategoryId {get;set;}
    public short? Minutes {get;set;}
    public bool Active {get;set;}
}
public sealed record FreshTailorPage(IReadOnlyList<FreshTailorRow> Tailors,FreshTailorCalendar? Selected,IReadOnlyList<FreshTailorCategory> Categories,FreshCapacityDay Capacity);

public sealed partial class FreshProductService
{
    public static bool CanManageTailors(FreshAuthIdentity actor)=>
        actor.Role is FreshRole.Owner or FreshRole.Admin && FreshAuthorization.Can(actor,FreshPermission.ManageTailorCalendar);

    public async Task<FreshTailorPage?> TailorMasterAsync(FreshAuthIdentity actor,byte operation,int? tailor,string? expected,short? daily,byte? off,string? leave,int? category,short? minutes,bool? active,CancellationToken ct,DateOnly? capacityDate=null,IReadOnlyList<FreshTailorSkillEdit>? skills=null,int[]? alterationSkills=null,string? alterationExpected=null)
    {
        if(!CanManageTailors(actor))throw new UnauthorizedAccessException();
        if(operation>3||tailor is <=0||operation!=0&&(!tailor.HasValue||expected is null||expected.Length!=16||!expected.All(Uri.IsHexDigit)))
            throw new ArgumentException("Invalid tailor request.");
        string? json=null;
        if(operation is 1 or 3)
        {
            if(daily is null or <1 or >1440||off is null or >126||leave is null||leave.Length>4000)
                throw new ArgumentException("Invalid working calendar.");
            var dates=leave.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
            if(dates.Length>180||dates.Distinct().Count()!=dates.Length||dates.Any(x=>!DateOnly.TryParseExact(x,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _)))
                throw new ArgumentException("Enter unique leave dates as YYYY-MM-DD.");
            json=JsonSerializer.Serialize(dates.OrderBy(x=>x,StringComparer.Ordinal));
        }
        if(operation==2&&(category is null or <=0||minutes is <1 or >1440||active is null))
            throw new ArgumentException("Invalid skill.");
        if(operation==3&&(skills is null||skills.Count>200||skills.Any(s=>s.CategoryId<=0||s.Minutes is <1 or >1440)||skills.Select(s=>s.CategoryId).Distinct().Count()!=skills.Count))
            throw new ArgumentException("Invalid category skills.");
        if(alterationSkills is not null)
        {
            if(!IbdaaAtelier.Web.Data.Alteration.AlterationCapacityService.CanManage(actor))throw new UnauthorizedAccessException();
            if(operation!=3||alterationSkills.Length>500||alterationSkills.Any(x=>x<=0)||alterationSkills.Distinct().Count()!=alterationSkills.Length||
                (!string.IsNullOrEmpty(alterationExpected)&&(alterationExpected.Length!=16||!alterationExpected.All(Uri.IsHexDigit))))
                throw new ArgumentException("Invalid alteration skills.");
        }
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshTailorMaster",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);Id(cmd,"@tailor",tailor);Id(cmd,"@category",category);
            cmd.Parameters.Add("@operation",SqlDbType.TinyInt).Value=operation;
            cmd.Parameters.Add("@expected",SqlDbType.VarBinary,8).Value=operation==0?DBNull.Value:(object)Convert.FromHexString(expected!);
            cmd.Parameters.Add("@daily",SqlDbType.SmallInt).Value=(object?)daily??DBNull.Value;
            cmd.Parameters.Add("@off",SqlDbType.TinyInt).Value=(object?)off??DBNull.Value;
            cmd.Parameters.Add("@leave",SqlDbType.NVarChar,4000).Value=(object?)json??DBNull.Value;
            cmd.Parameters.Add("@minutes",SqlDbType.SmallInt).Value=(object?)minutes??DBNull.Value;
            cmd.Parameters.Add("@active",SqlDbType.Bit).Value=(object?)active??DBNull.Value;
            cmd.Parameters.Add("@capacityDate",SqlDbType.Date).Value=capacityDate.HasValue?(object)capacityDate.Value.ToDateTime(TimeOnly.MinValue):DBNull.Value;
            if(operation==3)cmd.Parameters.Add("@skills",SqlDbType.NVarChar,-1).Value=JsonSerializer.Serialize(skills);
            FreshTailorPage? result=null;
            if(operation==0)
            {
                var rows=new List<FreshTailorRow>();var categories=new List<FreshTailorCategory>();FreshTailorCalendar? selected=null;
                await using var rd=await cmd.ExecuteReaderAsync(ct);
                while(await rd.ReadAsync(ct))rows.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.IsDBNull(3)?null:rd.GetString(3),rd.GetBoolean(4)));
                await rd.NextResultAsync(ct);
                if(await rd.ReadAsync(ct))
                {
                    string raw=rd.IsDBNull(3)?"[]":rd.GetString(3);
                    string[] dates;
                    try{dates=JsonSerializer.Deserialize<string[]>(raw)??throw new JsonException();}
                    catch(JsonException){throw new ArgumentException("Existing leave format requires review.");}
                    if(dates.Any(x=>!DateOnly.TryParseExact(x,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _)))
                        throw new ArgumentException("Existing leave dates require review.");
                    selected=new(rd.GetInt32(0),rd.IsDBNull(1)?null:rd.GetInt16(1),rd.GetByte(2),string.Join("\n",dates),Convert.ToHexString(rd.GetFieldValue<byte[]>(4)),rd.GetBoolean(5));
                }
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))categories.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.GetBoolean(3),rd.IsDBNull(4)?null:rd.GetInt16(4),rd.GetBoolean(5),rd.GetBoolean(6)));
                await rd.NextResultAsync(ct);
                if(!await rd.ReadAsync(ct))throw new InvalidOperationException("Capacity summary missing.");
                var capacityRows=new List<FreshCategoryCapacity>();
                var day=new FreshCapacityDay(DateOnly.FromDateTime(rd.GetDateTime(0)),rd.GetBoolean(1),rd.GetInt32(2),rd.GetInt32(3),rd.GetInt32(4),capacityRows);
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))capacityRows.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.GetInt32(3),rd.GetInt32(4),rd.GetInt32(5),rd.GetInt32(6),rd.GetInt32(7),rd.IsDBNull(8)?null:rd.GetInt32(8)));
                var tailorDays=new List<FreshTailorDay>();
                if(await rd.NextResultAsync(ct))
                    while(await rd.ReadAsync(ct))tailorDays.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.IsDBNull(3)?null:rd.GetString(3),rd.GetInt32(4),rd.GetInt32(5),rd.GetInt32(6),rd.GetString(7),rd.GetInt32(8),rd.FieldCount>9?rd.GetInt32(9):0,rd.FieldCount>10?rd.GetInt32(10):0));
                result=new(rows,selected,categories,day with {Tailors=tailorDays});
            }
            else await cmd.ExecuteNonQueryAsync(ct);
            if(alterationSkills is not null)
            {
                // Reuse the existing skill procedure in the same transaction as the calendar and category skills.
                await using var alteration=new SqlCommand("dbo.AlterationCapacitySave",conn,tx){CommandType=CommandType.StoredProcedure};
                Id(alteration,"@actor",actor.UserId);Id(alteration,"@version",actor.AuthVersion);Id(alteration,"@tailor",tailor);
                alteration.Parameters.Add("@expected",SqlDbType.Binary,8).Value=string.IsNullOrEmpty(alterationExpected)?DBNull.Value:(object)Convert.FromHexString(alterationExpected);
                alteration.Parameters.Add("@skills",SqlDbType.NVarChar,-1).Value=JsonSerializer.Serialize(alterationSkills);
                await alteration.ExecuteNonQueryAsync(ct);
            }
            await tx.CommitAsync(ct);return result;
        }
        catch(SqlException ex) when(ex.Number is 53012 or 54621){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number is 53013 or 54623 or 1205){throw new FreshProductConflictException();}
        catch(SqlException ex) when(ex.Number is 53011 or 54622){throw new ArgumentException("Invalid tailor configuration.");}
    }
}
