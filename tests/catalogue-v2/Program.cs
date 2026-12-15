using IbdaaAtelier.Web.Data.Catalogue;
using IbdaaAtelier.Web.Data.Fresh;
using Microsoft.Data.SqlClient;

var cs=Environment.GetEnvironmentVariable("IBDAA_CATALOGUE_CI_CONNECTION")
    ?? throw new InvalidOperationException("Disposable CI database required.");
var bootstrap=Environment.GetEnvironmentVariable("IBDAA_CATALOGUE_CI_BOOTSTRAP")??throw new InvalidOperationException("Test fixture connection required.");
var password=Environment.GetEnvironmentVariable("IBDAA_CATALOGUE_CI_LOGIN")??throw new InvalidOperationException("Test login password required.");
var settings=new SqlConnectionStringBuilder(cs);
if(settings.InitialCatalog!="IbdaaCatalogueV2_CI"||new SqlConnectionStringBuilder(bootstrap).InitialCatalog!="IbdaaCatalogueV2_CI"||settings.UserID!="ibdaa_catalogue_ci")
    throw new InvalidOperationException("Wrong test database.");
var ct=CancellationToken.None;
static void Check(bool result,string message)
{
    if(!result)throw new Exception(message);
    Console.WriteLine("PASS: "+message);
}
static async Task Reject<T>(Func<Task> operation,string message,string? expectedPrefix=null) where T:Exception
{
    try{await operation();}
    catch(T ex)
    {
        if(expectedPrefix is not null&&!ex.Message.StartsWith(expectedPrefix,StringComparison.Ordinal))
            throw new Exception("Unexpected validation message for "+message+": "+ex.Message);
        Console.WriteLine("PASS: "+message);return;
    }
    throw new Exception("Expected rejection: "+message);
}

int owner;
await using(var db=new SqlConnection(bootstrap))
{
    await db.OpenAsync(ct);
    await using var cmd=new SqlCommand("""
        INSERT dbo.Users(EmployeeCode,UserName,Name,NameAr,PasswordHash,Role,PermissionMask,GrantablePermissionMask)
        OUTPUT INSERTED.UserId VALUES('CI-CAT','catalogue-owner',N'Catalogue test owner',N'مالك تجريبي',@hash,1,536870911,536870911);
        """,db);
    cmd.Parameters.Add("@hash",System.Data.SqlDbType.NVarChar,512).Value=new Microsoft.AspNetCore.Identity.PasswordHasher<object>().HashPassword(new object(),password);
    owner=(int)(await cmd.ExecuteScalarAsync(ct))!;
}
var actor=new FreshAuthIdentity(owner,"catalogue-owner",FreshRole.Owner,FreshPermission.All,FreshPermission.All,1);
// Supplier master uses the same restricted SQL login, not a db_owner connection.
var suppliers=new FreshSupplierService(cs);
var supplierId=await suppliers.SaveAsync(actor,new FreshSupplierForm{Name="CI Morocco agent",NameAr="وسيط تجريبي",SupplierType=2,CountryCode="MA",City="Casablanca",Mobile="+212612345678",DefaultCurrency="MAD"},ct);
var supplier=await suppliers.GetAsync(actor,supplierId,ct)??throw new Exception("Missing supplier");
Check(supplier.Code=="SUP-"+supplierId.ToString("D5",System.Globalization.CultureInfo.InvariantCulture)&&supplier.SupplierType==2&&supplier.DefaultCurrency=="MAD","Supplier create and agent/currency round trip");
Check((await suppliers.SearchAsync(actor,"Morocco agent",true,null,ct)).Rows.Any(x=>x.Id==supplierId),"Supplier search");
await Reject<FreshSupplierDuplicateException>(()=>suppliers.SaveAsync(actor,new FreshSupplierForm{Name="ci morocco agent",CountryCode="MA",City="casablanca"},ct),"Case-insensitive duplicate supplier rejected");
var stale=await suppliers.GetAsync(actor,supplierId,ct)??throw new Exception("Missing supplier");
supplier.IsActive=false;supplier.Name="CI Morocco agent updated";
await suppliers.SaveAsync(actor,supplier,ct);
Check((await suppliers.SearchAsync(actor,"Morocco agent",false,null,ct)).Rows.Any(x=>x.Id==supplierId),"Supplier edit and deactivate");
await Reject<FreshSupplierConflictException>(()=>suppliers.SaveAsync(actor,stale,ct),"Stale supplier update rejected");
var inactiveSupplier=await suppliers.GetAsync(actor,supplierId,ct)??throw new Exception("Missing supplier");
inactiveSupplier.IsActive=true;await suppliers.SaveAsync(actor,inactiveSupplier,ct);
Check((await suppliers.GetAsync(actor,supplierId,ct))!.IsActive,"Supplier reactivate");
await Reject<UnauthorizedAccessException>(()=>suppliers.SearchAsync(actor with {AuthVersion=2},null,null,null,ct),"Stale supplier SQL identity rejected");
await Reject<UnauthorizedAccessException>(()=>suppliers.SaveAsync(actor with {Permissions=FreshPermission.None,Grantable=FreshPermission.None},new FreshSupplierForm{Name="Forbidden"},ct),"Supplier permission required");
await Reject<ArgumentException>(()=>suppliers.SaveAsync(actor,new FreshSupplierForm{Name="Bad supplier",Mobile="123"},ct),"Invalid supplier mobile rejected");
Check(FreshSupplierService.NormalizeMobile("MA","0612345678")=="+212612345678"&&FreshSupplierService.NormalizeMobile("KW","55501234")=="+96555501234","Supplier local mobile normalized");
await Reject<ArgumentException>(()=>suppliers.SaveAsync(actor,new FreshSupplierForm{Name="Bad Morocco mobile",CountryCode="MA",Mobile="+2121234567"},ct),"Known calling-code length rejected");
var matches=await suppliers.SearchAsync(actor,null,true,null,ct,"MA",2);
Check(matches.Rows.Any(x=>x.Id==supplierId)&&matches.Total>=1&&matches.ActiveCount>=1,"Supplier country/type filters and counts");
await Reject<FreshSupplierPossibleDuplicateException>(()=>suppliers.SaveAsync(actor,new FreshSupplierForm{Name="CI shared phone",CountryCode="MA",Mobile="+212612345678"},ct),"Possible duplicate mobile needs confirmation");
var confirmedSupplier=await suppliers.SaveAsync(actor,new FreshSupplierForm{Name="CI shared phone",CountryCode="MA",Mobile="+212612345678",ConfirmDuplicate=true},ct);
Check(confirmedSupplier!=supplierId,"Confirmed shared contact permitted");
var units=new FreshUnitService(cs);
var initialUnits=await units.SearchAsync(actor,null,true,ct);
Check(initialUnits.Rows.Count==10&&initialUnits.Rows.Single(x=>x.Code=="PCS").DecimalPlaces==0&&initialUnits.Rows.Single(x=>x.Code=="MTR").DecimalPlaces==3,"Seeded inventory units");
Check(FreshUnitService.IsValidQuantity(1.250m,3)&&!FreshUnitService.IsValidQuantity(1.5m,0)&&!FreshUnitService.IsValidQuantity(0m,3)&&!FreshUnitService.IsValidQuantity(1.0001m,3),"Unit quantity precision rules");
var unitId=await units.SaveAsync(actor,new FreshUnitForm{Code="citest",Name="CI Test Unit",NameAr="وحدة تجريبية",DecimalPlaces=2},ct);
var savedUnit=(await units.GetAsync(actor,unitId,ct))!;
Check(savedUnit.Code=="CITEST"&&savedUnit.DecimalPlaces==2,"Unit create and read");
await Reject<FreshUnitDuplicateException>(()=>units.SaveAsync(actor,new FreshUnitForm{Code="CITEST",Name="Other Unit"},ct),"Duplicate unit code rejected");
await Reject<FreshUnitDuplicateException>(()=>units.SaveAsync(actor,new FreshUnitForm{Code="CIOTHER",Name="ci test unit"},ct),"Duplicate unit name rejected");
var staleUnit=(await units.GetAsync(actor,unitId,ct))!;
savedUnit.Name="CI Test Unit revised";savedUnit.IsActive=false;
await units.SaveAsync(actor,savedUnit,ct);
Check((await units.SearchAsync(actor,"CITEST",false,ct)).Rows.Single().Name=="CI Test Unit revised","Unit edit, deactivate and search");
await Reject<FreshUnitConflictException>(()=>units.SaveAsync(actor,staleUnit,ct),"Stale unit edit rejected");
savedUnit=(await units.GetAsync(actor,unitId,ct))!;savedUnit.DecimalPlaces=3;
await Reject<FreshUnitIdentityException>(()=>units.SaveAsync(actor,savedUnit,ct),"Unit precision immutable");
savedUnit.DecimalPlaces=2;savedUnit.Code="NEWCODE";
await Reject<FreshUnitIdentityException>(()=>units.SaveAsync(actor,savedUnit,ct),"Unit code immutable");
savedUnit.Code="CITEST";savedUnit.IsActive=true;await units.SaveAsync(actor,savedUnit,ct);
Check((await units.GetAsync(actor,unitId,ct))!.IsActive,"Unit reactivate");
await Reject<UnauthorizedAccessException>(()=>units.SearchAsync(actor with {AuthVersion=2},null,null,ct),"Unit SQL stale authorization rejected");
await Reject<UnauthorizedAccessException>(()=>units.SearchAsync(actor with {Permissions=FreshPermission.ManageSuppliers,Grantable=FreshPermission.None},null,null,ct),"Supplier permission alone cannot manage units");
var matCats=new FreshMaterialCategoryService(cs);
var matSvc=new FreshMaterialService(cs);
Check((await matCats.SearchAsync(actor,null,true,ct)).Rows.Count==8,"Eight material categories seeded");
var matCatId=await matCats.SaveAsync(actor,new FreshMaterialCategoryForm{Code="CIMAT",Name="CI material category",NameAr="فئة تجريبية"},ct);
var matCat=(await matCats.GetAsync(actor,matCatId,ct))!;
Check(matCat.Code=="CIMAT","Material category create and read");
await Reject<FreshMaterialCategoryDuplicateException>(()=>matCats.SaveAsync(actor,new FreshMaterialCategoryForm{Code="CIMAT",Name="Duplicate category"},ct),"Duplicate material category rejected");
var matMeterId=initialUnits.Rows.Single(x=>x.Code=="MTR").Id!.Value;
var matPieceId=initialUnits.Rows.Single(x=>x.Code=="PCS").Id!.Value;
var matId=await matSvc.SaveAsync(actor,new FreshMaterialForm{Name="CI fabric piece",CategoryId=matCatId,BaseUnitId=matMeterId,TrackingType=2,MinimumStock=1.250m},ct);
var matForm=(await matSvc.ReadAsync(actor,matId,null,null,null,null,ct)).Rows.Single();
Check(matForm.MinimumStock==1.250m&&matForm.UnitCode=="MTR"&&matForm.TrackingType==2,"Material create and base unit reference");
Check((await matSvc.ReadAsync(actor,null,"CI fabric",true,matCatId,null,ct)).Rows.Single().Id==matId,"Material filtered search");
await Reject<FreshMaterialDuplicateException>(()=>matSvc.SaveAsync(actor,new FreshMaterialForm{Name="ci fabric piece",CategoryId=matCatId,BaseUnitId=matMeterId},ct),"Duplicate material rejected");
await Reject<ArgumentException>(()=>matSvc.SaveAsync(actor,new FreshMaterialForm{Name="Invalid precision",CategoryId=matCatId,BaseUnitId=matPieceId,MinimumStock=1.5m},ct),"Whole unit minimum stock validation");
await Reject<ArgumentException>(()=>matSvc.SaveAsync(actor,new FreshMaterialForm{Name="Invalid tracking",CategoryId=matCatId,BaseUnitId=matPieceId,TrackingType=2},ct),"Fabric piece tracking requires MTR");
matCat.IsActive=false;
await Reject<FreshMaterialCategoryInUseException>(()=>matCats.SaveAsync(actor,matCat,ct),"Active material prevents category deactivation");
var matMeter=(await units.GetAsync(actor,matMeterId,ct))!;matMeter.IsActive=false;
await Reject<FreshUnitInUseException>(()=>units.SaveAsync(actor,matMeter,ct),"Active material prevents unit deactivation");
matForm.BaseUnitId=matPieceId;matForm.TrackingType=1;matForm.MinimumStock=1;
await Reject<FreshMaterialIdentityException>(()=>matSvc.SaveAsync(actor,matForm,ct),"Material identity immutable");
matForm.BaseUnitId=matMeterId;matForm.TrackingType=2;matForm.MinimumStock=1.250m;matForm.IsActive=false;matForm.Name="CI fabric piece revised";
var matStale=(await matSvc.ReadAsync(actor,matId,null,null,null,null,ct)).Rows.Single();
await matSvc.SaveAsync(actor,matForm,ct);
await Reject<FreshMaterialConflictException>(()=>matSvc.SaveAsync(actor,matStale,ct),"Stale material edit rejected");
await matCats.SaveAsync(actor,matCat,ct);
var matInactive=(await matSvc.ReadAsync(actor,matId,null,null,null,null,ct)).Rows.Single();matInactive.IsActive=true;
await Reject<FreshMaterialReferenceException>(()=>matSvc.SaveAsync(actor,matInactive,ct),"Inactive category blocks material reactivation");
matCat=(await matCats.GetAsync(actor,matCatId,ct))!;matCat.IsActive=true;
await matCats.SaveAsync(actor,matCat,ct);await matSvc.SaveAsync(actor,matInactive,ct);
Check((await matSvc.ReadAsync(actor,matId,null,null,null,null,ct)).Rows.Single().IsActive,"Material reactivation");
await Reject<UnauthorizedAccessException>(()=>matSvc.ReadAsync(actor with {AuthVersion=2},null,null,null,null,null,ct),"Material SQL stale identity rejected");
await Reject<UnauthorizedAccessException>(()=>matSvc.ReadAsync(actor with {Permissions=FreshPermission.ManageSuppliers,Grantable=FreshPermission.None},null,null,null,null,null,ct),"Material access denied without catalogue grant");
var category=new CategoryService(cs);
var product=new ProductService(cs);
var pos=new FreshProductService(cs);
var draftInput=new FreshPosDraftInput(Guid.NewGuid(),1,1,1,
    """[{"productId":1,"quantity":1,"sizeId":null,"colourId":null,"quotedPrice":20,"measurements":[]}]""");
Check(await pos.ReadPosDraftAsync(actor,ct) is null,"SIMPLE-08C3 initially no POS draft");
var posDraft=await pos.SavePosDraftAsync(actor,null,draftInput,ct);
Check(posDraft.Data.RequestKey==draftInput.RequestKey&&posDraft.ExpiresAtUtc>DateTime.UtcNow,"SIMPLE-08C3 private draft saved");
Check((await pos.ReadPosDraftAsync(actor,ct))?.Revision==posDraft.Revision,"SIMPLE-08C3 draft read back");
await Reject<FreshPosDraftConflictException>(()=>pos.SavePosDraftAsync(actor,null,draftInput,ct),"SIMPLE-08C3 duplicate draft creation blocked");
var revisedDraft=await pos.SavePosDraftAsync(actor,posDraft.Revision,draftInput with{Notes="draft only"},ct);
Check(revisedDraft.Revision!=posDraft.Revision&&revisedDraft.Data.Notes=="draft only","SIMPLE-08C3 draft revision updated");
await Reject<FreshPosDraftConflictException>(()=>pos.DeletePosDraftAsync(actor,posDraft.Revision,ct),"SIMPLE-08C3 stale tab cannot delete draft");
await Reject<UnauthorizedAccessException>(()=>pos.ReadPosDraftAsync(actor with{AuthVersion=2},ct),"SIMPLE-08C3 stale authentication denied");
await Reject<UnauthorizedAccessException>(()=>pos.ReadPosDraftAsync(actor with{Role=FreshRole.Tailor},ct),"SIMPLE-08C3 tailor denied");
await Reject<ArgumentException>(()=>pos.SavePosDraftAsync(actor,revisedDraft.Revision,draftInput with{Payload="[]"},ct),"SIMPLE-08C3 invalid empty cart denied");
await pos.DeletePosDraftAsync(actor,revisedDraft.Revision,ct);
Check(await pos.ReadPosDraftAsync(actor,ct) is null,"SIMPLE-08C3 draft discard without booking");

var numeric=new CatalogueMeasurement(null,"CHEST","Chest","الصدر",1,"cm",2,20,200,true,null,0,true);
var notes=new CatalogueMeasurement(null,"NOTE","Notes","ملاحظات",2,null,0,null,null,false,null,1,true);
var choice=new CatalogueMeasurement(null,"STYLE","Style","النمط",3,null,0,null,null,false,"[{\"code\":\"classic\",\"name\":\"Classic\",\"nameAr\":\"كلاسيكي\"}]",2,true);
var cid=await category.SaveAsync(actor,new(null,null,"Moroccan","مغربي",0,true,[numeric,notes,choice]),ct);
var cat=await category.GetAsync(actor,cid,ct)??throw new Exception("Missing category");
Check(cat.Measurements.Count==3,"Category create and three reusable fields");
Check((await category.ListAsync(actor,"Mor",null,ct)).Rows.Any(x=>x.Id==cid),"Category search");
var refs=await category.ReferencesAsync(actor,ct);
Check(refs.CategoryDefaults[cid].Count==3,"Category defaults available");
var size=new CatalogueOption(null,"M","متوسط",null,0,true);
var colour=new CatalogueOption(null,"Blue","أزرق","#0000FF",0,true);
var draft=new CatalogueProductForm(null,null,cid,"CI-DJ","Djellaba","جلابة",null,null,2,20m,null,60,true,true,true,
    [size],[colour],cat.Measurements,[new(0,0,100m)],[]);
foreach(var invalidColour in new[]{colour with {Name="أزرق"},colour with {NameAr="Blue"},colour with {NameAr="Blue ١"}})
    await Reject<ArgumentException>(()=>product.SaveAsync(actor,draft with {Colours=[invalidColour]},[],ct),
        "New colours require distinct bilingual names","Colours:");
var id=await product.SaveAsync(actor,draft,["uploads/ibdaa-manual/product-11111111111111111111111111111111.jpg"],ct);
var saved=await product.GetAsync(actor,id,ct)??throw new Exception("Missing product");
Check(saved.Chart.Count==1&&saved.Chart[0].Value==100m&&saved.Images.Count==1&&saved.Images[0].IsPrimary,
    "Product aggregate, chart and image metadata");
Check(saved.Sizes.Count==1&&saved.Colours.Count==1&&saved.Measurements.Count==3,"Product configuration persisted");
var item=await pos.PosItemAsync(actor,id,saved.Sizes[0].Id,ct)??throw new Exception("Missing POS item");
Check(item.Product.RequireSize&&item.Product.RequireColour&&item.Fields.Single(x=>x.Type==1).Suggested==100m
    &&item.Fields.Single(x=>x.Type==1).MethodPolicy==2&&item.Fields.Single(x=>x.Type==3).Choices[0].Name=="Classic",
    "POS size chart, required options, configured method and bilingual choices");
var singleOption=await pos.PosItemAsync(actor,id,null,ct,autoSize:true);
Check(singleOption?.SizeId==saved.Sizes[0].Id&&singleOption.Fields.Single(x=>x.Type==1).Suggested==100m,"Single POS size and size-chart suggestion resolved in one load");
Check((await pos.PosItemAsync(actor,id,null,ct))!.SizeId is null,"Explicit unselected size retains existing behavior");
await product.SaveAsync(actor,saved with {Name="Djellaba revised",Price=21m,Chart=[new(0,0,101m)]},[],ct);
var edited=await product.GetAsync(actor,id,ct)??throw new Exception("Missing edit");
Check(edited.Name=="Djellaba revised"&&edited.Price==21m&&edited.Chart[0].Value==101m,"Active product edit");
await Reject<CatalogueConflictException>(()=>product.SaveAsync(actor,saved,[],ct),"Stale product edit rejected");
await Reject<CatalogueConflictException>(()=>product.SaveAsync(actor,draft with {Name="Duplicate",NameAr="مكرر"},[],ct),"Duplicate code rejected");
await Reject<ArgumentException>(()=>product.SaveAsync(actor,edited with {Price=0m},[],ct),"Invalid price identifies field","Price:");
await Reject<ArgumentException>(()=>product.SaveAsync(actor,edited with {Discount=edited.Price},[],ct),"Invalid discount identifies field","Discount price:");
await Reject<ArgumentException>(()=>product.SaveAsync(actor,edited with {ProductionMinutes=null},[],ct),"Missing production duration identifies field","Production minutes:");
await Reject<ArgumentException>(()=>product.SaveAsync(actor,edited with {RequireSize=true,Sizes=[],Chart=[]},[],ct),"Missing required size identifies section","Sizes:");
await Reject<ArgumentException>(()=>product.SaveAsync(actor,edited with {RequireColour=true,Colours=[]},[],ct),"Missing required colour identifies section","Colours:");
await Reject<ArgumentException>(()=>product.SaveAsync(actor,edited with {Chart=[new(0,0,999m)]},[],ct),"Out-of-range chart rejected");
await Reject<ArgumentException>(()=>product.SaveAsync(actor,edited with {Measurements=[edited.Measurements[0],edited.Measurements[0]],Chart=[]},[],ct),"Duplicate mapping rollback");
var after=await product.GetAsync(actor,id,ct)??throw new Exception("Missing product after rollback");
Check(after.Version!.SequenceEqual(edited.Version!)&&after.Chart[0].Value==101m&&after.Measurements.Count==3,
    "Failed aggregate save preserved prior state");
await category.SaveAsync(actor,cat with {Measurements=cat.Measurements.Select(x=>x.InputType==1?x with {MinValue=25m}:x).ToArray()},ct);
Check((await product.GetAsync(actor,id,ct))!.Measurements.Single(x=>x.InputType==1).MinValue==20m,"Category changes do not overwrite products");
var currentCategory=await category.GetAsync(actor,cid,ct)??throw new Exception("Missing category");
await Reject<CatalogueConflictException>(()=>category.SaveAsync(actor,currentCategory with {IsActive=false},ct),"Active product protects category");
await Reject<ArgumentException>(()=>product.SaveAsync(actor,draft with {Code="CI-READY",Type=1,ProductionMinutes=null},[],ct),"Ready-made rejects active tailoring measurements");
var readyId=await product.SaveAsync(actor,draft with {Code="CI-READY",Name="Ready garment",NameAr="لباس جاهز",Type=1,ProductionMinutes=null,
    Sizes=after.Sizes,Colours=after.Colours,Measurements=[],Chart=[],Images=[]},[],ct);
var readyForm=(await product.GetAsync(actor,readyId,ct))!;
Check(readyForm.Type==1&&readyForm.ProductionMinutes is null&&readyForm.Measurements.Count==0,"Ready-made master create and options");
await Reject<CatalogueConflictException>(()=>product.SaveAsync(actor,readyForm with {Type=2,ProductionMinutes=20},[],ct),"Ready-made cannot become tailoring");
Check((await product.ListAsync(actor,"CI-READY",null,cid,1,true,ct)).Rows.Single().Id==readyId,"Ready-made filter");
Check(await pos.PosItemAsync(actor,readyId,null,ct)==null,"New ready-made not yet sellable at POS");
var purchaseSvc=new FreshPurchaseService(cs);
var readySize=readyForm.Sizes.Single(x=>x.IsActive).Id;
var readyColour=readyForm.Colours.Single(x=>x.IsActive).Id;
var purchaseDraft=new FreshPurchaseDraft(null,null,new DateOnly(2026,12,13),supplierId,null,"CI-PURCHASE-01",2,"MAD",0.03m,1m,2m,0m,null,1,0,
    [new(matId,null,null,null,15m,10m),new(null,readyId,readySize,readyColour,2m,100m)]);
var purchaseId=await purchaseSvc.SaveAsync(actor,purchaseDraft,ct);
var savedPurchase=(await purchaseSvc.ReadAsync(actor,purchaseId,null,ct)).Rows.Single();
Check(savedPurchase.Lines.Count==2&&savedPurchase.TotalKwd==13.500m,"Mixed material and ready-made purchase draft, currency and expenses");
await Reject<FreshPurchaseDuplicateException>(()=>purchaseSvc.SaveAsync(actor,purchaseDraft,ct),"Duplicate supplier invoice rejected");
await Reject<ArgumentException>(()=>purchaseSvc.SaveAsync(actor,purchaseDraft with {InvoiceReference="CI-PURCHASE-INVALID",Lines=[new(null,readyId,null,readyColour,2m,100m)]},ct),"Required ready-made variant rejected");
await Reject<ArgumentException>(()=>purchaseSvc.SaveAsync(actor,purchaseDraft with {InvoiceReference="CI-PURCHASE-INVALID",Lines=[new(null,readyId,readySize,readyColour,1.5m,100m)]},ct),"Fractional ready-made rejected");
await Reject<UnauthorizedAccessException>(()=>purchaseSvc.ReadAsync(actor with {Role=FreshRole.Admin},null,null,ct),"Purchase costs hidden from Admin");
await Reject<UnauthorizedAccessException>(()=>purchaseSvc.ReadAsync(actor with {AuthVersion=2},null,null,ct),"Purchase SQL stale authorization rejected");
await purchaseSvc.SaveAsync(actor,savedPurchase with {ShippingKwd=3m},ct);
await Reject<FreshPurchaseConflictException>(()=>purchaseSvc.SaveAsync(actor,savedPurchase,ct),"Stale purchase edit rejected");
var editedPurchase=(await purchaseSvc.ReadAsync(actor,purchaseId,null,ct)).Rows.Single();
Check(editedPurchase.TotalKwd==14.500m,"Purchase draft edit");
await purchaseSvc.CancelAsync(actor,purchaseId,editedPurchase.Version!,ct);
Check((await purchaseSvc.ReadAsync(actor,purchaseId,null,ct)).Rows.Single().Status==2,"Purchase draft cancel preserves record");
var roundingPurchaseId=await purchaseSvc.SaveAsync(actor,purchaseDraft with {InvoiceReference="CI-PURCHASE-ROUND",ExchangeRate=0.00049999m,AgentFeeKwd=0.001m,ShippingKwd=0.002m,Lines=[new(matId,null,null,null,1m,1m)]},ct);
Check((await purchaseSvc.ReadAsync(actor,roundingPurchaseId,null,ct)).Rows.Single().TotalKwd==0.003m,"Purchase currency exact rounding and KWD fils retained");
var postingDraft=purchaseDraft with {InvoiceReference="CI-PURCHASE-POST"};
var postingId=await purchaseSvc.SaveAsync(actor,postingDraft,ct);
var posting=(await purchaseSvc.ReadAsync(actor,postingId,null,ct)).Rows.Single();
Check((await purchaseSvc.StockAsync(actor,postingId,null,ct)).Rows.Count==0,"Draft has no stock receipts");
await purchaseSvc.SaveAsync(actor,posting,ct);
await Reject<FreshPurchaseConflictException>(()=>purchaseSvc.PostAsync(actor,postingId,posting.Version!,ct),"Stale purchase posting rejected");
posting=(await purchaseSvc.ReadAsync(actor,postingId,null,ct)).Rows.Single();
await purchaseSvc.PostAsync(actor,postingId,posting.Version!,ct);
await purchaseSvc.PostAsync(actor,postingId,posting.Version!,ct);
var posted=(await purchaseSvc.ReadAsync(actor,postingId,null,ct)).Rows.Single();
var receiptRows=(await purchaseSvc.StockAsync(actor,postingId,null,ct)).Rows;
Check(posted.Status==3&&receiptRows.Count==2&&receiptRows.Sum(x=>x.ValueKwd)==13.500m,"Posting atomic, exact landed value and safe retry");
var supplierInvoice=(await purchaseSvc.SupplierPaymentsAsync(actor,postingId,null,null,ct)).Invoices.Single();
Check(supplierInvoice.InvoiceKwd==10.5m&&supplierInvoice.LandedKwd==13.5m&&supplierInvoice.OutstandingKwd==10.5m,"Supplier liability excludes separately recorded landed expenses");
var supplierPayKey=Guid.NewGuid();
var supplierPayId=await purchaseSvc.SaveSupplierPaymentAsync(actor,supplierPayKey,postingId,5,3m,"CI transfer",null,null,ct);
Check(await purchaseSvc.SaveSupplierPaymentAsync(actor,supplierPayKey,postingId,5,3m,"CI transfer",null,null,ct)==supplierPayId,"Supplier payment retry safe");
await Reject<FreshPurchaseConflictException>(()=>purchaseSvc.SaveSupplierPaymentAsync(actor,supplierPayKey,postingId,5,4m,"CI transfer",null,null,ct),"Changed supplier payment retry rejected");
Check((await purchaseSvc.SupplierPaymentsAsync(actor,postingId,null,null,ct)).Invoices.Single().OutstandingKwd==7.5m,"Partial supplier settlement updates outstanding");
await Reject<ArgumentException>(()=>purchaseSvc.SaveSupplierPaymentAsync(actor,Guid.NewGuid(),postingId,5,8m,"CI overpay",null,null,ct),"Supplier overpayment blocked");
await Reject<ArgumentException>(()=>purchaseSvc.SaveSupplierPaymentAsync(actor,Guid.NewGuid(),postingId,5,1m,null,null,null,ct),"Bank payment reference required");
await Reject<UnauthorizedAccessException>(()=>purchaseSvc.SupplierPaymentsAsync(actor with {Role=FreshRole.Admin},postingId,null,null,ct),"Supplier finance owner only");
var supplierReverseKey=Guid.NewGuid();
var supplierReverseId=await purchaseSvc.SaveSupplierPaymentAsync(actor,supplierReverseKey,postingId,0,0,null,supplierPayId,"CI incorrect payment",ct);
Check(await purchaseSvc.SaveSupplierPaymentAsync(actor,supplierReverseKey,postingId,0,0,null,supplierPayId,"CI incorrect payment",ct)==supplierReverseId,"Supplier reversal retry safe");
await Reject<FreshPurchaseConflictException>(()=>purchaseSvc.SaveSupplierPaymentAsync(actor,Guid.NewGuid(),postingId,0,0,null,supplierPayId,"CI duplicate reversal",ct),"Duplicate supplier reversal rejected");
Check((await purchaseSvc.SupplierPaymentsAsync(actor,null,supplierId,null,ct)).Suppliers.Single().OutstandingKwd==10.5m,"Supplier balance reconciles reversal");
await purchaseSvc.SaveSupplierPaymentAsync(actor,Guid.NewGuid(),postingId,5,10.5m,"CI full payment",null,null,ct);
Check((await purchaseSvc.SupplierPaymentsAsync(actor,postingId,null,null,ct)).Invoices.Single().OutstandingKwd==0m,"Full supplier settlement clears due");
var lastSupplierPayment=(await purchaseSvc.SupplierPaymentsAsync(actor,postingId,null,null,ct)).Payments.First();
await purchaseSvc.SaveSupplierPaymentAsync(actor,Guid.NewGuid(),postingId,0,0,null,lastSupplierPayment.Id,"CI restore due for cash test",ct);

