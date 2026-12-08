using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IbdaaAtelier.Web.Controllers;

[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class PurchasesController(FreshProductService products):Controller
{
    [HttpGet("/purchases")]
    public async Task<IActionResult> Index(CancellationToken ct,long? draftId=null)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManagePurchases(actor))return StatusCode(403);
        if(!ModelState.IsValid||draftId is <=0)return BadRequest();
        try{return View(await products.PurchasesAsync(actor,ct,draftId));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }
    [HttpGet("/purchases/supplier-comparison")]
    public async Task<IActionResult> SupplierComparison(int? material,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManagePurchases(actor))return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest();
        try{return View(await products.SupplierComparisonAsync(actor,material,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }

    [HttpPost("/purchases/receive"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Receive(Guid key,int supplier,int? agent,string invoice,DateOnly date,List<PurchaseLineInput> lines,bool confirmed,CancellationToken ct,bool saveDraft=false,long? draftId=null,string? expected=null)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManagePurchases(actor))return StatusCode(403);
        if(!ModelState.IsValid||(!saveDraft&&!confirmed)||lines is null)return BadRequest("Confirm received goods and allocated expenses.");
        try{await products.ReceivePurchaseAsync(actor,key,supplier,agent,invoice,date,lines,ct,saveDraft,draftId,expected);return RedirectToAction(nameof(Index));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
        catch(FreshProductConflictException){return Conflict("Duplicate or conflicting purchase. Reload register.");}
    }
    [HttpPost("/purchases/cancel-draft"),ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelDraft(long id,string expected,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManagePurchases(actor))return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest();
        try{await products.CancelPurchaseDraftAsync(actor,id,expected,ct);return RedirectToAction(nameof(Index));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
        catch(FreshProductConflictException){return Conflict("Draft changed. Reload.");}
    }
    [HttpPost("/purchases/return"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Return(Guid key,long line,decimal qty,string reason,bool confirmed,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManagePurchases(actor))return StatusCode(403);
        if(!ModelState.IsValid||!confirmed)return BadRequest("Confirm physical supplier return.");
        try{await products.ReturnPurchaseAsync(actor,key,line,qty,reason,ct);return RedirectToAction(nameof(Index));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
        catch(FreshProductConflictException){return Conflict("Insufficient stock or conflicting request. Reload register.");}
    }
}
