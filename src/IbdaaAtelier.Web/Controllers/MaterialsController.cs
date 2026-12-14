using System.ComponentModel.DataAnnotations;
using System.Globalization;
using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using IbdaaAtelier.Web.Services;
namespace IbdaaAtelier.Web.Controllers;
[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class MaterialsController(FreshMaterialService materials,ProductImageFiles files,IConfiguration configuration) : Controller
{
    private static string T(string en,string ar)=>CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ar"?ar:en;
    [HttpGet("/materials")]
    public async Task<IActionResult> Index(string? search,bool? active,int? category,int? before,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);if(actor is null||!FreshMaterialService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest();
        try{return View(await materials.ReadAsync(actor,null,search,active,category,before,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest();}
    }
    [HttpGet("/materials/edit")]
    public async Task<IActionResult> Edit(int? id,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);if(actor is null||!FreshMaterialService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id is <=0)return BadRequest();
        try{var data=await materials.ReadAsync(actor,id,null,null,null,null,ct);ViewData["References"]=data;var form=id.HasValue?data.Rows.SingleOrDefault():new FreshMaterialForm();return form is null?NotFound():View(form);}
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpGet("/materials/image")]
    public async Task<IActionResult> Image(int id,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);if(actor is null||!FreshMaterialService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0)return BadRequest();
        try
        {
            var row=(await materials.ReadAsync(actor,id,null,null,null,null,ct)).Rows.SingleOrDefault();
            var image=ProductImageFiles.ResolveStored(configuration["FreshAuth:ImageDirectory"],row?.ImageName,"material");
            if(image is null)return NotFound();
            Response.Headers["X-Content-Type-Options"]="nosniff";
            return PhysicalFile(image.Value.Path,image.Value.ContentType);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }

    [HttpPost("/materials/edit"),ValidateAntiForgeryToken,RequestSizeLimit(6*1024*1024)]
    public async Task<IActionResult> Edit(FreshMaterialForm form,CancellationToken ct,IFormFile? image=null,bool removeImage=false)
    {
        var actor=FreshHttpSession.Read(User);if(actor is null||!FreshMaterialService.CanManage(actor))return StatusCode(403);
        string? written=null;
        if(image is not null&&removeImage)ModelState.AddModelError("",T("Choose replace or remove, not both.","اختر الاستبدال أو الإزالة فقط."));
        if(ModelState.IsValid)
        {
            try
            {
                if(image is not null)
                {
                    var stored=await files.StoreAsync(configuration["FreshAuth:ImageDirectory"],"material",image,ct);
                    written=stored.FullPath;
                }
                var id=await materials.SaveAsync(actor,form,ct,image is not null||removeImage,written is null?null:Path.GetFileName(written));
                return RedirectToAction(nameof(Index),new{search="MAT-"+id.ToString("D5",CultureInfo.InvariantCulture)});
            }
            catch(UnauthorizedAccessException){if(written is not null)ProductImageFiles.Cleanup([written]);return StatusCode(403);}
            catch(FreshMaterialConflictException){Response.StatusCode=409;ModelState.AddModelError("",T("Material changed. Reload the record.","تم تعديل المادة. أعد تحميل السجل."));}
            catch(FreshMaterialDuplicateException){ModelState.AddModelError("",T("Same category, name and colour already exists.","توجد مادة بنفس الفئة والاسم واللون."));}
            catch(FreshMaterialIdentityException){ModelState.AddModelError("",T("Base unit and tracking type cannot change.","لا يمكن تغيير الوحدة الأساسية أو نوع التتبع."));}
            catch(FreshMaterialReferenceException){ModelState.AddModelError("",T("Select active category, unit and colour.","اختر فئة ووحدة ولوناً نشطاً."));}
            catch(ArgumentException){ModelState.AddModelError("",T("Check unit precision, tracking and image (JPG, PNG or WebP, up to 5 MB).","تحقق من دقة الوحدة والتتبع. قطع القماش الفردية تستخدم المتر."));}
            catch(ValidationException){ModelState.AddModelError("",T("Check required fields.","تحقق من الحقول المطلوبة."));}
            catch(IOException){ModelState.AddModelError("",T("Image storage unavailable.","تخزين الصور غير متاح."));}
            if(written is not null)ProductImageFiles.Cleanup([written]);
        }
        else ModelState.AddModelError("",T("Check required fields and numeric values.","تحقق من الحقول المطلوبة والقيم الرقمية."));
        try{if(form.Id is >0)form.ImageName=(await materials.ReadAsync(actor,form.Id,null,null,null,null,ct)).Rows.SingleOrDefault()?.ImageName;ViewData["References"]=await materials.ReadAsync(actor,null,null,null,null,null,ct);return View(form);}
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
}
