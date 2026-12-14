using System.Globalization;
using IbdaaAtelier.Web.Data.Alteration;
using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IbdaaAtelier.Web.Controllers;

[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class AlterationBookingController(AlterationBookingService booking):Controller
{
    private static string T(string en,string ar)=>CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ar"?ar:en;
    [HttpGet("/alteration-booking")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!AlterationBookingService.CanBook(actor))return StatusCode(403);
        try
        {
            ViewData["CanApprovePrice"]=AlterationBookingService.CanApprovePrice(actor);
            ViewData["RequestKey"]=Guid.NewGuid();
            return View(await booking.CatalogueAsync(actor,ct));
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpPost("/alteration-booking"),ValidateAntiForgeryToken,RequestSizeLimit(524288)]
    public async Task<IActionResult> Save(Guid requestKey,string? customer,string? mobile,string? payload,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!AlterationBookingService.CanBook(actor))return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest(T("Invalid draft.","مسودة غير صالحة."));
        try{return RedirectToAction(nameof(Draft),new{id=await booking.SaveAsync(actor,requestKey,customer,mobile,payload,ct)});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(AlterationBookingConflictException){return Conflict(T("Service changed or request already used. Review the draft before retrying.","تم تغيير الخدمة أو استخدام الطلب. راجع المسودة قبل المحاولة."));}
        catch(AlterationBookingPriceException){return BadRequest(T("Review fixed price or obtain authorized final price.","راجع السعر الثابت أو احصل على اعتماد السعر النهائي."));}
        catch(ArgumentException){return BadRequest(T("Check customer details, prices and required current/target measurements.","تحقق من بيانات العميل والأسعار والقياسات الحالية والمطلوبة."));}
    }
    [HttpGet("/alteration-booking/draft")]
    public async Task<IActionResult> Draft(long id,CancellationToken ct,string? region=null)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!AlterationBookingService.CanBook(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0||(region is not null&&region is not ("KW" or "GCC")))return BadRequest();
        try{var result=await booking.ReadAsync(actor,id,ct,region);return result is null?NotFound():View(result);}
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
}
