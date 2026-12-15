using System.Text.Json;
using IbdaaAtelier.Web.Data.Catalogue;
using IbdaaAtelier.Web.Data.Fresh;
using IbdaaAtelier.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IbdaaAtelier.Web.Controllers;

[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class ProductsController(FreshProductService products,CategoryService categories,ProductService catalogue,
    ProductImageFiles files,IConfiguration configuration,FreshPurchaseService purchases):Controller
{
    private static readonly JsonSerializerOptions JsonOptions=new(JsonSerializerDefaults.Web);
    private FreshAuthIdentity Actor()=>FreshHttpSession.Read(User) is { } actor&&FreshProductService.CanManage(actor)
        ?actor:throw new UnauthorizedAccessException();

    [HttpGet("/measurement-master")]
    public async Task<IActionResult> Measurements(CancellationToken ct,string? search=null)
    {
        try
        {
            var measurements=(await categories.ReferencesAsync(Actor(),ct)).Measurements;
            var query=search?.Trim();
            if(!string.IsNullOrEmpty(query))
                measurements=measurements.Where(m=>m.Name.Contains(query,StringComparison.OrdinalIgnoreCase)||
                    m.NameAr.Contains(query,StringComparison.OrdinalIgnoreCase)||m.Code.Contains(query,StringComparison.OrdinalIgnoreCase)).ToArray();
            return View("~/Views/Catalogue/MeasurementMaster.cshtml",measurements);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }

    [HttpPost("/measurement-master"),ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveMeasurement(string name,string nameAr,byte inputType,CancellationToken ct)
    {
        try
        {
            var actor=Actor();
            if(!ModelState.IsValid)throw new ArgumentException("Invalid measurement.");
            await categories.CreateMeasurementAsync(actor,name,nameAr,inputType,ct);
            TempData["MeasurementSuccess"]="1";
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){TempData["MeasurementError"]="1";}
        catch(CatalogueConflictException){TempData["MeasurementError"]="1";}
        return RedirectToAction(nameof(Measurements));
    }

    [HttpGet("/categories")]
    public async Task<IActionResult> Categories(string? search,int? before,CancellationToken ct)
    {
        try{return View("~/Views/Catalogue/CategoryList.cshtml",await categories.ListAsync(Actor(),search,before,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest();}
    }

    [HttpGet("/categories/create")]
    public async Task<IActionResult> CreateCategory(CancellationToken ct)
    {
        try{return await CategoryEditor(Actor(),new(null,null,"","",0,true,[]),ct);}
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }

    [HttpGet("/categories/edit")]
    public async Task<IActionResult> EditCategory(int id,CancellationToken ct)
    {
        try
        {
            var actor=Actor();
            var form=await categories.GetAsync(actor,id,ct);
            return form is null?NotFound():await CategoryEditor(actor,form,ct);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest();}
    }

    [HttpPost("/categories/create"),HttpPost("/categories/edit"),ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveCategory([FromForm]string payload,CancellationToken ct)
    {
        CatalogueCategoryForm? form=null;
        try
        {
            var actor=Actor();
            form=JsonSerializer.Deserialize<CatalogueCategoryForm>(payload,JsonOptions)??throw new ArgumentException("Missing category.");
            if(form.Id.HasValue!=string.Equals(Request.Path.Value,"/categories/edit",StringComparison.OrdinalIgnoreCase))return BadRequest();
            if(form.Measurements is null)throw new ArgumentException("Invalid measurements.");
            // New category fields use the existing transactional create-or-reuse resolver.
            // Generate identities on the server; the editor never asks the user for a code.
            form=form with { Measurements=form.Measurements.Select(x=>x.MeasurementId.HasValue?x:
                x with { Code="M-"+Guid.NewGuid().ToString("N").ToUpperInvariant() }).ToArray() };
            await categories.SaveAsync(actor,form,ct);
            return RedirectToAction(nameof(Categories));
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(JsonException){return BadRequest("Invalid category form.");}
        catch(ArgumentException ex){ModelState.AddModelError("",ex.Message);}
        catch(CatalogueConflictException ex){Response.StatusCode=409;ModelState.AddModelError("",ex.Message);}
        return form is null?BadRequest():await CategoryEditor(Actor(),form,ct);
    }

    private async Task<IActionResult> CategoryEditor(FreshAuthIdentity actor,CatalogueCategoryForm form,CancellationToken ct)
        =>View("~/Views/Catalogue/CategoryForm.cshtml",new CatalogueCategoryEditor(form,await categories.ReferencesAsync(actor,ct)));

    [HttpGet("/products")]
    public async Task<IActionResult> Index(string? search,int? before,CancellationToken ct,int? categoryId=null,byte? type=null,bool? active=null)
    {
        try{return View("~/Views/Catalogue/ProductList.cshtml",await catalogue.ListAsync(Actor(),search,before,categoryId,type,active,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest();}
    }

    [HttpGet("/products/create")]
    public async Task<IActionResult> Create(int? categoryId,CancellationToken ct)
    {
        try
        {
            var actor=Actor();
            var refs=await categories.ReferencesAsync(actor,ct);
            if(categoryId.HasValue&&!refs.Categories.Any(x=>x.Id==categoryId&&x.IsActive))return BadRequest("Invalid category.");
            var form=new CatalogueProductForm(null,null,categoryId??0,"","","",null,null,2,0,null,null,false,false,true,[],[],[],[],[]);
            await LoadMaterialEditor(actor,form,ct);
            return View("~/Views/Catalogue/ProductForm.cshtml",new CatalogueProductEditor(form,refs));
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }

    [HttpGet("/products/edit")]
    public async Task<IActionResult> Edit(int id,CancellationToken ct)
    {
        try
        {
            var actor=Actor();
            var form=await catalogue.GetAsync(actor,id,ct);
            return form is null?NotFound():await ProductEditor(actor,form,ct);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest();}
    }

    [HttpPost("/products/create"),HttpPost("/products/edit"),ValidateAntiForgeryToken,RequestSizeLimit(26*1024*1024)]
    public async Task<IActionResult> SaveProduct([FromForm]string payload,List<IFormFile>? images,[FromForm]int? newPrimaryPhotoIndex,CancellationToken ct,[FromForm]string? materialPayload=null)
    {
        CatalogueProductForm? form=null;
        FreshMaterialRequirementInput[]? selectedMaterials=null;
        var written=new List<string>();
        bool saveStarted=false;
        try
        {
            var actor=Actor();
            form=JsonSerializer.Deserialize<CatalogueProductForm>(payload,JsonOptions)??throw new ArgumentException("Missing product.");
            if(form.Id.HasValue!=string.Equals(Request.Path.Value,"/products/edit",StringComparison.OrdinalIgnoreCase))return BadRequest();
            if(form.Measurements is null)throw new ArgumentException("Invalid measurements.");
            if(form.Type is not (1 or 2))return BadRequest("Use Alteration Master for alteration services.");
            if(materialPayload is not null)
            {
                if(!FreshPurchaseService.CanManageRequirements(actor))return StatusCode(403);
                if(form.Type!=2||materialPayload.Length>32768)throw new ArgumentException("Invalid material mapping.");
                selectedMaterials=JsonSerializer.Deserialize<FreshMaterialRequirementInput[]>(materialPayload,new JsonSerializerOptions(JsonSerializerDefaults.Web){UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow})??throw new ArgumentException("Invalid material mapping.");
            }
            if(form.Measurements.Any(x=>x.MeasurementId is null))
                throw new ArgumentException("Create measurements in Measurement Master before adding them.");
            if(!form.Id.HasValue&&string.IsNullOrWhiteSpace(form.Code))
                form=form with { Code="P-"+Guid.NewGuid().ToString("N")[..26].ToUpperInvariant() };
            if(images?.Count>5)throw new ArgumentException("Choose at most five new images per save.");
            if(!ModelState.IsValid||newPrimaryPhotoIndex is int index&&(index<0||index>=(images?.Count??0)))
                throw new ArgumentException("Invalid primary photo selection.");
            var paths=new List<string>();
            var root=configuration["FreshAuth:ImageDirectory"];
            if(images?.Count>0)
            {
                if(string.IsNullOrWhiteSpace(root)||!Path.IsPathFullyQualified(root)||!Directory.Exists(root))
                    throw new IOException("Product image storage unavailable.");
                foreach(var image in images)
                {
                    var stored=await files.StoreAsync(root,"product",image,ct);
                    written.Add(stored.FullPath);
                    paths.Add(stored.PublicPath);
                }
            }
            saveStarted=true;
            await catalogue.SaveAsync(actor,form,paths,ct,newPrimaryPhotoIndex,selectedMaterials);
            return RedirectToAction(nameof(Index));
        }
        catch(UnauthorizedAccessException){ProductImageFiles.Cleanup(written);return StatusCode(403);}
        catch(JsonException){ProductImageFiles.Cleanup(written);return BadRequest("Invalid product form.");}
        catch(ArgumentException ex){ProductImageFiles.Cleanup(written);ModelState.AddModelError("",ex.Message);}
        catch(CatalogueConflictException ex){ProductImageFiles.Cleanup(written);Response.StatusCode=409;ModelState.AddModelError("",ex.Message);}
        catch(IOException){if(!saveStarted)ProductImageFiles.Cleanup(written);ModelState.AddModelError("","Product image storage unavailable.");}
        catch{if(!saveStarted)ProductImageFiles.Cleanup(written);throw;}
        return form is null?BadRequest():await ProductEditor(Actor(),form,ct,selectedMaterials);
    }

    private async Task<IActionResult> ProductEditor(FreshAuthIdentity actor,CatalogueProductForm form,CancellationToken ct,IReadOnlyList<FreshMaterialRequirementInput>? selected=null)
    {
        await LoadMaterialEditor(actor,form,ct,selected);
        return View("~/Views/Catalogue/ProductForm.cshtml",new CatalogueProductEditor(form,await categories.ReferencesAsync(actor,ct)));
    }

    private async Task LoadMaterialEditor(FreshAuthIdentity actor,CatalogueProductForm form,CancellationToken ct,IReadOnlyList<FreshMaterialRequirementInput>? selected=null)
    {
        if(!FreshPurchaseService.CanManageRequirements(actor)||form.Id.HasValue&&form.Type!=2)return;
        FreshMaterialRequirementsPage editor;
        if(form.Id is int id)
            editor=await purchases.RequirementsAsync(actor,id,ct);
        else
            editor=new(0,form.Name,"",[],(await purchases.ReferencesAsync(actor,ct)).Materials);
        if(selected is not null)
        {
            // Retain submitted values after a validation failure, including unavailable references.
            var rows=selected.Where(x=>x is not null).Take(200).Select(x=>
            {
                var material=editor.Materials.FirstOrDefault(m=>m.Id==x.MaterialId);
                var existing=editor.Rows.FirstOrDefault(m=>m.MaterialId==x.MaterialId);
                return new FreshMaterialRequirement(x.MaterialId,material?.Name??existing?.Name??("#"+x.MaterialId),material?.UnitCode??existing?.Unit??"",x.Quantity);
            }).ToArray();
            editor=editor with {Rows=rows};
        }
        ViewData["MaterialEditor"]=editor;
    }

    [HttpGet("/products/gallery-image")]
    public async Task<IActionResult> GalleryImage(int id,int imageId,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0||imageId<=0)return BadRequest();
        try
        {
            var image=await products.GalleryImageAsync(actor,id,imageId,ct);
            var root=configuration["FreshAuth:ImageDirectory"];
            if(image?.LocalName is not string name||string.IsNullOrWhiteSpace(root)||!System.IO.Path.IsPathFullyQualified(root))
                return NotFound();
            var path=System.IO.Path.Combine(root,name);
            var file=new FileInfo(path);
            if(!file.Exists||file.Length<=0||file.Length>25L*1024*1024||file.LinkTarget is not null)return NotFound();
            Response.Headers["X-Content-Type-Options"]="nosniff";
            return PhysicalFile(path,image.ContentType);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }

    [HttpGet("/settings/delivery")]
    public async Task<IActionResult> DeliverySettings([FromServices] IbdaaAtelier.Web.Data.Alteration.AlterationSettingsService alteration,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManageSettings(actor))return StatusCode(403);
        try
        {
            ViewData["ShopSetup"]=await products.ShopSetupAsync(actor,0,null,null,ct);
            ViewData["AlterationPolicy"]=await alteration.ReadAsync(actor,ct);
            return View(await products.DeliverySettingsAsync(actor,0,null,null,null,null,null,null,ct));
        }
        catch(IbdaaAtelier.Web.Data.Alteration.AlterationSettingsConflictException){return Conflict("Alteration settings unavailable.");}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }
    [HttpPost("/settings/country-policy"),ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveCountryPolicy(byte country,string expected,short days,decimal? shipping,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManageSettings(actor))return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest();
        try{await products.DeliverySettingsAsync(actor,1,country,expected,days,shipping,null,null,ct);return RedirectToAction(nameof(DeliverySettings));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshProductConflictException){return Conflict("Policy changed; reload.");}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }
    [HttpPost("/settings/working-calendar"),ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveWorkingCalendar([FromForm] string calendarVersion,[FromForm] int[] workingDays,[FromForm] string? holidays,[FromForm] bool confirmed,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManageSettings(actor))return StatusCode(403);
        if(!ModelState.IsValid||!confirmed||workingDays is null||workingDays.Length is <1 or >7||workingDays.Any(x=>x<0||x>6)||workingDays.Distinct().Count()!=workingDays.Length)return BadRequest("Confirm valid working days.");
        var mask=(byte)workingDays.Sum(x=>1<<x);
        try{await products.DeliverySettingsAsync(actor,2,null,calendarVersion,null,null,mask,holidays??"",ct);return RedirectToAction(nameof(DeliverySettings));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshProductConflictException){return Conflict("Calendar changed or conflicts with existing production reservations. Reload and review booked work.");}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }

    [HttpPost("/settings/delivery-alerts"),ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveDeliveryAlerts(string expected,byte? alertDays,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManageSettings(actor))return StatusCode(403);
        if(!ModelState.IsValid||alertDays is null)return BadRequest("Invalid alert days.");
        try{await products.DeliverySettingsAsync(actor,3,null,expected,null,null,null,null,ct,alertDays);return RedirectToAction(nameof(DeliverySettings));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshProductConflictException){return Conflict("Settings changed; reload.");}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }

    [HttpGet("/settings")]
    public async Task<IActionResult> ShopProfile(CancellationToken ct,string? section=null)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManageSettings(actor))return StatusCode(403);
        if(section is not (null or "payments"))return BadRequest();
        ViewData["PaymentSection"]=section=="payments";
        try
        {
            var setup=await products.ShopSetupAsync(actor,0,null,null,ct);
            if(setup is not null&&section!="payments")
                ViewData["BrandLogo"]=await ProductImageFiles.ReadLogoDataUriAsync(configuration["FreshAuth:ImageDirectory"],setup.Brand.LogoName,ct);
            return View("ShopSetup",setup);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }
    [HttpPost("/settings/save"),ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveShopSetup(byte operation,string expected,string? store,bool confirmed,CancellationToken ct,string? businessName=null,string? businessNameAr=null,string? address=null,string? addressAr=null,string? mobile=null,string? email=null,string? footer=null,int[]? paymentMethods=null,bool? automaticTailorAssignment=null,bool? allowWalkInCustomer=null,string? website=null,string? whatsApp=null,IFormFile? logoFile=null,bool removeLogo=false)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManageSettings(actor))return StatusCode(403);
        if(!ModelState.IsValid||operation is not (1 or 5 or 6 or 8 or 10)||operation==10&&allowWalkInCustomer is null||operation==8&&automaticTailorAssignment is null||operation==5&&!confirmed||operation==6&&!Request.Form.ContainsKey("paymentMethodsSubmitted"))return BadRequest("Invalid setup request.");
        string? newLogoPath=null;
        bool saveStarted=false;
        try
        {
            if((logoFile is not null||removeLogo)&&operation!=5)return BadRequest("Invalid logo operation.");
            if(logoFile is not null&&removeLogo)return BadRequest("Choose replace or remove, not both.");
            FreshReceiptBrand? brand=null;
            if(operation==5)
            {
                // The model binder converts an explicitly blank optional input to null.
                // Only a legacy request that omits a field should retain its saved value.
                var hasWebsite=Request.Form.ContainsKey("website");
                var hasWhatsApp=Request.Form.ContainsKey("whatsApp");
                var prior=(await products.ShopSetupAsync(actor,0,null,null,ct))!;
                if(prior.Version!=expected)throw new FreshProductConflictException();
                string logoName=removeLogo?"":prior.Brand.LogoName;
                if(logoFile is not null)
                {
                    if(logoFile.Length>ProductImageFiles.MaxLogoBytes||logoFile.ContentType is not ("image/png" or "image/jpeg"))
                        throw new ArgumentException("Choose a PNG or JPEG logo up to 1 MB.");
                    var saved=await files.StoreAsync(configuration["FreshAuth:ImageDirectory"],"logo",logoFile,ct);
                    newLogoPath=saved.FullPath;
                    logoName=Path.GetFileName(saved.PublicPath);
                }
                brand=new FreshReceiptBrand(businessName??"",businessNameAr??"",address??"",addressAr??"",mobile??"",email??"",footer??"")
                {
                    Website=hasWebsite?website??"":prior.Brand.Website,
                    WhatsApp=hasWhatsApp?whatsApp??"":prior.Brand.WhatsApp,
                    LogoName=logoName
                };
            }
            saveStarted=true;
            await products.ShopSetupAsync(actor,operation,expected,store,ct,brand,operation==6?paymentMethods??[]:null,automaticTailorAssignment,allowWalkInCustomer);
            return operation==8?RedirectToAction(nameof(DeliverySettings)):operation==6?RedirectToAction(nameof(ShopProfile),new{section="payments"}):RedirectToAction(nameof(ShopProfile));
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshProductConflictException){if(newLogoPath is not null)ProductImageFiles.Cleanup([newLogoPath]);return Conflict("Shop settings changed. Reload.");}
        catch(ArgumentException ex){if(newLogoPath is not null)ProductImageFiles.Cleanup([newLogoPath]);return BadRequest(ex.Message);}
        catch(IOException){if(!saveStarted&&newLogoPath is not null)ProductImageFiles.Cleanup([newLogoPath]);return StatusCode(503,"Logo storage unavailable.");}
        catch{if(!saveStarted&&newLogoPath is not null)ProductImageFiles.Cleanup([newLogoPath]);throw;}
    }
}
