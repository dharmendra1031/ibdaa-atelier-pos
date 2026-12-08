import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";

const read = path => readFileSync(new URL("../src/IbdaaAtelier.Web/" + path, import.meta.url), "utf8");
const project = read("IbdaaAtelier.Web.csproj");
const program = read("Program.cs");
const layout = read("Views/Shared/_Layout.cshtml");
const navigation = read("Views/Shared/_FreshNavigation.cshtml");
const login = read("Views/Auth/Login.cshtml");
const auth = read("Controllers/FreshAuthController.cs");
const css = read("wwwroot/css/site.css");

test("current UI uses .NET 10 and local bilingual styles", () => {
    assert.match(project, /<TargetFramework>net10\.0<\/TargetFramework>/);
    assert.match(read("wwwroot/lib/bootstrap/css/bootstrap.min.css").slice(0,300), /Bootstrap\s+v5\.3\.8/);
    assert.match(read("wwwroot/lib/bootstrap/css/bootstrap.rtl.min.css").slice(0,300), /Bootstrap\s+v5\.3\.8/);
    assert.match(layout, /bootstrap\.rtl\.min\.css/);
    assert.match(layout, /bootstrap\.min\.css/);
    assert.match(layout, /html lang=".*isArabic/);
    assert.match(layout, /dir=".*rtl.*ltr/);
    assert.match(css, /\[dir="rtl"\]/);
    assert.match(program, /UseRequestLocalization\(localization\)/);
});

test("current navigation and authentication are the only UI shell", () => {
    assert.match(layout, /asp-controller="FreshAuth" asp-action="SetLanguage"/);
    assert.match(login, /asp-controller="FreshAuth" asp-action="Login"/);
    assert.match(login, /asp-antiforgery="true"/);
    assert.match(auth, /culture is not \("en-US" or "ar-KW"\)/);
    assert.equal((layout.match(/partial name="_FreshNavigation"/g) ?? []).length, 2);
    assert.match(navigation, /asp-controller="FreshPos" asp-action="Booking"/);
    assert.match(navigation, /asp-controller="FreshCustomers"/);
    assert.match(layout, /href="#mainContent"/);
    assert.doesNotMatch(layout, /asp-controller="(?:Auth|Language|Pos|Home)"|partial name="_Navigation"/);
    assert.doesNotMatch(program, /CurrentControllerFeatureProvider|AddDbContext<AtelierDbContext>/);
});
