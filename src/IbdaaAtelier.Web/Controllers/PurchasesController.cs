using System.Globalization;
using System.Text.Json;
using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace IbdaaAtelier.Web.Controllers;
[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class PurchasesController(FreshPurchaseService purchases):Controller
{
    private static string T(string en,string ar)=>CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ar"?ar:en;
    private FreshAuthIdentity Actor()=>FreshHttpSession.Read(User) is {} actor&&FreshPurchaseService.CanManage(actor)?actor:throw new UnauthorizedAccessException();
    [HttpGet("/purchases")]
    public async Task<IActionResult> Index(int? before,CancellationToken ct)
    {
        try{if(!ModelState.IsValid)return BadRequest();return View(await purchases.ReadAsync(Actor(),null,before,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}catch(ArgumentException){return BadRequest();}
    }
    [HttpGet("/purchases/edit")]
    public async Task<IActionResult> Edit(int? id,CancellationToken ct)
    {
        try
        {
            var actor=Actor();if(!ModelState.IsValid||id is <=0)return BadRequest();
            var draft=id.HasValue?(await purchases.ReadAsync(actor,id,null,ct)).Rows.SingleOrDefault():new FreshPurchaseDraft(null,null,DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3)),0,null,"",1,"KWD",1,0,0,0,null,1,0,[]);
            return draft is null?NotFound():View(new FreshPurchaseEditor(draft,await purchases.ReferencesAsync(actor,ct)));
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}catch(ArgumentException){return BadRequest();}
    }
    [HttpPost("/purchases/edit"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit([FromForm]string payload,CancellationToken ct)
    {
        FreshPurchaseDraft? draft=null;
        try
        {
            var actor=Actor();draft=JsonSerializer.Deserialize<FreshPurchaseDraft>(payload,new JsonSerializerOptions(JsonSerializerDefaults.Web))??throw new ArgumentException();
            var id=await purchases.SaveAsync(actor,draft,ct);return RedirectToAction(nameof(Edit),new{id});
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}catch(JsonException){return BadRequest(T("Invalid purchase form.","نموذج شراء غير صالح."));}
        catch(FreshPurchaseConflictException){Response.StatusCode=409;ModelState.AddModelError("",T("Draft changed or cancelled. Reload.","تم تغيير المسودة أو إلغاؤها. أعد التحميل."));}
        catch(FreshPurchaseDuplicateException){ModelState.AddModelError("",T("Supplier invoice already exists.","فاتورة المورد موجودة بالفعل."));}
        catch(ArgumentException){ModelState.AddModelError("",T("Check supplier, date, currency, variants, quantities and amounts.","تحقق من المورد والتاريخ والعملة والخيارات والكميات والمبالغ."));}
        if(draft is null)return BadRequest();
        try{return View(new FreshPurchaseEditor(draft,await purchases.ReferencesAsync(Actor(),ct)));}catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpGet("/purchases/payments")]
    public async Task<IActionResult> Payments(int? id,int? supplier,long? before,CancellationToken ct)
    {
        try{if(!ModelState.IsValid)return BadRequest();return View(await purchases.SupplierPaymentsAsync(Actor(),id,supplier,before,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}catch(KeyNotFoundException){return NotFound();}catch(ArgumentException){return BadRequest();}
    }
    [HttpPost("/purchases/payments"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Payments(int id,Guid key,byte method,string? amount,string? reference,long? reverse,string? reason,CancellationToken ct)
    {
        try
        {
            var actor=Actor();decimal value=0;
            if(!ModelState.IsValid||id<=0||(!reverse.HasValue&&!decimal.TryParse(amount,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out value)))throw new ArgumentException();
            await purchases.SaveSupplierPaymentAsync(actor,key,id,method,value,reference,reverse,reason,ct);
            TempData["SupplierPaymentSuccess"]=T("Supplier settlement saved.","تم حفظ تسوية المورد.");
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshPurchaseConflictException){TempData["SupplierPaymentError"]=T("Payment already reversed, request changed or busy. Review history.","تم عكس الدفعة أو تغير الطلب أو النظام مشغول. راجع السجل.");}
        catch(ArgumentException){TempData["SupplierPaymentError"]=T("Check invoice outstanding, own open register, cash availability and reference.","تحقق من رصيد الفاتورة والصندوق المفتوح والنقد والمرجع.");}
        return RedirectToAction(nameof(Payments),new{id});
    }
    [HttpGet("/inventory")]
    public async Task<IActionResult> Stock(int? purchase,long? before,CancellationToken ct)
    {
        try{if(!ModelState.IsValid)return BadRequest();return View(await purchases.StockAsync(Actor(),purchase,before,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}catch(ArgumentException){return BadRequest();}
    }
    [HttpGet("/products/material-requirements")]
    public async Task<IActionResult> Requirements(int product,CancellationToken ct)
    {
        try{if(!ModelState.IsValid)return BadRequest();return View(await purchases.RequirementsAsync(Actor(),product,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}catch(KeyNotFoundException){return NotFound();}catch(ArgumentException){return BadRequest();}
    }
    [HttpPost("/products/material-requirements"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Requirements(int product,string version,int material,string? quantity,CancellationToken ct,string? payload=null)
    {
        try
        {
            var actor=Actor();
            if(!ModelState.IsValid)throw new ArgumentException();
            if(payload is not null)
            {
                if(payload.Length>32768)throw new ArgumentException();
                var rows=JsonSerializer.Deserialize<FreshMaterialRequirementInput[]>(payload,new JsonSerializerOptions(JsonSerializerDefaults.Web){UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow})??throw new ArgumentException();
                await purchases.SaveRequirementsAsync(actor,product,version,rows,ct);
            }
            else
            {
                if(!decimal.TryParse(quantity,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var q))throw new ArgumentException();
                await purchases.SaveRequirementAsync(actor,product,version,material,q,ct);
            }
            TempData["RequirementSuccess"]=T("Material requirements saved.","تم حفظ متطلبات المواد.");
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshPurchaseConflictException){TempData["RequirementError"]=T("Product changed. Reload and review.","تم تغيير المنتج. أعد التحميل والتحقق.");}
        catch(Exception ex) when(ex is ArgumentException or JsonException){TempData["RequirementError"]=T("Check materials, duplicates and quantity precision.","تحقق من المواد والتكرار ودقة الكمية.");}
        return RedirectToAction(nameof(Requirements),new{product});
    }
    private FreshAuthIdentity UsageActor()=>FreshHttpSession.Read(User) is {} actor&&FreshPurchaseService.CanRecordUsage(actor)?actor:throw new UnauthorizedAccessException();
    [HttpGet("/inventory/usage")]
    public async Task<IActionResult> Usage(long item,long? before,CancellationToken ct)
    {
        try{if(!ModelState.IsValid)return BadRequest();return View(await purchases.MaterialUsageAsync(UsageActor(),item,before,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}catch(KeyNotFoundException){return NotFound();}catch(ArgumentException){return BadRequest();}
    }
    [HttpPost("/inventory/usage"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Usage(long item,Guid key,byte movement,string? source,long? issue,string quantity,string? notes,CancellationToken ct)
    {
        try
        {
            var actor=UsageActor();byte kind=0;long sourceId=0;
            if(!ModelState.IsValid||item<=0||movement is <1 or >3||!decimal.TryParse(quantity,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var q))throw new ArgumentException();
            if(movement==1&&(string.IsNullOrEmpty(source)||source.Length<3||source[1]!=':'||!byte.TryParse(source[..1],out kind)||!long.TryParse(source[2..],out sourceId)))throw new ArgumentException();
            await purchases.SaveMaterialUsageAsync(actor,key,item,kind,sourceId,movement==1?q:0,movement==2?q:0,movement==3?q:0,notes,ct,movement,issue);
            TempData["UsageSuccess"]=T("Material entry saved.","تم حفظ حركة المواد.");
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshPurchaseConflictException){TempData["UsageError"]=T("Request changed or stock is busy. Check history and retry.","تغير الطلب أو المخزون مشغول. تحقق من السجل وأعد المحاولة.");}
        catch(ArgumentException){TempData["UsageError"]=T("Check job stage, available or issued quantity and waste reason.","تحقق من مرحلة العمل والكمية المتاحة أو المصروفة وسبب الهدر.");}
        return RedirectToAction(nameof(Usage),new{item});
    }
    [HttpGet("/inventory/opening")]
    public async Task<IActionResult> Opening(long? before,CancellationToken ct)
    {
        try{if(!ModelState.IsValid)return BadRequest();return View(await purchases.OpeningStockAsync(Actor(),before,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}catch(ArgumentException){return BadRequest();}
    }
    [HttpPost("/inventory/opening"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Opening(Guid request,string item,int? size,int? colour,string quantity,string value,string? notes,CancellationToken ct)
    {
        try
        {
            var actor=Actor();
            if(!ModelState.IsValid||string.IsNullOrEmpty(item)||item.Length<3||item[1]!=':'||item[0] is not ('m' or 'p')||!int.TryParse(item[2..],out var id)||id<=0||
                !decimal.TryParse(quantity,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var q)||!decimal.TryParse(value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var v))throw new ArgumentException();
            await purchases.SaveOpeningStockAsync(actor,request,item[0]=='m'?id:null,item[0]=='p'?id:null,size,colour,q,v,notes,ct);
            TempData["OpeningSuccess"]=T("Opening stock saved.","تم حفظ المخزون الافتتاحي.");return RedirectToAction(nameof(Opening));
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshPurchaseConflictException){TempData["OpeningError"]=T("Opening stock already exists, activity has started, or request changed. Review inventory.","المخزون الافتتاحي موجود أو بدأت الحركة أو تغير الطلب. راجع المخزون.");}
        catch(ArgumentException){TempData["OpeningError"]=T("Check item, variant, quantity and total value.","تحقق من الصنف والخيارات والكمية والقيمة الإجمالية.");}
        return RedirectToAction(nameof(Opening));
    }
    [HttpPost("/purchases/post"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Post(int id,string version,CancellationToken ct)
    {
        try{if(!ModelState.IsValid)return BadRequest();await purchases.PostAsync(Actor(),id,version,ct);return RedirectToAction(nameof(Edit),new{id});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshPurchaseConflictException){TempData["PurchaseError"]=T("Draft changed or cancelled. Reload and check it.","تم تغيير المسودة أو إلغاؤها. أعد التحميل والتحقق.");return RedirectToAction(nameof(Edit),new{id});}
        catch(ArgumentException){TempData["PurchaseError"]=T("Cannot post: check active supplier, item variants and positive base cost.","تعذر الترحيل: تحقق من المورد والأصناف والتكلفة الأساسية الموجبة.");return RedirectToAction(nameof(Edit),new{id});}
    }
    [HttpPost("/purchases/cancel"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id,string version,CancellationToken ct)
    {
        try{if(!ModelState.IsValid)return BadRequest();await purchases.CancelAsync(Actor(),id,version,ct);return RedirectToAction(nameof(Index));}
        catch(UnauthorizedAccessException){return StatusCode(403);}catch(FreshPurchaseConflictException){return Conflict(T("Draft changed or cancelled.","تم تغيير المسودة أو إلغاؤها."));}catch(ArgumentException){return BadRequest();}
    }
}
