using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using IbdaaAtelier.Web.Reports.DataSets;

namespace IbdaaAtelier.Web.Data.Fresh;

public sealed record FreshShipmentPage(long OrderId,string Invoice,string Customer,string Mobile,string Country,string Address,decimal ShippingCharge,decimal Outstanding,byte OrderStatus,bool AllReady,long? ShipmentId,string? Tracking,string? Reference,decimal? Weight,int? Pieces,decimal? Cost,byte? Status,string? Version);
public sealed record FreshReceiptLine(string Name,string NameAr,string Size,string Colour,int Quantity,decimal UnitPrice,decimal Total)
{
    public string SizeAr {get;init;}="";
    public string ColourAr {get;init;}="";
}
public sealed record FreshReceiptPayment(long Id,byte Kind,byte Method,decimal Amount,DateTime At,decimal? Tendered,decimal? Change,bool IsCollectionReversal=false)
{
    public decimal SignedAmount=>Kind==2||IsCollectionReversal?-Amount:Amount;
}
public sealed record FreshReceipt(string Invoice,string Customer,string CustomerAr,string Mobile,DateTime Created,DateTime Due,decimal Subtotal,decimal Discount,decimal Shipping,decimal Total,byte Status,IReadOnlyList<FreshReceiptLine> Lines,IReadOnlyList<FreshReceiptPayment> Payments)
{
    public FreshReceiptBrand Brand {get;init;}=FreshReceiptBrand.Default;
    public string SalesChannel {get;init;}="";
    public string CashierName {get;init;}="";
    public string CashierNameAr {get;init;}="";
    public string VisitArea {get;init;}="";
    public string TailorNames {get;init;}="";
    public string TailorNamesAr {get;init;}="";
    public decimal Refunded=>Payments.Where(p=>p.Kind==2).Sum(p=>p.Amount);
    public decimal Received=>Payments.Sum(p=>p.SignedAmount);
    public decimal Outstanding=>Status==7?0:Math.Max(0,Total-Received);
    public static string Money(decimal x)=>x.ToString("0.000",CultureInfo.InvariantCulture);
    public static string Method(byte method)=>method switch {1=>"Cash / نقداً",2=>"KNET",3=>"Card / بطاقة",4=>"WAMD",5=>"Bank transfer / تحويل بنكي",6=>"Other / أخرى",_=>"Unknown / غير معروف"};
    public string PaymentStatus=>Status==7?"CANCELLED / ملغى":Outstanding==0?"PAID / مدفوع":Received<=0?"UNPAID / غير مدفوع":"PARTIALLY PAID / مدفوع جزئياً";
    public InvoiceDataSet Prepare(string schema,byte[]? logo=null,string? logoMime=null)
    {
        var data=new InvoiceDataSet(schema);
        var header=data.Header.NewRow();
        header["OrderNumber"]=Invoice;header["OrderDate"]=Created.AddHours(3).ToString("dd-MM-yyyy HH:mm",CultureInfo.InvariantCulture);
        header["DeliveryDate"]=Due.ToString("dd-MM-yyyy",CultureInfo.InvariantCulture);
        header["BusinessName"]=Brand.Name;header["BusinessNameAr"]=Brand.NameAr;
        header["ShopAddress"]=Brand.Address;header["ShopAddressAr"]=Brand.AddressAr;header["ShopMobile"]=Brand.Mobile;header["ShopEmail"]=Brand.Email;header["ReceiptFooter"]=Brand.Footer;header["LogoMime"]="";
        header["CustomerName"]=Customer;header["CustomerNameAr"]=CustomerAr;header["CustomerMobile"]=Mobile;
        header["Total"]=Money(Total);header["Paid"]=Money(Received);header["Refunded"]=Money(Refunded);header["Balance"]=Money(Outstanding);header["PaymentStatus"]=PaymentStatus;
        header["SalesChannel"]=SalesChannel;header["CashierName"]=CashierName;
        header["Location"]=Brand.Address;header["VisitArea"]=VisitArea;header["TailorNames"]=TailorNames;
        header["CashierNameAr"]=string.IsNullOrWhiteSpace(CashierNameAr)?CashierName:CashierNameAr;
        header["TailorNamesAr"]=string.IsNullOrWhiteSpace(TailorNamesAr)?TailorNames:TailorNamesAr;
        header["NetSubtotal"]=Money(Total-Shipping);header["ShippingCharge"]=Money(Shipping);
        var methods=Payments.Where(p=>p.Kind is 1 or 4).Select(p=>Method(p.Method).Split(" / ")[0]).Distinct().ToArray();
        header["ReceiptPaymentMethod"]=methods.Length==0?"Not recorded":string.Join(" / ",methods);
        var methodsAr=Payments.Where(p=>p.Kind is 1 or 4).Select(p=>Method(p.Method).Split(" / ").Last()).Distinct().ToArray();
        header["ReceiptPaymentMethodAr"]=methodsAr.Length==0?"غير مسجل":string.Join(" / ",methodsAr);
        header["Website"]=Brand.Website;header["WhatsApp"]=Brand.WhatsApp;
        header["WebsiteQr"]=(object?)IbdaaAtelier.Web.Services.ReceiptWebsiteQr.Create(Brand.Website)??DBNull.Value;
        header["Logo"]=(object?)logo??DBNull.Value;header["LogoMime"]=logoMime??"";data.Header.Rows.Add(header);
        int n=0;
        foreach(var l in Lines)data.Lines.Rows.Add(++n,l.Name,l.NameAr,string.Join(" / ",new[]{l.Size,l.Colour}.Where(x=>x.Length>0)),l.Quantity,Money(l.UnitPrice),Money(l.Total),l.Size,l.Colour,"Item",string.IsNullOrWhiteSpace(l.SizeAr)?l.Size:l.SizeAr,string.IsNullOrWhiteSpace(l.ColourAr)?l.Colour:l.ColourAr);
        if(Discount>0)data.Lines.Rows.Add(++n,"Order discount","خصم الطلب","",1,Money(-Discount),Money(-Discount),"","","Discount","","");
        if(Shipping>0)data.Lines.Rows.Add(++n,"Delivery charge","رسوم التوصيل","",1,Money(Shipping),Money(Shipping),"","","Shipping","","");
        foreach(var p in Payments)data.Payments.Rows.Add(p.Id,(p.Kind==2?"REFUND ":p.Kind==4?"REVERSAL ":"")+Method(p.Method),Money(p.SignedAmount),p.At.AddHours(3).ToString("dd-MM-yyyy HH:mm",CultureInfo.InvariantCulture),p.Tendered is decimal tender?Money(tender):"",p.Change is decimal change?Money(change):"");
        return data;
    }
}

