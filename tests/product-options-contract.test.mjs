import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
const read = path => readFileSync(new URL("../" + path, import.meta.url), "utf8");

test("POS and order use the same product color and typed measurement contract", () => {
    const api = read("src/IbdaaAtelier.Web/Controllers/PosController.cs");
    const js = read("src/IbdaaAtelier.Web/wwwroot/js/pos.js");
    const builder = read("src/IbdaaAtelier.Web/Services/OrderLineBuilder.cs");
    const invoice = read("src/IbdaaAtelier.Web/Services/InvoiceReportService.cs");
    assert.match(api, /Colors = colors/);
    assert.match(api, /m\.InputType/);
    assert.match(js, /product\.colors\.length/);
    assert.match(js, /colorId: line\.colorId/);
    assert.match(builder, /input\.ColorId/);
    assert.match(builder, /definition\.InputType/);
    assert.match(invoice, /item\.ColorName/);
});
