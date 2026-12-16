import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";

const read = path => readFileSync(new URL("../src/IbdaaAtelier.Web/" + path, import.meta.url), "utf8");
const project = read("IbdaaAtelier.Web.csproj");
const program = read("Program.cs");
const layout = read("Views/Shared/_Layout.cshtml");
const navigation = read("Views/Shared/_Navigation.cshtml");
const login = read("Views/Auth/Login.cshtml");
const auth = read("Controllers/AuthController.cs");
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
    assert.match(layout, /asp-controller="Auth" asp-action="SetLanguage"/);
    assert.match(login, /asp-controller="Auth" asp-action="Login"/);
    assert.match(login, /asp-antiforgery="true"/);
    assert.match(auth, /culture is not \("en-US" or "ar-KW"\)/);
    assert.equal((layout.match(/partial name="_Navigation"/g) ?? []).length, 2);
    assert.match(navigation, /asp-controller="Pos" asp-action="Booking"/);
    assert.match(navigation, /asp-controller="Customers"/);
    assert.match(layout, /href="#mainContent"/);
    assert.doesNotMatch(layout, /asp-controller="Fresh[^"]*"/);
    assert.doesNotMatch(program, /CurrentControllerFeatureProvider|AddDbContext<AtelierDbContext>/);
});


test("ordinary save and outstanding collection never open feedback dialogs", () => {
    const feedback=read("wwwroot/js/form-feedback.js");
    assert.doesNotMatch(feedback,/showModal|createElement\("dialog"\)|AtelierFeedback/);
    assert.match(feedback,/dataFormFeedback|dataset\.formFeedback/);
    assert.match(feedback,/location\.assign\(destination\.href\)/);
    assert.match(feedback,/busy\.has\(form\)/);
    assert.doesNotMatch(read("wwwroot/js/fresh-payment.js"),/AtelierFeedback/);
    assert.doesNotMatch(read("wwwroot/js/fresh-booking.js"),/AtelierFeedback/);
    assert.match(login,/data-native-submit="true"/);
});

test("fresh and cached checkout both recheck preselected cash after opening", () => {
    const booking = read("wwwroot/js/fresh-booking.js");
    assert.match(booking, /if\(open&&quote&&quoteSignature===signature\)\{showCheckout\(\);return;/);
    assert.match(booking, /checkoutMethod\.value=enabled\.length[^\n]*\n[^\n]*\n\s*showCheckout\(\);/);
    assert.match(booking, /function showCheckout\(\)\{[^}]*showModal\(\);[^}]*if\(usesCash\(\)\)checkRegister\(\);/);
});
