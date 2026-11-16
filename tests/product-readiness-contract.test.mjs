import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
const read = path => readFileSync(new URL("../" + path, import.meta.url), "utf8");

test("new products stay out of POS until an active size is configured", () => {
    const products = read("src/IbdaaAtelier.Web/Controllers/ProductsController.cs");
    const pos = read("src/IbdaaAtelier.Web/Controllers/PosController.cs");
    const lines = read("src/IbdaaAtelier.Web/Services/OrderLineBuilder.cs");
    assert.match(products, /product\.IsActive = false/);
    assert.match(products, /db\.ProductSizes\.AnyAsync\(s => s\.ProductId == id && s\.IsActive/);
    assert.match(pos, /db\.ProductSizes\.Any\(s => s\.ProductId == p\.ProductId && s\.IsActive\)/);
    assert.match(lines, /validSizes\.Count == 0/);
});
