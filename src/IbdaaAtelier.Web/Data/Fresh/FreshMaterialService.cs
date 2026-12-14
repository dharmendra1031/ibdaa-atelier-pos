using System.ComponentModel.DataAnnotations;
using System.Data;
using Microsoft.Data.SqlClient;
namespace IbdaaAtelier.Web.Data.Fresh;
public sealed class FreshMaterialForm
{
    public int? Id { get; set; }
    public string? Code { get; set; }
    public string? Version { get; set; }
    [Required,StringLength(120)] public string Name { get; set; }="";
    [StringLength(120)] public string? NameAr { get; set; }
    [Range(1,int.MaxValue)] public int CategoryId { get; set; }
    [Range(1,int.MaxValue)] public int BaseUnitId { get; set; }
    [Range(1,int.MaxValue)] public int? ColourId { get; set; }
    [Range(1,2)] public byte TrackingType { get; set; }=1;
    public decimal MinimumStock { get; set; }
    [StringLength(300)] public string? Specification { get; set; }
    [Microsoft.AspNetCore.Mvc.ModelBinding.BindNever] public string? ImageName { get; set; }
    public bool IsActive { get; set; }=true;
    public string? CategoryName { get; set; }
    public string? CategoryNameAr { get; set; }
    public string? UnitCode { get; set; }
    public string? ColourName { get; set; }
    public string? ColourNameAr { get; set; }
}
public sealed record FreshMaterialOption(int Id,string Name,string? NameAr,bool Active,string? Code=null);
public sealed record FreshMaterialPage(string? Search,bool? Active,int? Category,int? NextBefore,IReadOnlyList<FreshMaterialForm> Rows,IReadOnlyList<FreshMaterialOption> Categories,IReadOnlyList<FreshMaterialOption> Units,IReadOnlyList<FreshMaterialOption> Colours);
public sealed class FreshMaterialConflictException : Exception { }
public sealed class FreshMaterialDuplicateException : Exception { }
public sealed class FreshMaterialIdentityException : Exception { }
public sealed class FreshMaterialReferenceException : Exception { }
public sealed class FreshMaterialService
{
    private readonly string cs;
    public FreshMaterialService(string connectionString){FreshSqlConnection.Validate(connectionString);cs=connectionString;}
    public static bool CanManage(FreshAuthIdentity actor)=>FreshProductService.CanManage(actor);
    private static void Guard(FreshAuthIdentity actor){if(!CanManage(actor))throw new UnauthorizedAccessException();}
    private static void Param(SqlCommand cmd,string name,SqlDbType type,object? value,int size=0)
    {var p=size>0?cmd.Parameters.Add(name,type,size):cmd.Parameters.Add(name,type);p.Value=value??DBNull.Value;}
    private static void Actor(SqlCommand cmd,FreshAuthIdentity actor){Param(cmd,"@actor",SqlDbType.Int,actor.UserId);Param(cmd,"@version",SqlDbType.Int,actor.AuthVersion);}
    private static string? Clean(string? s)=>string.IsNullOrWhiteSpace(s)?null:s.Trim();
    public async Task<FreshMaterialPage> ReadAsync(FreshAuthIdentity actor,int? id,string? search,bool? active,int? category,int? before,CancellationToken ct)
    {
        Guard(actor);search=Clean(search);
        if(id is <=0||category is <=0||before is <=0||search?.Length>100)throw new ArgumentException("Invalid filter.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await using var cmd=new SqlCommand("dbo.FreshMaterials",conn,tx){CommandType=CommandType.StoredProcedure};
        Actor(cmd,actor);Param(cmd,"@id",SqlDbType.Int,id);Param(cmd,"@search",SqlDbType.NVarChar,search,100);Param(cmd,"@active",SqlDbType.Bit,active);Param(cmd,"@category",SqlDbType.Int,category);Param(cmd,"@before",SqlDbType.Int,before);
        try
        {
            var rows=new List<FreshMaterialForm>();var cats=new List<FreshMaterialOption>();var units=new List<FreshMaterialOption>();var colours=new List<FreshMaterialOption>();
            await using(var rd=await cmd.ExecuteReaderAsync(ct))
            {
                string? Text(int i)=>rd.IsDBNull(i)?null:rd.GetString(i);
                while(await rd.ReadAsync(ct))rows.Add(new(){Id=rd.GetInt32(0),Code=rd.GetString(1),Name=rd.GetString(2),NameAr=Text(3),CategoryId=rd.GetInt32(4),BaseUnitId=rd.GetInt32(5),ColourId=rd.IsDBNull(6)?null:rd.GetInt32(6),TrackingType=rd.GetByte(7),MinimumStock=rd.GetDecimal(8),Specification=Text(9),IsActive=rd.GetBoolean(10),Version=Convert.ToHexString(rd.GetFieldValue<byte[]>(11)),CategoryName=rd.GetString(12),CategoryNameAr=Text(13),UnitCode=rd.GetString(14),ColourName=Text(15),ColourNameAr=Text(16),ImageName=Text(17)});
                if(await rd.NextResultAsync(ct))while(await rd.ReadAsync(ct))cats.Add(new(rd.GetInt32(0),rd.GetString(1),Text(2),rd.GetBoolean(3)));
                if(await rd.NextResultAsync(ct))while(await rd.ReadAsync(ct))units.Add(new(rd.GetInt32(0),rd.GetString(1),Text(2),rd.GetBoolean(3),rd.GetString(4)));
                if(await rd.NextResultAsync(ct))while(await rd.ReadAsync(ct))colours.Add(new(rd.GetInt32(0),rd.GetString(1),Text(2),rd.GetBoolean(3)));
            }
            await tx.CommitAsync(ct);return new(search,active,category,rows.Count>25?rows[24].Id:null,rows.Take(25).ToArray(),cats,units,colours);
        }
        catch(SqlException e) when(e.Number==53951){throw new UnauthorizedAccessException();}
        catch(SqlException e) when(e.Number==53952){throw new ArgumentException("Invalid filter.");}
    }
    public async Task<string?> ImageNameAsync(FreshAuthIdentity actor,int id,CancellationToken ct)
    {
        Guard(actor);
        if(id<=0)throw new ArgumentException("Invalid material id.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await using var cmd=new SqlCommand("dbo.FreshMaterials",conn,tx){CommandType=CommandType.StoredProcedure};
        Actor(cmd,actor);Param(cmd,"@id",SqlDbType.Int,id);Param(cmd,"@imageOnly",SqlDbType.Bit,true);
        try
        {
            var name=(await cmd.ExecuteScalarAsync(ct)) as string;
            await tx.CommitAsync(ct);
            return name;
        }
        catch(SqlException e) when(e.Number==53951){throw new UnauthorizedAccessException();}
    }

    public async Task<int> SaveAsync(FreshAuthIdentity actor,FreshMaterialForm form,CancellationToken ct,bool imageChanged=false,string? imageName=null)
    {
        Guard(actor);if((!imageChanged&&imageName is not null)||(imageName is not null&&!IbdaaAtelier.Web.Services.ProductImageFiles.ValidStoredName(imageName,"material")))throw new ArgumentException("Invalid material image.");
        form.Name=Clean(form.Name)??"";form.NameAr=Clean(form.NameAr);form.Specification=Clean(form.Specification);
        Validator.ValidateObject(form,new ValidationContext(form),true);
        if(form.Id is <=0||form.MinimumStock<0||form.MinimumStock>999999999999999.999m||decimal.Round(form.MinimumStock,3)!=form.MinimumStock||(form.Id.HasValue?(form.Version is null||form.Version.Length!=16||!form.Version.All(Uri.IsHexDigit)):!string.IsNullOrEmpty(form.Version)))throw new ArgumentException("Invalid material.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await using var cmd=new SqlCommand("dbo.FreshSaveMaterial",conn,tx){CommandType=CommandType.StoredProcedure};
        Actor(cmd,actor);Param(cmd,"@id",SqlDbType.Int,form.Id);Param(cmd,"@expected",SqlDbType.Binary,form.Id.HasValue?Convert.FromHexString(form.Version!):null,8);
        Param(cmd,"@name",SqlDbType.NVarChar,form.Name,120);Param(cmd,"@nameAr",SqlDbType.NVarChar,form.NameAr,120);Param(cmd,"@category",SqlDbType.Int,form.CategoryId);Param(cmd,"@unit",SqlDbType.Int,form.BaseUnitId);Param(cmd,"@colour",SqlDbType.Int,form.ColourId);Param(cmd,"@tracking",SqlDbType.TinyInt,form.TrackingType);
        var p=cmd.Parameters.Add("@minimum",SqlDbType.Decimal);p.Precision=28;p.Scale=9;p.Value=form.MinimumStock;
        Param(cmd,"@spec",SqlDbType.NVarChar,form.Specification,300);Param(cmd,"@active",SqlDbType.Bit,form.IsActive);
        Param(cmd,"@imageChanged",SqlDbType.Bit,imageChanged);Param(cmd,"@imageName",SqlDbType.NVarChar,imageName,80);
        try{var id=(int)(await cmd.ExecuteScalarAsync(ct))!;await tx.CommitAsync(ct);return id;}
        catch(SqlException e) when(e.Number==53951){throw new UnauthorizedAccessException();}
        catch(SqlException e) when(e.Number==53952){throw new ArgumentException("Invalid reference, tracking or precision.");}
        catch(SqlException e) when(e.Number==53953){throw new FreshMaterialConflictException();}
        catch(SqlException e) when(e.Number is 53954 or 2601 or 2627){throw new FreshMaterialDuplicateException();}
        catch(SqlException e) when(e.Number==53955){throw new FreshMaterialIdentityException();}
        catch(SqlException e) when(e.Number==53956){throw new FreshMaterialReferenceException();}
    }
}
