# V13 isolated fresh schema smoke test

This test-only payload contains six input scripts from the V13 local package with SQL Server syntax corrections: 00_fresh_baseline.sql, 01_catalogue_seed_inactive.sql, 03_country_seed.sql, 04_shop_settings_seed.sql, 05_sql_integrity_smoke.sql, run_sql_smoke.sh.

SHA256: e43ef97256d1b3bcd08cfc5d2d3dcaf5ef2fd40eb4d06dd14cff0cbe002b3030

The separate GitHub Actions job runs on development only. The script creates a disposable SQL Server 2022 Developer container with a generated temporary password, no mapped host port and no persistent database. Existing database scripts, application code and the production database are untouched. CI-only shop settings are not owner-approved. Products remain inactive. No deployment, original image downloads, concurrency benchmark or EF integration is performed by this job.

Inspect archive locally with tar -tzf test-input.tar.gz; extract into a separate directory before review. Do not run against an existing database.

First CI run exposed UTF-8 BOM parsing and the reserved identifier LineNo. All five SQL files are encoded UTF-8 without BOM, and all eight LineNo references are delimited as [LineNo]. No constraints or tests removed. Original V13 archive remains available in the preceding commit.

Second CI run created all 23 tables, then seed DML failed with SQL Server error 1934. The four seed and integrity scripts now explicitly establish all seven required session options for filtered/computed indexes. No index, constraint or test removed.

## V20: accepted index and EF catalogue read integration

A/B CI 47497460372 measured 2393 -> 14 logical reads for channel sales and 2393 -> 376 for date-only sales. The accepted replacement is `accepted-index.sql`. For fresh development installation apply it after baseline creation and before seed. The exact V13 archive is retained as the A/B control. In CI the overlay runs after A/B restoration and is verified before the new EF smoke.

Eight catalogue/country read models in `Data/Fresh` are explicitly isolated from the existing 30-table runtime context. `FreshReadSmoke` exercises actual EF SQL queries against the disposable container using a separate SELECT-only login. No migrations, automatic schema creation, live connection changes, product activation or application write services. Images, options and size chart records used in the test are synthetic CI fixtures, not owner-approved catalogue data. Runtime application integration and other 15 tables remain pending.

## V21: master read models and index session correction

The V20 CI failed before EF execution with SQL error 1934. The accepted index overlay now explicitly sets all seven required indexed-DML session options. Four master read models extend the isolated EF context to 12 tables. The CI principal receives column-level SELECT for these tables, excluding password hashes, employee mobile numbers, protected national IDs and terminal token hashes. Five direct SQL denial checks verify these restrictions and catalogue write rejection. This is a read-only CI integration, not a production authorization implementation or a runtime switchover. The remaining eleven tables and all write workflows still require implementation.

## V22: transaction read mapping and restricted aggregate correction

V21 CI 47498152855 passed the accepted index and eight catalogue models, then failed on EF COUNT(*) against Customers (SQL error 230). Count now uses COUNT_BIG(CustomerId), keeping the national ID restriction intact. Five more read models cover Orders, OrderItems, OrderItemMeasurements, TransactionRequests and FinancialTransactions. The request fingerprint remains inaccessible to the CI reader. Tests reconcile the original 60 KWD order, 57 KWD net receipts and 3 KWD outstanding, validate decimal/date/nullable/composite-key materialization, and check replay identity and synthetic data row counts. No runtime role authorization or write service is implied by these read-only tests. Six tables remain unmapped.

## V23: operational read projections

V22 CI 47498431122 passed all 17 mapped tables and seven restricted SQL access checks. Six operational projections complete the 23-table read model. Cash register closure and capacity assertions reuse the reference concurrency fixtures. Shipment, audit and additional job states are synthetic and never invoke courier/print/WhatsApp services. Eight additional column denials protect shipping request keys/address snapshots, audit details, and background job request keys/payloads/claim tokens/error text. Read mapping does not establish production authorization, full entity write mapping or external integration. No schema expansion or runtime switchover.

## V24: isolated fresh authentication foundation

V23 CI 47499095799 passed 23/23 EF read projections and 15 sensitive access denials. The new credential service uses the existing ASP.NET Identity password hasher, row-lock serialized failed login increments, five failures / fifteen-minute lockout, successful-login audit and current database identity validation. The proposed 28 permission flags are implemented with hard role ceilings; Manager is disabled, Admin full finance withheld, and Admin delegation cannot modify its own or peer/Owner grants. No grant-write/user-creation workflow or HTTP session/controller is connected yet. Authentication SQL uses a dedicated restricted CI identity, never the read principal or dbo. Synthetic accounts and randomly generated passwords only in the disposable CI container; no real users seeded. Permission changes and session invalidation must later be atomic, and resource/status filtering and endpoint rate limiting remain required. Event 101/entity 2 are provisional authentication audit codes. Existing runtime and main unchanged.