public sealed partial class FreshProductService
{
    public static bool CanShip(FreshAuthIdentity actor)=>CanCollect(actor)&&FreshAuthorization.Can(actor,FreshPermission.CreateShipment)&&FreshAuthorization.Can(actor,FreshPermission.ViewCustomerContact);
    public static bool CanPrintReceipt(FreshAuthIdentity actor)=>(actor.Role is FreshRole.Owner or FreshRole.Admin or FreshRole.Cashier)&&FreshAuthorization.Can(actor,FreshPermission.PrintCustomerReceipt)&&FreshAuthorization.Can(actor,FreshPermission.ViewPricesPayments)&&FreshAuthorization.Can(actor,FreshPermission.ViewCustomerContact);

    public async Task<FreshShipmentPage?> ShipmentAsync(FreshAuthIdentity actor,long order,CancellationToken ct)
    {
        if(!CanShip(actor))throw new UnauthorizedAccessException();
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshShipmentPage",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);cmd.Parameters.Add("@order",SqlDbType.BigInt).Value=order;
            FreshShipmentPage? page=null;
            await using(var r=await cmd.ExecuteReaderAsync(ct))
            {
                if(await r.ReadAsync(ct))page=new(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5),r.GetDecimal(6),r.GetDecimal(7),r.GetByte(8),r.GetBoolean(9),r.IsDBNull(10)?null:r.GetInt64(10),r.IsDBNull(11)?null:r.GetString(11),r.IsDBNull(12)?null:r.GetString(12),r.IsDBNull(13)?null:r.GetDecimal(13),r.IsDBNull(14)?null:r.GetInt32(14),r.IsDBNull(15)?null:r.GetDecimal(15),r.IsDBNull(16)?null:r.GetByte(16),r.IsDBNull(17)?null:Convert.ToHexString((byte[])r.GetValue(17)));
            }
            await tx.CommitAsync(ct);return page;
        }
        catch(SqlException ex) when(ex.Number==53601){throw new UnauthorizedAccessException();}
    }

    public async Task RecordShipmentAsync(FreshAuthIdentity actor,long order,Guid key,string? reference,string? tracking,decimal? weight,int? pieces,decimal? cost,CancellationToken ct)
    {
        reference=reference?.Trim().ToUpperInvariant();tracking=tracking?.Trim().ToUpperInvariant();
        static bool Ref(string? s)=>s is {Length:>=1 and <=100}&&s.All(c=>c is >=(char)33 and <=(char)126);
        if(order<=0||key==Guid.Empty||!Ref(reference)||!Ref(tracking)||weight is null||weight<=0||weight>999999.999m||decimal.Round(weight.Value,3)!=weight||pieces is null||pieces<=0||cost is null||cost<0||cost>999999999999999.999m||decimal.Round(cost.Value,3)!=cost)throw new ArgumentException("Invalid carrier details.");
        await WriteShipmentAsync(actor,order,"dbo.FreshRecordShipment",cmd=>{
            cmd.Parameters.Add("@key",SqlDbType.UniqueIdentifier).Value=key;
            cmd.Parameters.Add("@reference",SqlDbType.VarChar,100).Value=reference!;
            cmd.Parameters.Add("@tracking",SqlDbType.VarChar,100).Value=tracking!;
            var w=cmd.Parameters.Add("@weight",SqlDbType.Decimal);w.Precision=9;w.Scale=3;w.Value=weight.Value;
            cmd.Parameters.Add("@pieces",SqlDbType.Int).Value=pieces.Value;
            var c=cmd.Parameters.Add("@cost",SqlDbType.Decimal);c.Precision=18;c.Scale=3;c.Value=cost.Value;
        },ct);
    }

    public async Task SetShipmentStatusAsync(FreshAuthIdentity actor,long order,string? expected,byte next,string? reason,CancellationToken ct)
    {
        reason=reason?.Trim();
        if(order<=0||expected is not {Length:16}||!expected.All(Uri.IsHexDigit)||next is not (4 or 6 or 7 or 8)||string.IsNullOrWhiteSpace(reason)||reason.Length>300)throw new ArgumentException("Invalid carrier status.");
        await WriteShipmentAsync(actor,order,"dbo.FreshShipmentStatus",cmd=>{
            cmd.Parameters.Add("@expected",SqlDbType.Binary,8).Value=Convert.FromHexString(expected);
            cmd.Parameters.Add("@next",SqlDbType.TinyInt).Value=next;
            cmd.Parameters.Add("@reason",SqlDbType.NVarChar,300).Value=reason;
        },ct);
    }

    private async Task WriteShipmentAsync(FreshAuthIdentity actor,long order,string proc,Action<SqlCommand> fill,CancellationToken ct)
    {
        if(!CanShip(actor))throw new UnauthorizedAccessException();
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand(proc,conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);cmd.Parameters.Add("@order",SqlDbType.BigInt).Value=order;fill(cmd);
            await cmd.ExecuteNonQueryAsync(ct);await tx.CommitAsync(ct);
        }
        catch(SqlException ex) when(ex.Number==53601){throw new UnauthorizedAccessException();}
        catch(SqlException ex) when(ex.Number is 53603 or 2601 or 2627 or 1205){throw new FreshBookingConflictException();}
        catch(SqlException ex) when(ex.Number==53602){throw new ArgumentException("Invalid shipment details.");}
    }

    public async Task<FreshReceipt?> ReceiptAsync(FreshAuthIdentity actor,long order,CancellationToken ct)
    {
        if(!CanPrintReceipt(actor))throw new UnauthorizedAccessException();
        await using var conn=new SqlConnection(cs);await conn.OpenAsync(ct);
        await using var tx=(SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        try
        {
            await using var cmd=new SqlCommand("dbo.FreshCustomerReceipt",conn,tx){CommandType=CommandType.StoredProcedure};
            Id(cmd,"@actor",actor.UserId);Id(cmd,"@version",actor.AuthVersion);cmd.Parameters.Add("@order",SqlDbType.BigInt).Value=order;
            FreshReceipt? receipt=null;
            var lines=new List<FreshReceiptLine>();var payments=new List<FreshReceiptPayment>();
            await using(var r=await cmd.ExecuteReaderAsync(ct))
            {
                if(await r.ReadAsync(ct))
                {
                    receipt=new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetDateTime(4),r.GetDateTime(5),r.GetDecimal(6),r.GetDecimal(7),r.GetDecimal(8),r.GetDecimal(9),r.GetByte(10),lines,payments){Brand=FreshReceiptBrand.Read(r,11) with {Website=r.GetString(24),WhatsApp=r.GetString(25),LogoName=r.GetString(26)},SalesChannel=r.GetString(18),CashierName=r.GetString(19),VisitArea=r.GetString(20),TailorNames=r.GetString(21),CashierNameAr=r.GetString(22),TailorNamesAr=r.GetString(23)};
                    await r.NextResultAsync(ct);
                    while(await r.ReadAsync(ct))lines.Add(new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetInt32(4),r.GetDecimal(5),r.GetDecimal(6)){SizeAr=r.GetString(7),ColourAr=r.GetString(8)});
                    await r.NextResultAsync(ct);
                    while(await r.ReadAsync(ct))payments.Add(new(r.GetInt64(0),r.GetByte(1),r.GetByte(2),r.GetDecimal(3),r.GetDateTime(4),r.IsDBNull(5)?null:r.GetDecimal(5),r.IsDBNull(6)?null:r.GetDecimal(6),r.FieldCount>=8&&r.GetBoolean(7)));
                }
            }
            await tx.CommitAsync(ct);return receipt;
        }
        catch(SqlException ex) when(ex.Number==53601){throw new UnauthorizedAccessException();}
    }
}
