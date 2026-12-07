import assert from "node:assert/strict";
import { spawn, execFileSync } from "node:child_process";
import { cpSync, existsSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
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

test("Published runtime starts from a relocated folder using only appsettings.json", { timeout: 150000 }, async () => {
    const folder = mkdtempSync(join(tmpdir(), "ibdaa-extract-"));
    let child;
    try {
        const published = process.env.RUNNER_TEMP && join(process.env.RUNNER_TEMP, "ibdaa-publish");
        if (published && existsSync(join(published, "IbdaaAtelier.Web.dll")))
            cpSync(published, folder, { recursive: true });
        else
            execFileSync("dotnet", ["publish", join(web, "IbdaaAtelier.Web.csproj"),
                "--configuration", "Release", "--output", folder], { timeout: 90000, stdio: "pipe" });
        assert.deepEqual(readdirSync(folder).filter(f => f.toLowerCase().startsWith("appsettings") && f.toLowerCase().endsWith(".json")), ["appsettings.json"]);
        for (const file of ["Reports/InvoiceA4.rdlc", "Reports/Invoice80mm.rdlc",
            "Reports/DataSets/InvoiceDataSet.xsd", "wwwroot/css/site.css"])
            assert.ok(existsSync(join(folder, file)), "Missing published file: " + file);
        const configPath = join(folder, "appsettings.json");
        const config = JSON.parse(readFileSync(configPath, "utf8"));
        config.ConnectionStrings = {
            FreshAuth: fixtureConnection("fixture_auth"),
            FreshLifecycle: fixtureConnection("fixture_lifecycle"),
            FreshUserAdmin: fixtureConnection("fixture_useradmin"),
            FreshCustomers: fixtureConnection("fixture_customer"),
            FreshCatalogue: fixtureConnection("fixture_catalogue")
        };
        config.FreshAuth = {
            NationalIdKey: randomBytes(32).toString("hex"),
            PosTerminalCode: "FIXTURE-POS",
            ImageDirectory: "ProductImages"
        };
        writeFileSync(configPath, JSON.stringify(config, null, 2));
        // No environment-specific application settings, credentials or mode flags.
        const env = Object.fromEntries(Object.entries(process.env).filter(([key]) =>
            !/^(ASPNETCORE_|DOTNET_ENVIRONMENT$|DOTNET_URLS$|FreshAuth__|ConnectionStrings__)/i.test(key)));
        child = spawn("dotnet", ["IbdaaAtelier.Web.dll", "--urls", "http://127.0.0.1:0"], {
            cwd: folder,
            env,
            stdio: ["ignore", "pipe", "pipe"]
        });

        let output = "";
        let launchError;
        child.on("error", error => { launchError = error; });
        for (const stream of [child.stdout, child.stderr])
            stream.on("data", chunk => { output += chunk.toString(); });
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
        const css = await request("/css/site.css");
        assert.equal(css.status, 200, "Published static CSS missing");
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
        if (child && child.exitCode === null && child.pid) {
            const exited = once(child, "exit");
            child.kill();
            await exited;
        }
        rmSync(folder, { recursive: true, force: true });
    }
});
