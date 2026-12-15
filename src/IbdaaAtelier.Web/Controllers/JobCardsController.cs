using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IbdaaAtelier.Web.Controllers;

[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class JobCardsController(FreshJobCardService jobs):Controller
{
    [HttpGet("/production")]
    public async Task<IActionResult> Index(long? before,CancellationToken ct,string? search=null,byte? stage=null,byte? scope=null,byte priority=0)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshJobCardService.CanRead(actor))return StatusCode(403);
        if(!ModelState.IsValid||before is <=0)return BadRequest();
        try{return View(actor.Role==FreshRole.Tailor?await jobs.ReadAsync(actor,null,before,ct,search,stage,scope??1,priority):await jobs.ReadAsync(actor,null,before,ct,search));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest("Invalid job filter.");}
    }

    [HttpGet("/production/card")]
    public async Task<IActionResult> Card(long id,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshJobCardService.CanRead(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0)return BadRequest();
        try{ViewData["CanApproveSchedule"]=FreshJobCardService.CanApproveSchedule(actor);ViewData["CanUpdate"]=FreshJobCardService.CanUpdate(actor);ViewData["CanQC"]=FreshJobCardService.CanQC(actor);return View(await jobs.ReadAsync(actor,id,null,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(KeyNotFoundException){return NotFound();}
    }

    [HttpGet("/production/photo")]
    public async Task<IActionResult> Photo(long id,[FromServices] IConfiguration configuration,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshJobCardService.CanRead(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0)return BadRequest();
        try
        {
            var image=(await jobs.ReadAsync(actor,id,null,ct)).ReferencePhoto;
            var root=configuration["FreshAuth:ImageDirectory"];
            if(image?.LocalName is not string name||string.IsNullOrWhiteSpace(root)||!System.IO.Path.IsPathFullyQualified(root))return NotFound();
            var path=System.IO.Path.Combine(root,name);var file=new FileInfo(path);
            if(!file.Exists||file.Length<=0||file.Length>25L*1024*1024||file.LinkTarget is not null)return NotFound();
            Response.Headers["X-Content-Type-Options"]="nosniff";return PhysicalFile(path,image.ContentType);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(KeyNotFoundException){return NotFound();}
    }

    [HttpPost("/production/reassign"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Reassign(long id,string expected,int target,string? reason,bool confirmed,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshJobCardService.CanReassign(actor))return StatusCode(403);
        var ar=System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ar";
        if(!ModelState.IsValid||!confirmed)return BadRequest(ar?"أكد تغيير الخياط.":"Confirm the tailor change.");
        try{await jobs.ReassignAsync(actor,id,expected,target,reason,ct);return RedirectToAction(nameof(Card),new{id});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(KeyNotFoundException){return NotFound();}
        catch(FreshProductConflictException){return Conflict(ar?"تغير العمل أو بدأت الخياطة. أعد تحميل البطاقة.":"Job changed or tailoring has started. Reload the card.");}
        catch(ArgumentException){return BadRequest(ar?"اختر خياطاً مؤهلاً وتحقق من التقويم والسبب.":"Select an eligible tailor and check the calendar and reason.");}
        catch(InvalidOperationException ex) when(ex.Message=="Insufficient capacity before delivery."){return BadRequest(ar?"لا توجد طاقة كافية قبل موعد التسليم. اختر خياطاً آخر أو عدل الموعد أولاً.":"Not enough capacity before delivery. Select another tailor or revise the delivery date first.");}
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

    [HttpPost("/production/correct-measurement"),ValidateAntiForgeryToken]
    public async Task<IActionResult> CorrectMeasurement(long id,string expected,int measurement,string? value,string? reason,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshJobCardService.CanUpdate(actor))return StatusCode(403);
        var ar=System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ar";
        if(!ModelState.IsValid)return BadRequest(ar?"تحقق من القياس والسبب.":"Check the measurement and reason.");
        try{await jobs.CorrectMeasurementAsync(actor,id,expected,measurement,value,reason,ct);return RedirectToAction(nameof(Card),new{id});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(KeyNotFoundException){return NotFound();}
        catch(FreshProductConflictException){return Conflict(ar?"تغير العمل أو انتقل للفحص. أعد تحميل البطاقة.":"Job changed or is awaiting/completed QC. Reload the card.");}
        catch(ArgumentException){return BadRequest(ar?"أدخل قياساً صحيحاً ضمن الحدود وسبب التعديل.":"Enter a valid measurement within its limits and a correction reason.");}
    }

    [HttpPost("/production/quality-check"),ValidateAntiForgeryToken]
    public async Task<IActionResult> QualityCheck(long id,string expected,bool? pass,string? reason,CancellationToken ct,int? reworkMinutes=null)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshJobCardService.CanQC(actor))return StatusCode(403);
        if(!ModelState.IsValid||pass is null)return BadRequest();
        try{await jobs.QualityCheckAsync(actor,id,expected,pass.Value,reason,ct,reworkMinutes);return RedirectToAction(nameof(Card),new{id});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(KeyNotFoundException){return NotFound();}
        catch(FreshProductConflictException){return Conflict("Job changed or QC transition not permitted. Reload.");}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }

    [HttpPost("/production/record-labour"),ValidateAntiForgeryToken]
    public async Task<IActionResult> RecordLabour(long id,string expected,decimal? amount,string? reason,bool confirmed,CancellationToken ct,bool? noMaterialConfirmed=null)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshJobCardService.CanViewCosts(actor))return StatusCode(403);
        if(!ModelState.IsValid||!confirmed||amount is null)return BadRequest();
        try{await jobs.RecordLabourAsync(actor,id,expected,amount.Value,reason,ct,noMaterialConfirmed);return RedirectToAction(nameof(Card),new{id});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(KeyNotFoundException){return NotFound();}
        catch(FreshProductConflictException){return Conflict("Labour cost changed. Reload.");}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }
}
