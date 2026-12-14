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
    public IActionResult Index(int? id)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!AlterationCapacityService.CanManage(actor)||!FreshProductService.CanManageTailors(actor))return StatusCode(403);
        if(!ModelState.IsValid||id is <=0)return BadRequest();
        return RedirectToAction("Index","Tailors",new{id});
    }
    [HttpPost("/alteration-capacity"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(int id,string? expected,int[]? skills,CancellationToken ct,DateOnly? date=null)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!AlterationCapacityService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||Request.Form.ContainsKey("daily")||Request.Form.ContainsKey("off")||Request.Form.ContainsKey("leave"))return BadRequest(T("Edit the shared calendar in Tailor Master.","عدّل التقويم المشترك في سجل الخياطين."));
        try{await capacity.SaveAsync(actor,id,expected,skills??[],ct);return RedirectToAction("Index","Tailors",new{id,date},"alteration-skills");}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest(T("Check alteration skills and the shared tailor calendar.","تحقق من دقائق العمل والمهارات وتواريخ الإجازة."));}
        catch(AlterationCapacityConflictException){return Conflict(T("Skills changed or booked work conflicts. Reload before saving.","تم تغيير الطاقة. أعد تحميل الصفحة قبل الحفظ."));}
    }
}