## V25: isolated Owner bootstrap and user management

V24 CI 47499533638 passed actual authentication smoke. Bootstrap uses an exclusive Users table lock in a serializable transaction and is allowed only while Users is empty. The synthetic bootstrap account has all 28 permissions and grantable bits, tested concurrently then removed by CI setup administrator (not runtime). Separate CI bootstrap credential is removed after the test. Owner-only staff creation defaults to zero permissions; Manager and extra Owner creation denied. Existing Admin may delegate within the previous policy. Permission changes revalidate actor/target under ordered locks and atomically increment AuthVersion with audit; unchanged masks do not increment. Event codes 102–104 provisional. The SQL service credential is trusted backend-only, not a row-level SQL authorization boundary. HTTP cookie/logout, password reset, deactivation, role editing, UI, production grants and bootstrap operator procedure remain pending. No production users or schema changes.

## V26: account lifecycle

V25 CI 47503795588 passed bootstrap and User Master. Owner-only staff activation/deactivation and password reset revalidate actor and target under ordered SQL locks, clear lockout and increment AuthVersion atomically with audit. Reset never activates disabled accounts. Owner self-reset/deactivation and Manager changes are excluded. Explicit revoke-all-sessions uses current identity plus AuthVersion, deliberately invalidating all sessions without another table. Dedicated backend lifecycle SQL principal cannot read password hashes or modify permissions/roles. HTTP cookie issuance/clearing, login UI, owner password recovery and production credential provisioning remain pending. Audit codes 105–107 provisional. No real accounts or production changes.

## V27: development-only HTTP authentication

V26 CI 47505640876 passed lifecycle and audit checks. Reuse existing bilingual Login view and CSS, with separate FreshAuth routes and cookie scheme. Explicit Development + FreshAuth:Enabled gate (default off), dedicated connections, Secure/HttpOnly/Lax path-scoped cookie, eight-hour absolute expiry, database validation on each authenticated request, existing login rate limiter, antiforgery on POST, all-session revocation on logout. Fresh principal never authenticates old POS routes. Workspace is intentionally a protected landing page, not a connected POS. CI runs real Kestrel HTTPS with ephemeral certificate and two independent HTTP cookie jars; this does not execute JavaScript or constitute full browser QA. No production enablement, no additional business tables. Owner recovery and actual business endpoint permissions remain pending.

## V28: customer creation and search, Kuwait first

V27 fresh SQL/HTTPS passed, legacy source validation failed on a fixed language-controller assertion. V28 checks both conditional route branches and actual legacy Login form routes. The development-only FreshAuth workspace now links to customer register/create using a restricted customer principal. Customer list uses bounded 25-row keyset paging, name prefix or normalized Kuwait mobile search. Create requires contact permission and order creation permission (Owner with contact permission may create); Tailor denied. Actor identity is revalidated under a shared transaction lock. Kuwait phone normalized to +965 and eight local digits, optional structured address, atomic create/audit and unique mobile handling. Non-Kuwait writes, editing, history, shipping validation, Oman National ID protection, alternate mobile global uniqueness and production rollout remain out of scope. The customer principal cannot read protected national ID; SQL INSERT authority is trusted backend-only. Audit code 108/entity 3 provisional. CI asserts one persisted customer and one audit; no real customer data. Existing legacy POS unchanged except source assertion and shared view route detection.

## V29: acceptance corrections

V28 passed through customer creation but search response assertion failed; raw HTML can encode the plus sign. Check the decoded visible table row, HTTP status and row count; add local mobile and name prefix checks. SQL postconditions remain required. Three legacy source assertions now verify both explicit route branches. Customer edit and non-Kuwait validation remain pending acceptance.

## V30: Kuwait customer edit

V29 CI 47506871068 and 47506870988 passed. Reuse the Kuwait create form and authorization ceiling for editing, revalidate actor in transaction, lock target and require the original eight-byte RowVersion. Duplicate mobile remains protected by unique constraint. No country/National ID writes or customer deletion. Preserve unknown JSON address properties. Audit field names only (no duplicated contact values); audit and update atomic. CI tests prefill, stale submission, duplicate edit, CSRF and Tailor denial, and checks final customer/audit and order counts. Full history presentation and other GCC validation remain pending. No additional tables or production changes.

## V31: GCC customer integration

V30 CI 47507216877 and 47507216804 passed. The existing customer table/form now supports KW/SA/AE/BH/QA/OM. Country is immutable after creation. The code applies the seeded order-time address requirements at customer save (conservative), normalizes Arabic digits and structural national phone lengths, and uses canonical address JSON names with Kuwait legacy alias support. Oman ID is mandatory at create; a separately supplied 256-bit development key protects it using AES-GCM with random nonce, version and tag. No ID is returned to forms, read queries or audit; ordinary edit cannot change it. CI key is ephemeral and must never protect real data. Production key custody, rotation, recovery/decryption for authorized courier workflow, exact country telecom rules, browser form polish, shipping validation and history remain pending. No extra tables, no production deployment.

