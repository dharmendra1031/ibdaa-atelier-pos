using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.SqlClient;

namespace IbdaaAtelier.Web.Data.Fresh;
// Explicitly recorded on the measurement snapshot; null remains unknown for legacy orders.
public sealed record FreshBookingMeasurement(int Id,string Value,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] byte? Method=null);
public static class FreshMeasurementMethod
{
    public static string Label(byte? method,bool ar)=>method switch
    {
        1=>ar?"قياس الجسم":"Body measurement",
        2=>ar?"قياس الثوب مفروداً":"Flat garment measurement",
        null=>ar?"غير مسجلة":"Not recorded",
        _=>ar?"طريقة غير معروفة":"Unknown method"
    };
}
public sealed record FreshBookingMaterial(int MaterialId,decimal? QuantityPerPiece);
public sealed record FreshBookingLine(int ProductId,int Quantity,int? SizeId,int? ColourId,decimal QuotedPrice,FreshBookingMeasurement[] Measurements,[property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] int? TailorId=null,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] FreshBookingMaterial[]? Materials=null);
public sealed record FreshMixedBookingLine(string Kind,JsonElement Line);
public sealed record FreshBookingLineDate(int LineIndex,DateOnly DeliveryDate,int? TailorId=null,string? TailorName=null,string? TailorNameAr=null);
public sealed record FreshTailorCandidate(int LineIndex,int TailorId,string TailorName,string? TailorNameAr,DateOnly FirstWorkDate,int AvailableMinutes,int RequiredMinutes,DateOnly DeliveryDate);
public sealed record FreshBookingMaterialStock(int MaterialId,string Name,string? NameAr,string UnitCode,byte DecimalPlaces,decimal RequiredQuantity,decimal AvailableQuantity,decimal OutstandingQuantity=0,decimal UncommittedQuantity=0);
public sealed record FreshBookedOrder(long Id,string InvoiceNumber,DateOnly DeliveryDate,decimal GrandTotal,bool Replayed,string? Quote=null,FreshBookingLineDate[]? LineDates=null,decimal? Subtotal=null,decimal? ShippingCharge=null,FreshPaymentResult? Payment=null,bool AutomaticTailorAssignment=true,FreshTailorCandidate[]? TailorCandidates=null,FreshBookingMaterialStock[]? MaterialStock=null);
public sealed class FreshBookingQuoteException:Exception{}
public sealed class FreshBookingConflictException:Exception{}
public sealed partial class FreshProductService
{
    private static readonly JsonSerializerOptions BookingJson=new(JsonSerializerDefaults.Web){UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow};
    public async Task<FreshBookedOrder> BookWalkInAsync(FreshAuthIdentity actor,Guid key,long customer,string payload,CancellationToken ct,byte channel=1,byte fulfillment=1,string? websiteRef=null,string? area=null,string? block=null,string? street=null,string? house=null,string? notes=null,bool savedAddress=false,bool preview=false,string? confirmedQuote=null,FreshCheckoutPayment? payment=null,FreshCheckoutPayment? secondPayment=null,bool scheduleOnly=false,int? optionsLine=null,bool alteration=false,bool walkIn=false,string? walkInName=null,string? walkInMobile=null,bool mixed=false)
    {
        if(!CanBook(actor)||!FreshCustomerService.CanRead(actor))throw new UnauthorizedAccessException();
        if(key==Guid.Empty||customer<0||(customer==0)!=walkIn||string.IsNullOrWhiteSpace(payload)||payload.Length>65536)
            throw new ArgumentException("Invalid booking request.");
        walkInName=string.IsNullOrWhiteSpace(walkInName)?null:walkInName.Trim();
        walkInMobile=string.IsNullOrWhiteSpace(walkInMobile)?null:walkInMobile.Trim();
        if(!walkIn&&(walkInName is not null||walkInMobile is not null))throw new ArgumentException("Invalid walk-in details.");
        if(walkIn)
        {
            if(channel!=1||fulfillment!=1||savedAddress)throw new ArgumentException("Walk-in requires shop pickup.");
            if(walkInName?.Length>120)throw new ArgumentException("Walk-in name is too long.");
            if(walkInMobile is not null)walkInMobile=FreshCustomerService.NormalizeMobile("KW",walkInMobile);
            if(!preview&&payment is null)throw new ArgumentException("Walk-in requires full payment.");
        }
        if(optionsLine.HasValue&&(!scheduleOnly||optionsLine<0||optionsLine>19))throw new ArgumentException("Invalid tailor options request.");
        if(scheduleOnly&&(!preview||confirmedQuote is not null||payment is not null||secondPayment is not null))throw new ArgumentException("Schedule estimate is read-only.");
        if(scheduleOnly){websiteRef=area=block=street=house=notes=null;savedAddress=false;}
        if(payment is not null)
        {
            if(preview||payment.Key==key)throw new ArgumentException("Invalid checkout payment request.");
            payment=ValidateCheckoutPayment(actor,payment);
        }
        if(secondPayment is not null)
        {
            if(payment is null||secondPayment.Key==key||secondPayment.Key==payment.Key||secondPayment.Method==payment.Method)
                throw new ArgumentException("Split payment requires two different methods and request keys.");
            secondPayment=ValidateCheckoutPayment(actor,secondPayment);
        }
        websiteRef=websiteRef?.Trim();notes=notes?.Trim();
        if(string.IsNullOrEmpty(websiteRef))websiteRef=null;
        if(string.IsNullOrEmpty(notes))notes=null;
        if(channel is <1 or >3||fulfillment is <1 or >2||(!scheduleOnly&&(channel==3?websiteRef is null:websiteRef is not null))||websiteRef?.Length>100||websiteRef?.Any(c=>c<32||c>126)==true||notes?.Length>500)
            throw new ArgumentException("Invalid sales channel or website reference.");
        string? address=null;
        if(!scheduleOnly&&fulfillment==2&&!savedAddress)
        {
            var fields=new[]{area,block,street,house};
            if(fields.Any(x=>string.IsNullOrWhiteSpace(x)||x.Length>150))throw new ArgumentException("Shipping requires area, block, street and house.");
            address=JsonSerializer.Serialize(new{area=area!.Trim(),block=block!.Trim(),street=street!.Trim(),house=house!.Trim()},BookingJson);
            if(address.Length>4000)throw new ArgumentException("Address too long.");
        }
        if(mixed&&alteration)throw new ArgumentException("Invalid cart.");
        var canonical=ValidateCartPayload(actor,payload,alteration,mixed);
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
            cmd.Parameters.Add("@payload",SqlDbType.NVarChar,-1).Value=canonical;
            cmd.Parameters.Add("@channel",SqlDbType.TinyInt).Value=channel;
            cmd.Parameters.Add("@fulfillment",SqlDbType.TinyInt).Value=fulfillment;
            cmd.Parameters.Add("@webRef",SqlDbType.VarChar,100).Value=(object?)websiteRef??DBNull.Value;
            cmd.Parameters.Add("@address",SqlDbType.NVarChar,4000).Value=(object?)address??DBNull.Value;
            cmd.Parameters.Add("@notes",SqlDbType.NVarChar,500).Value=(object?)notes??DBNull.Value;
            cmd.Parameters.Add("@savedAddress",SqlDbType.Bit).Value=savedAddress;
            cmd.Parameters.Add("@preview",SqlDbType.Bit).Value=preview;
            cmd.Parameters.Add("@scheduleOnly",SqlDbType.Bit).Value=scheduleOnly;
            cmd.Parameters.Add("@alteration",SqlDbType.Bit).Value=alteration;
            cmd.Parameters.Add("@mixed",SqlDbType.Bit).Value=mixed;
            cmd.Parameters.Add("@walkIn",SqlDbType.Bit).Value=walkIn;
            cmd.Parameters.Add("@walkInName",SqlDbType.NVarChar,120).Value=(object?)walkInName??DBNull.Value;
            cmd.Parameters.Add("@walkInMobile",SqlDbType.VarChar,16).Value=(object?)walkInMobile??DBNull.Value;
            var paid=cmd.Parameters.Add("@walkInPaid",SqlDbType.Decimal);paid.Precision=18;paid.Scale=3;
            paid.Value=walkIn&&!preview?(object)((payment?.Amount??0)+(secondPayment?.Amount??0)):DBNull.Value;
            cmd.Parameters.Add("@optionsLine",SqlDbType.Int).Value=(object?)optionsLine??DBNull.Value;
            cmd.Parameters.Add("@confirmedQuote",SqlDbType.VarChar,64).Value=(object?)confirmedQuote??DBNull.Value;
            // Keep the delivery quote independent of payment, but bind committed booking retries to the exact payment.
            cmd.Parameters.Add("@checkoutHash",SqlDbType.Binary,32).Value=payment is null?DBNull.Value:
                (object)System.Security.Cryptography.SHA256.HashData((secondPayment is null?JsonSerializer.SerializeToUtf8Bytes(payment,BookingJson):JsonSerializer.SerializeToUtf8Bytes(new[]{payment,secondPayment},BookingJson)));
            FreshBookedOrder result;
            await using(var rd=await cmd.ExecuteReaderAsync(ct)){
                if(!await rd.ReadAsync(ct))throw new InvalidOperationException("Booking result unavailable.");
                result=new(rd.GetInt64(0),rd.GetString(1),DateOnly.FromDateTime(rd.GetDateTime(2)),rd.GetDecimal(3),rd.GetBoolean(4),preview?rd.GetString(5):null,preview?JsonSerializer.Deserialize<FreshBookingLineDate[]>(rd.GetString(6),BookingJson):null,preview?rd.GetDecimal(7):null,preview?rd.GetDecimal(8):null);
                if(preview)result=result with{AutomaticTailorAssignment=rd.GetBoolean(9),TailorCandidates=rd.IsDBNull(10)?[]:JsonSerializer.Deserialize<FreshTailorCandidate[]>(rd.GetString(10),BookingJson)??[],MaterialStock=rd.FieldCount>11&&!rd.IsDBNull(11)?JsonSerializer.Deserialize<FreshBookingMaterialStock[]>(rd.GetString(11),BookingJson)??[]:null};
            }
            if(walkIn&&!preview&&((payment?.Amount??0)+(secondPayment?.Amount??0)!=result.GrandTotal))throw new ArgumentException("Walk-in requires full payment.");
            if(payment is not null)
            {
                try
                {
                    result=result with{Payment=await CollectInTransactionAsync(conn,tx,actor,result.Id,payment,ct)};
                    if(secondPayment is not null)
                        result=result with{Payment=await CollectInTransactionAsync(conn,tx,actor,result.Id,secondPayment,ct)};
                }
                catch(FreshBookingConflictException) when(!result.Replayed)
                {throw new ArgumentException("Payment reference or request already used. Review payment details.");}
            }
            if(walkIn&&!preview&&result.Payment?.Outstanding!=0&&!result.Replayed)throw new ArgumentException("Walk-in requires full payment.");
            await tx.CommitAsync(ct);return result;
        }
        catch(SqlException ex) when(ex.Number==52507){throw new FreshBookingQuoteException();}
        catch(SqlException ex) when(ex.Number is 52502 or 54611){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number is 52503 or 54613 or 1205){throw new FreshBookingConflictException();}
        catch(SqlException ex) when(ex.Number is 52501 or 52504 or 52505 or 54612 or 54614)
        {
            // Only expose the known business-rule messages, never arbitrary SQL or infrastructure details.
            var reason=ex.Errors.Cast<SqlError>().FirstOrDefault(e=>e.Number==ex.Number)?.Message;
            var detail=reason switch
            {
                "Configure the working calendar first"=>"Configure and confirm the shop working calendar in Delivery Settings.",
                "Calendar format not supported"=>"Review the shop calendar and holidays in Delivery Settings.",
                "Calendar horizon exceeded"=>"Review the shop working calendar and delivery days.",
                "Walk-in customer is disabled"=>"Walk-in customer is disabled. Select a registered customer.",
                "Walk-in requires full payment"=>"Walk-in requires full payment.",
                "Walk-in requires shop pickup"=>"Walk-in requires shop pickup.",
                "Invalid walk-in mobile"=>"Enter valid Kuwait mobile details.",
                "Customer or active country unavailable"=>"Customer or country is unavailable. Select an active customer country.",
                "Country delivery days not configured"=>"Configure delivery days for the selected country.",
                "Alteration delivery policy not configured"=>"Configure Alteration delivery days and assignment in Admin Settings.",
                "Starting prices require authorized final price; fixed prices cannot change."=>"Review the fixed service price or obtain authorized final pricing.",
                "Country shipping charge not configured"=>"Configure the shipping charge for the selected country.",
                "GCC customer requires delivery shipping"=>"Select delivery / shipping for a GCC customer.",
                "GCC customer requires Website channel"=>"Customers outside Kuwait require the Website sales channel.",
                "Complete the GCC customer address first"=>"Complete the customer's GCC address in Customer Master.",
                "Saudi National Address invalid"=>"Correct the customer's Saudi National Address in Customer Master.",
                "Oman National ID required"=>"Oman customer National ID is missing.",
                "Kuwait shipping requires area, block, street and house"=>"Enter area, block, street and house in Delivery details.",
                "Manual tailor required"=>"Select a qualified tailor for every item before booking.",
                "Automatic assignment enabled"=>"Tailor assignment setting changed. Reload POS.",
                "Invalid order materials"=>"Review the required material quantities and units; reopen the item if its mapping changed.",
                "Required measurement missing"=>"Required measurement missing. Edit the item in the cart.",
                "Insufficient ready-made stock"=>"Insufficient ready-made stock for the selected size and colour. Review quantity.",
                "Product or price changed; reload cart"=>"Product or price changed. Edit the cart and confirm the updated price.",
                _=>ex.Number switch{52504=>"Working calendar or delivery policy not configured.",52505=>"No eligible tailor with available production capacity. Review tailor skills, working days and capacity.",_=>"Invalid product, price or measurement; review cart."}
            };
            throw new ArgumentException(detail);
        }
    }
    // The booking and draft paths share the same structural cart validation.
    private static string ValidateCartPayload(FreshAuthIdentity actor,string payload,bool alteration,bool mixed)
    {
        if(string.IsNullOrWhiteSpace(payload)||payload.Length>65536||alteration&&mixed)
            throw new ArgumentException("Invalid cart.");
        string canonical;
        if(alteration)
        {
            if(!IbdaaAtelier.Web.Data.Alteration.AlterationBookingService.CanBook(actor))throw new UnauthorizedAccessException();
            canonical=IbdaaAtelier.Web.Data.Alteration.AlterationBookingService.ValidateLines(payload);
        }
        else if(mixed)
        {
            if(!IbdaaAtelier.Web.Data.Alteration.AlterationBookingService.CanBook(actor))throw new UnauthorizedAccessException();
            FreshMixedBookingLine[] lines;
            try{lines=JsonSerializer.Deserialize<FreshMixedBookingLine[]>(payload,BookingJson)??[];}
            catch(JsonException){throw new ArgumentException("Invalid cart.");}
            if(lines.Length is <2 or >20||lines.Any(l=>l is null||l.Kind is not ("product" or "alteration")||l.Line.ValueKind!=JsonValueKind.Object)
                ||!lines.Any(l=>l.Kind=="product")||!lines.Any(l=>l.Kind=="alteration"))throw new ArgumentException("Invalid cart.");
            var normalized=new List<FreshMixedBookingLine>();
            foreach(var line in lines)
            {
                var one="["+line.Line.GetRawText()+"]";
                var valid=line.Kind=="product"?ValidateProductLines(one):IbdaaAtelier.Web.Data.Alteration.AlterationBookingService.ValidateLines(one);
                using var doc=JsonDocument.Parse(valid);
                normalized.Add(new(line.Kind,doc.RootElement[0].Clone()));
            }
            canonical=JsonSerializer.Serialize(normalized,BookingJson);
        }
        else canonical=ValidateProductLines(payload);
        return canonical;
    }
    private static string ValidateProductLines(string payload)
    {
        FreshBookingLine[] lines;
        try{lines=JsonSerializer.Deserialize<FreshBookingLine[]>(payload,BookingJson)??[];}
        catch(JsonException){throw new ArgumentException("Invalid cart.");}
        if(lines.Length is <1 or >20||lines.Any(l=>l is null||l.ProductId<=0||l.Quantity is <1 or >20||l.SizeId is <=0||l.ColourId is <=0||l.TailorId is <=0||
            l.QuotedPrice<=0||l.QuotedPrice>999999999999999.999m||decimal.Round(l.QuotedPrice,3)!=l.QuotedPrice||l.Measurements is null||l.Measurements.Length>200||
            l.Measurements.Any(m=>m is null||m.Id<=0||string.IsNullOrWhiteSpace(m.Value)||m.Value.Length>500||m.Method is not (null or 1 or 2))||l.Measurements.Select(m=>m.Id).Distinct().Count()!=l.Measurements.Length||
            (l.Materials is not null&&(l.Materials.Length>200||l.Materials.Any(m=>m is null||m.MaterialId<=0||m.QuantityPerPiece is null or <0 or >1000000||decimal.Round(m.QuantityPerPiece.Value,3)!=m.QuantityPerPiece.Value)||l.Materials.Select(m=>m.MaterialId).Distinct().Count()!=l.Materials.Length))))
            throw new ArgumentException("Invalid cart.");
        return JsonSerializer.Serialize(lines.Select(l=>l with{Measurements=l.Measurements.OrderBy(m=>m.Id).Select(m=>m with{Value=m.Value.Trim()}).ToArray(),Materials=l.Materials?.OrderBy(m=>m.MaterialId).ToArray()}).ToArray(),BookingJson);
        }

}
