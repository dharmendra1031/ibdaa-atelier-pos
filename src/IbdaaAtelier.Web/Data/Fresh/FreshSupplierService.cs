using System.ComponentModel.DataAnnotations;
using System.Data;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed class FreshSupplierForm
{
    public int? Id { get; set; }
    public string? Code { get; set; }
    public string? Version { get; set; }
    [Required,StringLength(120)] public string Name { get; set; } = "";
    [StringLength(120)] public string? NameAr { get; set; }
    [Range(1,3)] public byte SupplierType { get; set; } = 1;
    [Required,StringLength(2)] public string CountryCode { get; set; } = "KW";
    [StringLength(100)] public string? City { get; set; }
    [StringLength(120)] public string? ContactPerson { get; set; }
    [StringLength(24)] public string? Mobile { get; set; }
    [StringLength(254),EmailAddress] public string? Email { get; set; }
    [StringLength(500)] public string? Address { get; set; }
    [Required,StringLength(3)] public string DefaultCurrency { get; set; } = "KWD";
    [Range(0,365)] public short CreditDays { get; set; }
    [StringLength(500)] public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
}
public sealed record FreshSupplierPage(string? Search,bool? Active,IReadOnlyList<FreshSupplierForm> Rows,int? NextBefore);
public sealed class FreshSupplierConflictException : Exception { }
public sealed class FreshSupplierDuplicateException : Exception { }

