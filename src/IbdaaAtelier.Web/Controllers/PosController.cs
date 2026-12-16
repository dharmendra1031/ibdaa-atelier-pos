using IbdaaAtelier.Web.Data.Fresh;
using IbdaaAtelier.Web.Models.Booking;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace IbdaaAtelier.Web.Controllers;
[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class PosController(FreshProductService products):Controller
{
    private FreshAuthIdentity? ReadCatalogueActor()=>FreshHttpSession.Read(User) is {} actor&&FreshProductService.CanBook(actor)?actor:null;
    private FreshAuthIdentity? ReadBookingActor()=>ReadCatalogueActor() is {} actor&&FreshCustomerService.CanRead(actor)?actor:null;

    [HttpGet("/sales-catalogue")]
    public async Task<IActionResult> Index(string? search,int? before,CancellationToken ct,int? categoryId=null)
    {
        var actor=ReadCatalogueActor();
        if(actor is null)return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest();
        try{ViewData["Search"]=search;ViewData["CategoryId"]=categoryId;ViewData["Categories"]=await products.PosCategoriesAsync(actor,ct);return View(await products.PosSearchAsync(actor,search,before,ct,categoryId));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest();}
    }
    [HttpGet("/pos/item")]
    public async Task<IActionResult> Item(int id,int? sizeId,CancellationToken ct)
    {
        var actor=ReadCatalogueActor();
        if(actor is null)return StatusCode(403);
        if(!ModelState.IsValid||id<=0||sizeId is <=0)return BadRequest();
        try{var item=await products.PosItemAsync(actor,id,sizeId,ct);return item is null?NotFound():View(item);}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest();}
    }

    [HttpGet("/pos")]
    public async Task<IActionResult> Booking(CancellationToken ct,int? productId=null)
    {
        var actor=ReadBookingActor();
        if(actor is null)return StatusCode(403);
        if(!ModelState.IsValid||productId is <=0)return BadRequest();
        ViewData["ProductId"]=productId;
        try{var settings=await products.PosSettingsAsync(actor,ct);ViewData["AutomaticTailorAssignment"]=settings.Automatic;ViewData["AllowWalkInCustomer"]=settings.AllowWalkIn;ViewData["PaymentMethods"]=FreshProductService.CanCollect(actor)?await products.EnabledPaymentMethodsAsync(actor,ct):Array.Empty<int>();return View(Guid.NewGuid());}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }
    // Drafts are unsubmitted inputs only. Every checkout uses the normal booking engine.
    [HttpGet("/pos/draft")]
    public async Task<IActionResult> ReadDraft([FromServices] FreshCustomerService customers,CancellationToken ct)
    {
        var actor=ReadBookingActor();
        if(actor is null)return StatusCode(403);
        try
        {
            var draft=await products.ReadPosDraftAsync(actor,ct);
            if(draft is null)return Json(new{draft=(FreshPosDraft?)null});
            FreshCustomerRow? customer=null;
            if(!draft.Data.WalkIn)
                customer=(await customers.SearchAsync(actor,null,null,ct,draft.Data.Channel==3?null:"KW",true,draft.Data.CustomerId)).Rows.SingleOrDefault();
            return Json(new{draft,customer});
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshPosDraftConflictException){return Conflict();}
    }
    [HttpPost("/pos/draft"),ValidateAntiForgeryToken,RequestSizeLimit(1048576)]
    public async Task<IActionResult> SaveDraft(Guid? revision,string? draft,CancellationToken ct)
    {
        var actor=ReadBookingActor();
        if(actor is null)return StatusCode(403);
        if(!ModelState.IsValid||string.IsNullOrWhiteSpace(draft)||draft.Length>131072)return BadRequest();
        try
        {
            var input=System.Text.Json.JsonSerializer.Deserialize<FreshPosDraftInput>(draft,new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web){UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow});
            if(input is null)return BadRequest();
            var saved=await products.SavePosDraftAsync(actor,revision,input,ct);
            return Json(new{saved.Revision,saved.ExpiresAtUtc});
        }
        catch(System.Text.Json.JsonException){return BadRequest();}
        catch(ArgumentException){return BadRequest();}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshPosDraftConflictException){return Conflict();}
    }
    [HttpPost("/pos/draft/discard"),ValidateAntiForgeryToken]
    public async Task<IActionResult> DiscardDraft(Guid revision,CancellationToken ct)
    {
        var actor=ReadBookingActor();
        if(actor is null)return StatusCode(403);
        if(!ModelState.IsValid||revision==Guid.Empty)return BadRequest();
        try{await products.DeletePosDraftAsync(actor,revision,ct);return NoContent();}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshPosDraftConflictException){return Conflict();}
    }

    [HttpGet("/pos/booking-customers")]
    public async Task<IActionResult> BookingCustomers(string? search,[FromServices] FreshCustomerService customers,CancellationToken ct,byte channel=1)
    {
        var actor=ReadBookingActor();
        if(actor is null)return StatusCode(403);
        if(!ModelState.IsValid||string.IsNullOrWhiteSpace(search)||search.Length>100||channel is <1 or >3)return BadRequest();
        try{return Json((await customers.SearchAsync(actor,search,null,ct,channel==3?null:"KW",includeKuwaitAddress:true)).Rows);}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest();}
    }
    [HttpGet("/pos/booking-products")]
    public async Task<IActionResult> BookingProducts(string? search,CancellationToken ct,int? before=null,int? categoryId=null,string? mode=null)
    {
        var actor=ReadCatalogueActor();
        if(actor is null)return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest();
        try{return Json(await products.PosSearchAsync(actor,search,before,ct,categoryId,mode));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest();}
    }
    // Read-only service catalogue for the common POS integration.
    [HttpGet("/pos/booking-alterations")]
    public async Task<IActionResult> BookingAlterations([FromServices] IbdaaAtelier.Web.Data.Alteration.AlterationBookingService alterations,CancellationToken ct,bool includePolicy=false)
    {
        var actor=ReadBookingActor();
        if(actor is null||!IbdaaAtelier.Web.Data.Alteration.AlterationBookingService.CanBook(actor))return StatusCode(403);
        try
        {
            var catalogue=await alterations.PosCatalogueAsync(actor,ct);
            return includePolicy?Json(new{services=catalogue.Services,automatic=catalogue.Automatic}):Json(catalogue.Services);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpGet("/pos/alteration-photo")]
    public async Task<IActionResult> AlterationPhoto(int id,[FromServices] IbdaaAtelier.Web.Data.Alteration.AlterationBookingService alterations,[FromServices] IConfiguration configuration,CancellationToken ct)
    {
        var actor=ReadBookingActor();
        if(actor is null||!IbdaaAtelier.Web.Data.Alteration.AlterationBookingService.CanBook(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0)return BadRequest();
        try
        {
            var name=await alterations.ImageNameAsync(actor,id,ct);
            var image=IbdaaAtelier.Web.Services.ProductImageFiles.ResolveStored(configuration["FreshAuth:ImageDirectory"],name,"alteration");
            if(image is null)return NotFound();
            return RevalidatedPhoto(image.Value.Path,image.Value.ContentType);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpGet("/pos/booking-categories")]
    public async Task<IActionResult> BookingCategories(CancellationToken ct)
    {
        var actor=ReadCatalogueActor();
        if(actor is null)return StatusCode(403);
        try{return Json(await products.PosCategoriesAsync(actor,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpGet("/pos/product-photo")]
    public async Task<IActionResult> ProductPhoto(int id,int imageId,[FromServices] IConfiguration configuration,CancellationToken ct)
    {
        var actor=ReadCatalogueActor();
        if(actor is null)return StatusCode(403);
        if(!ModelState.IsValid||id<=0||imageId<=0)return BadRequest();
        try
        {
            var image=await products.PosImageAsync(actor,id,imageId,ct);
            var root=configuration["FreshAuth:ImageDirectory"];
            if(image?.LocalName is not string name||string.IsNullOrWhiteSpace(root)||!System.IO.Path.IsPathFullyQualified(root))return NotFound();
            var path=System.IO.Path.Combine(root,name);var file=new FileInfo(path);
            if(!file.Exists||file.Length<=0||file.Length>25L*1024*1024||file.LinkTarget is not null)return NotFound();
            return RevalidatedPhoto(path,image.ContentType);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    // Only successfully authorized catalogue photos may be stored privately.
    // Every use must revalidate through the existing action and SQL permissions.
    // Use an ETag-only stream result: a date-only validator could miss an image
    // replacement within the same second on the stable alteration-photo URL.
    private IActionResult RevalidatedPhoto(string path,string contentType)
    {
        FileStream stream;
        try
        {
            stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete,65536,
                FileOptions.Asynchronous|FileOptions.SequentialScan);
        }
        catch(FileNotFoundException){return NotFound();}
        catch(DirectoryNotFoundException){return NotFound();}
        try
        {
            // Uploads use unique immutable names; metadata also detects ordinary
            // external file changes without reading the whole image to hash it.
            var version=System.IO.Path.GetFileName(path)+"|"+stream.Length+"|"+System.IO.File.GetLastWriteTimeUtc(path).Ticks;
            var hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(version)));
            var result=new FileStreamResult(stream,contentType)
            {
                EntityTag=new Microsoft.Net.Http.Headers.EntityTagHeaderValue("\""+hash+"\"",isWeak:true)
            };
            Response.Headers["X-Content-Type-Options"]="nosniff";
            Response.Headers["Cache-Control"]="private, no-cache, max-age=0, must-revalidate";
            Response.Headers.Append("Vary","Cookie");
            return result;
        }
        catch{stream.Dispose();throw;}
    }
    [HttpGet("/pos/booking-item")]
    public async Task<IActionResult> BookingItem(int id,int? sizeId,CancellationToken ct,bool autoSize=false)
    {
        var actor=ReadCatalogueActor();
        if(actor is null)return StatusCode(403);
        if(!ModelState.IsValid||id<=0||sizeId is <=0)return BadRequest();
        try{var item=await products.PosItemAsync(actor,id,sizeId,ct,autoSize);return item is null?NotFound():Json(item);}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException ex){return BadRequest(new{error=ex.Message=="Product measurement choices are invalid. Review Product Master."?"measurement-choices":"invalid-product"});}
    }
    [HttpPost("/pos/import-website-pdf"),ValidateAntiForgeryToken,RequestSizeLimit(15000000),RequestFormLimits(MultipartBodyLengthLimit=14000000)]
    public async Task<IActionResult> ImportWebsitePdf(IFormFile? pdf,CancellationToken ct)
    {
        var actor=ReadBookingActor();
        if(actor is null)return StatusCode(403);
        if(pdf is null||pdf.Length is <=0 or >12000000||!string.Equals(System.IO.Path.GetExtension(pdf.FileName),".pdf",StringComparison.OrdinalIgnoreCase))
            return BadRequest(new{error="file"});
        try
        {
            using var buffer=new MemoryStream();
            await pdf.CopyToAsync(buffer,ct);
            return Json(IbdaaAtelier.Web.Services.WebsiteInvoicePdf.Read(buffer.ToArray(),ct));
        }
        catch(FormatException ex) when(ex.Message is "reference" or "sections" or "customer" or "address" or "country" or "items" or "price" or "measurements" or "totals" or "format")
        {return BadRequest(new{error=ex.Message});}
        catch(Exception ex) when(ex is not OperationCanceledException and not OutOfMemoryException)
        {return BadRequest(new{error="pdf-read"});}
    }
    [HttpPost("/pos/book"),ValidateAntiForgeryToken,RequestSizeLimit(200000),RequestFormLimits(ValueLengthLimit=65536)]
    public async Task<IActionResult> Book([Bind(Prefix="")] BookingRequest request,CancellationToken ct)
    {
        var actor=ReadBookingActor();
        if(actor is null)return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest("Invalid booking.");
        if(request.PaymentMethod==0&&(request.PaymentKey.HasValue||request.PaymentAmount.HasValue||request.PaymentTendered.HasValue||!string.IsNullOrWhiteSpace(request.PaymentReference))||
           request.PaymentMethod!=0&&(request.PaymentKey is null||request.PaymentAmount is null))return BadRequest("Invalid checkout payment.");
        var payment=request.PaymentMethod==0?null:new FreshCheckoutPayment(request.PaymentKey!.Value,request.PaymentAmount!.Value,request.PaymentMethod,request.PaymentTendered,request.PaymentReference);
        if(request.SecondMethod==0&&(request.SecondKey.HasValue||request.SecondAmount.HasValue||request.SecondTendered.HasValue||!string.IsNullOrWhiteSpace(request.SecondReference))||
           request.SecondMethod!=0&&(payment is null||request.SecondKey is null||request.SecondAmount is null))return BadRequest("Invalid split payment.");
        var secondPayment=request.SecondMethod==0?null:new FreshCheckoutPayment(request.SecondKey!.Value,request.SecondAmount!.Value,request.SecondMethod,request.SecondTendered,request.SecondReference);
        try{return Json(await products.BookWalkInAsync(actor,request.RequestKey,request.CustomerId,request.Payload,ct,request.Channel,request.Fulfillment,request.WebsiteRef,request.Area,request.Block,request.Street,request.House,request.Notes,request.SavedAddress,request.Preview,request.ConfirmedQuote,payment,secondPayment,request.ScheduleOnly,request.OptionsLine,request.Alteration,request.WalkIn,request.WalkInName,request.WalkInMobile,request.Mixed));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshBookingQuoteException){return StatusCode(412,"Delivery quote changed or missing; preview and confirm again.");}
        catch(FreshBookingConflictException){return Conflict("Booking request already used with different data.");}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }

    [HttpGet("/orders")]
    public async Task<IActionResult> Orders(string? search,DateTime? from,DateTime? to,byte? status,long? before,CancellationToken ct,byte? channel=null,byte? payment=null)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanViewOrderRegister(actor))return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest();
        try{return View(await products.OrderRegisterAsync(actor,search,from,to,status,before,ct,channel,payment));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest();}
    }
    [HttpPost("/orders/approve-urgent"),ValidateAntiForgeryToken]
    public async Task<IActionResult> ApproveUrgentOrder(long id,string expected,DateOnly oldDue,DateOnly due,string? reason,string? password,[FromServices] FreshAuthenticationService auth,[FromServices] FreshJobCardService jobs,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanViewOrderRegister(actor)||!FreshJobCardService.CanApproveSchedule(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0||due>=oldDue||string.IsNullOrWhiteSpace(password)||password.Length>256)return BadRequest("Enter an earlier delivery date and confirm your password.");
        var verified=await auth.AuthenticateAsync(actor.UserName,password,ct);
        if(verified!=actor)return StatusCode(403);
        try
        {
            var version=await jobs.ApproveUrgentOrderAsync(actor,id,expected,oldDue,due,reason,ct);
            return Json(new{saved=true,due=due.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture),version});
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(KeyNotFoundException){return NotFound();}
        catch(FreshProductConflictException){return Conflict("Order changed or production assignment is incomplete. Reload and review the order.");}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }

    [HttpPost("/orders/cancel"),ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelOrder(long id,string? expected,string? reason,bool confirmed,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanCancelOrder(actor))return StatusCode(403);
        var ar=System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ar";
        if(!ModelState.IsValid||!confirmed)return BadRequest(ar?"أكد إلغاء الطلب.":"Confirm order cancellation.");
        try{await products.CancelUnpaidOrderAsync(actor,id,expected,reason,ct);return RedirectToAction(nameof(Orders));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshBookingConflictException){return Conflict(ar?"تغير الطلب. أعد تحميله وراجعه.":"Order changed. Reload and review.");}
        catch(ArgumentException){return BadRequest(ar?"يجب تسوية جميع الدفعات قبل الإلغاء، وألا يكون العمل أو الشحن قد بدأ.":"Settle all payments before cancellation. Production and shipping must not have started.");}
    }

    [HttpGet("/payments")]
    public async Task<IActionResult> Payment(string? invoice,CancellationToken ct,string? search=null,long? before=null)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanCollect(actor))return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest();
        ViewData["PaymentContactSearch"]=FreshAuthorization.Can(actor,FreshPermission.ViewCustomerContact);
        try
        {
            if(string.IsNullOrWhiteSpace(invoice))
            {
                if(!string.IsNullOrWhiteSpace(search))
                    ViewData["PaymentSearch"]=await products.OrderRegisterAsync(actor,search,null,null,null,before,ct);
                return View("Payment",null);
            }
            ViewData["PaymentMethods"]=await products.EnabledPaymentMethodsAsync(actor,ct);ViewData["CanHandover"]=FreshProductService.CanHandover(actor);ViewData["CanShip"]=FreshProductService.CanShip(actor);ViewData["CanPrintReceipt"]=FreshProductService.CanPrintReceipt(actor);var row=await products.PaymentOrderAsync(actor,invoice,ct);return row is null?NotFound():View(row);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest();}
    }
    [HttpPost("/payments/refund"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Refund(Guid requestKey,long orderId,long originalPaymentId,decimal amount,string? reason,string? reference,bool confirmed,CancellationToken ct,bool reverse=false)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanRefund(actor))return StatusCode(403);
        var ar=System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ar";
        if(!ModelState.IsValid||!confirmed)return BadRequest(reverse?(ar?"أكد عكس الدفعة.":"Confirm reversal."):(ar?"أكد رد المبلغ.":"Confirm the refund."));
        try{var invoice=await products.RefundAsync(actor,requestKey,orderId,originalPaymentId,amount,reason,reference,ct,reverse);return RedirectToAction(nameof(Payment),new{invoice});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshBookingConflictException){return Conflict(ar?"تغيرت الدفعة أو تم استخدام مرجع الاسترداد. راجع السجل.":"Payment changed or refund reference already used. Review history.");}
        catch(ArgumentException){return BadRequest(reverse?(ar?"لا يمكن عكس دفعة تم استردادها أو عكسها. راجع الدفعة الأصلية.":"A refunded or reversed payment cannot be reversed. Review the original payment."):(ar?"راجع المبلغ المتاح للاسترداد والسبب والمرجع.":"Check refundable amount, reason and reference."));}
        catch(InvalidOperationException ex) when(ex.Message=="Original cash register is closed."){return BadRequest(ar?"الصندوق النقدي الأصلي مغلق. راجع المسؤول.":"The original cash register is closed. Review with the owner.");}
        catch(InvalidOperationException ex) when(ex.Message=="Open your cash register and check available cash."){return BadRequest(ar?"افتح صندوقك النقدي وتحقق من الرصيد المتاح.":"Open your cash register and check available cash.");}
    }

    [HttpGet("/pos/transaction-recovery")]
    public async Task<IActionResult> TransactionRecovery(Guid key,byte kind,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null)return StatusCode(403);
        if(!ModelState.IsValid||key==Guid.Empty||kind is <1 or >2)return BadRequest();
        try
        {
            var result=await products.RecoverTransactionAsync(actor,key,kind,ct);
            if(result is null)return Json(new{committed=false});
            var url=FreshProductService.CanCollect(actor)?Url.Action(nameof(Payment),new{invoice=result.Invoice}):
                FreshProductService.CanPrintReceipt(actor)?Url.Action(nameof(Receipt),new{id=result.OrderId}):null;
            return Json(new{committed=true,invoice=result.Invoice,url});
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }

    [HttpPost("/pos/transaction-recovery/resolve"),ValidateAntiForgeryToken]
    public async Task<IActionResult> ResolveTransactionRecovery(Guid key,byte kind,string? approverName,string? password,bool reviewed,
        [FromServices] FreshAuthenticationService auth,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||(kind==1?(!FreshProductService.CanBook(actor)||!FreshCustomerService.CanRead(actor)):!FreshProductService.CanCollect(actor)))return StatusCode(403);
        if(!ModelState.IsValid||key==Guid.Empty||kind is <1 or >2||!reviewed||
            string.IsNullOrWhiteSpace(approverName)||approverName.Length>60||string.IsNullOrEmpty(password)||password.Length>256)return BadRequest();
        var approver=await auth.AuthenticateAsync(approverName,password,ct);
        if(approver is null||!FreshProductService.CanApprovePosRecovery(approver))return StatusCode(403);
        try{await products.SealPosRequestAsync(actor,approver,key,kind,ct);return Json(new{sealedRequest=true});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshBookingConflictException){return Conflict();}
    }

    [HttpPost("/payments/collect"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Collect(Guid requestKey,long orderId,decimal amount,byte method,decimal? tendered,string? reference,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanCollect(actor))return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest("Invalid payment.");
        try{return Json(await products.CollectAsync(actor,requestKey,orderId,amount,method,tendered,reference,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshBookingConflictException){return Conflict("Payment request or external reference already used.");}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }

    [HttpGet("/pos/cash-register-status")]
    public async Task<IActionResult> PosRegisterStatus(CancellationToken ct)
    {
        var actor=ReadBookingActor();
        if(actor is null||!FreshProductService.CanCollect(actor))return StatusCode(403);
        if(!FreshProductService.CanViewRegister(actor))return Json(new{open=(bool?)null,canOpen=false});
        try
        {
            var state=await products.RegisterAsync(actor,0,null,null,null,ct);
            return Json(new{open=state is not null&&state.ClosedUtc is null,canOpen=FreshProductService.CanManageRegister(actor)});
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }

    [HttpGet("/cash-register")]
    public async Task<IActionResult> Register(CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanViewRegister(actor))return StatusCode(403);
        try{return View(new FreshRegisterPage(await products.RegisterAsync(actor,0,null,null,null,ct),FreshProductService.CanManageRegister(actor)));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }
    [HttpPost("/cash-register/change"),ValidateAntiForgeryToken]
    public async Task<IActionResult> RegisterChange(byte operation,Guid requestKey,long? sessionId,decimal cash,CancellationToken ct,bool inline=false)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManageRegister(actor))return StatusCode(403);
        if(!ModelState.IsValid||operation is <1 or >2||(inline&&operation!=1)||!Request.Form.ContainsKey("cash"))return BadRequest("Invalid register request.");
        try
        {
            await products.RegisterAsync(actor,operation,requestKey,sessionId,cash,ct);
            if(inline)return Json(new{open=true});
            return RedirectToAction(nameof(Register));
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshBookingConflictException){return Conflict("Register already open, closed or request conflict. Review current register.");}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }

    [HttpPost("/pos/handover"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Handover(long orderId,bool confirmed,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanHandover(actor))return StatusCode(403);
        if(!ModelState.IsValid||!confirmed||orderId<=0)return BadRequest();
        try{var invoice=await products.HandoverAsync(actor,orderId,ct);return RedirectToAction(nameof(Payment),new{invoice});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshBookingConflictException){return Conflict("Order must be paid, all items ready and shop pickup.");}
    }

    [HttpGet("/pos/shipment")]
    public async Task<IActionResult> Shipment(long id,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanShip(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0)return BadRequest();
        try{var page=await products.ShipmentAsync(actor,id,ct);return page is null?NotFound():View(page);}
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpPost("/pos/record-shipment"),ValidateAntiForgeryToken]
    public async Task<IActionResult> RecordShipment(long orderId,Guid key,string? reference,string? tracking,decimal? weight,int? pieces,decimal? cost,bool confirmed,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanShip(actor))return StatusCode(403);
        if(!ModelState.IsValid||!confirmed)return BadRequest();
        try{await products.RecordShipmentAsync(actor,orderId,key,reference,tracking,weight,pieces,cost,ct);return RedirectToAction(nameof(Shipment),new{id=orderId});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshBookingConflictException){return Conflict("Shipment already exists or order not fully paid and ready.");}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }
    [HttpPost("/pos/shipment-status"),ValidateAntiForgeryToken]
    public async Task<IActionResult> ShipmentStatus(long orderId,string? expected,byte next,string? reason,bool confirmed,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanShip(actor))return StatusCode(403);
        if(!ModelState.IsValid||!confirmed)return BadRequest();
        try{await products.SetShipmentStatusAsync(actor,orderId,expected,next,reason,ct);return RedirectToAction(nameof(Shipment),new{id=orderId});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshBookingConflictException){return Conflict("Shipment changed or transition is not allowed. Reload.");}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }
    [HttpGet("/pos/receipt")]
    public async Task<IActionResult> Receipt(long id,CancellationToken ct,[FromServices] IConfiguration configuration)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanPrintReceipt(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0)return BadRequest();
        try
        {
            var receipt=await products.ReceiptAsync(actor,id,ct);
            if(receipt is null)return NotFound();
            ViewData["OrderId"]=id;
            ViewData["BrandLogo"]=await IbdaaAtelier.Web.Services.ProductImageFiles.ReadLogoDataUriAsync(configuration["FreshAuth:ImageDirectory"],receipt.Brand.LogoName,ct);
            return View(receipt);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpGet("/pos/receipt-pdf")]
    public async Task<IActionResult> ReceiptPdf(long id,string paper,[FromServices] IWebHostEnvironment environment,CancellationToken ct,[FromServices] IConfiguration configuration)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanPrintReceipt(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0||paper is not ("a4" or "80mm"))return BadRequest();
        try
        {
            var receipt=await products.ReceiptAsync(actor,id,ct);
            if(receipt is null)return NotFound();
            var logo=await IbdaaAtelier.Web.Services.ProductImageFiles.ReadLogoAsync(configuration["FreshAuth:ImageDirectory"],receipt.Brand.LogoName,ct);
            using var data=receipt.Prepare(Path.Combine(environment.ContentRootPath,"Reports","DataSets","InvoiceDataSet.xsd"),logo?.Content,logo?.Mime);
            return File(IbdaaAtelier.Web.Services.InvoiceReportService.RenderPdf(data,paper,environment.ContentRootPath),"application/pdf");
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
}
