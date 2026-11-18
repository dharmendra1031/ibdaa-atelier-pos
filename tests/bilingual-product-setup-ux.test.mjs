import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";

const read = path => readFileSync(new URL("../" + path, import.meta.url), "utf8");
const runner = read("tests/sql/run-smoke.sh");
const migration = read("database/055_bilingual_color_names.sql");
const verify = read("database/056_verify_bilingual_color_names.sql");
const setup = read("src/IbdaaAtelier.Web/Views/ProductSetup/Index.cshtml");
const category = read("src/IbdaaAtelier.Web/Views/ProductSetup/Category.cshtml");

test("CI applies bilingual color-name migration before EF integration", () => {
    assert.match(runner, /database\/055_bilingual_color_names\.sql/);
    assert.match(runner, /database\/056_verify_bilingual_color_names\.sql/);
    assert.ok(runner.indexOf("database/055_bilingual_color_names.sql") <
        runner.indexOf("database/056_verify_bilingual_color_names.sql"));
    assert.ok(runner.indexOf("database/056_verify_bilingual_color_names.sql") <
        runner.indexOf('run_script tests/sql/order-schema-smoke.sql'));
    assert.match(migration, /ALTER TABLE dbo\.ProductColors ADD NameEn NVARCHAR\(100\) NULL/);
    assert.match(verify, /COL_LENGTH\(N'dbo\.ProductColors', N'NameEn'\)/);
});

test("product setup has bilingual actions and mobile-friendly color fields", () => {
    for (const name of ["SaveSizes", "AddColor", "UpdateColorNames", "ToggleColor",
        "AddMeasurement", "SaveChartBulk"]) {
        assert.match(setup, new RegExp('asp-action="' + name + '"'));
    }
    assert.match(setup, /"حفظ المقاسات" : "Save sizes"/);
    assert.match(setup, /"اسم اللون بالعربية" : "Arabic color name"/);
    assert.match(setup, /"اسم اللون بالإنجليزية" : "English color name"/);
    assert.match(setup, /"تفعيل" : "Activate"/);
    assert.match(setup, /"رقم" : "Number"/);
    assert.match(setup, /"نص" : "Text"/);
    assert.match(setup, /col-12 col-sm-6/);
    assert.match(setup, /col-12 col-md-5/);
    assert.match(setup, /ar \? measurement\.NameAr : measurement\.Name/);
    assert.match(setup, /asp-antiforgery="true"/);
});

test("category measurements keep input values stable while translating displayed text", () => {
    assert.match(category, /"الاسم بالإنجليزية" : "English label"/);
    assert.match(category, /"الاسم بالعربية" : "Arabic label"/);
    assert.match(category, /value="number">@\(ar \? "رقم" : "Number"\)/);
    assert.match(category, /value="text">@\(ar \? "نص" : "Text"\)/);
    assert.match(category, /ar \? item\.NameAr : item\.Name/);
    assert.match(category, /asp-antiforgery="true"/);
});
