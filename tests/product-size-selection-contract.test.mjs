import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
const read = path => readFileSync(new URL("../" + path, import.meta.url), "utf8");

test("one Admin size form saves the selected product sizes without deleting historical IDs", () => {
    const controller = read("src/IbdaaAtelier.Web/Controllers/ProductSetupController.cs");
    const view = read("src/IbdaaAtelier.Web/Views/ProductSetup/Index.cshtml");
    assert.match(controller, /SaveSizes\(int productId, List<string> names/);
    assert.doesNotMatch(controller, /Task<IActionResult> AddSize\(/);
    assert.doesNotMatch(controller, /Task<IActionResult> ToggleSize\(/);
    assert.match(controller, /size\.IsActive = selected\.Contains\(size\.Name\)/);
    assert.match(view, /asp-action="SaveSizes"/);
    assert.doesNotMatch(view, /asp-action="AddSize"|asp-action="ToggleSize"/);
});
