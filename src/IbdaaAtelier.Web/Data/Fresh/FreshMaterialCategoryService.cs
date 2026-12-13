using System.ComponentModel.DataAnnotations;
using System.Data;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed class FreshMaterialCategoryForm
{
    public int? Id { get; set; }
    public string? Version { get; set; }
    [Required,StringLength(12)] public string Code { get; set; } = "";
    [Required,StringLength(80)] public string Name { get; set; } = "";
    [StringLength(80)] public string? NameAr { get; set; }
    public bool IsActive { get; set; } = true;
}
public sealed record FreshMaterialCategoryPage(string? Search,bool? Active,IReadOnlyList<FreshMaterialCategoryForm> Rows);
public sealed class FreshMaterialCategoryConflictException : Exception { }
public sealed class FreshMaterialCategoryDuplicateException : Exception { }
public sealed class FreshMaterialCategoryIdentityException : Exception { }
public sealed class FreshMaterialCategoryInUseException : Exception { }

public sealed class FreshMaterialCategoryService
{
    private readonly string cs;
    public FreshMaterialCategoryService(string connectionString)
    {
        FreshSqlConnection.Validate(connectionString);
        cs=connectionString;
    }
    public static bool CanManage(FreshAuthIdentity actor)=>FreshProductService.CanManage(actor);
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
    public async Task<FreshMaterialCategoryPage> SearchAsync(FreshAuthIdentity actor,string? search,bool? active,CancellationToken ct)
    {
        search=string.IsNullOrWhiteSpace(search)?null:search.Trim();
        if(search?.Length>100)throw new ArgumentException("Invalid material category search.");
        return new(search,active,await ReadAsync(actor,null,search,active,ct));
    }
    public async Task<FreshMaterialCategoryForm?> GetAsync(FreshAuthIdentity actor,int id,CancellationToken ct)
    {
        if(id<=0)throw new ArgumentException("Invalid material category.");
        return (await ReadAsync(actor,id,null,null,ct)).SingleOrDefault();
    }
    private async Task<List<FreshMaterialCategoryForm>> ReadAsync(FreshAuthIdentity actor,int? id,string? search,bool? active,CancellationToken ct)
    {
        Guard(actor);
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await using var cmd=new SqlCommand("dbo.FreshMaterialCategories",conn,tx){CommandType=CommandType.StoredProcedure};
        Actor(cmd,actor);Param(cmd,"@id",SqlDbType.Int,id);Param(cmd,"@search",SqlDbType.NVarChar,search,100);Param(cmd,"@active",SqlDbType.Bit,active);
        try
        {
            var rows=new List<FreshMaterialCategoryForm>();
            await using(var r=await cmd.ExecuteReaderAsync(ct))
            {
                while(await r.ReadAsync(ct))
                    rows.Add(new(){Id=r.GetInt32(0),Code=r.GetString(1),Name=r.GetString(2),NameAr=r.IsDBNull(3)?null:r.GetString(3),
                        IsActive=r.GetBoolean(4),Version=Convert.ToHexString(r.GetFieldValue<byte[]>(5))});
            }
            await tx.CommitAsync(ct);return rows;
        }
        catch(SqlException e) when(e.Number==53951){throw new UnauthorizedAccessException();}
        catch(SqlException e) when(e.Number==53952){throw new ArgumentException("Invalid material category filter.");}
    }
    public async Task<int> SaveAsync(FreshAuthIdentity actor,FreshMaterialCategoryForm form,CancellationToken ct)
    {
        Guard(actor);
        form.Code=(form.Code??"").Trim().ToUpperInvariant();
        form.Name=(form.Name??"").Trim();form.NameAr=string.IsNullOrWhiteSpace(form.NameAr)?null:form.NameAr.Trim();
        Validator.ValidateObject(form,new ValidationContext(form),true);
        if(!System.Text.RegularExpressions.Regex.IsMatch(form.Code,@"\A[A-Z0-9]{1,12}\z")||form.Id is <=0||
           (form.Id.HasValue?(form.Version is null||form.Version.Length!=16||!form.Version.All(Uri.IsHexDigit)):!string.IsNullOrEmpty(form.Version)))
            throw new ArgumentException("Invalid material category details.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await using var cmd=new SqlCommand("dbo.FreshSaveMaterialCategory",conn,tx){CommandType=CommandType.StoredProcedure};
        Actor(cmd,actor);Param(cmd,"@id",SqlDbType.Int,form.Id);
        Param(cmd,"@expected",SqlDbType.Binary,form.Id.HasValue?Convert.FromHexString(form.Version!):null,8);
        Param(cmd,"@code",SqlDbType.VarChar,form.Code,12);Param(cmd,"@name",SqlDbType.NVarChar,form.Name,80);
        Param(cmd,"@nameAr",SqlDbType.NVarChar,form.NameAr,80);Param(cmd,"@active",SqlDbType.Bit,form.IsActive);
        try
        {
            var id=(int)(await cmd.ExecuteScalarAsync(ct))!;
            await tx.CommitAsync(ct);return id;
        }
        catch(SqlException e) when(e.Number==53951){throw new UnauthorizedAccessException();}
        catch(SqlException e) when(e.Number==53952){throw new ArgumentException("Invalid material category details.");}
        catch(SqlException e) when(e.Number==53953){throw new FreshMaterialCategoryConflictException();}
        catch(SqlException e) when(e.Number is 53954 or 2601 or 2627){throw new FreshMaterialCategoryDuplicateException();}
        catch(SqlException e) when(e.Number==53955){throw new FreshMaterialCategoryIdentityException();}
        catch(SqlException e) when(e.Number==53956){throw new FreshMaterialCategoryInUseException();}
    }
}
