using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IbdaaAtelier.Web.Controllers;

[Route("FreshAuth/Products/[action]")]
[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class FreshProductsController(FreshProductService products):Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? search,int? before,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest();
        try{return View(await products.SearchAsync(actor,search,before,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest();}
    }
    [HttpGet]
    public async Task<IActionResult> Detail(int id,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0)return BadRequest();
        try{var model=await products.DetailAsync(actor,id,ct);return model is null?NotFound():View(model);}
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpGet]
    public async Task<IActionResult> Edit(int id,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0)return BadRequest();
        try{var detail=await products.DetailAsync(actor,id,ct);return detail is null?NotFound():detail.Product.Active?StatusCode(409):View(detail.Form);}
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(FreshProductEditForm form,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid)return View(form);
        try{await products.UpdateDraftAsync(actor,form,ct);return RedirectToAction(nameof(Detail),new{id=form.ProductId});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshProductConflictException){Response.StatusCode=409;ModelState.AddModelError("","Draft changed or unavailable. Reload / أعد تحميل الصفحة");}
        catch(ArgumentException){ModelState.AddModelError("","Invalid names or prices / الاسم أو السعر غير صالح");}
        catch(System.ComponentModel.DataAnnotations.ValidationException){ModelState.AddModelError("","Invalid product details");}
        return View(form);
    }
}