Check(receiptRows.Single(x=>x.MaterialId==matId).ValueKwd==5.786m&&receiptRows.Single(x=>x.ProductId==readyId).ValueKwd==7.714m,"Proportional expense allocation in integer KWD fils");
Check(receiptRows.Single(x=>x.MaterialId==matId).TrackingType==2&&receiptRows.Single(x=>x.MaterialId==matId).Quantity==15m,"Individual fabric receipt identity and length");
Check(receiptRows.Single(x=>x.ProductId==readyId).SizeId==readySize&&receiptRows.Single(x=>x.ProductId==readyId).ColourId==readyColour,"Ready-made receipt variant preserved");
await Reject<FreshPurchaseDuplicateException>(()=>purchaseSvc.SaveAsync(actor,postingDraft,ct),"Posted invoice prevents duplicate");
await Reject<FreshPurchaseConflictException>(()=>purchaseSvc.CancelAsync(actor,postingId,posted.Version!,ct),"Posted purchase cannot be draft-cancelled");
await Reject<FreshPurchaseConflictException>(()=>purchaseSvc.SaveAsync(actor,posted,ct),"Posted purchase immutable");
await Reject<UnauthorizedAccessException>(()=>purchaseSvc.StockAsync(actor with {Role=FreshRole.Admin},null,null,ct),"Stock costs hidden from Admin");
var zeroBase=(await purchaseSvc.ReadAsync(actor,roundingPurchaseId,null,ct)).Rows.Single();
await Reject<ArgumentException>(()=>purchaseSvc.PostAsync(actor,roundingPurchaseId,zeroBase.Version!,ct),"Zero rounded base cost cannot allocate landed expenses");
Check((await purchaseSvc.StockAsync(actor,roundingPurchaseId,null,ct)).Rows.Count==0&&(await purchaseSvc.ReadAsync(actor,roundingPurchaseId,null,ct)).Rows.Single().Status==1,"Rejected posting does not change draft or stock");
Check((await purchaseSvc.StockAsync(actor,null,null,ct)).Balances.Any(x=>x.MaterialId==matId&&x.Quantity==15m&&x.ValueKwd==5.786m),"Received stock summary");


await Reject<ArgumentException>(()=>product.SaveAsync(actor,draft with {Code="CI-RETIRED-ALTER",Type=3,ProductionMinutes=15,RequireSize=false,RequireColour=false,Sizes=[],Colours=[],Measurements=[],Chart=[]},[],ct),"Retired alteration product cannot be created");
var simpleTailoring=await product.SaveAsync(actor,draft with {Code="CI-TAILOR-SIMPLE",Name="Simple tailoring",NameAr="تفصيل بسيط",Type=2,ProductionMinutes=15,
    RequireSize=false,RequireColour=false,Sizes=[],Colours=[],Measurements=[],Chart=[]},[],ct);
Check((await product.GetAsync(actor,simpleTailoring,ct))!.Type==2,"Simple tailoring product create");
Check((await product.ListAsync(actor,"CI-",null,cid,null,true,ct)).Rows.Count==3,"Product search and category filter");
await Reject<UnauthorizedAccessException>(()=>product.ListAsync(actor with {Role=FreshRole.Cashier},null,null,null,null,null,ct),"Catalogue permission rejected");
await using(var db=new SqlConnection(bootstrap))
{
    await db.OpenAsync(ct);
    await using var cmd=new SqlCommand("SELECT COUNT(*) FROM dbo.ActivityLogs WHERE UserId=@owner AND Remarks IN(N'Product.Create',N'Product.Update',N'Category.Create',N'Category.Update');",db);
    cmd.Parameters.Add("@owner",System.Data.SqlDbType.Int).Value=owner;
    Check((int)(await cmd.ExecuteScalarAsync(ct))! ==6,"Six successful writes audited, failed writes not audited");
}
// Imported catalogues can contain repeated measurement labels under different codes.
int historicalChest;
await using(var db=new SqlConnection(bootstrap))
{
    await db.OpenAsync(ct);
    await using var cmd=new SqlCommand("INSERT dbo.Measurements(MeasurementCode,Name,NameAr,InputType) OUTPUT INSERTED.MeasurementId VALUES('CI-CHEST-ALIAS',N'Chest',N'الصدر',1);",db);
    historicalChest=(int)(await cmd.ExecuteScalarAsync(ct))!;
}
var uniqueChest=(await category.ReferencesAsync(actor,ct)).Measurements.Where(x=>x.Name=="Chest"&&x.InputType==1).ToArray();
Check(uniqueChest.Length==1&&uniqueChest[0].MeasurementId==cat.Measurements[0].MeasurementId,"Measurement dropdown groups equivalent imported master rows");
var reuseCategory=await category.SaveAsync(actor,new(null,null,"CI reuse measurement","إعادة استخدام القياس",99,true,[numeric with {Code="CI-CHEST-NEW",Name=" chest ",MinValue=30m}]),ct);
Check((await category.GetAsync(actor,reuseCategory,ct))!.Measurements.Single().MeasurementId==uniqueChest[0].MeasurementId,"New equivalent measurement reuses existing master");
var aliasCategory=await category.SaveAsync(actor,new(null,null,"CI historical alias","قياس سابق",100,true,[numeric with {MeasurementId=historicalChest,Code="CI-CHEST-ALIAS"}]),ct);
Check((await category.GetAsync(actor,aliasCategory,ct))!.Measurements.Single().MeasurementId==historicalChest,"Historical measurement identity preserved");
await Reject<CatalogueConflictException>(()=>category.SaveAsync(actor,new(null,null,"CI conflicting code","رمز متعارض",101,true,[numeric with {Name="Different field"}]),ct),"Existing measurement code cannot be reused for another definition");
Check((await product.GetAsync(actor,id,ct))!.Measurements.Single(x=>x.InputType==1).MeasurementId==cat.Measurements[0].MeasurementId,"Existing product measurement identity remains unchanged");
// Equivalent active fields with different historical IDs must not coexist in a new configuration.
var aliasForm=(await category.GetAsync(actor,aliasCategory,ct))!;
var canonicalField=(await category.GetAsync(actor,reuseCategory,ct))!.Measurements.Single();
await Reject<ArgumentException>(()=>category.SaveAsync(actor,aliasForm with {Measurements=[aliasForm.Measurements.Single(),canonicalField]},ct),
    "Category rejects equivalent active measurement aliases");
var unchangedAlias=(await category.GetAsync(actor,aliasCategory,ct))!;
Check(unchangedAlias.Version!.SequenceEqual(aliasForm.Version!)&&unchangedAlias.Measurements.Single().MeasurementId==historicalChest,
    "Rejected category alias save preserves original configuration");
var beforeAliasProduct=(await product.GetAsync(actor,id,ct))!;
await Reject<ArgumentException>(()=>product.SaveAsync(actor,beforeAliasProduct with {Measurements=[..beforeAliasProduct.Measurements,aliasForm.Measurements.Single()]},[],ct),
    "Product rejects equivalent active measurement aliases");
var afterAliasProduct=(await product.GetAsync(actor,id,ct))!;
Check(afterAliasProduct.Version!.SequenceEqual(beforeAliasProduct.Version!)&&afterAliasProduct.Measurements.Count==beforeAliasProduct.Measurements.Count,
    "Rejected product alias save rolls back configuration and version");
var masterMeasurement=await category.CreateMeasurementAsync(actor,"CI shared length","طول مشترك تجريبي",1,ct);
Check(await category.CreateMeasurementAsync(actor," ci shared length ","طول مشترك تجريبي",1,ct)==masterMeasurement,"Common master duplicate reuses identity");
Check(await category.CreateMeasurementAsync(actor," chest ","الصدر",1,ct)==uniqueChest[0].MeasurementId,
    "Master creation reuses canonical imported measurement");
await using(var db=new SqlConnection(bootstrap))
{
    await db.OpenAsync(ct);
    await using var cmd=new SqlCommand("SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EntityType=29 AND EventType=207 AND EntityId=@id AND Remarks=N'Catalogue.MeasurementCreated';",db);
    cmd.Parameters.Add("@id",System.Data.SqlDbType.BigInt).Value=(long)masterMeasurement;
    Check((int)(await cmd.ExecuteScalarAsync(ct))! ==1,"Master reuse does not create duplicate creation audit");
}
var masterReference=(await category.ReferencesAsync(actor,ct)).Measurements.Single(x=>x.MeasurementId==masterMeasurement);
Check(masterReference.Code.StartsWith("M-")&&masterReference.Name=="CI shared length","Common measurement master generates code automatically");
await Reject<UnauthorizedAccessException>(()=>category.CreateMeasurementAsync(actor with {Role=FreshRole.Cashier},"Forbidden","ممنوع",1,ct),"Cashier cannot create master measurements");
Console.WriteLine("V2 CATALOGUE SERVICE ACCEPTANCE PASS");

var users=new FreshUserService(cs);
var auth=new FreshAuthenticationService(cs);
var ownerLogin=await auth.AuthenticateAsync(actor.UserName,password,ct);
Check(ownerLogin==actor,"Actual owner login");
var tailorId=await users.SaveUserAsync(actor,null,null,"CI-USER","ci-tailor","Test tailor","خياط","+96555501234",password,FreshRole.Tailor,true,FreshAuthorization.TailorCeiling,FreshPermission.None,ct);
var created=await auth.AuthenticateAsync("ci-tailor",password,ct)??throw new Exception("Tailor login failed");
Check(created.UserId==tailorId&&created.Permissions==FreshAuthorization.TailorCeiling,"New tailor login and assigned-job permissions");
var row=(await users.StaffAsync(actor,null,tailorId,ct,"55501234")).Selected??throw new Exception("Missing user");
Check(row.Mobile=="+96555501234"&&row.NameAr=="خياط"&&row.EmployeeCode=="CI-USER","Employee profile persisted");
Check((await users.StaffAsync(actor,null,null,ct,"55501234")).Rows.Single().Id==tailorId,"Database-wide mobile search");
await Reject<UnauthorizedAccessException>(()=>users.SaveUserAsync(actor,tailorId,row.Version,row.EmployeeCode,row.UserName,row.Name,row.NameAr,row.Mobile,null,FreshRole.Tailor,true,FreshPermission.All,FreshPermission.None,ct),"Tailor permission escalation rejected");
await users.SaveUserAsync(actor,tailorId,row.Version,row.EmployeeCode,"ci-tailor-edited","Edited tailor",row.NameAr,row.Mobile,null,FreshRole.Tailor,true,FreshAuthorization.TailorCeiling,FreshPermission.None,ct);
Check(!await auth.ValidateSessionAsync(created,ct),"Profile update revokes stale session");
Check(await auth.AuthenticateAsync("ci-tailor",password,ct)==null,"Old username cannot log in");
var changed=await auth.AuthenticateAsync("ci-tailor-edited",password,ct)??throw new Exception("Edited username login failed");
Check(changed.UserId==tailorId,"Existing password preserved after edit");
await Reject<FreshStaffConflictException>(()=>users.SaveUserAsync(actor,tailorId,row.Version,row.EmployeeCode,"ci-tailor-edited","Stale",row.NameAr,row.Mobile,null,FreshRole.Tailor,true,FreshAuthorization.TailorCeiling,FreshPermission.None,ct),"Stale user edit rejected");
await Reject<UnauthorizedAccessException>(()=>users.SaveUserAsync(changed,null,null,"CI-BAD","ci-bad","Denied",null,null,password,FreshRole.Cashier,true,FreshAuthorization.CashierDefault,FreshPermission.None,ct),"Tailor cannot create employees");
await users.SaveUserAsync(actor,tailorId,changed.AuthVersion,row.EmployeeCode,changed.UserName,"Edited tailor",row.NameAr,row.Mobile,null,FreshRole.Tailor,false,FreshAuthorization.TailorCeiling,FreshPermission.None,ct);
Check(await auth.AuthenticateAsync(changed.UserName,password,ct)==null&&!await auth.ValidateSessionAsync(changed,ct),"Disabled employee login and old session rejected");
var disabled=(await users.StaffAsync(actor,null,tailorId,ct)).Selected!;
await users.SaveUserAsync(actor,tailorId,disabled.Version,disabled.EmployeeCode,disabled.UserName,disabled.Name,disabled.NameAr,disabled.Mobile,null,FreshRole.Tailor,true,FreshAuthorization.TailorCeiling,FreshPermission.None,ct);
Check(await auth.AuthenticateAsync(disabled.UserName,password,ct)!=null,"Reactivated employee can log in");
// Exercise real authenticated roles and permission changes against the V2 database.
var adminId=await users.SaveUserAsync(actor,null,null,"CI-ADMIN","ci-admin","Test admin","مسؤول",null,password,FreshRole.Admin,true,FreshPermission.None,FreshPermission.None,ct);
var admin=await auth.AuthenticateAsync("ci-admin",password,ct)??throw new Exception("Admin login failed");
Check(admin.UserId==adminId&&admin.Role==FreshRole.Admin,"Actual Admin login");
// Preserve the legacy lockout contract on the actual V2 schema and restricted connection.
var invalidLogins=await Task.WhenAll(Enumerable.Range(0,5).Select(_=>auth.AuthenticateAsync(admin.UserName,password+"-incorrect",ct)));
Check(invalidLogins.All(x=>x is null),"V2 five concurrent incorrect logins rejected");
Check(await auth.AuthenticateAsync(admin.UserName,password,ct)==null&&!await auth.ValidateSessionAsync(admin,ct),
    "V2 lockout blocks correct password and existing session");
await using(var db=new SqlConnection(bootstrap))
{
    await db.OpenAsync(ct);
    await using var cmd=new SqlCommand("""
        UPDATE dbo.Users SET LockedUntilUtc=DATEADD(minute,-1,SYSUTCDATETIME())
        WHERE UserId=@id AND FailedLoginCount=0 AND LockedUntilUtc>SYSUTCDATETIME();
        """,db);
    cmd.Parameters.Add("@id",System.Data.SqlDbType.Int).Value=adminId;
    Check(await cmd.ExecuteNonQueryAsync(ct)==1,"V2 lockout persisted; expire only the disposable fixture");
}
Check(await auth.AuthenticateAsync(admin.UserName,password,ct)==admin&&await auth.ValidateSessionAsync(admin,ct),
    "V2 authentication and session recover after lockout expires");
await Reject<UnauthorizedAccessException>(()=>category.ListAsync(admin,null,null,ct),"Admin without catalogue grant denied");
await Reject<UnauthorizedAccessException>(()=>users.StaffAsync(admin,null,null,ct),"Admin without staff grant denied");
await users.ChangePermissionsAsync(actor,adminId,FreshPermission.ManageCatalog,FreshPermission.None,ct);
Check(!await auth.ValidateSessionAsync(admin,ct),"Catalogue grant invalidates old Admin session");
var grantedAdmin=await auth.AuthenticateAsync(admin.UserName,password,ct)??throw new Exception("Granted Admin login failed");
Check((await category.ListAsync(grantedAdmin,"Mor",null,ct)).Rows.Any(x=>x.Id==cid),"Granted Admin can access category");
await Reject<UnauthorizedAccessException>(()=>suppliers.SearchAsync(grantedAdmin,null,null,null,ct),"Catalogue permission alone cannot manage suppliers");
await users.ChangePermissionsAsync(actor,adminId,FreshPermission.ManageCatalog|FreshPermission.ManageSuppliers,FreshPermission.None,ct);
grantedAdmin=await auth.AuthenticateAsync(admin.UserName,password,ct)??throw new Exception("Supplier grant login failed");
Check((await suppliers.SearchAsync(grantedAdmin,null,null,null,ct)).Rows.Any(x=>x.Id==supplierId),"Dedicated supplier grant works");
var temporaryCategory=await category.SaveAsync(grantedAdmin,new(null,null,"CI Role Category","فئة اختبار الصلاحية",0,true,[]),ct);
var temporaryForm=(await category.GetAsync(grantedAdmin,temporaryCategory,ct))!;
await category.SaveAsync(grantedAdmin,temporaryForm with {IsActive=false},ct);
var inactive=(await category.GetAsync(grantedAdmin,temporaryCategory,ct))!;
Check(!inactive.IsActive,"Category without active products can be deactivated");
await category.SaveAsync(grantedAdmin,inactive with {IsActive=true},ct);
Check((await category.GetAsync(grantedAdmin,temporaryCategory,ct))!.IsActive,"Category reactivation");
await Reject<CatalogueConflictException>(()=>category.SaveAsync(grantedAdmin,new(null,null,"CI Role Category","اسم مكرر",0,true,[]),ct),"Duplicate category name rejected");
await Reject<ArgumentException>(()=>category.SaveAsync(grantedAdmin,new(null,null,"CI Invalid Category","فئة غير صالحة",0,true,[numeric with {MinValue=201m,MaxValue=200m}]),ct),"Invalid category measurement rejected");
await users.ChangePermissionsAsync(actor,adminId,FreshPermission.None,FreshPermission.None,ct);
Check(!await auth.ValidateSessionAsync(grantedAdmin,ct),"Catalogue revocation invalidates Admin session");
var revokedAdmin=await auth.AuthenticateAsync(admin.UserName,password,ct)??throw new Exception("Revoked Admin login failed");
await Reject<UnauthorizedAccessException>(()=>category.ListAsync(revokedAdmin,null,null,ct),"Revoked Admin catalogue access denied");
var cashierId=await users.SaveUserAsync(actor,null,null,"CI-CASH","ci-cashier","Test cashier","أمين الصندوق",null,password,FreshRole.Cashier,true,FreshAuthorization.CashierDefault,FreshPermission.None,ct);
var cashier=await auth.AuthenticateAsync("ci-cashier",password,ct)??throw new Exception("Cashier login failed");
Check(cashier.UserId==cashierId&&cashier.Permissions==FreshAuthorization.CashierDefault,"Actual Cashier login and billing defaults");
await Reject<UnauthorizedAccessException>(()=>category.ListAsync(cashier,null,null,ct),"Authenticated Cashier catalogue access denied");
await Reject<UnauthorizedAccessException>(()=>users.StaffAsync(cashier,null,null,ct),"Authenticated Cashier staff access denied");
var currentTailor=await auth.AuthenticateAsync(disabled.UserName,password,ct)??throw new Exception("Tailor login failed");
await Reject<UnauthorizedAccessException>(()=>category.ListAsync(currentTailor,null,null,ct),"Authenticated Tailor catalogue access denied");
await Reject<UnauthorizedAccessException>(()=>users.StaffAsync(currentTailor,null,null,ct),"Authenticated Tailor staff access denied");
Console.WriteLine("V2 USER MANAGEMENT ACCEPTANCE PASS");

