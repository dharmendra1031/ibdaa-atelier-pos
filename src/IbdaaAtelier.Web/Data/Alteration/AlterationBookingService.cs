using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Alteration;

public sealed class AlterationBookingConflictException : Exception { }
public sealed class AlterationBookingPriceException : Exception { }

public sealed class AlterationBookingService
{
    private readonly string cs;
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    public AlterationBookingService(string connectionString)
    {
        FreshSqlConnection.Validate(connectionString);
        cs=connectionString;
    }
    public static bool CanBook(FreshAuthIdentity actor) =>
        (actor.Role is FreshRole.Owner or FreshRole.Admin or FreshRole.Cashier)
        && FreshAuthorization.Can(actor,FreshPermission.CreateOrder)
        && FreshAuthorization.Can(actor,FreshPermission.ViewPricesPayments)
        && FreshAuthorization.Can(actor,FreshPermission.ViewCustomerContact);
    public static bool CanApprovePrice(FreshAuthIdentity actor) =>
        CanBook(actor)&&(actor.Role is FreshRole.Owner or FreshRole.Admin)&&FreshAuthorization.Can(actor,FreshPermission.ManageCatalog);
    private static void Guard(FreshAuthIdentity actor){if(!CanBook(actor))throw new UnauthorizedAccessException();}
    private static void Param(SqlCommand cmd,string name,SqlDbType type,object value,int size=0)
    {
        var p=size==0?cmd.Parameters.Add(name,type):cmd.Parameters.Add(name,type,size);
        p.Value=value;
    }
    private static void Actor(SqlCommand cmd,FreshAuthIdentity actor)
    {
        Param(cmd,"@actor",SqlDbType.Int,actor.UserId);
        Param(cmd,"@version",SqlDbType.Int,actor.AuthVersion);
    }
    public async Task<IReadOnlyList<AlterationBookingOption>> CatalogueAsync(FreshAuthIdentity actor,CancellationToken ct)
        =>(await PosCatalogueAsync(actor,ct)).Services;
    public async Task<(IReadOnlyList<AlterationBookingOption> Services,bool? Automatic)> PosCatalogueAsync(FreshAuthIdentity actor,CancellationToken ct,int? id=null)
    {
        Guard(actor);
        await using var db=new SqlConnection(cs);await db.OpenAsync(ct);
        await using var cmd=new SqlCommand("dbo.AlterationBookingCatalogue",db){CommandType=CommandType.StoredProcedure};
        Actor(cmd,actor);
        if(id.HasValue)Param(cmd,"@id",SqlDbType.Int,id.Value);
        try
        {
            var result=new List<AlterationBookingOption>();
            await using var rd=await cmd.ExecuteReaderAsync(ct);
            while(await rd.ReadAsync(ct))result.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.GetByte(3),rd.GetDecimal(4),rd.GetInt32(5),
                JsonSerializer.Deserialize<List<AlterationMeasurement>>(rd.GetString(6),Json)??[],Convert.ToHexString(rd.GetFieldValue<byte[]>(7))){ImageName=rd.IsDBNull(8)?null:rd.GetString(8)});
            bool? automatic=null;
            if(await rd.NextResultAsync(ct)&&await rd.ReadAsync(ct)&&!rd.IsDBNull(0))automatic=rd.GetBoolean(0);
            return (result,automatic);
        }
        catch(SqlException e) when(e.Number==54611){throw new UnauthorizedAccessException();}
    }
    public async Task<string?> ImageNameAsync(FreshAuthIdentity actor,int id,CancellationToken ct)
    {
        Guard(actor);
        if(id<=0)throw new ArgumentException("Invalid service id.");
        await using var db=new SqlConnection(cs);await db.OpenAsync(ct);
        await using var cmd=new SqlCommand("dbo.AlterationBookingCatalogue",db){CommandType=CommandType.StoredProcedure};
        Actor(cmd,actor);Param(cmd,"@id",SqlDbType.Int,id);Param(cmd,"@imageOnly",SqlDbType.Bit,true);
        try{return (await cmd.ExecuteScalarAsync(ct)) as string;}
        catch(SqlException e) when(e.Number==54611){throw new UnauthorizedAccessException();}
    }

    public async Task<long> SaveAsync(FreshAuthIdentity actor,Guid requestKey,string? customer,string? mobile,string? payload,CancellationToken ct)
    {
        Guard(actor);
        customer=(customer??"").Trim();mobile=(mobile??"").Trim();
        if(requestKey==Guid.Empty||customer.Length is <1 or >150||!Regex.IsMatch(mobile,@"\A\+[1-9][0-9]{7,14}\z")||string.IsNullOrWhiteSpace(payload)||payload.Length>100000)
            throw new ArgumentException("Invalid alteration booking.");
        var canonical=ValidateLines(payload);
        await using var db=new SqlConnection(cs);await db.OpenAsync(ct);
        await using var cmd=new SqlCommand("dbo.AlterationBookingSave",db){CommandType=CommandType.StoredProcedure};
        Actor(cmd,actor);Param(cmd,"@key",SqlDbType.UniqueIdentifier,requestKey);Param(cmd,"@customer",SqlDbType.NVarChar,customer,150);
        Param(cmd,"@mobile",SqlDbType.VarChar,mobile,16);Param(cmd,"@lines",SqlDbType.NVarChar,canonical,-1);
        try{return (long)(await cmd.ExecuteScalarAsync(ct))!;}
        catch(SqlException e) when(e.Number==54611){throw new UnauthorizedAccessException();}
        catch(SqlException e) when(e.Number==54612){throw new ArgumentException("Invalid alteration details.");}
        catch(SqlException e) when(e.Number is 54613 or 1205){throw new AlterationBookingConflictException();}
        catch(SqlException e) when(e.Number==54614){throw new AlterationBookingPriceException();}
    }
    internal static string ValidateLines(string payload)
    {
        List<AlterationDraftLine>? lines;
        try{lines=JsonSerializer.Deserialize<List<AlterationDraftLine>>(payload,Json);}
        catch(JsonException){throw new ArgumentException("Invalid alteration lines.");}
        if(lines is null||lines.Count is <1 or >20)throw new ArgumentException("Invalid alteration lines.");
        foreach(var line in lines)
        {
            if(line is null||line.ServiceId<=0||line.Version is null||line.Version.Length!=16||!line.Version.All(Uri.IsHexDigit)
                ||line.TailorId is <=0||line.Quantity is <1 or >20||line.Price<=0||line.Price>9999999.999m||decimal.Round(line.Price,3)!=line.Price
                ||line.Garment?.Length>150||line.Instructions?.Length>500||line.Measurements is null||line.Measurements.Count>20)
                throw new ArgumentException("Invalid alteration line.");
            var seen=new HashSet<int>();
            foreach(var v in line.Measurements)
                if(v is null||v.Index is <0 or >19||!seen.Add(v.Index)||(v.Current.HasValue!=v.Target.HasValue)
                    ||!ValidValue(v.Current)||!ValidValue(v.Target))throw new ArgumentException("Invalid alteration measurement.");
        }
        return JsonSerializer.Serialize(lines,Json);
    }
    private static bool ValidValue(decimal? v)=>v is null||(v>0&&v<=9999999.99m&&decimal.Round(v.Value,2)==v.Value);
    public async Task<AlterationDraft?> ReadAsync(FreshAuthIdentity actor,long id,CancellationToken ct,string? region=null)
    {
        Guard(actor);
        if(id<=0||(region is not null&&region is not ("KW" or "GCC")))throw new ArgumentException("Invalid draft or delivery region.");
        await using var db=new SqlConnection(cs);await db.OpenAsync(ct);
        await using var cmd=new SqlCommand("dbo.AlterationBookingRead",db){CommandType=CommandType.StoredProcedure};
        Actor(cmd,actor);Param(cmd,"@id",SqlDbType.BigInt,id);
        if(region is not null)Param(cmd,"@region",SqlDbType.VarChar,region,3);
        try
        {
            await using var rd=await cmd.ExecuteReaderAsync(ct);
            if(!await rd.ReadAsync(ct))return null;
            var result=new AlterationDraft(rd.GetInt64(0),rd.GetString(1),rd.GetString(2),rd.GetDecimal(3),rd.GetInt64(4),[]);
            await rd.NextResultAsync(ct);
            while(await rd.ReadAsync(ct))result.Lines.Add(new(rd.GetString(0),rd.GetString(1),rd.GetDecimal(2),rd.GetInt32(3),rd.GetInt32(4),
                rd.IsDBNull(5)?null:rd.GetString(5),rd.IsDBNull(6)?null:rd.GetString(6),
                JsonSerializer.Deserialize<List<AlterationBookedValue>>(rd.GetString(7),Json)??[]));
            if(region is not null&&await rd.NextResultAsync(ct)&&await rd.ReadAsync(ct))
                result=result with {DeliveryPolicy=new(rd.GetString(0),rd.IsDBNull(1)?null:rd.GetInt32(1),rd.IsDBNull(2)?null:DateOnly.FromDateTime(rd.GetDateTime(2)),rd.IsDBNull(3)?null:rd.GetBoolean(3),rd.FieldCount>4&&!rd.IsDBNull(4)?DateOnly.FromDateTime(rd.GetDateTime(4)):null,rd.FieldCount>5&&!rd.IsDBNull(5)?DateOnly.FromDateTime(rd.GetDateTime(5)):null,rd.FieldCount>6?rd.GetString(6):"not-configured")};
            return result;
        }
        catch(SqlException e) when(e.Number==54611){throw new UnauthorizedAccessException();}
    }
}
