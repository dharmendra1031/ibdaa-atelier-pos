using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IbdaaAtelier.Web.Controllers;

[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class InventoryController(FreshProductService products):Controller
{
    [HttpGet("/inventory")]
    public async Task<IActionResult> Index(long? before,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManagePurchases(actor))return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest();
        try{return View(await products.InventoryAsync(actor,before,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }
    [HttpGet("/inventory/usage")]
    public async Task<IActionResult> Usage(string? code,DateOnly? from,DateOnly? to,long? before,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManagePurchases(actor))return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest();
        try{return View(await products.MaterialUsageReportAsync(actor,code,from,to,before,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }
    [HttpPost("/inventory/adjust"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Adjust(Guid key,long line,long previous,byte kind,decimal qty,string reason,bool confirmed,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManagePurchases(actor))return StatusCode(403);
        if(!ModelState.IsValid||!confirmed||!Request.Form.ContainsKey("qty"))return BadRequest();
        try{await products.AdjustStockAsync(actor,key,line,previous,kind,qty,reason,ct);return RedirectToAction(nameof(Index));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
        catch(FreshProductConflictException){return Conflict("Stock changed or quantity unavailable. Reload and recount.");}
    }
}
