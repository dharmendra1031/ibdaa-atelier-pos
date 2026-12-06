using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IbdaaAtelier.Web.Controllers;

[Route("FreshAuth/ProductMaterials/[action]")]
[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class FreshProductMaterialsController(FreshProductService products):Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int? product,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManageMaterials(actor))return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest();
        try{return View(await products.ProductMaterialsAsync(actor,product,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }

    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(int product,int material,decimal qty,bool active,string? expected,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManageMaterials(actor))return StatusCode(403);
        if(!ModelState.IsValid||!Request.Form.ContainsKey("active"))return BadRequest();
        try
        {
            await products.SaveProductMaterialAsync(actor,product,material,qty,active,expected,ct);
            return RedirectToAction(nameof(Index),new{product});
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
        catch(FreshProductConflictException){return Conflict("Mapping changed. Reload.");}
    }
}
