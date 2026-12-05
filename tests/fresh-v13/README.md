# V13 isolated fresh schema smoke test

This test-only payload contains the exact six input scripts from the V13 local package: 00_fresh_baseline.sql, 01_catalogue_seed_inactive.sql, 03_country_seed.sql, 04_shop_settings_seed.sql, 05_sql_integrity_smoke.sql, run_sql_smoke.sh.

SHA256: 91f4e231a5e4504145ecb453ad149bd66f357ab81abada90eb5b8f2e770c7c84

The separate GitHub Actions job runs on development only. The script creates a disposable SQL Server 2022 Developer container with a generated temporary password, no mapped host port and no persistent database. Existing database scripts, application code and the production database are untouched. CI-only shop settings are not owner-approved. Products remain inactive. No deployment, original image downloads, concurrency benchmark or EF integration is performed by this job.

Inspect archive locally with tar -tzf test-input.tar.gz; extract into a separate directory before review. Do not run against an existing database.
