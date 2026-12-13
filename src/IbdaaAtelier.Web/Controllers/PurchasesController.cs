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
    public async Task<IActionResult> Requirements(int product,string version,int material,string quantity,CancellationToken ct)
    {
        try
        {
            var actor=Actor();
            if(!ModelState.IsValid||!decimal.TryParse(quantity,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var q))throw new ArgumentException();
            await purchases.SaveRequirementAsync(actor,product,version,material,q,ct);
            TempData["RequirementSuccess"]=T("Material requirement saved.","تم حفظ متطلبات المواد.");
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshPurchaseConflictException){TempData["RequirementError"]=T("Product changed. Reload and review.","تم تغيير المنتج. أعد التحميل والتحقق.");}
        catch(ArgumentException){TempData["RequirementError"]=T("Check material and quantity precision.","تحقق من المادة ودقة الكمية.");}
        return RedirectToAction(nameof(Requirements),new{product});
    }
    [HttpGet("/inventory/usage")]
    public async Task<IActionResult> Usage(long item,long? before,CancellationToken ct)
    {
        try{if(!ModelState.IsValid)return BadRequest();return View(await purchases.MaterialUsageAsync(Actor(),item,before,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}catch(KeyNotFoundException){return NotFound();}catch(ArgumentException){return BadRequest();}
    }
    [HttpPost("/inventory/usage"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Usage(long item,Guid key,string source,string taken,string returned,string wasted,string? notes,CancellationToken ct)
    {
        try
        {
            var actor=Actor();
            if(!ModelState.IsValid||item<=0||string.IsNullOrEmpty(source)||source.Length<3||source[1]!=':'||!byte.TryParse(source[..1],out var kind)||!long.TryParse(source[2..],out var sourceId)||
                !decimal.TryParse(taken,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var t)||!decimal.TryParse(returned,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var r)||!decimal.TryParse(wasted,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var w))throw new ArgumentException();
            await purchases.SaveMaterialUsageAsync(actor,key,item,kind,sourceId,t,r,w,notes,ct);
            TempData["UsageSuccess"]=T("Material usage saved.","تم حفظ استهلاك المواد.");
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshPurchaseConflictException){TempData["UsageError"]=T("Request changed or stock is busy. Check history and retry.","تغير الطلب أو المخزون مشغول. تحقق من السجل وأعد المحاولة.");}
        catch(ArgumentException){TempData["UsageError"]=T("Check job stage, available stock, quantities and waste reason.","تحقق من مرحلة العمل والمخزون والكميات وسبب الهدر.");}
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
