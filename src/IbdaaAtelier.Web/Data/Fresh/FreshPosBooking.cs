using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;
public sealed record FreshBookingMeasurement(int Id,string Value);
public sealed record FreshBookingMaterial(int? MaterialId,string? CustomerFabric,decimal Quantity);
public sealed record FreshBookingLine(int ProductId,int Quantity,int? SizeId,int? ColourId,decimal QuotedPrice,FreshBookingMeasurement[] Measurements,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] FreshBookingMaterial[]? Materials=null);
public sealed record FreshBookedOrder(long Id,string InvoiceNumber,DateOnly DeliveryDate,decimal GrandTotal,bool Replayed);
public sealed class FreshBookingConflictException:Exception{}
public sealed partial class FreshProductService
{
    private static readonly JsonSerializerOptions BookingJson=new(JsonSerializerDefaults.Web){UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow};
    public async Task<FreshBookedOrder> BookWalkInAsync(FreshAuthIdentity actor,Guid key,long customer,string? terminal,string payload,CancellationToken ct)
    {
        if(!CanBook(actor)||!FreshCustomerService.CanRead(actor))throw new UnauthorizedAccessException();
        if(key==Guid.Empty||customer<=0||string.IsNullOrWhiteSpace(terminal)||terminal.Length>20||string.IsNullOrWhiteSpace(payload)||payload.Length>65536)
            throw new ArgumentException("Invalid booking request.");
        FreshBookingLine[] lines;
        try{lines=JsonSerializer.Deserialize<FreshBookingLine[]>(payload,BookingJson)??[];}
        catch(JsonException){throw new ArgumentException("Invalid cart.");}
        if(lines.Length is <1 or >20||lines.Any(l=>l is null||l.ProductId<=0||l.Quantity is <1 or >20||l.SizeId is <=0||l.ColourId is <=0||
            l.QuotedPrice<=0||l.QuotedPrice>999999999999999.999m||decimal.Round(l.QuotedPrice,3)!=l.QuotedPrice||l.Measurements is null||l.Measurements.Length>200||
            l.Measurements.Any(m=>m is null||m.Id<=0||string.IsNullOrWhiteSpace(m.Value)||m.Value.Length>500)||l.Measurements.Select(m=>m.Id).Distinct().Count()!=l.Measurements.Length))
            throw new ArgumentException("Invalid cart.");
        foreach(var line in lines)
        {
            if(line.Materials is not { } materials)continue;
            if(materials.Length>50||materials.Any(m=>m is null||m.Quantity<=0||m.Quantity>999999999999999.999m||decimal.Round(m.Quantity,3)!=m.Quantity||m.MaterialId is <=0||(m.MaterialId.HasValue?m.CustomerFabric is not null:string.IsNullOrWhiteSpace(m.CustomerFabric)||m.CustomerFabric.Length>150))||materials.Select(m=>m.MaterialId).Distinct().Count()!=materials.Length)
                throw new ArgumentException("Invalid material plan.");
        }
        var canonical=JsonSerializer.Serialize(lines.Select(l=>l with{Measurements=l.Measurements.OrderBy(m=>m.Id).Select(m=>m with{Value=m.Value.Trim()}).ToArray(),Materials=l.Materials is {Length:>0}?l.Materials.OrderBy(m=>m.MaterialId).Select(m=>m with{CustomerFabric=m.CustomerFabric?.Trim()}).ToArray():null}).ToArray(),BookingJson);
        if(canonical.Length>65536)throw new ArgumentException("Cart exceeds size limit.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await CheckPos(conn,tx,actor,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshBookWalkIn",conn,tx){CommandType=CommandType.StoredProcedure,CommandTimeout=45};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
            cmd.Parameters.Add("@key",SqlDbType.UniqueIdentifier).Value=key;
            cmd.Parameters.Add("@customer",SqlDbType.BigInt).Value=customer;
            cmd.Parameters.Add("@terminalCode",SqlDbType.VarChar,20).Value=terminal;
            cmd.Parameters.Add("@payload",SqlDbType.NVarChar,-1).Value=canonical;
            FreshBookedOrder result;
            await using(var rd=await cmd.ExecuteReaderAsync(ct)){
                if(!await rd.ReadAsync(ct))throw new InvalidOperationException("Booking result unavailable.");
                result=new(rd.GetInt64(0),rd.GetString(1),DateOnly.FromDateTime(rd.GetDateTime(2)),rd.GetDecimal(3),rd.GetBoolean(4));
            }
            await tx.CommitAsync(ct);return result;
        }
        catch(SqlException ex) when(ex.Number==52502){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==52503){throw new FreshBookingConflictException();}
        catch(SqlException ex) when(ex.Number is 52501 or 52504 or 52505){throw new ArgumentException(ex.Number switch{52504=>"Shop/calendar/terminal or Kuwait pickup not ready.",52505=>"No available production capacity.",_=>"Invalid product, price or measurement; review cart."});}
    }
}
