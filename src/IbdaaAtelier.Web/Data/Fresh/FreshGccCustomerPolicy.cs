using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace IbdaaAtelier.Web.Data.Fresh;

// Development contract based on the six seeded GCC policies. No carrier verification.
public static class FreshGccCustomerPolicy
{
    public static readonly IReadOnlyList<string> Countries=Array.AsReadOnly(new[]{"KW","SA","AE","BH","QA","OM"});
    private static (string Prefix,int Length) Dial(string code)=>code switch
    {
        "KW"=>("965",8),"SA"=>("966",9),"AE"=>("971",9),"BH"=>("973",8),
        "QA"=>("974",8),"OM"=>("968",8),_=>throw new ArgumentException("Unsupported country.")
    };
    public static string Digits(string input)=>new(input.Select(c=>c switch
    {
        >= '\u0660' and <= '\u0669'=>(char)('0'+c-'\u0660'),
        >= '\u06f0' and <= '\u06f9'=>(char)('0'+c-'\u06f0'),_=>c
    }).ToArray());
    public static string NormalizeMobile(string country,string input)
    {
        var (prefix,length)=Dial(country);
        var value=new string(Digits(input.Trim()).Where(c=>c is not (' ' or '-' or '(' or ')')).ToArray());
        if(value.StartsWith("00",StringComparison.Ordinal)) value="+"+value[2..];
        if(!value.StartsWith('+'))
        {
            if(length==9 && value.Length==10 && value[0]=='0') value=value[1..];
            if(value.Length==length) value="+"+prefix+value;
            else if(value.Length==prefix.Length+length && value.StartsWith(prefix,StringComparison.Ordinal)) value="+"+value;
        }
        if(value.Length!=1+prefix.Length+length || !value.StartsWith("+"+prefix,StringComparison.Ordinal) ||
            value[1+prefix.Length]=='0' || value[(1+prefix.Length)..].Any(c=>c is < '0' or > '9'))
            throw new ArgumentException(country=="KW"?"Enter valid Kuwait mobile details.":"Enter a valid mobile for the selected country.");
        return value;
    }
    private static string? Clean(string? value)=>string.IsNullOrWhiteSpace(value)?null:value.Trim();
    public static Dictionary<string,string?> Address(FreshCustomerForm form)
    {
        _=Dial(form.CountryCode);
        var address=new Dictionary<string,string?> {
            ["street"]=Clean(form.Street),["apartmentNumber"]=Clean(form.Apartment),["deliveryNotes"]=Clean(form.AddressNotes)
        };
        if(form.CountryCode=="KW")
        {
            address["area"]=Clean(form.Area); address["block"]=Clean(form.Block);
            address["plotHouse"]=Clean(form.House);
        }
        else
        {
            address["city"]=Clean(form.City); address["district"]=Clean(form.District);
            address["buildingNumber"]=Clean(form.House);
            address["postalCode"]=Clean(form.PostalCode) is string postal?Digits(postal):null;
            if(form.CountryCode=="SA")
            {
                address["buildingNumber"]=Clean(form.House) is string building?Digits(building):null;
                address["additionalNumber"]=Clean(form.AdditionalNumber) is string additional?Digits(additional):null;
                address["shortAddress"]=Clean(form.ShortAddress) is string shortAddress?Digits(shortAddress).ToUpperInvariant():null;
            }
            // Apply order-entry address requirements early at customer save.
            if(form.CountryCode!="OM" && new[]{"city","district","street","buildingNumber"}.Any(k=>address[k] is null))
                throw new ArgumentException("City, district, street and building are required.");
            if(form.CountryCode=="SA")
            {
                foreach(var (field,pattern) in new[]{("buildingNumber",@"\A[0-9]{4}\z"),("postalCode",@"\A[0-9]{5}\z"),
                    ("additionalNumber",@"\A[0-9]{4}\z"),("shortAddress",@"\A[A-Z]{4}[0-9]{4}\z")})
                    if(address[field] is not string value || !Regex.IsMatch(value,pattern))
                        throw new ArgumentException("Invalid or missing Saudi National Address field: "+field+".");
            }
        }
        return address;
    }
}

// Standard authenticated encryption; key is externally supplied, never stored in SQL or source.
// Envelope: version byte, 12-byte nonce, 16-byte tag, ciphertext. Dev only; rotation/recovery pending.
public sealed class FreshNationalIdProtector
{
    private readonly byte[]? key;
    public bool IsConfigured => key is not null;
    public static bool IsValidKey(string? keyHex) =>
        keyHex is { Length: 64 } && keyHex.All(Uri.IsHexDigit);

    public FreshNationalIdProtector(string? keyHex)
    {
        // Never substitute a new key or store National IDs unencrypted.
        // Invalid or missing configuration disables ID writes, not application startup.
        if (keyHex is not null && IsValidKey(keyHex))
            key = Convert.FromHexString(keyHex);
    }
    public byte[] Protect(string input)
    {
        if (key is null)
            throw new ArgumentException("National ID entry is unavailable until the existing encryption key is restored.");
        var data=Encoding.UTF8.GetBytes(FreshGccCustomerPolicy.Digits(input.Trim()));
        if(data.Length==0 || data.Length>256) throw new ArgumentException("National ID is required or too long.");
        try
        {
            var result=new byte[29+data.Length];
            result[0]=1;
            RandomNumberGenerator.Fill(result.AsSpan(1,12));
            using var aes=new AesGcm(key,16);
            aes.Encrypt(result.AsSpan(1,12),data,result.AsSpan(29),result.AsSpan(13,16),"IBDAA-OM-NationalID-v1"u8);
            return result;
        }
        finally { CryptographicOperations.ZeroMemory(data); }
    }
}
