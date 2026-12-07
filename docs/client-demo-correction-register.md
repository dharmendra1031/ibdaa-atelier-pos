# IBDAA Atelier — UI/UX and logical workflow correction register
Baseline audit: 50251c4. Development branch only. No production deployment, product activation, database redesign, speculative integrations or relaxed security.
Status key: OPEN = not complete; CODE = committed implementation, acceptance still required; PASS only after actual CI/manual evidence. Partial fixes stay open for the remaining scope.
Previous batch 5a4731c: POS channel buttons, line editing, purchase row expansion, customer history time, supplier display and payment recovery. Build passed; both integration suites failed on stale booking label assertion. This batch corrects the assertion; retest all.
## Verified baseline
Batch 02 `9dcd839`: 5/5 CI jobs passed: https://github.com/dharmendra1031/ibdaa-atelier-pos/actions/runs/47786279342 . This includes the previous POS browser regression. Visual approval is still separate.
Batch 03: supplier/material optional-field grouping and listed-row search; collapsed supplier return and stock adjustment forms; job stage filtering; server-side order channel and payment filters. Acceptance pending.
Batch 04: order payment workspace now includes scoped order items, production stages and payment history; cancelled orders no longer show paid in full. Compact production stock usage and return panels; actual posting rules unchanged. CI pending.
## Acceptance register
| ID | Screen / issue | Status |
|---|---|---|
| N01 | POS and sales catalogue duplicate navigation | OPEN |
| N02 | Product, measurements, options duplicate registers | OPEN |
| N03 | Order and payment duplicate entry points | OPEN |
| N04 | Tailor My Jobs wording | CODE |
| N05 | Back/workspace navigation consistency | OPEN |
| N06 | Inline localized validation and conflict recovery | OPEN |
| N07 | Kuwait dates throughout | OPEN — customer history and inventory corrected |
| N08 | English/Arabic consistency | OPEN |
| S01 | Explicit Shop/Home/Website selection | CODE — enforce and test API contract separately |
| S02 | Cashier assignment/override vs automatic scheduler | OPEN — preserve approved capacity policy |
| S03 | Scoped Admin creation and delegation | OPEN — confirm owner ceiling, never grant implicit access |
| S04 | Owner supervisory vs operational consumption | OPEN — authorized role policy |
| S05 | COD collection and shipment reconciliation | OPEN — confirm policy |
| S06 | iCarry and waybill integration | OPEN — external contract |
| S07-S09 | English 80mm receipt, no discount/refund lines, channel badge/logo/WhatsApp | OPEN — HTML and Fresh PDF; preserve accounting and historical snapshots |
| S10 | Period and channel sales reports | OPEN |
| O01-O06 | Owner sales vs cash vs cost, paid-undelivered, low stock, period, tailor workload | OPEN |
| U01 | Friendly permission names | CODE |
| U02-U03 | Editable role recommendations, guided employee setup | OPEN |
| U04 | Do not assign to tailor without both assigned-job permissions | CODE — SQL booking and capacity calculation |
| U05 | Scoped Admin creates tailor | OPEN |
| U06-U07 | Account actions, suggested employee code | OPEN |
| U08 | Staff search/role/status | OPEN — listed-row search added |
| C01-C16 | Category/create/edit, product filters, unified product details, measurement configuration/validation, options, bulk size chart, gallery, alteration, material mapping | OPEN — collapsible product details added |
| M01-M05 | Supplier/material form, codes, search, advanced fields | OPEN — optional details and listed search added |
| M06 | One purchase row + add item | CODE |
| M07-M11 | Per-line charges, cost allocation, draft/receipt/return layout, localized errors | OPEN |
| M12 | Supplier rate display precision | CODE |
| M13-M16 | Supplier material selection, inventory sections, lot forms, count vs wastage | OPEN — collapsed actions and explicit count/wastage labels added |
| M17 | Inventory search/type/low stock filter | OPEN — listed-row search added |
| M18 | Readable usage report | OPEN |
| CU01-CU08 | Customer search, name label, optional details, country correction, history dates/status, item detail, authorized measurement reference | OPEN — history dates/status corrected |
| P01 | Sales channel at start | CODE |
| P02-P03 | Duplicate catalogue, unsaved item preview | OPEN |
| P04 | Cart page size/visibility | OPEN — retain fixed counter layout |
| P05 | Edit cart without losing measurements/method/materials, cancel preserves item | CODE |
| P06-P08 | Relevant materials, compact popup, ready-made vs tailoring delivery | OPEN |
| P09 | Clear confirmation button | CODE |
| P10-P13 | Booking/payment UX, delivery dialogs, assignment clarity, material shortages | OPEN |
| P14 | Arabic delivery label | CODE |
| T01-T05 | Hours, skills, leave UI, shared capacity, fair tie-break | OPEN |
| T06 | Tailor job-permission eligibility | CODE |
| T07-T08 | Manual assignment and reassignment | OPEN — business policy |
| J01-J07 | Tailor dashboard, stage/search, job card, measurements, stage actions, overdue, image | OPEN — friendly dashboard and listed-job search/stage filter added |
| MF01-MF10 | Consumption role, grouped material forms, readable lots, returns, labour, costing, QC queue, alteration language, post-delivery correction, errors | OPEN — collapsed consumption/return panels added |
| OR01 | Server-side order channel and payment filters | CODE |
| OR02-OR03 | Consolidated order detail, view-only vs collection | OPEN — payment-authorized item/stage and transaction history added; read-only access unchanged |
| PY01-PY03 | Invoice search/history/conflict recovery | OPEN — recovery button and transaction history added |
| CR01-CR02 | Cash register movement and closed-register recovery | OPEN |
| RC01-RC02 | Receipt rules and branding | OPEN |
| SH01-SH05 | Address, COD, iCarry status, waybill, returned/failed resolution | OPEN |
| D01 | Paid and ready handover queue | OPEN |
| SET01-SET06 | Shop profile, terminal, printer, delivery settings, calendar, alerts | OPEN |
| R01-R02 | Sales report and owner-only direct margin | OPEN |
| B01 | Backup/restore rehearsal in actual demo environment | OPEN |
| QA01 | New staff login, four roles, multiple tailors, cash opening/closing, ready-made, all channels/GCC, Arabic/English visuals, physical printer | OPEN |
## Invariants
- Existing database model, atomic posting and idempotency, historical prices/measurements, cost privacy, permission ceilings, stock lot provenance, calendar and capacity locks remain.
- Never label a production alteration as financial refund. Do not enable COD or external shipment by bypassing financial/address guards.
- Read-only/list filters apply only to loaded rows and must say so. No claim of server-wide search.
- No new features outside SRS; product activation excluded by request.
- Before demo: all critical acceptance tests pass, review actual screenshots and run an isolated client-like rehearsal. Track each subsequent commit and verified CI in this register.

