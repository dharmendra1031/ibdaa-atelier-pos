using System.Globalization;

namespace IbdaaAtelier.Web.Services;

public sealed class ProductImageFiles(IWebHostEnvironment environment)
{
    public const int MaxFileBytes = 5 * 1024 * 1024;
    public const int MaxLogoBytes=1024*1024;
    public static async Task<(byte[] Content,string Mime)?> ReadLogoAsync(string? root,string? name,CancellationToken ct)
    {
        var image=ResolveStored(root,name,"logo");
        if(image is null||image.Value.ContentType is not ("image/png" or "image/jpeg"))return null;
        try
        {
            await using var stream=new FileStream(image.Value.Path,FileMode.Open,FileAccess.Read,FileShare.Read,81920,useAsync:true);
            if(stream.Length is <=0 or >MaxLogoBytes)return null;
            var content=new byte[(int)stream.Length];
            await stream.ReadExactlyAsync(content,ct);
            return (content,image.Value.ContentType);
        }
        catch(IOException){return null;}
        catch(UnauthorizedAccessException){return null;}
    }
    public static async Task<string?> ReadLogoDataUriAsync(string? root,string? name,CancellationToken ct)
    {
        var image=await ReadLogoAsync(root,name,ct);
        return image is null?null:"data:"+image.Value.Mime+";base64,"+Convert.ToBase64String(image.Value.Content);
    }

    public async Task<(byte[] Content, string Extension)> ReadAsync(IFormFile file, CancellationToken ct)
    {
        if (file.Length is <= 0 or > MaxFileBytes)
            throw new ArgumentException("Choose an image smaller than 5 MB.");

        await using var buffer = new MemoryStream((int)file.Length);
        await file.CopyToAsync(buffer, ct);
        if (buffer.Length is <= 0 or > MaxFileBytes)
            throw new ArgumentException("Invalid image size.");

        var bytes = buffer.ToArray();
        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        var mime = file.ContentType?.ToLowerInvariant() ?? "";

        var jpeg = bytes.Length > 4 && bytes[0] == 0xff && bytes[1] == 0xd8 &&
                   bytes[2] == 0xff && (extension is ".jpg" or ".jpeg") && mime == "image/jpeg";
        var png = bytes.Length > 24 && bytes.AsSpan(0, 8).SequenceEqual(
            new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) &&
            extension == ".png" && mime == "image/png";
        var webp = bytes.Length > 16 &&
                   bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) &&
                   bytes.AsSpan(8, 4).SequenceEqual("WEBP"u8) &&
                   extension == ".webp" && mime == "image/webp";

        if (!jpeg && !png && !webp)
            throw new ArgumentException("Only supported JPEG, PNG or WebP image headers are accepted.");

