# V13 isolated fresh schema smoke test

This test-only payload contains six input scripts from the V13 local package with SQL Server syntax corrections: 00_fresh_baseline.sql, 01_catalogue_seed_inactive.sql, 03_country_seed.sql, 04_shop_settings_seed.sql, 05_sql_integrity_smoke.sql, run_sql_smoke.sh.

SHA256: e43ef97256d1b3bcd08cfc5d2d3dcaf5ef2fd40eb4d06dd14cff0cbe002b3030

The separate GitHub Actions job runs on development only. The script creates a disposable SQL Server 2022 Developer container with a generated temporary password, no mapped host port and no persistent database. Existing database scripts, application code and the production database are untouched. CI-only shop settings are not owner-approved. Products remain inactive. No deployment, original image downloads, concurrency benchmark or EF integration is performed by this job.

Inspect archive locally with tar -tzf test-input.tar.gz; extract into a separate directory before review. Do not run against an existing database.

First CI run exposed UTF-8 BOM parsing and the reserved identifier LineNo. All five SQL files are encoded UTF-8 without BOM, and all eight LineNo references are delimited as [LineNo]. No constraints or tests removed. Original V13 archive remains available in the preceding commit.

Second CI run created all 23 tables, then seed DML failed with SQL Server error 1934. The four seed and integrity scripts now explicitly establish all seven required session options for filtered/computed indexes. No index, constraint or test removed.
