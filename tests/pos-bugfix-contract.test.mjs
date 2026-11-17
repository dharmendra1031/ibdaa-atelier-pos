import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";

const read = path => readFileSync(new URL("../" + path, import.meta.url), "utf8");
const pos = read("src/IbdaaAtelier.Web/wwwroot/js/pos.js");
const view = read("src/IbdaaAtelier.Web/Views/Pos/Index.cshtml");
const controller = read("src/IbdaaAtelier.Web/Controllers/PosController.cs");
const invoice = read("src/IbdaaAtelier.Web/Controllers/InvoicesController.cs");
const category = read("src/IbdaaAtelier.Web/Controllers/CategoriesController.cs");
const product = read("src/IbdaaAtelier.Web/Controllers/ProductsController.cs");
const images = read("src/IbdaaAtelier.Web/Controllers/ProductImagesController.cs");
const imageModel = read("src/IbdaaAtelier.Web/Models/Catalog/ProductImage.cs");
const shop = read("src/IbdaaAtelier.Web/Controllers/ShopSettingsController.cs");

test("payment replay cannot automatically queue another print", () => {
    assert.match(pos, /!!boundInvoiceId && !result\.replayed, result\.replayed/);
    assert.match(pos, /replayed \? \{ printed: true \} : await printInvoice/);
    assert.doesNotMatch(pos, /result\.alreadyProcessed/);
});

test("existing invoice balance is fetched before displaying payment dialog", () => {
    const flow = pos.split("async function openPaymentDialog()")[1].split("unpaidButton.addEventListener")[0];
    assert.match(flow, /getJson\(shell\.dataset\.invoiceUrl/);
    assert.match(flow, /showInvoice\(invoice\)/);
    assert.match(flow, /invoice\.balance <= 0/);
    assert.match(flow, /paymentDialog\.showModal\(\)/);
});

test("refund history appears separately with its own amounts and dates", () => {
    assert.match(controller, /db\.OrderRefunds\.AsNoTracking\(\)/);
    assert.match(controller, /Refunds = previousRefunds\.Select/);
    assert.match(view, /id="posPreviousRefundRows"/);
    assert.match(pos, /invoice\.refunds \|\| \[\]/);
    assert.match(pos, /"\-" \+ money\(refund\.amount\)/);
});

test("cannot reactivate a child category or product below an inactive parent", () => {
    assert.match(category, /category\.ParentCategoryId is int parentId/);
    assert.match(category, /parent\.CategoryId == parentId && parent\.IsActive/);
    assert.match(product, /parent\.CategoryId == c\.ParentCategoryId && parent\.IsActive/);
});

test("cashier terminal is selected server-side and enforced for print and status", () => {
    assert.match(shop, /AssignPrintTerminal/);
    assert.match(invoice, /t\.CashierUserId == cashierId/);
    assert.match(invoice, /j\.PrintJobId == jobId/);
    assert.match(invoice, /return Forbid\(\)/);
    assert.match(controller, /PrintTerminalId =/);
    assert.match(view, /data-print-terminal-id/);
    assert.doesNotMatch(pos, /localStorage\.getItem\(printTerminalKey\)/);
});

test("removing product images retains ID and excludes inactive images everywhere", () => {
    const schema = read("database/051_product_image_soft_delete.sql");
    const gallery = read("src/IbdaaAtelier.Web/Controllers/CatalogController.cs");
    assert.match(schema, /ADD IsActive BIT NOT NULL/);
    assert.match(imageModel, /public bool IsActive/);
    assert.match(images, /image\.IsActive = false/);
    assert.doesNotMatch(images, /db\.ProductImages\.Remove\(image\)/);
    assert.match(images, /image\.ProductId == productId && image\.IsActive/);
    assert.match(gallery, /image\.ProductId == product\.ProductId && image\.IsActive/);
    assert.match(controller, /i\.ProductId == p\.ProductId && i\.IsActive/);
});
