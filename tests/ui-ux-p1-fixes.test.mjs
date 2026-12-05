import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
const read = path => readFileSync(new URL("../" + path, import.meta.url), "utf8");

const login = read("src/IbdaaAtelier.Web/Views/Auth/Login.cshtml");
const pos = read("src/IbdaaAtelier.Web/Views/Pos/Index.cshtml");
const css = read("src/IbdaaAtelier.Web/wwwroot/css/site.css");
const sizing = read("src/IbdaaAtelier.Web/Views/ProductSetup/Index.cshtml");
const category = read("src/IbdaaAtelier.Web/Views/ProductSetup/Category.cshtml");
const setup = read("src/IbdaaAtelier.Web/Controllers/ProductSetupController.cs");
const refund = read("src/IbdaaAtelier.Web/Views/Refunds/Issue.cshtml");
const register = read("src/IbdaaAtelier.Web/Views/Register/Index.cshtml");
const registerJs = read("src/IbdaaAtelier.Web/wwwroot/js/register.js");

test("login offers a visible language switch and an accessible password toggle", () => {
    assert.match(login, /class="login-language-switch"/);
    assert.match(login, /var fresh = ViewContext.RouteData.Values\["controller"\]\?\.ToString\(\) == "FreshAuth"/);
    assert.match(login, /asp-controller="@\(fresh \? "FreshAuth" : "Language"\)" asp-action="@\(fresh \? "SetLanguage" : "Set"\)"/);
    assert.match(login, /asp-controller="@\(fresh \? "FreshAuth" : "Auth"\)" asp-action="Login"/);
    assert.match(login, /name="returnUrl"/);
    assert.match(login, /id="toggleLoginPassword" type="button"/);
    assert.match(login, /aria-controls="Password"/);
    assert.match(login, /password\.type = showing \? 'text' : 'password'/);
    assert.match(login, /نظام إدارة المتجر/);
    assert.match(css, /\.login-language-switch \{ display: flex/);
});

test("wide desktop POS gives more space to catalogue and translates payment states", () => {
    assert.match(css, /width: 61%; flex-basis: 61%; max-width: 61%/);
    assert.match(css, /width: 39%; flex-basis: 39%; max-width: 39%/);
    assert.match(pos, /id="posChooseUnpaid"[^>]+>\@\(ar \? "غير مدفوع" : "UNPAID"\)/);
    assert.match(pos, /id="posChoosePaid"[^>]+>\@\(ar \? "مدفوع" : "PAID"\)/);
    assert.match(css, /#orderCart \{\s*flex: 1 1 0; min-height: 0; max-height: none; overflow: hidden/);
});

test("size chart values save together with server-side scope, duplicates and amount validation", () => {
    const model = read("src/IbdaaAtelier.Web/Models/Catalog/SizeChartEntryForm.cs");
    assert.match(sizing, /id="bulkSizeChartForm" asp-action="SaveChartBulk"/);
    assert.match(sizing, /name="entries\[@chartEntryIndex\]\.SizeId"/);
    assert.match(sizing, /name="entries\[@chartEntryIndex\]\.Value"/);
    assert.match(sizing, /id="saveSizeChart"/);
    assert.equal((sizing.match(/asp-action="SaveChart"/g) || []).length, 0);
    assert.match(setup, /public async Task<IActionResult> SaveChartBulk/);
    assert.match(setup, /entries\.Count is < 1 or > 2000 \|\| duplicates/);
    assert.match(setup, /MeasurementFields\.Resolve\(definitions, productId, product\.CategoryId\)/);
    assert.match(setup, /db\.SizeChartValues/);
    assert.match(setup, /await db\.SaveChangesAsync\(ct\)/);
    assert.match(model, /decimal\? Value/);
});

test("text measurement inputs hide irrelevant units in category and product editors", () => {
    assert.match(sizing, /id="measurementUnitField"/);
    assert.match(category, /id="measurementUnitField"/);
    assert.match(sizing, /measurementUnitField\.hidden = textInput/);
    assert.match(category, /unitField\.hidden = textInput/);
});

test("manual refund previews method limit and asks for confirmation", () => {
    assert.match(refund, /id="refundMethod"/);
    assert.match(refund, /data-available=/);
    assert.match(refund, /refundAmount\.max = amount/);
    assert.match(refund, /refundReviewDialog\.showModal\(\)/);
    assert.match(refund, /refundForm\.requestSubmit\(refundSave\)/);
});

test("register closing previews counted-cash difference without persisting it from JavaScript", () => {
    assert.match(register, /id="registerDifference" data-expected=/);
    assert.match(registerJs, /const variance = counted - expected/);
    assert.match(registerJs, /countedCash\?\.addEventListener\("input", updateDifference\)/);
    assert.match(registerJs, /closeReviewDialog\.showModal\(\)/);
    assert.match(registerJs, /closeForm\.requestSubmit\(closeButton\)/);
});
