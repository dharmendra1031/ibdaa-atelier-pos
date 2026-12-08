using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IbdaaAtelier.Web.Controllers;

[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class JobCardsController(FreshJobCardService jobs):Controller
{
    [HttpGet("/production")]
    public async Task<IActionResult> Index(long? before,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshJobCardService.CanRead(actor))return StatusCode(403);
        if(!ModelState.IsValid||before is <=0)return BadRequest();
        try{return View(await jobs.ReadAsync(actor,null,before,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }

    [HttpGet("/production/card")]
    public async Task<IActionResult> Card(long id,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshJobCardService.CanRead(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0)return BadRequest();
        try{ViewData["CanApproveSchedule"]=FreshJobCardService.CanApproveSchedule(actor);ViewData["CanUpdate"]=FreshJobCardService.CanUpdate(actor);ViewData["CanQC"]=FreshJobCardService.CanQC(actor);ViewData["CanConsume"]=FreshJobCardService.CanConsume(actor);return View(await jobs.ReadAsync(actor,id,null,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(KeyNotFoundException){return NotFound();}
    }

    [HttpPost("/production/change-delivery"),ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangeDelivery(long id,string expected,DateOnly oldDue,DateOnly due,string? reason,bool confirmed,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshJobCardService.CanApproveSchedule(actor))return StatusCode(403);
        if(!ModelState.IsValid||!confirmed)return BadRequest("Confirm the revised delivery date.");
        try{await jobs.ChangeDeliveryAsync(actor,id,expected,oldDue,due,reason,ct);return RedirectToAction(nameof(Card),new{id});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(KeyNotFoundException){return NotFound();}
        catch(FreshProductConflictException){return Conflict("Order changed, date unchanged or requested earlier date exceeds existing reservations. Reload; no reservations were moved.");}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }

    [HttpPost("/production/update"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(long id,string expected,byte next,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshJobCardService.CanUpdate(actor))return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest();
        try{await jobs.UpdateAsync(actor,id,expected,next,ct);return RedirectToAction(nameof(Card),new{id});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(KeyNotFoundException){return NotFound();}
        catch(FreshProductConflictException){return Conflict("Job changed or transition not permitted. Reload.");}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }

    [HttpPost("/production/quality-check"),ValidateAntiForgeryToken]
    public async Task<IActionResult> QualityCheck(long id,string expected,bool? pass,string? reason,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshJobCardService.CanQC(actor))return StatusCode(403);
        if(!ModelState.IsValid||pass is null)return BadRequest();
        try{await jobs.QualityCheckAsync(actor,id,expected,pass.Value,reason,ct);return RedirectToAction(nameof(Card),new{id});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(KeyNotFoundException){return NotFound();}
        catch(FreshProductConflictException){return Conflict("Job changed or QC transition not permitted. Reload.");}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }

    [HttpPost("/production/consume"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Consume(long id,long plan,long lot,Guid key,decimal quantity,string? reason,bool confirmed,CancellationToken ct,bool restore=false)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshJobCardService.CanConsume(actor))return StatusCode(403);
        if(!ModelState.IsValid||!confirmed)return BadRequest();
        try{await jobs.ConsumeAsync(actor,id,plan,lot,key,quantity,reason,ct,restore);return RedirectToAction(nameof(Card),new{id});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshProductConflictException){return Conflict("Stock insufficient, job closed or request changed. Reload.");}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }

    [HttpPost("/production/record-labour"),ValidateAntiForgeryToken]
    public async Task<IActionResult> RecordLabour(long id,string expected,decimal? amount,string? reason,bool confirmed,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshJobCardService.CanViewCosts(actor))return StatusCode(403);
        if(!ModelState.IsValid||!confirmed||amount is null)return BadRequest();
        try{await jobs.RecordLabourAsync(actor,id,expected,amount.Value,reason,ct);return RedirectToAction(nameof(Card),new{id});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(KeyNotFoundException){return NotFound();}
        catch(FreshProductConflictException){return Conflict("Labour cost changed. Reload.");}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }
}