// Verify existing operations on the real V2 application connection, not an administrator connection.
var emptyDashboard=await pos.DashboardAsync(actor,ct);
Check(emptyDashboard.TodayOrders==0&&emptyDashboard.TodayNetCollection==0m,"V2 owner dashboard reads empty database");
var tailorDashboard=await pos.DashboardAsync(currentTailor,ct);
Check(tailorDashboard.TodayNetCollection is null&&tailorDashboard.Outstanding is null,"Tailor dashboard hides financial totals");
Check(tailorDashboard.ReceivedJobs==0&&tailorDashboard.TailoringJobs==0&&tailorDashboard.UrgentJobs==0&&tailorDashboard.OverdueJobs==0&&tailorDashboard.DueTodayJobs==0&&tailorDashboard.ReworkJobs==0,"Empty assigned dashboard shows zero priority and stage counts");
Check(emptyDashboard.ReceivedJobs is null&&emptyDashboard.ReworkJobs is null,"Non-tailor dashboard has no assigned tailor counters");
Check((await pos.TailorMasterAsync(actor,0,tailorId,null,null,null,null,null,null,null,ct))!.Tailors.Any(x=>x.Id==tailorId),"V2 tailor capacity master opens");
await Reject<UnauthorizedAccessException>(()=>pos.TailorMasterAsync(cashier,0,null,null,null,null,null,null,null,null,ct),"Cashier cannot open tailor capacity master");
long bookingCustomer;
await using(var db=new SqlConnection(bootstrap))
{
    await db.OpenAsync(ct);
    await using var cmd=new SqlCommand("""
        INSERT dbo.ShopSettings(SettingsId,StoreCode,BusinessName,BusinessNameAr,WorkingDaysMask,SettingsJson)
        VALUES(1,'CI',N'IBDAA Atelier',N'إبداع أتيليه',127,N'{"calendarConfirmed":true,"holidays":[]}');
        INSERT dbo.Countries(CountryCode,Name,NameAr,PhoneCode,DeliveryDays,ShippingCharge) VALUES('KW',N'Kuwait',N'الكويت','+965',10,0);
        INSERT dbo.Customers(Name,NameAr,Mobile,CountryId) OUTPUT INSERTED.CustomerId
        SELECT N'CI customer',N'عميل تجريبي','+96555509999',CountryId FROM dbo.Countries WHERE CountryCode='KW';
        """,db);
    bookingCustomer=Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
}
var tailorSetup=(await pos.TailorMasterAsync(actor,0,tailorId,null,null,null,null,null,null,null,ct))!.Selected!;
await pos.TailorMasterAsync(actor,3,tailorId,tailorSetup.Version,480,0,"",null,null,null,ct,skills:[new(){CategoryId=cid,Minutes=15,Active=true}]);
// Retained legacy ready-made records are manageable, but remain unsellable until stock integration.
int legacyId;
await using(var db=new SqlConnection(bootstrap))
{
    await db.OpenAsync(ct);
    await using var cmd=new SqlCommand("INSERT dbo.Products(CategoryId,ProductCode,Name,NameAr,ProductType,RegularPrice,IsActive) OUTPUT INSERTED.ProductId VALUES(@category,'CI-LEGACY',N'Legacy product',N'منتج سابق',1,5,1);",db);
    cmd.Parameters.Add("@category",System.Data.SqlDbType.Int).Value=cid;
    legacyId=(int)(await cmd.ExecuteScalarAsync(ct))!;
}
Check((await product.GetAsync(actor,legacyId,ct))?.Type==1,"Legacy ready-made available to Product Master");
Check((await product.ListAsync(actor,"CI-LEGACY",null,null,null,null,ct)).Rows.Count==1,"Legacy ready-made available in Product Master");
Check((await pos.PosSearchAsync(actor,"CI-LEGACY",null,ct)).Count==0&&await pos.PosItemAsync(actor,legacyId,null,ct)==null,"Legacy ready-made excluded from POS");
var legacyCart=System.Text.Json.JsonSerializer.Serialize(new[]{new FreshBookingLine(legacyId,1,null,null,5m,[])},new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
await Reject<ArgumentException>(()=>pos.BookWalkInAsync(actor,Guid.NewGuid(),bookingCustomer,legacyCart,ct,preview:true),"SQL booking rejects legacy ready-made");
 // A historical active type-3 row is intentionally inserted by the fixture owner, not the application.
int retiredAlteration;
await using(var db=new SqlConnection(bootstrap))
{
    await db.OpenAsync(ct);
    await using var cmd=new SqlCommand("INSERT dbo.Products(CategoryId,ProductCode,Name,NameAr,ProductType,RegularPrice,ProductionMinutes,IsActive) OUTPUT INSERTED.ProductId VALUES(@category,'CI-RETIRED-ALTER',N'Historical alteration',N'تعديل سابق',3,5,15,1);",db);
    cmd.Parameters.Add("@category",System.Data.SqlDbType.Int).Value=cid;
    retiredAlteration=(int)(await cmd.ExecuteScalarAsync(ct))!;
}
Check(await product.GetAsync(actor,retiredAlteration,ct)==null&&(await product.ListAsync(actor,"CI-RETIRED-ALTER",null,null,null,null,ct)).Rows.Count==0,"Retired alteration hidden from product master");
Check((await pos.PosSearchAsync(actor,"CI-RETIRED-ALTER",null,ct)).Count==0&&await pos.PosItemAsync(actor,retiredAlteration,null,ct)==null,"Retired alteration excluded from ordinary POS");
var retiredCart=System.Text.Json.JsonSerializer.Serialize(new[]{new FreshBookingLine(retiredAlteration,1,null,null,5m,[])},new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
await Reject<ArgumentException>(()=>pos.BookWalkInAsync(actor,Guid.NewGuid(),bookingCustomer,retiredCart,ct,preview:true),"Retired alteration booking rejected by SQL");

var tailoringProduct=(await product.GetAsync(actor,id,ct))!;
var chest=tailoringProduct.Measurements.Single(x=>x.InputType==1);
var cartJson=System.Text.Json.JsonSerializer.Serialize(new[]{new FreshBookingLine(id,1,tailoringProduct.Sizes[0].Id,tailoringProduct.Colours[0].Id,tailoringProduct.Price,[new FreshBookingMeasurement(chest.MeasurementId!.Value,"101",2)])},new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
var requirementPage=await purchaseSvc.RequirementsAsync(actor,id,ct);
await purchaseSvc.SaveRequirementAsync(actor,id,requirementPage.Version,matId,3.5m,ct);
await Reject<FreshPurchaseConflictException>(()=>purchaseSvc.SaveRequirementAsync(actor,id,requirementPage.Version,matId,4m,ct),"Stale material requirement change rejected");
await Reject<UnauthorizedAccessException>(()=>purchaseSvc.RequirementsAsync(actor with {Role=FreshRole.Admin},id,ct),"Material requirement maintenance owner only");
await Reject<KeyNotFoundException>(()=>purchaseSvc.RequirementsAsync(actor,legacyId,ct),"Ready-made has no tailoring material requirements");
Check((await purchaseSvc.RequirementsAsync(actor,id,ct)).Rows.Single().Quantity==3.5m,"Product standard material quantity saved");
// MAT-01: bulk replacement reuses the original mapping rules in a single transaction.
var mappingButtons=await matSvc.SaveAsync(actor,new FreshMaterialForm{Name="CI mapping buttons",CategoryId=matCatId,BaseUnitId=matPieceId},ct);
var bulkVersion=(await purchaseSvc.RequirementsAsync(actor,id,ct)).Version;
await purchaseSvc.SaveRequirementsAsync(actor,id,bulkVersion,[new(matId,3.5m),new(mappingButtons,10m)],ct);
var bulkPage=await purchaseSvc.RequirementsAsync(actor,id,ct);
Check(bulkPage.Rows.Count==2&&bulkPage.Rows.Single(x=>x.MaterialId==mappingButtons).Quantity==10m,"MAT-01 multiple standard materials saved together");
await Reject<FreshPurchaseConflictException>(()=>purchaseSvc.SaveRequirementsAsync(actor,id,bulkVersion,[new(matId,4m)],ct),"MAT-01 stale bulk save rejected");
await Reject<ArgumentException>(()=>purchaseSvc.SaveRequirementsAsync(actor,id,bulkPage.Version,[new(matId,4m),new(mappingButtons,1.5m)],ct),"MAT-01 invalid whole-unit quantity rejects entire bulk save");
var afterInvalidBulk=await purchaseSvc.RequirementsAsync(actor,id,ct);
Check(afterInvalidBulk.Version==bulkPage.Version&&afterInvalidBulk.Rows.Single(x=>x.MaterialId==matId).Quantity==3.5m,"MAT-01 failed batch rolls back prior changes and version");
await Reject<ArgumentException>(()=>purchaseSvc.SaveRequirementsAsync(actor,id,bulkPage.Version,[new(matId,3m),new(matId,4m)],ct),"MAT-01 duplicate material rejected");
await Reject<UnauthorizedAccessException>(()=>purchaseSvc.SaveRequirementsAsync(cashier,id,bulkPage.Version,[],ct),"MAT-01 cashier cannot change product mapping");
await purchaseSvc.SaveRequirementsAsync(actor,id,bulkPage.Version,[],ct);
var emptyMapping=await purchaseSvc.RequirementsAsync(actor,id,ct);
Check(emptyMapping.Rows.Count==0,"MAT-01 empty optional mapping removes previous rows");
await purchaseSvc.SaveRequirementsAsync(actor,id,emptyMapping.Version,[new(matId,3.5m)],ct);
Check((await purchaseSvc.RequirementsAsync(actor,id,ct)).Rows.Single().Quantity==3.5m,"MAT-01 mapping restored for booking snapshot regression");
var posMaterials=(await pos.PosItemAsync(cashier,id,null,ct))!.Materials;
Check(posMaterials.Count==1&&posMaterials[0].MaterialId==matId&&posMaterials[0].QuantityPerPiece==3.5m&&posMaterials[0].IsActive,"MAT-02 cashier loads standard materials with product details");
Check((await pos.PosItemAsync(cashier,simpleTailoring,null,ct))!.Materials.Count==0,"MAT-02 unmapped product returns empty materials");
var serializedMaterials=System.Text.Json.JsonSerializer.SerializeToElement(posMaterials[0],new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
Check(serializedMaterials.EnumerateObject().Select(x=>x.Name).OrderBy(x=>x).SequenceEqual(new[]{"code","decimalPlaces","isActive","materialId","name","nameAr","quantityPerPiece","unitCode"}.OrderBy(x=>x)),"MAT-02 POS materials contain no financial or supplier fields");
var inlineOriginal=(await product.GetAsync(actor,simpleTailoring,ct))!;
await product.SaveAsync(actor,inlineOriginal with {Name="Simple tailoring mapped"},[],ct,materials:[new(matId,3.5m),new(mappingButtons,10m)]);
var inlineSaved=(await product.GetAsync(actor,simpleTailoring,ct))!;
Check(inlineSaved.Name=="Simple tailoring mapped"&&(await purchaseSvc.RequirementsAsync(actor,simpleTailoring,ct)).Rows.Count==2,"MAT-01B product and materials committed together");
await Reject<ArgumentException>(()=>product.SaveAsync(actor,inlineSaved with {Name="Invalid partial edit"},[],ct,materials:[new(matId,4m),new(mappingButtons,1.5m)]),"MAT-01B invalid mapping rejects product update");
var inlineAfter=(await product.GetAsync(actor,simpleTailoring,ct))!;
Check(inlineAfter.Name==inlineSaved.Name&&inlineAfter.Version!.SequenceEqual(inlineSaved.Version!)&&(await purchaseSvc.RequirementsAsync(actor,simpleTailoring,ct)).Rows.Single(x=>x.MaterialId==matId).Quantity==3.5m,"MAT-01B rollback preserves product, version and mapping");
await Reject<ArgumentException>(()=>product.SaveAsync(actor,inlineOriginal with {Id=null,Version=null,Code="CI-MAT-INVALID"},[],ct,materials:[new(mappingButtons,1.5m)]),"MAT-01B invalid mapping rejects new product");
Check((await product.ListAsync(actor,"CI-MAT-INVALID",null,null,null,null,ct)).Rows.Count==0,"MAT-01B no partial product after failed create");
await product.SaveAsync(actor,inlineAfter with {Name=inlineOriginal.Name},[],ct,materials:[]);
Check((await purchaseSvc.RequirementsAsync(actor,simpleTailoring,ct)).Rows.Count==0,"MAT-01B empty inline mapping clears rows");
var bookingKey=Guid.NewGuid();
var deliveryQuote=await pos.BookWalkInAsync(actor,bookingKey,bookingCustomer,cartJson,ct,preview:true);
Check(await pos.RecoverTransactionAsync(actor,bookingKey,1,ct)==null,"SIMPLE-08 preview is not a committed order");
var booking=await pos.BookWalkInAsync(actor,bookingKey,bookingCustomer,cartJson,ct,confirmedQuote:deliveryQuote.Quote);
Check((await pos.RecoverTransactionAsync(actor,bookingKey,1,ct))?.OrderId==booking.Id,"SIMPLE-08 recover committed booking by original key");
Check(await pos.RecoverTransactionAsync(cashier,bookingKey,1,ct)==null,"SIMPLE-08 another cashier cannot recover owner request");
Check(await pos.RecoverTransactionAsync(actor,bookingKey,2,ct)==null,"SIMPLE-08 wrong transaction kind returns no result");
await Reject<UnauthorizedAccessException>(()=>pos.RecoverTransactionAsync(currentTailor,bookingKey,1,ct),"SIMPLE-08 tailor recovery denied");
await Reject<UnauthorizedAccessException>(()=>pos.RecoverTransactionAsync(actor with {AuthVersion=actor.AuthVersion+1},bookingKey,1,ct),"SIMPLE-08 stale identity denied");
Check(booking.Id>0&&booking.GrandTotal==tailoringProduct.Price&&booking.InvoiceNumber.StartsWith("IBD-S-"),"V2 actual confirmed shop order");
Check((await purchaseSvc.StockAsync(actor,null,null,ct)).Balances.Single(x=>x.MaterialId==matId).AvailableQuantity==15m,"Tailoring booking does not deduct or reserve materials");
Check((await pos.BookWalkInAsync(actor,bookingKey,bookingCustomer,cartJson,ct,confirmedQuote:deliveryQuote.Quote)).Replayed,"V2 booking retry does not create another order");
Check((await pos.OrderRegisterAsync(actor,booking.InvoiceNumber,null,null,null,null,ct)).Rows.Single().Id==booking.Id,"V2 order register reads saved order");
Check((await pos.OrderRegisterAsync(cashier,booking.InvoiceNumber,null,null,null,null,ct)).Rows.Count==0,"Cashier cannot see another user's order");
Check(await pos.PaymentOrderAsync(cashier,booking.InvoiceNumber,ct)==null,"Cashier cannot collect another user's order");
var payment=await pos.PaymentOrderAsync(actor,booking.InvoiceNumber,ct);
Check(payment?.Outstanding==booking.GrandTotal,"V2 payment search reads outstanding");
var payKey=Guid.NewGuid();
var collected=await pos.CollectAsync(actor,payKey,booking.Id,booking.GrandTotal,2,null,"CI-V2-KNET",ct);
Check(collected.Outstanding==0m,"V2 actual payment posted");
Check((await pos.RecoverTransactionAsync(actor,payKey,2,ct))?.Invoice==booking.InvoiceNumber,"SIMPLE-08 recover committed payment by original key");
Check(await pos.RecoverTransactionAsync(cashier,payKey,2,ct)==null,"SIMPLE-08 another cashier cannot recover owner payment");
Check(await pos.RecoverTransactionAsync(actor,Guid.NewGuid(),2,ct)==null,"SIMPLE-08 unknown key is not a committed payment");
var sealedBookingKey=Guid.NewGuid();
var sealedQuote=await pos.BookWalkInAsync(actor,sealedBookingKey,bookingCustomer,cartJson,ct,preview:true);
await Reject<UnauthorizedAccessException>(()=>pos.SealPosRequestAsync(actor,cashier,sealedBookingKey,1,ct),"SIMPLE-08C4 cashier cannot approve recovery");
await Reject<UnauthorizedAccessException>(()=>pos.SealPosRequestAsync(actor,actor with{AuthVersion=actor.AuthVersion+1},sealedBookingKey,1,ct),"SIMPLE-08C4 stale approver rejected");
await pos.SealPosRequestAsync(actor,actor,sealedBookingKey,1,ct);
await pos.SealPosRequestAsync(actor,actor,sealedBookingKey,1,ct);
await Reject<FreshBookingConflictException>(()=>pos.BookWalkInAsync(actor,sealedBookingKey,bookingCustomer,cartJson,ct,confirmedQuote:sealedQuote.Quote),"SIMPLE-08C4 sealed booking key rejects late submission");
await Reject<FreshBookingConflictException>(()=>pos.SealPosRequestAsync(actor,actor,bookingKey,1,ct),"SIMPLE-08C4 committed booking cannot be sealed");
var sealedPaymentKey=Guid.NewGuid();
await pos.SealPosRequestAsync(actor,actor,sealedPaymentKey,2,ct);
await Reject<FreshBookingConflictException>(()=>pos.CollectAsync(actor,sealedPaymentKey,booking.Id,1m,2,null,"CI-SEALED-PAYMENT",ct),"SIMPLE-08C4 sealed payment key rejects late submission");
await Reject<FreshBookingConflictException>(()=>pos.SealPosRequestAsync(actor,actor,payKey,2,ct),"SIMPLE-08C4 committed payment cannot be sealed");
Check(await pos.RecoverTransactionAsync(actor,sealedBookingKey,1,ct) is null&&await pos.RecoverTransactionAsync(actor,sealedPaymentKey,2,ct) is null,"SIMPLE-08C4 seals are not financial transactions");
Check((await pos.CollectAsync(actor,payKey,booking.Id,booking.GrandTotal,2,null,"CI-V2-KNET",ct)).Replayed,"V2 duplicate payment retry");
var receipt=await pos.ReceiptAsync(actor,booking.Id,ct);
Check(receipt?.Invoice==booking.InvoiceNumber&&receipt.Received==booking.GrandTotal&&receipt.Lines.Count==1,"V2 actual invoice source reads saved order and payment");
Check(receipt!.CashierNameAr=="مالك تجريبي"&&receipt.Lines[0].SizeAr=="متوسط"&&receipt.Lines[0].ColourAr=="أزرق","V2 Arabic receipt reads saved size colour and cashier");
await Reject<UnauthorizedAccessException>(()=>pos.ReceiptAsync(cashier,booking.Id,ct),"Cashier cannot print another user's invoice");
var pickupJobs=new FreshJobCardService(cs);
await Reject<FreshBookingConflictException>(()=>pos.HandoverAsync(actor,booking.Id,ct),"Paid tailoring order cannot be handed over before QC");
var pickupJob=(await pickupJobs.ReadAsync(currentTailor,null,null,ct)).Rows.Single(x=>x.Invoice==booking.InvoiceNumber);
var pickupDetail=await pickupJobs.ReadAsync(currentTailor,pickupJob.Id,null,ct);
Check(pickupDetail.MaterialRequirements?.Single().PlannedQuantity==3.5m,"Booked job snapshots standard material quantity");
var requirementAfterBooking=await purchaseSvc.RequirementsAsync(actor,id,ct);
await purchaseSvc.SaveRequirementAsync(actor,id,requirementAfterBooking.Version,matId,4m,ct);
Check((await pickupJobs.ReadAsync(currentTailor,pickupJob.Id,null,ct)).MaterialRequirements?.Single().PlannedQuantity==3.5m,"Changing product material quantity does not alter booked job");
Check((await purchaseSvc.RequirementsAsync(actor,id,ct)).Rows.Single().Quantity==4m,"Master change applies to future bookings");
Check(pickupDetail.ReferencePhoto?.LocalName=="product-11111111111111111111111111111111.jpg","Assigned job detail uses existing catalogue photo metadata");
Check((await pickupJobs.ReadAsync(currentTailor,null,null,ct)).ReferencePhoto is null,"Job list does not fetch photo metadata");
var bookedMeasurement=pickupDetail.Measurements.Single();
Check(bookedMeasurement.Id==chest.MeasurementId&&bookedMeasurement.Numeric==101m&&bookedMeasurement.Method==2,"Booked measurement identity and method available");
foreach(var forbidden in new[]{actor,grantedAdmin,cashier})
    await Reject<UnauthorizedAccessException>(()=>pickupJobs.CorrectMeasurementAsync(forbidden,pickupJob.Id,pickupJob.Version,bookedMeasurement.Id,"102","CI correction",ct),"Only tailor can correct booked measurement");
await Reject<ArgumentException>(()=>pickupJobs.CorrectMeasurementAsync(currentTailor,pickupJob.Id,pickupJob.Version,bookedMeasurement.Id,"201","CI invalid value",ct),"Measurement outside configured bounds rejected");
await Reject<ArgumentException>(()=>pickupJobs.CorrectMeasurementAsync(currentTailor,pickupJob.Id,pickupJob.Version,bookedMeasurement.Id,"102",null,ct),"Measurement reason required");
await Reject<KeyNotFoundException>(()=>pickupJobs.CorrectMeasurementAsync(currentTailor,pickupJob.Id,pickupJob.Version,int.MaxValue,"102","CI foreign field",ct),"Foreign measurement rejected");
await pickupJobs.CorrectMeasurementAsync(currentTailor,pickupJob.Id,pickupJob.Version,bookedMeasurement.Id,"102.25","CI correction",ct);
await Reject<FreshProductConflictException>(()=>pickupJobs.CorrectMeasurementAsync(currentTailor,pickupJob.Id,pickupJob.Version,bookedMeasurement.Id,"103","CI stale correction",ct),"Stale measurement edit rejected");
var correctedDetail=await pickupJobs.ReadAsync(currentTailor,pickupJob.Id,null,ct);
Check(correctedDetail.Measurements.Single().Numeric==102.25m&&correctedDetail.Measurements.Single().Method==2&&correctedDetail.Rows.Single().Status==pickupJob.Status,"Correction changes only measurement value");
pickupJob=correctedDetail.Rows.Single();
await using(var measurementDb=new SqlConnection(bootstrap))
{
    await measurementDb.OpenAsync(ct);
    await using var audit=new SqlCommand("SELECT COUNT(*) FROM dbo.ActivityLogs WHERE OrderItemId=@item AND UserId=@actor AND Remarks=N'Production.MeasurementCorrected' AND TRY_CONVERT(decimal(9,2),JSON_VALUE(ChangesJson,'$.oldNumeric'))=101 AND TRY_CONVERT(decimal(9,2),JSON_VALUE(ChangesJson,'$.newNumeric'))=102.25 AND JSON_VALUE(ChangesJson,'$.reason')=N'CI correction';",measurementDb);
    audit.Parameters.Add("@item",System.Data.SqlDbType.BigInt).Value=pickupJob.Id;
    audit.Parameters.Add("@actor",System.Data.SqlDbType.Int).Value=currentTailor.UserId;
    Check((int)(await audit.ExecuteScalarAsync(ct))! ==1,"Measurement correction audited exactly once");
}
foreach(byte stage in new byte[]{2,3,4})
{
    await pickupJobs.UpdateAsync(currentTailor,pickupJob.Id,pickupJob.Version,stage,ct);
    pickupJob=(await pickupJobs.ReadAsync(currentTailor,pickupJob.Id,null,ct)).Rows.Single();
}
await Reject<FreshProductConflictException>(()=>pickupJobs.CorrectMeasurementAsync(currentTailor,pickupJob.Id,pickupJob.Version,bookedMeasurement.Id,"103","CI QC locked",ct),"Measurement cannot change during QC");
// Actual material use is recorded against the selected receipt while the job is awaiting QC.
var usageSource=(await purchaseSvc.StockAsync(actor,postingId,null,ct)).Rows.Single(x=>x.MaterialId==matId);
var usageKey=Guid.NewGuid();
var usageId=await purchaseSvc.SaveMaterialUsageAsync(actor,usageKey,pickupJob.Id,1,usageSource.Id,5m,1m,0.5m,"CI cutting waste",ct);
Check(await purchaseSvc.SaveMaterialUsageAsync(actor,usageKey,pickupJob.Id,1,usageSource.Id,5m,1m,0.5m,"CI cutting waste",ct)==usageId,"Material usage retry is idempotent");
var actualUsage=(await purchaseSvc.MaterialUsageAsync(actor,pickupJob.Id,null,ct)).Rows.Single();
Check(actualUsage.Consumed==3.5m&&actualUsage.Returned==1m&&actualUsage.Wasted==0.5m&&actualUsage.CostKwd==1.543m,"Actual consumed, leftover, waste and receipt cost");
var firstCostSummary=(await pickupJobs.ReadAsync(actor,pickupJob.Id,null,ct)).ItemFinancials!;
Check(firstCostSummary.MaterialCost==1.543m&&firstCostSummary.LabourCost is null&&firstCostSummary.RecordedDirectBalance is null,"MAT-06A owner sees recorded material cost but no balance while labour is missing");
Check((await purchaseSvc.StockAsync(actor,null,null,ct)).Balances.Single(x=>x.MaterialId==matId).AvailableQuantity==11m,"Material stock deducted once, returned leftover remains available");
await Reject<ArgumentException>(()=>purchaseSvc.SaveMaterialUsageAsync(actor,Guid.NewGuid(),pickupJob.Id,1,usageSource.Id,12m,1m,0m,null,ct),"Material usage blocks oversell even with returned quantity");
await Reject<ArgumentException>(()=>purchaseSvc.SaveMaterialUsageAsync(actor,Guid.NewGuid(),pickupJob.Id,1,usageSource.Id,1m,0m,0.5m,null,ct),"Waste requires reason");
Check((await purchaseSvc.MaterialUsageAsync(currentTailor,pickupJob.Id,null,ct)).Rows.All(x=>x.CostKwd is null),"Assigned tailor material history has no costs");
await Reject<FreshPurchaseConflictException>(()=>purchaseSvc.SaveMaterialUsageAsync(actor,usageKey,pickupJob.Id,1,usageSource.Id,6m,1m,0.5m,"CI cutting waste",ct),"Changed material usage retry rejected");
var usageCard=await pickupJobs.ReadAsync(currentTailor,pickupJob.Id,null,ct);
Check(usageCard.ItemFinancials is null&&usageCard.MaterialQuantities?.Single() is {Taken:5m,Returned:1m,Consumed:3.5m,Wasted:0.5m},"Assigned tailor job card exposes quantities but no financial data");
Check((await pickupJobs.ReadAsync(currentTailor,null,null,ct)).MaterialQuantities?.Count==0,"Job list does not expose material usage from individual cards");
var takeKey=Guid.NewGuid();
var issueId=await purchaseSvc.SaveMaterialUsageAsync(currentTailor,takeKey,pickupJob.Id,1,usageSource.Id,2m,0m,0m,"CI issue",ct,1);
Check(await purchaseSvc.SaveMaterialUsageAsync(currentTailor,takeKey,pickupJob.Id,1,usageSource.Id,2m,0m,0m,"CI issue",ct,1)==issueId,"Tailor issue retry safe");
Check((await purchaseSvc.StockAsync(actor,null,null,ct)).Balances.Single(x=>x.MaterialId==matId).AvailableQuantity==9m,"Take material deducts immediately");
await Reject<ArgumentException>(()=>purchaseSvc.SaveMaterialUsageAsync(currentTailor,Guid.NewGuid(),pickupJob.Id,0,0,0m,3m,0m,null,ct,2,issueId),"Over-return blocked");
var returnKey=Guid.NewGuid();
var returnedId=await purchaseSvc.SaveMaterialUsageAsync(currentTailor,returnKey,pickupJob.Id,0,0,0m,2m,0m,"CI full return",ct,2,issueId);
Check(await purchaseSvc.SaveMaterialUsageAsync(currentTailor,returnKey,pickupJob.Id,0,0,0m,2m,0m,"CI full return",ct,2,issueId)==returnedId,"Return retry safe");
Check((await purchaseSvc.StockAsync(actor,null,null,ct)).Balances.Single(x=>x.MaterialId==matId).AvailableQuantity==11m,"Full return restores stock");
Check((await purchaseSvc.MaterialUsageAsync(actor,pickupJob.Id,null,ct)).Rows.Where(x=>x.Id==issueId||x.Id==returnedId).Sum(x=>x.CostKwd)==0m,"Full return restores exact issued cost");
await Reject<UnauthorizedAccessException>(()=>purchaseSvc.MaterialUsageAsync(cashier,pickupJob.Id,null,ct),"Cashier cannot access material usage");
var wasteIssue=await purchaseSvc.SaveMaterialUsageAsync(currentTailor,Guid.NewGuid(),pickupJob.Id,1,usageSource.Id,0.5m,0m,0m,"CI waste issue",ct,1);
var beforeWaste=(await purchaseSvc.StockAsync(actor,null,null,ct)).Balances.Single(x=>x.MaterialId==matId).AvailableQuantity;
await purchaseSvc.SaveMaterialUsageAsync(currentTailor,Guid.NewGuid(),pickupJob.Id,0,0,0m,0m,0.1m,"CI waste only",ct,3,wasteIssue);
Check((await purchaseSvc.StockAsync(actor,null,null,ct)).Balances.Single(x=>x.MaterialId==matId).AvailableQuantity==beforeWaste,"Waste never deducts stock twice");
await Reject<ArgumentException>(()=>purchaseSvc.SaveMaterialUsageAsync(currentTailor,Guid.NewGuid(),pickupJob.Id,0,0,0m,0.5m,0m,null,ct,2,wasteIssue),"Cannot return material already recorded as waste");
await purchaseSvc.SaveMaterialUsageAsync(currentTailor,Guid.NewGuid(),pickupJob.Id,0,0,0m,0.3m,0m,null,ct,2,wasteIssue);
Check((await purchaseSvc.MaterialUsageAsync(currentTailor,pickupJob.Id,null,ct)).Issues.Single().Remaining==0.1m,"Remaining issued material reconciles partial return and waste");
var pickupRecordedCost=(await purchaseSvc.MaterialUsageAsync(actor,pickupJob.Id,null,ct)).Rows.Sum(x=>x.CostKwd);
var pickupFinancialPage=await pickupJobs.ReadAsync(actor,pickupJob.Id,null,ct);
Check(pickupFinancialPage.ItemFinancials?.MaterialCost==pickupRecordedCost,"MAT-06A material summary matches issue return and waste ledger");
await pickupJobs.RecordLabourAsync(actor,pickupJob.Id,pickupFinancialPage.Rows.Single().Version,2m,"CI recorded direct cost",ct);
pickupFinancialPage=await pickupJobs.ReadAsync(actor,pickupJob.Id,null,ct);
var pickupFinancial=pickupFinancialPage.ItemFinancials!;
Check(pickupFinancial.MaterialCost==pickupRecordedCost&&pickupFinancial.LabourCost==2m&&pickupFinancial.RecordedDirectBalance==pickupFinancial.Revenue-pickupRecordedCost-2m,"MAT-06A owner recorded direct balance matches job revenue less both costs");
Check((await pickupJobs.ReadAsync(currentTailor,pickupJob.Id,null,ct)).ItemFinancials is null,"MAT-06A tailor cannot read recorded direct costs");
pickupJob=pickupFinancialPage.Rows.Single();
await pickupJobs.QualityCheckAsync(actor,pickupJob.Id,pickupJob.Version,true,null,ct);
Check((await purchaseSvc.MaterialUsageAsync(currentTailor,pickupJob.Id,null,ct)).Issues.Count==0,"QC closes outstanding issued material");
await Reject<ArgumentException>(()=>purchaseSvc.SaveMaterialUsageAsync(currentTailor,Guid.NewGuid(),pickupJob.Id,0,0,0m,0.1m,0m,null,ct,2,wasteIssue),"Closed issue cannot return after QC");
Check(await pos.HandoverAsync(actor,booking.Id,ct)==booking.InvoiceNumber,"V2 paid and QC-approved tailoring pickup");
Check((await pos.DashboardAsync(actor,ct)).TodayNetCollection==booking.GrandTotal,"V2 dashboard matches actual payment");
Console.WriteLine("V2 OPERATIONAL ACCEPTANCE PASS");

// Exercise the restored production procedures using real employee identities and booking.
var simpleTailoringProduct=(await product.GetAsync(actor,simpleTailoring,ct))!;
var simpleTailoringCart=System.Text.Json.JsonSerializer.Serialize(new[]{new FreshBookingLine(simpleTailoring,1,null,null,simpleTailoringProduct.Price,[])},new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
var simpleTailoringKey=Guid.NewGuid();
var simpleTailoringQuote=await pos.BookWalkInAsync(actor,simpleTailoringKey,bookingCustomer,simpleTailoringCart,ct,preview:true);
var simpleTailoringBooking=await pos.BookWalkInAsync(actor,simpleTailoringKey,bookingCustomer,simpleTailoringCart,ct,confirmedQuote:simpleTailoringQuote.Quote);
var jobs=new FreshJobCardService(cs);
var job=(await jobs.ReadAsync(currentTailor,null,null,ct)).Rows.Single(x=>x.Invoice==simpleTailoringBooking.InvoiceNumber);
Check(job.Status==1&&job.AlterationReason is null,"V2 assigned job starts New without rework instructions");
Check((await jobs.ReadAsync(currentTailor,job.Id,null,ct)).ReferencePhoto is null,"Job without a catalogue photo remains readable");
await Reject<UnauthorizedAccessException>(()=>jobs.UpdateAsync(actor,job.Id,job.Version,2,ct),"Owner cannot impersonate tailor production update");
await Reject<FreshProductConflictException>(()=>jobs.UpdateAsync(currentTailor,job.Id,job.Version,4,ct),"Tailor cannot skip production stages");
foreach(byte stage in new byte[]{2,3,4})
{
    await jobs.UpdateAsync(currentTailor,job.Id,job.Version,stage,ct);
    job=(await jobs.ReadAsync(currentTailor,job.Id,null,ct)).Rows.Single();
    Check(job.Status==stage,"V2 production stage "+stage);
}
await Reject<UnauthorizedAccessException>(()=>jobs.QualityCheckAsync(currentTailor,job.Id,job.Version,true,null,ct),"Tailor cannot approve own QC");
await Reject<ArgumentException>(()=>jobs.RecordLabourAsync(actor,job.Id,job.Version,2m,"CI premature no material",ct,true),"MAT-06A.1 no-material confirmation requires approved QC");
await Reject<ArgumentException>(()=>jobs.QualityCheckAsync(actor,job.Id,job.Version,false,null,ct),"QC rework requires reason");
async Task<int> ReservedForJob(long item)
{
    await using var db=new SqlConnection(bootstrap);await db.OpenAsync(ct);
    await using var cmd=new SqlCommand("SELECT COALESCE(SUM(CONVERT(int,ReservedMinutes)),0) FROM dbo.ProductionReservations WHERE OrderItemId=@item AND Status IN(1,2)",db);
    cmd.Parameters.AddWithValue("@item",item);return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
}
var originalReserved=await ReservedForJob(job.Id);
var originalQcVersion=job.Version;
await Reject<ArgumentException>(()=>jobs.QualityCheckAsync(actor,job.Id,job.Version,false,"CI missing minutes",ct),"QC rework requires positive additional minutes");
Check(await ReservedForJob(job.Id)==originalReserved,"Invalid QC rework leaves reservations unchanged");
await jobs.QualityCheckAsync(actor,job.Id,job.Version,false,"CI fitting correction",ct,15);
Check(await ReservedForJob(job.Id)==originalReserved+15,"QC return reserves additional minutes exactly once");
await Reject<FreshProductConflictException>(()=>jobs.QualityCheckAsync(actor,job.Id,originalQcVersion,false,"CI stale retry",ct,15),"Stale QC return cannot reserve twice");
Check(await ReservedForJob(job.Id)==originalReserved+15,"Stale QC retry leaves reservations unchanged");
job=(await jobs.ReadAsync(currentTailor,job.Id,null,ct)).Rows.Single();
Check(job.Status==3&&job.AlterationReason=="CI fitting correction","V2 QC rejection exposes exact rework instructions to assigned tailor");
Check((await pos.DashboardAsync(currentTailor,ct)).ReworkJobs==1,"Assigned tailor dashboard counts work returned for alteration");
Check((await jobs.ReadAsync(currentTailor,null,null,ct)).Rows.Single(x=>x.Id==job.Id).AlterationReason=="CI fitting correction","Rework flag available in assigned job list");
await jobs.UpdateAsync(currentTailor,job.Id,job.Version,4,ct);
job=(await jobs.ReadAsync(currentTailor,job.Id,null,ct)).Rows.Single();
Check(job.AlterationReason=="CI fitting correction","Rework instructions remain until QC passes");
Check((await pos.DashboardAsync(currentTailor,ct)).ReworkJobs==0,"Resubmitted alteration is awaiting QC rather than actionable rework");
await jobs.QualityCheckAsync(actor,job.Id,job.Version,false,"CI sleeve correction",ct,20);
Check(await ReservedForJob(job.Id)==originalReserved+35,"Second QC return reserves only its additional minutes");
job=(await jobs.ReadAsync(currentTailor,job.Id,null,ct)).Rows.Single();
Check(job.Status==3&&job.AlterationReason=="CI sleeve correction","Latest QC rejection replaces previous rework instructions");
await jobs.UpdateAsync(currentTailor,job.Id,job.Version,4,ct);
job=(await jobs.ReadAsync(currentTailor,job.Id,null,ct)).Rows.Single();
await jobs.QualityCheckAsync(actor,job.Id,job.Version,true,null,ct);
job=(await jobs.ReadAsync(currentTailor,job.Id,null,ct)).Rows.Single();
Check(job.Status==5&&job.AlterationReason is null,"V2 QC approval marks job ready and clears active rework instructions");
await Reject<UnauthorizedAccessException>(()=>jobs.RecordLabourAsync(currentTailor,job.Id,job.Version,2m,"CI",ct),"Tailor cannot record labour cost");
await jobs.RecordLabourAsync(actor,job.Id,job.Version,2m,"CI labour",ct);
var costPage=await jobs.ReadAsync(actor,job.Id,null,ct);
Check(costPage.ItemFinancials?.LabourCost==2m,"V2 owner labour cost persisted");
Check(costPage.ItemFinancials?.MaterialCost is null&&costPage.ItemFinancials?.RecordedDirectBalance is null,"MAT-06A missing material records are not represented as zero cost or profit");
Check((await jobs.ReadAsync(currentTailor,job.Id,null,ct)).ItemFinancials is null,"Tailor cannot read labour or margin");
job=costPage.Rows.Single();
await Reject<UnauthorizedAccessException>(()=>jobs.RecordLabourAsync(cashier,job.Id,job.Version,2m,"CI denied",ct,true),"MAT-06A.1 cashier cannot confirm zero cost");
await Reject<UnauthorizedAccessException>(()=>jobs.RecordLabourAsync(revokedAdmin,job.Id,job.Version,2m,"CI denied",ct,true),"MAT-06A.1 admin cannot confirm zero cost");
await Reject<UnauthorizedAccessException>(()=>jobs.RecordLabourAsync(currentTailor,job.Id,job.Version,2m,"CI denied",ct,true),"MAT-06A.1 tailor cannot confirm zero cost");
var limitedCostOwner=actor with {Permissions=FreshPermission.ViewAllOrders,Grantable=FreshPermission.None};
Check((await jobs.ReadAsync(limitedCostOwner,job.Id,null,ct)).ItemFinancials is null,"MAT-06A.1 owner without financial claim cannot see costs");
await Reject<UnauthorizedAccessException>(()=>jobs.RecordLabourAsync(limitedCostOwner,job.Id,job.Version,2m,"CI denied",ct,true),"MAT-06A.1 owner without financial claim cannot record costs");
await jobs.RecordLabourAsync(actor,job.Id,job.Version,2m,"CI no material used",ct,true);
costPage=await jobs.ReadAsync(actor,job.Id,null,ct);
Check(costPage.ItemFinancials is {NoMaterialConfirmed:true,MaterialCost:0m,LabourCost:2m} zeroCost&&zeroCost.RecordedDirectBalance==zeroCost.Revenue-2m,"MAT-06A.1 explicit zero material cost and direct balance");
job=costPage.Rows.Single();
await jobs.RecordLabourAsync(actor,job.Id,job.Version,2m,"CI correction",ct,false);
costPage=await jobs.ReadAsync(actor,job.Id,null,ct);
Check(costPage.ItemFinancials is {NoMaterialConfirmed:false,MaterialCost:null,RecordedDirectBalance:null},"MAT-06A.1 owner can undo mistaken confirmation");
job=costPage.Rows.Single();
await jobs.RecordLabourAsync(actor,job.Id,job.Version,2m,"CI confirmed no material",ct,true);
costPage=await jobs.ReadAsync(actor,job.Id,null,ct);
job=costPage.Rows.Single();
await jobs.RecordLabourAsync(actor,job.Id,job.Version,costPage.ItemFinancials!.Revenue+1m,"CI negative balance",ct);
costPage=await jobs.ReadAsync(actor,job.Id,null,ct);
Check(costPage.ItemFinancials?.RecordedDirectBalance==-1m,"MAT-06A.1 negative direct balance remains visible");
job=costPage.Rows.Single();
await jobs.RecordLabourAsync(actor,job.Id,job.Version,2m,"CI restore labour",ct);
job=(await jobs.ReadAsync(actor,job.Id,null,ct)).Rows.Single();
var oldDue=DateOnly.FromDateTime(job.OrderDue);
await jobs.ChangeDeliveryAsync(actor,job.Id,job.Version,oldDue,oldDue.AddDays(1),"CI revised promise",ct);
Check((await jobs.ReadAsync(actor,job.Id,null,ct)).Rows.Single().OrderDue==oldDue.AddDays(1).ToDateTime(TimeOnly.MinValue),"V2 revised delivery date persisted");
Check((await pos.ReceiptAsync(actor,simpleTailoringBooking.Id,ct))!.TailorNamesAr=="خياط","V2 Arabic receipt reads assigned tailor");

// MAT-07: an approved job can return to production; the previous zero confirmation must not survive.
job=(await jobs.ReadAsync(actor,job.Id,null,ct)).Rows.Single();
await jobs.QualityCheckAsync(actor,job.Id,job.Version,false,"CI confirmed zero rework",ct,1);
var reopenedCost=await jobs.ReadAsync(actor,job.Id,null,ct);
Check(reopenedCost.Rows.Single().Status==3&&reopenedCost.ItemFinancials is {NoMaterialConfirmed:false,MaterialCost:null,RecordedDirectBalance:null},"MAT-07 rework invalidates confirmed zero material cost");
var reopenedReport=await pos.JobProfitabilityAsync(actor,DateTime.UtcNow.AddHours(3).Date,DateTime.UtcNow.AddHours(3).Date,null,null,job.Invoice,2,ct);
Check(reopenedReport.Rows.Single(x=>x.Id==job.Id).Costs.RecordedDirectBalance is null,"MAT-07 reopened job appears as pending costing in report");
await jobs.UpdateAsync(currentTailor,job.Id,reopenedCost.Rows.Single().Version,4,ct);
job=(await jobs.ReadAsync(actor,job.Id,null,ct)).Rows.Single();
await jobs.QualityCheckAsync(actor,job.Id,job.Version,true,null,ct);
var reapprovedCost=await jobs.ReadAsync(actor,job.Id,null,ct);
Check(reapprovedCost.ItemFinancials is {NoMaterialConfirmed:false,MaterialCost:null,RecordedDirectBalance:null},"MAT-07 QC reapproval does not silently restore zero material cost");
await jobs.RecordLabourAsync(actor,job.Id,reapprovedCost.Rows.Single().Version,2m,"CI no material after rework",ct,true);
job=(await jobs.ReadAsync(actor,job.Id,null,ct)).Rows.Single();

Console.WriteLine("V2 PRODUCTION ACCEPTANCE PASS");

// Existing GCC customer workflows through the restricted application connection.
var customerService=new FreshCustomerService(cs,new FreshNationalIdProtector(Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))));
await using(var db=new SqlConnection(bootstrap))
{
    await db.OpenAsync(ct);
    await using var cmd=new SqlCommand("""
        INSERT dbo.Countries(CountryCode,Name,NameAr,PhoneCode,DeliveryDays,ShippingCharge)
        VALUES('SA',N'Saudi Arabia',N'السعودية','+966',14,5),('AE',N'UAE',N'الإمارات','+971',14,5),
              ('BH',N'Bahrain',N'البحرين','+973',14,5),('QA',N'Qatar',N'قطر','+974',14,5),
              ('OM',N'Oman',N'عمان','+968',14,5);
        """,db);
    await cmd.ExecuteNonQueryAsync(ct);
}
var gccIds=new Dictionary<string,long>();
foreach(var (countryCode,mobile,normalized) in new[]{
    ("KW","٥٥٥٠١٢٣٥","+96555501235"),("SA","0501234567","+966501234567"),
    ("AE","0501234567","+971501234567"),("BH","36012345","+97336012345"),
    ("QA","55012345","+97455012345"),("OM","92012345","+96892012345")})
{
    var f=new FreshCustomerForm{Name="CI "+countryCode,NameAr="عميل تجريبي",CountryCode=countryCode,Mobile=mobile,
        City="Test city",District="Test district",Street="Test street",House="1234",
        Area="Test area",Block="1",PostalCode="12345",AdditionalNumber="4321",ShortAddress="ABCD1234",
        NationalId=countryCode=="OM"?"12345678":null};
    var customerId=await customerService.CreateAsync(cashier,f,ct);
    gccIds.Add(countryCode,customerId);
    Check((await customerService.SearchAsync(actor,normalized,null,ct)).Rows.Single().Id==customerId,"V2 customer create and mobile search "+countryCode);
    Check((await customerService.GetEditAsync(actor,customerId,ct))!.Mobile==normalized,"V2 normalized saved mobile "+countryCode);
    await Reject<FreshCustomerDuplicateException>(()=>customerService.CreateAsync(cashier,f,ct),"Duplicate customer mobile rejected "+countryCode);
}
var savedLocal=(await customerService.SearchAsync(cashier,"+96555501235",null,ct,"KW",includeKuwaitAddress:true)).Rows.Single();
Check(savedLocal.KuwaitAddress is {Area:"Test area",Block:"1",Street:"Test street",House:"1234"},"POS reads saved Kuwait address from existing customer record");
Check((await customerService.SearchAsync(cashier,"+96555501235",null,ct)).Rows.Single().KuwaitAddress is null,"Customer master search does not load address details");
var localCustomers=await customerService.SearchAsync(cashier,"CI ",null,ct,"KW");
Check(localCustomers.Rows.Any(x=>x.Id==gccIds["KW"])&&localCustomers.Rows.All(x=>x.CountryCode=="KW"),"POS Kuwait filter applies before pagination");
Check((await customerService.SearchAsync(cashier,"+966501234567",null,ct,"KW")).Rows.Count==0,"Local channel excludes GCC exact mobile match");
Check((await customerService.SearchAsync(cashier,"+966501234567",null,ct)).Rows.Single().Id==gccIds["SA"],"Unfiltered Website customer search includes Saudi customer");
var saEdit=(await customerService.GetEditAsync(actor,gccIds["SA"],ct))!;
saEdit.PostalCode="123";
await Reject<ArgumentException>(()=>customerService.UpdateAsync(actor,saEdit,ct),"Invalid Saudi address rejected");
var omEdit=(await customerService.GetEditAsync(actor,gccIds["OM"],ct))!;
Check(omEdit.NationalId is null,"Oman National ID never redisplayed");
omEdit.Notes="CI same-country edit";
Check(await customerService.UpdateAsync(actor,omEdit,ct),"Oman same-country edit without re-entry of ID");
await Reject<UnauthorizedAccessException>(()=>customerService.SearchAsync(currentTailor,null,null,ct),"Tailor cannot search customer master");
await Reject<UnauthorizedAccessException>(()=>customerService.HistoryAsync(cashier,bookingCustomer,null,ct),"Cashier without all-orders permission cannot read customer history");
var history=(await customerService.HistoryAsync(actor,bookingCustomer,null,ct))!;
Check(history.Orders.Any(x=>x.Id==booking.Id),"V2 customer order history");
var historyOrder=(await customerService.HistoryOrderAsync(actor,bookingCustomer,booking.Id,null,ct))!;
var historyMeasurement=(await customerService.HistoryMeasurementsAsync(actor,bookingCustomer,booking.Id,historyOrder.Items.Single().Id,null,ct))!;
Check(historyMeasurement.Measurements.Any(x=>x.Numeric==102.25m&&x.Method==2),"V2 customer order history reads corrected measurement; original retained in verified audit");
var customerEdit=(await customerService.GetEditAsync(actor,bookingCustomer,ct))!;
customerEdit.CountryCode="AE";customerEdit.Mobile="0509876543";customerEdit.City="Test city";customerEdit.District="Test district";
customerEdit.Street="Test street";customerEdit.House="1234";
Check(await customerService.UpdateAsync(actor,customerEdit,ct),"V2 customer country and mobile change");
await Reject<FreshCustomerConflictException>(()=>customerService.UpdateAsync(actor,customerEdit,ct),"Stale customer edit rejected");
Check((await customerService.GetEditAsync(actor,bookingCustomer,ct))!.Mobile=="+971509876543","V2 customer country change normalized new mobile");
Check((await pos.ReceiptAsync(actor,booking.Id,ct))!.Mobile=="+96555509999","Old invoice retains original customer mobile");
Console.WriteLine("V2 GCC CUSTOMER ACCEPTANCE PASS");

// Existing sales channels, payment and shipment workflows on the same fresh V2 database.
var todayKuwait=DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3));
var homeKey=Guid.NewGuid();
var homeQuote=await pos.BookWalkInAsync(cashier,homeKey,gccIds["KW"],simpleTailoringCart,ct,channel:2,fulfillment:2,
    area:"CI area",block:"1",street:"CI street",house:"1234",preview:true);
Check(homeQuote.DeliveryDate==todayKuwait.AddDays(10)&&homeQuote.ShippingCharge==0m,"V2 Kuwait ten working days and free home shipping fixture");
var homeOrder=await pos.BookWalkInAsync(cashier,homeKey,gccIds["KW"],simpleTailoringCart,ct,channel:2,fulfillment:2,
    area:"CI area",block:"1",street:"CI street",house:"1234",confirmedQuote:homeQuote.Quote);
Check(homeOrder.InvoiceNumber.StartsWith("IBD-H-"),"V2 home visit booking");
var cashierCostJob=(await jobs.ReadAsync(cashier,null,null,ct,search:homeOrder.InvoiceNumber)).Rows.Single();
Check((await jobs.ReadAsync(cashier,cashierCostJob.Id,null,ct)).ItemFinancials is null,"MAT-06A.1 cashier can read own job but not costing");
// The home visit is a real uncosted job, unlike the two already costed jobs above.
var profitToday=DateTime.UtcNow.AddHours(3).Date;
var profitPage=await pos.JobProfitabilityAsync(actor,profitToday,profitToday,null,null,null,null,ct);
var profitPickup=profitPage.Rows.Single(x=>x.Id==pickupJob.Id);
Check(profitPickup.Costs==pickupFinancial,"MAT-06B delivered job report matches recorded job card costs");
var profitZero=profitPage.Rows.Single(x=>x.Id==job.Id);
Check(profitZero.Costs.NoMaterialConfirmed&&profitZero.Costs.MaterialCost==0m&&profitZero.Costs.RecordedDirectBalance.HasValue,"MAT-06B explicit zero stays distinct from missing material");
Check(profitPage.PendingCount>0&&profitPage.Rows.Single(x=>x.Id==cashierCostJob.Id).Costs is {MaterialCost:null,LabourCost:null,RecordedDirectBalance:null},"MAT-06B pending costing kept visible for actual new home visit job");
var profitRecorded=await pos.JobProfitabilityAsync(actor,profitToday,profitToday,null,2,null,1,ct);
Check(profitRecorded.Rows.All(x=>x.Kind==2&&x.Costs.RecordedDirectBalance.HasValue),"MAT-06B recorded filter");
var profitPending=await pos.JobProfitabilityAsync(actor,profitToday,profitToday,null,null,null,2,ct);
Check(profitPending.Rows.Any(x=>x.Id==cashierCostJob.Id)&&profitPending.Rows.All(x=>x.Costs.RecordedDirectBalance is null)&&profitPending.RecordedCount==0,"MAT-06B pending filter");
var profitSearch=await pos.JobProfitabilityAsync(actor,profitToday,profitToday,tailorId,2,pickupJob.Invoice,null,ct);
Check(profitSearch.Rows.Count==1&&profitSearch.Rows[0].Id==pickupJob.Id,"MAT-06B invoice and tailor filter");
Check(profitPage.RecordedBalance==profitPage.Rows.Where(x=>x.Costs.RecordedDirectBalance.HasValue).Sum(x=>x.Costs.RecordedDirectBalance!.Value),"MAT-06B aggregate uses only paired recorded costs");
await Reject<UnauthorizedAccessException>(()=>pos.JobProfitabilityAsync(currentTailor,null,null,null,null,null,null,ct),"MAT-06B tailor report denied");
await Reject<UnauthorizedAccessException>(()=>pos.JobProfitabilityAsync(cashier,null,null,null,null,null,null,ct),"MAT-06B cashier report denied");
await Reject<UnauthorizedAccessException>(()=>pos.JobProfitabilityAsync(revokedAdmin,null,null,null,null,null,null,ct),"MAT-06B admin report denied");
await Reject<UnauthorizedAccessException>(()=>pos.JobProfitabilityAsync(limitedCostOwner,null,null,null,null,null,null,ct),"MAT-06B restricted owner denied");
await Reject<UnauthorizedAccessException>(()=>pos.JobProfitabilityAsync(actor with {AuthVersion=actor.AuthVersion+1},null,null,null,null,null,null,ct),"MAT-06B stale SQL identity denied");
await Reject<ArgumentException>(()=>pos.JobProfitabilityAsync(actor,profitToday,profitToday.AddDays(-1),null,null,null,null,ct),"MAT-06B invalid date range denied");

var cashKey=Guid.NewGuid();
await Reject<ArgumentException>(()=>pos.CollectAsync(cashier,cashKey,homeOrder.Id,2m,1,5m,null,ct),"Cash payment requires own open register");
var openKey=Guid.NewGuid();
await pos.RegisterAsync(cashier,1,openKey,null,25m,ct);
await pos.RegisterAsync(cashier,1,openKey,null,25m,ct);
var register=(await pos.RegisterAsync(cashier,0,null,null,null,ct))!;
Check(register.Opening==25m&&register.Expected==25m&&register.ClosedUtc is null,"V2 cash register open and retry");
await Reject<FreshBookingConflictException>(()=>pos.RegisterAsync(cashier,1,Guid.NewGuid(),null,25m,ct),"Duplicate open register rejected");
await Reject<FreshBookingConflictException>(()=>pos.RegisterAsync(actor,2,Guid.NewGuid(),register.Id,25m,ct),"Cannot close another employee's register");
var partial=await pos.CollectAsync(cashier,cashKey,homeOrder.Id,2m,1,5m,null,ct);
Check(partial.Outstanding==homeOrder.GrandTotal-2m,"V2 partial cash payment");
Check((await pos.CollectAsync(cashier,cashKey,homeOrder.Id,2m,1,5m,null,ct)).Replayed,"V2 cash payment retry");
await Reject<ArgumentException>(()=>pos.CollectAsync(cashier,Guid.NewGuid(),homeOrder.Id,homeOrder.GrandTotal,3,null,"CI-OVERPAY",ct),"Overpayment rejected");
var card=await pos.CollectAsync(cashier,Guid.NewGuid(),homeOrder.Id,partial.Outstanding,3,null,"CI-HOME-CARD",ct);
Check(card.Outstanding==0m,"V2 remaining card payment");
var homeReceipt=(await pos.ReceiptAsync(cashier,homeOrder.Id,ct))!;
Check(homeReceipt.SalesChannel=="Home Visit"&&homeReceipt.VisitArea=="CI area"&&homeReceipt.Received==homeOrder.GrandTotal
    &&homeReceipt.Payments.Single(p=>p.Method==1).Change==3m,"V2 home receipt and cash change");
Check((await pos.RegisterAsync(cashier,0,null,null,null,ct))!.Expected==27m,"V2 cash reconciliation excludes card");
var closeKey=Guid.NewGuid();
await pos.RegisterAsync(cashier,2,closeKey,register.Id,26m,ct);
await pos.RegisterAsync(cashier,2,closeKey,register.Id,26m,ct);
var closed=(await pos.RegisterAsync(cashier,0,null,null,null,ct))!;
Check(closed.ClosedUtc is not null&&closed.Expected==27m&&closed.Counted==26m,"V2 register close retains shortage and retry is safe");
await Reject<UnauthorizedAccessException>(()=>pos.RegisterAsync(currentTailor,0,null,null,null,ct),"Tailor cannot view register");

var estimateKey=Guid.NewGuid();
var estimate=await pos.BookWalkInAsync(actor,estimateKey,gccIds["SA"],simpleTailoringCart,ct,channel:3,fulfillment:2,preview:true,scheduleOnly:true);
Check(estimate.Id==0&&estimate.Quote==""&&estimate.LineDates?.Length==1&&estimate.ShippingCharge==5m,"GCC schedule estimate works before website reference and address confirmation");
await Reject<ArgumentException>(()=>pos.BookWalkInAsync(actor,estimateKey,gccIds["SA"],simpleTailoringCart,ct,channel:3,fulfillment:2,scheduleOnly:true),"Schedule-only request cannot commit");
await Reject<FreshBookingQuoteException>(()=>pos.BookWalkInAsync(actor,estimateKey,gccIds["SA"],simpleTailoringCart,ct,channel:3,fulfillment:2,websiteRef:"CI-ESTIMATE",savedAddress:true,confirmedQuote:estimate.Quote),"Schedule estimate cannot authorize real booking");
var localEstimate=await pos.BookWalkInAsync(actor,Guid.NewGuid(),gccIds["KW"],simpleTailoringCart,ct,fulfillment:2,preview:true,scheduleOnly:true);
Check(localEstimate.Id==0&&localEstimate.Quote==""&&localEstimate.LineDates?.Length==1,"Kuwait schedule estimate works before delivery address");
var webKey=Guid.NewGuid();
foreach(var invalidChannel in new byte[]{1,2})
    await Reject<ArgumentException>(()=>pos.BookWalkInAsync(actor,Guid.NewGuid(),gccIds["SA"],simpleTailoringCart,ct,channel:invalidChannel,fulfillment:2,savedAddress:true,preview:true),"GCC booking rejects non-Website channel");
var webQuote=await pos.BookWalkInAsync(actor,webKey,gccIds["SA"],simpleTailoringCart,ct,channel:3,fulfillment:2,
    websiteRef:"CI-WEB-1",savedAddress:true,preview:true);
Check(webQuote.DeliveryDate==todayKuwait.AddDays(14)&&webQuote.ShippingCharge==5m,"V2 GCC fourteen working days and configured shipping charge");
var webOrder=await pos.BookWalkInAsync(actor,webKey,gccIds["SA"],simpleTailoringCart,ct,channel:3,fulfillment:2,
    websiteRef:"CI-WEB-1",savedAddress:true,confirmedQuote:webQuote.Quote);
Check(webOrder.InvoiceNumber.StartsWith("IBD-W-"),"V2 website order booking");
await Reject<FreshBookingConflictException>(()=>pos.BookWalkInAsync(actor,Guid.NewGuid(),gccIds["SA"],simpleTailoringCart,ct,
    channel:3,fulfillment:2,websiteRef:"CI-WEB-1",savedAddress:true,preview:true),"Duplicate website reference rejected");
var shipKey=Guid.NewGuid();
await Reject<FreshBookingConflictException>(()=>pos.RecordShipmentAsync(actor,webOrder.Id,shipKey,"CI-CARRIER-1","CI-TRACK-1",1m,1,3m,ct),"Unpaid unfinished order cannot ship");
await pos.CollectAsync(actor,Guid.NewGuid(),webOrder.Id,webOrder.GrandTotal,2,null,"CI-WEB-KNET",ct);
await Reject<FreshBookingConflictException>(()=>pos.RecordShipmentAsync(actor,webOrder.Id,shipKey,"CI-CARRIER-1","CI-TRACK-1",1m,1,3m,ct),"Paid unfinished order cannot ship");
var webJob=(await jobs.ReadAsync(currentTailor,null,null,ct)).Rows.Single(x=>x.Invoice==webOrder.InvoiceNumber);
foreach(byte stage in new byte[]{2,3,4})
{
    await jobs.UpdateAsync(currentTailor,webJob.Id,webJob.Version,stage,ct);
    webJob=(await jobs.ReadAsync(currentTailor,webJob.Id,null,ct)).Rows.Single();
}
await jobs.QualityCheckAsync(actor,webJob.Id,webJob.Version,true,null,ct);
var shipPage=(await pos.ShipmentAsync(actor,webOrder.Id,ct))!;
Check(shipPage.Country=="SA"&&shipPage.AllReady&&shipPage.Outstanding==0m&&shipPage.ShippingCharge==5m,"V2 paid QC-approved GCC shipment page");
await pos.RecordShipmentAsync(actor,webOrder.Id,shipKey,"CI-CARRIER-1","CI-TRACK-1",1m,1,3m,ct);
await pos.RecordShipmentAsync(actor,webOrder.Id,shipKey,"CI-CARRIER-1","CI-TRACK-1",1m,1,3m,ct);
shipPage=(await pos.ShipmentAsync(actor,webOrder.Id,ct))!;
Check(shipPage.Tracking=="CI-TRACK-1"&&shipPage.Status==3&&shipPage.OrderStatus==4,"V2 carrier details recorded and duplicate retry safe");
await pos.SetShipmentStatusAsync(actor,webOrder.Id,shipPage.Version,4,"CI in transit",ct);
shipPage=(await pos.ShipmentAsync(actor,webOrder.Id,ct))!;
Check(shipPage.Status==4&&shipPage.OrderStatus==5,"V2 shipment in transit");
await pos.SetShipmentStatusAsync(actor,webOrder.Id,shipPage.Version,6,"CI delivered",ct);
shipPage=(await pos.ShipmentAsync(actor,webOrder.Id,ct))!;
Check(shipPage.Status==6&&shipPage.OrderStatus==6,"V2 GCC delivered");
await Reject<FreshBookingConflictException>(()=>pos.SetShipmentStatusAsync(actor,webOrder.Id,shipPage.Version,4,"CI invalid reopen",ct),"Delivered shipment cannot reopen");
Console.WriteLine("V2 SALES CHANNEL REGISTER AND SHIPMENT ACCEPTANCE PASS");

// V2 equivalents of the legacy reference transaction races: exercise the real service.
var concurrentBookingKey=Guid.NewGuid();
var concurrentQuote=await pos.BookWalkInAsync(actor,concurrentBookingKey,gccIds["KW"],simpleTailoringCart,ct,preview:true);
var bookingGate=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
async Task<FreshBookedOrder?> ConcurrentBooking()
{
    await bookingGate.Task;
    try{return await pos.BookWalkInAsync(actor,concurrentBookingKey,gccIds["KW"],simpleTailoringCart,ct,confirmedQuote:concurrentQuote.Quote);}
    catch(FreshBookingConflictException){return null;}
}
var bookingRace=new[]{ConcurrentBooking(),ConcurrentBooking()};
bookingGate.SetResult(true);
var bookingResults=await Task.WhenAll(bookingRace);
var concurrentOrder=bookingResults.Single(x=>x is {Replayed:false})!;
Check(bookingResults.All(x=>x is null||x.Id==concurrentOrder.Id),"V2 concurrent duplicate booking commits once");
Check((await pos.BookWalkInAsync(actor,concurrentBookingKey,gccIds["KW"],simpleTailoringCart,ct,confirmedQuote:concurrentQuote.Quote)).Replayed,
    "V2 concurrent booking stable retry");
var raceAmount=decimal.Round(concurrentOrder.GrandTotal/2,3)+0.001m;
var paymentGate=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
async Task<FreshPaymentResult?> ConcurrentPayment(string reference)
{
    await paymentGate.Task;
    try{return await pos.CollectAsync(actor,Guid.NewGuid(),concurrentOrder.Id,raceAmount,2,null,reference,ct);}
    catch(ArgumentException){return null;}
    catch(FreshBookingConflictException){return null;}
}
var paymentRace=new[]{ConcurrentPayment("CI-RACE-KNET-1"),ConcurrentPayment("CI-RACE-KNET-2")};
paymentGate.SetResult(true);
var paymentResults=await Task.WhenAll(paymentRace);
Check(paymentResults.Count(x=>x is not null)==1,"V2 simultaneous payments cannot exceed outstanding");
var raceReceipt=(await pos.ReceiptAsync(actor,concurrentOrder.Id,ct))!;
Check(raceReceipt.Payments.Count==1&&raceReceipt.Received==raceAmount&&raceReceipt.Outstanding==concurrentOrder.GrandTotal-raceAmount,
    "V2 concurrent payment ledger reconciles");
await using(var db=new SqlConnection(bootstrap))
{
    await db.OpenAsync(ct);
    await using var cmd=new SqlCommand("""
        SELECT COUNT_BIG(*) FROM dbo.Orders o JOIN dbo.TransactionRequests r ON r.RequestId=o.CreationRequestId
        WHERE r.RequestKey=@key;
        """,db);
    cmd.Parameters.Add("@key",System.Data.SqlDbType.UniqueIdentifier).Value=concurrentBookingKey;
    Check((long)(await cmd.ExecuteScalarAsync(ct))! ==1,"V2 duplicate booking leaves one persisted order");
}
// Exercise actual database permission denials, not only application role checks.
await using(var restricted=new SqlConnection(cs))
{
    await restricted.OpenAsync(ct);
    foreach(var sql in new[]{
        "UPDATE dbo.FinancialTransactions SET Amount=Amount WHERE 1=0",
        "DELETE dbo.ActivityLogs WHERE 1=0",
        "DELETE dbo.TransactionRequests WHERE 1=0",
        "DELETE dbo.Orders WHERE 1=0",
        "DELETE dbo.OrderItems WHERE 1=0",
        "SELECT ProtectedNationalId FROM dbo.Customers WHERE 1=0"})
    {
        await using var denied=new SqlCommand(sql,restricted);
        bool rejected=false;
        try{await denied.ExecuteNonQueryAsync(ct);}
        catch(SqlException ex) when(ex.Number is 229 or 230){rejected=true;}
        Check(rejected,"V2 restricted SQL rejects "+sql.Split(" WHERE")[0]);
    }
}
Console.WriteLine("V2 CONCURRENCY AND SQL SECURITY ACCEPTANCE PASS");

// Import-style legacy choices are legal JSON but not valid V2 selection objects.
int invalidChoiceProduct;
await using(var db=new SqlConnection(bootstrap))
{
    await db.OpenAsync(ct);
    await using var cmd=new SqlCommand("""
        INSERT dbo.Products(CategoryId,ProductCode,Name,NameAr,ProductType,RegularPrice,ProductionMinutes,IsActive)
        VALUES(@category,'CI-BAD-CHOICES',N'Invalid imported choices',N'خيارات غير صالحة',2,10,30,1);
        DECLARE @product int=CONVERT(int,SCOPE_IDENTITY());
        INSERT dbo.ProductMeasurements(ProductId,MeasurementId,InputType,ChoicesJson,IsRequired)
        VALUES(@product,@measurement,3,N'["Classic","Modern"]',1);
        SELECT @product;
        """,db);
    cmd.Parameters.Add("@category",System.Data.SqlDbType.Int).Value=cid;
    cmd.Parameters.Add("@measurement",System.Data.SqlDbType.Int).Value=cat.Measurements.Single(x=>x.InputType==3).MeasurementId!.Value;
    invalidChoiceProduct=(int)(await cmd.ExecuteScalarAsync(ct))!;
}
await Reject<ArgumentException>(()=>pos.PosItemAsync(actor,invalidChoiceProduct,null,ct),"Invalid imported choices rejected without unhandled exception");

// Isolated category and tailor: verify capacity extension, leave and conflicting edits.
var capacityCategory=await category.SaveAsync(actor,new(null,null,"CI Capacity","فئة الطاقة",0,true,[]),ct);
var capacityProduct=await product.SaveAsync(actor,draft with {CategoryId=capacityCategory,Code="CI-CAPACITY",Name="Capacity tailoring",NameAr="تفصيل اختبار",Type=2,ProductionMinutes=360,RequireSize=false,RequireColour=false,Sizes=[],Colours=[],Measurements=[],Chart=[]},[],ct);
var capacityItem=(await product.GetAsync(actor,capacityProduct,ct))!;
var capacityCart=System.Text.Json.JsonSerializer.Serialize(new[]{new FreshBookingLine(capacityProduct,1,null,null,capacityItem.Price,[])},new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
await Reject<ArgumentException>(()=>pos.BookWalkInAsync(actor,Guid.NewGuid(),gccIds["KW"],capacityCart,ct,preview:true),"Unskilled tailors cannot receive new category");
var slowTailorId=await users.SaveUserAsync(actor,null,null,"CI-CAP-T","ci-capacity-tailor","Capacity tailor","خياط الطاقة",null,password,FreshRole.Tailor,true,FreshAuthorization.TailorCeiling,FreshPermission.None,ct);
var capacityToday=DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3));
var leaveDate=capacityToday.AddDays(1);
var leaveText=leaveDate.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
var slowSetup=(await pos.TailorMasterAsync(actor,0,slowTailorId,null,null,null,null,null,null,null,ct))!.Selected!;
await pos.TailorMasterAsync(actor,1,slowTailorId,slowSetup.Version,30,0,leaveText,null,null,null,ct);
await Reject<FreshProductConflictException>(()=>pos.TailorMasterAsync(actor,1,slowTailorId,slowSetup.Version,40,0,leaveText,null,null,null,ct),"Stale tailor calendar edit rejected");
slowSetup=(await pos.TailorMasterAsync(actor,0,slowTailorId,null,null,null,null,null,null,null,ct))!.Selected!;
await pos.TailorMasterAsync(actor,2,slowTailorId,slowSetup.Version,null,null,null,capacityCategory,null,true,ct);
var capacityKey=Guid.NewGuid();
var capacityQuote=await pos.BookWalkInAsync(actor,capacityKey,gccIds["KW"],capacityCart,ct,preview:true);
Check(capacityQuote.DeliveryDate==capacityToday.AddDays(13)&&capacityQuote.LineDates!.Single().TailorId==slowTailorId,"Tailor capacity extends Kuwait promise and excludes leave");
var freeDay=capacityToday.AddDays(2);
var beforeCapacity=(await pos.TailorMasterAsync(actor,0,null,null,null,null,null,null,null,null,ct,freeDay))!.Capacity.Categories.Single(x=>x.Id==capacityCategory);
Check(beforeCapacity.Capacity==30&&beforeCapacity.Booked==0&&beforeCapacity.Available==30,"Preview does not reserve tailor time");
var capBooking=await pos.BookWalkInAsync(actor,capacityKey,gccIds["KW"],capacityCart,ct,confirmedQuote:capacityQuote.Quote);
var afterCapacity=(await pos.TailorMasterAsync(actor,0,null,null,null,null,null,null,null,null,ct,freeDay))!.Capacity.Categories.Single(x=>x.Id==capacityCategory);
Check(afterCapacity.Capacity==30&&afterCapacity.Booked==30&&afterCapacity.Available==0&&afterCapacity.CategoryBooked==30,"Confirmed booking updates category capacity");
var dailyPool=(await pos.TailorMasterAsync(actor,0,null,null,null,null,null,null,null,null,ct,freeDay))!.Capacity;
var individual=dailyPool.Tailors.Single(x=>x.Id==slowTailorId);
Check(individual.Capacity==30&&individual.Booked==30&&individual.Available==0&&individual.Status=="full","Individual tailor capacity reflects confirmed booking");
Check(dailyPool.Tailors.Sum(x=>x.Capacity)==dailyPool.Capacity&&dailyPool.Tailors.Sum(x=>x.Booked)==dailyPool.Booked&&dailyPool.Tailors.Sum(x=>x.Available)==dailyPool.Available,"Individual capacity reconciles with daily totals");
var leavePool=(await pos.TailorMasterAsync(actor,0,null,null,null,null,null,null,null,null,ct,leaveDate))!.Capacity;
var onLeave=leavePool.Tailors.Single(x=>x.Id==slowTailorId);
Check(onLeave.Capacity==0&&onLeave.Available==0&&onLeave.Status=="leave","Individual leave day correctly has no available capacity");
var leaveCapacity=(await pos.TailorMasterAsync(actor,0,null,null,null,null,null,null,null,null,ct,leaveDate))!.Capacity.Categories.Single(x=>x.Id==capacityCategory);
Check(leaveCapacity.Capacity==0&&leaveCapacity.Booked==0&&leaveCapacity.Skilled==0,"Leave day has zero category capacity and excludes nonworking skilled tailor");
slowSetup=(await pos.TailorMasterAsync(actor,0,slowTailorId,null,null,null,null,null,null,null,ct))!.Selected!;
await Reject<FreshProductConflictException>(()=>pos.TailorMasterAsync(actor,1,slowTailorId,slowSetup.Version,29,0,leaveText,null,null,null,ct),"Cannot reduce minutes below confirmed work");
await Reject<FreshProductConflictException>(()=>pos.TailorMasterAsync(actor,1,slowTailorId,slowSetup.Version,30,0,leaveText+"\n"+freeDay.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture),null,null,null,ct),"Cannot add leave over reserved work");
await Reject<FreshProductConflictException>(()=>pos.TailorMasterAsync(actor,2,slowTailorId,slowSetup.Version,null,null,null,capacityCategory,null,false,ct),"Cannot disable skill with reserved work");
var fastSetup=(await pos.TailorMasterAsync(actor,0,tailorId,null,null,null,null,null,null,null,ct))!.Selected!;
await pos.TailorMasterAsync(actor,2,tailorId,fastSetup.Version,null,null,null,capacityCategory,60,true,ct);
var fastQuote=await pos.BookWalkInAsync(actor,Guid.NewGuid(),gccIds["KW"],capacityCart,ct,preview:true);
Check(fastQuote.LineDates!.Single().TailorId==tailorId&&fastQuote.DeliveryDate==capacityToday.AddDays(10),"Earliest eligible tailor selected within standard promise");
await Reject<FreshProductConflictException>(()=>pos.TailorMasterAsync(actor,3,slowTailorId,slowSetup.Version,60,0,leaveText,null,null,null,ct,
    skills:[new(){CategoryId=capacityCategory,Active=false}]),"Combined tailor save rolls back conflicting skill change");
