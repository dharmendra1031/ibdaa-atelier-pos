using System.Data;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed record MaterialMappingProduct(int Id,string Code,string Name,string NameAr,bool Active);
public sealed record MaterialMappingRow(int Id,string Code,string Name,string? NameAr,string? Colour,byte Unit,bool MaterialActive,decimal? Quantity,bool? Active,string? Version);
public sealed record MaterialMappingPage(int? Product,IReadOnlyList<MaterialMappingProduct> Products,IReadOnlyList<MaterialMappingRow> Materials);

public sealed partial class FreshProductService
{
    public async Task<MaterialMappingPage> ProductMaterialsAsync(FreshAuthIdentity actor,int? product,CancellationToken ct)
    {
        if(!CanManageMaterials(actor))throw new UnauthorizedAccessException();
        if(product is <=0)throw new ArgumentException("Invalid product.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshProductMaterials",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);Id(cmd,"@product",product);
            var products=new List<MaterialMappingProduct>();var materials=new List<MaterialMappingRow>();
            await using(var rd=await cmd.ExecuteReaderAsync(ct))
            {
                while(await rd.ReadAsync(ct))products.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),rd.GetString(3),rd.GetBoolean(4)));
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))materials.Add(new(rd.GetInt32(0),rd.GetString(1),rd.GetString(2),MasterNullable(rd,3),MasterNullable(rd,4),rd.GetByte(5),rd.GetBoolean(6),rd.IsDBNull(7)?null:rd.GetDecimal(7),rd.IsDBNull(8)?null:rd.GetBoolean(8),rd.IsDBNull(9)?null:Convert.ToHexString(rd.GetFieldValue<byte[]>(9))));
            }
            await tx.CommitAsync(ct);return new(product,products,materials);
        }
        catch(SqlException ex) when(ex.Number==53402){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==53401){throw new ArgumentException("Invalid tailoring product.");}
    }

    public async Task SaveProductMaterialAsync(FreshAuthIdentity actor,int product,int material,decimal qty,bool active,string? expected,CancellationToken ct)
    {
        if(!CanManageMaterials(actor))throw new UnauthorizedAccessException();
        if(product<=0||material<=0||qty<=0||!ValidMoney(qty)||expected is not null&&(expected.Length!=16||!expected.All(Uri.IsHexDigit)))
            throw new ArgumentException("Invalid material mapping.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshSaveProductMaterial",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);Id(cmd,"@product",product);Id(cmd,"@material",material);
            MasterDecimal(cmd,"@qty",qty);MasterParam(cmd,"@active",SqlDbType.Bit,1,active);
            MasterParam(cmd,"@expected",SqlDbType.VarBinary,8,expected is null?null:Convert.FromHexString(expected));
            await cmd.ExecuteNonQueryAsync(ct);await tx.CommitAsync(ct);
        }
        catch(SqlException ex) when(ex.Number==53402){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==53401){throw new ArgumentException("Invalid material or quantity.");}
        catch(SqlException ex) when(ex.Number is 53403 or 2601 or 2627 or 1205){throw new FreshProductConflictException();}
    }
}
