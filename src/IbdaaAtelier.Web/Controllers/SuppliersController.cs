using System.ComponentModel.DataAnnotations;
using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;

namespace IbdaaAtelier.Web.Controllers;

[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class SuppliersController(FreshSupplierService suppliers) : Controller
{
    private static string T(string en,string ar)=>CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ar"?ar:en;
    [HttpGet("/suppliers")]
    public async Task<IActionResult> Index(string? search,bool? active,int? before,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshSupplierService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest();
        try{return View(await suppliers.SearchAsync(actor,search,active,before,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest();}
    }
    [HttpGet("/suppliers/edit")]
    public async Task<IActionResult> Edit(int? id,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshSupplierService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id is <=0)return BadRequest();
        try
        {
            var form=id.HasValue?await suppliers.GetAsync(actor,id.Value,ct):new FreshSupplierForm();
            return form is null?NotFound():View(form);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpPost("/suppliers/edit"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(FreshSupplierForm form,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshSupplierService.CanManage(actor))return StatusCode(403);
        // Code is display-only and never trusted as a write identity.
        form.Code=null;
        if(!ModelState.IsValid)
        {
            if(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ar")
                ModelState.AddModelError("", "تحقق من الحقول المطلوبة وطول القيم.");
            return View(form);
        }
        try
        {
            var id=await suppliers.SaveAsync(actor,form,ct);
            return RedirectToAction(nameof(Index),new{search="SUP-"+id.ToString("D5",CultureInfo.InvariantCulture)});
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshSupplierDuplicateException){ModelState.AddModelError("",T("A supplier with this name, country and city already exists.","يوجد مورد بنفس الاسم والدولة والمدينة."));}
        catch(FreshSupplierConflictException){Response.StatusCode=409;ModelState.AddModelError("",T("Supplier changed. Reload the record before saving.","تم تعديل المورد. أعد تحميل السجل قبل الحفظ."));}
        catch(ArgumentException){ModelState.AddModelError("",T("Check supplier details and international mobile number.","تحقق من بيانات المورد ورقم الهاتف الدولي."));}
        catch(ValidationException){ModelState.AddModelError("",T("Check required fields and values.","تحقق من الحقول والقيم المطلوبة."));}
        return View(form);
    }
}
