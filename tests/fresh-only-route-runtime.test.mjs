import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { randomBytes } from "node:crypto";
import { once } from "node:events";
import { setTimeout as delay } from "node:timers/promises";
import { fileURLToPath } from "node:url";
import test from "node:test";

// Production-mode routing smoke on loopback HTTP only, without any SQL server.
// No valid login or authenticated database operation is attempted here.
const web = fileURLToPath(new URL("../src/IbdaaAtelier.Web/", import.meta.url));
const fixtureConnection = user =>
    "Server=127.0.0.1,1;Database=IbdaaAtelier_StartupFixture;User ID=" + user + ";Connect Timeout=1;";

test("Current runtime starts without mode switches or legacy database and blocks legacy MVC routes", { timeout: 60000 }, async () => {
    const child = spawn("dotnet", ["bin/Release/net10.0/IbdaaAtelier.Web.dll"], {
        cwd: web,
        env: {
            ...process.env,
            ASPNETCORE_ENVIRONMENT: "Production",
            DOTNET_ENVIRONMENT: "Production",
            ASPNETCORE_URLS: "http://127.0.0.1:0",
            ASPNETCORE_HTTPS_PORT: "",
            FreshAuth__FreshOnly: "false",
            FreshAuth__Enabled: "false",
            ConnectionStrings__AtelierDb: "",
            ConnectionStrings__FreshAuth: fixtureConnection("fixture_auth"),
            ConnectionStrings__FreshLifecycle: fixtureConnection("fixture_lifecycle"),
            ConnectionStrings__FreshUserAdmin: fixtureConnection("fixture_useradmin"),
            ConnectionStrings__FreshCustomers: fixtureConnection("fixture_customer"),
            ConnectionStrings__FreshCatalogue: fixtureConnection("fixture_catalogue"),
            FreshAuth__NationalIdKey: randomBytes(32).toString("hex")
        },
        stdio: ["ignore", "pipe", "pipe"]
    });
    let output = "";
    let launchError;
    child.on("error", error => { launchError = error; });
    for (const stream of [child.stdout, child.stderr])
        stream.on("data", chunk => { output += chunk.toString(); });
    try {
        let base;
        for (let i = 0; i < 200; i++) {
            if (launchError) throw launchError;
            const match = output.match(/Now listening on:\s+(http:\/\/127\.0\.0\.1:\d+)/);
            if (match) { base = match[1]; break; }
            if (child.exitCode !== null) break;
            await delay(100);
        }
        assert.ok(base, "FreshOnly app did not start on loopback.");
        const request = (path, options = {}) =>
            fetch(base + path, { redirect: "manual", ...options });
        for (const alias of ["/", "/Auth/Login", "/Auth/Login/"]) {
            const response = await request(alias);
            assert.equal(response.status, 302, alias);
            assert.equal(response.headers.get("location"), "/FreshAuth/Login");
        }
        const login = await request("/FreshAuth/Login");
        assert.equal(login.status, 200);
        const markup = await login.text();
        assert.match(markup, /action="\/FreshAuth\/Login"/);
        assert.match(markup, /action="\/FreshAuth\/SetLanguage"/);
        assert.match(markup, /name="__RequestVerificationToken"/);
        const anonymous = await request("/FreshAuth/Workspace");
        assert.equal(anonymous.status, 302);
        assert.match(anonymous.headers.get("location"), /\/FreshAuth\/Login/);
        const post = { method: "POST", headers: { "content-type": "application/x-www-form-urlencoded" }, body: "" };
        assert.equal((await request("/FreshAuth/Login", post)).status, 400, "Login CSRF");
        for (const retired of [
            "/Admin", "/Catalog", "/Categories", "/Customers", "/Home", "/Invoices",
            "/Language/Set", "/Orders", "/OrderStatus", "/Payments", "/Pos",
            "/ProductImages", "/ProductSetup", "/Products", "/Refunds", "/Register",
            "/Reports", "/Services", "/ShopSettings", "/Users", "/api/print-agent/next"
        ]) {
            assert.equal((await request(retired)).status, 404, "GET " + retired);
            assert.equal((await request(retired, post)).status, 404, "POST " + retired);
        }
        assert.equal((await request("/Auth/Login", post)).status, 404);
    } finally {
        if (child.exitCode === null && child.pid) {
            const exited = once(child, "exit");
            child.kill();
            await exited;
        }
    }
});
