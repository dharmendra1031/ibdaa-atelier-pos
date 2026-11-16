import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
const read = path => readFileSync(new URL("../" + path, import.meta.url), "utf8");

test("public default size guide is persisted and shown separately from product chart values", () => {
    const migration = read("database/045_size_guide_and_category_identity.sql");
    const importScript = read("scripts/import_live_catalog.py");
    const pos = read("src/IbdaaAtelier.Web/Controllers/PosController.cs");
    const js = read("src/IbdaaAtelier.Web/wwwroot/js/pos.js");
    assert.match(migration, /CREATE TABLE dbo\.SizeGuides/);
    assert.match(importScript, /\/rest\/v1\/size_charts/);
    assert.match(pos, /SizeGuide = sizeGuide/);
    assert.match(js, /product\.sizeGuide/);
});

test("category bilingual identity is protected by one SQL index", () => {
    const migration = read("database/045_size_guide_and_category_identity.sql");
    const category = read("src/IbdaaAtelier.Web/Controllers/CategoriesController.cs");
    assert.match(migration, /UX_ProductCategories_ParentNameAr/);
    assert.match(category, /item\.NameAr == form\.NameAr/);
});
