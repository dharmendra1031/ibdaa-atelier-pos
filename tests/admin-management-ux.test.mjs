import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
const read = path => readFileSync(new URL("../" + path, import.meta.url), "utf8");

const controller = read("src/IbdaaAtelier.Web/Controllers/ProductsController.cs");
const model = read("src/IbdaaAtelier.Web/Models/Catalog/ProductListPage.cs");
const list = read("src/IbdaaAtelier.Web/Views/Products/Index.cshtml");
const gallery = read("src/IbdaaAtelier.Web/Views/ProductImages/Index.cshtml");
const galleryJs = read("src/IbdaaAtelier.Web/wwwroot/js/product-gallery.js");
const settings = read("src/IbdaaAtelier.Web/Views/ShopSettings/Index.cshtml");

test("products filter before paging and display only active photographs", () => {
    assert.match(controller, /categoryId is > 0/);
    assert.match(controller, /status is "active" or "inactive"/);
    assert.match(controller, /query = query\.Where\(p => !p\.IsActive\)/);
    assert.match(controller, /var count = await query\.CountAsync\(ct\)/);
    assert.match(controller, /productIds\.Contains\(i\.ProductId\) && i\.IsActive/);
    assert.match(controller, /OrderByDescending\(i => i\.IsPrimary\)/);
    assert.match(controller, /imagePaths\.GetValueOrDefault\(p\.ProductId\)/);
    assert.match(model, /string\? ImagePath/);
    assert.match(model, /List<ProductCategory> Categories/);
});

test("product list has bilingual filters, thumbnails and preserved navigation", () => {
    assert.match(list, /id="productSearch"/);
    assert.match(list, /id="productCategory"/);
    assert.match(list, /id="productStatus"/);
    assert.match(list, /class="product-list-thumb"/);
    assert.match(list, /asp-route-categoryId="@Model.CategoryId"/);
    assert.match(list, /asp-route-status="@Model.Status"/);
    assert.match(list, /Clear filters/);
});

test("gallery keeps original upload endpoints while making replacements secondary", () => {
    assert.match(gallery, /asp-action="Upload"/);
    assert.match(gallery, /asp-action="Replace"/);
    assert.match(gallery, /asp-action="MakePrimary"/);
    assert.match(gallery, /asp-action="Delete"/);
    assert.match(gallery, /<details class="mb-2">/);
    assert.match(gallery, /class="image-delete-form" data-busy-submit/);
    assert.match(galleryJs, /event\.defaultPrevented/);
    assert.match(galleryJs, /button\.disabled = true/);
    assert.match(galleryJs, /window\.addEventListener\("pageshow"/);
});

test("shop settings sections clarify one main save and separate printer/logo forms", () => {
    for (const id of ["shopIdentity","shopBilling","shopPosPolicy","shopPrintMode",
        "shopPrinters","shopLogo"]) assert.match(settings, new RegExp('id="' + id + '"'));
    assert.match(settings, /id="shopSettingsForm" asp-controller="ShopSettings" asp-action="Save"/);
    assert.match(settings, /asp-action="AddPrintTerminal"/);
    assert.match(settings, /asp-action="AssignPrintTerminal"/);
    assert.match(settings, /asp-action="UploadLogo"/);
    assert.match(settings, /Printers and logo have their own actions/);
    assert.match(settings, /shopSettingsSave\.disabled = true/);
});