## Focused POS audit
See [POS deep audit](pos-deep-audit.md) for POS-01 through POS-43; all remain OPEN until verified. Batch 04 c7f751e 5/5 CI passed; no new functional changes in this audit.

POS correction batch 01: scrollable cart, display-only item summary, new-order action, service controls, changed-price confirmation, manual material totals preserved. See POS audit for individual status. Browser refresh warning is not draft or committed-request recovery. CI pending.

POS correction batch 02: mapped-material display and searchable extras; read-only ready-made stock and aggregate oversell guard at preview/commit; no variant stock redesign. CI pending.

POS correction batch 03: isolate ready-made validation from early tailoring initialization, show quote allocation and subtotal/shipping; payment amount shortcuts and cash change. Batch 02 integration regression not yet verified fixed; see focused POS audit.

User-directed POS workflow: automatic date under cart, Confirm opens tailor and payment dialog; explicit advance/unpaid/full payment, existing booking and ledger APIs; no new tables. CI pending. Known payment rejection must continue existing invoice, never book again. Refresh recovery remains open.

## Client-approved invoice reference (2026-12-07)
See [invoice visual reference](client-invoice-visual-reference.md). User requires matching Shop, Home Visit and Website customer invoice designs. Original image saved in private Library. Receipt correction remains OPEN until actual renders and physical printing are checked.

Invoice design constraint: static RDLC files only, no runtime report manipulation or alternative rendering pipeline. See client invoice reference. Actual correction and render verification remain OPEN.

Customer country correction (user approved): existing editor dropdown, country-specific mobile/address checks, transactional country and protected ID transition, same customer ID, no order writes. Same-country Oman ID remains immutable; entering Oman requires new protected ID, leaving Oman clears it. Existing customer permissions and rowversion remain. HTTP transition and browser UI tests added; CI pending. No new tables.
