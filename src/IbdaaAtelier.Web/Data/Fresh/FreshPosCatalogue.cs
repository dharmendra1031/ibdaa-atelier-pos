using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;
public sealed record FreshPosProduct(int Id,string Code,string Name,string NameAr,byte Type,decimal Price,int CategoryId=0,string? Category=null,string? CategoryAr=null,int? ImageId=null);
public sealed record FreshPosCategory(int Id,string Name,string NameAr,byte Type);
public sealed record FreshPosOption(int Id,byte Type,string Name,string NameAr);
public sealed record FreshPosField(int Id,string Name,string NameAr,byte Type,string? Unit,decimal? Min,decimal? Max,bool Required,string[] Choices,decimal? Suggested);
public sealed record FreshPosMaterialSuggestion(int Id,string Code,string Name,string? NameAr,string? Colour,string? ColourAr,byte Unit,decimal QuantityPerPiece,decimal Available);
public sealed record FreshPosItem(FreshPosProduct Product,IReadOnlyList<FreshPosOption> Options,IReadOnlyList<FreshPosField> Fields,int? SizeId,decimal? ReadyStock=null,bool? ReadyStockConfigured=null);
public sealed partial class FreshProductService
{
    public static bool CanBook(FreshAuthIdentity actor)=>
        (actor.Role is FreshRole.Owner or FreshRole.Admin or FreshRole.Cashier)&&
        FreshAuthorization.Can(actor,FreshPermission.CreateOrder)&&FreshAuthorization.Can(actor,FreshPermission.ViewPricesPayments);
    private static async Task CheckPos(SqlConnection conn,SqlTransaction tx,FreshAuthIdentity actor,CancellationToken ct)
    {
        if(!CanBook(actor))throw new UnauthorizedAccessException();
        await using var cmd=new SqlCommand("SELECT UserName,Role,PermissionMask,GrantablePermissionMask,AuthVersion,IsActive,LockedUntilUtc FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@id",conn,tx);
        Id(cmd,"@id",actor.UserId);
        await using var rd=await cmd.ExecuteReaderAsync(ct);
        if(!await rd.ReadAsync(ct)||!rd.GetBoolean(5)||(!rd.IsDBNull(6)&&rd.GetDateTime(6)>DateTime.UtcNow)||
            new FreshAuthIdentity(actor.UserId,rd.GetString(0),(FreshRole)rd.GetByte(1),(FreshPermission)rd.GetInt64(2),(FreshPermission)rd.GetInt64(3),rd.GetInt32(4))!=actor)
            throw new UnauthorizedAccessException();
    }
    private static FreshPosProduct PosRow(SqlDataReader rd)=>new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.GetString(3),rd.GetByte(4),rd.GetDecimal(5));
    public async Task<IReadOnlyList<FreshPosProduct>> PosSearchAsync(FreshAuthIdentity actor,string? search,int? before,CancellationToken ct,int? categoryId=null,string? mode=null)
    {
        search=search?.Trim()??"";
        if(search.Length>100||before is <=0||categoryId is <=0||mode is not (null or "all" or "products" or "services"))throw new ArgumentException("Invalid search");
        var pattern="%"+search.Replace("~","~~").Replace("%","~%").Replace("_","~_").Replace("[","~[")+"%";
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await CheckPos(conn,tx,actor,ct);
        await using var cmd=new SqlCommand("""
            SELECT TOP(36) p.ProductId,p.ProductCode,p.Name,p.NameAr,p.ProductType,COALESCE(p.DiscountPrice,p.RegularPrice),p.CategoryId,c.Name,c.NameAr,img.ImageId
            FROM dbo.Products p JOIN dbo.Categories c ON c.CategoryId=p.CategoryId AND c.CategoryType=p.CategoryType
            OUTER APPLY(SELECT TOP(1) ImageId FROM dbo.ProductImages WHERE ProductId=p.ProductId AND IsActive=1 ORDER BY IsPrimary DESC,DisplayOrder,ImageId) img
            WHERE p.IsActive=1 AND c.IsActive=1 AND (@before IS NULL OR p.ProductId<@before) AND (@category IS NULL OR p.CategoryId=@category)
              AND (@mode='all' OR (@mode='products' AND p.ProductType IN(1,2)) OR (@mode='services' AND p.ProductType=3))
              AND (p.ProductCode LIKE @pattern ESCAPE '~' OR p.Name LIKE @pattern ESCAPE '~' OR p.NameAr LIKE @pattern ESCAPE '~')
            ORDER BY p.ProductId DESC;
            """,conn,tx);
        Id(cmd,"@before",before);Id(cmd,"@category",categoryId);cmd.Parameters.Add("@pattern",SqlDbType.NVarChar,202).Value=pattern;cmd.Parameters.Add("@mode",SqlDbType.VarChar,8).Value=mode??"all";
        var list=new List<FreshPosProduct>();
        await using(var rd=await cmd.ExecuteReaderAsync(ct))while(await rd.ReadAsync(ct))list.Add(PosRow(rd) with {CategoryId=rd.GetInt32(6),Category=rd.GetString(7),CategoryAr=rd.GetString(8),ImageId=rd.IsDBNull(9)?null:rd.GetInt32(9)});
        await tx.CommitAsync(ct);return list;
    }
    public async Task<IReadOnlyList<FreshPosCategory>> PosCategoriesAsync(FreshAuthIdentity actor,CancellationToken ct)
    {
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);await CheckPos(conn,tx,actor,ct);
        await using var cmd=new SqlCommand("SELECT c.CategoryId,c.Name,c.NameAr,c.CategoryType FROM dbo.Categories c WHERE c.IsActive=1 AND EXISTS(SELECT 1 FROM dbo.Products p WHERE p.CategoryId=c.CategoryId AND p.IsActive=1) ORDER BY c.Name,c.CategoryId",conn,tx);
        var rows=new List<FreshPosCategory>();
        await using(var rd=await cmd.ExecuteReaderAsync(ct))while(await rd.ReadAsync(ct))rows.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.GetByte(3)));
        await tx.CommitAsync(ct);return rows;
    }
    public async Task<FreshGalleryImage?> PosImageAsync(FreshAuthIdentity actor,int productId,int imageId,CancellationToken ct)
    {
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);await CheckPos(conn,tx,actor,ct);
        await using var cmd=new SqlCommand("SELECT i.ImageId,i.ImagePath,i.IsPrimary,i.IsActive FROM dbo.ProductImages i JOIN dbo.Products p ON p.ProductId=i.ProductId JOIN dbo.Categories c ON c.CategoryId=p.CategoryId WHERE i.ProductId=@id AND i.ImageId=@image AND i.IsActive=1 AND p.IsActive=1 AND c.IsActive=1",conn,tx);
        Id(cmd,"@id",productId);Id(cmd,"@image",imageId);
        FreshGalleryImage? image=null;
        await using(var rd=await cmd.ExecuteReaderAsync(ct))if(await rd.ReadAsync(ct))image=new(rd.GetInt32(0),rd.GetString(1),rd.GetBoolean(2),rd.GetBoolean(3));
        await tx.CommitAsync(ct);return image;
    }
    public async Task<IReadOnlyList<FreshPosMaterialSuggestion>> PosMaterialSuggestionsAsync(FreshAuthIdentity actor,int id,CancellationToken ct)
    {
        if(id<=0)throw new ArgumentException("Invalid product.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await CheckPos(conn,tx,actor,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshPosMaterialSuggestions",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);Id(cmd,"@product",id);
            var rows=new List<FreshPosMaterialSuggestion>();
            await using(var rd=await cmd.ExecuteReaderAsync(ct))
                while(await rd.ReadAsync(ct))rows.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),MasterNullable(rd,3),MasterNullable(rd,4),MasterNullable(rd,5),rd.GetByte(6),rd.GetDecimal(7),rd.GetDecimal(8)));
            await tx.CommitAsync(ct);return rows;
        }
        catch(SqlException ex) when(ex.Number==53402){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==53401){throw new ArgumentException("Product unavailable.");}
    }

    public async Task<FreshPosItem?> PosItemAsync(FreshAuthIdentity actor,int id,int? sizeId,CancellationToken ct)
    {
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await CheckPos(conn,tx,actor,ct);
        FreshPosProduct product;int category;
        await using(var cmd=new SqlCommand("""
            SELECT p.ProductId,p.ProductCode,p.Name,p.NameAr,p.ProductType,COALESCE(p.DiscountPrice,p.RegularPrice),p.CategoryId,c.Name,c.NameAr
            FROM dbo.Products p JOIN dbo.Categories c ON c.CategoryId=p.CategoryId AND c.CategoryType=p.CategoryType
            WHERE p.ProductId=@id AND p.IsActive=1 AND c.IsActive=1
            """,conn,tx))
        {
            Id(cmd,"@id",id);await using var rd=await cmd.ExecuteReaderAsync(ct);
            if(!await rd.ReadAsync(ct))return null;
            category=rd.GetInt32(6);product=PosRow(rd) with {CategoryId=category,Category=rd.GetString(7),CategoryAr=rd.GetString(8)};
        }
        var options=new List<FreshPosOption>();
        await using(var cmd=new SqlCommand("SELECT TOP(201) OptionId,OptionType,Name,NameAr FROM dbo.ProductOptions WHERE ProductId=@id AND IsActive=1 ORDER BY OptionType,DisplayOrder,OptionId",conn,tx))
        {
            Id(cmd,"@id",id);await using var rd=await cmd.ExecuteReaderAsync(ct);
            while(await rd.ReadAsync(ct))options.Add(new(rd.GetInt32(0),rd.GetByte(1),rd.GetString(2),rd.GetString(3)));
        }
        if(options.Count>200||sizeId.HasValue&&!options.Any(o=>o.Id==sizeId&&o.Type==1))throw new ArgumentException("Invalid option.");
        var fields=new List<FreshPosField>();
        await using(var cmd=new SqlCommand("""
            SELECT TOP(201) m.MeasurementId,m.Name,m.NameAr,m.InputType,m.Unit,m.MinValue,m.MaxValue,m.IsRequired,m.OptionsJson,v.Value
            FROM dbo.MeasurementDefinitions m LEFT JOIN dbo.SizeChartValues v ON v.ProductId=@id AND v.SizeOptionId=@size AND v.MeasurementId=m.MeasurementId
            WHERE m.IsActive=1 AND (m.ProductId=@id OR (m.ProductId IS NULL AND m.CategoryId=@category))
            ORDER BY m.DisplayOrder,m.MeasurementId
            """,conn,tx))
        {
            Id(cmd,"@id",id);Id(cmd,"@category",category);Id(cmd,"@size",sizeId);
            await using var rd=await cmd.ExecuteReaderAsync(ct);
            while(await rd.ReadAsync(ct))
                fields.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.GetByte(3),rd.IsDBNull(4)?null:rd.GetString(4),
                    rd.IsDBNull(5)?null:rd.GetDecimal(5),rd.IsDBNull(6)?null:rd.GetDecimal(6),rd.GetBoolean(7),
                    rd.IsDBNull(8)?[]:JsonSerializer.Deserialize<string[]>(rd.GetString(8))??[],
                    rd.IsDBNull(9)?null:rd.GetDecimal(9)));
        }
        if(fields.Count>200)throw new ArgumentException("Too many fields.");
        decimal? readyStock=null;bool? readyConfigured=null;
        if(product.Type==1)
        {
            await using var cmd=new SqlCommand("dbo.FreshPosReadyStock",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);Id(cmd,"@product",id);
            await using var rd=await cmd.ExecuteReaderAsync(ct);
            if(!await rd.ReadAsync(ct))throw new InvalidOperationException("Ready-made stock unavailable.");
            readyStock=rd.GetDecimal(0);readyConfigured=rd.GetBoolean(1);
        }
        await tx.CommitAsync(ct);return new(product,options,fields,sizeId,readyStock,readyConfigured);
    }
}
