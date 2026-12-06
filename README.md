# IBDAA Atelier POS

Clean ASP.NET Core 10 / SQL Server project for **IBDAA Atelier**.
This is a new application. The Mashgal Tailoring codebase is reference-only; no legacy workshop salary or multi-branch modules have been copied.

## Requirements

- [SRS snapshot (10 November 2026)](docs/IBDAA-Atelier-SRS-2026-11-10.md)
- [Original Google Docs SRS](https://docs.google.com/document/d/1OWvb0xnisZzJTEOdGS1sY3PHn_WSn6XmysiM0PtCnok/edit)
- [Latest code/SRS audit (11 November 2026)](docs/audit-2026-11-11.md)
- [Master delivery and QA plan](docs/master-delivery-quality-plan.md)
- [Implementation stages](docs/implementation-plan.md)
- [Architecture decisions](docs/architecture.md)
- [Premium Bootstrap UI and performance standards](docs/ui-ux-performance-standards.md)

## Run locally

The app targets **.NET 10 LTS**, EF Core SQL Server 10.0.14 and locally served Bootstrap 5.3.8. Guarded SQL scripts through `047_strict_product_identity.sql` have been applied to local `IBDAA_TEST`; production deployment remains separate. Local isolated SQL/EF integration and authenticated Admin/POS browser smoke checks have passed.

```powershell
git switch development
dotnet restore src/IbdaaAtelier.Web/IbdaaAtelier.Web.csproj
dotnet run --project src/IbdaaAtelier.Web/IbdaaAtelier.Web.csproj
```

The landing page runs without a database. To view catalogue data, first review `database/001_initial_catalog.sql`, replace the database guard with an approved **test** database name and run it manually in SSMS. Set a local connection string without checking secrets into Git:

```powershell
cd src/IbdaaAtelier.Web
dotnet user-secrets init
dotnet user-secrets set "ConnectionStrings:AtelierDb" "Server=.;Database=IBDAA_TEST;Trusted_Connection=True;TrustServerCertificate=True;"
dotnet run
```

No migration, catalogue import or external website sync runs on application startup. `scripts/import_live_catalog.py` is a manual TEST-only sync for public sizes, colors, typed fields and size guides.

## Current scope (7 December 2026)

The FreshAuth application is **development-only** and requires explicit opt-in and dedicated restricted SQL connections. It is not interchangeable with the legacy runtime or its database. Use the isolated [fresh SQL and HTTPS acceptance harness](tests/fresh-v13/README.md) for verified setup; the legacy local instructions above do not install FreshAuth.

Baseline commit `617e79e` passed actual SQL/HTTP integration covering customer and catalogue masters, POS booking, payment and register, purchase/material inventory, tailor job cards, QC/alteration, cost, ready-made sales, GCC delivery, shipment, dashboards and orders. Chromium verified gallery, POS cart, customer receipt, Arabic mobile and role-scoped dashboards. The original package supplied 191 gallery images for 45 products; originals are intentionally inactive until approved. Only synthetic fixtures were activated for tests. The integrated fresh test schema reaches 30 tables after operational overlays; the original 23-table baseline is not the final schema.

Evidence: [build and RDLC CI](https://github.com/dharmendra1031/ibdaa-atelier-pos/actions/runs/47646518826), [fresh SQL/HTTP and Chromium CI](https://github.com/dharmendra1031/ibdaa-atelier-pos/actions/runs/47646518825).

Release blockers: approved product prices/configuration and activation, production environment/SQL credential provisioning, approved shop and staff setup, clean installation and restore rehearsal, physical printers, full browser write lifecycle and client SRS acceptance. Recorded KNET/card and shipment statuses are not evidence of live payment gateway or courier integration. Do not expose the development runtime publicly or bypass its environment/security gate.

All new persistent primary keys are numeric SQL `IDENTITY(1,1)`. Use the original website as the catalogue source, but import only after validating its platform, source data, permissions and image storage. Persist historical order-item snapshots when implementing billing.

## Checks

```powershell
node --test tests/*.test.mjs
```

CI runs a .NET 10 Release build, source/schema contracts, SQL integration and bilingual RDLC rendering; separate fresh SQL/HTTP and Chromium workflows exercise the development runtime. This does not replace real SQL database, authenticated browser, printer, performance or security integration acceptance before a release.

The P0 UI uses the self-hosted Bootstrap 5.3.8 LTR/RTL CSS variants (MIT licensed) from `wwwroot/lib/bootstrap`, loading only one variant per request. No CDN or Bootstrap JavaScript bundle is loaded because the current screens do not need interactive Bootstrap components. The language-switch form uses the ASP.NET Core antiforgery tag helper and a strictly local redirect.

Work in `development`; promote reviewed code to `main` only after tests and acceptance.
