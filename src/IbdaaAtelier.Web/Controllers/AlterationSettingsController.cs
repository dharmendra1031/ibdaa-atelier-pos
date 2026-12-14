using System.Globalization;
using IbdaaAtelier.Web.Data.Alteration;
using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IbdaaAtelier.Web.Controllers;

[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class AlterationSettingsController(AlterationSettingsService settings):Controller
{
    private static string T(string en,string ar)=>CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ar"?ar:en;
    [HttpGet("/settings/alteration")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!AlterationSettingsService.CanManage(actor))return StatusCode(403);
        try
        {
            ViewData["CanManageCapacity"]=AlterationCapacityService.CanManage(actor);
            return View(await settings.ReadAsync(actor,ct));
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(AlterationSettingsConflictException){return Conflict(T("Alteration settings unavailable.","إعدادات التعديل غير متوفرة."));}
    }
    [HttpPost("/settings/alteration"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(string? expected,bool? automatic,int? kuwaitDays,int? gccDays,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!AlterationSettingsService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest(T("Invalid settings.","إعدادات غير صالحة."));
        try{await settings.SaveAsync(actor,expected,automatic,kuwaitDays,gccDays,ct);return RedirectToAction(nameof(Index));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest(T("Select assignment mode and enter 1 to 180 working days.","حدد طريقة التعيين وأدخل من يوم إلى ١٨٠ يوم عمل."));}
        catch(AlterationSettingsConflictException){return Conflict(T("Settings changed. Reload before saving.","تم تغيير الإعدادات. أعد تحميل الصفحة قبل الحفظ."));}
    }
}
