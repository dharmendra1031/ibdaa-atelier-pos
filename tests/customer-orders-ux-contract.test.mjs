import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";

const read = file => readFileSync(new URL("../" + file, import.meta.url), "utf8");
const customers = read("src/IbdaaAtelier.Web/Controllers/CustomersController.cs");
const customerIndex = read("src/IbdaaAtelier.Web/Views/Customers/Index.cshtml");
const history = read("src/IbdaaAtelier.Web/Views/Customers/History.cshtml");
const historyModel = read("src/IbdaaAtelier.Web/Models/Masters/CustomerHistoryPage.cs");
const orders = read("src/IbdaaAtelier.Web/Controllers/OrdersController.cs");
const orderIndex = read("src/IbdaaAtelier.Web/Views/Orders/Index.cshtml");
const orderDetails = read("src/IbdaaAtelier.Web/Views/Orders/Details.cshtml");
const orderModel = read("src/IbdaaAtelier.Web/Models/Orders/OrderDetailsPage.cs");

test("customer history is read-only, scoped by numeric customer ID and bounded", () => {
    assert.match(customers, /public async Task<IActionResult> History\(long id, CancellationToken ct\)/);
    assert.match(customers, /c\.CustomerId == id/);
    assert.match(customers, /Where\(o => o\.CustomerId == id\)/);
    assert.match(customers, /Take\(20\)/);
    assert.match(customers, /orderIds\.Contains\(item\.OrderId\)/);
    assert.match(customers, /Take\(30\)/);
    assert.match(customers, /o\.Status == "Cancelled" \? 0m/);
    assert.match(historyModel, /public long OrderId/);
    assert.doesNotMatch(customers, /HttpPost.*History|ExecuteDeleteAsync/);
});

test("customer and order screens share one authorized history entry", () => {
    assert.match(customerIndex, /asp-action="History" asp-route-id="@customer.CustomerId"/);
    assert.match(history, /asp-controller="Orders" asp-action="Details"/);
    assert.match(history, /asp-controller="Pos" asp-action="Index"/);
    assert.match(history, /User.IsInRole\("Cashier"\)/);
    assert.match(orderDetails, /asp-controller="Customers" asp-action="History"/);
    assert.match(history, /Saved measurements/);
});

test("orders filters apply before paging, preserve pagination and exclude cancelled from payment filters", () => {
    assert.match(orders, /DateOnly\? deliveryDate/);
    assert.match(orders, /statuses\.Contains\(status\)/);
    assert.match(orders, /payment is "unpaid" or "paid"/);
    assert.match(orders, /order\.DeliveryDate == deliveryDate\.Value/);
    assert.match(orders, /order\.Status != "Cancelled"/);
    assert.match(orders, /db\.OrderPayments\.Where\(p => p\.OrderId == order\.OrderId\)/);
    assert.match(orders, /db\.OrderRefunds\.Where\(r => r\.OrderId == order\.OrderId\)/);
    assert.ok(orders.indexOf('if (payment == "unpaid")') < orders.indexOf("var count = await query.CountAsync(ct)"));
    assert.match(orderModel, /public string Payment/);
    assert.match(orderModel, /public DateOnly\? DeliveryDate/);
    assert.match(orderIndex, /id="orderStatus"/);
    assert.match(orderIndex, /id="orderPayment"/);
    assert.match(orderIndex, /id="orderDeliveryDate"/);
    assert.match(orderIndex, /asp-route-payment="@Model.Payment"/);
    assert.match(orderIndex, /asp-route-status="@Model.Status"/);
    assert.match(orderIndex, /Clear filters/);
});
