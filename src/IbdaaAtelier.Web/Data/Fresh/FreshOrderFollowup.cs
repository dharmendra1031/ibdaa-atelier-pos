using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed record FreshReportTailor(int Id,string Name,string NameAr);
public sealed record FreshOrderFollowupRow(string Invoice,string Customer,string CustomerAr,string Garment,string GarmentAr,
    int Quantity,byte Channel,string Tailor,string TailorAr,byte Stage,DateTime Due,byte Alert);
public sealed record FreshOrderFollowupPage(DateTime From,DateTime To,byte? Stage,byte? Channel,int? Tailor,
    IReadOnlyList<FreshReportTailor> Tailors,IReadOnlyList<FreshOrderFollowupRow> Rows,bool Truncated)
{
    public static string ChannelLabel(byte v,bool ar)=>v switch{1=>ar?"المحل":"Shop",2=>ar?"زيارة منزلية":"Home Visit",3=>ar?"الموقع":"Website",_=>"—"};
    public static string StageLabel(byte v,bool ar)=>v switch{1=>ar?"جديد":"New",2=>ar?"مستلم":"Received",
        3=>ar?"قيد الخياطة":"In tailoring",4=>ar?"بانتظار الفحص":"Ready for QC",5=>ar?"جاهز":"Ready",
        6=>ar?"تم الشحن":"Shipped",7=>ar?"قيد النقل":"In transit",8=>ar?"تم التسليم":"Delivered",9=>ar?"ملغى":"Cancelled",_=>"—"};
    public static string AlertLabel(byte v,bool ar)=>v switch{1=>ar?"متأخر":"Late",2=>ar?"قريب الاستحقاق":"Due soon",
        3=>ar?"في الموعد":"On time",4=>ar?"تم التسليم":"Delivered",5=>ar?"ملغى":"Cancelled",_=>"—"};
    public static string DateText(DateTime d)=>d.ToString("dd-MM-yyyy",CultureInfo.InvariantCulture);
}

public sealed partial class FreshProductService
{
    public static bool CanViewOrderFollowup(FreshAuthIdentity actor)=>
        (actor.Role is FreshRole.Owner or FreshRole.Admin)&&FreshAuthorization.Can(actor,FreshPermission.ViewAllOrders)
        &&FreshAuthorization.Can(actor,FreshPermission.ViewOperationalReports);

    public async Task<FreshOrderFollowupPage> OrderFollowupAsync(FreshAuthIdentity actor,DateTime? from,DateTime? to,
        byte? stage,byte? channel,int? tailor,CancellationToken ct)
    {
        if(!CanViewOrderFollowup(actor))throw new UnauthorizedAccessException();
        var end=to?.Date??DateTime.UtcNow.AddHours(3).Date;
        var start=from?.Date??(end.Year>=1900?end.AddDays(-29):end);
        if(start.Year<1900||end.Year>9998||start>end||(end-start).TotalDays>365||
           stage is <1 or >9||channel is <1 or >3||tailor is <=0)throw new ArgumentException("Invalid report filters.");
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshOrderFollowupReport",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);
            cmd.Parameters.Add("@from",SqlDbType.Date).Value=start;
            cmd.Parameters.Add("@to",SqlDbType.Date).Value=end;
            cmd.Parameters.Add("@stage",SqlDbType.TinyInt).Value=(object?)stage??DBNull.Value;
            cmd.Parameters.Add("@channel",SqlDbType.TinyInt).Value=(object?)channel??DBNull.Value;
            Id(cmd,"@tailor",tailor);
            var rows=new List<FreshOrderFollowupRow>();var tailors=new List<FreshReportTailor>();
            await using(var r=await cmd.ExecuteReaderAsync(ct))
            {
                while(await r.ReadAsync(ct))rows.Add(new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),
                    r.GetInt32(5),r.GetByte(6),r.GetString(7),r.GetString(8),r.GetByte(9),r.GetDateTime(10),r.GetByte(11)));
                await r.NextResultAsync(ct);
                while(await r.ReadAsync(ct))tailors.Add(new(r.GetInt32(0),r.GetString(1),r.GetString(2)));
            }
            await tx.CommitAsync(ct);
            return new(start,end,stage,channel,tailor,tailors,rows.Take(1000).ToArray(),rows.Count>1000);
        }
        catch(SqlException ex) when(ex.Number==53921){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number==53922){throw new ArgumentException("Invalid report filters.");}
    }
}
