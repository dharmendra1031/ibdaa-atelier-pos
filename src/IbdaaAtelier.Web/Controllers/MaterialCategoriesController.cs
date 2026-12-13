using System.ComponentModel.DataAnnotations;
using System.Globalization;
using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IbdaaAtelier.Web.Controllers;

[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class MaterialCategoriesController(FreshMaterialCategoryService categories) : Controller
{
    private static string T(string en,string ar)=>CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ar"?ar:en;
    [HttpGet("/material-categories")]
    public async Task<IActionResult> Index(string? search,bool? active,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshMaterialCategoryService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest();
        try{return View(await categories.SearchAsync(actor,search,active,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest();}
    }
    [HttpGet("/material-categories/edit")]
    public async Task<IActionResult> Edit(int? id,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshMaterialCategoryService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id is <=0)return BadRequest();
        try
        {
            var form=id.HasValue?await categories.GetAsync(actor,id.Value,ct):new FreshMaterialCategoryForm();
            return form is null?NotFound():View(form);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpPost("/material-categories/edit"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(FreshMaterialCategoryForm form,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshMaterialCategoryService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid){ModelState.AddModelError("",T("Check required fields.","تحقق من الحقول المطلوبة."));return View(form);}
        try
        {
            await categories.SaveAsync(actor,form,ct);
            return RedirectToAction(nameof(Index),new{search=form.Code});
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshMaterialCategoryConflictException){Response.StatusCode=409;ModelState.AddModelError("",T("Category changed. Reload before saving.","تم تعديل الفئة. أعد تحميل السجل قبل الحفظ."));}
        catch(FreshMaterialCategoryDuplicateException){ModelState.AddModelError("",T("Category code or name already exists.","رمز الفئة أو اسمها موجود بالفعل."));}
        catch(FreshMaterialCategoryInUseException){ModelState.AddModelError("",T("Deactivate dependent materials first.","عطّل المواد المرتبطة أولاً."));}
        catch(FreshMaterialCategoryIdentityException){ModelState.AddModelError("",T("Category code cannot change.","لا يمكن تغيير رمز الفئة."));}
        catch(ArgumentException){ModelState.AddModelError("",T("Use a code with 1–12 letters or digits, and valid category details.","استخدم رمزاً من 1 إلى 12 حرفاً لاتينياً أو رقماً وبيانات فئة صحيحة."));}
        catch(ValidationException){ModelState.AddModelError("",T("Check required fields.","تحقق من الحقول المطلوبة."));}
        return View(form);
    }
}
