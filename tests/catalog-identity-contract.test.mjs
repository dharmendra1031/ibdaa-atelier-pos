import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";

const read = path => readFileSync(new URL("../" + path, import.meta.url), "utf8");

test("create and edit use one duplicate rule backed by a database constraint", () => {
    const controller = read("src/IbdaaAtelier.Web/Controllers/ProductsController.cs");
    const migration = read("database/047_strict_product_identity.sql");
    assert.match(controller, /private Task<bool> ProductIdentityExistsAsync/);
    assert.equal((controller.match(/await ValidateAsync\(form, ct\)/g) || []).length, 2);
    assert.match(controller, /await ProductIdentityExistsAsync\(form, ct\)/);
    assert.doesNotMatch(controller, /SELECT \* FROM dbo\.Products WITH \(UPDLOCK, HOLDLOCK\)/);
    assert.match(migration, /DROP INDEX UX_Products_CategoryNameType/);
    assert.match(migration, /CREATE UNIQUE INDEX UX_Products_CategoryName ON/);
    assert.match(migration, /CREATE UNIQUE INDEX UX_Products_CategoryNameAr ON/);
});
