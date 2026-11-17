import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";

const read = file => readFileSync(new URL("../" + file, import.meta.url), "utf8");
const orders = read("src/IbdaaAtelier.Web/Controllers/OrdersController.cs");
const ordersView = read("src/IbdaaAtelier.Web/Views/Orders/Index.cshtml");
const model = read("src/IbdaaAtelier.Web/Models/Orders/OrderDetailsPage.cs");
const history = read("src/IbdaaAtelier.Web/Views/Customers/History.cshtml");
const dashboard = read("src/IbdaaAtelier.Web/Views/Admin/Index.cshtml");
const details = read("src/IbdaaAtelier.Web/Views/Orders/Details.cshtml");
const statusService = read("src/IbdaaAtelier.Web/Services/OrderStatusService.cs");
const posView = read("src/IbdaaAtelier.Web/Views/Pos/Index.cshtml");
const posJs = read("src/IbdaaAtelier.Web/wwwroot/js/pos.js");

test("customer-history order navigation uses numeric ID, not shared mobile text", () => {
    assert.match(history, /asp-route-customerId="@Model.Customer.CustomerId"/);
    assert.doesNotMatch(history, /asp-route-search="@Model.Customer.Mobile"/);
    assert.match(orders, /long\? customerId = null/);
    assert.match(orders, /order\.CustomerId == customerId\.Value/);
    assert.ok(orders.indexOf("if (customerId.HasValue)") < orders.indexOf("var count = await query.CountAsync(ct)"));
    assert.match(model, /public long\? CustomerId/);
    assert.match(ordersView, /name="customerId" value="@Model.CustomerId"/);
    assert.match(ordersView, /asp-route-customerId="@Model.CustomerId"/);
});

test("admin operational KPIs drill into equivalent filtered orders", () => {
    assert.match(dashboard, /asp-route-overdue="true"/);
    assert.match(dashboard, /asp-route-status="Ready for Delivery"/);
    assert.match(dashboard, /asp-route-payment="unpaid"/);
    assert.match(dashboard, /Registered · all time/);
    assert.match(dashboard, /Outstanding balance · all active orders/);
    assert.match(dashboard, /Refunded · selected period/);
    assert.match(orders, /order\.DeliveryDate < today/);
    assert.match(orders, /order\.Status != "Delivered" && order\.Status != "Cancelled"/);
    assert.match(model, /public bool Overdue/);
    assert.match(ordersView, /asp-route-overdue="@Model.Overdue"/);
});

test("status transitions have cancellation reason validation and sensitive confirmation", () => {
    assert.match(details, /id="statusReasonHelp"/);
    assert.match(details, /statusRemarks\.required = cancelling/);
    assert.match(details, /statusRemarks\.setAttribute\("minlength", "10"\)/);
    assert.match(details, /nextStatus\.value === "Delivered" \|\| nextStatus\.value === "Cancelled"/);
    assert.match(details, /window\.confirm\(message\)/);
    assert.match(details, /"Ready for Delivery" => "جاهز للتسليم"/);
    assert.match(statusService, /form\.Status == "Cancelled" && \(form\.Remarks\?\.Length \?\? 0\) < 10/);
});

test("customer lookup implements one keyboard-operable ARIA combobox", () => {
    for (const id of ["customerSearch", "customerMobileSearch"]) {
        const field = posView.match(new RegExp('<input id="' + id + '"[\\s\\S]*?\\/>'))?.[0] || "";
        assert.match(field, /role="combobox"/);
        assert.match(field, /aria-autocomplete="list"/);
        assert.match(field, /aria-controls="customerResults"/);
        assert.match(field, /aria-expanded="false"/);
    }
    assert.match(posJs, /row\.setAttribute\("role", "option"\)/);
    assert.match(posJs, /row\.setAttribute\("aria-selected", "false"\)/);
    assert.match(posJs, /input\.setAttribute\("aria-activedescendant", options\[activeCustomerIndex\]\.id\)/);
    assert.match(posJs, /event\.key === "ArrowDown" \|\| event\.key === "ArrowUp"/);
    assert.match(posJs, /event\.key === "Enter"/);
    assert.match(posJs, /event\.key === "Escape"/);
    assert.match(posJs, /clearCustomerResults\(\)/);
});
