using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed record FreshReceiptBrand(string Name,string NameAr,string Address,string AddressAr,string Mobile,string Email,string Footer)
{
    public static FreshReceiptBrand Default {get;}=new("IBDAA Atelier","إبداع أتيليه","","","","","");
    public string Website {get;init;}="https://ibdaaatelier.com";
    public string WhatsApp {get;init;}="+96598713551";
    public string LogoName {get;init;}="";
    public FreshReceiptBrand Normalize()=>new(Name.Trim(),NameAr.Trim(),Address.Trim(),AddressAr.Trim(),Mobile.Trim(),Email.Trim(),Footer.Trim()){Website=Website.Trim(),WhatsApp=WhatsApp.Trim().Replace(" ",""),LogoName=LogoName};
    public static bool IsValidWebsite(string website)=>website.Length==0||(website.Length<=200&&website.StartsWith("https://",StringComparison.Ordinal)&&!website.Any(char.IsWhiteSpace)&&Uri.TryCreate(website,UriKind.Absolute,out var uri)&&uri.Scheme==Uri.UriSchemeHttps&&uri.HostNameType==UriHostNameType.Dns&&uri.UserInfo.Length==0);
    private bool ValidWhatsApp=>WhatsApp.Length==0||(WhatsApp.Length is >=8 and <=16&&WhatsApp[0]=='+'&&WhatsApp[1] is >= '1' and <= '9'&&WhatsApp.Skip(1).All(char.IsAsciiDigit));
    public bool Valid=>Name.Length is >=1 and <=150 && NameAr.Length is >=1 and <=150 && Address.Length<=500 && AddressAr.Length<=500 && Mobile.Length<=25 && Email.Length<=150 && Footer.Length<=500 && IsValidWebsite(Website) && ValidWhatsApp && (LogoName.Length==0||IbdaaAtelier.Web.Services.ProductImageFiles.ValidStoredName(LogoName,"logo")&&(LogoName.EndsWith(".png",StringComparison.Ordinal)||LogoName.EndsWith(".jpg",StringComparison.Ordinal))) && (Email.Length==0||new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(Email));
    public static FreshReceiptBrand Read(SqlDataReader r,int i)=>new(r.GetString(i),r.GetString(i+1),r.GetString(i+2),r.GetString(i+3),r.GetString(i+4),r.GetString(i+5),r.GetString(i+6));
}
public sealed record FreshShopSetupPage(string StoreCode,string Version,bool CalendarConfirmed,FreshReceiptBrand Brand)
{
    public int[] PaymentMethods {get;init;}=[1,2,3,4,5,6];
    public bool AutomaticTailorAssignment {get;init;}=true;
    public bool AllowWalkInCustomer {get;init;}
}

