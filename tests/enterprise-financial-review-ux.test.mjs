import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { runInNewContext } from "node:vm";
import test from "node:test";

const read = path => readFileSync(new URL("../" + path, import.meta.url), "utf8");
const refund = read("src/IbdaaAtelier.Web/Views/Refunds/Issue.cshtml");
const registerView = read("src/IbdaaAtelier.Web/Views/Register/Index.cshtml");
const registerJs = read("src/IbdaaAtelier.Web/wwwroot/js/register.js");
const pos = read("src/IbdaaAtelier.Web/Views/Pos/Index.cshtml");
const posJs = read("src/IbdaaAtelier.Web/wwwroot/js/pos.js");
const css = read("src/IbdaaAtelier.Web/wwwroot/css/site.css");

test("refund review confirms invoice, method, amount and reason before POST", () => {
    assert.match(refund, /id="refundReviewDialog"/);
    assert.match(refund, /aria-labelledby="refundReviewTitle"/);
    for (const id of ["refundReviewMethod", "refundReviewAmount", "refundReviewReason",
        "cancelRefundReview", "confirmRefundReview"]) {
        assert.match(refund, new RegExp('id="' + id + '"'));
    }
    assert.match(refund, /refundForm\.addEventListener\("submit"/);
    assert.match(refund, /event\.preventDefault\(\)/);
    assert.match(refund, /refundReviewDialog\.showModal\(\)/);
    assert.match(refund, /document\.getElementById\("refundReason"\)\.value\.trim\(\)/);
    assert.match(refund, /refundForm\.requestSubmit\(refundSave\)/);
    assert.match(refund, /if \(refundConfirmed\) \{/);
    assert.match(refund, /refundSave\.disabled = true/);
    assert.match(refund, /This records a manual refund only/);
    assert.doesNotMatch(refund, /window\.confirm\(/);
});

test("register closing reviews exact count and visible variance without changing posted fields", () => {
    assert.match(registerView, /id="closeRegisterForm" asp-action="Close"/);
    assert.match(registerView, /id="registerCloseReview"/);
    assert.match(registerView, /id="registerReviewExpected"/);
    assert.match(registerView, /id="registerReviewCounted"/);
    assert.match(registerView, /id="registerReviewDifference"/);
    assert.match(registerView, /The server recalculates transactions when closing/);
    assert.match(registerJs, /const variance = counted - expected/);
    assert.match(registerJs, /closeForm\?\.addEventListener\("submit"/);
    assert.match(registerJs, /closeReviewDialog\.showModal\(\)/);
    assert.match(registerJs, /closeForm\.requestSubmit\(closeButton\)/);
    assert.match(registerJs, /closeButton\.disabled = true/);
    assert.match(registerJs, /window\.addEventListener\("pageshow"/);
    assert.doesNotMatch(registerJs, /window\.confirm\(/);
});

test("cart stays non-scrollable and has an explicit hidden-item count", () => {
    assert.match(css, /#orderCart \{\s*flex: 1 1 0; min-height: 0; max-height: none; overflow: hidden/);
    assert.match(pos, /id="viewAllCartItems"/);
    assert.match(pos, /id="viewAllInvoiceItems"/);
    assert.match(pos, /id="allCartItemCount"/);
    assert.match(pos, /id="allInvoiceItemCount"/);
    assert.match(pos, /"hidden"/);
    assert.match(posJs, /viewAllItemsButton\.hidden = hiddenNew === 0/);
    assert.match(posJs, /viewAllInvoiceButton\.hidden = hiddenSaved === 0/);
    assert.match(posJs, /expandedParent\.insertBefore\(expandedItems, expandedNext\)/);
    assert.match(css, /\.financial-review-dialog \{/);
});

test("hidden-item counter measures clipped child rows", () => {
    const match = posJs.match(/function hiddenCartItems\(list\) \{[\s\S]*?\n    \}/);
    assert.ok(match, "Missing hiddenCartItems helper");
    const count = runInNewContext("(" + match[0] + ")");
    const rect = bottom => ({ getBoundingClientRect: () => ({ bottom }) });
    assert.equal(count({ ...rect(120), children: [rect(40), rect(119), rect(145), rect(180)] }), 2);
    assert.equal(count({ ...rect(120), children: [rect(40), rect(119)] }), 0);
    assert.equal(count({ ...rect(120), children: [] }), 0);
});
