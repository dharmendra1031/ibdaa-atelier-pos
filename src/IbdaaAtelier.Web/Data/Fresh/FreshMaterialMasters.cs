using System.Data;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed record MaterialMasterRow(int Id,string Code,string Name,string? NameAr,byte Type,byte Unit,string? Colour,string? ColourAr,string? Specifications,decimal Threshold,bool Active,string Version);
public sealed record SupplierMasterRow(int Id,string Code,string Name,string? NameAr,string Country,byte Type,string? Contact,string? Phone,string? Email,string? Address,bool Active,string Version);
public sealed record MaterialMasterPage(IReadOnlyList<MaterialMasterRow> Rows,MaterialMasterRow? Selected);
public sealed record SupplierMasterPage(IReadOnlyList<SupplierMasterRow> Rows,SupplierMasterRow? Selected);

public sealed partial class FreshProductService
{
    public static bool CanManageMaterials(FreshAuthIdentity actor)=>actor.Role==FreshRole.Owner&&FreshAuthorization.Can(actor,FreshPermission.ManageCatalog);
    public static bool CanManagePurchases(FreshAuthIdentity actor)=>CanManageMaterials(actor)&&FreshAuthorization.CanViewMaterialCost(actor);
    private static string? MasterText(string? value,int max)
    {
        value=value?.Trim();
        if(value?.Length>max)throw new ArgumentException("Field too long.");
        return string.IsNullOrEmpty(value)?null:value;
    }
    private static byte[]? MasterVersion(byte operation,int? id,string? expected)
    {
        if(operation>2||operation==1&&id.HasValue||operation==2&&(id is null or <=0||expected is null||expected.Length!=16||!expected.All(Uri.IsHexDigit)))
            throw new ArgumentException("Invalid master request.");
        return operation==2?Convert.FromHexString(expected!):null;
    }
    private static void MasterIdentity(string? code,string? name)
    {
        if(string.IsNullOrWhiteSpace(name)||string.IsNullOrWhiteSpace(code)||code.Length>30||
           code.Any(x=>!(x is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-')))
            throw new ArgumentException("Enter a name and unique uppercase code.");
    }
    private static void MasterParam(SqlCommand cmd,string name,SqlDbType type,int size,object? value)
        =>cmd.Parameters.Add(name,type,size).Value=value??DBNull.Value;
    private static void MasterDecimal(SqlCommand cmd,string name,decimal? value)
    {
        var p=cmd.Parameters.Add(name,SqlDbType.Decimal);p.Precision=18;p.Scale=3;p.Value=(object?)value??DBNull.Value;
    }
    private static string? MasterNullable(SqlDataReader rd,int i)=>rd.IsDBNull(i)?null:rd.GetString(i);
    private static bool ValidMoney(decimal v)=>v>=0&&v<=999999999999999.999m&&decimal.Round(v,3)==v;

    public async Task<MaterialMasterPage?> MaterialMasterAsync(FreshAuthIdentity actor,byte operation,int? id,string? expected,string? code,string? name,string? nameAr,byte? type,byte? unit,string? colour,string? colourAr,string? spec,decimal? threshold,bool? active,CancellationToken ct)
    {
        if(!CanManageMaterials(actor))throw new UnauthorizedAccessException();
        var rv=MasterVersion(operation,id,expected);
        code=MasterText(code,30);name=MasterText(name,150);nameAr=MasterText(nameAr,150);
        colour=MasterText(colour,100);colourAr=MasterText(colourAr,100);spec=MasterText(spec,500);
        if(operation!=0)
        {
            MasterIdentity(code,name);
            if(type is null or <1 or >2||unit is null or <1 or >3||type==1&&unit!=1||!threshold.HasValue||!ValidMoney(threshold.Value)||unit!=1&&decimal.Truncate(threshold.Value)!=threshold.Value||active is null)
                throw new ArgumentException("Invalid material type, unit or threshold.");
        }
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshMaterialMaster",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);Id(cmd,"@id",id);
            MasterParam(cmd,"@operation",SqlDbType.TinyInt,1,operation);MasterParam(cmd,"@expected",SqlDbType.VarBinary,8,rv);
            MasterParam(cmd,"@code",SqlDbType.VarChar,30,code);MasterParam(cmd,"@name",SqlDbType.NVarChar,150,name);MasterParam(cmd,"@nameAr",SqlDbType.NVarChar,150,nameAr);
            MasterParam(cmd,"@type",SqlDbType.TinyInt,1,type);MasterParam(cmd,"@unit",SqlDbType.TinyInt,1,unit);
            MasterParam(cmd,"@colour",SqlDbType.NVarChar,100,colour);MasterParam(cmd,"@colourAr",SqlDbType.NVarChar,100,colourAr);MasterParam(cmd,"@spec",SqlDbType.NVarChar,500,spec);
            MasterDecimal(cmd,"@threshold",threshold);MasterParam(cmd,"@active",SqlDbType.Bit,1,active);
            MaterialMasterPage? result=null;
            if(operation==0)
            {
                var rows=new List<MaterialMasterRow>();
                await using var rd=await cmd.ExecuteReaderAsync(ct);
                while(await rd.ReadAsync(ct))rows.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),MasterNullable(rd,3),rd.GetByte(4),rd.GetByte(5),MasterNullable(rd,6),MasterNullable(rd,7),MasterNullable(rd,8),rd.GetDecimal(9),rd.GetBoolean(10),Convert.ToHexString(rd.GetFieldValue<byte[]>(11))));
                result=new(rows,rows.FirstOrDefault(r=>r.Id==id));
            }
            else await cmd.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);return result;
        }
        catch(SqlException ex) when(ex.Number==53102){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number is 53103 or 2601 or 2627 or 1205){throw new FreshProductConflictException();}
        catch(SqlException ex) when(ex.Number==53101){throw new ArgumentException("Invalid material fields.");}
    }

    public async Task<SupplierMasterPage?> SupplierMasterAsync(FreshAuthIdentity actor,byte operation,int? id,string? expected,string? code,string? name,string? nameAr,string? country,byte? type,string? contact,string? phone,string? email,string? address,bool? active,CancellationToken ct)
    {
        if(!CanManageMaterials(actor))throw new UnauthorizedAccessException();
        var rv=MasterVersion(operation,id,expected);
        code=MasterText(code,30);name=MasterText(name,150);nameAr=MasterText(nameAr,150);
        country=MasterText(country,2);contact=MasterText(contact,120);phone=MasterText(phone,40);email=MasterText(email,150);address=MasterText(address,500);
        if(operation!=0)
        {
            MasterIdentity(code,name);
            if(country is not ("MA" or "KW" or "SA")||type is null or <1 or >3||active is null)
                throw new ArgumentException("Invalid source country or party type.");
        }
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshMaterialSupplier",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);Id(cmd,"@id",id);
            MasterParam(cmd,"@operation",SqlDbType.TinyInt,1,operation);MasterParam(cmd,"@expected",SqlDbType.VarBinary,8,rv);
            MasterParam(cmd,"@code",SqlDbType.VarChar,30,code);MasterParam(cmd,"@name",SqlDbType.NVarChar,150,name);MasterParam(cmd,"@nameAr",SqlDbType.NVarChar,150,nameAr);
            MasterParam(cmd,"@country",SqlDbType.Char,2,country);MasterParam(cmd,"@type",SqlDbType.TinyInt,1,type);
            MasterParam(cmd,"@contact",SqlDbType.NVarChar,120,contact);MasterParam(cmd,"@phone",SqlDbType.NVarChar,40,phone);MasterParam(cmd,"@email",SqlDbType.NVarChar,150,email);MasterParam(cmd,"@address",SqlDbType.NVarChar,500,address);
            MasterParam(cmd,"@active",SqlDbType.Bit,1,active);
            SupplierMasterPage? result=null;
            if(operation==0)
            {
                var rows=new List<SupplierMasterRow>();
                await using var rd=await cmd.ExecuteReaderAsync(ct);
                while(await rd.ReadAsync(ct))rows.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),MasterNullable(rd,3),rd.GetString(4),rd.GetByte(5),MasterNullable(rd,6),MasterNullable(rd,7),MasterNullable(rd,8),MasterNullable(rd,9),rd.GetBoolean(10),Convert.ToHexString(rd.GetFieldValue<byte[]>(11))));
                result=new(rows,rows.FirstOrDefault(r=>r.Id==id));
            }
            else await cmd.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);return result;
        }
        catch(SqlException ex) when(ex.Number==53102){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number is 53103 or 2601 or 2627 or 1205){throw new FreshProductConflictException();}
        catch(SqlException ex) when(ex.Number==53101){throw new ArgumentException("Invalid supplier fields.");}
    }
}
