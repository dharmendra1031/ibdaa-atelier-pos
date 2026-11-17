import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";

const read = path => readFileSync(new URL("../" + path, import.meta.url), "utf8");
const users = read("src/IbdaaAtelier.Web/Controllers/UsersController.cs");
const usersView = read("src/IbdaaAtelier.Web/Views/Users/Index.cshtml");
const services = read("src/IbdaaAtelier.Web/Controllers/ServicesController.cs");
const servicesView = read("src/IbdaaAtelier.Web/Views/Services/Index.cshtml");
const serviceModel = read("src/IbdaaAtelier.Web/Models/Masters/ServiceForms.cs");

test("user filters are read-only, whitelisted, and never return password hashes", () => {
    assert.match(users, /role is "Admin" or "Cashier"/);
    assert.match(users, /status is "active" or "inactive"/);
    assert.match(users, /query = query\.Where\(u => u\.UserName\.Contains\(search\)\)/);
    assert.match(users, /UserId = u\.UserId, UserName = u\.UserName, Role = u\.Role/);
    assert.match(usersView, /id="userSearch"/);
    assert.match(usersView, /id="userRole"/);
    assert.match(usersView, /id="userStatus"/);
    assert.match(usersView, /No matching users/);
});

test("service filters run before count and retain criteria in pagination", () => {
    assert.match(services, /categoryId is > 0/);
    assert.match(services, /status is "active" or "inactive"/);
    assert.match(services, /query = query\.Where\(s => !s\.IsActive\)/);
    assert.ok(services.indexOf("if (categoryId is > 0)") < services.indexOf("var count = await query.CountAsync(ct)"));
    assert.match(serviceModel, /public int\? CategoryId/);
    assert.match(serviceModel, /public string Status/);
    assert.match(servicesView, /id="serviceCategory"/);
    assert.match(servicesView, /id="serviceStatus"/);
    assert.match(servicesView, /asp-route-categoryId="@Model.CategoryId"/);
    assert.match(servicesView, /asp-route-status="@Model.Status"/);
    assert.match(servicesView, /No matching services/);
});
