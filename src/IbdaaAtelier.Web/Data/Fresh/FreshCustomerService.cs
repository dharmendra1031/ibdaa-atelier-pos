using System.Data;
using System.Text.Json;
using System.ComponentModel.DataAnnotations;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed class FreshCustomerForm
{
    [Required,StringLength(120)] public string Name {get;set;}="";
    [StringLength(120)] public string? NameAr {get;set;}
    [Required,StringLength(40)] public string Mobile {get;set;}="";
    [StringLength(40)] public string? AlternateMobile {get;set;}
    [StringLength(100)] public string? Area {get;set;}
    [StringLength(20)] public string? Block {get;set;}
    [StringLength(100)] public string? Street {get;set;}
    [StringLength(40)] public string? House {get;set;}
    [StringLength(40)] public string? Apartment {get;set;}
    [StringLength(250)] public string? AddressNotes {get;set;}
    [StringLength(500)] public string? Notes {get;set;}
}
public sealed record FreshCustomerRow(long Id,string Name,string? NameAr,string Mobile,string CountryCode);
public sealed record FreshCustomerPage(string Search,IReadOnlyList<FreshCustomerRow> Rows,long? NextBefore);
public sealed class FreshCustomerDuplicateException : Exception { }
public sealed class FreshCustomerService
{
    private readonly string cs;
    public FreshCustomerService(string connectionString)
    {
        var b=new SqlConnectionStringBuilder(connectionString);
        if(b.InitialCatalog!="IbdaaAtelier_Fresh_Dev" || b.IntegratedSecurity || b.UserID!="ibdaa_ci_customer")
            throw new InvalidOperationException("Isolated customer connection required.");
        cs=connectionString;
    }
    public static bool CanRead(FreshAuthIdentity a) =>
        (a.Role is FreshRole.Owner or FreshRole.Admin or FreshRole.Cashier) &&
        FreshAuthorization.Can(a,FreshPermission.ViewCustomerContact);
    public static bool CanCreate(FreshAuthIdentity a) => CanRead(a) &&
        (a.Role==FreshRole.Owner || FreshAuthorization.Can(a,FreshPermission.CreateOrder));
    // A shared lock on the actor is held through the operation, preventing permission revocation races.
    private static async Task Check(SqlConnection conn,SqlTransaction tx,FreshAuthIdentity actor,bool write,CancellationToken ct)
    {
        if(!(write?CanCreate(actor):CanRead(actor))) throw new UnauthorizedAccessException();
        await using var cmd=new SqlCommand("""
            SELECT UserName,Role,PermissionMask,GrantablePermissionMask,AuthVersion,IsActive,LockedUntilUtc
            FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@id;
            """,conn,tx);
        cmd.Parameters.Add("@id",SqlDbType.Int).Value=actor.UserId;
        await using var r=await cmd.ExecuteReaderAsync(ct);
        if(!await r.ReadAsync(ct) || !r.GetBoolean(5) || (!r.IsDBNull(6)&&r.GetDateTime(6)>DateTime.UtcNow) ||
            new FreshAuthIdentity(actor.UserId,r.GetString(0),(FreshRole)r.GetByte(1),
                (FreshPermission)r.GetInt64(2),(FreshPermission)r.GetInt64(3),r.GetInt32(4))!=actor)
            throw new UnauthorizedAccessException();
    }
    public static string NormalizeKuwaitMobile(string input)
    {
        var chars=new List<char>();
        foreach(var c in input.Trim())
        {
            if(c is ' ' or '-' or '(' or ')') continue;
            if(c is >= '\u0660' and <= '\u0669') chars.Add((char)('0'+c-'\u0660'));
            else if(c is >= '\u06f0' and <= '\u06f9') chars.Add((char)('0'+c-'\u06f0'));
            else chars.Add(c);
        }
        var value=new string(chars.ToArray());
        if(value.StartsWith("00965",StringComparison.Ordinal)) value="+"+value[2..];
        else if(value.Length==8) value="+965"+value;
        else if(value.Length==11 && value.StartsWith("965",StringComparison.Ordinal)) value="+"+value;
        if(value.Length!=12 || !value.StartsWith("+965",StringComparison.Ordinal) ||
            value[4..].Any(c=>c is < '0' or > '9') || value[4]=='0')
            throw new ArgumentException("Enter a Kuwait number with eight local digits.");
        return value;
    }
    private static string? Clean(string? s)=>string.IsNullOrWhiteSpace(s)?null:s.Trim();
    private static void Param(SqlCommand cmd,string name,SqlDbType type,int size,string? value) =>
        cmd.Parameters.Add(name,type,size).Value=(object?)value??DBNull.Value;
    public async Task<FreshCustomerPage> SearchAsync(FreshAuthIdentity actor,string? search,long? before,CancellationToken ct)
    {
        search=search?.Trim()??"";
        if(search.Length>100 || before is <=0) throw new ArgumentException("Invalid search.");
        string? phone=null;
        try{phone=NormalizeKuwaitMobile(search);}catch(ArgumentException){}
        var pattern=search.Replace("~","~~").Replace("%","~%").Replace("_","~_").Replace("[","~[")+"%";
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await Check(conn,tx,actor,false,ct);
        await using var cmd=new SqlCommand("""
            SELECT TOP(26) c.CustomerId,c.Name,c.NameAr,c.Mobile,k.CountryCode
            FROM dbo.Customers c JOIN dbo.Countries k ON k.CountryId=c.CountryId
            WHERE (@before IS NULL OR c.CustomerId<@before)
              AND (@search=N'' OR c.Mobile=@phone OR c.Name LIKE @pattern ESCAPE '~' OR c.NameAr LIKE @pattern ESCAPE '~')
            ORDER BY c.CustomerId DESC;
            """,conn,tx);
        cmd.Parameters.Add("@before",SqlDbType.BigInt).Value=(object?)before??DBNull.Value;
        Param(cmd,"@search",SqlDbType.NVarChar,100,search);
        Param(cmd,"@phone",SqlDbType.VarChar,16,phone);
        Param(cmd,"@pattern",SqlDbType.NVarChar,201,pattern);
        var rows=new List<FreshCustomerRow>();
        await using(var r=await cmd.ExecuteReaderAsync(ct))
            while(await r.ReadAsync(ct)) rows.Add(new(r.GetInt64(0),r.GetString(1),r.IsDBNull(2)?null:r.GetString(2),r.GetString(3),r.GetString(4)));
        await tx.CommitAsync(ct);
        var page=rows.Take(25).ToList();
        return new(search,page,rows.Count>25?page[^1].Id:null);
    }
    public async Task<long> CreateKuwaitAsync(FreshAuthIdentity actor,FreshCustomerForm f,CancellationToken ct)
    {
        Validator.ValidateObject(f,new ValidationContext(f),true);
        var name=Clean(f.Name)??throw new ArgumentException("Name is required.");
        var mobile=NormalizeKuwaitMobile(f.Mobile);
        var alt=Clean(f.AlternateMobile) is string a?NormalizeKuwaitMobile(a):null;
        if(alt==mobile) throw new ArgumentException("Alternate number must differ.");
        var address=new Dictionary<string,string? > {["area"]=Clean(f.Area),["block"]=Clean(f.Block),
            ["street"]=Clean(f.Street),["house"]=Clean(f.House),["apartment"]=Clean(f.Apartment),["notes"]=Clean(f.AddressNotes)};
        var json=address.Values.All(x=>x is null)?null:JsonSerializer.Serialize(address);
        if(json?.Length>4000) throw new ArgumentException("Address too long.");
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await Check(conn,tx,actor,true,ct);
        try
        {
            await using var cmd=new SqlCommand("""
                DECLARE @country tinyint=(SELECT CountryId FROM dbo.Countries WITH(HOLDLOCK) WHERE CountryCode='KW' AND IsActive=1);
                IF @country IS NULL THROW 52200,'Kuwait country unavailable',1;
                INSERT dbo.Customers(Name,NameAr,Mobile,AlternateMobile,CountryId,AddressJson,Notes)
                OUTPUT INSERTED.CustomerId
                VALUES(@name,@nameAr,@mobile,@alternate,@country,@address,@notes);
                """,conn,tx);
            Param(cmd,"@name",SqlDbType.NVarChar,120,name);
            Param(cmd,"@nameAr",SqlDbType.NVarChar,120,Clean(f.NameAr));
            Param(cmd,"@mobile",SqlDbType.VarChar,16,mobile);
            Param(cmd,"@alternate",SqlDbType.VarChar,16,alt);
            Param(cmd,"@address",SqlDbType.NVarChar,4000,json);
            Param(cmd,"@notes",SqlDbType.NVarChar,500,Clean(f.Notes));
            var id=(long)(await cmd.ExecuteScalarAsync(ct))!;
            await using var audit=new SqlCommand("""
                INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks)
                VALUES(@actor,108,3,@id,N'Customer.Create');
                """,conn,tx);
            audit.Parameters.Add("@actor",SqlDbType.Int).Value=actor.UserId;
            audit.Parameters.Add("@id",SqlDbType.BigInt).Value=id;
            await audit.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);
            return id;
        }
        catch(SqlException ex) when(ex.Number is 2601 or 2627) {throw new FreshCustomerDuplicateException();}
    }
}
