# Current application architecture

ASP.NET Core MVC controllers and Razor views call current application services using one SQL Server connection setting, `AtelierDb`. The current runtime uses SQL commands and stored procedures; the EF read context is a CI read-mapping fixture, not a second registered runtime data layer.

- One current authentication cookie and database-validated identity.
- Numeric user identity identifies the cashier and register; no separate terminal configuration.
- Product, category, customer, material, purchase, inventory, order, payment, tailoring, quality control and delivery workflows use the current schema.
- Persist order-item snapshots, financial records and stock movements. Preserve transactional, retry, authorization and historical-data protections.
- Render A4 and 80mm RDLC documents from the XSD-defined dataset.
- English and Arabic use the same UI and local styles.

The Catalogue V2 backup/restore acceptance at commit `85055dfdbbe96eecea8a9ce2f9f7257094489804` verified 43 tables in a separate restored CI database (run 49464107218). This is a dated CI observation, not a production database inventory. The test archive and SQL overlays in `tests/fresh-v13` are isolated acceptance fixtures, not production installation instructions. No migrations or external imports are executed automatically during application startup.

See the [current run/publish instructions](../README.md) and the [client SRS](IBDAA-Atelier-SRS-2026-11-10.md).

## Material-to-cost integration — architecture review, 2026-12-15

Baseline: `85055dfdbbe96eecea8a9ce2f9f7257094489804`. The Build, V13 integrity and Catalogue V2 acceptance workflows passed; Original Gallery integration failed. See [Catalogue V2 CI](https://github.com/dharmendra1031/ibdaa-atelier-pos/actions/runs/49464107218).

Keep the current MVC/SQL architecture. No duplicate catalogue, material ledger, costing engine or second database.

- `ProductMaterialRequirements` stores configured per-piece defaults; `FreshBookWalkIn` currently copies these into `OrderMaterialRequirements` for tailoring product lines. Independent alteration lines take the existing native alteration posting path.
- `FreshBookingLine` and native alteration line validation use strict JSON contracts. Extend those contracts deliberately for per-item material selections; preserve omitted-field compatibility for existing callers, distinguish an explicit empty selection from defaults, and include selections in the canonical request/quote fingerprint. Validate unit precision, active material references, duplicate rows, quantity limits and item type on the server.
- Existing owner-only `FreshProductMaterialRequirements` and purchase endpoints must not be exposed to cashiers. A POS read path must return only authorized, non-financial material details, defaults and available quantities; no costs, supplier rates or wages. Use the same POS permission and database identity checks as booking. Verify aggregate cart demand, not just individual lines.
- Keep actual issues/returns/waste in `MaterialUsage`. The existing receipt-source cost and reversal arithmetic must remain authoritative. Do not treat the BOM or planned capacity as actual consumption or worked labour time.
- The existing `OrderItems.RecordedLabourCost` is an owner-entered cost, not a wage payment. Actual direct material cost comes from summing the signed `MaterialUsage.CostKwd` movements for the item; wastage must not be charged twice. Final item cost must distinguish missing cost data from explicitly confirmed zero consumption or labour. Shipping, refunds, cancellation and revenue recognition rules need explicit treatment before consolidated profit reporting.
- Material reservation/deduction timing, shortage handling for made-to-order purchases, customer-supplied fabric representation, selling-price treatment for extra materials, and automatic wage allocation are business decisions to confirm. Do not silently select a policy. Existing booking does not reserve or deduct materials; actual issue currently deducts stock. Preserve existing transactional retry, financial and capacity safeguards.

Suggested delivery order (not an implementation claim):
1. POS material selection and order-item snapshots for tailoring, alteration and mixed carts.
2. Agreed stock reservation/issue/cancellation rules with concurrent booking tests.
3. Actual item costing and owner-only profit calculation using existing ledgers.
4. Reports only when explicitly resumed by the owner, following AGENTS.md.
5. Full acceptance with actual client examples, English/Arabic, desktop/mobile, security, backup/restore and Windows publish checks.

No schema deletion or large-file split is justified solely by file size or an unreferenced symbol search. The independent alteration draft routes and ready-made workflows require a dependency and scope review before removal. Production usage and unused-table analysis are not verified by CI.
