using System.ComponentModel.DataAnnotations;
using System.Globalization;
using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace IbdaaAtelier.Web.Controllers;
[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class MaterialsController(FreshMaterialService materials) : Controller
{
    private static string T(string en,string ar)=>CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ar"?ar:en;
    [HttpGet("/materials")]
    public async Task<IActionResult> Index(string? search,bool? active,int? category,int? before,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);if(actor is null||!FreshMaterialService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest();
        try{return View(await materials.ReadAsync(actor,null,search,active,category,before,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest();}
    }
    [HttpGet("/materials/edit")]
    public async Task<IActionResult> Edit(int? id,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);if(actor is null||!FreshMaterialService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id is <=0)return BadRequest();
        try{var data=await materials.ReadAsync(actor,id,null,null,null,null,ct);ViewData["References"]=data;var form=id.HasValue?data.Rows.SingleOrDefault():new FreshMaterialForm();return form is null?NotFound():View(form);}
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpPost("/materials/edit"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(FreshMaterialForm form,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);if(actor is null||!FreshMaterialService.CanManage(actor))return StatusCode(403);
        if(ModelState.IsValid)
        {
            try{var id=await materials.SaveAsync(actor,form,ct);return RedirectToAction(nameof(Index),new{search="MAT-"+id.ToString("D5",CultureInfo.InvariantCulture)});}
            catch(UnauthorizedAccessException){return StatusCode(403);}
            catch(FreshMaterialConflictException){Response.StatusCode=409;ModelState.AddModelError("",T("Material changed. Reload the record.","تم تعديل المادة. أعد تحميل السجل."));}
            catch(FreshMaterialDuplicateException){ModelState.AddModelError("",T("Same category, name and colour already exists.","توجد مادة بنفس الفئة والاسم واللون."));}
            catch(FreshMaterialIdentityException){ModelState.AddModelError("",T("Base unit and tracking type cannot change.","لا يمكن تغيير الوحدة الأساسية أو نوع التتبع."));}
            catch(FreshMaterialReferenceException){ModelState.AddModelError("",T("Select active category, unit and colour.","اختر فئة ووحدة ولوناً نشطاً."));}
            catch(ArgumentException){ModelState.AddModelError("",T("Check unit precision and tracking. Individual fabric pieces use MTR.","تحقق من دقة الوحدة والتتبع. قطع القماش الفردية تستخدم المتر."));}
            catch(ValidationException){ModelState.AddModelError("",T("Check required fields.","تحقق من الحقول المطلوبة."));}
        }
        else ModelState.AddModelError("",T("Check required fields and numeric values.","تحقق من الحقول المطلوبة والقيم الرقمية."));
        try{ViewData["References"]=await materials.ReadAsync(actor,null,null,null,null,null,ct);return View(form);}
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
}