var unchangedTailor=(await pos.TailorMasterAsync(actor,0,slowTailorId,null,null,null,null,null,null,null,ct))!;
Check(unchangedTailor.Selected!.Daily==30&&unchangedTailor.Selected.Version==slowSetup.Version&&unchangedTailor.Categories.Single(x=>x.Id==capacityCategory).Active,"Combined tailor save preserves calendar and skill on failure");
Console.WriteLine("V2 TAILOR CAPACITY ACCEPTANCE PASS");

// POS confirmation must commit order and payment together, or roll both back.
var atomicKey=Guid.NewGuid();
var atomicQuote=await pos.BookWalkInAsync(actor,atomicKey,gccIds["KW"],simpleTailoringCart,ct,preview:true);
var atomicPayment=new FreshCheckoutPayment(Guid.NewGuid(),atomicQuote.GrandTotal,1,atomicQuote.GrandTotal,null);
await Reject<ArgumentException>(()=>pos.BookWalkInAsync(actor,atomicKey,gccIds["KW"],simpleTailoringCart,ct,confirmedQuote:atomicQuote.Quote,payment:atomicPayment),"Checkout cash payment without register rejected");
await using(var db=new SqlConnection(bootstrap))
{
    await db.OpenAsync(ct);
    await using var cmd=new SqlCommand("SELECT COUNT_BIG(*) FROM dbo.TransactionRequests WHERE RequestKey IN(@booking,@payment);",db);
    cmd.Parameters.Add("@booking",System.Data.SqlDbType.UniqueIdentifier).Value=atomicKey;
    cmd.Parameters.Add("@payment",System.Data.SqlDbType.UniqueIdentifier).Value=atomicPayment.Key;
    Check((long)(await cmd.ExecuteScalarAsync(ct))! ==0,"Rejected payment rolls back booking and payment requests");
}
atomicPayment=atomicPayment with{Method=2,Tendered=null,Reference="CI-ATOMIC-KNET"};
var atomicOrder=await pos.BookWalkInAsync(actor,atomicKey,gccIds["KW"],simpleTailoringCart,ct,confirmedQuote:atomicQuote.Quote,payment:atomicPayment);
Check(atomicOrder.Payment?.Outstanding==0m&&!atomicOrder.Replayed,"Checkout saves order and payment in one confirmation");
var atomicReplay=await pos.BookWalkInAsync(actor,atomicKey,gccIds["KW"],simpleTailoringCart,ct,confirmedQuote:atomicQuote.Quote,payment:atomicPayment);
Check(atomicReplay.Replayed&&atomicReplay.Id==atomicOrder.Id&&atomicReplay.Payment?.Replayed==true,"Checkout retry returns same invoice and payment");
await Reject<FreshBookingConflictException>(()=>pos.BookWalkInAsync(actor,atomicKey,gccIds["KW"],simpleTailoringCart,ct,confirmedQuote:atomicQuote.Quote,payment:atomicPayment with{Key=Guid.NewGuid(),Reference="CI-OTHER-KNET"}),"Checkout retry cannot change payment identity");
Check((await pos.ReceiptAsync(actor,atomicOrder.Id,ct))!.Payments.Count==1,"Checkout has exactly one recorded payment");
Console.WriteLine("V2 ATOMIC CHECKOUT ACCEPTANCE PASS");

