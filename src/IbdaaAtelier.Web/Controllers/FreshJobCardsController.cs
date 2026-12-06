using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IbdaaAtelier.Web.Controllers;

[Route("FreshAuth/JobCards/[action]")]
[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class FreshJobCardsController(FreshJobCardService jobs):Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(long? before,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshJobCardService.CanRead(actor))return StatusCode(403);
        if(!ModelState.IsValid||before is <=0)return BadRequest();
        try{return View(await jobs.ReadAsync(actor,null,before,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }

    [HttpGet]
    public async Task<IActionResult> Card(long id,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshJobCardService.CanRead(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0)return BadRequest();
        try{return View(await jobs.ReadAsync(actor,id,null,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(KeyNotFoundException){return NotFound();}
    }
}
