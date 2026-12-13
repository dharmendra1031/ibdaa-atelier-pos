using System.ComponentModel.DataAnnotations;
using System.Globalization;
using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IbdaaAtelier.Web.Controllers;

[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class UnitsController(FreshUnitService units) : Controller
{
    private static string T(string en,string ar)=>CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ar"?ar:en;
    [HttpGet("/units")]
    public async Task<IActionResult> Index(string? search,bool? active,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshUnitService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest();
        try{return View(await units.SearchAsync(actor,search,active,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest();}
    }
    [HttpGet("/units/edit")]
    public async Task<IActionResult> Edit(int? id,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshUnitService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id is <=0)return BadRequest();
        try
        {
            var form=id.HasValue?await units.GetAsync(actor,id.Value,ct):new FreshUnitForm();
            return form is null?NotFound():View(form);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpPost("/units/edit"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(FreshUnitForm form,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshUnitService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid){ModelState.AddModelError("",T("Check required fields and precision.","تحقق من الحقول المطلوبة والدقة."));return View(form);}
        try
        {
            await units.SaveAsync(actor,form,ct);
            return RedirectToAction(nameof(Index),new{search=form.Code});
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshUnitConflictException){Response.StatusCode=409;ModelState.AddModelError("",T("Unit changed. Reload before saving.","تم تعديل الوحدة. أعد تحميل السجل قبل الحفظ."));}
        catch(FreshUnitDuplicateException){ModelState.AddModelError("",T("Unit code or name already exists.","رمز الوحدة أو اسمها موجود بالفعل."));}
        catch(FreshUnitInUseException){ModelState.AddModelError("",T("Deactivate dependent materials first.","عطّل المواد المرتبطة أولاً."));}
        catch(FreshUnitIdentityException){ModelState.AddModelError("",T("Unit code and precision cannot change.","لا يمكن تغيير رمز الوحدة أو دقتها."));}
        catch(ArgumentException){ModelState.AddModelError("",T("Use a code with 1–12 letters or digits, and valid unit details.","استخدم رمزاً من 1 إلى 12 حرفاً لاتينياً أو رقماً وبيانات وحدة صحيحة."));}
        catch(ValidationException){ModelState.AddModelError("",T("Check required fields and precision.","تحقق من الحقول المطلوبة والدقة."));}
        return View(form);
    }
}
