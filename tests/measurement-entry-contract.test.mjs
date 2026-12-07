import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { runInNewContext } from "node:vm";
import test from "node:test";

const read = path => readFileSync(new URL("../" + path, import.meta.url), "utf8");
const pos = read("src/IbdaaAtelier.Web/wwwroot/js/pos.js");
const builder = read("src/IbdaaAtelier.Web/Services/OrderLineBuilder.cs");
const helper = pos.match(/    function convertMeasurement\([\s\S]*?\r?\n    \}\r?\n    function measurementLimit\([\s\S]*?\r?\n    \}/)?.[0];
assert.ok(helper);
const context = runInNewContext(helper + "\n({convertMeasurement, measurementLimit})");

test("measurement unit conversion and bounds use master precision", () => {
    assert.equal(context.convertMeasurement(40, "in", "cm"), 101.6);
    assert.equal(context.convertMeasurement(101.6, "cm", "in"), 40);
    assert.equal(context.convertMeasurement(0.01, "cm", "in", 4), 0.0039);
    assert.equal(context.measurementLimit("cm"), 300);
    assert.equal(context.measurementLimit("in"), 118.11);
});

test("POS suggestions use existing chart and unit changes preserve canonical order values", () => {
    assert.match(pos, /product\.chart\s*\.filter\(v => v\.measurementId === measurement\.measurementId\)/);
    assert.match(pos, /const canonical = input\.dataset\.canonicalValue/);
    assert.match(pos, /Number\(field\.dataset\.canonicalValue \?\? field\.value\)/);
    assert.match(pos, /updateMeasurementSummary\(\)/);
    assert.match(builder, /length <= 0 \|\| length > \(definition\.Unit == "in" \? 118\.11m : 300m\)/);
});
