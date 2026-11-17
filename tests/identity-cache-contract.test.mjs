import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";

const read = path => readFileSync(new URL("../" + path, import.meta.url), "utf8");

test("SQL Server identity-cache mitigation is guarded and applies database-wide", () => {
    const migration = read("database/049_disable_identity_cache.sql");
    const verify = read("database/050_verify_identity_cache.sql");
    const runner = read("tests/sql/run-smoke.sh");
    assert.match(migration, /DB_NAME\(\) <> @ExpectedDatabase/);
    assert.match(migration, /ALTER DATABASE SCOPED CONFIGURATION SET IDENTITY_CACHE = OFF/);
    assert.match(verify, /name = N'IDENTITY_CACHE' AND value = 0/);
    assert.match(verify, /sys\.identity_columns/);
    assert.match(runner, /database\/049_disable_identity_cache\.sql/);
    assert.match(runner, /database\/050_verify_identity_cache\.sql/);
});

test("guidance does not mistake identity cache mitigation for a gap-free allocator", () => {
    const guide = read("docs/numeric-id-numbering.md");
    assert.match(guide, /rollbacks/);
    assert.match(guide, /failed INSERT/);
    assert.match(guide, /staged rebuild/);
});
