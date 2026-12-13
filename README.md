# IBDAA Atelier POS

One ASP.NET Core 10 MVC application, one authentication system and one SQL Server application database.

## Run

Configure the existing current-schema database using `ConnectionStrings:AtelierDb` in the application's private `appsettings.json`. Never commit real credentials.

```powershell
git switch development
dotnet run --project src/IbdaaAtelier.Web/IbdaaAtelier.Web.csproj
```

Use HTTPS and an existing authorized user. The current login is `/login`; the root URL redirects there. Retired development URLs are not served. Development and production run the same application. There are no legacy runtime modes.

The current V2 installation defines 26 base business tables (11 catalogue and 15 application), plus additive Suppliers, Units, MaterialCategories and Materials tables installed by `database/fresh-cashier-only.sql` (33 total, including Purchases, PurchaseLines and StockMovements). This is the CI-verified schema, not a claim about a particular deployed database. The isolated CI fixture in [tests/fresh-v13](tests/fresh-v13/) is not a production installation package. The older numbered SQL scripts belonged to the retired application and have been removed. For a disposable fresh V2 database, the schema order is `catalogue-v2.sql`, `application-v2.sql`, then `fresh-cashier-only.sql` to install operational procedures. For an existing deployment, first verify the database schema and take a verified backup; do not run the fresh schema scripts against existing business data. Apply the procedure installer only to a compatible V2 database while billing is stopped. The installer rejects incompatible schemas. Production data migration and account provisioning require separate verification. No SQL migration or external catalogue import runs automatically on startup. Supplier Master is an additive upgrade in the existing procedure installer: stop writes, verify the compatible V2 schema and backup, then run that installer before publishing the new application. No fresh database or separate connection is required. The installer adds ManageSuppliers to previously full-privilege Owners, invalidates their previous sessions, and leaves Admin access unchanged until an Owner explicitly grants Manage suppliers. Supplier country is independent of customer shipping countries; the mobile input accepts a local number or explicit international number. Unit Master uses the existing Manage catalogue permission, seeds ten units only when the table is first created, and fixes unit code and decimal precision at creation. Change names or active status, not quantity semantics. Material-specific pack conversions and variable fabric lengths belong to later purchase/inventory workflows; garment measurement definitions are unchanged.

## Publish

Use [scripts/publish-windows.ps1](scripts/publish-windows.ps1) with the existing private settings and product image folder. The self-contained Windows package includes the RDLC definitions and XSD. Preserve the national-ID encryption key, existing database connection, and original images. Missing or invalid encryption keys block national-ID writes, not unrelated Kuwait billing. The package must retain all three static RDLC files (A4, English 80mm, Arabic 80mm), their shared XSD and the original image directory. After extracting, the executable uses the packaged settings; no environment mode switch is required. The target hosting environment must already provide the intended HTTPS endpoint or correctly configured IIS hosting. An HTTP-only smoke startup does not verify secure-cookie login.

## Verification

CI builds and publishes the application, exercises the V2 SQL/HTTP lifecycle, renders bilingual RDLC invoices on Windows, and verifies Windows ZIP extraction/startup without command-line arguments. Original gallery acceptance still needs to be migrated from the legacy fixture. The Windows startup smoke intentionally has no live SQL connection; the separate V2 SQL/browser suite uses a disposable database and a restricted account. CI uses disposable databases and synthetic users. It does not establish actual VPS, printer, client catalogue, payment-gateway or courier acceptance.

Work only in `development`. [SRS reference](docs/IBDAA-Atelier-SRS-2026-11-10.md). Older design notes document historical implementations and are not current deployment instructions.

Material catalogue uses existing Manage catalogue access, eight initial categories, shared Colours, a fixed base unit and tracking mode, MTR for individual fabric pieces and minimum stock as an alert threshold. Category/unit in active use cannot be disabled. No actual stock, cost or supplier balance in masters. Install via compatible V2 procedure installer after backup, before publish.

Ready-made products reuse Products, ProductSizes and ProductColours. Their production minutes and active tailoring measurements are not allowed. POS intentionally continues to reject ready-made until stock integration. Owner-only common purchase capture supports mixed drafts, local/import, explicit variant selection, base unit quantities and individual fabric lines, invoice currency and KWD conversion and expenses. Draft edit/cancel never posts stock, supplier balances or cash. Purchase posting atomically creates one receipt per purchase line, keeps posted invoices unique and immutable, and distributes additional expenses by rounded base cost using exact integer KWD fils. A purchase with zero rounded base cost cannot be posted. Owner-only inventory receipt register displays received quantities and landed values, not sale-adjusted balances. POS stock deduction, tailoring consumption, opening stock, purchase returns, packaging conversions and supplier settlements remain pending; ready-made POS stays disabled until sale deduction is implemented.
