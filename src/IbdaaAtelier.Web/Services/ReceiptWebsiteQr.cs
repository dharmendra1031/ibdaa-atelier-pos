using IbdaaAtelier.Web.Data.Fresh;
using QRCoder;

namespace IbdaaAtelier.Web.Services;

// The saved HTTPS URL is the entire payload. No network requests, remote images,
// extra configuration, or persisted QR files are needed.
public static class ReceiptWebsiteQr
{
    public static byte[]? Create(string website)
    {
        if(string.IsNullOrEmpty(website)||!FreshReceiptBrand.IsValidWebsite(website))return null;
        return PngByteQRCodeHelper.GetQRCode(website,QRCodeGenerator.ECCLevel.M,8);
    }
}