        if (png)
        {
            var width = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16, 4));
            var height = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20, 4));
            if (width is 0 or > 8000 || height is 0 or > 8000)
                throw new ArgumentException("Image dimensions exceed 8000 pixels.");
        }

        if(webp) ValidateWebP(bytes);
        return (bytes, jpeg ? ".jpg" : extension);
    }


    // Catalogue uploads share the configured storage root; the prefix is selected by the caller,
    // never by an uploaded filename or request parameter.
    public async Task<(string PublicPath, string FullPath)> StoreAsync(
        string? root, string prefix, IFormFile file, CancellationToken ct)
    {
        if (prefix is not ("product" or "material" or "alteration" or "logo"))
            throw new ArgumentException("Invalid image owner.");
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root) || !Directory.Exists(root))
            throw new IOException("Image storage unavailable.");

        var (content, extension) = await ReadAsync(file, ct);
        if(prefix=="logo"&&(content.Length>MaxLogoBytes||extension is not (".png" or ".jpg")))throw new ArgumentException("Invalid logo format or size.");
        var filename = prefix + "-" + Guid.NewGuid().ToString("N") + extension;
        var full = Path.Combine(root, filename);
        bool created = false;
        try
        {
            await using var stream = new FileStream(full, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 81920, useAsync: true);
            created = true;
            await stream.WriteAsync(content, ct);
            await stream.FlushAsync(ct);
        }
        catch
        {
            if (created) Cleanup([full]);
            throw;
        }
        return ("uploads/ibdaa-manual/" + filename, full);
    }

    // Use only for new files when the database operation is known not to have committed.
    public static void Cleanup(IEnumerable<string> paths)
    {
        foreach (var path in paths)
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
    }

    public static bool ValidStoredName(string? name,string prefix)
    {
        if(prefix is not ("product" or "material" or "alteration" or "logo")||string.IsNullOrEmpty(name)||
            !name.StartsWith(prefix+"-",StringComparison.Ordinal))return false;
        var extension=Path.GetExtension(name);
        if(extension is not (".jpg" or ".png" or ".webp"))return false;
        return name.Length==prefix.Length+1+32+extension.Length &&
            Guid.TryParseExact(name.Substring(prefix.Length+1,32),"N",out _);
    }

    public static (string Path,string ContentType)? ResolveStored(string? root,string? name,string prefix)
    {
        if(!ValidStoredName(name,prefix)||string.IsNullOrWhiteSpace(root)||!System.IO.Path.IsPathFullyQualified(root))return null;
        var path=System.IO.Path.Combine(root,name!);
        var file=new FileInfo(path);
        if(!file.Exists||file.Length<=0||file.Length>MaxFileBytes||file.LinkTarget is not null)return null;
        var mime=System.IO.Path.GetExtension(path) switch { ".jpg"=>"image/jpeg",".png"=>"image/png",_=>"image/webp" };
        return (path,mime);
    }

    private static void ValidateWebP(byte[] bytes)
    {
        if(!bytes.AsSpan(0,4).SequenceEqual("RIFF"u8)||!bytes.AsSpan(8,4).SequenceEqual("WEBP"u8)||
           System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4,4))!=bytes.Length-8)
            throw new ArgumentException("Invalid WebP container.");
        // Validate bounded chunk lengths and reject animated images. 
        int offset=12;bool raster=false;
        while(offset<bytes.Length)
        {
            if(bytes.Length-offset<8)throw new ArgumentException("Invalid WebP chunk.");
            var tag=bytes.AsSpan(offset,4).ToArray();
            uint length=System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset+4,4));
            if(length>(uint)(bytes.Length-offset-8)||length>MaxFileBytes)throw new ArgumentException("Invalid WebP chunk length.");
            int start=offset+8;
            if(tag.AsSpan().SequenceEqual("ANIM"u8)||tag.AsSpan().SequenceEqual("ANMF"u8))throw new ArgumentException("Animated images are not supported.");
            if(tag.AsSpan().SequenceEqual("VP8X"u8))
            {
                if(length!=10||(bytes[start]&2)!=0)throw new ArgumentException("Invalid or animated WebP.");
                int width=1+bytes[start+4]+(bytes[start+5]<<8)+(bytes[start+6]<<16);
                int height=1+bytes[start+7]+(bytes[start+8]<<8)+(bytes[start+9]<<16);
                if(width>8000||height>8000||(long)width*height>24000000)throw new ArgumentException("Image dimensions exceed the limit.");
            }
            if(tag.AsSpan().SequenceEqual("VP8 "u8)||tag.AsSpan().SequenceEqual("VP8L"u8))
            {
                if(raster)throw new ArgumentException("Multiple raster chunks.");
                int width,height;
                if(tag.AsSpan().SequenceEqual("VP8 "u8))
                {
                    if(length<10||(bytes[start]&1)!=0||bytes[start+3]!=0x9d||bytes[start+4]!=1||bytes[start+5]!=0x2a)throw new ArgumentException("Invalid VP8 header.");
                    width=(bytes[start+6]|(bytes[start+7]<<8))&0x3fff;height=(bytes[start+8]|(bytes[start+9]<<8))&0x3fff;
                }
                else
                {
                    if(length<5||bytes[start]!=0x2f)throw new ArgumentException("Invalid VP8L header.");
                    uint bits=System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(start+1,4));
                    width=1+(int)(bits&0x3fff);height=1+(int)((bits>>14)&0x3fff);
                }
                if(width<1||height<1||width>8000||height>8000||(long)width*height>24000000)throw new ArgumentException("Image dimensions exceed the limit.");
                raster=true;
            }
            offset=start+(int)length+(int)(length&1);
        }
        if(!raster||offset!=bytes.Length)throw new ArgumentException("Invalid WebP raster container.");
    }

    public async Task<(string PublicPath, string FullPath)> WriteAsync(
        int productId, int imageId, byte[] bytes, string extension, CancellationToken ct)
    {
        var folder = Folder(productId);
        Directory.CreateDirectory(folder);
        var fileName = imageId.ToString(CultureInfo.InvariantCulture) + "-" +
            DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture) + extension;
        var path = Path.Combine(folder, fileName);

        try
        {
            await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 81920, useAsync: true);
            await output.WriteAsync(bytes, ct);
        }
        catch
        {
            if (File.Exists(path))
                File.Delete(path);
            throw;
        }

        return ($"/uploads/products/{productId}/{fileName}", path);
    }

    public void Delete(int productId, string? publicPath)
    {
        var prefix = $"/uploads/products/{productId}/";
        if (string.IsNullOrWhiteSpace(publicPath) ||
            !publicPath.StartsWith(prefix, StringComparison.Ordinal))
            return;

        var fileName = publicPath[prefix.Length..];
        if (Path.GetFileName(fileName) != fileName || fileName.Contains('\\'))
            return;

        var path = Path.Combine(Folder(productId), fileName);
        if (File.Exists(path))
            File.Delete(path);
    }

    private string Folder(int productId)
    {
        if (string.IsNullOrEmpty(environment.WebRootPath) || productId <= 0)
            throw new InvalidOperationException("Product image storage is not configured.");

        return Path.Combine(environment.WebRootPath, "uploads", "products",
            productId.ToString(CultureInfo.InvariantCulture));
    }
}