// Privileged order-list urgent action shares the existing scheduling transaction.
var urgentRegister=(await pos.OrderRegisterAsync(actor,atomicOrder.InvoiceNumber,null,null,null,null,ct)).Rows.Single();
Check(urgentRegister.CanUrgent&&urgentRegister.Version is not null&&!urgentRegister.Urgent,"Open tailoring order exposes urgent approval version");
var urgentOld=DateOnly.FromDateTime(urgentRegister.Due);
await Reject<UnauthorizedAccessException>(()=>jobs.ApproveUrgentOrderAsync(cashier,urgentRegister.Id,urgentRegister.Version!,urgentOld,urgentOld.AddDays(-1),"CI denied override",ct),"Cashier cannot approve urgent schedule");
await Reject<ArgumentException>(()=>jobs.ApproveUrgentOrderAsync(actor,urgentRegister.Id,urgentRegister.Version!,urgentOld,urgentOld,"CI invalid date",ct),"Urgent order must have earlier date");
DateOnly? urgentApproved=null;var urgentToday=DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3));
for(var d=urgentOld.AddDays(-1);d>urgentToday&&d>=urgentOld.AddDays(-7);d=d.AddDays(-1))
{
    try{await jobs.ApproveUrgentOrderAsync(actor,urgentRegister.Id,urgentRegister.Version!,urgentOld,d,"CI urgent approval",ct);urgentApproved=d;break;}
    catch(ArgumentException){/* closed or holiday; try the previous working day */}
}
Check(urgentApproved.HasValue,"Authorized earlier working day saved");
var urgentSaved=(await pos.OrderRegisterAsync(actor,atomicOrder.InvoiceNumber,null,null,null,null,ct)).Rows.Single();
Check(urgentSaved.Urgent&&DateOnly.FromDateTime(urgentSaved.Due)==urgentApproved&&urgentSaved.Version!=urgentRegister.Version,"Register reflects urgent date and refreshed version");
await Reject<FreshProductConflictException>(()=>jobs.ApproveUrgentOrderAsync(actor,urgentRegister.Id,urgentRegister.Version!,urgentOld,urgentApproved!.Value,"CI stale override",ct),"Stale urgent approval rejected");
var urgentJob=(await jobs.ReadAsync(actor,null,null,ct)).Rows.Single(x=>x.Invoice==atomicOrder.InvoiceNumber);
Check(urgentJob.Urgent&&DateOnly.FromDateTime(urgentJob.Due)==urgentApproved,"Existing job card reads urgent order date");
await jobs.ChangeDeliveryAsync(actor,urgentJob.Id,urgentJob.Version,urgentApproved!.Value,urgentOld,"CI restore original promise",ct);
Check(!(await pos.OrderRegisterAsync(actor,atomicOrder.InvoiceNumber,null,null,null,null,ct)).Rows.Single().Urgent,"Later normal revision clears current urgent flag");
Console.WriteLine("V2 ORDER LIST URGENT ACCEPTANCE PASS");

 // New external payment methods reuse the same transaction and validation, without gateway claims.
var wamdKey=Guid.NewGuid();
var wamdQuote=await pos.BookWalkInAsync(actor,wamdKey,gccIds["KW"],simpleTailoringCart,ct,preview:true);
var wamdAmount=decimal.Round(wamdQuote.GrandTotal/3,3);
var wamdPay=new FreshCheckoutPayment(Guid.NewGuid(),wamdAmount,4,null,"CI-WAMD-001");
var wamdOrder=await pos.BookWalkInAsync(actor,wamdKey,gccIds["KW"],simpleTailoringCart,ct,confirmedQuote:wamdQuote.Quote,payment:wamdPay);
Check(wamdOrder.Payment!.Outstanding==wamdQuote.GrandTotal-wamdAmount,"WAMD checkout records advance atomically");
Check((await pos.BookWalkInAsync(actor,wamdKey,gccIds["KW"],simpleTailoringCart,ct,confirmedQuote:wamdQuote.Quote,payment:wamdPay)).Payment!.Replayed,"WAMD checkout retry is idempotent");
var remaining=wamdOrder.Payment.Outstanding;
var bankAmount=decimal.Round(remaining/2,3);
await Reject<ArgumentException>(()=>pos.CollectAsync(actor,Guid.NewGuid(),wamdOrder.Id,bankAmount,5,null,null,ct),"Bank transfer requires confirmed reference");
await Reject<ArgumentException>(()=>pos.CollectAsync(actor,Guid.NewGuid(),wamdOrder.Id,bankAmount,4,bankAmount,"CI-WAMD-CASH",ct),"WAMD rejects cash tender");
await Reject<ArgumentException>(()=>pos.CollectAsync(actor,Guid.NewGuid(),wamdOrder.Id,bankAmount,7,null,"CI-UNSUPPORTED",ct),"Unsupported payment method rejected");
var bank=await pos.CollectAsync(actor,Guid.NewGuid(),wamdOrder.Id,bankAmount,5,null,"CI-BANK-001",ct);
var other=await pos.CollectAsync(actor,Guid.NewGuid(),wamdOrder.Id,bank.Outstanding,6,null,"CI-OTHER-001",ct);
var methodReceipt=(await pos.ReceiptAsync(actor,wamdOrder.Id,ct))!;
Check(other.Outstanding==0&&methodReceipt.Payments.Select(x=>x.Method).SequenceEqual(new byte[]{4,5,6})&&methodReceipt.Status==1,"New methods reconcile same invoice without changing delivery state");
Check(FreshReceipt.Method(4)=="WAMD"&&FreshReceipt.Method(5).StartsWith("Bank transfer")&&FreshReceipt.Method(6).StartsWith("Other"),"Receipt displays actual recorded payment methods");
Console.WriteLine("V2 ADDITIONAL PAYMENT METHODS ACCEPTANCE PASS");

 // A second payment must be committed in the booking transaction, not via a separate HTTP request.
var splitKey=Guid.NewGuid();
var splitQuote=await pos.BookWalkInAsync(actor,splitKey,gccIds["KW"],simpleTailoringCart,ct,preview:true);
var firstAmount=decimal.Round(splitQuote.GrandTotal/2,3);
var firstSplit=new FreshCheckoutPayment(Guid.NewGuid(),firstAmount,2,null,"CI-SPLIT-FIRST");
var secondSplit=new FreshCheckoutPayment(Guid.NewGuid(),splitQuote.GrandTotal-firstAmount,4,null,"CI-SPLIT-SECOND");
await Reject<ArgumentException>(()=>pos.BookWalkInAsync(actor,splitKey,gccIds["KW"],simpleTailoringCart,ct,confirmedQuote:splitQuote.Quote,payment:firstSplit,secondPayment:secondSplit with{Amount=secondSplit.Amount+0.001m}),"Split overpayment rejected");
await using(var db=new SqlConnection(bootstrap))
{
    await db.OpenAsync(ct);
    await using var cmd=new SqlCommand("SELECT COUNT_BIG(*) FROM dbo.TransactionRequests WHERE RequestKey IN(@booking,@first,@second);",db);
    cmd.Parameters.Add("@booking",System.Data.SqlDbType.UniqueIdentifier).Value=splitKey;
    cmd.Parameters.Add("@first",System.Data.SqlDbType.UniqueIdentifier).Value=firstSplit.Key;
    cmd.Parameters.Add("@second",System.Data.SqlDbType.UniqueIdentifier).Value=secondSplit.Key;
    Check((long)(await cmd.ExecuteScalarAsync(ct))! ==0,"Second payment failure rolls back booking and first payment");
}
var splitOrder=await pos.BookWalkInAsync(actor,splitKey,gccIds["KW"],simpleTailoringCart,ct,confirmedQuote:splitQuote.Quote,payment:firstSplit,secondPayment:secondSplit);
Check(splitOrder.Payment!.Outstanding==0m,"Split checkout completes both payments");
var splitRetry=await pos.BookWalkInAsync(actor,splitKey,gccIds["KW"],simpleTailoringCart,ct,confirmedQuote:splitQuote.Quote,payment:firstSplit,secondPayment:secondSplit);
Check(splitRetry.Replayed&&splitRetry.Id==splitOrder.Id&&splitRetry.Payment!.Replayed,"Split checkout retry is idempotent");
await Reject<FreshBookingConflictException>(()=>pos.BookWalkInAsync(actor,splitKey,gccIds["KW"],simpleTailoringCart,ct,confirmedQuote:splitQuote.Quote,payment:firstSplit,secondPayment:secondSplit with{Reference="CI-CHANGED-SECOND"}),"Split retry cannot change second reference");
Check((await pos.ReceiptAsync(actor,splitOrder.Id,ct))!.Payments.Select(x=>x.Method).SequenceEqual(new byte[]{2,4}),"Split invoice records both methods exactly once");
Console.WriteLine("V2 SPLIT CHECKOUT ACCEPTANCE PASS");

 // Shop-level configuration is enforced by the existing payment procedure, including stale clients.
