using System.Globalization;
using IbdaaAtelier.Web.Data.Alteration;
using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IbdaaAtelier.Web.Controllers;

[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class AlterationController(AlterationService services) : Controller
{
    private static string T(string en,string ar)=>CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ar"?ar:en;
    [HttpGet("/alteration-master")]
    public async Task<IActionResult> Index(string? search,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!AlterationService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest();
        try { ViewData["Search"]=search; return View(await services.ReadAsync(actor,null,search,ct)); }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest();}
    }
    [HttpGet("/alteration-master/edit")]
    public async Task<IActionResult> Edit(int? id,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!AlterationService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id is <=0)return BadRequest();
        try
        {
            var form=id.HasValue?(await services.ReadAsync(actor,id,null,ct)).SingleOrDefault():new AlterationModel();
            return form is null?NotFound():View(form);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpPost("/alteration-master/edit"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(AlterationModel form,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!AlterationService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid)return View(form);
        try{await services.SaveAsync(actor,form,ct);return RedirectToAction(nameof(Index));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(AlterationConflictException){Response.StatusCode=409;ModelState.AddModelError("",T("Service changed. Reload before saving.","تم تعديل الخدمة. أعد تحميلها قبل الحفظ."));}
        catch(AlterationDuplicateException){ModelState.AddModelError("",T("Service name already exists.","اسم الخدمة موجود بالفعل."));}
        catch(ArgumentException){ModelState.AddModelError("",T("Check price, duration and measurement names. Active services need work minutes.","تحقق من السعر والمدة وأسماء القياسات. تحتاج الخدمة النشطة إلى مدة عمل."));}
        return View(form);
    }
}
