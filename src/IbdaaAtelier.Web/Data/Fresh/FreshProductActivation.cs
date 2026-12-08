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

    public async Task ActivateAsync(FreshAuthIdentity actor,int id,bool confirmed,CancellationToken ct)
    {
        if(id<=0||!confirmed)throw new ArgumentException("Invalid product status request.");
        await using var conn=new SqlConnection(cs);
        await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await Check(conn,tx,actor,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshActivateProduct",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@product",id);Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
            cmd.Parameters.Add("@confirmed",SqlDbType.Bit).Value=confirmed;
            await cmd.ExecuteScalarAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch(SqlException ex) when(ex.Number==52411){throw new ArgumentException("Check product name, price, measurements and production time.");}
        catch(SqlException ex) when(ex.Number==52412){throw new UnauthorizedAccessException();}
    }
}
