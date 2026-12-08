using System.Data;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed record FreshGalleryImage(int Id,string Path,bool Primary,bool Active)
{
    public string? LocalName=>Regex.IsMatch(Path,@"\Auploads/(?:ibdaa-seed/product-[0-9]{13}-[a-z0-9]{6}\.webp|ibdaa-manual/product-[0-9a-f]{32}\.(?:webp|jpg|png))\z")
        ? System.IO.Path.GetFileName(Path):null;
    public string ContentType=>System.IO.Path.GetExtension(Path) switch{".jpg"=>"image/jpeg",".png"=>"image/png",_=>"image/webp"};
}
public sealed partial class FreshProductService
{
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