var brandSetup=(await pos.ShopSetupAsync(actor,0,null,null,ct))!;
var customBrand=brandSetup.Brand with {Website="https://example.com/atelier",WhatsApp="+96550001234"};
await pos.ShopSetupAsync(actor,5,brandSetup.Version,null,ct,brand:customBrand);
var savedBrand=(await pos.ShopSetupAsync(actor,0,null,null,ct))!;
Check(savedBrand.Brand==customBrand,"SET-02A business contacts persisted");
await Reject<ArgumentException>(()=>pos.ShopSetupAsync(actor,5,savedBrand.Version,null,ct,brand:customBrand with {Website="javascript:alert(1)"}),"SET-02A invalid website denied");
await Reject<ArgumentException>(()=>pos.ShopSetupAsync(actor,5,savedBrand.Version,null,ct,brand:customBrand with {WhatsApp="1234"}),"SET-02A invalid WhatsApp denied");
await Reject<UnauthorizedAccessException>(()=>pos.ShopSetupAsync(cashier,5,savedBrand.Version,null,ct,brand:customBrand),"SET-02A unauthorized contact change denied");
await Reject<FreshProductConflictException>(()=>pos.ShopSetupAsync(actor,5,brandSetup.Version,null,ct,brand:customBrand),"SET-02A stale contact change denied");
await pos.ShopSetupAsync(actor,5,savedBrand.Version,null,ct,brand:brandSetup.Brand);
var paymentSettings=(await pos.ShopSetupAsync(actor,0,null,null,ct))!;
Check(paymentSettings.PaymentMethods.SequenceEqual(new[]{1,2,3,4,5,6}),"Existing databases default all payment methods on");
await pos.ShopSetupAsync(actor,6,paymentSettings.Version,null,ct,paymentMethods:[1,2]);
Check((await pos.EnabledPaymentMethodsAsync(cashier,ct)).SequenceEqual(new[]{1,2}),"Cashier reads only enabled methods");
await Reject<UnauthorizedAccessException>(()=>pos.ShopSetupAsync(cashier,6,paymentSettings.Version,null,ct,paymentMethods:[4]),"Cashier cannot configure payment methods");
await Reject<FreshProductConflictException>(()=>pos.ShopSetupAsync(actor,6,paymentSettings.Version,null,ct,paymentMethods:[4]),"Stale payment settings rejected");
Check((await pos.BookWalkInAsync(actor,splitKey,gccIds["KW"],simpleTailoringCart,ct,confirmedQuote:splitQuote.Quote,payment:firstSplit,secondPayment:secondSplit)).Payment!.Replayed,"Disabling a method preserves successful checkout replay");
await Reject<ArgumentException>(()=>pos.CollectAsync(actor,Guid.NewGuid(),concurrentOrder.Id,0.001m,4,null,"CI-DISABLED-WAMD",ct),"Disabled method rejected in balance collection");
var disabledKey=Guid.NewGuid();
var disabledQuote=await pos.BookWalkInAsync(actor,disabledKey,gccIds["KW"],simpleTailoringCart,ct,preview:true);
var enabledPart=firstSplit with{Key=Guid.NewGuid(),Reference="CI-DISABLED-FIRST"};
var disabledPart=secondSplit with{Key=Guid.NewGuid(),Reference="CI-DISABLED-SECOND"};
await Reject<ArgumentException>(()=>pos.BookWalkInAsync(actor,disabledKey,gccIds["KW"],simpleTailoringCart,ct,confirmedQuote:disabledQuote.Quote,payment:enabledPart,secondPayment:disabledPart),"Disabled second payment rolls back checkout");
await using(var db=new SqlConnection(bootstrap))
{
    await db.OpenAsync(ct);
    await using var cmd=new SqlCommand("SELECT COUNT_BIG(*) FROM dbo.TransactionRequests WHERE RequestKey IN(@booking,@first,@second);",db);
    cmd.Parameters.Add("@booking",System.Data.SqlDbType.UniqueIdentifier).Value=disabledKey;
    cmd.Parameters.Add("@first",System.Data.SqlDbType.UniqueIdentifier).Value=enabledPart.Key;
    cmd.Parameters.Add("@second",System.Data.SqlDbType.UniqueIdentifier).Value=disabledPart.Key;
    Check((long)(await cmd.ExecuteScalarAsync(ct))! ==0,"Disabled split leaves no financial or booking requests");
}
paymentSettings=(await pos.ShopSetupAsync(actor,0,null,null,ct))!;
await pos.ShopSetupAsync(actor,6,paymentSettings.Version,null,ct,paymentMethods:[]);
Check((await pos.EnabledPaymentMethodsAsync(cashier,ct)).Length==0,"All methods can be disabled");
var unpaidKey=Guid.NewGuid();
var unpaidQuote=await pos.BookWalkInAsync(actor,unpaidKey,gccIds["KW"],simpleTailoringCart,ct,preview:true);
var unpaidWithMethodsOff=await pos.BookWalkInAsync(actor,unpaidKey,gccIds["KW"],simpleTailoringCart,ct,confirmedQuote:unpaidQuote.Quote);
Check(unpaidWithMethodsOff.Payment is null,"Unpaid booking available with all methods off");
Check((await pos.ReceiptAsync(actor,splitOrder.Id,ct))!.Payments.Select(x=>x.Method).SequenceEqual(new byte[]{2,4}),"Historical invoice payment methods preserved");
paymentSettings=(await pos.ShopSetupAsync(actor,0,null,null,ct))!;
await pos.ShopSetupAsync(actor,6,paymentSettings.Version,null,ct,paymentMethods:[1,2,3,4,5,6]);
var assignmentSetup=(await pos.ShopSetupAsync(actor,0,null,null,ct))!;
Check(assignmentSetup.AutomaticTailorAssignment&&await pos.AutomaticTailorAssignmentAsync(cashier,ct),"Automatic tailor assignment defaults on");
var autoOptions=await pos.BookWalkInAsync(actor,Guid.NewGuid(),gccIds["KW"],capacityCart,ct,preview:true,scheduleOnly:true,optionsLine:0);
Check(autoOptions.AutomaticTailorAssignment&&autoOptions.TailorCandidates is {Length:0},"Automatic mode returns empty candidate array without SQL NULL failure");
await pos.ShopSetupAsync(actor,8,assignmentSetup.Version,null,ct,automaticTailorAssignment:false);
Check(!await pos.AutomaticTailorAssignmentAsync(actor,ct),"Manual assignment setting saved");
await Reject<UnauthorizedAccessException>(()=>pos.ShopSetupAsync(cashier,8,assignmentSetup.Version,null,ct,automaticTailorAssignment:true),"Cashier cannot change assignment settings");
await Reject<UnauthorizedAccessException>(()=>pos.BookWalkInAsync(cashier,Guid.NewGuid(),gccIds["KW"],capacityCart,ct,preview:true,scheduleOnly:true,optionsLine:0),"Manual assignment requires existing Assign Tailor permission");
await Reject<ArgumentException>(()=>pos.BookWalkInAsync(actor,Guid.NewGuid(),gccIds["KW"],capacityCart,ct,preview:true),"Manual booking cannot omit tailor");
var manualKey=Guid.NewGuid();
var manualOptions=await pos.BookWalkInAsync(actor,manualKey,gccIds["KW"],capacityCart,ct,preview:true,scheduleOnly:true,optionsLine:0);
Check(!manualOptions.AutomaticTailorAssignment&&manualOptions.TailorCandidates is {Length:>=2}&&manualOptions.TailorCandidates.All(x=>x.AvailableMinutes>0&&x.RequiredMinutes>0),"Manual options list qualified tailors with actual first-day availability");
var chosen=manualOptions.TailorCandidates!.Single(x=>x.TailorId==slowTailorId);
var manualLine=new FreshBookingLine(capacityProduct,1,null,null,capacityItem.Price,[],chosen.TailorId);
var manualCart=System.Text.Json.JsonSerializer.Serialize(new[]{manualLine},new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
var invalidManual=System.Text.Json.JsonSerializer.Serialize(new[]{manualLine with{TailorId=actor.UserId}},new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
await Reject<ArgumentException>(()=>pos.BookWalkInAsync(actor,Guid.NewGuid(),gccIds["KW"],invalidManual,ct,preview:true),"Manual assignment rejects unqualified staff");
var manualQuote=await pos.BookWalkInAsync(actor,manualKey,gccIds["KW"],manualCart,ct,preview:true);
Check(manualQuote.LineDates!.Single().TailorId==chosen.TailorId&&manualQuote.DeliveryDate==chosen.DeliveryDate,"Manual quote honors selected tailor and capacity");
var manualOrder=await pos.BookWalkInAsync(actor,manualKey,gccIds["KW"],manualCart,ct,confirmedQuote:manualQuote.Quote);
assignmentSetup=(await pos.ShopSetupAsync(actor,0,null,null,ct))!;
await pos.ShopSetupAsync(actor,8,assignmentSetup.Version,null,ct,automaticTailorAssignment:true);
Check((await pos.BookWalkInAsync(actor,manualKey,gccIds["KW"],manualCart,ct,confirmedQuote:manualQuote.Quote)).Replayed,"Existing manual booking replay survives mode change");
await Reject<ArgumentException>(()=>pos.BookWalkInAsync(actor,Guid.NewGuid(),gccIds["KW"],manualCart,ct,preview:true),"Automatic mode rejects explicit tailor override");
Console.WriteLine("V2 MANUAL TAILOR ASSIGNMENT ACCEPTANCE PASS");
var secondTailor=await auth.AuthenticateAsync("ci-capacity-tailor",password,ct)??throw new Exception("Second tailor login failed");
var secondJobs=(await jobs.ReadAsync(secondTailor,null,null,ct)).Rows;
Check(secondJobs.Any(x=>x.Invoice==manualOrder.InvoiceNumber),"Second tailor can read own assigned jobs");
var firstJob=(await jobs.ReadAsync(currentTailor,null,null,ct)).Rows.Single(x=>x.Invoice==atomicOrder.InvoiceNumber);
Check(secondJobs.All(x=>x.Id!=firstJob.Id),"Second tailor cannot list another tailor's job");
Check((await jobs.ReadAsync(secondTailor,null,null,ct,search:firstJob.Invoice)).Rows.Count==0,"Cross-tailor search remains scoped");
await Reject<KeyNotFoundException>(()=>jobs.ReadAsync(secondTailor,firstJob.Id,null,ct),"Cross-tailor job detail and photo metadata denied");
await Reject<UnauthorizedAccessException>(()=>purchaseSvc.MaterialUsageAsync(secondTailor,firstJob.Id,null,ct),"Cross-tailor material history denied");
await Reject<UnauthorizedAccessException>(()=>purchaseSvc.SaveMaterialUsageAsync(secondTailor,Guid.NewGuid(),firstJob.Id,1,usageSource.Id,1m,0m,0m,null,ct,1),"Cross-tailor material take denied");
await Reject<KeyNotFoundException>(()=>jobs.UpdateAsync(secondTailor,firstJob.Id,firstJob.Version,2,ct),"Second tailor cannot update another tailor's job");
await Reject<KeyNotFoundException>(()=>jobs.CorrectMeasurementAsync(secondTailor,firstJob.Id,firstJob.Version,bookedMeasurement.Id,"103","CI foreign tailor",ct),"Second tailor cannot correct another tailor's job");
Console.WriteLine("V2 CROSS-TAILOR AUTHORIZATION PASS");
Console.WriteLine("V2 PAYMENT SETTINGS ACCEPTANCE PASS");

// Verify priority and cursor with existing bookings in the disposable CI database only.
var priorityRows=(await jobs.ReadAsync(currentTailor,null,null,ct)).Rows;
var priorityOld=priorityRows.Single(x=>x.Invoice==atomicOrder.InvoiceNumber);
var priorityToday=priorityRows.Single(x=>x.Invoice==wamdOrder.InvoiceNumber);
var priorityUrgent=priorityRows.Single(x=>x.Invoice==splitOrder.InvoiceNumber);
var kuwaitDate=DateTime.UtcNow.AddHours(3).Date;
await using(var db=new SqlConnection(bootstrap))
{
    await db.OpenAsync(ct);
    await using var fixture=new SqlCommand("""
        UPDATE dbo.OrderItems SET DeliveryDate=CASE WHEN OrderItemId=@old THEN @yesterday WHEN OrderItemId=@todayId THEN @today ELSE @future END
        WHERE OrderItemId IN(@old,@todayId,@urgent);
        INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,Remarks)
        SELECT @actor,148,7,OrderId,OrderId,N'Order.UrgentDeliveryApproved' FROM dbo.OrderItems WHERE OrderItemId=@urgent;
        SELECT CONVERT(bigint,SCOPE_IDENTITY());
        """,db);
    fixture.Parameters.AddWithValue("@old",priorityOld.Id);
    fixture.Parameters.AddWithValue("@todayId",priorityToday.Id);
    fixture.Parameters.AddWithValue("@urgent",priorityUrgent.Id);
    fixture.Parameters.AddWithValue("@actor",actor.UserId);
    fixture.Parameters.Add("@yesterday",System.Data.SqlDbType.Date).Value=kuwaitDate.AddDays(-1);
    fixture.Parameters.Add("@today",System.Data.SqlDbType.Date).Value=kuwaitDate;
    fixture.Parameters.Add("@future",System.Data.SqlDbType.Date).Value=kuwaitDate.AddDays(5);
    var logId=(long)(await fixture.ExecuteScalarAsync(ct))!;
    try
    {
        var ordered=(await jobs.ReadAsync(currentTailor,null,null,ct)).Rows.ToList();
        var oldIndex=ordered.FindIndex(x=>x.Id==priorityOld.Id);
        var todayIndex=ordered.FindIndex(x=>x.Id==priorityToday.Id);
        var urgentIndex=ordered.FindIndex(x=>x.Id==priorityUrgent.Id);
        Check(oldIndex>=0&&oldIndex<todayIndex&&todayIndex<urgentIndex&&ordered[urgentIndex].Urgent,"Tailor prioritizes overdue, today and urgent before normal work");
        Check(ordered.Skip(urgentIndex+1).All(x=>x.OrderStatus is not (>=1 and <=3)||x.Status is not (>=1 and <=3)||x.Due.Date>kuwaitDate),"No actionable overdue or due-today work below urgent");
        var summary=await pos.DashboardAsync(currentTailor,ct);
        var actionable=ordered.Where(x=>x.OrderStatus is >=1 and <=3 && x.Status is >=1 and <=3).ToList();
        Check(summary.AssignedJobs==actionable.Count&&summary.NewJobs==actionable.Count(x=>x.Status==1)&&summary.ReceivedJobs==actionable.Count(x=>x.Status==2)&&summary.TailoringJobs==actionable.Count(x=>x.Status==3),"Tailor dashboard stage counts reconcile with assigned work");
        Check(summary.UrgentJobs==actionable.Count(x=>x.Urgent)&&summary.OverdueJobs==actionable.Count(x=>x.Due.Date<kuwaitDate)&&summary.DueTodayJobs==actionable.Count(x=>x.Due.Date==kuwaitDate),"Tailor dashboard priority counts reconcile with assigned work");
        var overdueFiltered=(await jobs.ReadAsync(currentTailor,null,null,ct,scope:1,priority:1)).Rows;
        Check(overdueFiltered.Select(x=>x.Id).SequenceEqual(actionable.Where(x=>x.Due.Date<kuwaitDate).Select(x=>x.Id)),"Tailor overdue filter matches priority counts");
        var searched=(await jobs.ReadAsync(currentTailor,null,null,ct,search:priorityUrgent.Invoice,scope:1)).Rows;
        Check(searched.Any(x=>x.Id==priorityUrgent.Id)&&searched.All(x=>x.Invoice.Contains(priorityUrgent.Invoice,StringComparison.OrdinalIgnoreCase)),"Tailor invoice search runs before paging");
        var customerFiltered=(await jobs.ReadAsync(currentTailor,null,null,ct,search:priorityUrgent.Customer)).Rows;
        Check(customerFiltered.Any(x=>x.Id==priorityUrgent.Id),"Tailor can search assigned work by customer");
        var completed=(await jobs.ReadAsync(currentTailor,null,null,ct,scope:2)).Rows;
        Check(completed.All(x=>x.OrderStatus is not (>=1 and <=3)||x.Status==5),"Completed and closed jobs separated from active work");
        Check((await jobs.ReadAsync(currentTailor,null,null,ct,search:"CI-NO-MATCHING-JOB-999")).Rows.Count==0,"Nonmatching database search returns no jobs");
        var next=(await jobs.ReadAsync(currentTailor,null,priorityOld.Id,ct)).Rows;
        Check(next.Select(x=>x.Id).SequenceEqual(ordered.Skip(oldIndex+1).Select(x=>x.Id)),"Tailor priority cursor preserves later jobs without duplicates");
        var adminRows=(await jobs.ReadAsync(actor,null,null,ct)).Rows;
        Check(adminRows.Select(x=>x.Id).SequenceEqual(adminRows.Select(x=>x.Id).OrderByDescending(x=>x)),"Staff production register retains original newest-first order");
    }
    finally
    {
        await using var restore=new SqlCommand("""
            UPDATE dbo.OrderItems SET DeliveryDate=CASE WHEN OrderItemId=@old THEN @oldDue WHEN OrderItemId=@todayId THEN @todayDue ELSE @urgentDue END
            WHERE OrderItemId IN(@old,@todayId,@urgent);
            DELETE dbo.ActivityLogs WHERE LogId=@log;
            """,db);
        restore.Parameters.AddWithValue("@old",priorityOld.Id);
        restore.Parameters.AddWithValue("@todayId",priorityToday.Id);
        restore.Parameters.AddWithValue("@urgent",priorityUrgent.Id);
        restore.Parameters.AddWithValue("@log",logId);
        restore.Parameters.Add("@oldDue",System.Data.SqlDbType.Date).Value=priorityOld.Due;
        restore.Parameters.Add("@todayDue",System.Data.SqlDbType.Date).Value=priorityToday.Due;
        restore.Parameters.Add("@urgentDue",System.Data.SqlDbType.Date).Value=priorityUrgent.Due;
        await restore.ExecuteNonQueryAsync(ct);
    }
}
Console.WriteLine("V2 TAILOR JOB PRIORITY ACCEPTANCE PASS");

var cancelRow=(await pos.OrderRegisterAsync(actor,unpaidWithMethodsOff.InvoiceNumber,null,null,null,null,ct)).Rows.Single();
Check(cancelRow.CanCancel&&cancelRow.Version is not null,"New unpaid order is eligible for cancellation");
await Reject<UnauthorizedAccessException>(()=>pos.CancelUnpaidOrderAsync(cashier,cancelRow.Id,cancelRow.Version,"CI forbidden",ct),"Cashier cannot cancel order");
var paidCancelRow=(await pos.OrderRegisterAsync(actor,atomicOrder.InvoiceNumber,null,null,null,null,ct)).Rows.Single();
Check(!paidCancelRow.CanCancel,"Paid order not eligible for first cancellation batch");
await Reject<ArgumentException>(()=>pos.CancelUnpaidOrderAsync(actor,paidCancelRow.Id,paidCancelRow.Version,"CI paid order",ct),"Paid order requires settlement");
await pos.CancelUnpaidOrderAsync(actor,cancelRow.Id,cancelRow.Version,"CI cancellation",ct);
await pos.CancelUnpaidOrderAsync(actor,cancelRow.Id,cancelRow.Version,"CI cancellation",ct);
var cancelled=(await pos.OrderRegisterAsync(actor,cancelRow.Invoice,null,null,null,null,ct)).Rows.Single();
Check(cancelled.Status==7&&cancelled.Balance==0&&!cancelled.CanCancel,"Cancelled order retained with zero outstanding");
await using(var db=new SqlConnection(bootstrap))
{
    await db.OpenAsync(ct);
    await using var check=new SqlCommand("""
        SELECT COUNT(*) FROM dbo.ProductionReservations r JOIN dbo.OrderItems i ON i.OrderItemId=r.OrderItemId WHERE i.OrderId=@id AND r.Status IN(1,2);
        SELECT COUNT(*) FROM dbo.ActivityLogs WHERE OrderId=@id AND Remarks=N'Order.Cancelled';
        """,db);
    check.Parameters.AddWithValue("@id",cancelRow.Id);
    await using var reader=await check.ExecuteReaderAsync(ct);
    Check(await reader.ReadAsync(ct)&&reader.GetInt32(0)==0,"Cancellation released active reservations");
    await reader.NextResultAsync(ct);
    Check(await reader.ReadAsync(ct)&&reader.GetInt32(0)==1,"Retry does not duplicate cancellation history");
}
Console.WriteLine("V2 UNPAID ORDER CANCELLATION ACCEPTANCE PASS");

var refundBefore=(await pos.PaymentOrderAsync(actor,splitOrder.InvoiceNumber,ct))!;
var refundOriginal=refundBefore.Payments.First(x=>x.Kind==1&&x.Method==2);
var refundAmount=Math.Min(refundOriginal.Amount,0.001m);
var refundKey=Guid.NewGuid();
await Reject<UnauthorizedAccessException>(()=>pos.RefundAsync(cashier,Guid.NewGuid(),splitOrder.Id,refundOriginal.Id,refundAmount,"CI forbidden","CI-REFUND-FORBIDDEN",ct),"Cashier cannot approve refund");
await Reject<ArgumentException>(()=>pos.RefundAsync(actor,Guid.NewGuid(),splitOrder.Id,refundOriginal.Id,refundOriginal.Amount+0.001m,"CI excessive","CI-REFUND-EXCESS",ct),"Refund cannot exceed original payment");
await Reject<ArgumentException>(()=>pos.RefundAsync(actor,Guid.NewGuid(),splitOrder.Id,refundOriginal.Id,refundAmount,"CI no reference",null,ct),"External refund requires reference");
await pos.RefundAsync(actor,refundKey,splitOrder.Id,refundOriginal.Id,refundAmount,"CI confirmed refund","CI-REFUND-1",ct);
await pos.RefundAsync(actor,refundKey,splitOrder.Id,refundOriginal.Id,refundAmount,"CI confirmed refund","CI-REFUND-1",ct);
var refunded=(await pos.PaymentOrderAsync(actor,splitOrder.InvoiceNumber,ct))!;
Check(refunded.Received==refundBefore.Received-refundAmount&&refunded.Outstanding==refundBefore.Outstanding+refundAmount&&refunded.Payments.Count==refundBefore.Payments.Count+1,"Refund reduces net payment once and restores outstanding");
Check(refunded.Payments.Single(x=>x.Id==refundOriginal.Id).Refundable==refundOriginal.Amount-refundAmount,"Original payment preserved with remaining refundable amount");
Check((await pos.ReceiptAsync(actor,splitOrder.Id,ct))!.Received==refunded.Received,"Receipt reconciles refund");
Check((await pos.OrderRegisterAsync(actor,splitOrder.InvoiceNumber,null,null,null,null,ct)).Rows.Single().Received==refunded.Received,"Order register reconciles refund");
Console.WriteLine("V2 LINKED PAYMENT REFUND ACCEPTANCE PASS");

var reverseOriginal=refunded.Payments.Single(x=>x.Kind==1&&x.Method==4);
await Reject<ArgumentException>(()=>pos.RefundAsync(actor,Guid.NewGuid(),splitOrder.Id,refundOriginal.Id,refundOriginal.Amount,"CI refunded reversal",null,ct,reverse:true),"Partially refunded payment cannot be reversed");
await Reject<ArgumentException>(()=>pos.RefundAsync(actor,Guid.NewGuid(),splitOrder.Id,reverseOriginal.Id,reverseOriginal.Amount-0.001m,"CI partial reversal",null,ct,reverse:true),"Reversal must equal original payment");
await Reject<UnauthorizedAccessException>(()=>pos.RefundAsync(cashier,Guid.NewGuid(),splitOrder.Id,reverseOriginal.Id,reverseOriginal.Amount,"CI forbidden reversal",null,ct,reverse:true),"Cashier cannot reverse payment");
var reverseKey=Guid.NewGuid();
await pos.RefundAsync(actor,reverseKey,splitOrder.Id,reverseOriginal.Id,reverseOriginal.Amount,"CI wrong payment",null,ct,reverse:true);
await pos.RefundAsync(actor,reverseKey,splitOrder.Id,reverseOriginal.Id,reverseOriginal.Amount,"CI wrong payment",null,ct,reverse:true);
var reversed=(await pos.PaymentOrderAsync(actor,splitOrder.InvoiceNumber,ct))!;
Check(reversed.Received==refunded.Received-reverseOriginal.Amount&&reversed.Outstanding==refunded.Outstanding+reverseOriginal.Amount&&reversed.Payments.Count==refunded.Payments.Count+1,"Reversal reduces received exactly once and restores outstanding");
Check(reversed.Payments.Last().Kind==4&&reversed.Payments.Last().IsCollectionReversal&&reversed.Payments.Last().SignedAmount==-reverseOriginal.Amount,"Reversal is distinct from refund and has negative movement");
Check(reversed.Payments.Single(x=>x.Id==reverseOriginal.Id).Refundable==0,"Reversed payment cannot be refunded");
await Reject<ArgumentException>(()=>pos.RefundAsync(actor,Guid.NewGuid(),splitOrder.Id,reverseOriginal.Id,reverseOriginal.Amount,"CI duplicate reversal",null,ct,reverse:true),"Different request cannot reverse payment twice");
var reverseReceipt=(await pos.ReceiptAsync(actor,splitOrder.Id,ct))!;
Check(reverseReceipt.Received==reversed.Received&&reverseReceipt.Refunded==refundAmount,"Receipt net and actual refunds reconcile separately");
Check((await pos.OrderRegisterAsync(actor,splitOrder.InvoiceNumber,null,null,null,null,ct)).Rows.Single().Received==reversed.Received,"Order register reconciles reversal");
var corrected=await pos.CollectAsync(actor,Guid.NewGuid(),splitOrder.Id,reverseOriginal.Amount,4,null,"CI-SPLIT-SECOND",ct);
Check(corrected.Received==refunded.Received,"Corrected payment can reuse the reversed reference on the same order");
Console.WriteLine("V2 PAYMENT REVERSAL ACCEPTANCE PASS");

var cashOrder=(await pos.PaymentOrderAsync(actor,manualOrder.InvoiceNumber,ct))!;
Check(cashOrder.Outstanding>=0.001m&&cashOrder.Status is >=1 and <=3,"Cash correction test uses an active unpaid order");
var cashState=await pos.RegisterAsync(actor,0,null,null,null,ct);
var openedForCorrection=cashState is null||cashState.ClosedUtc is not null;
if(openedForCorrection)await pos.RegisterAsync(actor,1,Guid.NewGuid(),null,25m,ct);
var correctionRegister=(await pos.RegisterAsync(actor,0,null,null,null,ct))!;
var expectedBeforeCorrection=correctionRegister.Expected;
var cashSupplierPayment=await purchaseSvc.SaveSupplierPaymentAsync(actor,Guid.NewGuid(),postingId,1,2m,null,null,null,ct);
Check((await pos.RegisterAsync(actor,0,null,null,null,ct))!.Expected==expectedBeforeCorrection-2m,"Supplier cash payment reduces open register exactly once");
Check((await purchaseSvc.SupplierPaymentsAsync(actor,postingId,null,null,ct)).Invoices.Single().OutstandingKwd==8.5m,"Cash payment reduces supplier outstanding");
await purchaseSvc.SaveSupplierPaymentAsync(actor,Guid.NewGuid(),postingId,0,0,null,cashSupplierPayment,"CI cash entry correction",ct);
Check((await pos.RegisterAsync(actor,0,null,null,null,ct))!.Expected==expectedBeforeCorrection,"Supplier cash reversal restores register");
Check((await purchaseSvc.SupplierPaymentsAsync(actor,postingId,null,null,ct)).Invoices.Single().OutstandingKwd==10.5m,"Supplier cash reversal restores payable");
var testCash=await pos.CollectAsync(actor,Guid.NewGuid(),manualOrder.Id,0.001m,1,0.001m,null,ct);
Check((await pos.RegisterAsync(actor,0,null,null,null,ct))!.Expected==expectedBeforeCorrection+0.001m,"Cash collection increases register");
await pos.RefundAsync(actor,Guid.NewGuid(),manualOrder.Id,testCash.TransactionId,0.001m,"CI physical cash refund",null,ct);
Check((await pos.RegisterAsync(actor,0,null,null,null,ct))!.Expected==expectedBeforeCorrection,"Cash refund reduces the register once");
var wrongCash=await pos.CollectAsync(actor,Guid.NewGuid(),manualOrder.Id,0.001m,1,0.001m,null,ct);
await pos.RefundAsync(actor,Guid.NewGuid(),manualOrder.Id,wrongCash.TransactionId,0.001m,"CI erroneous cash posting",null,ct,reverse:true);
Check((await pos.RegisterAsync(actor,0,null,null,null,ct))!.Expected==expectedBeforeCorrection,"Cash reversal corrects original register");
Check((await pos.PaymentOrderAsync(actor,manualOrder.InvoiceNumber,ct))!.Received==cashOrder.Received,"Cash refund and reversal preserve correct order net");
if(openedForCorrection)
{
    var closedCash=await pos.CollectAsync(actor,Guid.NewGuid(),manualOrder.Id,0.001m,1,0.001m,null,ct);
    await pos.RegisterAsync(actor,2,Guid.NewGuid(),correctionRegister.Id,expectedBeforeCorrection+0.001m,ct);
    await Reject<InvalidOperationException>(()=>pos.RefundAsync(actor,Guid.NewGuid(),manualOrder.Id,closedCash.TransactionId,0.001m,"CI closed register reversal",null,ct,reverse:true),"Closed register payment cannot be silently reversed");
    Check((await pos.RegisterAsync(actor,0,null,null,null,ct))!.Expected==expectedBeforeCorrection+0.001m,"Closed register historical balance preserved");
}
Console.WriteLine("V2 CASH REFUND AND REVERSAL ACCEPTANCE PASS");

var reassignmentJob=(await jobs.ReadAsync(secondTailor,null,null,ct,search:manualOrder.InvoiceNumber)).Rows.Single();
var reassignmentDetail=await jobs.ReadAsync(actor,reassignmentJob.Id,null,ct);
Check(reassignmentDetail.ReassignmentTailors!.Any(x=>x.Id==tailorId),"Alternate skilled tailor is available for assignment");
Check((await jobs.ReadAsync(secondTailor,reassignmentJob.Id,null,ct)).ReassignmentTailors!.Count==0,"Tailor cannot see administrative reassignment options");
await Reject<UnauthorizedAccessException>(()=>jobs.ReassignAsync(cashier,reassignmentJob.Id,reassignmentJob.Version,tailorId,"CI denied",ct),"Cashier cannot reassign tailoring job");
await Reject<ArgumentException>(()=>jobs.ReassignAsync(actor,reassignmentJob.Id,reassignmentJob.Version,actor.UserId,"CI invalid role",ct),"Non-tailor cannot receive reassignment");
var oldJobPayment=(await pos.PaymentOrderAsync(actor,manualOrder.InvoiceNumber,ct))!;
await jobs.ReassignAsync(actor,reassignmentJob.Id,reassignmentJob.Version,tailorId,"CI tailor absence",ct);
var reassigned=(await jobs.ReadAsync(currentTailor,reassignmentJob.Id,null,ct)).Rows.Single();
Check(reassigned.Due==reassignmentJob.Due&&reassigned.Status==1&&reassigned.Invoice==reassignmentJob.Invoice,"Reassignment preserves invoice and delivery promise");
await Reject<KeyNotFoundException>(()=>jobs.ReadAsync(secondTailor,reassignmentJob.Id,null,ct),"Old tailor loses access after reassignment");
await Reject<FreshProductConflictException>(()=>jobs.ReassignAsync(actor,reassignmentJob.Id,reassignmentJob.Version,slowTailorId,"CI stale",ct),"Stale reassignment rejected");
Check((await pos.PaymentOrderAsync(actor,manualOrder.InvoiceNumber,ct))!.Received==oldJobPayment.Received,"Reassignment does not change payments");
await using(var db=new SqlConnection(bootstrap))
{
    await db.OpenAsync(ct);
    await using var verify=new SqlCommand("""
        SELECT COUNT(*) FROM dbo.ProductionReservations WHERE OrderItemId=@item AND TailorId=@old AND Status IN(1,2);
        SELECT SUM(CONVERT(int,ReservedMinutes)) FROM dbo.ProductionReservations WHERE OrderItemId=@item AND TailorId=@new AND Status=1;
        SELECT COUNT(*) FROM dbo.ActivityLogs WHERE OrderItemId=@item AND Remarks=N'Production.TailorReassigned';
        """,db);
    verify.Parameters.AddWithValue("@item",reassignmentJob.Id);verify.Parameters.AddWithValue("@old",slowTailorId);verify.Parameters.AddWithValue("@new",tailorId);
    await using var reader=await verify.ExecuteReaderAsync(ct);
    Check(await reader.ReadAsync(ct)&&reader.GetInt32(0)==0,"Old tailor reservation released");
    await reader.NextResultAsync(ct);
    Check(await reader.ReadAsync(ct)&&reader.GetInt32(0)==60,"New tailor uses configured category minutes");
    await reader.NextResultAsync(ct);
    Check(await reader.ReadAsync(ct)&&reader.GetInt32(0)==1,"Reassignment history recorded once");
}
Console.WriteLine("V2 TAILOR REASSIGNMENT ACCEPTANCE PASS");

// Paid order cancellation reuses the original linked payment workflow; cancellation itself never posts money.
var settleKey=Guid.NewGuid();
var settleQuote=await pos.BookWalkInAsync(actor,settleKey,gccIds["KW"],simpleTailoringCart,ct,preview:true);
var settleOrder=await pos.BookWalkInAsync(actor,settleKey,gccIds["KW"],simpleTailoringCart,ct,confirmedQuote:settleQuote.Quote,payment:new FreshCheckoutPayment(Guid.NewGuid(),settleQuote.GrandTotal,2,null,"CI-CANCEL-SETTLE"));
var settlePayment=(await pos.PaymentOrderAsync(actor,settleOrder.InvoiceNumber,ct))!;
var settleOriginal=settlePayment.Payments.Single(x=>x.Kind==1);
var settleRow=(await pos.OrderRegisterAsync(actor,settleOrder.InvoiceNumber,null,null,null,null,ct)).Rows.Single();
Check(!settleRow.CanCancel,"Paid order must settle payment before cancellation");
await Reject<ArgumentException>(()=>pos.CancelUnpaidOrderAsync(actor,settleRow.Id,settleRow.Version,"CI still paid",ct),"Paid order cannot be cancelled without settlement");
var partialSettlement=settleOriginal.Amount/2m;
partialSettlement=decimal.Round(partialSettlement,3,MidpointRounding.ToZero);
Check(partialSettlement>0&&partialSettlement<settleOriginal.Amount,"Partial settlement fixture");
await pos.RefundAsync(actor,Guid.NewGuid(),settleOrder.Id,settleOriginal.Id,partialSettlement,"CI partial settlement","CI-CANCEL-PARTIAL",ct);
settleRow=(await pos.OrderRegisterAsync(actor,settleOrder.InvoiceNumber,null,null,null,null,ct)).Rows.Single();
Check(!settleRow.CanCancel,"Partially refunded order remains ineligible");
await Reject<ArgumentException>(()=>pos.CancelUnpaidOrderAsync(actor,settleRow.Id,settleRow.Version,"CI remaining payment",ct),"Remaining payment blocks cancellation");
await pos.RefundAsync(actor,Guid.NewGuid(),settleOrder.Id,settleOriginal.Id,settleOriginal.Amount-partialSettlement,"CI remaining settlement","CI-CANCEL-FINAL",ct);
settleRow=(await pos.OrderRegisterAsync(actor,settleOrder.InvoiceNumber,null,null,null,null,ct)).Rows.Single();
Check(settleRow.CanCancel&&settleRow.Received==0,"Fully settled order eligible for cancellation");
await pos.CancelUnpaidOrderAsync(actor,settleRow.Id,settleRow.Version,"CI settled cancellation",ct);
var settledCancelled=(await pos.PaymentOrderAsync(actor,settleOrder.InvoiceNumber,ct))!;
Check(settledCancelled.Status==7&&settledCancelled.Received==0&&settledCancelled.Outstanding==0&&settledCancelled.Payments.Count==3,"Cancelled paid order retains original and two refunds with no balance");
var settledReceipt=(await pos.ReceiptAsync(actor,settleOrder.Id,ct))!;
Check(settledReceipt.Refunded==settleOriginal.Amount&&settledReceipt.Outstanding==0&&settledReceipt.Status==7,"Cancelled receipt preserves full refund history");
await Reject<ArgumentException>(()=>pos.RefundAsync(actor,Guid.NewGuid(),settleOrder.Id,settleOriginal.Id,0.001m,"CI cancelled refund","CI-CANCEL-EXTRA",ct),"Cancelled order cannot refund again");
Console.WriteLine("V2 SETTLED ORDER CANCELLATION ACCEPTANCE PASS");

// Ready-made bookings use existing order items as quantity issues; cancelled orders release stock.
var readySetup=(await pos.ShopSetupAsync(actor,0,null,null,ct))!;
await pos.ShopSetupAsync(actor,8,readySetup.Version,null,ct,automaticTailorAssignment:false);
Check((await pos.PosSearchAsync(actor,"CI-READY",null,ct,mode:"products")).Single().Id==readyId,"Posted ready-made appears in POS products");
var cataloguePage=await pos.PosSearchAsync(actor,"",null,ct);
Check(cataloguePage.Count is >0 and <=36&&cataloguePage.Select(p=>p.Id).SequenceEqual(cataloguePage.Select(p=>p.Id).OrderByDescending(x=>x)),"POS first page retains limit and descending cursor order");
var nextCataloguePage=await pos.PosSearchAsync(actor,"",cataloguePage.Last().Id,ct);
Check(nextCataloguePage.All(p=>p.Id<cataloguePage.Last().Id)&&!nextCataloguePage.Any(p=>cataloguePage.Any(first=>first.Id==p.Id)),"POS cursor pages have no overlap");
var visibleCategories=await pos.PosCategoriesAsync(actor,ct);
Check(visibleCategories.Select(c=>c.Id).Distinct().Count()==visibleCategories.Count&&cataloguePage.All(p=>visibleCategories.Any(c=>c.Id==p.CategoryId)),"POS category availability preserves unique sellable categories");
var categoryPage=await pos.PosSearchAsync(actor,"",null,ct,categoryId:cataloguePage[0].CategoryId);
Check(categoryPage.Count>0&&categoryPage.All(p=>p.CategoryId==cataloguePage[0].CategoryId),"POS category filter remains intact");
var readyPos=(await pos.PosItemAsync(actor,readyId,readySize,ct))!;
Check(readyPos.Fields.Count==0&&readyPos.Product.RequireSize&&readyPos.Product.RequireColour,"Ready-made POS has variants without measurements");
var readySaleCart=System.Text.Json.JsonSerializer.Serialize(new[]{new FreshBookingLine(readyId,2,readySize,readyColour,readyPos.Product.Price,[])},new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
var readyKey=Guid.NewGuid();var otherReadyKey=Guid.NewGuid();
var readyQuote=await pos.BookWalkInAsync(actor,readyKey,gccIds["KW"],readySaleCart,ct,preview:true);
var otherReadyQuote=await pos.BookWalkInAsync(actor,otherReadyKey,gccIds["KW"],readySaleCart,ct,preview:true);
Check(readyQuote.LineDates!.Single().TailorId is null,"Ready-made does not require manual tailor assignment");
var readyOrder=await pos.BookWalkInAsync(actor,readyKey,gccIds["KW"],readySaleCart,ct,confirmedQuote:readyQuote.Quote);
Check((await pos.BookWalkInAsync(actor,readyKey,gccIds["KW"],readySaleCart,ct,confirmedQuote:readyQuote.Quote)).Replayed,"Ready-made retry deducts stock only once");
await Reject<ArgumentException>(()=>pos.BookWalkInAsync(actor,otherReadyKey,gccIds["KW"],readySaleCart,ct,confirmedQuote:otherReadyQuote.Quote),"Ready-made stale quote cannot oversell stock");
Check((await purchaseSvc.StockAsync(actor,null,null,ct)).Balances.Single(x=>x.ProductId==readyId).AvailableQuantity==0,"Ready-made stock deducted at booking");
Check(await pos.PosItemAsync(actor,readyId,readySize,ct)==null,"Sold-out ready-made hidden from POS");
var readyOrderRow=(await pos.OrderRegisterAsync(actor,readyOrder.InvoiceNumber,null,null,null,null,ct)).Rows.Single();
Check(readyOrderRow.CanCancel,"Unpaid ready-made order can cancel before delivery");
await pos.CancelUnpaidOrderAsync(actor,readyOrderRow.Id,readyOrderRow.Version,"CI release ready-made",ct);
await pos.CancelUnpaidOrderAsync(actor,readyOrderRow.Id,readyOrderRow.Version,"CI release ready-made",ct);
Check((await purchaseSvc.StockAsync(actor,null,null,ct)).Balances.Single(x=>x.ProductId==readyId).AvailableQuantity==2,"Cancellation restores ready-made stock once");
Check((await pos.PaymentOrderAsync(actor,readyOrder.InvoiceNumber,ct))!.Status==7,"Cancelled ready-made preserves invoice");
await using(var db=new SqlConnection(bootstrap))
{
    await db.OpenAsync(ct);
    await using var checkReady=new SqlCommand("SELECT COUNT(*) FROM dbo.OrderItems i WHERE i.OrderId=@order AND i.ProductType=1 AND i.ProductionStatus=5 AND i.AssignedTailorId IS NULL AND i.RequiredWorkMinutes IS NULL AND NOT EXISTS(SELECT 1 FROM dbo.ProductionReservations r WHERE r.OrderItemId=i.OrderItemId);",db);
    checkReady.Parameters.AddWithValue("@order",readyOrder.Id);
    Check((int)(await checkReady.ExecuteScalarAsync(ct))! ==1,"Ready-made has no production reservation and is ready for fulfillment");
}
Console.WriteLine("V2 READY-MADE STOCK ACCEPTANCE PASS");

// Opening balances are stock, not purchases or supplier obligations.
var openingMaterial=await matSvc.SaveAsync(actor,new FreshMaterialForm{Name="CI opening fabric",CategoryId=matCatId,BaseUnitId=matMeterId,TrackingType=2},ct);
var openingWholeMaterial=await matSvc.SaveAsync(actor,new FreshMaterialForm{Name="CI opening buttons",CategoryId=matCatId,BaseUnitId=matPieceId},ct);
var openingKey=Guid.NewGuid();
var openingId=await purchaseSvc.SaveOpeningStockAsync(actor,openingKey,openingMaterial,null,null,null,12.5m,25m,"CI first fabric",ct);
Check(await purchaseSvc.SaveOpeningStockAsync(actor,openingKey,openingMaterial,null,null,null,12.5m,25m,"CI first fabric",ct)==openingId,"Opening stock retry returns the original receipt");
await Reject<FreshPurchaseConflictException>(()=>purchaseSvc.SaveOpeningStockAsync(actor,openingKey,openingMaterial,null,null,null,13m,25m,"CI first fabric",ct),"Opening stock retry rejects changed quantity");
await purchaseSvc.SaveOpeningStockAsync(actor,Guid.NewGuid(),openingMaterial,null,null,null,7.25m,14.5m,"CI second fabric",ct);
await Reject<ArgumentException>(()=>purchaseSvc.SaveOpeningStockAsync(actor,Guid.NewGuid(),openingWholeMaterial,null,null,null,1.5m,2m,null,ct),"Opening stock respects unit precision");
await purchaseSvc.SaveOpeningStockAsync(actor,Guid.NewGuid(),openingWholeMaterial,null,null,null,20m,4m,null,ct);
await Reject<FreshPurchaseConflictException>(()=>purchaseSvc.SaveOpeningStockAsync(actor,Guid.NewGuid(),openingWholeMaterial,null,null,null,20m,4m,null,ct),"One opening balance for quantity-tracked material");
await Reject<FreshPurchaseConflictException>(()=>purchaseSvc.SaveOpeningStockAsync(actor,Guid.NewGuid(),matId,null,null,null,1m,1m,null,ct),"Opening stock after purchase blocked");
await Reject<UnauthorizedAccessException>(()=>purchaseSvc.SaveOpeningStockAsync(actor with {Role=FreshRole.Admin},Guid.NewGuid(),openingMaterial,null,null,null,1m,1m,null,ct),"Opening stock owner-only");
await Reject<UnauthorizedAccessException>(()=>purchaseSvc.OpeningStockAsync(actor with {AuthVersion=2},null,ct),"Opening stock stale SQL identity rejected");
await purchaseSvc.SaveOpeningStockAsync(actor,Guid.NewGuid(),null,legacyId,null,null,5m,10m,null,ct);
Check((await pos.PosItemAsync(actor,legacyId,null,ct))?.Product.Id==legacyId,"Opening ready-made stock available at POS");
await Reject<FreshPurchaseConflictException>(()=>purchaseSvc.SaveOpeningStockAsync(actor,Guid.NewGuid(),null,legacyId,null,null,5m,10m,null,ct),"Duplicate ready-made opening variant rejected");
var openingSummary=(await purchaseSvc.StockAsync(actor,null,null,ct)).Balances;
Check(openingSummary.Single(x=>x.MaterialId==openingMaterial).AvailableQuantity==19.75m&&openingSummary.Single(x=>x.MaterialId==openingMaterial).ValueKwd==39.5m,"Opening fabric pieces included in available stock");
Check(openingSummary.Single(x=>x.ProductId==legacyId).AvailableQuantity==5m,"Opening ready-made balance shown");
Check((await purchaseSvc.OpeningStockAsync(actor,null,ct)).Rows.Count==4,"Opening history retains each piece and quantity balance");
Console.WriteLine("V2 OPENING STOCK ACCEPTANCE PASS");

var balanceMode=(await pos.ShopSetupAsync(actor,0,null,null,ct))!;
await pos.ShopSetupAsync(actor,8,balanceMode.Version,null,ct,automaticTailorAssignment:true);
 // Isolated two-tailor tie: preview must spread same-finish lines instead of always picking lowest ID.
var balanceCategory=await category.SaveAsync(actor,new(null,null,"CI Balance","فئة التوازن",0,true,[]),ct);
var balanceProduct1=await product.SaveAsync(actor,draft with {CategoryId=balanceCategory,Code="CI-BALANCE-1",Name="Balance first",NameAr="توازن أول",Type=2,ProductionMinutes=60,RequireSize=false,RequireColour=false,Sizes=[],Colours=[],Measurements=[],Chart=[]},[],ct);
var balanceProduct2=await product.SaveAsync(actor,draft with {CategoryId=balanceCategory,Code="CI-BALANCE-2",Name="Balance second",NameAr="توازن ثان",Type=2,ProductionMinutes=60,RequireSize=false,RequireColour=false,Sizes=[],Colours=[],Measurements=[],Chart=[]},[],ct);
var balanceTailors=new List<int>();
foreach(var n in new[]{1,2})
{
    var tid=await users.SaveUserAsync(actor,null,null,"CI-BAL-T"+n,"ci-balance-tailor-"+n,"Balance tailor "+n,"خياط التوازن "+n,null,password,FreshRole.Tailor,true,FreshAuthorization.TailorCeiling,FreshPermission.None,ct);
    var setup=(await pos.TailorMasterAsync(actor,0,tid,null,null,null,null,null,null,null,ct))!.Selected!;
    await pos.TailorMasterAsync(actor,3,tid,setup.Version,480,0,"",null,null,null,ct,skills:[new(){CategoryId=balanceCategory,Active=true}]);
    balanceTailors.Add(tid);
}
var balancePrice1=(await product.GetAsync(actor,balanceProduct1,ct))!.Price;
var balancePrice2=(await product.GetAsync(actor,balanceProduct2,ct))!.Price;
var balanceCart=System.Text.Json.JsonSerializer.Serialize(new[]{new FreshBookingLine(balanceProduct1,1,null,null,balancePrice1,[]),new FreshBookingLine(balanceProduct2,1,null,null,balancePrice2,[])},new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
var balanceQuote=await pos.BookWalkInAsync(actor,Guid.NewGuid(),gccIds["KW"],balanceCart,ct,preview:true);
Check(balanceQuote.LineDates!.Length==2&&balanceQuote.LineDates[0].TailorId==balanceTailors[0]&&balanceQuote.LineDates[1].TailorId==balanceTailors[1],"Same finish day balances prior cart workload across eligible tailors");

 // Admin-controlled delivery policy: exercise real settings writes, POS preview and stale quote rejection.
var policySettings=(await pos.DeliverySettingsAsync(actor,0,null,null,null,null,null,null,ct))!;
var policyKw=policySettings.Countries.Single(x=>x.Code=="KW");
var policySa=policySettings.Countries.Single(x=>x.Code=="SA");
var policyKey=Guid.NewGuid();
var oldPolicyQuote=await pos.BookWalkInAsync(actor,policyKey,gccIds["KW"],balanceCart,ct,preview:true);
var policyToday=DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3));
try
{
    await Reject<UnauthorizedAccessException>(()=>pos.DeliverySettingsAsync(cashier,1,policyKw.Id,policyKw.Version,12,policyKw.Shipping,null,null,ct),"Cashier cannot change delivery policy");
    await pos.DeliverySettingsAsync(actor,1,policyKw.Id,policyKw.Version,12,policyKw.Shipping,null,null,ct);
    await pos.DeliverySettingsAsync(actor,1,policySa.Id,policySa.Version,16,policySa.Shipping,null,null,ct);
    await Reject<FreshProductConflictException>(()=>pos.DeliverySettingsAsync(actor,1,policyKw.Id,policyKw.Version,13,policyKw.Shipping,null,null,ct),"Stale delivery policy update rejected");
    var updatedPolicyKw=await pos.BookWalkInAsync(actor,policyKey,gccIds["KW"],balanceCart,ct,preview:true);
    var updatedPolicySa=await pos.BookWalkInAsync(actor,Guid.NewGuid(),gccIds["SA"],balanceCart,ct,channel:3,fulfillment:2,preview:true,scheduleOnly:true);
    Check(updatedPolicyKw.DeliveryDate==policyToday.AddDays(12)&&updatedPolicySa.DeliveryDate==policyToday.AddDays(16),"New POS previews use saved independent country delivery days");
    await Reject<FreshBookingQuoteException>(()=>pos.BookWalkInAsync(actor,policyKey,gccIds["KW"],balanceCart,ct,confirmedQuote:oldPolicyQuote.Quote),"Changed delivery policy requires fresh quote confirmation");
    await using var policyDb=new SqlConnection(bootstrap);await policyDb.OpenAsync(ct);
    await using var policyCmd=new SqlCommand("SELECT COUNT(*) FROM dbo.Orders o JOIN dbo.OrderItems i ON i.OrderId=o.OrderId WHERE (o.OrderId=@home AND (o.DeliveryDate<>@homeDate OR i.DeliveryDate<>@homeDate)) OR (o.OrderId=@web AND (o.DeliveryDate<>@webDate OR i.DeliveryDate<>@webDate));",policyDb);
    policyCmd.Parameters.AddWithValue("@home",homeOrder.Id);policyCmd.Parameters.AddWithValue("@web",webOrder.Id);
    policyCmd.Parameters.Add("@homeDate",System.Data.SqlDbType.Date).Value=homeQuote.DeliveryDate.ToDateTime(TimeOnly.MinValue);
    policyCmd.Parameters.Add("@webDate",System.Data.SqlDbType.Date).Value=webQuote.DeliveryDate.ToDateTime(TimeOnly.MinValue);
    Check(Convert.ToInt32(await policyCmd.ExecuteScalarAsync(ct))==0,"Delivery settings changes preserve previously confirmed order and item dates");
}
finally
{
    var restorePolicy=(await pos.DeliverySettingsAsync(actor,0,null,null,null,null,null,null,ct))!;
    foreach(var original in new[]{policyKw,policySa})
    {
        var current=restorePolicy.Countries.Single(x=>x.Id==original.Id);
        if(current.Days!=original.Days)
            await pos.DeliverySettingsAsync(actor,1,current.Id,current.Version,original.Days,original.Shipping,null,null,ct);
    }
}

// New assignment uses product minutes rather than the previous tailor's override.
var balanceFirstSetup=(await pos.TailorMasterAsync(actor,0,balanceTailors[0],null,null,null,null,null,null,null,ct))!.Selected!;
await pos.TailorMasterAsync(actor,2,balanceTailors[0],balanceFirstSetup.Version,null,null,null,balanceCategory,30,true,ct);
var reassignmentStandardCart=System.Text.Json.JsonSerializer.Serialize(new[]{new FreshBookingLine(balanceProduct1,1,null,null,balancePrice1,[])},new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
var balanceKey=Guid.NewGuid();
var standardQuote=await pos.BookWalkInAsync(actor,balanceKey,gccIds["KW"],reassignmentStandardCart,ct,preview:true);
Check(standardQuote.LineDates!.Single().TailorId==balanceTailors[0],"Reassignment fixture uses first tailor override");
var standardOrder=await pos.BookWalkInAsync(actor,balanceKey,gccIds["KW"],reassignmentStandardCart,ct,confirmedQuote:standardQuote.Quote);
var standardJob=(await jobs.ReadAsync(actor,null,null,ct,search:standardOrder.InvoiceNumber)).Rows.Single();
await jobs.ReassignAsync(actor,standardJob.Id,standardJob.Version,balanceTailors[1],"CI product standard fallback",ct);
await using(var db=new SqlConnection(bootstrap))
{
    await db.OpenAsync(ct);
    await using var cmd=new SqlCommand("SELECT RequiredWorkMinutes FROM dbo.OrderItems WHERE OrderItemId=@item",db);
    cmd.Parameters.AddWithValue("@item",standardJob.Id);
    Check((int)(await cmd.ExecuteScalarAsync(ct))! ==60,"Reassignment without target override uses product standard minutes");
}
var standardRow=(await pos.OrderRegisterAsync(actor,standardOrder.InvoiceNumber,null,null,null,null,ct)).Rows.Single();
await pos.CancelUnpaidOrderAsync(actor,standardRow.Id,standardRow.Version,"CI release balance fixture",ct);

// Dedicated last order for the four management actions in the real browser.
var browserActionSetup=(await pos.ShopSetupAsync(actor,0,null,null,ct))!;
await pos.ShopSetupAsync(actor,8,browserActionSetup.Version,null,ct,automaticTailorAssignment:false);
// A separate numeric-measurement job for the mobile browser, before the last management fixture.
var mobileMeasurementCart=System.Text.Json.JsonSerializer.Serialize(new[]{new FreshBookingLine(id,1,tailoringProduct.Sizes[0].Id,tailoringProduct.Colours[0].Id,tailoringProduct.Price,[new FreshBookingMeasurement(chest.MeasurementId!.Value,"101",2)],tailorId)},new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
// MAT-03 uses the same booking transaction, preserving legacy payloads and master mappings.
var matOverrideLine=new FreshBookingLine(id,2,tailoringProduct.Sizes[0].Id,tailoringProduct.Colours[0].Id,tailoringProduct.Price,[new FreshBookingMeasurement(chest.MeasurementId!.Value,"101",2)],tailorId,[new(matId,2.25m)]);
string MatOverrideCart(FreshBookingLine line)=>System.Text.Json.JsonSerializer.Serialize(new[]{line},new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
foreach(var invalidMaterials in new FreshBookingMaterial[][]{[new(matId,-1m)],[new(matId,1.2345m)],[new(matId,null)],[new(matId,1m),new(matId,2m)],[new(mappingButtons,1m)],[]})
    await Reject<ArgumentException>(()=>pos.BookWalkInAsync(actor,Guid.NewGuid(),gccIds["KW"],MatOverrideCart(matOverrideLine with{Materials=invalidMaterials}),ct,preview:true),"MAT-03 invalid or stale material override rejected");
foreach(var overrideQuantity in new[]{2.25m,0m})
{
    var overrideKey=Guid.NewGuid();
    var overrideCart=MatOverrideCart(matOverrideLine with{Materials=[new(matId,overrideQuantity)]});
    var overrideQuote=await pos.BookWalkInAsync(actor,overrideKey,gccIds["KW"],overrideCart,ct,preview:true);
    if(overrideQuantity==0)Check(overrideQuote.MaterialStock is {Length:0},"MAT-05 zero shop requirement has no stock row");
    else
    {
        var available=(await purchaseSvc.StockAsync(actor,null,null,ct)).Balances.Single(x=>x.MaterialId==matId).AvailableQuantity;
        Check(overrideQuote.MaterialStock is {Length:1}&&overrideQuote.MaterialStock[0].MaterialId==matId&&overrideQuote.MaterialStock[0].RequiredQuantity==4.5m&&overrideQuote.MaterialStock[0].AvailableQuantity==available,"MAT-05 full preview uses existing stock and edited quantity");
    }
    var overrideOrder=await pos.BookWalkInAsync(actor,overrideKey,gccIds["KW"],overrideCart,ct,confirmedQuote:overrideQuote.Quote);
    await using(var db=new SqlConnection(bootstrap))
    {
        await db.OpenAsync(ct);
        await using var cmd=new SqlCommand("SELECT COUNT(*),COALESCE(SUM(r.PlannedQuantity),0) FROM dbo.OrderMaterialRequirements r JOIN dbo.OrderItems i ON i.OrderItemId=r.OrderItemId WHERE i.OrderId=@order",db);
        cmd.Parameters.AddWithValue("@order",overrideOrder.Id);
        await using var reader=await cmd.ExecuteReaderAsync(ct);
        Check(await reader.ReadAsync(ct)&&reader.GetInt32(0)==(overrideQuantity==0?0:1)&&reader.GetDecimal(1)==overrideQuantity*2,"MAT-03 edited quantity snapshot or zero shop requirement");
    }
    Check((await pos.BookWalkInAsync(actor,overrideKey,gccIds["KW"],overrideCart,ct,confirmedQuote:overrideQuote.Quote)).Replayed,"MAT-03 idempotent material override");
    var overrideRow=(await pos.OrderRegisterAsync(actor,overrideOrder.InvoiceNumber,null,null,null,null,ct)).Rows.Single();
    await pos.CancelUnpaidOrderAsync(actor,overrideRow.Id,overrideRow.Version,"CI release material override fixture",ct);
}
Check((await purchaseSvc.RequirementsAsync(actor,id,ct)).Rows.Single().Quantity==4m,"MAT-03 master mapping unchanged");
// Stock availability must consolidate identical material IDs across cart lines.
// A large shortage is informational and must not change physical stock or capacity.
var shortageLine=matOverrideLine with{Quantity=1,Materials=[new(matId,1000000m)]};
var shortageCart=System.Text.Json.JsonSerializer.Serialize(new[]{shortageLine,shortageLine},new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
var shortageKey=Guid.NewGuid();
var shortageBefore=(await purchaseSvc.StockAsync(actor,null,null,ct)).Balances.Single(x=>x.MaterialId==matId).AvailableQuantity;
var shortageEstimate=await pos.BookWalkInAsync(actor,shortageKey,gccIds["KW"],shortageCart,ct,preview:true,scheduleOnly:true);
Check(shortageEstimate.MaterialStock is {Length:0},"MAT-05 schedule-only skips material stock response");
var shortageQuote=await pos.BookWalkInAsync(actor,shortageKey,gccIds["KW"],shortageCart,ct,preview:true);
Check(shortageQuote.MaterialStock is {Length:1}&&shortageQuote.MaterialStock[0].RequiredQuantity==2000000m&&shortageQuote.MaterialStock[0].AvailableQuantity==shortageBefore&&shortageBefore<2000000m,"MAT-05 consolidated shortage is informational");
Check((await purchaseSvc.StockAsync(actor,null,null,ct)).Balances.Single(x=>x.MaterialId==matId).AvailableQuantity==shortageBefore,"MAT-05 preview never mutates physical stock");
var shortageOrder=await pos.BookWalkInAsync(actor,shortageKey,gccIds["KW"],shortageCart,ct,confirmedQuote:shortageQuote.Quote);
Check(shortageOrder.Id>0,"MAT-05 shortage does not block confirmed booking");
await using(var db=new SqlConnection(bootstrap))
{
    await db.OpenAsync(ct);
    await using var cmd=new SqlCommand("SELECT COUNT(*),COALESCE(SUM(r.PlannedQuantity),0) FROM dbo.OrderMaterialRequirements r JOIN dbo.OrderItems i ON i.OrderItemId=r.OrderItemId WHERE i.OrderId=@order AND r.MaterialId=@material",db);
    cmd.Parameters.AddWithValue("@order",shortageOrder.Id);
    cmd.Parameters.AddWithValue("@material",matId);
    await using var reader=await cmd.ExecuteReaderAsync(ct);
    Check(await reader.ReadAsync(ct)&&reader.GetInt32(0)==2&&reader.GetDecimal(1)==2000000m,"MAT-05 confirmed shortage preserves exact planned material snapshots");
}
Check((await pos.BookWalkInAsync(actor,shortageKey,gccIds["KW"],shortageCart,ct,confirmedQuote:shortageQuote.Quote)).Replayed,"MAT-05 shortage booking idempotent");
Check((await purchaseSvc.StockAsync(actor,null,null,ct)).Balances.Single(x=>x.MaterialId==matId).AvailableQuantity==shortageBefore,"MAT-05 confirmed shortage booking never deducts physical stock");
var demandAfter=(await pos.BookWalkInAsync(actor,Guid.NewGuid(),gccIds["KW"],MatOverrideCart(matOverrideLine),ct,preview:true)).MaterialStock!.Single();
Check(demandAfter.OutstandingQuantity==shortageQuote.MaterialStock![0].OutstandingQuantity+2000000m&&demandAfter.UncommittedQuantity==0&&demandAfter.AvailableQuantity==shortageBefore,"MAT-05C booked demand is counted once and never deducts physical stock");
var shortageOrderRow=(await pos.OrderRegisterAsync(actor,shortageOrder.InvoiceNumber,null,null,null,null,ct)).Rows.Single();
await pos.CancelUnpaidOrderAsync(actor,shortageOrderRow.Id,shortageOrderRow.Version,"CI release shortage fixture",ct);
Check((await purchaseSvc.StockAsync(actor,null,null,ct)).Balances.Single(x=>x.MaterialId==matId).AvailableQuantity==shortageBefore,"MAT-05 cancellation before material issue leaves physical stock unchanged");
var demandReleased=(await pos.BookWalkInAsync(actor,Guid.NewGuid(),gccIds["KW"],MatOverrideCart(matOverrideLine),ct,preview:true)).MaterialStock!.Single();
Check(demandReleased.OutstandingQuantity==shortageQuote.MaterialStock![0].OutstandingQuantity&&demandReleased.UncommittedQuantity==Math.Max(0m,shortageBefore-demandReleased.OutstandingQuantity),"MAT-05C cancellation releases outstanding demand automatically");
// MAT-05D: reconcile the existing soft demand against real issue/return operations.
var reconcileCart=MatOverrideCart(matOverrideLine with{Quantity=1});
async Task<FreshBookingMaterialStock> ReadReconcileDemand()
    =>(await pos.BookWalkInAsync(actor,Guid.NewGuid(),gccIds["KW"],reconcileCart,ct,preview:true)).MaterialStock!.Single();
var reconcileBefore=await ReadReconcileDemand();
var reconcileKey=Guid.NewGuid();
var reconcileQuote=await pos.BookWalkInAsync(actor,reconcileKey,gccIds["KW"],reconcileCart,ct,preview:true);
var reconcileOrder=await pos.BookWalkInAsync(actor,reconcileKey,gccIds["KW"],reconcileCart,ct,confirmedQuote:reconcileQuote.Quote);
var reconcileJob=(await jobs.ReadAsync(currentTailor,null,null,ct,search:reconcileOrder.InvoiceNumber)).Rows.Single();
async Task CheckReconcileDemand(decimal stock,decimal demand,string label)
{
    var row=await ReadReconcileDemand();
    Check(row.AvailableQuantity==stock&&row.OutstandingQuantity==demand&&row.UncommittedQuantity==Math.Max(0m,stock-demand),label);
}
await CheckReconcileDemand(reconcileBefore.AvailableQuantity,reconcileBefore.OutstandingQuantity+2.25m,"MAT-05D confirmed order adds planned demand only");
await jobs.UpdateAsync(currentTailor,reconcileJob.Id,reconcileJob.Version,2,ct);
reconcileJob=(await jobs.ReadAsync(currentTailor,reconcileJob.Id,null,ct)).Rows.Single();
var reconcileIssueKey=Guid.NewGuid();
var reconcileIssue=await purchaseSvc.SaveMaterialUsageAsync(currentTailor,reconcileIssueKey,reconcileJob.Id,1,usageSource.Id,1m,0m,0m,"CI demand reconciliation issue",ct,1);
await CheckReconcileDemand(reconcileBefore.AvailableQuantity-1m,reconcileBefore.OutstandingQuantity+1.25m,"MAT-05D issue reduces physical stock and remaining demand equally");
Check(await purchaseSvc.SaveMaterialUsageAsync(currentTailor,reconcileIssueKey,reconcileJob.Id,1,usageSource.Id,1m,0m,0m,"CI demand reconciliation issue",ct,1)==reconcileIssue,"MAT-05D issue retry safe");
await CheckReconcileDemand(reconcileBefore.AvailableQuantity-1m,reconcileBefore.OutstandingQuantity+1.25m,"MAT-05D issue retry does not change demand or stock");
var reconcileReturnKey=Guid.NewGuid();
var reconcileReturn=await purchaseSvc.SaveMaterialUsageAsync(currentTailor,reconcileReturnKey,reconcileJob.Id,0,0,0m,0.5m,0m,"CI demand reconciliation partial return",ct,2,reconcileIssue);
await CheckReconcileDemand(reconcileBefore.AvailableQuantity-0.5m,reconcileBefore.OutstandingQuantity+1.75m,"MAT-05D partial return restores physical stock and outstanding demand");
Check(await purchaseSvc.SaveMaterialUsageAsync(currentTailor,reconcileReturnKey,reconcileJob.Id,0,0,0m,0.5m,0m,"CI demand reconciliation partial return",ct,2,reconcileIssue)==reconcileReturn,"MAT-05D return retry safe");
await CheckReconcileDemand(reconcileBefore.AvailableQuantity-0.5m,reconcileBefore.OutstandingQuantity+1.75m,"MAT-05D return retry does not change demand or stock");
await purchaseSvc.SaveMaterialUsageAsync(currentTailor,Guid.NewGuid(),reconcileJob.Id,0,0,0m,0.5m,0m,"CI demand reconciliation final return",ct,2,reconcileIssue);
await CheckReconcileDemand(reconcileBefore.AvailableQuantity,reconcileBefore.OutstandingQuantity+2.25m,"MAT-05D full return restores original physical stock and full job demand");
// MAT-05E: two distinct jobs compete for the same physical receipt.
var materialRaceKey=Guid.NewGuid();
var materialRaceQuote=await pos.BookWalkInAsync(actor,materialRaceKey,gccIds["KW"],reconcileCart,ct,preview:true);
var materialRaceOrder=await pos.BookWalkInAsync(actor,materialRaceKey,gccIds["KW"],reconcileCart,ct,confirmedQuote:materialRaceQuote.Quote);
var materialRaceJob=(await jobs.ReadAsync(currentTailor,null,null,ct,search:materialRaceOrder.InvoiceNumber)).Rows.Single();
await jobs.UpdateAsync(currentTailor,materialRaceJob.Id,materialRaceJob.Version,2,ct);
var materialRaceBefore=await ReadReconcileDemand();
var materialRaceSource=(await purchaseSvc.MaterialUsageAsync(currentTailor,reconcileJob.Id,null,ct)).Sources.Single(x=>x.Kind==1&&x.Id==usageSource.Id);
Check(materialRaceSource.Available>0m&&materialRaceSource.Available<=1000000m,"MAT-05E positive shared receipt fixture");
var materialIssueGate=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
async Task<long?> RaceMaterialIssue(long item)
{
    await materialIssueGate.Task;
    try{return await purchaseSvc.SaveMaterialUsageAsync(currentTailor,Guid.NewGuid(),item,1,materialRaceSource.Id,materialRaceSource.Available,0m,0m,"CI material issue race",ct,1);}
    catch(ArgumentException){return null;}
    catch(FreshPurchaseConflictException){return null;}
}
var materialRaceTasks=new[]{RaceMaterialIssue(reconcileJob.Id),RaceMaterialIssue(materialRaceJob.Id)};
materialIssueGate.SetResult(true);
var materialIssueResults=await Task.WhenAll(materialRaceTasks);
Check(materialIssueResults.Count(x=>x.HasValue)==1,"MAT-05E two distinct jobs cannot over-issue the same receipt");
var materialWinningJob=materialIssueResults[0].HasValue?reconcileJob.Id:materialRaceJob.Id;
var materialWinningIssue=materialIssueResults.Single(x=>x.HasValue)!.Value;
var materialAfterRace=await ReadReconcileDemand();
Check(materialAfterRace.AvailableQuantity==materialRaceBefore.AvailableQuantity-materialRaceSource.Available&&
      materialAfterRace.OutstandingQuantity==materialRaceBefore.OutstandingQuantity-Math.Min(2.25m,materialRaceSource.Available)&&
      materialAfterRace.UncommittedQuantity==Math.Max(0m,materialAfterRace.AvailableQuantity-materialAfterRace.OutstandingQuantity),
      "MAT-05E winning issue changes physical stock and only its own job demand");
var materialReturnGate=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
async Task<long?> RaceMaterialReturn()
{
    await materialReturnGate.Task;
    try{return await purchaseSvc.SaveMaterialUsageAsync(currentTailor,Guid.NewGuid(),materialWinningJob,0,0,0m,materialRaceSource.Available,0m,"CI material return race",ct,2,materialWinningIssue);}
    catch(ArgumentException){return null;}
    catch(FreshPurchaseConflictException){return null;}
}
var materialReturnTasks=new[]{RaceMaterialReturn(),RaceMaterialReturn()};
materialReturnGate.SetResult(true);
var materialReturnResults=await Task.WhenAll(materialReturnTasks);
Check(materialReturnResults.Count(x=>x.HasValue)==1,"MAT-05E simultaneous full returns cannot return the same issue twice");
await CheckReconcileDemand(materialRaceBefore.AvailableQuantity,materialRaceBefore.OutstandingQuantity,"MAT-05E winning return restores exact physical stock and demand");
foreach(byte raceStage in new byte[]{3,4})
{
    materialRaceJob=(await jobs.ReadAsync(currentTailor,materialRaceJob.Id,null,ct)).Rows.Single();
    await jobs.UpdateAsync(currentTailor,materialRaceJob.Id,materialRaceJob.Version,raceStage,ct);
}
materialRaceJob=(await jobs.ReadAsync(currentTailor,materialRaceJob.Id,null,ct)).Rows.Single();
await jobs.QualityCheckAsync(actor,materialRaceJob.Id,materialRaceJob.Version,true,null,ct);
await CheckReconcileDemand(reconcileBefore.AvailableQuantity,reconcileBefore.OutstandingQuantity+2.25m,"MAT-05E second job QC releases only its remaining demand");
foreach(byte reconcileStage in new byte[]{3,4})
{
    reconcileJob=(await jobs.ReadAsync(currentTailor,reconcileJob.Id,null,ct)).Rows.Single();
    await jobs.UpdateAsync(currentTailor,reconcileJob.Id,reconcileJob.Version,reconcileStage,ct);
}
reconcileJob=(await jobs.ReadAsync(currentTailor,reconcileJob.Id,null,ct)).Rows.Single();
await jobs.QualityCheckAsync(actor,reconcileJob.Id,reconcileJob.Version,true,null,ct);
await CheckReconcileDemand(reconcileBefore.AvailableQuantity,reconcileBefore.OutstandingQuantity,"MAT-05D QC releases remaining demand without additional stock movement");
// MAT-05E.1: two authenticated employees, separate orders, one shared physical receipt.
var multiTailorA=await auth.AuthenticateAsync("ci-balance-tailor-1",password,ct)??throw new Exception("MAT-05E.1 first login failed");
var multiTailorB=await auth.AuthenticateAsync("ci-balance-tailor-2",password,ct)??throw new Exception("MAT-05E.1 second login failed");
Check(multiTailorA.UserId!=multiTailorB.UserId&&multiTailorA.Role==FreshRole.Tailor&&multiTailorB.Role==FreshRole.Tailor,"MAT-05E.1 distinct authenticated tailor identities");
var multiMapping=await purchaseSvc.RequirementsAsync(actor,balanceProduct1,ct);
await purchaseSvc.SaveRequirementAsync(actor,balanceProduct1,multiMapping.Version,matId,2.25m,ct);
var multiBefore=await ReadReconcileDemand();
var multiStockBefore=(await purchaseSvc.StockAsync(actor,null,null,ct)).Balances.Single(x=>x.MaterialId==matId);
async Task<FreshJobRow> BookMultiTailorJob(FreshAuthIdentity target)
{
    var cart=MatOverrideCart(new FreshBookingLine(balanceProduct1,1,null,null,balancePrice1,[],target.UserId));
    var key=Guid.NewGuid();
    var quote=await pos.BookWalkInAsync(actor,key,gccIds["KW"],cart,ct,preview:true);
    Check(quote.LineDates!.Single().TailorId==target.UserId,"MAT-05E.1 manual quote respects assigned employee");
    var order=await pos.BookWalkInAsync(actor,key,gccIds["KW"],cart,ct,confirmedQuote:quote.Quote);
    return (await jobs.ReadAsync(target,null,null,ct,search:order.InvoiceNumber)).Rows.Single();
}
var multiJobA=await BookMultiTailorJob(multiTailorB);
await jobs.ReassignAsync(actor,multiJobA.Id,multiJobA.Version,multiTailorA.UserId,"CI material access reassignment",ct);
multiJobA=(await jobs.ReadAsync(multiTailorA,multiJobA.Id,null,ct)).Rows.Single();
await Reject<UnauthorizedAccessException>(()=>purchaseSvc.MaterialUsageAsync(multiTailorB,multiJobA.Id,null,ct),"MAT-05E.1 old tailor loses material history after reassignment");
var multiJobB=await BookMultiTailorJob(multiTailorB);
Check(multiJobA.Id!=multiJobB.Id&&multiJobA.Invoice!=multiJobB.Invoice,"MAT-05E.1 separate jobs and orders");
foreach(var pair in new[]{(Actor:multiTailorA,Job:multiJobA),(Actor:multiTailorB,Job:multiJobB)})
    await jobs.UpdateAsync(pair.Actor,pair.Job.Id,pair.Job.Version,2,ct);
await CheckReconcileDemand(multiBefore.AvailableQuantity,multiBefore.OutstandingQuantity+4.5m,"MAT-05E.1 two bookings reserve demand only");
var multiSource=(await purchaseSvc.MaterialUsageAsync(multiTailorA,multiJobA.Id,null,ct)).Sources.Single(x=>x.Kind==1&&x.Id==usageSource.Id);
Check(multiSource.Available>0m&&multiSource.Available<=1000000m,"MAT-05E.1 shared receipt positive");
await Reject<UnauthorizedAccessException>(()=>purchaseSvc.SaveMaterialUsageAsync(multiTailorB,Guid.NewGuid(),multiJobA.Id,1,multiSource.Id,1m,0m,0m,null,ct,1),"MAT-05E.1 former tailor cannot issue against reassigned job");
await Reject<UnauthorizedAccessException>(()=>purchaseSvc.SaveMaterialUsageAsync(multiTailorA,Guid.NewGuid(),multiJobB.Id,1,multiSource.Id,1m,0m,0m,null,ct,1),"MAT-05E.1 other tailor cannot issue against foreign job");
var multiGate=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
async Task<long?> MultiIssue(FreshAuthIdentity employee,long item,Guid key,Task gate)
{
    await gate;
    try{return await purchaseSvc.SaveMaterialUsageAsync(employee,key,item,1,multiSource.Id,multiSource.Available,0m,0m,"CI two tailor issue",ct,1);}
    catch(ArgumentException){return null;}
    catch(FreshPurchaseConflictException){return null;}
}
var multiTasks=new[]{MultiIssue(multiTailorA,multiJobA.Id,Guid.NewGuid(),multiGate.Task),MultiIssue(multiTailorB,multiJobB.Id,Guid.NewGuid(),multiGate.Task)};
multiGate.SetResult(true);
var multiResults=await Task.WhenAll(multiTasks);
Check(multiResults.Count(x=>x.HasValue)==1,"MAT-05E.1 two authenticated tailors cannot over-issue same receipt");
var winner=multiResults[0].HasValue?(Actor:multiTailorA,Job:multiJobA):(Actor:multiTailorB,Job:multiJobB);
var loser=multiResults[0].HasValue?(Actor:multiTailorB,Job:multiJobB):(Actor:multiTailorA,Job:multiJobA);
var multiIssue=multiResults.Single(x=>x.HasValue)!.Value;
var multiDemandUsed=Math.Min(2.25m,multiSource.Available);
await CheckReconcileDemand(multiBefore.AvailableQuantity-multiSource.Available,multiBefore.OutstandingQuantity+4.5m-multiDemandUsed,"MAT-05E.1 one winning issue deducts stock and its own demand");
await Reject<UnauthorizedAccessException>(()=>purchaseSvc.SaveMaterialUsageAsync(loser.Actor,Guid.NewGuid(),winner.Job.Id,0,0,0m,multiSource.Available,0m,null,ct,2,multiIssue),"MAT-05E.1 foreign tailor cannot return winning issue");
await Reject<ArgumentException>(()=>purchaseSvc.SaveMaterialUsageAsync(loser.Actor,Guid.NewGuid(),loser.Job.Id,0,0,0m,multiSource.Available,0m,null,ct,2,multiIssue),"MAT-05E.1 issue ID cannot be returned through another job");
var mixedGate=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
var mixedReturnKey=Guid.NewGuid();
var mixedIssueKey=Guid.NewGuid();
async Task<long?> MixedReturn()
{
    await mixedGate.Task;
    try{return await purchaseSvc.SaveMaterialUsageAsync(winner.Actor,mixedReturnKey,winner.Job.Id,0,0,0m,multiSource.Available,0m,"CI two tailor return",ct,2,multiIssue);}
    catch(FreshPurchaseConflictException){return null;}
}
var mixedReturnTask=MixedReturn();
var mixedIssueTask=MultiIssue(loser.Actor,loser.Job.Id,mixedIssueKey,mixedGate.Task);
mixedGate.SetResult(true);
await Task.WhenAll(mixedReturnTask,mixedIssueTask);
var mixedReturnId=await mixedReturnTask;
var mixedIssueId=await mixedIssueTask;
Check(mixedReturnId.HasValue||!mixedIssueId.HasValue,"MAT-05E.1 stock cannot be issued until concurrent return commits");
await CheckReconcileDemand(multiBefore.AvailableQuantity-multiSource.Available+(mixedReturnId.HasValue?multiSource.Available:0m)-(mixedIssueId.HasValue?multiSource.Available:0m),
    multiBefore.OutstandingQuantity+4.5m-multiDemandUsed+(mixedReturnId.HasValue?multiDemandUsed:0m)-(mixedIssueId.HasValue?multiDemandUsed:0m),"MAT-05E.1 simultaneous issue and return reconcile committed movements");
mixedReturnId??=await purchaseSvc.SaveMaterialUsageAsync(winner.Actor,mixedReturnKey,winner.Job.Id,0,0,0m,multiSource.Available,0m,"CI two tailor return",ct,2,multiIssue);
mixedIssueId??=await purchaseSvc.SaveMaterialUsageAsync(loser.Actor,mixedIssueKey,loser.Job.Id,1,multiSource.Id,multiSource.Available,0m,0m,"CI two tailor issue",ct,1);
Check(await purchaseSvc.SaveMaterialUsageAsync(loser.Actor,mixedIssueKey,loser.Job.Id,1,multiSource.Id,multiSource.Available,0m,0m,"CI two tailor issue",ct,1)==mixedIssueId,"MAT-05E.1 retry does not duplicate concurrent issue");
await purchaseSvc.SaveMaterialUsageAsync(loser.Actor,Guid.NewGuid(),loser.Job.Id,0,0,0m,multiSource.Available,0m,"CI close second issue",ct,2,mixedIssueId);
await CheckReconcileDemand(multiBefore.AvailableQuantity,multiBefore.OutstandingQuantity+4.5m,"MAT-05E.1 complete returns restore physical stock and demand");
var multiStockAfter=(await purchaseSvc.StockAsync(actor,null,null,ct)).Balances.Single(x=>x.MaterialId==matId);
Check(multiStockAfter.AvailableQuantity==multiStockBefore.AvailableQuantity&&multiStockAfter.ValueKwd==multiStockBefore.ValueKwd,"MAT-05E.1 complete returns restore exact stock value");
foreach(var pair in new[]{(Actor:multiTailorA,Job:multiJobA),(Actor:multiTailorB,Job:multiJobB)})
{
    var ownerLedger=await purchaseSvc.MaterialUsageAsync(actor,pair.Job.Id,null,ct);
    Check(ownerLedger.Rows.Count==2&&ownerLedger.Rows.Sum(x=>x.CostKwd)==0m&&ownerLedger.Issues.Count==0,"MAT-05E.1 each job has exactly one issue and one full return with zero net cost");
    Check((await purchaseSvc.MaterialUsageAsync(pair.Actor,pair.Job.Id,null,ct)).Rows.All(x=>x.CostKwd is null),"MAT-05E.1 both tailors see quantities but never costs");
    foreach(byte stage in new byte[]{3,4})
    {
        var tailorJob=(await jobs.ReadAsync(pair.Actor,pair.Job.Id,null,ct)).Rows.Single();
        await jobs.UpdateAsync(pair.Actor,tailorJob.Id,tailorJob.Version,stage,ct);
    }
    var ready=(await jobs.ReadAsync(pair.Actor,pair.Job.Id,null,ct)).Rows.Single();
    await jobs.QualityCheckAsync(actor,ready.Id,ready.Version,true,null,ct);
}
await CheckReconcileDemand(multiBefore.AvailableQuantity,multiBefore.OutstandingQuantity,"MAT-05E.1 QC releases both outstanding demands without further stock changes");
Console.WriteLine("MAT-05E.1 MULTI-TAILOR MATERIAL CONCURRENCY ACCEPTANCE PASS");
var mobileMeasurementKey=Guid.NewGuid();
var mobileMeasurementQuote=await pos.BookWalkInAsync(actor,mobileMeasurementKey,gccIds["KW"],mobileMeasurementCart,ct,preview:true);
var mobileMeasurementOrder=await pos.BookWalkInAsync(actor,mobileMeasurementKey,gccIds["KW"],mobileMeasurementCart,ct,confirmedQuote:mobileMeasurementQuote.Quote);
Check((await jobs.ReadAsync(currentTailor,null,null,ct,search:mobileMeasurementOrder.InvoiceNumber)).Rows.Count==1,"Mobile measurement fixture assigned to existing tailor");
var browserActionKey=Guid.NewGuid();
var browserActionQuote=await pos.BookWalkInAsync(actor,browserActionKey,gccIds["KW"],manualCart,ct,preview:true);
var browserActionFirst=decimal.Round(browserActionQuote.GrandTotal/2,3);
Check(browserActionFirst>0&&browserActionFirst<browserActionQuote.GrandTotal,"Browser action fixture has two positive payments");
var browserActionOrder=await pos.BookWalkInAsync(actor,browserActionKey,gccIds["KW"],manualCart,ct,confirmedQuote:browserActionQuote.Quote,
    payment:new FreshCheckoutPayment(Guid.NewGuid(),browserActionFirst,2,null,"CI-BROWSER-ACTION-FIRST"),
    secondPayment:new FreshCheckoutPayment(Guid.NewGuid(),browserActionQuote.GrandTotal-browserActionFirst,4,null,"CI-BROWSER-ACTION-SECOND"));
browserActionSetup=(await pos.ShopSetupAsync(actor,0,null,null,ct))!;
await pos.ShopSetupAsync(actor,8,browserActionSetup.Version,null,ct,automaticTailorAssignment:true);
Check((await pos.OrderRegisterAsync(actor,null,null,null,null,null,ct)).Rows.First().Id==browserActionOrder.Id,"Latest order is dedicated browser management fixture");
if(Environment.GetEnvironmentVariable("GITHUB_ENV") is { Length: >0 } fixtureEnv) File.AppendAllText(fixtureEnv,$"CI_BROWSER_MANAGEMENT_INVOICE={browserActionOrder.InvoiceNumber}\n");
Console.WriteLine("V2 BROWSER MANAGEMENT FIXTURE READY");


