using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IbdaaAtelier.Web.Controllers;

[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class TailorsController(FreshProductService products):Controller
{
    [HttpGet("/tailors")]
    public async Task<IActionResult> Index(int? id,[FromServices] IbdaaAtelier.Web.Data.Alteration.AlterationCapacityService alteration,CancellationToken ct,DateOnly? date=null)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManageTailors(actor))return StatusCode(403);
        if(!ModelState.IsValid||id is <=0)return BadRequest();
        try
        {
            ViewData["CanCreateTailor"]=FreshUserService.CanManageStaff(actor);
            var page=await products.TailorMasterAsync(actor,0,id,null,null,null,null,null,null,null,ct,date);
            if(id.HasValue&&page?.Selected is null)return NotFound();
            if(page?.Selected is {Active:true}&&IbdaaAtelier.Web.Data.Alteration.AlterationCapacityService.CanManage(actor))
                ViewData["AlterationSkills"]=await alteration.ReadAsync(actor,id,ct);
            return View(page);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
        catch(FreshProductConflictException){return Conflict("Reload tailor configuration.");}
    }

    [HttpPost("/tailors/save-calendar"),ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveCalendar(int id,string expected,short? daily,int[] weeklyOff,string? leave,CancellationToken ct,int? hours=null,int? extraMinutes=null,FreshTailorSkillEdit[]? skills=null,DateOnly? date=null,bool alterationSubmitted=false,string? alterationExpected=null,int[]? alterationSkills=null)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManageTailors(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0||(date.HasValue&&(date.Value.Year<2000||date.Value.Year>2100))||weeklyOff is null||weeklyOff.Length>6||weeklyOff.Any(x=>x<0||x>6)||weeklyOff.Distinct().Count()!=weeklyOff.Length)return BadRequest();
        try
        {
            if(hours.HasValue||extraMinutes.HasValue)
            {
                if(hours is null or <0 or >24||extraMinutes is null or <0 or >59||hours*60+extraMinutes is <1 or >1440||daily.HasValue)
                    return BadRequest("Enter valid working hours and minutes.");
                daily=(short)(hours.Value*60+extraMinutes.Value);
                await products.TailorMasterAsync(actor,3,id,expected,daily,(byte)weeklyOff.Sum(x=>1<<x),leave??"",null,null,null,ct,skills:skills??[],alterationSkills:alterationSubmitted?alterationSkills??[]:null,alterationExpected:alterationExpected);
            }
            else if(alterationSubmitted)return BadRequest();
            else await products.TailorMasterAsync(actor,1,id,expected,daily,(byte)weeklyOff.Sum(x=>1<<x),leave??"",null,null,null,ct);
            return RedirectToAction(nameof(Index),new{id,date});
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
        catch(FreshProductConflictException){return Conflict("Tailor changed or booked work conflicts; reload.");}
    }

    [HttpPost("/tailors/save-skill"),ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSkill(int id,string expected,int category,short? minutes,bool active,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManageTailors(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0||category<=0||!Request.Form.ContainsKey("active"))return BadRequest();
        try
        {
            await products.TailorMasterAsync(actor,2,id,expected,null,null,null,category,minutes,active,ct);
            return RedirectToAction(nameof(Index),new{id});
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
        catch(FreshProductConflictException){return Conflict("Tailor changed or booked work conflicts; reload.");}
    }
}
