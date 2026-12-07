using System.Data;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;
public sealed record FreshCountryPolicy(byte Id,string Code,string Name,string NameAr,short Days,decimal? Shipping,string Version);
public sealed record FreshTerminalLabel(string Code,string Name);
public sealed record FreshDeliverySettingsPage(string StoreCode,byte Mask,string Holidays,string Version,bool Confirmed,IReadOnlyList<FreshCountryPolicy> Countries,IReadOnlyList<FreshTerminalLabel> Terminals,int AlertDays);
public sealed partial class FreshProductService
{
    public static bool CanManageSettings(FreshAuthIdentity actor)=>
        (actor.Role is FreshRole.Owner or FreshRole.Admin)&&FreshAuthorization.Can(actor,FreshPermission.ManageSettings);
    public async Task<FreshDeliverySettingsPage?> DeliverySettingsAsync(FreshAuthIdentity actor,byte operation,byte? country,string? expected,short? days,decimal? shipping,byte? mask,string? holidays,CancellationToken ct,byte? alertDays=null)
    {
        if(!CanManageSettings(actor))throw new UnauthorizedAccessException();
        if((operation==1&&(country is null||days is null||days<1||days>180||expected?.Length!=64||shipping is <0 or >999999999999999.999m||(shipping.HasValue&&decimal.Round(shipping.Value,3)!=shipping.Value)))||
           operation>3)throw new ArgumentException("Invalid delivery settings.");
        if(operation==2){
            if(mask is null||mask<1||mask>127)throw new ArgumentException("Invalid working-day mask.");
            if(expected is null||expected.Length!=16||!expected.All(Uri.IsHexDigit))throw new ArgumentException("Invalid calendar version; reload.");
            if(holidays is null||holidays.Length>4000)throw new ArgumentException("Invalid holiday list.");
            expected=expected.ToUpperInvariant();
        }
        if(operation==3&&(alertDays is null or >30||expected is null||expected.Length!=16||!expected.All(Uri.IsHexDigit)))throw new ArgumentException("Invalid delivery alert settings.");
        string? json=null;
        if(operation==2){
            var dates=holidays!.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
            if(dates.Length>180||dates.Distinct().Count()!=dates.Length||dates.Any(x=>!DateOnly.TryParseExact(x,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _)))throw new ArgumentException("Enter unique holiday dates as YYYY-MM-DD.");
            json=JsonSerializer.Serialize(dates.OrderBy(x=>x,StringComparer.Ordinal));
        }
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try{
            await using var cmd=new SqlCommand("dbo.FreshDeliverySettings",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
            cmd.Parameters.Add("@operation",SqlDbType.TinyInt).Value=operation;
            cmd.Parameters.Add("@country",SqlDbType.TinyInt).Value=(object?)country??DBNull.Value;
            cmd.Parameters.Add("@expected",SqlDbType.VarChar,64).Value=operation==1?(object?)expected??DBNull.Value:DBNull.Value;
            cmd.Parameters.Add("@calendarVersion",SqlDbType.VarBinary,8).Value=operation is 2 or 3?(object)Convert.FromHexString(expected!):DBNull.Value;
            cmd.Parameters.Add("@alertDays",SqlDbType.TinyInt).Value=(object?)alertDays??DBNull.Value;
            cmd.Parameters.Add("@days",SqlDbType.SmallInt).Value=(object?)days??DBNull.Value;
            var p=cmd.Parameters.Add("@shipping",SqlDbType.Decimal);p.Precision=18;p.Scale=3;p.Value=(object?)shipping??DBNull.Value;
            cmd.Parameters.Add("@mask",SqlDbType.TinyInt).Value=(object?)mask??DBNull.Value;
            cmd.Parameters.Add("@holidays",SqlDbType.NVarChar,4000).Value=(object?)json??DBNull.Value;
            FreshDeliverySettingsPage? result=null;
            if(operation==0){
                await using var rd=await cmd.ExecuteReaderAsync(ct);
                if(!await rd.ReadAsync(ct))throw new ArgumentException("Shop settings missing.");
                var store=rd.GetString(0);var work=rd.GetByte(1);
                var raw=rd.IsDBNull(2)?"[]":rd.GetString(2);string holidayText;
                try{holidayText=string.Join("\n",JsonSerializer.Deserialize<string[]>(raw)??[]);}
                catch(JsonException){throw new ArgumentException("Existing holiday format requires review.");}
                var version=Convert.ToHexString(rd.GetFieldValue<byte[]>(3));var confirmed=rd.GetBoolean(4);var alert=rd.GetInt32(5);
                var countries=new List<FreshCountryPolicy>();var terminals=new List<FreshTerminalLabel>();
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))countries.Add(new(rd.GetByte(0),rd.GetString(1),rd.GetString(2),rd.GetString(3),rd.GetInt16(4),rd.IsDBNull(5)?null:rd.GetDecimal(5),rd.GetString(6)));
                await rd.NextResultAsync(ct);
                while(await rd.ReadAsync(ct))terminals.Add(new(rd.GetString(0),rd.GetString(1)));
                result=new(store,work,holidayText,version,confirmed,countries,terminals,alert);
            }else await cmd.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);return result;
        }
        catch(SqlException ex) when(ex.Number==52802){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==52803){throw new FreshProductConflictException();}
        catch(SqlException ex) when(ex.Number==52801){throw new ArgumentException("Invalid delivery policy or calendar.");}
    }
}
