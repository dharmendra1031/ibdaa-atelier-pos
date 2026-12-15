using IbdaaAtelier.Web.Data.Fresh;
using IbdaaAtelier.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;

namespace IbdaaAtelier.Web.Controllers;

[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class ReportsController(FreshProductService products):Controller
{
    [HttpGet("/reports")]
    public async Task<IActionResult> Index(DateTime? from,DateTime? to,byte? stage,byte? channel,int? tailor,
        CancellationToken ct,string? export=null)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanViewOrderFollowup(actor))return StatusCode(403);
        if(!ModelState.IsValid||export is not (null or "pdf" or "xlsx"))return BadRequest();
        try
        {
            var report=await products.OrderFollowupAsync(actor,from,to,stage,channel,tailor,ct);
            if(export is null)return View(report);
            var ar=CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ar";
            if(report.Truncated)return BadRequest(ar?"حدد فترة أو فلاتر أضيق للتصدير الكامل.":"Narrow the filters to export all matching rows.");
            var format=export=="pdf"?"PDF":"EXCELOPENXML";
            var bytes=OperationalReportService.RenderOrderFollowup(report,ar,format,
                HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>().ContentRootPath);
            return File(bytes,export=="pdf"?"application/pdf":"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                $"OrderFollowup-{report.From:yyyyMMdd}-{report.To:yyyyMMdd}.{export}");
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest();}
    }
    [HttpGet("/reports/job-profitability")]
    public async Task<IActionResult> Profitability(DateTime? from,DateTime? to,int? tailor,byte? kind,string? search,byte? costing,
        CancellationToken ct,string? export=null)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanViewJobProfitability(actor))return StatusCode(403);
        if(!ModelState.IsValid||export is not (null or "pdf" or "xlsx"))return BadRequest();
        try
        {
            var report=await products.JobProfitabilityAsync(actor,from,to,tailor,kind,search,costing,ct);
            if(export is null)return View(report);
            if(report.Truncated)return BadRequest("Narrow the filters to export all matching jobs.");
            var ar=CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ar";
            var bytes=OperationalReportService.RenderJobProfitability(report,ar,export=="pdf"?"PDF":"EXCELOPENXML",
                HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>().ContentRootPath);
            return File(bytes,export=="pdf"?"application/pdf":"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                $"JobProfitability-{report.From:yyyyMMdd}-{report.To:yyyyMMdd}.{export}");
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest();}
    }
}