## V32: customer history and previous measurements

V31 CI 47507724792 and 47507725493 passed, including GCC create/edit and Oman ID read denial. Customer history is read-only, requires contact and ViewAllOrders permissions, rechecks actor in SQL transaction, uses existing customer/order/item relationships, and scopes detail queries to the selected parent. List pages are bounded (25 orders, 50 items, 50 measurements) and use keyset IDs. Display original product and measurement snapshots, not current catalogue values. Financial amounts, payment history, address snapshots and protected ID are excluded. Tests use original synthetic order and measurements, validate empty history, cross-customer/order mismatch and role/anonymous denials; SQL asserts read-only permissions and original measurement unchanged. No copy-to-new-order, actual POS write flow, pagination load test or full browser QA yet. No new tables or production changes.

## V33: Product Master draft review

V32 CI 47508109122 and 47508109173 passed history and prior regressions. Development-only Product Master requires ManageCatalog and Owner/Admin role, revalidates actor under SQL transaction lock. Dedicated catalogue principal can read seven catalogue tables and update only four draft fields (English/Arabic names and regular/discount price); no product activation, delete or customer contact access. List uses 25-row keyset paging and prefix search. Detail previews option/measurement metadata (first 200 each), image-record and size-chart counts and guide name, not verified images or effective measurement resolution. Inactive-only edit checks RowVersion, KWD precision and discount bounds; atomic audit stores new values. CI verifies 45 records, historical item names, 232 measurement definitions, denied activation/contact access and HTTP permissions. Product creation, category/option/measurement editors, image verification and activation acceptance remain pending. No new tables or production changes.

## V34: category and product draft creation

V33 CI 47508563986 and 47508564046 passed. Category register pages 25 rows; create root or same-type child (no reparenting, category editing or activation). Product creation selects existing category via register, accepts three product types, normalized unique product code, bilingual names, positive KWD prices and optional minutes. Both writes recheck actor and use an outer transaction with audit. Two narrowly scoped SQL insert procedures in catalogue-draft-write.sql must be installed for the isolated development principal; they explicitly insert inactive rows and expose no activation argument. No direct INSERT permission on either table; previous column UPDATE restrictions remain. CI verifies three categories and three products, type mismatch, duplicate, CSRF, roles and SQL direct insert denial. Existing images/options/measurements untouched; category edits, measurement/size editors, product activation and production setup remain pending. No schema table addition.

## V35: draft measurement and option configuration

V34 CI 47509054382 and 47509054361 passed. Add category-specific or product-specific numeric/text/selection fields and product-specific size/colour options from existing catalogue pages. Both scoped SQL procedures insert inactive rows only; existing catalogue SQL principal has EXECUTE but no direct writes on config tables. Category lock serializes new effective field code validation across direct category and product scopes; no ancestor inheritance or override resolution is implemented. Numeric units cm/in/mm, optional two-decimal min/max, choices are unique text lines (2–30, no bilingual structured choice pairs yet), required flag and display order. No edit/delete/activation or size-chart write in this batch; active product/category changes are blocked. Five creation audits, HTTP validation and SQL assertions added; historical data unchanged. No new tables or production changes.

## V36: measurement acceptance correction

V35 application/source/legacy SQL/RDLC jobs passed; fresh SQL run 47509680214 failed at first category numeric HTTP create (500, CI_CHEST). Actual exception number not captured. Source audit found missing explicit creation-time ANSI_NULLS/QUOTED_IDENTIFIER settings in new config procedures despite filtered unique measurement indexes. Set all seven required session options before module creation, and five runtime options inside both procedures (ANSI_NULLS and QUOTED_IDENTIFIER are captured at creation). Add sys.sql_modules assertion and restricted-user rollback preflight; retain all existing HTTP and reconciliation assertions. Sanitized exception diagnostics on HTTP failure report only error numbers/type. This is a candidate fix, not final root cause confirmation or acceptance. No new functionality, tables, or deployment. Size chart and editing deferred until green baseline.

## V37: collision-free catalogue preflight

V36 run 47510212154 failed before HTTP: measurement insert returned ID 233, then size insert raised SQL 2627 (UQ_ProductOptions_NameAr, product 1, type 1, Arabic test label). All three existing application jobs passed. Use a per-run GUID suffix in both English and Arabic size test names; assert both inactive rows exist under the restricted principal before rollback. Retain existing constraints, SET options, HTTP negative tests and post-rollback counts. Original HTTP 500 is not yet accepted as resolved. No production changes or new functionality.