public sealed partial class FreshProductService
{
    private static readonly string[] PaymentMethodKeys=["cash","knet","card","wamd","bankTransfer","other"];
    private static int[] ReadPaymentMethods(string json)
    {
        using var doc=JsonDocument.Parse(json);
        return Enumerable.Range(1,6).Where(i=>!doc.RootElement.TryGetProperty(PaymentMethodKeys[i-1],out var enabled)||enabled.ValueKind==JsonValueKind.True).ToArray();
    }
    public async Task<int[]> EnabledPaymentMethodsAsync(FreshAuthIdentity actor,CancellationToken ct)
    {
        if(!CanCollect(actor)&&!CanManageSettings(actor))throw new UnauthorizedAccessException();
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await using var cmd=new SqlCommand("dbo.FreshShopSetup",conn,tx){CommandType=CommandType.StoredProcedure};
        Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
        cmd.Parameters.Add("@operation",SqlDbType.TinyInt).Value=7;
        try
        {
            var json=(string?)await cmd.ExecuteScalarAsync(ct)??throw new ArgumentException("Shop settings missing.");
            var methods=ReadPaymentMethods(json);
            await tx.CommitAsync(ct);return methods;
        }
        catch(SqlException ex) when(ex.Number==52902){throw new UnauthorizedAccessException();}
    }
    public async Task<bool> AutomaticTailorAssignmentAsync(FreshAuthIdentity actor,CancellationToken ct)=>(await PosSettingsAsync(actor,ct)).Automatic;
    public async Task<(bool Automatic,bool AllowWalkIn)> PosSettingsAsync(FreshAuthIdentity actor,CancellationToken ct)
    {
        if(!CanBook(actor)||!FreshCustomerService.CanRead(actor))throw new UnauthorizedAccessException();
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await using var cmd=new SqlCommand("dbo.FreshShopSetup",conn,tx){CommandType=CommandType.StoredProcedure};
        Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
        cmd.Parameters.Add("@operation",SqlDbType.TinyInt).Value=9;
        try
        {
            bool automatic,allowWalkIn;
            await using(var rd=await cmd.ExecuteReaderAsync(ct))
            {
                if(!await rd.ReadAsync(ct))throw new ArgumentException("Shop settings missing.");
                automatic=rd.GetBoolean(0);allowWalkIn=rd.GetBoolean(1);
            }
            await tx.CommitAsync(ct);return (automatic,allowWalkIn);
        }
        catch(SqlException ex) when(ex.Number==52902){throw new UnauthorizedAccessException();}
    }
    public async Task<FreshShopSetupPage?> ShopSetupAsync(FreshAuthIdentity actor,byte operation,string? expected,string? store,CancellationToken ct,FreshReceiptBrand? brand=null,int[]? paymentMethods=null,bool? automaticTailorAssignment=null,bool? allowWalkInCustomer=null)
    {
        if(!CanManageSettings(actor))throw new UnauthorizedAccessException();
        static bool ValidCode(string? value)=>value is {Length:>=1 and <=20}&&value.All(c=>char.IsAsciiLetterUpper(c)||char.IsAsciiDigit(c)||c is '_' or '-');
        store=store?.Trim().ToUpperInvariant();
        brand=brand?.Normalize();
        if(operation is not (0 or 1 or 5 or 6 or 8 or 10)||(operation==10&&allowWalkInCustomer is null)||(operation==8&&automaticTailorAssignment is null)||(operation==6&&(paymentMethods is null||paymentMethods.Any(x=>x is <1 or >6)||paymentMethods.Distinct().Count()!=paymentMethods.Length))||(operation==5&&(brand is null||!brand.Valid))||(operation!=0&&(expected is null||expected.Length!=16||!expected.All(Uri.IsHexDigit)))||
           (operation==1&&!ValidCode(store)))
            throw new ArgumentException("Invalid shop configuration.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try{
            await using var cmd=new SqlCommand("dbo.FreshShopSetup",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
            cmd.Parameters.Add("@operation",SqlDbType.TinyInt).Value=operation;
            cmd.Parameters.Add("@expected",SqlDbType.VarBinary,8).Value=operation==0?DBNull.Value:(object)Convert.FromHexString(expected!);
            cmd.Parameters.Add("@store",SqlDbType.VarChar,20).Value=(object?)store??DBNull.Value;
            cmd.Parameters.Add("@brand",SqlDbType.NVarChar,-1).Value=brand is null?DBNull.Value:(object)System.Text.Json.JsonSerializer.Serialize(new {name=brand.Name,nameAr=brand.NameAr,address=brand.Address,addressAr=brand.AddressAr,mobile=brand.Mobile,email=brand.Email,footer=brand.Footer,website=brand.Website,whatsApp=brand.WhatsApp,logoName=brand.LogoName});
            if(operation==6)cmd.Parameters.Add("@paymentMethods",SqlDbType.NVarChar,-1).Value=JsonSerializer.Serialize(
                PaymentMethodKeys.Select((key,i)=>new{key,enabled=paymentMethods!.Contains(i+1)}).ToDictionary(x=>x.key,x=>x.enabled));
            if(operation==8)cmd.Parameters.Add("@automaticTailorAssignment",SqlDbType.Bit).Value=automaticTailorAssignment!.Value;
            if(operation==10)cmd.Parameters.Add("@allowWalkInCustomer",SqlDbType.Bit).Value=allowWalkInCustomer!.Value;
            FreshShopSetupPage? result=null;
            if(operation==0){
                await using var rd=await cmd.ExecuteReaderAsync(ct);
                if(!await rd.ReadAsync(ct))throw new ArgumentException("Shop settings missing.");
                var code=rd.GetString(0);var version=Convert.ToHexString(rd.GetFieldValue<byte[]>(1));var confirmed=rd.GetBoolean(2);
                var receiptBrand=FreshReceiptBrand.Read(rd,3) with {Website=rd.GetString(13),WhatsApp=rd.GetString(14),LogoName=rd.GetString(15)};
                result=new(code,version,confirmed,receiptBrand){PaymentMethods=ReadPaymentMethods(rd.GetString(10)),AutomaticTailorAssignment=rd.GetBoolean(11),AllowWalkInCustomer=rd.GetBoolean(12)};
            }else await cmd.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);return result;
        }
        catch(SqlException ex) when(ex.Number==52902){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==52903){throw new FreshProductConflictException();}
        catch(SqlException ex) when(ex.Number==52901){throw new ArgumentException("Invalid shop setup or calendar.");}
    }
}
