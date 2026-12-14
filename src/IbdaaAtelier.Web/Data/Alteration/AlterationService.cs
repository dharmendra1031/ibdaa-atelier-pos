using System.Data;
using System.Globalization;
using System.Text.Json;
using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Alteration;

public sealed class AlterationConflictException : Exception { }
public sealed class AlterationDuplicateException : Exception { }

public sealed class AlterationService
{
    private readonly string cs;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public AlterationService(string connectionString)
    {
        FreshSqlConnection.Validate(connectionString);
        cs=connectionString;
    }
    public static bool CanManage(FreshAuthIdentity actor) =>
        actor.Role is FreshRole.Owner or FreshRole.Admin && FreshAuthorization.Can(actor,FreshPermission.ManageCatalog);
    private static void Guard(FreshAuthIdentity actor)
    {
        if(!CanManage(actor)) throw new UnauthorizedAccessException();
    }
    private static void Param(SqlCommand cmd,string name,SqlDbType type,object? value,int size=0)
    {
        var p=size==0?cmd.Parameters.Add(name,type):cmd.Parameters.Add(name,type,size);
        p.Value=value??DBNull.Value;
    }
    private static void Actor(SqlCommand cmd,FreshAuthIdentity actor)
    {
        Param(cmd,"@actor",SqlDbType.Int,actor.UserId);
        Param(cmd,"@version",SqlDbType.Int,actor.AuthVersion);
    }
    public async Task<IReadOnlyList<AlterationModel>> ReadAsync(FreshAuthIdentity actor,int? id,string? search,CancellationToken ct)
    {
        Guard(actor);
        search=string.IsNullOrWhiteSpace(search)?null:search.Trim();
        if(id is <=0||search?.Length>100)throw new ArgumentException("Invalid alteration search.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var cmd=new SqlCommand("dbo.AlterationMasterRead",conn){CommandType=CommandType.StoredProcedure};
        Actor(cmd,actor);Param(cmd,"@id",SqlDbType.Int,id);Param(cmd,"@search",SqlDbType.NVarChar,search,100);
        try
        {
            var rows=new List<AlterationModel>();
            await using var rd=await cmd.ExecuteReaderAsync(ct);
            while(await rd.ReadAsync(ct)) rows.Add(new AlterationModel
            {
                Id=rd.GetInt32(0),Name=rd.GetString(1),NameAr=rd.GetString(2),PriceType=rd.GetByte(3),
                Price=rd.GetDecimal(4).ToString("0.000",CultureInfo.InvariantCulture),
                WorkMinutes=rd.IsDBNull(5)?null:rd.GetInt32(5),Description=rd.IsDBNull(6)?null:rd.GetString(6),
                Measurements=JsonSerializer.Deserialize<List<AlterationMeasurement>>(rd.GetString(7),Json)??[],
                IsActive=rd.GetBoolean(8),Version=Convert.ToHexString(rd.GetFieldValue<byte[]>(9)),ImageName=rd.IsDBNull(10)?null:rd.GetString(10)
            });
            return rows;
        }
        catch(SqlException e) when(e.Number==54601){throw new UnauthorizedAccessException();}
    }
    public async Task<string?> ImageNameAsync(FreshAuthIdentity actor,int id,CancellationToken ct)
    {
        Guard(actor);
        if(id<=0)throw new ArgumentException("Invalid service id.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var cmd=new SqlCommand("dbo.AlterationMasterRead",conn){CommandType=CommandType.StoredProcedure};
        Actor(cmd,actor);Param(cmd,"@id",SqlDbType.Int,id);Param(cmd,"@imageOnly",SqlDbType.Bit,true);
        try{return (await cmd.ExecuteScalarAsync(ct)) as string;}
        catch(SqlException e) when(e.Number==54601){throw new UnauthorizedAccessException();}
    }

    public async Task<int> SaveAsync(FreshAuthIdentity actor,AlterationModel form,CancellationToken ct,bool imageChanged=false,string? imageName=null)
    {
        Guard(actor);
        if((!imageChanged&&imageName is not null)||(imageName is not null&&!IbdaaAtelier.Web.Services.ProductImageFiles.ValidStoredName(imageName,"alteration")))
            throw new ArgumentException("Invalid service image.");
        form.Name=(form.Name??"").Trim();form.NameAr=(form.NameAr??"").Trim();
        form.Description=string.IsNullOrWhiteSpace(form.Description)?null:form.Description.Trim();
        if(form.Id is <=0||(form.Id.HasValue?(form.Version is null||form.Version.Length!=16||!form.Version.All(Uri.IsHexDigit)):!string.IsNullOrEmpty(form.Version))
            ||form.Name.Length is <1 or >150||form.NameAr.Length is <1 or >150||form.Description?.Length>500
            ||form.PriceType is <1 or >2||!decimal.TryParse(form.Price,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var price)
            ||price<=0||price>999999999999999.999m||decimal.Round(price,3)!=price
            ||form.WorkMinutes is <=0||(form.IsActive&&!form.WorkMinutes.HasValue)||form.Measurements is null||form.Measurements.Count>20)
            throw new ArgumentException("Invalid alteration service.");
        var en=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ar=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var m in form.Measurements)
        {
            if(m is null)throw new ArgumentException("Invalid alteration measurement.");
            m.Name=(m.Name??"").Trim();m.NameAr=(m.NameAr??"").Trim();
            if(m.Name.Length is <1 or >100||m.NameAr.Length is <1 or >100||m.Unit is not ("cm" or "inch")||!en.Add(m.Name)||!ar.Add(m.NameAr))
                throw new ArgumentException("Invalid or duplicate alteration measurement.");
        }
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var cmd=new SqlCommand("dbo.AlterationMasterSave",conn){CommandType=CommandType.StoredProcedure};
        Actor(cmd,actor);Param(cmd,"@id",SqlDbType.Int,form.Id);Param(cmd,"@expected",SqlDbType.Binary,form.Id.HasValue?Convert.FromHexString(form.Version!):null,8);
        Param(cmd,"@name",SqlDbType.NVarChar,form.Name,150);Param(cmd,"@nameAr",SqlDbType.NVarChar,form.NameAr,150);
        Param(cmd,"@priceType",SqlDbType.TinyInt,form.PriceType);
        var money=cmd.Parameters.Add("@price",SqlDbType.Decimal);money.Precision=18;money.Scale=3;money.Value=price;
        Param(cmd,"@minutes",SqlDbType.Int,form.WorkMinutes);Param(cmd,"@description",SqlDbType.NVarChar,form.Description,500);
        Param(cmd,"@measurements",SqlDbType.NVarChar,JsonSerializer.Serialize(form.Measurements,Json),-1);
        Param(cmd,"@active",SqlDbType.Bit,form.IsActive);
        Param(cmd,"@imageChanged",SqlDbType.Bit,imageChanged);Param(cmd,"@imageName",SqlDbType.NVarChar,imageName,80);
        try{return (int)(await cmd.ExecuteScalarAsync(ct))!;}
        catch(SqlException e) when(e.Number==54601){throw new UnauthorizedAccessException();}
        catch(SqlException e) when(e.Number==54602){throw new ArgumentException("Invalid alteration service.");}
        catch(SqlException e) when(e.Number==54603){throw new AlterationConflictException();}
        catch(SqlException e) when(e.Number is 2601 or 2627){throw new AlterationDuplicateException();}
    }
}
