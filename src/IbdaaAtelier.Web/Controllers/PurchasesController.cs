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
