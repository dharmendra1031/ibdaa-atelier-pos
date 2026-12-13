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
    public async Task<IActionResult> Index(string? search,bool? active,int? before,CancellationToken ct,string? country=null,byte? type=null,int? after=null)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshSupplierService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest();
        try{return View(await suppliers.SearchAsync(actor,search,active,before,ct,country,type,after));}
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
            {
                foreach(var entry in ModelState.Where(x=>x.Value?.Errors.Count>0).ToArray())
                {
                    var message=entry.Key switch
                    {
                        nameof(form.Name)=>"اسم المورد مطلوب وبحد أقصى 120 حرفاً.",
                        nameof(form.NameAr)=>"الاسم العربي بحد أقصى 120 حرفاً.",
                        nameof(form.SupplierType)=>"اختر نوع المورد.",
                        nameof(form.CountryCode)=>"اختر دولة صحيحة.",
                        nameof(form.Mobile)=>"تحقق من رقم الهاتف.",
                        nameof(form.Email)=>"تحقق من البريد الإلكتروني.",
                        nameof(form.CreditDays)=>"أيام الائتمان من 0 إلى 365.",
                        nameof(form.DefaultCurrency)=>"اختر عملة صحيحة.",
                        _=>"تحقق من القيمة المدخلة وطولها."
                    };
                    entry.Value!.Errors.Clear();ModelState.AddModelError(entry.Key,message);
                }
            }
            return View(form);
        }
        try
        {
            var id=await suppliers.SaveAsync(actor,form,ct);
            return RedirectToAction(nameof(Index),new{search="SUP-"+id.ToString("D5",CultureInfo.InvariantCulture)});
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshSupplierDuplicateException){ModelState.AddModelError("",T("A supplier with this name, country and city already exists.","يوجد مورد بنفس الاسم والدولة والمدينة."));}
        catch(FreshSupplierPossibleDuplicateException){ModelState.AddModelError(nameof(form.ConfirmDuplicate),T("Possible duplicate: matching mobile, email or name. Review suppliers and confirm only if different.","مورد محتمل مكرر: رقم هاتف أو بريد أو اسم مطابق. راجع الموردين وأكد فقط إذا كان مختلفاً."));}
        catch(FreshSupplierConflictException){Response.StatusCode=409;ModelState.AddModelError("",T("Supplier changed. Use Reload record before saving.","تم تعديل المورد. أعد تحميل السجل قبل الحفظ."));}
        catch(ArgumentException){ModelState.AddModelError("",T("Check country, currency and mobile number (including its country calling code and length).","تحقق من الدولة والعملة ورمز الهاتف الدولي وطول الرقم."));}
        catch(ValidationException){ModelState.AddModelError("",T("Check required fields and values.","تحقق من الحقول والقيم المطلوبة."));}
        return View(form);
    }
    [HttpPost("/suppliers/status"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Status(int id,string? version,bool active,bool confirmed,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshSupplierService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0||!confirmed||string.IsNullOrWhiteSpace(version))return BadRequest(T("Confirm the status change.","أكد تغيير الحالة."));
        try
        {
            var form=await suppliers.GetAsync(actor,id,ct);
            if(form is null)return NotFound();
            if(form.Version!=version)return Conflict(T("Supplier changed. Reload the list.","تم تعديل المورد. أعد تحميل القائمة."));
            if(form.IsActive!=active){form.IsActive=active;form.ConfirmDuplicate=true;await suppliers.SaveAsync(actor,form,ct);}
            return RedirectToAction(nameof(Index));
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshSupplierConflictException){return Conflict(T("Supplier changed. Reload the list.","تم تعديل المورد. أعد تحميل القائمة."));}
    }
}
