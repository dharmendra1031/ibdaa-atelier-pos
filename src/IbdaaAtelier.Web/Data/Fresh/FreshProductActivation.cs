using System.Data;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;
public sealed partial class FreshProductService
{
    public async Task DeactivateAsync(FreshAuthIdentity actor,int id,string version,CancellationToken ct)
    {
        byte[] rowVersion;
        try{rowVersion=Convert.FromBase64String(version);}catch(FormatException){throw new ArgumentException("Invalid product version.");}
        if(id<=0||rowVersion.Length!=8)throw new ArgumentException("Invalid product version.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await Check(conn,tx,actor,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshDeactivateProduct",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@product",id);Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
            cmd.Parameters.Add("@rowVersion",SqlDbType.Binary,8).Value=rowVersion;
            await cmd.ExecuteNonQueryAsync(ct);await tx.CommitAsync(ct);
        }
        catch(SqlException ex) when(ex.Number==52412){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==52416){throw new FreshProductConflictException();}
    }

    public async Task ActivateAsync(FreshAuthIdentity actor,int id,bool confirmed,string? imageDirectory,CancellationToken ct)
    {
        if(id<=0||!confirmed)throw new ArgumentException("Catalogue confirmation required.");
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await Check(conn,tx,actor,ct);
        byte type;
        await using(var cmd=new SqlCommand("""
            SELECT ProductType FROM dbo.Products WHERE ProductId=@id
            """,conn,tx))
        {
            Id(cmd,"@id",id);
            var result=await cmd.ExecuteScalarAsync(ct);
            if(result is not byte value)throw new ArgumentException("Missing product.");
            type=value;
        }
        int primary=0,count=0;
        await using(var cmd=new SqlCommand("SELECT ImageId,ImagePath,IsPrimary,IsActive FROM dbo.ProductImages WHERE ProductId=@id",conn,tx))
        {
            Id(cmd,"@id",id);
            await using var rd=await cmd.ExecuteReaderAsync(ct);
            while(await rd.ReadAsync(ct))
            {
                var image=new FreshGalleryImage(rd.GetInt32(0),rd.GetString(1),rd.GetBoolean(2),rd.GetBoolean(3));
                count++;if(image.Primary)primary++;
                if(count>200||image.LocalName is not string name||string.IsNullOrWhiteSpace(imageDirectory)||
                    !Path.IsPathFullyQualified(imageDirectory))throw new ArgumentException("Verified local originals required.");
                var file=new FileInfo(Path.Combine(imageDirectory,name));
                if(!file.Exists||file.LinkTarget is not null||file.Length<12||file.Length>25L*1024*1024)
                    throw new ArgumentException("Verified local image missing.");
                // Original package was decoded and hashed during staging. Require local WebP header too.
                await using var stream=file.OpenRead();
                var header=new byte[12];await stream.ReadExactlyAsync(header,ct);
                if(!header.AsSpan(0,4).SequenceEqual("RIFF"u8)||!header.AsSpan(8,4).SequenceEqual("WEBP"u8))
                    throw new ArgumentException("Invalid local WebP.");
            }
        }
        if(type!=3&&primary!=1)throw new ArgumentException("One primary original is required.");
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshActivateProduct",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@product",id);Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
            cmd.Parameters.Add("@confirmed",SqlDbType.Bit).Value=confirmed;
            cmd.Parameters.Add("@imagesVerified",SqlDbType.Bit).Value=true;
            await cmd.ExecuteScalarAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch(SqlException ex) when(ex.Number==52411){throw new ArgumentException("Catalogue configuration not ready.");}
        catch(SqlException ex) when(ex.Number==52412){throw new UnauthorizedAccessException();}
    }
}
