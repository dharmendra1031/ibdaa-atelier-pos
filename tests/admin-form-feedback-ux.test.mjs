import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";

const read = path => readFileSync(new URL("../" + path, import.meta.url), "utf8");
const script = read("src/IbdaaAtelier.Web/wwwroot/js/admin-forms.js");
const layout = read("src/IbdaaAtelier.Web/Views/Shared/_Layout.cshtml");
const css = read("src/IbdaaAtelier.Web/wwwroot/css/site.css");

const views = [
    "Users/Create", "Users/Edit", "Users/ResetPassword",
    "Services/Editor", "Services/CategoryEditor",
    "Categories/Editor", "Customers/Editor"
].map(page => read("src/IbdaaAtelier.Web/Views/" + page + ".cshtml"));

test("shared form feedback is opt-in and does not touch POS, login or print flows", () => {
    assert.match(layout, /controller is "Users" or "Services" or "Customers" or "Categories"/);
    assert.match(layout, /js\/admin-forms\.js/);
    assert.match(script, /form\[data-form-feedback\]/);
    assert.match(script, /event\.defaultPrevented \|\| !form\.reportValidity\(\)/);
    assert.match(script, /save\.disabled = true/);
    assert.match(script, /save\.setAttribute\("aria-busy", "true"\)/);
    assert.match(script, /window\.addEventListener\("pageshow"/);
    assert.match(css, /\.admin-form-actions \{ flex-direction: column; align-items: stretch; \}/);
    for (const view of views) {
        assert.match(view, /data-form-feedback/);
        assert.match(view, /admin-form-actions/);
    }
});

test("user credentials have accessible show/hide toggles and sensitive changes require confirmation", () => {
    const [create, edit, reset] = views;
    assert.equal((create.match(/data-password-toggle/g) || []).length, 2);
    assert.equal((reset.match(/data-password-toggle/g) || []).length, 2);
    assert.match(create, /aria-controls="Password"/);
    assert.match(create, /aria-controls="ConfirmPassword"/);
    assert.match(reset, /aria-pressed="false"/);
    assert.match(edit, /data-confirm-access/);
    assert.match(edit, /data-original-role="@Model.Role"/);
    assert.match(edit, /data-original-active=/);
    assert.match(reset, /data-confirm-reset/);
    assert.match(script, /role !== form\.dataset\.originalRole \|\| active !== form\.dataset\.originalActive/);
    assert.match(script, /window\.confirm/);
    assert.match(script, /button\.setAttribute\("aria-pressed", String\(showing\)\)/);
});

test("service, category and customer labels respect language direction and existing save routes", () => {
    const [,,,service,serviceCategory,category,customer] = views;
    for (const view of [service,serviceCategory,category,customer]) {
        assert.match(view, /الاسم بالإنجليزية/);
        assert.match(view, /Arabic name/);
        assert.match(view, /asp-validation-summary="ModelOnly"/);
        assert.match(view, /asp-antiforgery="true"/);
    }
    assert.match(service, /Estimated duration only; it does not set the delivery date/);
    assert.match(category, /parent\.NameAr \?\? parent\.Name/);
    assert.match(customer, /type="tel" inputmode="tel"/);
});

test("product price and ordering guidance is informational and retains existing save behavior", () => {
    const product = read("src/IbdaaAtelier.Web/Views/Products/Editor.cshtml");
    assert.match(product, /Product sale price, not an invoice-level discount/);
    assert.match(product, /Lower numbers appear first/);
    assert.match(product, /id="productEditorForm"/);
    assert.match(product, /productSave\.disabled = true/);
    assert.doesNotMatch(product, /data-form-feedback/);
});
