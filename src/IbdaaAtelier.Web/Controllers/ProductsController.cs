using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IbdaaAtelier.Web.Controllers;

[Authorize(AuthenticationSchemes=FreshHttpSession.Scheme)]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public sealed class ProductsController(FreshProductService products):Controller
{
    [HttpGet("/products")]
    public async Task<IActionResult> Index(string? search,int? before,CancellationToken ct,byte? type=null,bool? active=null)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest();
        try{return View(await products.SearchAsync(actor,search,before,ct,type,active));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest();}
    }
    [HttpGet("/products/ready-made")]
    public async Task<IActionResult> ReadyMade(string? search,int? before,CancellationToken ct,bool? active=null)
    {
        var result=await Index(search,before,ct,1,active);
        if(result is ViewResult view){view.ViewName="Index";ViewData["MasterType"]=(byte)1;}
        return result;
    }
    [HttpGet("/products/tailoring")]
    public async Task<IActionResult> TailoringProducts(string? search,int? before,CancellationToken ct,bool? active=null)
    {
        var result=await Index(search,before,ct,2,active);
        if(result is ViewResult view){view.ViewName="Index";ViewData["MasterType"]=(byte)2;}
        return result;
    }
    [HttpGet("/products/detail")]
    public async Task<IActionResult> Detail(int id,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0)return BadRequest();
        try{return await ProductWorkspaceAsync(actor,id,false,false,null,ct);}
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpGet("/products/edit")]
    public async Task<IActionResult> Edit(int id,CancellationToken ct,bool fromAlterations=false)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0)return BadRequest();
        try{return await ProductWorkspaceAsync(actor,id,true,fromAlterations,null,ct);}
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpPost("/products/edit"),ValidateAntiForgeryToken,RequestSizeLimit(26*1024*1024)]
    public async Task<IActionResult> Edit(FreshProductEditForm form,[FromServices] IConfiguration configuration,[FromServices] IbdaaAtelier.Web.Services.ProductImageFiles files,CancellationToken ct,bool fromAlterations=false,List<IFormFile>? images=null)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid)return await ProductWorkspaceAsync(actor,form.ProductId,true,fromAlterations,form,ct);
        try
        {
            var bytes=await ReadProductPhotosAsync(images,files,ct);
            await products.UpdateProductAsync(actor,form,ct,bytes,configuration["FreshAuth:ImageDirectory"]);
            return fromAlterations?RedirectToAction(nameof(AlterationReview)):RedirectToAction(nameof(Detail),new{id=form.ProductId});
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshProductConflictException){Response.StatusCode=409;ModelState.AddModelError("","Product changed or unavailable. Reload / أعد تحميل الصفحة");}
        catch(FreshCatalogueDuplicateException){ModelState.AddModelError("","Duplicate measurement or option / قياس أو خيار مكرر");}
        catch(ArgumentException ex){ModelState.AddModelError("","Invalid product details / بيانات المنتج غير صالحة: "+ex.Message);}
        catch(IOException){ModelState.AddModelError("","Image storage is unavailable / تخزين الصور غير متاح");}
        catch(System.ComponentModel.DataAnnotations.ValidationException){ModelState.AddModelError("","Invalid product details");}
        return await ProductWorkspaceAsync(actor,form.ProductId,true,fromAlterations,form,ct);
    }

    private async Task<IActionResult> ProductWorkspaceAsync(FreshAuthIdentity actor,int id,bool editing,bool fromAlterations,FreshProductEditForm? submitted,CancellationToken ct,int photoOffset=0,int? chartSizeId=null,bool chartRequested=false)
    {
        if(id<=0)return BadRequest();
        try
        {
            var detail=await products.DetailAsync(actor,id,ct);
            if(detail is null)return NotFound();
            ViewData["EditingProduct"]=editing;
            if(editing)ViewData["EditProductId"]=id;
            ViewData["FromAlterations"]=fromAlterations&&detail.Product.Type==3;
            ViewData["ProductGallery"]=await products.GalleryAsync(actor,id,photoOffset,ct);
            if(detail.Product.Type==2||chartRequested)ViewData["ProductChart"]=await products.ChartAsync(actor,id,chartSizeId,ct);
            return View("Detail",submitted is null?detail:detail with {Form=submitted});
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }

    [HttpGet("/alterations")]
    public async Task<IActionResult> AlterationReview(CancellationToken ct,string? search=null)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(search?.Length>100)return BadRequest();
        ViewData["ServiceSearch"]=search?.Trim()??"";
        try{return View(await products.AlterationReviewAsync(actor,ct));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpGet("/categories")]
    public async Task<IActionResult> Categories(int? before,CancellationToken ct,bool chooseProduct=false,string? search=null,byte? productType=null)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||before is <=0||search?.Length>100)return BadRequest();
        if(productType is not (null or 1 or 2))return BadRequest();
        ViewData["ChooseProduct"]=chooseProduct;ViewData["MasterType"]=productType;
        try{return View(await products.CategoriesAsync(actor,before,ct,search));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpGet("/categories/edit")]
    public async Task<IActionResult> EditCategory(int id,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0)return BadRequest();
        try
        {
            var row=await products.CategoryAsync(actor,id,ct);
            if(row is null)return NotFound();
            if(row.Active||row.Name==FreshProductService.AlterationCategoryName)return Conflict("Only unprotected inactive categories may be renamed.");
            ViewData["CategoryFields"]=await products.CategoryMeasurementsAsync(actor,id,ct);
            return View(new FreshCategoryEditForm{CategoryId=id,Name=row.Name,NameAr=row.NameAr,OriginalName=row.Name,OriginalNameAr=row.NameAr});
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpPost("/categories/edit"),ValidateAntiForgeryToken]
    public async Task<IActionResult> EditCategory(FreshCategoryEditForm form,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid)return await CategoryEditFormAsync(actor,form,ct);
        try{await products.EditDraftCategoryAsync(actor,form,ct);return RedirectToAction(nameof(Categories));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshProductConflictException){Response.StatusCode=409;ModelState.AddModelError("","Category changed, protected or already active. Reload / الفئة تغيرت أو محمية أو نشطة");}
        catch(FreshCatalogueDuplicateException){ModelState.AddModelError("","Duplicate category / فئة مكررة");}
        catch(ArgumentException){ModelState.AddModelError("","Invalid category or measurement / بيانات الفئة أو القياس غير صالحة");}
        catch(System.ComponentModel.DataAnnotations.ValidationException){ModelState.AddModelError("","Invalid category or measurement details");}
        return await CategoryEditFormAsync(actor,form,ct);
    }
    private async Task<IActionResult> CategoryEditFormAsync(FreshAuthIdentity actor,FreshCategoryEditForm form,CancellationToken ct)
    {
        if(form.CategoryId<=0)return BadRequest();
        ViewData["CategoryFields"]=await products.CategoryMeasurementsAsync(actor,form.CategoryId,ct);
        return View("EditCategory",form);
    }
    [HttpGet("/categories/create")]
    public async Task<IActionResult> CreateCategory(int? parentId,CancellationToken ct,bool alteration=false)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||parentId is <=0)return BadRequest();
        try
        {
            var form=new FreshCategoryCreateForm{ParentId=parentId};
            if(alteration&&parentId is null){form.CategoryType=2;form.Name=FreshProductService.AlterationCategoryName;form.NameAr=FreshProductService.AlterationCategoryNameAr;}
            if(parentId is int id)
            {
                var parent=await products.CategoryAsync(actor,id,ct);
                if(parent is null)return NotFound();
                form.CategoryType=parent.Type;
                ViewData["ParentName"]=parent.Name;
            }
            return View(form);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpPost("/categories/create"),ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateCategory(FreshCategoryCreateForm form,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid)return View(form);
        try{await products.CreateCategoryAsync(actor,form,ct);return RedirectToAction(nameof(Categories));}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshCatalogueDuplicateException){ModelState.AddModelError("","Duplicate category / فئة مكررة");}
        catch(ArgumentException){ModelState.AddModelError("","Invalid category, parent or measurement / بيانات الفئة أو القياس غير صالحة");}
        catch(System.ComponentModel.DataAnnotations.ValidationException){ModelState.AddModelError("","Invalid category details");}
        return View(form);
    }
    private static async Task<List<(byte[] Content,string Extension)>> ReadProductPhotosAsync(List<IFormFile>? images,IbdaaAtelier.Web.Services.ProductImageFiles files,CancellationToken ct)
    {
        var photos=images?.Where(file=>file.Length>0).ToList()??[];
        if(photos.Sum(file=>file.Length)>25L*1024*1024||photos.Count>200)
            throw new ArgumentException("Choose up to 200 images with a combined size of at most 25 MB.");
        var bytes=new List<(byte[] Content,string Extension)>();
        foreach(var photo in photos)bytes.Add(await files.ReadAsync(photo,ct));
        return bytes;
    }

    [HttpGet("/products/create")]
    public async Task<IActionResult> Create(int? categoryId,CancellationToken ct,string? proposal=null,byte? productType=null)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||categoryId is <=0||productType is not (null or 1 or 2))return BadRequest();
        try
        {
            ViewData["Categories"]=await products.ProductCategoriesAsync(actor,ct);
            var category=categoryId.HasValue?await products.CategoryAsync(actor,categoryId.Value,ct):null;
            if(categoryId.HasValue&&category is null)return NotFound();
            if(productType.HasValue&&category?.Type==2)return BadRequest();
            ViewData["CategoryType"]=category?.Type;
            var form=new FreshProductCreateForm{CategoryId=categoryId??0,ProductType=category?.Type==2?(byte)3:productType??(byte)1,Active=proposal is null};
            ViewData["MasterType"]=productType;
            if(proposal is not null)
            {
                var service=FreshProductService.AlterationProposals.SingleOrDefault(p=>p.Code==proposal);
                if(service is null||service.From||category is null||category.Type!=2||category.ParentId.HasValue||category.Name!=FreshProductService.AlterationCategoryName)return BadRequest("Fixed-price alteration draft only.");
                form.ProductCode=service.Code;form.Name=service.Name;form.NameAr=service.NameAr;form.RegularPrice=service.Price;
                ViewData["AlterationProposal"]=true;
            }
            return View(form);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpPost("/products/create"),ValidateAntiForgeryToken,RequestSizeLimit(26*1024*1024)]
    public async Task<IActionResult> Create(FreshProductCreateForm form,[FromServices] IConfiguration configuration,[FromServices] IbdaaAtelier.Web.Services.ProductImageFiles files,CancellationToken ct,byte? masterType=null,List<IFormFile>? images=null)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        ViewData["Categories"]=await products.ProductCategoriesAsync(actor,ct);
        var selectedCategory=form.CategoryId>0?await products.CategoryAsync(actor,form.CategoryId,ct):null;
        if(selectedCategory is null)ModelState.AddModelError("CategoryId","Select a category / اختر الفئة");
        ViewData["CategoryType"]=selectedCategory?.Type;ViewData["MasterType"]=masterType;
        if(masterType is not (null or 1 or 2)||masterType.HasValue&&form.ProductType!=masterType)return BadRequest();
        var proposed=FreshProductService.AlterationProposals.SingleOrDefault(p=>string.Equals(p.Code,form.ProductCode?.Trim(),StringComparison.OrdinalIgnoreCase));
        if(proposed is not null)
        {
            ViewData["AlterationProposal"]=true;
            if(proposed.From)ModelState.AddModelError("","Inspection-based price support is required / يجب تحديد السعر بعد الفحص");
            if(form.ProductType!=3||form.EstimatedMinutes is null or <=0)ModelState.AddModelError("","Service type and confirmed duration are required / نوع الخدمة والمدة مطلوبان");
            var category=await products.CategoryAsync(actor,form.CategoryId,ct);
            if(category is null||category.Type!=2||category.ParentId.HasValue||category.Name!=FreshProductService.AlterationCategoryName)ModelState.AddModelError("","Select the alteration service category / اختر فئة خدمات التعديل");
        }
        if(!ModelState.IsValid)return View(form);
        try
        {
            var bytes=await ReadProductPhotosAsync(images,files,ct);
            var id=await products.CreateProductAsync(actor,form,ct,bytes,configuration["FreshAuth:ImageDirectory"]);
            return RedirectToAction(nameof(Detail),new{id});
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshCatalogueDuplicateException){ModelState.AddModelError("","Duplicate product code or configuration / رمز المنتج أو الإعداد مكرر");}
        catch(ArgumentException ex){ModelState.AddModelError("","Invalid product details / بيانات المنتج غير صالحة: "+ex.Message);}
        catch(IOException){ModelState.AddModelError("","Image storage is unavailable / تخزين الصور غير متاح");}
        catch(System.ComponentModel.DataAnnotations.ValidationException){ModelState.AddModelError("","Invalid product details");}
        return View(form);
    }

    [HttpGet("/products/add-measurement")]
    public async Task<IActionResult> AddMeasurement(int id,bool categoryScope,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0)return BadRequest();
        try
        {
            if(categoryScope)
            {
                var row=await products.CategoryAsync(actor,id,ct);
                if(row is null)return NotFound();
                if(row.Active)return StatusCode(409);
                return View("CategoryMeasurement",new FreshMeasurementCreateForm{ScopeId=id,CategoryScope=true});
            }
            var detail=await products.DetailAsync(actor,id,ct);
            if(detail is null)return NotFound();
            if(detail.Product.Active)return StatusCode(409);
            return await MeasurementFormAsync(actor,new FreshMeasurementCreateForm{ScopeId=id},ct);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpPost("/products/add-measurement"),ValidateAntiForgeryToken]
    public async Task<IActionResult> AddMeasurement(FreshMeasurementCreateForm form,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid)return await MeasurementFormAsync(actor,form,ct);
        try
        {
            await products.CreateMeasurementAsync(actor,form,ct);
            return form.CategoryScope?RedirectToAction(nameof(Categories)):RedirectToAction(nameof(Detail),new{id=form.ScopeId});
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshCatalogueDuplicateException){ModelState.AddModelError("","Duplicate field code / رمز قياس مكرر");}
        catch(ArgumentException){ModelState.AddModelError("","Invalid measurement or scope / بيانات القياس غير صالحة");}
        catch(System.ComponentModel.DataAnnotations.ValidationException){ModelState.AddModelError("","Invalid measurement");}
        return await MeasurementFormAsync(actor,form,ct);
    }
    private async Task<IActionResult> MeasurementFormAsync(FreshAuthIdentity actor,FreshMeasurementCreateForm form,CancellationToken ct)
    {
        if(form.ScopeId<=0)return BadRequest();
        if(form.CategoryScope)return View("CategoryMeasurement",form);
        ViewData["MeasurementCreate"]=form;
        return await ProductWorkspaceAsync(actor,form.ScopeId,false,false,null,ct);
    }

    [HttpGet("/products/add-option")]
    public async Task<IActionResult> AddOption(int id,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0)return BadRequest();
        try
        {
            var row=await products.DetailAsync(actor,id,ct);
            if(row is null)return NotFound();
            if(row.Product.Active)return StatusCode(409);
            return await OptionFormAsync(actor,new FreshOptionCreateForm{ProductId=id},ct);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpPost("/products/add-option"),ValidateAntiForgeryToken]
    public async Task<IActionResult> AddOption(FreshOptionCreateForm form,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid)return await OptionFormAsync(actor,form,ct);
        try{await products.CreateOptionAsync(actor,form,ct);return RedirectToAction(nameof(Detail),new{id=form.ProductId});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshCatalogueDuplicateException){ModelState.AddModelError("","Duplicate option / خيار مكرر");}
        catch(ArgumentException){ModelState.AddModelError("","Invalid option or product / خيار غير صالح");}
        catch(System.ComponentModel.DataAnnotations.ValidationException){ModelState.AddModelError("","Invalid option");}
        return await OptionFormAsync(actor,form,ct);
    }

    private async Task<IActionResult> OptionFormAsync(FreshAuthIdentity actor,FreshOptionCreateForm form,CancellationToken ct)
    {
        if(form.ProductId<=0)return BadRequest();
        ViewData["OptionCreate"]=form;
        return await ProductWorkspaceAsync(actor,form.ProductId,false,false,null,ct);
    }

    [HttpGet("/products/size-chart")]
    public async Task<IActionResult> SizeChart(int id,int? sizeId,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0||sizeId is <=0)return BadRequest();
        try{return await ProductWorkspaceAsync(actor,id,false,false,null,ct,chartSizeId:sizeId,chartRequested:true);}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException){return BadRequest("Invalid size or chart scope.");}
    }
    [HttpPost("/products/save-chart"),ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveChart(FreshChartForm form,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest("Invalid chart value.");
        try{await products.SaveChartAsync(actor,form,ct);return RedirectToAction(nameof(SizeChart),new{id=form.ProductId,sizeId=form.SizeId});}
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshProductConflictException){return StatusCode(409,"Chart changed. Reload the latest value / أعد تحميل الصفحة");}
        catch(ArgumentException){return BadRequest("Invalid chart scope or limits / قيمة أو نطاق غير صالح");}
        catch(System.ComponentModel.DataAnnotations.ValidationException){return BadRequest("Invalid chart value.");}
    }

    [HttpGet("/products/edit-measurement")]
    public async Task<IActionResult> EditMeasurement(int id,int measurementId,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0||measurementId<=0)return BadRequest();
        try
        {
            var page=await products.MeasurementEditAsync(actor,id,measurementId,ct);
            if(page is null)return NotFound();
            if(page.ReadOnly)return StatusCode(409);
            ViewData["MeasurementEdit"]=page;
            return await ProductWorkspaceAsync(actor,id,false,false,null,ct);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpPost("/products/edit-measurement"),ValidateAntiForgeryToken]
    public async Task<IActionResult> EditMeasurement([Bind(Prefix="Form")] FreshMeasurementEditForm form,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid)return BadRequest("Invalid measurement details.");
        try
        {
            await products.EditMeasurementAsync(actor,form,ct);
            return RedirectToAction(nameof(Detail),new{id=form.ProductId});
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(FreshProductConflictException){return StatusCode(409,"Measurement changed. Reload / أعد تحميل الصفحة");}
        catch(ArgumentException){return BadRequest("Invalid limits, active or historical measurement / بيانات القياس غير صالحة");}
        catch(System.ComponentModel.DataAnnotations.ValidationException){return BadRequest("Invalid measurement details.");}
    }

    [HttpGet("/products/activation-review")]
    public async Task<IActionResult> ActivationReview(int id,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0)return BadRequest();
        try
        {
            var page=await products.ActivationReviewAsync(actor,id,ct);
            return page is null?NotFound():View(page);
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }

    [HttpGet("/products/gallery")]
    public async Task<IActionResult> Gallery(int id,int offset,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0||offset<0||offset>10000)return BadRequest();
        try{return await ProductWorkspaceAsync(actor,id,false,false,null,ct,offset);}
        catch(UnauthorizedAccessException){return StatusCode(403);}
    }
    [HttpPost("/products/upload-draft-image"),ValidateAntiForgeryToken,RequestSizeLimit(6*1024*1024)]
    public async Task<IActionResult> UploadDraftImage(int id,IFormFile? image,[FromServices] IConfiguration configuration,[FromServices] IbdaaAtelier.Web.Services.ProductImageFiles files,CancellationToken ct)
    {
        var actor=FreshHttpSession.Read(User);
        if(actor is null||!FreshProductService.CanManage(actor))return StatusCode(403);
        if(!ModelState.IsValid||id<=0||image is null)return BadRequest("Select an image.");
        try
        {
            var (content,extension)=await files.ReadAsync(image,ct);
            await products.UploadDraftImageAsync(actor,id,content,extension,configuration["FreshAuth:ImageDirectory"],ct);
            return RedirectToAction(nameof(Detail),new{id});
        }
        catch(UnauthorizedAccessException){return StatusCode(403);}
        catch(ArgumentException ex){return BadRequest(ex.Message);}
        catch(IOException){return BadRequest("Image storage is unavailable.");}
    }

    [HttpGet("/products/gallery-image")]
    public async Task<IActionResult> GalleryImage(int id,int imageId,[FromServices] IConfiguration configuration,CancellationToken ct)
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
}
