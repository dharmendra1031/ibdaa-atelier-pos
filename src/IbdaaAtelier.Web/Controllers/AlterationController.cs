using System.Globalization;
using IbdaaAtelier.Web.Data.Alteration;
using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using IbdaaAtelier.Web.Services;

namespace IbdaaAtelier.Web.Controllers;

[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class AlterationController(AlterationService services,ProductImageFiles files,IConfiguration configuration) : Controller
{
    private static string T(string en,string ar)=>CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ar"?ar:en;
    [HttpGet("/alteration-master")]
    public async Task<IActionResult> Index(string? search,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!AlterationService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest();
        try { ViewData["Search"]=search; return View(await services.ReadAsync(actor,null,search,ct)); }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest();}
    }
    [HttpGet("/alteration-master/edit")]
    public async Task<IActionResult> Edit(int? id,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!AlterationService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id is <=0)return BadRequest();
        try
        {
            var form=id.HasValue?(await services.ReadAsync(actor,id,null,ct)).SingleOrDefault():new AlterationModel();
            return form is null?NotFound():View(form);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpGet("/alteration-master/image")]
    public async Task<IActionResult> Image(int id,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!AlterationService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0)return BadRequest();
        try
        {
            var service=(await services.ReadAsync(actor,id,null,ct)).SingleOrDefault();
            var image=ProductImageFiles.ResolveStored(configuration["FreshAuth:ImageDirectory"],service?.ImageName,"alteration");
            if(image is null)return NotFound();
            Response.Headers["X-Content-Type-Options"]="nosniff";
            return PhysicalFile(image.Value.Path,image.Value.ContentType);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }

    [HttpPost("/alteration-master/edit"),ValidateAntiForgeryToken,RequestSizeLimit(6*1024*1024)]
    public async Task<IActionResult> Edit(AlterationModel form,CancellationToken ct,IFormFile? image=null,bool removeImage=false)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!AlterationService.CanManage(actor))return StatusCode(403);
        string? written=null;
        if(image is not null&&removeImage)ModelState.AddModelError("",T("Choose replace or remove, not both.","اختر الاستبدال أو الإزالة فقط."));
        if(ModelState.IsValid)
        {
            try
            {
                if(image is not null)
                {
                    var stored=await files.StoreAsync(configuration["FreshAuth:ImageDirectory"],"alteration",image,ct);
                    written=stored.FullPath;
                }
                await services.SaveAsync(actor,form,ct,image is not null||removeImage,written is null?null:Path.GetFileName(written));
                // Keep former files for existing backups. Do not delete them before or after a potentially ambiguous commit.
                return RedirectToAction(nameof(Index));
            }
            catch(UnauthorizedAccessException){if(written is not null)ProductImageFiles.Cleanup([written]);return StatusCode(403);}
            catch(AlterationConflictException){Response.StatusCode=409;ModelState.AddModelError("",T("Service changed. Reload before saving.","تم تعديل الخدمة. أعد تحميلها قبل الحفظ."));}
            catch(AlterationDuplicateException){ModelState.AddModelError("",T("Service name already exists.","اسم الخدمة موجود بالفعل."));}
            catch(ArgumentException){ModelState.AddModelError("",T("Check price, duration, measurements and image (JPG, PNG or WebP, up to 5 MB).","تحقق من السعر والمدة والقياسات والصورة (حتى ٥ ميغابايت)."));}
            catch(IOException){ModelState.AddModelError("",T("Image storage unavailable.","تخزين الصور غير متاح."));}
            if(written is not null)ProductImageFiles.Cleanup([written]);
        }
        if(form.Id is >0)form.ImageName=(await services.ReadAsync(actor,form.Id,null,ct)).SingleOrDefault()?.ImageName;
        return View(form);
    }
}
