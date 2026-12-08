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
    public async Task UploadDraftImageAsync(FreshAuthIdentity actor,int productId,byte[] bytes,string extension,string? directory,CancellationToken ct)
    {
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await Check(conn,tx,actor,ct);
        await InsertProductImageAsync(conn,tx,actor,productId,bytes,extension,directory,ct);
        await tx.CommitAsync(ct);
    }

    private static async Task<string> InsertProductImageAsync(SqlConnection conn,SqlTransaction tx,FreshAuthIdentity actor,int productId,byte[] bytes,string extension,string? directory,CancellationToken ct)
    {
        if(productId<=0||bytes.Length<20||bytes.Length>5*1024*1024||extension is not (".jpg" or ".png" or ".webp")||string.IsNullOrWhiteSpace(directory)||!System.IO.Path.IsPathFullyQualified(directory)||!Directory.Exists(directory))
            throw new ArgumentException("A configured image directory and JPEG, PNG or WebP of at most 5 MB are required.");
        var filename="product-"+Guid.NewGuid().ToString("N")+extension;
        var path=System.IO.Path.Combine(directory,filename);
        var relative="uploads/ibdaa-manual/"+filename;
        bool written=false,completed=false;
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshAddDraftImage",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@product",productId);Param(cmd,"@path",SqlDbType.NVarChar,260,relative);
            var imageId=(int)(await cmd.ExecuteScalarAsync(ct))!;
            await using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true))
            {
                written=true;await output.WriteAsync(bytes,ct);await output.FlushAsync(ct);
            }
            await AuditCreate(conn,tx,actor,productId,110,4,"Product.DraftImageAdded",System.Text.Json.JsonSerializer.Serialize(new{imageId,relative}),ct);
            completed=true;return path;
        }
        catch(SqlException ex) when(ex.Number==52325){throw new ArgumentException("Invalid product image or image limit reached.");}
        finally{if(written&&!completed)File.Delete(path);}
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
