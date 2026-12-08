import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";

const read = path => readFileSync(new URL("../" + path, import.meta.url), "utf8");
const program = read("src/IbdaaAtelier.Web/Program.cs");
const auth = read("src/IbdaaAtelier.Web/Controllers/FreshAuthController.cs");
const session = read("src/IbdaaAtelier.Web/Data/Fresh/FreshHttpSession.cs");
const service = read("src/IbdaaAtelier.Web/Data/Fresh/FreshAuthenticationService.cs");
const users = read("src/IbdaaAtelier.Web/Data/Fresh/FreshUserService.cs");
const layout = read("src/IbdaaAtelier.Web/Views/Shared/_Layout.cshtml");

test("one current authentication and database configuration in every environment", () => {
    assert.equal((program.match(/AddAuthentication\(/g) ?? []).length, 1);
    assert.equal((program.match(/GetConnectionString\(/g) ?? []).length, 1);
    assert.match(program, /GetConnectionString\("AtelierDb"\)/);
    assert.doesNotMatch(program, /FreshAuth:FreshOnly|FreshAuth:Enabled|--bootstrap-admin|UseWhen\(/);
});

test("cookies are secured and invalid sessions rejected on server", () => {
    assert.match(session, /CookieSecurePolicy\.Always/);
    assert.match(session, /Cookie\.HttpOnly\s*=\s*true/);
    assert.match(session, /OnValidatePrincipal/);
    assert.match(session, /ValidateSessionAsync/);
    assert.match(session, /RejectPrincipal/);
    assert.match(program, /UseAuthentication\(\)/);
    assert.match(program, /UseAuthorization\(\)/);
});

test("passwords are hashed; owner bootstrap remains isolated and empty-database only", () => {
    assert.match(service, /VerifyHashedPassword/);
    assert.match(users, /PasswordHasher<object>/);
    assert.match(users, /ibdaa_ci_bootstrap/);
    assert.match(users, /COUNT_BIG\(UserId\)/);
    assert.doesNotMatch(program, /PasswordHash\s*=\s*password/);
});

test("login and logout reject CSRF and redirect to the authorized workspace", () => {
    assert.match(auth, /ValidateAntiForgeryToken/);
    assert.match(auth, /SignInAsync/);
    assert.match(auth, /SignOutAsync/);
    assert.match(auth, /RedirectToAction\(nameof\(Workspace\)\)/);
    assert.match(service, /FailedLoginCount/);
    assert.match(service, /LockedUntilUtc/);
    assert.match(layout, /asp-antiforgery="true"/);
});

test("login endpoint is rate-limited without a custom dependency", () => {
    assert.match(program, /AddRateLimiter\(options =>/);
    assert.match(program, /AddPolicy\("login"/);
    assert.match(program, /PermitLimit = 10/);
    assert.match(program, /UseRateLimiter\(\)/);
    assert.match(auth, /EnableRateLimiting\("login"\)/);
    assert.match(program, /Status429TooManyRequests/);
});
