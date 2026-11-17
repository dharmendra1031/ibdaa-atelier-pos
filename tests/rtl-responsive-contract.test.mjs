import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";

const read = path => readFileSync(new URL("../" + path, import.meta.url), "utf8");
const css = read("src/IbdaaAtelier.Web/wwwroot/css/site.css");
const layout = read("src/IbdaaAtelier.Web/Views/Shared/_Layout.cshtml");
const login = read("src/IbdaaAtelier.Web/Views/Auth/Login.cshtml");
const admin = read("src/IbdaaAtelier.Web/Views/Admin/Index.cshtml");
const pos = read("src/IbdaaAtelier.Web/Views/Pos/Index.cshtml");
const orders = read("src/IbdaaAtelier.Web/Views/Orders/Index.cshtml");
const history = read("src/IbdaaAtelier.Web/Views/Customers/History.cshtml");

test("Arabic uses RTL Bootstrap and image overlays fade behind the Arabic text", () => {
    assert.match(layout, /dir="@\(isArabic \? "rtl" : "ltr"\)"/);
    assert.match(layout, /bootstrap\.rtl\.min\.css/);
    assert.match(css, /\[dir="rtl"\] \.auth-showcase \{\s*background-image: linear-gradient\(270deg/);
    assert.match(css, /\[dir="rtl"\] \.admin-page \.admin-hero \{\s*background-image: linear-gradient\(270deg/);
    assert.match(css, /\[dir="rtl"\] \.auth-showcase-content h2,/);
    assert.match(css, /\[dir="rtl"\] \.workspace-nav-label \{ letter-spacing: 0; \}/);
    assert.match(login, /auth-showcase-content/);
});

test("mobile catalogue scroll is bounded so the checkout stays reachable", () => {
    assert.match(css, /@media \(max-width: 991\.98px\) \{\s*\.pos-app-layout #catalogueProducts \.pos-product-grid,/);
    assert.match(css, /\.pos-app-layout #catalogueServices \.pos-service-grid \{\s*max-height: clamp\(220px, 48dvh, 420px\)/);
    assert.match(css, /overflow-y: auto;\s*overscroll-behavior: contain/);
    assert.match(css, /\.pos-app-layout \.pos-shell > \.col-lg-7,\s*\.pos-app-layout \.pos-shell > \.col-lg-5 \{ width: 100%;/);
    assert.match(css, /body\.pos-page \{ height: 100dvh/);
    assert.match(css, /\.pos-app-layout \.pos-checkout #orderCart \{\s*flex: 1 1 0; min-height: 0; max-height: none; overflow: hidden/);
});

test("invoice numbers and KWD amounts maintain left-to-right order in RTL", () => {
    assert.match(pos, /id="nextOrderNumber" dir="ltr"/);
    for (const id of ["cartSubtotal","cartTotal","boundInvoiceSubtotal","boundInvoiceBalance",
        "posPaymentDue","posPaymentEntered","posPaymentRemaining","posPaymentChange"]) {
        assert.match(pos, new RegExp('id="' + id + '" dir="ltr"'));
    }
    assert.match(pos, /<bdi dir="ltr">@product\.Price\.ToString/);
    assert.match(pos, /<bdi dir="ltr">@service\.Price\.ToString/);
    assert.match(admin, /<bdi dir="ltr">@Model\.Collected\.ToString/);
    assert.match(orders, /class="text-nowrap" dir="ltr"/);
    assert.match(history, /class="text-nowrap fw-semibold" dir="ltr"/);
});

test("POS remains two sections with the original save and collect actions", () => {
    assert.match(pos, /class="pos-shell row g-4"/);
    assert.match(pos, /id="boundInvoicePayment"/);
    assert.match(pos, /id="saveOrderButton"/);
});
