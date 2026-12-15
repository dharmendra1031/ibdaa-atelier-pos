using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;
public sealed record FreshPosProduct(int Id,string Code,string Name,string NameAr,byte Type,decimal Price,int CategoryId=0,string? Category=null,string? CategoryAr=null,int? ImageId=null,bool RequireSize=false,bool RequireColour=false);
public sealed record FreshPosCategory(int Id,string Name,string NameAr,byte Type);
public sealed record FreshPosOption(int Id,byte Type,string Name,string NameAr);
public sealed record FreshPosField(int Id,string Name,string NameAr,byte Type,string? Unit,decimal? Min,decimal? Max,bool Required,FreshPosChoice[] Choices,decimal? Suggested,byte MethodPolicy);
public sealed record FreshPosChoice(string Code,string Name,string NameAr);
public sealed record FreshPosMaterial(int MaterialId,string Code,string Name,string NameAr,string UnitCode,byte DecimalPlaces,decimal QuantityPerPiece,bool IsActive);
public sealed record FreshPosItem(FreshPosProduct Product,IReadOnlyList<FreshPosOption> Options,IReadOnlyList<FreshPosField> Fields,int? SizeId)
{
    public IReadOnlyList<FreshPosMaterial> Materials {get;init;}=[];
}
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
        if(search.Length>100||before is <=0||categoryId is <=0||mode is not (null or "all" or "products"))throw new ArgumentException("Invalid search");
        var pattern="%"+search.Replace("~","~~").Replace("%","~%").Replace("_","~_").Replace("[","~[")+"%";
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await CheckPos(conn,tx,actor,ct);
        await using var cmd=new SqlCommand("""
            -- Select the visible page before resolving its primary photos.
            WITH Page AS (
                SELECT TOP(36) p.ProductId,p.ProductCode,p.Name,p.NameAr,p.ProductType,COALESCE(p.DiscountPrice,p.RegularPrice) AS Price,p.CategoryId,c.Name AS CategoryName,c.NameAr AS CategoryNameAr
                FROM dbo.Products p JOIN dbo.Categories c ON c.CategoryId=p.CategoryId
                WHERE p.IsActive=1 AND c.IsActive=1 AND (p.ProductType=2 OR (p.ProductType=1 AND EXISTS(SELECT 1 FROM dbo.FreshReadyMadeStock stock WHERE stock.ProductId=p.ProductId AND stock.AvailableQuantity>0))) AND (@before IS NULL OR p.ProductId<@before) AND (@category IS NULL OR p.CategoryId=@category)
                  AND (p.ProductCode LIKE @pattern ESCAPE '~' OR p.Name LIKE @pattern ESCAPE '~' OR p.NameAr LIKE @pattern ESCAPE '~')
                ORDER BY p.ProductId DESC
            )
            SELECT p.ProductId,p.ProductCode,p.Name,p.NameAr,p.ProductType,p.Price,p.CategoryId,p.CategoryName,p.CategoryNameAr,img.ImageId
            FROM Page p
            OUTER APPLY(SELECT TOP(1) ImageId FROM dbo.ProductImages WHERE ProductId=p.ProductId AND IsActive=1 ORDER BY IsPrimary DESC,DisplayOrder,ImageId) img
            ORDER BY p.ProductId DESC;
            """,conn,tx);
        Id(cmd,"@before",before);Id(cmd,"@category",categoryId);cmd.Parameters.Add("@pattern",SqlDbType.NVarChar,202).Value=pattern;
        var list=new List<FreshPosProduct>();
        await using(var rd=await cmd.ExecuteReaderAsync(ct))while(await rd.ReadAsync(ct))list.Add(PosRow(rd) with {CategoryId=rd.GetInt32(6),Category=rd.GetString(7),CategoryAr=rd.GetString(8),ImageId=rd.IsDBNull(9)?null:rd.GetInt32(9)});
        await tx.CommitAsync(ct);return list;
    }
    public async Task<IReadOnlyList<FreshPosCategory>> PosCategoriesAsync(FreshAuthIdentity actor,CancellationToken ct)
    {
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);await CheckPos(conn,tx,actor,ct);
        await using var cmd=new SqlCommand("SELECT c.CategoryId,c.Name,c.NameAr,CAST(1 AS tinyint) FROM dbo.Categories c WHERE c.IsActive=1 AND EXISTS(SELECT 1 FROM dbo.Products p WHERE p.CategoryId=c.CategoryId AND p.IsActive=1 AND (p.ProductType=2 OR (p.ProductType=1 AND EXISTS(SELECT 1 FROM dbo.FreshReadyMadeStock stock WHERE stock.ProductId=p.ProductId AND stock.AvailableQuantity>0)))) ORDER BY c.Name,c.CategoryId",conn,tx);
        var rows=new List<FreshPosCategory>();
        await using(var rd=await cmd.ExecuteReaderAsync(ct))while(await rd.ReadAsync(ct))rows.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.GetByte(3)));
        await tx.CommitAsync(ct);return rows;
    }
    public async Task<FreshGalleryImage?> PosImageAsync(FreshAuthIdentity actor,int productId,int imageId,CancellationToken ct)
    {
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);await CheckPos(conn,tx,actor,ct);
        await using var cmd=new SqlCommand("SELECT i.ImageId,i.ImagePath,i.IsPrimary,i.IsActive FROM dbo.ProductImages i JOIN dbo.Products p ON p.ProductId=i.ProductId JOIN dbo.Categories c ON c.CategoryId=p.CategoryId WHERE i.ProductId=@id AND i.ImageId=@image AND i.IsActive=1 AND p.IsActive=1 AND (p.ProductType=2 OR (p.ProductType=1 AND EXISTS(SELECT 1 FROM dbo.FreshReadyMadeStock stock WHERE stock.ProductId=p.ProductId AND stock.AvailableQuantity>0))) AND c.IsActive=1",conn,tx);
        Id(cmd,"@id",productId);Id(cmd,"@image",imageId);
        FreshGalleryImage? image=null;
        await using(var rd=await cmd.ExecuteReaderAsync(ct))if(await rd.ReadAsync(ct))image=new(rd.GetInt32(0),rd.GetString(1),rd.GetBoolean(2),rd.GetBoolean(3));
        await tx.CommitAsync(ct);return image;
    }
    private static FreshPosChoice[] ReadChoices(string json)
    {
        try
        {
            using var doc=JsonDocument.Parse(json);
            var choices=doc.RootElement.EnumerateArray().Select(x=>new FreshPosChoice(x.GetProperty("code").GetString()!,x.GetProperty("name").GetString()!,x.GetProperty("nameAr").GetString()!)).ToArray();
            if(choices.Length==0||choices.Any(x=>string.IsNullOrWhiteSpace(x.Code)||string.IsNullOrWhiteSpace(x.Name)||string.IsNullOrWhiteSpace(x.NameAr)))
                throw new ArgumentException("Product measurement choices are invalid. Review Product Master.");
            return choices;
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or KeyNotFoundException)
        {throw new ArgumentException("Product measurement choices are invalid. Review Product Master.",ex);}
    }
    public async Task<FreshPosItem?> PosItemAsync(FreshAuthIdentity actor,int id,int? sizeId,CancellationToken ct,bool autoSize=false)
    {
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await CheckPos(conn,tx,actor,ct);
        FreshPosProduct product;
        var options=new List<FreshPosOption>();
        // Fetch product and its choices in one SQL command; keep live authorization,
        // the existing transaction isolation and size validation unchanged.
        await using(var cmd=new SqlCommand("""
            SELECT p.ProductId,p.ProductCode,p.Name,p.NameAr,p.ProductType,COALESCE(p.DiscountPrice,p.RegularPrice),p.CategoryId,c.Name,c.NameAr,p.RequireSize,p.RequireColour
            FROM dbo.Products p JOIN dbo.Categories c ON c.CategoryId=p.CategoryId
            WHERE p.ProductId=@id AND p.IsActive=1 AND (p.ProductType=2 OR (p.ProductType=1 AND EXISTS(SELECT 1 FROM dbo.FreshReadyMadeStock stock WHERE stock.ProductId=p.ProductId AND stock.AvailableQuantity>0))) AND c.IsActive=1;
            IF @@ROWCOUNT=0 RETURN;
            SELECT s.SizeId,CAST(1 AS tinyint),s.Name,s.NameAr,ps.DisplayOrder
            FROM dbo.ProductSizes ps JOIN dbo.Sizes s ON s.SizeId=ps.SizeId
            WHERE ps.ProductId=@id AND ps.IsActive=1 AND s.IsActive=1
            UNION ALL
            SELECT c.ColourId,CAST(2 AS tinyint),c.Name,c.NameAr,pc.DisplayOrder
            FROM dbo.ProductColours pc JOIN dbo.Colours c ON c.ColourId=pc.ColourId
            WHERE pc.ProductId=@id AND pc.IsActive=1 AND c.IsActive=1
            ORDER BY 2,5,1;
            """,conn,tx))
        {
            Id(cmd,"@id",id);await using var rd=await cmd.ExecuteReaderAsync(ct);
            if(!await rd.ReadAsync(ct))return null;
            product=PosRow(rd) with {CategoryId=rd.GetInt32(6),Category=rd.GetString(7),CategoryAr=rd.GetString(8),RequireSize=rd.GetBoolean(9),RequireColour=rd.GetBoolean(10)};
            if(!await rd.NextResultAsync(ct))throw new InvalidOperationException("Product options result unavailable.");
            while(await rd.ReadAsync(ct))options.Add(new(rd.GetInt32(0),rd.GetByte(1),rd.GetString(2),rd.GetString(3)));
        }
        if(options.Count(o=>o.Type==1)>200||options.Count(o=>o.Type==2)>200||sizeId.HasValue&&!options.Any(o=>o.Id==sizeId&&o.Type==1))throw new ArgumentException("Invalid option.");
        if(autoSize&&sizeId is null&&product.Type!=3&&options.Count(o=>o.Type==1)==1)sizeId=options.Single(o=>o.Type==1).Id;
        if(product.Type==1)product=product with {RequireSize=product.RequireSize||options.Any(x=>x.Type==1),RequireColour=product.RequireColour||options.Any(x=>x.Type==2)};
        var fields=new List<FreshPosField>();
        var materials=new List<FreshPosMaterial>();
        if(product.Type==1){await tx.CommitAsync(ct);return new(product,options,fields,sizeId);}
        await using(var cmd=new SqlCommand("""
            SELECT TOP(201) m.MeasurementId,m.Name,m.NameAr,m.InputType,pm.Unit,pm.MinValue,pm.MaxValue,pm.IsRequired,pm.ChoicesJson,v.Value,pm.MethodPolicy
            FROM dbo.ProductMeasurements pm JOIN dbo.Measurements m ON m.MeasurementId=pm.MeasurementId
            LEFT JOIN dbo.SizeChartValues v ON v.ProductId=pm.ProductId AND v.SizeId=@size AND v.MeasurementId=pm.MeasurementId
            WHERE pm.ProductId=@id AND pm.IsActive=1 AND m.IsActive=1
            ORDER BY pm.DisplayOrder,m.MeasurementId;
            EXEC dbo.FreshPosProductMaterials @actor,@version,@id;
            """,conn,tx))
        {
            Id(cmd,"@id",id);Id(cmd,"@size",sizeId);
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
            await using var rd=await cmd.ExecuteReaderAsync(ct);
            while(await rd.ReadAsync(ct))
                fields.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.GetByte(3),rd.IsDBNull(4)?null:rd.GetString(4),
                    rd.IsDBNull(5)?null:rd.GetDecimal(5),rd.IsDBNull(6)?null:rd.GetDecimal(6),rd.GetBoolean(7),
                    rd.IsDBNull(8)?[]:ReadChoices(rd.GetString(8)),
                    rd.IsDBNull(9)?null:rd.GetDecimal(9),rd.GetByte(10)));
            if(!await rd.NextResultAsync(ct))throw new InvalidOperationException("Product materials result unavailable.");
            while(await rd.ReadAsync(ct))
                materials.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.GetString(3),rd.GetString(4),rd.GetByte(5),rd.GetDecimal(6),rd.GetBoolean(7)));
        }
        if(fields.Count>200||materials.Count>200)throw new ArgumentException("Too many fields or materials.");
        await tx.CommitAsync(ct);return new(product,options,fields,sizeId){Materials=materials};
    }
}
