using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace IbdaaAtelier.Web.Controllers;
[Route("FreshAuth/Pos/[action]")]
[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class FreshPosController(FreshProductService products):Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? search,int? before,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanBook(actor))return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest();
        try{ViewData["Search"]=search;return View(await products.PosSearchAsync(actor,search,before,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest();}
    }
    [HttpGet]
    public async Task<IActionResult> Item(int id,int? sizeId,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanBook(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0||sizeId is <=0)return BadRequest();
        try{var item=await products.PosItemAsync(actor,id,sizeId,ct);return item is null?NotFound():View(item);}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest();}
    }
}