public sealed class FreshSupplierService
{
    private readonly string cs;
    public FreshSupplierService(string connectionString)
    {
        FreshSqlConnection.Validate(connectionString);
        cs=connectionString;
    }
    public static bool CanManage(FreshAuthIdentity actor)=>FreshProductService.CanManage(actor);
    public static readonly IReadOnlyList<string> CountryCodes=Array.AsReadOnly(new[]{"KW","MA","SA","AE","BH","QA","OM","IN"});
    public static readonly IReadOnlyList<string> CurrencyCodes=Array.AsReadOnly(new[]{"KWD","MAD","SAR","AED","BHD","QAR","OMR","INR","USD","EUR"});
    public static string CountryLabel(string code,bool ar)=>code switch
    {
        "KW"=>ar?"الكويت":"Kuwait","MA"=>ar?"المغرب":"Morocco","SA"=>ar?"السعودية":"Saudi Arabia",
        "AE"=>ar?"الإمارات":"UAE","BH"=>ar?"البحرين":"Bahrain","QA"=>ar?"قطر":"Qatar",
        "OM"=>ar?"عمان":"Oman","IN"=>ar?"الهند":"India",_=>code
    };
    public static string TypeLabel(byte type,bool ar)=>type switch{1=>ar?"مورد":"Supplier",2=>ar?"وسيط":"Agent",3=>ar?"مورد ووسيط":"Both",_=>"—"};
    private static void Param(SqlCommand cmd,string name,SqlDbType type,int size,object? value)
        =>cmd.Parameters.Add(name,type,size).Value=value??DBNull.Value;
    private static void Value(SqlCommand cmd,string name,SqlDbType type,object? value)
        =>cmd.Parameters.Add(name,type).Value=value??DBNull.Value;
    private static string? Clean(string? s)=>string.IsNullOrWhiteSpace(s)?null:s.Trim();
    private static void Actor(SqlCommand cmd,FreshAuthIdentity actor)
    {
        Value(cmd,"@actor",SqlDbType.Int,actor.UserId);
        Value(cmd,"@version",SqlDbType.Int,actor.AuthVersion);
    }
    private static void Guard(FreshAuthIdentity actor)
    {
        if(!CanManage(actor))throw new UnauthorizedAccessException();
    }
    public async Task<FreshSupplierPage> SearchAsync(FreshAuthIdentity actor,string? search,bool? active,int? before,CancellationToken ct)
    {
        search=Clean(search);
        if(search?.Length>100||before is <=0)throw new ArgumentException("Invalid search.");
        var rows=await ReadAsync(actor,null,search,active,before,ct);
        return new(search,active,rows.Take(25).ToArray(),rows.Count>25?rows[24].Id:null);
    }
    public async Task<FreshSupplierForm?> GetAsync(FreshAuthIdentity actor,int id,CancellationToken ct)
    {
        if(id<=0)throw new ArgumentException("Invalid supplier.");
        return (await ReadAsync(actor,id,null,null,null,ct)).SingleOrDefault();
    }
    private async Task<List<FreshSupplierForm>> ReadAsync(FreshAuthIdentity actor,int? id,string? search,bool? active,int? before,CancellationToken ct)
    {
        Guard(actor);
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await using var cmd=new SqlCommand("dbo.FreshSuppliers",conn,tx){CommandType=CommandType.StoredProcedure};
        Actor(cmd,actor);Value(cmd,"@id",SqlDbType.Int,id);Param(cmd,"@search",SqlDbType.NVarChar,100,search);
        Value(cmd,"@active",SqlDbType.Bit,active);Value(cmd,"@before",SqlDbType.Int,before);
        try
        {
            var rows=new List<FreshSupplierForm>();
            await using(var r=await cmd.ExecuteReaderAsync(ct))
            {
                while(await r.ReadAsync(ct))
                {
                    string? Text(int i)=>r.IsDBNull(i)?null:r.GetString(i);
                    rows.Add(new(){Id=r.GetInt32(0),Code=r.GetString(1),Name=r.GetString(2),NameAr=Text(3),
                        SupplierType=r.GetByte(4),CountryCode=r.GetString(5),City=Text(6),ContactPerson=Text(7),Mobile=Text(8),
                        Email=Text(9),Address=Text(10),DefaultCurrency=r.GetString(11),CreditDays=r.GetInt16(12),Notes=Text(13),
                        IsActive=r.GetBoolean(14),Version=Convert.ToHexString(r.GetFieldValue<byte[]>(15))});
                }
            }
            await tx.CommitAsync(ct);return rows;
        }
        catch(SqlException e) when(e.Number==53931){throw new UnauthorizedAccessException();}
        catch(SqlException e) when(e.Number==53932){throw new ArgumentException("Invalid supplier filter.");}
    }
    public async Task<int> SaveAsync(FreshAuthIdentity actor,FreshSupplierForm form,CancellationToken ct)
    {
        Guard(actor);
        form.Name=Clean(form.Name)??"";
        form.NameAr=Clean(form.NameAr);form.City=Clean(form.City);form.ContactPerson=Clean(form.ContactPerson);
        form.Mobile=Clean(form.Mobile)?.Replace(" ","").Replace("-","");
        form.Email=Clean(form.Email);form.Address=Clean(form.Address);form.Notes=Clean(form.Notes);
        Validator.ValidateObject(form,new ValidationContext(form),true);
        if(!CountryCodes.Contains(form.CountryCode)||!CurrencyCodes.Contains(form.DefaultCurrency)||form.Id is <=0
            ||(form.Id.HasValue?(form.Version is null||form.Version.Length!=16||!form.Version.All(Uri.IsHexDigit)):!string.IsNullOrEmpty(form.Version)))
            throw new ArgumentException("Invalid supplier details.");
        if(form.Mobile is string phone&&!System.Text.RegularExpressions.Regex.IsMatch(phone,@"^\+[1-9][0-9]{6,14}$"))
            throw new ArgumentException("Enter an international mobile number beginning with +.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(ct);
        await using var cmd=new SqlCommand("dbo.FreshSaveSupplier",conn,tx){CommandType=CommandType.StoredProcedure};
        Actor(cmd,actor);Value(cmd,"@id",SqlDbType.Int,form.Id);
        Param(cmd,"@expected",SqlDbType.Binary,8,form.Id.HasValue?Convert.FromHexString(form.Version!):null);
        Param(cmd,"@name",SqlDbType.NVarChar,120,form.Name);Param(cmd,"@nameAr",SqlDbType.NVarChar,120,form.NameAr);
        Value(cmd,"@type",SqlDbType.TinyInt,form.SupplierType);Param(cmd,"@country",SqlDbType.Char,2,form.CountryCode);
        Param(cmd,"@city",SqlDbType.NVarChar,100,form.City);Param(cmd,"@contact",SqlDbType.NVarChar,120,form.ContactPerson);
        Param(cmd,"@mobile",SqlDbType.VarChar,16,form.Mobile);Param(cmd,"@email",SqlDbType.NVarChar,254,form.Email);
        Param(cmd,"@address",SqlDbType.NVarChar,500,form.Address);Param(cmd,"@currency",SqlDbType.Char,3,form.DefaultCurrency);
        Value(cmd,"@creditDays",SqlDbType.SmallInt,form.CreditDays);Param(cmd,"@notes",SqlDbType.NVarChar,500,form.Notes);
        Value(cmd,"@active",SqlDbType.Bit,form.IsActive);
        try
        {
            var id=(int)(await cmd.ExecuteScalarAsync(ct))!;
            await tx.CommitAsync(ct);return id;
        }
        catch(SqlException e) when(e.Number==53931){throw new UnauthorizedAccessException();}
        catch(SqlException e) when(e.Number==53932){throw new ArgumentException("Invalid supplier details.");}
        catch(SqlException e) when(e.Number==53933){throw new FreshSupplierConflictException();}
        catch(SqlException e) when(e.Number is 53934 or 2601 or 2627){throw new FreshSupplierDuplicateException();}
    }
}
