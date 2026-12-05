using System.Data;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed record FreshGalleryImage(int Id,string Path,bool Primary,bool Active)
{
    public string? LocalName=>Regex.IsMatch(Path,@"\Auploads/ibdaa-seed/product-[0-9]{13}-[a-z0-9]{6}\.webp\z")
        ? System.IO.Path.GetFileName(Path):null;
}
public sealed record FreshGalleryPage(int ProductId,string Name,string NameAr,IReadOnlyList<FreshGalleryImage> Images,int? NextOffset);
public sealed partial class FreshProductService
{
    public async Task<FreshGalleryPage?> GalleryAsync(FreshAuthIdentity actor,int productId,int offset,CancellationToken ct)
    {
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await Check(conn,tx,actor,ct);
        string name,ar;
        await using(var cmd=new SqlCommand("SELECT Name,NameAr FROM dbo.Products WHERE ProductId=@id",conn,tx))
        {
            Id(cmd,"@id",productId);
            await using var rd=await cmd.ExecuteReaderAsync(ct);
            if(!await rd.ReadAsync(ct))return null;
            name=rd.GetString(0);ar=rd.GetString(1);
        }
        var rows=new List<FreshGalleryImage>();
        await using(var cmd=new SqlCommand("""
            SELECT ImageId,ImagePath,IsPrimary,IsActive FROM dbo.ProductImages
            WHERE ProductId=@id ORDER BY IsPrimary DESC,DisplayOrder,ImageId
            OFFSET @offset ROWS FETCH NEXT 51 ROWS ONLY;
            """,conn,tx))
        {
            Id(cmd,"@id",productId);Id(cmd,"@offset",offset);
            await using var rd=await cmd.ExecuteReaderAsync(ct);
            while(await rd.ReadAsync(ct))rows.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetBoolean(2),rd.GetBoolean(3)));
        }
        await tx.CommitAsync(ct);
        return new(productId,name,ar,rows.Take(50).ToList(),rows.Count>50?offset+50:null);
    }
    public async Task<FreshGalleryImage?> GalleryImageAsync(FreshAuthIdentity actor,int productId,int imageId,CancellationToken ct)
    {
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await Check(conn,tx,actor,ct);
        await using var cmd=new SqlCommand("""
            SELECT ImageId,ImagePath,IsPrimary,IsActive FROM dbo.ProductImages
            WHERE ProductId=@id AND ImageId=@image;
            """,conn,tx);
        Id(cmd,"@id",productId);Id(cmd,"@image",imageId);
        FreshGalleryImage? row=null;
        await using(var rd=await cmd.ExecuteReaderAsync(ct))
            if(await rd.ReadAsync(ct))row=new(rd.GetInt32(0),rd.GetString(1),rd.GetBoolean(2),rd.GetBoolean(3));
        await tx.CommitAsync(ct);
        return row;
    }
}
