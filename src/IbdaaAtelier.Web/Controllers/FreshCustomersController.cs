using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IbdaaAtelier.Web.Controllers;

[Route("FreshAuth/Customers/[action]")]
[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class FreshCustomersController(FreshCustomerService customers) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? search,long? before,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null || !FreshCustomerService.CanRead(actor)) return StatusCode(403);
        if(!ModelState.IsValid) return BadRequest();
        try{return View(await customers.SearchAsync(actor,search,before,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest();}
    }
    [HttpGet]
    public IActionResult Create()
    {
        var actor=FreshHttpSession.Read(User);
        return actor is not null && FreshCustomerService.CanCreate(actor)?View(new FreshCustomerForm()):StatusCode(403);
    }
    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(FreshCustomerForm form,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null || !FreshCustomerService.CanCreate(actor)) return StatusCode(403);
        if(!ModelState.IsValid) return View(form);
        try
        {
            await customers.CreateKuwaitAsync(actor,form,ct);
            return RedirectToAction(nameof(Index),new{search=FreshCustomerService.NormalizeKuwaitMobile(form.Mobile)});
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshCustomerDuplicateException){ModelState.AddModelError(nameof(form.Mobile),"This mobile number already exists / رقم الهاتف موجود مسبقاً");}
        catch(ArgumentException){ModelState.AddModelError(nameof(form.Mobile),"Enter valid Kuwait mobile details / أدخل رقم هاتف كويتي صحيح");}
        catch(System.ComponentModel.DataAnnotations.ValidationException){ModelState.AddModelError("","Invalid customer details");}
        return View(form);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(long id,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null || !FreshCustomerService.CanCreate(actor)) return StatusCode(403);
        if(!ModelState.IsValid || id<=0) return BadRequest();
        try
        {
            var form=await customers.GetEditAsync(actor,id,ct);
            return form is null?NotFound():View(form);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }

    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(FreshCustomerEditForm form,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null || !FreshCustomerService.CanCreate(actor)) return StatusCode(403);
        if(!ModelState.IsValid) return View(form);
        try
        {
            if(!await customers.UpdateKuwaitAsync(actor,form,ct)) return NotFound();
            return RedirectToAction(nameof(Index),new{search=FreshCustomerService.NormalizeKuwaitMobile(form.Mobile)});
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshCustomerConflictException)
        {
            Response.StatusCode=409;
            ModelState.AddModelError("","Customer changed. Reload before editing / تم تعديل العميل، أعد تحميل الصفحة");
        }
        catch(FreshCustomerDuplicateException){ModelState.AddModelError(nameof(form.Mobile),"This mobile number already exists / رقم الهاتف موجود مسبقاً");}
        catch(ArgumentException){ModelState.AddModelError(nameof(form.Mobile),"Enter valid Kuwait mobile details / أدخل رقم هاتف كويتي صحيح");}
        catch(System.ComponentModel.DataAnnotations.ValidationException){ModelState.AddModelError("","Invalid customer details");}
        return View(form);
    }
}
