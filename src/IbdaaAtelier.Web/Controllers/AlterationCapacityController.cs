using System.Globalization;
using IbdaaAtelier.Web.Data.Alteration;
using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IbdaaAtelier.Web.Controllers;

[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class AlterationCapacityController(AlterationCapacityService capacity):Controller
{
    private static string T(string en,string ar)=>CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ar"?ar:en;
    [HttpGet("/alteration-capacity")]
    public async Task<IActionResult> Index(int? id,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!AlterationCapacityService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id is <=0)return BadRequest();
        try{var page=await capacity.ReadAsync(actor,id,ct);return id.HasValue&&!page.Staff.Any(x=>x.Id==id)?NotFound():View(page);}
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpPost("/alteration-capacity"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(int id,string? expected,int[]? skills,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!AlterationCapacityService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||Request.Form.ContainsKey("daily")||Request.Form.ContainsKey("off")||Request.Form.ContainsKey("leave"))return BadRequest(T("Edit the shared calendar in Tailor Master.","عدّل التقويم المشترك في سجل الخياطين."));
        try{await capacity.SaveAsync(actor,id,expected,skills??[],ct);return RedirectToAction(nameof(Index),new{id});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest(T("Check alteration skills and the shared tailor calendar.","تحقق من دقائق العمل والمهارات وتواريخ الإجازة."));}
        catch(AlterationCapacityConflictException){return Conflict(T("Capacity changed. Reload before saving.","تم تغيير الطاقة. أعد تحميل الصفحة قبل الحفظ."));}
    }
}
