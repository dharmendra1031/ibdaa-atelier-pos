using System.Data;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed partial class FreshProductService
{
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

}
