using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IbdaaAtelier.Web.Controllers;

[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class CustomersController(FreshCustomerService customers) : Controller
{
    [HttpGet("/customers")]
    public async Task<IActionResult> Index(string? search,long? before,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null || !FreshCustomerService.CanRead(actor)) return StatusCode(403);
        if(!ModelState.IsValid) return BadRequest();
        try{return View(await customers.SearchAsync(actor,search,before,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest();}
    }
    [HttpGet("/customers/create")]
    public IActionResult Create()
    {
        var actor=FreshHttpSession.Read(User);
        return actor is not null && FreshCustomerService.CanCreate(actor)?View(new FreshCustomerForm()):StatusCode(403);
    }
    [HttpPost("/customers/create"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(FreshCustomerForm form,CancellationToken ct,bool fromPos=false,byte? posChannel=null)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null || !FreshCustomerService.CanCreate(actor)) return StatusCode(403);
        if(!ModelState.IsValid) { ClearNationalId(form); return fromPos?BadRequest(new{errors=new[]{"Invalid customer details. Review required fields. / تحقق من بيانات العميل"}}):View(form); }
        if(fromPos&&(posChannel is null or <1 or >3||posChannel!=3&&form.CountryCode!="KW"))
        {
            ClearNationalId(form);
            return BadRequest(new{errors=new[]{"Shop and Home Visit require a Kuwait customer. / المحل والزيارة المنزلية لعملاء الكويت فقط"}});
        }
        try
        {
            var id=await customers.CreateAsync(actor,form,ct);
            if(fromPos)return Json(new FreshCustomerRow(id,form.Name.Trim(),form.NameAr?.Trim(),FreshCustomerService.NormalizeMobile(form.CountryCode,form.Mobile),form.CountryCode,form.CountryCode=="KW"?new FreshKuwaitAddress(form.Area?.Trim(),form.Block?.Trim(),form.Street?.Trim(),form.House?.Trim()):null));
            return RedirectToAction(nameof(Index),new{search=FreshCustomerService.NormalizeMobile(form.CountryCode,form.Mobile)});
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshCustomerDuplicateException){ModelState.AddModelError(nameof(form.Mobile),"This mobile number already exists / رقم الهاتف موجود مسبقاً");}
        catch(ArgumentException ex){ModelState.AddModelError("",ex.Message+" / تحقق من بيانات العميل والدولة");}
        catch(System.ComponentModel.DataAnnotations.ValidationException){ModelState.AddModelError("","Invalid customer details");}
        ClearNationalId(form);
        if(fromPos)return BadRequest(new{errors=ModelState.Values.SelectMany(v=>v.Errors).Select(e=>string.IsNullOrWhiteSpace(e.ErrorMessage)?"Invalid customer details.":e.ErrorMessage).ToArray()});
        return View(form);
    }

    [HttpGet("/customers/edit")]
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

    [HttpPost("/customers/edit"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(FreshCustomerEditForm form,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null || !FreshCustomerService.CanCreate(actor)) return StatusCode(403);
        if(!ModelState.IsValid) { ClearNationalId(form); return View(form); }
        try
        {
            if(!await customers.UpdateAsync(actor,form,ct)) return NotFound();
            return RedirectToAction(nameof(Index),new{search=FreshCustomerService.NormalizeMobile(form.CountryCode,form.Mobile)});
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshCustomerConflictException)
        {
            Response.StatusCode=409;
            ModelState.AddModelError("","Customer changed. Reload before editing / تم تعديل العميل، أعد تحميل الصفحة");
        }
        catch(FreshCustomerDuplicateException){ModelState.AddModelError(nameof(form.Mobile),"This mobile number already exists / رقم الهاتف موجود مسبقاً");}
        catch(ArgumentException ex){ModelState.AddModelError("",ex.Message+" / تحقق من بيانات العميل والدولة");}
        catch(System.ComponentModel.DataAnnotations.ValidationException){ModelState.AddModelError("","Invalid customer details");}
        ClearNationalId(form);
        return View(form);
    }
    private void ClearNationalId(FreshCustomerForm form)
    {
        // Never redisplay submitted ID. Keep a generic error if field validation failed.
        var invalid=ModelState.TryGetValue(nameof(form.NationalId),out var entry) && entry.Errors.Count>0;
        form.NationalId=null;
        ModelState.Remove(nameof(form.NationalId));
        if(invalid) ModelState.AddModelError("","Invalid National ID / رقم الهوية غير صالح");
    }

    [HttpGet("/customers/history")]
    public async Task<IActionResult> History(long id,long? before,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null || !FreshCustomerService.CanHistory(actor))return StatusCode(403);
        if(!ModelState.IsValid || id<=0 || before is <=0)return BadRequest();
        try {var model=await customers.HistoryAsync(actor,id,before,ct);return model is null?NotFound():View(model);}
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpGet("/customers/history-order")]
    public async Task<IActionResult> HistoryOrder(long id,long orderId,long? after,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null || !FreshCustomerService.CanHistory(actor))return StatusCode(403);
        if(!ModelState.IsValid || id<=0 || orderId<=0 || after is <=0)return BadRequest();
        try {var model=await customers.HistoryOrderAsync(actor,id,orderId,after,ct);return model is null?NotFound():View(model);}
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpGet("/customers/measurements")]
    public async Task<IActionResult> Measurements(long id,long orderId,long itemId,int? after,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null || !FreshCustomerService.CanHistory(actor))return StatusCode(403);
        if(!ModelState.IsValid || id<=0 || orderId<=0 || itemId<=0 || after is <=0)return BadRequest();
        try {var model=await customers.HistoryMeasurementsAsync(actor,id,orderId,itemId,after,ct);return model is null?NotFound():View(model);}
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
}
