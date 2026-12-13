using System.ComponentModel.DataAnnotations;
using System.Data;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed class FreshUnitForm
{
    public int? Id { get; set; }
    public string? Version { get; set; }
    [Required,StringLength(12)] public string Code { get; set; } = "";
    [Required,StringLength(80)] public string Name { get; set; } = "";
    [StringLength(80)] public string? NameAr { get; set; }
    [Range(0,3)] public byte DecimalPlaces { get; set; }
    public bool IsActive { get; set; } = true;
}
public sealed record FreshUnitPage(string? Search,bool? Active,IReadOnlyList<FreshUnitForm> Rows);
public sealed class FreshUnitConflictException : Exception { }
public sealed class FreshUnitDuplicateException : Exception { }
public sealed class FreshUnitIdentityException : Exception { }
public sealed class FreshUnitInUseException : Exception { }

public sealed class FreshUnitService
{
    private readonly string cs;
    public FreshUnitService(string connectionString)
    {
        FreshSqlConnection.Validate(connectionString);
        cs=connectionString;
    }
    public static bool CanManage(FreshAuthIdentity actor)=>FreshProductService.CanManage(actor);
    public static bool IsValidQuantity(decimal quantity,byte places)
        =>places<=3&&quantity>0&&decimal.Round(quantity,places)==quantity;
    private static void Guard(FreshAuthIdentity actor)
    {
        if(!CanManage(actor))throw new UnauthorizedAccessException();
    }
    private static void Param(SqlCommand cmd,string name,SqlDbType type,object? value,int size=0)
    {
        var p=size>0?cmd.Parameters.Add(name,type,size):cmd.Parameters.Add(name,type);
        p.Value=value??DBNull.Value;
    }
    private static void Actor(SqlCommand cmd,FreshAuthIdentity actor)
    {
        Param(cmd,"@actor",SqlDbType.Int,actor.UserId);
        Param(cmd,"@version",SqlDbType.Int,actor.AuthVersion);
    }
    public async Task<FreshUnitPage> SearchAsync(FreshAuthIdentity actor,string? search,bool? active,CancellationToken ct)
    {
        search=string.IsNullOrWhiteSpace(search)?null:search.Trim();
        if(search?.Length>100)throw new ArgumentException("Invalid unit search.");
        return new(search,active,await ReadAsync(actor,null,search,active,ct));
    }
    public async Task<FreshUnitForm?> GetAsync(FreshAuthIdentity actor,int id,CancellationToken ct)
    {
        if(id<=0)throw new ArgumentException("Invalid unit.");
        return (await ReadAsync(actor,id,null,null,ct)).SingleOrDefault();
    }
    private async Task<List<FreshUnitForm>> ReadAsync(FreshAuthIdentity actor,int? id,string? search,bool? active,CancellationToken ct)
    {
        Guard(actor);
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await using var cmd=new SqlCommand("dbo.FreshUnits",conn,tx){CommandType=CommandType.StoredProcedure};
        Actor(cmd,actor);Param(cmd,"@id",SqlDbType.Int,id);Param(cmd,"@search",SqlDbType.NVarChar,search,100);Param(cmd,"@active",SqlDbType.Bit,active);
        try
        {
            var rows=new List<FreshUnitForm>();
            await using(var r=await cmd.ExecuteReaderAsync(ct))
            {
                while(await r.ReadAsync(ct))
                    rows.Add(new(){Id=r.GetInt32(0),Code=r.GetString(1),Name=r.GetString(2),NameAr=r.IsDBNull(3)?null:r.GetString(3),
                        DecimalPlaces=r.GetByte(4),IsActive=r.GetBoolean(5),Version=Convert.ToHexString(r.GetFieldValue<byte[]>(6))});
            }
            await tx.CommitAsync(ct);return rows;
        }
        catch(SqlException e) when(e.Number==53941){throw new UnauthorizedAccessException();}
        catch(SqlException e) when(e.Number==53942){throw new ArgumentException("Invalid unit filter.");}
    }
    public async Task<int> SaveAsync(FreshAuthIdentity actor,FreshUnitForm form,CancellationToken ct)
    {
        Guard(actor);
        form.Code=(form.Code??"").Trim().ToUpperInvariant();
        form.Name=(form.Name??"").Trim();form.NameAr=string.IsNullOrWhiteSpace(form.NameAr)?null:form.NameAr.Trim();
        Validator.ValidateObject(form,new ValidationContext(form),true);
        if(!System.Text.RegularExpressions.Regex.IsMatch(form.Code,@"\A[A-Z0-9]{1,12}\z")||form.Id is <=0||
           (form.Id.HasValue?(form.Version is null||form.Version.Length!=16||!form.Version.All(Uri.IsHexDigit)):!string.IsNullOrEmpty(form.Version)))
            throw new ArgumentException("Invalid unit details.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await using var cmd=new SqlCommand("dbo.FreshSaveUnit",conn,tx){CommandType=CommandType.StoredProcedure};
        Actor(cmd,actor);Param(cmd,"@id",SqlDbType.Int,form.Id);
        Param(cmd,"@expected",SqlDbType.Binary,form.Id.HasValue?Convert.FromHexString(form.Version!):null,8);
        Param(cmd,"@code",SqlDbType.VarChar,form.Code,12);Param(cmd,"@name",SqlDbType.NVarChar,form.Name,80);
        Param(cmd,"@nameAr",SqlDbType.NVarChar,form.NameAr,80);Param(cmd,"@places",SqlDbType.TinyInt,form.DecimalPlaces);Param(cmd,"@active",SqlDbType.Bit,form.IsActive);
        try
        {
            var id=(int)(await cmd.ExecuteScalarAsync(ct))!;
            await tx.CommitAsync(ct);return id;
        }
        catch(SqlException e) when(e.Number==53941){throw new UnauthorizedAccessException();}
        catch(SqlException e) when(e.Number==53942){throw new ArgumentException("Invalid unit details.");}
        catch(SqlException e) when(e.Number==53943){throw new FreshUnitConflictException();}
        catch(SqlException e) when(e.Number is 53944 or 2601 or 2627){throw new FreshUnitDuplicateException();}
        catch(SqlException e) when(e.Number==53945){throw new FreshUnitIdentityException();}
        catch(SqlException e) when(e.Number==53946){throw new FreshUnitInUseException();}
    }
}
