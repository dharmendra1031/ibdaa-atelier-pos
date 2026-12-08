using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IbdaaAtelier.Web.Controllers;

[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class MaterialsController(FreshProductService products):Controller
{
    [HttpGet("/materials")]
    public async Task<IActionResult> Index(int? id,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManageMaterials(actor))return StatusCode(403);
        if(!ModelState.IsValid||id is <=0)return BadRequest();
        try
        {
            var page=await products.MaterialMasterAsync(actor,0,id,null,null,null,null,null,null,null,null,null,null,null,ct);
            return id.HasValue&&page?.Selected is null?NotFound():View(page);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshProductConflictException){return Conflict("Reload master.");}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }
    [HttpPost("/materials/save-material"),ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveMaterial(int? id,string? expected,string code,string name,string? nameAr,byte type,byte unit,string? colour,string? colourAr,string? spec,decimal threshold,bool active,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManageMaterials(actor))return StatusCode(403);
        if(!ModelState.IsValid||!Request.Form.ContainsKey("active")||!Request.Form.ContainsKey("threshold"))return BadRequest();
        try
        {
            await products.MaterialMasterAsync(actor,id.HasValue?(byte)2:(byte)1,id,expected,code,name,nameAr,type,unit,colour,colourAr,spec,threshold,active,ct);
            return RedirectToAction(nameof(Index));
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshProductConflictException){return Conflict("Duplicate, immutable identity or stale material.");}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }

    [HttpGet("/suppliers")]
    public async Task<IActionResult> Suppliers(int? id,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManageMaterials(actor))return StatusCode(403);
        if(!ModelState.IsValid||id is <=0)return BadRequest();
        try
        {
            var page=await products.SupplierMasterAsync(actor,0,id,null,null,null,null,null,null,null,null,null,null,null,ct);
            return id.HasValue&&page?.Selected is null?NotFound():View(page);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshProductConflictException){return Conflict("Reload master.");}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }
    [HttpPost("/suppliers/save"),ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSupplier(int? id,string? expected,string code,string name,string? nameAr,string country,byte type,string? contact,string? phone,string? email,string? address,bool active,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManageMaterials(actor))return StatusCode(403);
        if(!ModelState.IsValid||!Request.Form.ContainsKey("active"))return BadRequest();
        try
        {
            await products.SupplierMasterAsync(actor,id.HasValue?(byte)2:(byte)1,id,expected,code,name,nameAr,country,type,contact,phone,email,address,active,ct);
            return RedirectToAction(nameof(Suppliers));
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshProductConflictException){return Conflict("Duplicate, immutable identity or stale supplier.");}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }
}
