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
    ProductImageFiles files,IConfiguration configuration):Controller
{
    private static readonly JsonSerializerOptions JsonOptions=new(JsonSerializerDefaults.Web);
    private FreshAuthIdentity Actor()=>FreshHttpSession.Read(User) is { } actor&&FreshProductService.CanManage(actor)
        ?actor:throw new UnauthorizedAccessException();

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
            var form=new CatalogueProductForm(null,null,categoryId??0,"","","",null,null,2,0,null,null,false,false,false,[],[],[],[],[]);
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
    public async Task<IActionResult> SaveProduct([FromForm]string payload,List<IFormFile>? images,CancellationToken ct)
    {
        CatalogueProductForm? form=null;
        var written=new List<string>();
        bool saveStarted=false;
        try
        {
            var actor=Actor();
            form=JsonSerializer.Deserialize<CatalogueProductForm>(payload,JsonOptions)??throw new ArgumentException("Missing product.");
            if(form.Id.HasValue!=string.Equals(Request.Path.Value,"/products/edit",StringComparison.OrdinalIgnoreCase))return BadRequest();
            if(images?.Count>5)throw new ArgumentException("Choose at most five new images per save.");
            var paths=new List<string>();
            var root=configuration["FreshAuth:ImageDirectory"];
            if(images?.Count>0)
            {
                if(string.IsNullOrWhiteSpace(root)||!Path.IsPathFullyQualified(root)||!Directory.Exists(root))
                    throw new IOException("Product image storage unavailable.");
                foreach(var image in images)
                {
                    var (content,extension)=await files.ReadAsync(image,ct);
                    var filename="product-"+Guid.NewGuid().ToString("N")+extension;
                    var full=Path.Combine(root,filename);
                    await using(var stream=new FileStream(full,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true))
                    {
                        written.Add(full);
                        await stream.WriteAsync(content,ct);
                        await stream.FlushAsync(ct);
                    }
                    paths.Add("uploads/ibdaa-manual/"+filename);
                }
            }
            saveStarted=true;
            await catalogue.SaveAsync(actor,form,paths,ct);
            return RedirectToAction(nameof(Index));
        }
        catch(UnauthorizedAccessException){Cleanup(written);return StatusCode(403);}
        catch(JsonException){Cleanup(written);return BadRequest("Invalid product form.");}
        catch(ArgumentException ex){Cleanup(written);ModelState.AddModelError("",ex.Message);}
        catch(CatalogueConflictException ex){Cleanup(written);Response.StatusCode=409;ModelState.AddModelError("",ex.Message);}
        catch(IOException){if(!saveStarted)Cleanup(written);ModelState.AddModelError("","Product image storage unavailable.");}
        catch{if(!saveStarted)Cleanup(written);throw;}
        return form is null?BadRequest():await ProductEditor(Actor(),form,ct);
    }

    private static void Cleanup(IEnumerable<string> paths)
    {
        foreach(var path in paths)
            try{System.IO.File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
    }

    private async Task<IActionResult> ProductEditor(FreshAuthIdentity actor,CatalogueProductForm form,CancellationToken ct)
        =>View("~/Views/Catalogue/ProductForm.cshtml",new CatalogueProductEditor(form,await categories.ReferencesAsync(actor,ct)));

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

    [HttpPost("/products/deactivate"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Deactivate(int id,string? version,bool confirmed,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0||!confirmed||string.IsNullOrWhiteSpace(version))return BadRequest("Confirm product deactivation.");
        try{await products.DeactivateAsync(actor,id,version,ct);return RedirectToAction(nameof(Detail),new{id});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshProductConflictException){return Conflict("Product state changed. Reload the details.");}
        catch(ArgumentException){return BadRequest("Invalid product version.");}
    }

    [HttpPost("/products/activate"),ValidateAntiForgeryToken]
    public async Task<IActionResult> Activate(int id,bool confirmed,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0||!confirmed)return BadRequest("Explicit catalogue confirmation required.");
        try{await products.ActivateAsync(actor,id,confirmed,ct);return RedirectToAction(nameof(Detail),new{id});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest("Check required product details, measurements and production time / تحقق من بيانات المنتج والقياسات ومدة العمل");}
    }

    [HttpGet("/settings/delivery")]
    public async Task<IActionResult> DeliverySettings(CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManageSettings(actor))return StatusCode(403);
        try{return View(await products.DeliverySettingsAsync(actor,0,null,null,null,null,null,null,ct));}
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
    public async Task<IActionResult> ShopProfile(CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManageSettings(actor))return StatusCode(403);
        try{return View("ShopSetup",await products.ShopSetupAsync(actor,0,null,null,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }
    [HttpPost("/settings/save"),ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveShopSetup(byte operation,string expected,string? store,bool confirmed,CancellationToken ct,string? businessName=null,string? businessNameAr=null,string? address=null,string? addressAr=null,string? mobile=null,string? email=null,string? footer=null)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManageSettings(actor))return StatusCode(403);
        if(!ModelState.IsValid||operation is not (1 or 5)||operation==5&&!confirmed)return BadRequest("Invalid setup request.");
        try{await products.ShopSetupAsync(actor,operation,expected,store,ct,operation==5?new FreshReceiptBrand(businessName??"",businessNameAr??"",address??"",addressAr??"",mobile??"",email??"",footer??""):null);return RedirectToAction(nameof(ShopProfile));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshProductConflictException){return Conflict("Shop settings changed. Reload.");}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }
}    [HttpGet("/settings/delivery")]
    public async Task<IActionResult> DeliverySettings(CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManageSettings(actor))return StatusCode(403);
        try{return View(await products.DeliverySettingsAsync(actor,0,null,null,null,null,null,null,ct));}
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
    public async Task<IActionResult> ShopProfile(CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManageSettings(actor))return StatusCode(403);
        try{return View("ShopSetup",await products.ShopSetupAsync(actor,0,null,null,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }
    [HttpPost("/settings/save"),ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveShopSetup(byte operation,string expected,string? store,bool confirmed,CancellationToken ct,string? businessName=null,string? businessNameAr=null,string? address=null,string? addressAr=null,string? mobile=null,string? email=null,string? footer=null)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManageSettings(actor))return StatusCode(403);
        if(!ModelState.IsValid||operation is not (1 or 5)||operation==5&&!confirmed)return BadRequest("Invalid setup request.");
        try{await products.ShopSetupAsync(actor,operation,expected,store,ct,operation==5?new FreshReceiptBrand(businessName??"",businessNameAr??"",address??"",addressAr??"",mobile??"",email??"",footer??""):null);return RedirectToAction(nameof(ShopProfile));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshProductConflictException){return Conflict("Shop settings changed. Reload.");}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
    }
}
