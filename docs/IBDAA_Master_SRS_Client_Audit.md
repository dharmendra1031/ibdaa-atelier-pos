# IBDAA Atelier — Master requirements & client acceptance audit

Version 1.0 · 14 December 2026

Repository edition of `IBDAA_Master_SRS_Client_Audit.docx`. The complete extracted document text is retained below, with page headers/footers removed and tables kept in fixed-width format. Audit findings are a dated evidence snapshot, not a current release certification.

Fresh baseline | Version 1.0 | 14 December 2026
Purpose: establish exactly what the software must do, how staff should operate it, and how to verify each feature
independently before approving a release. This is an internal working specification, not a declaration that the
system has passed.

Audit conclusion
RELEASE HOLD — two current-commit CI failures and an unfinished independent alteration workflow. Do not
deploy to the client on this evidence alone.

```text
 Verified item                           Result
 Development commit                      3f4be05b738f809a60838c261392e7cabe075bcd
 Build and source checks                 CI success
 Fresh database V13 SQL integrity        CI success
 Catalogue V2 SQL acceptance             CI failure
 Original image gallery integration      CI failure
 Actual current-session browser access   Read-only text of Add Product and Materials pages; not interactive UAT
 Independent alteration                  Master, draft booking, capacity and policy foundation; not final sale
                                         Order Follow-up screen with PDF/Excel; other report requirements remain
 Reports
                                         unverified or absent from this screen
```

### How to read the document

S = original SRS requirement; C = client review notes; G = GitHub evidence; U = proposed acceptance standard.
“Route present” means code exists, not that the workflow passed. Every UAT must be executed on a disposable
test database and recorded with build SHA, role, input, result and evidence.

### Document map

2. Roles & customers • 3. Catalogue & measurements • 4. Booking & scheduling • 5. Production & alteration •
6. Payments, shipping & documents • 7. Reports, settings & scope • 8. UI/UX • 9. Client scenarios • 10.
Release findings & sign-off

## 02 Roles & customer management

Requirements independent of catalogue and POS. Sources: SRS v3 §§3, 11; client review notes pp. 1–2.

### AUTH-01 Login & role access

**Required behavior:** Owner supervises all; scoped Admin only granted capabilities; Cashier operates orders; Tailor
sees assigned work only. Owner sets delegation ceiling.

**Client acceptance:** Login with each role; check visible menu and direct URL/POST access. Admin cannot grant a
permission above own ceiling. Tailor cannot read phone, address, price or payment.

**Evidence / status:** G: authenticated controllers and permission-aware navigation seen. Full delegation and cross-
user enforcement not exercised.

### CUS-01 Customer master

**Required behavior:** Search by name or partial international mobile; create/edit name, country and phone; prevent
duplicate normalized phone. Preserve order history; support Arabic-only names without duplicate display.

**Client acceptance:** Create Kuwait customer with +965; search last four digits; try duplicate in another format; edit
name and re-open old invoice; enter 300-character text and Arabic-only name.

**Evidence / status:** G: CustomersController has list/create/edit/history/measurements. C: partial search, name
length and Arabic-only name issues; retest.

### CUS-02 Country-specific fields

**Required behavior:** Kuwait address optional for customer creation, mandatory for shipping; KSA building 4 digits,
street, district, city, postal 5 digits, additional 4 digits, short address 4 letters + 4 digits. Oman national ID required.
UAE/Qatar/Bahrain full address required at creation until owner changes rule.

**Client acceptance:** Create one customer per GCC country; missing and malformed Saudi fields must block save.
Change country and verify obsolete fields are cleared or revalidated; no address bypass on shipment.

**Evidence / status:** G: controller restricts Shop/Home POS customer to Kuwait. Exact validation and all six countries
need live tests; rule conflict if owner wants GCC walk-in.

### CUS-03 Customer history & measurements

**Required behavior:** Show previous orders and measurements without modifying historical records. Reuse a
confirmed measurement snapshot only after cashier reviews values; family/member profiles require separate
confirmation.

**Client acceptance:** Book two garments for same customer; retrieve past values; change current profile and confirm
historic job card unchanged.

**Evidence / status:** G: history and measurements GET endpoints exist. Reuse/profile UI not verified; profiles are an
extension, not a v3 MUST.

## 03 Catalogue & measurement configuration

Sources: SRS pp. 4–8, 18, 27–31; client review notes; GitHub ProductsController and alteration cutover document.

### CAT-01 Category master

**Required behavior:** Maintain bilingual category names and active status. Associate only relevant products and
measurement definitions. Historical records must survive category rename or deactivation.

**Client acceptance:** Create category; reject duplicate name/code; configure one measurement; disable category;
ensure it disappears from new booking but old order is readable.

**Evidence / status:** G: category list/create/edit routes exist. Actual save and historical retention not exercised.

### CAT-02 Product master

**Required behavior:** Create products with category, unique code, English/Arabic name, KWD price, applicable
size/colour and images. Show fields relevant to chosen garment type; reject malformed inputs and impossible
combinations.

**Client acceptance:** Create one made-to-measure garment; duplicate code, zero/negative price, empty required
name, invalid file, missing mandatory options; edit an active product without damaging old orders.

**Evidence / status:** G: SaveProduct explicitly permits types 1 and 2; type 3 rejected. Local Add Product shows Ready-
made, Made-to-measure and Alteration, with Ready-made selected. Build mismatch or incomplete cutover; scope
decision required.

### CAT-03 Sizes, colours & photos

**Required behavior:** Maintain clear option names and applicable combinations; show product photos;
attach/change valid JPG/PNG/WebP; reject invalid images; preserve historical references.

**Client acceptance:** Select size/colour, view gallery, upload three valid images and one invalid file, make primary
image, re-open catalogue and test restored backup.

**Evidence / status:** G: gallery-image endpoint present; current Original image gallery integration CI failed. Local
colour dropdown has lengthy Arabic-only entries in English view; localization needs review.

### MEAS-01 Measurement master & template

**Required behavior:** Reusable measurement name, unit, input type and required/optional rule; garment-specific
templates include measurement method (e.g., flat width vs circumference), relevant diagrams and notes.

**Client acceptance:** Configure chest, waist and length; book two garments using different templates; reject out-of-
range/missing required values; verify selected unit on job card.

**Evidence / status:** G: measurement master GET/POST and category editor exist. Mapping, units, bounds and
historical snapshots need live UAT.

## 04 POS booking & delivery scheduling

Sources: SRS pp. 1–8, §§2–4, 7–8; client review notes. Distinguish channel, delivery method and destination.

### POS-01 Sales channel and customer selection

**Required behavior:** Mandatory explicit Shop (S), Home Visit (H) or Website (W). Invoice format IBD-S/H/W-#####;
no sale saved without channel. Home Visit captures visit area/address independently of shipment where required.

**Client acceptance:** Book one order per channel, inspect receipt prefix and filters; switch channels and ensure
irrelevant fields reset only with confirmation. Test home visit with pickup and visit address.

**Evidence / status:** G: Book route accepts channel and fulfillment; area/block/street/house fields present. Home-
visit-specific fields and explicit channel selection not proven.

### POS-02 Website orders & PDF import

**Required behavior:** Manual W-channel path mandatory; store external reference. SRS front section additionally
requests PDF upload to populate customer, product and measurement fields. Future auto sync separately gated.

**Client acceptance:** Import real anonymized website PDF, compare every field to original; reject wrong, corrupt and
duplicate PDF; manual W entry still works; import must not auto-post.

**Evidence / status:** G: /pos/import-website-pdf exists with size limit. Actual client PDF mapping and duplicate
reference behavior untested.

### POS-03 Order cart & confirmation

**Required behavior:** Multiple garment lines with quantity, size, colour, measurements, price and due date; accurate
subtotal, shipping and total. Confirm payment/booking once; retain cart on recoverable error; new invoice opens
without redirecting POS (U).

**Client acceptance:** Add 3 lines with distinct options; remove/edit line; test rapid double-submit, browser retry,
network failure, corrected validation. Check exactly one invoice and payment.

**Evidence / status:** G: Book accepts requestKey, quote, payment and scheduling arguments; no end-to-end
execution.

### SCH-01 Working calendar & capacity

**Required behavior:** Admin configures 10 Kuwait / 14 GCC working days initially; account for holidays, weekly off,
skill, reserved minutes and quantity. Extend only if needed; show line and order dates; confirmation reserves
atomically.

**Client acceptance:** Book two orders for same scarce tailor concurrently, then a multi-category order; no
overbooking. Cancel and verify reserved time released; inspect revised dates and explanation.

**Evidence / status:** G: delivery policy/calendar routes and schedule-only booking arguments exist. SQL catalogue
acceptance fails; capacity correctness not certified.

## 05 Production, QC & independent alteration

Sources: SRS §§4, 11.4; client review p. 1; GitHub JobCardsController and docs/alteration-master-cutover.md.

### PRD-01 Tailor master and work queue

**Required behavior:** Admin configures eligible skills, working minutes, weekly off and leave. Tailor sees only
assigned jobs, garment details/measurements/notes/deadline; no finances or customer contact.

**Client acceptance:** Create two skilled and one unskilled tailor; assign eligible staff; test mobile job view and
unauthorized direct job/photo URL.

**Evidence / status:** G: navigation has Tailors & Capacity, production; job card controller checks read permissions.
Data-scope test pending.

### PRD-02 Job lifecycle & QC

**Required behavior:** New → Received (optional) → In tailoring → Ready for QC → Ready → Handover/Shipment →
Delivered. Cashier QC can return with reason, tailor sees it and re-submits. Log actor/time/stage/reason.

**Client acceptance:** Tailor completes job, cashier rejects and enters reason, tailor sees reason and reworks; cashier
approves; attempt skip stage and other tailor access.

**Evidence / status:** G: update/quality-check routes exist; C requested stage history. Visibility, reason and transition
guards need retest.

### PRD-03 Reassignment, urgent & measurement correction

**Required behavior:** Authorized reassignment to skilled available tailor preserves agreed date or requires explicit
revised date. Release old reservation. Urgent date requires authorization; assigned tailor correction keeps original
and audit reason (U).

**Client acceptance:** Move an in-progress job to alternate; block unsuitable or overbooked tailor. Mark urgent and
then reschedule. Correct a measurement and verify original/history.

**Evidence / status:** G: reassign, change-delivery, correct-measurement, approve-urgent routes exist.
Role/transaction correctness not proven.

### ALT-01 Independent alteration service booking

**Required behavior:** Separate service list, fixed/starting price, current/target measurements and notes, eligible
tailor, calendar, confirmed date, payment, job card, QC and handover. Internal QC rework is not a customer-paid
alteration or refund.

**Client acceptance:** Create hemming/repair draft, approve variable price, confirm order with payment, assign tailor,
complete QC/delivery. Historical legacy alterations still readable. Test shared worker capacity without double-
counting.

**Evidence / status:** G: 14 draft services in cutover document; current flow saves drafts only, no final
scheduling/ledger/job-card. Delivery days unconfigured. RELEASE BLOCKER if standalone alteration is in approved
scope.

## 06 Payments, delivery & invoices

Sources: SRS §§5–6, 9–10; client review pp. 1–2; PosController.

### PAY-01 Payments and cash register

**Required behavior:** Record cash, K-Net, Tap link/reference and payment status; support partial balances as
requested. Opening, collection, refunds, expected/count and closing difference reconcile in KWD to 3 decimals.

**Client acceptance:** For 20.000 KWD order, collect 10.000 cash + 10.000 K-Net; reject 0, negative, overbalance and
insufficient tender; reload and reconcile register.

**Evidence / status:** G: collect, register and booking payment endpoints. C: insufficient tender disabled button and
zero payment error; retest.

### PAY-02 Cancellation, refund and reversal

**Required behavior:** Authorized cancellation with reason, retain financial/audit history; paid cancellation after
settlement; refund to original payment with limits; reverse wrong transaction without double collection.

**Client acceptance:** Cancel unpaid order; refund partial then cancel paid order; retry same request; confirm
financial totals and reservation release; reject cashier permission bypass.

**Evidence / status:** G: cancel and refund/reverse endpoints present; positive and negative scenario execution
pending.

### SHIP-01 Pickup, delivery and iCarry

**Required behavior:** Require QC ready. For any shipment require full address; outside Kuwait unpaid blocked unless
COD; pass exact remaining balance. Capture country rate, weight, piece count, tracking and waybill; statuses
shipped/in transit/delivered/returned/failed. Confirm provider method before coding.

**Client acceptance:** Try unpaid Saudi shipment (blocked), select COD or pay (allowed if complete), record tracking
and failed/delivered status. Test Kuwait incomplete address; print waybill; prevent duplicate shipment.

**Evidence / status:** G: record-shipment and shipment-status endpoints; actual iCarry API/status sync not verified. C:
manual only, raw JSON and 404; retest.

### INV-01 80 mm receipt & A4 invoice

**Required behavior:** SRS English 80 mm receipt: logo, channel badge/code, customer, size/colour/qty/price, totals,
method/status, QR to website if present, WhatsApp 00965 98713551 LTR. No measurements,
discount/strikethrough, refund/return policy or AI label. A4 requested by client.

**Client acceptance:** Print Shop/Home/Website receipts and A4; scan QR; check 3-decimal totals, logo/address, K-
Net reference, English receipt rules, no forbidden text; reprint old invoice unchanged.

**Evidence / status:** G: receipt and receipt-pdf routes present; C: broken A4 logo/address/ref and blank Location.
Physical printing not tested.

07 Reports, settings & scope decisions
Sources: SRS §§7–9, 12–14; client review pp. 1–2; Reports/Index.cshtml and navigation.

```text
 ID / feature             Required behavior and independent acceptance                       Current evidence
                                                                                             G: implemented view, PDF/XLSX
                          Date/status/channel/tailor; order, garment, due date and
 RPT-01 Order follow-up                                                                      links and 1,000-line cap; actual
                          overdue alert; exports match filtered rows. Test >1,000 lines.
                                                                                             export untested.
                                                                                             Not present in inspected Reports
 RPT-02 Collections /     Total, paid, balance, last payment date, method; reconcile
                                                                                             view. Confirm other routes
 outstanding              with ledger and refund.
                                                                                             before declaring globally absent.
 RPT-03 Daily sales /     Cash/card/link, refunds, net, opening, expected, counted,          Register route exists; dedicated
 closing                  difference; date and cashier.                                      report not visible.
 RPT-04 Sales by          Count unique orders, value and share; daily/weekly/monthly
                                                                                             Not in inspected Reports view.
 channel                  totals. Test 1 order with 3 lines counts once.
 RPT-05 Production by     Pieces active, finished, rework, stage and completion rate;
                                                                                             Not in inspected Reports view.
 tailor                   no double counting.
                                                                                             Order Follow-up shows alerts;
                          Approaching and overdue alerts to owner/cashier;
 RPT-06 Alerts                                                                               proactive notifications/list not
                          configurable default 2 days; paid-undelivered list.
                                                                                             proven.
                          Logo, address, phone, channel/receipt identity, KWD, Kuwait        G: settings and delivery routes;
 SET-01 Shop setup
                          time, delivery rates & holidays.                                   C: blank branding.
                          Confirmed, ready, shipped (tracking), delivered; avoid             External provider and actual
 INT-01 WhatsApp
                          duplicate notifications; provider status/error.                    message delivery not verified.
```

### Explicit scope decisions — do not silently implement or delete

SRS v3 is silent on standalone paid alterations and inventory architecture. Client review p. 2 explicitly requests
Suppliers, Materials, Purchases, Inventory, BOM and usage/cost reports. Current GitHub navigation still exposes
these. Confirm latest signed scope before retaining/removing them. Do not confuse descriptive fabric details with
stock tracking. Ready-made type is still accepted in code; confirm whether it belongs in the approved scope. Also
confirm GCC address timing, alteration lead times, price authority, shared tailor capacity and provider fees.
Automatic website integration is later-phase SHOULD; manual W entry is MUST.

08 UI/UX requirements & audit
Proposed usability standards (U), separate from signed SRS. Validate visually in desktop and mobile, English and
Arabic RTL.

```text
 Area                    Expected client experience                                    Observed issue / test
                                                                                       Local page text repeats navigation
                         Role-specific menu; grouped by daily tasks; current screen
 Navigation                                                                            (could be responsive markup); check
                         highlighted; no duplicate visible navigation.
                                                                                       visual duplication.
                                                                                       SRS p. 1 references brand theme.
                         Brand-led navy/gold or approved website palette; high
 Theme & readability                                                                   Visual colours not measured from
                         contrast, consistent labels, clear disabled states.
                                                                                       text capture.
                                                                                       Local Add Product defaults Ready-
                         Required markers, clear labels/help, sensible defaults; no
 Forms                                                                                 made with Alteration category
                         irrelevant controls; preserve input on error.
                                                                                       selected; options shown together.
                                                                                       Local English form has long Arabic
                         Searchable categories/options, photos, no oversized text;
 Catalogue selection                                                                   colour option labels; review bilingual
                         filter by relevant product type.
                                                                                       names.
                         Keyboard-first search and quantity entry; visible cart and
                                                                                       Interactive timing, focus and clicks
 POS speed               total; one confirmation; no success popup blocking next
                                                                                       not measured.
                         sale.
                                                                                       Controllers return
                         Friendly field-specific message, localized; invalid invoice
                                                                                       BadRequest/NotFound/403 in
 Errors                  and direct IDs yield readable not-found page; no raw
                                                                                       several paths. Global friendly
                         error JSON.
                                                                                       handling not inspected.
                         Desktop 1366×768, tablet 768px, phone 390px; no               No viewport screenshot or RTL
 Responsive / RTL
                         clipped actions; logical RTL, LTR phones/invoices.            interaction in current audit.
                         Use consistent user-facing date format (proposed dd-          Report date input uses yyyy-MM-dd
 Date / currency         MM-yyyy), Kuwait timezone, KWD three decimals; ISO            internally; rendered locale needs
                         input internally.                                             testing.
                         Disable duplicate submit while processing, clear error        C reports stuck Record and silent
 Processing & recovery
                         reason, retry safely; restore button after failure.           Confirm; live retest pending.
                                                                                       No measured accessibility results;
                         Visible focus, labels, keyboard navigation, meaningful
 Accessibility                                                                         test Tab, Shift+Tab, Enter and zoom
                         icon+text; status not indicated by colour alone.
                                                                                       200%.
```

### UI acceptance method

For each screen capture before/after screenshots at 3 sizes in both languages; run keyboard-only and
mouse/touch. Record steps, elapsed time, clicks, field errors and layout defects. Rate usability only after testing; do
not derive a visual score from source or text alone.

09 Client acceptance test scenarios
Execute against a backed-up disposable copy of the actual client configuration. All results below are NOT RUN in
this session.

```text
 Test ID / role           Steps (realistic data)                                  Expected outcome
                          Create scoped admin, cashier, two tailors; attempt
 UAT-01 Owner/Admin                                                               Correct menus and server-side denial.
                          grant outside scope.
                          Configure category, measurements, garment 25.000        Valid item searchable; invalid
 UAT-02 Owner/Admin
                          KWD, sizes/colours/photos.                              duplicate rejected; gallery opens.
                          Kuwait customer → 2 garments × 25.000 → pickup →        IBD-S invoice, total 50.000,
 UAT-03 Cashier Shop
                          cash 20.000.                                            outstanding 30.000, assigned dates.
                          Home Visit customer/visit area → pickup; then           IBD-H invoice, visit vs shipping
 UAT-04 Cashier Home
                          separate shipping order.                                distinct, correct charge.
                          Import anonymized real website PDF; compare fields;     Correct mapping, no duplicate; IBD-
 UAT-05 Cashier Website
                          retry duplicate; manual W order.                        W; manual fallback.
                          Saudi missing postal → correct address → partial        Invalid address blocked, unpaid
 UAT-06 Cashier GCC
                          payment → ship before/after COD or settlement.          without COD blocked, tracking saved.
 UAT-07 Concurrent        Two orders compete for last available tailor minutes;   One reservation or feasible later date;
 cashiers                 retry same request.                                     no duplicate.
                          Received → In tailoring → Ready for QC → reject with    Authorized transitions, visible reason,
 UAT-08 Tailor/Cashier
                          reason → rework → approve.                              history; no financial changes.
                          Reassign then urgent approval → change date; correct    Capacity transferred, date/history
 UAT-09 Supervisor
                          measurement as assigned tailor.                         correct, permissions enforced.
                          Cancel unpaid; partial payment refund; reversal; cash   Correct balances, release capacity, no
 UAT-10 Cashier/Owner
                          closing.                                                duplicate financial posting.
                          Independent repair service → current/target measures
                                                                                  Complete sale, not draft; no shared
 UAT-11 Alteration        → approve price → schedule → payment → QC →
                                                                                  capacity overbooking.
                          delivery.
                          Run all reports, filter channel/date/tailor, export
 UAT-12 Owner                                                                     All approved reports reconcile.
                          PDF/XLSX, compare ledger.
                          Arabic RTL, desktop/mobile; invalid ID and expired      Usable screens, safe errors, correct
 UAT-13 All roles
                          login; actual print.                                    receipt.
                          Backup, restore into isolated DB, verify                Restored data complete; no client DB
 UAT-14 Operator
                          customers/orders/images, print and book.                modified.
```

10 Findings & release sign-off
Evidence snapshot as of 14 December 2026. Findings are distinct from requirements and unexecuted test cases.

```text
 ID / severity       Confirmed finding or open risk                            Required closure
                                                                               Read failed job logs; fix root cause; rerun
 G01 / P0            Catalogue V2 SQL acceptance failed on current SHA.
                                                                               on identical SHA or replacement.
                                                                               Verify catalogue images and restored
 G02 / P0            Original image gallery integration failed.
                                                                               copies; obtain passing CI.
                     Independent alteration only draft, policy unconfigured;   Approve scope and complete UAT-11;
 G03 / P0
                     no production/payment/delivery cutover.                   preserve legacy records.
                     Current ProductsController allows types 1/2, local form   Identify deployed/local build SHA and
 G04 / P1
                     exposes type 3; local build not tied to Git SHA.          resolve approved type scope.
                     Reports screen only Order Follow-up; four requested       Confirm all report endpoints and deliver
 G05 / P1
                     report types not visible.                                 approved reports with reconciliation.
                                                                               Confirm official provider approach and
 G06 / P1            iCarry integration & WhatsApp delivery unverified.        complete sandbox tests; owner approves
                                                                               any deferral.
                     SRS/client review requests inventory-related modules,     Owner signs exact module scope; no
 G07 / P1
                     but final scope not established by primary SRS alone.     destructive migration.
                     Browser pages read-only; no actual save, role
 G08 / P1                                                                      Run all client UATs on verified test build.
                     switching, export, print or visual test performed.
```

### Release decision

No P0 open. Each approved requirement mapped to a passed UAT case; all required CI checks green; financial,
permission and backup/restore tests passed; owner approval and rollback plan recorded. Test data cleanup only
with owner approval and backup. Do not modify the production database or delete historical orders during this
audit.

### Sources & reproducibility

S: IBDAA SRS 05-12-2026.pdf (34 pages), v3 dated 1 Dec 2026; text and selected reference images reviewed. C:
IBDAA-system-review-notes.pdf (2 pages), 8–9 Dec 2026. Additional client messages and separate inventory
document were not independently retrieved for this baseline.
G:
https://github.com/dharmendra1031/ibdaa-atelier-pos/commit/3f4be05b738f809a60838c261392e7cabe075bcd
— current commit, push workflow summaries, repository tree, controllers Products, Customers, Pos, JobCards,
Reports, AlterationBooking, AlterationSettings; Views/Shared/_Navigation.cshtml; Views/Reports/Index.cshtml;
docs/alteration-master-cutover.md. Browser: localhost /products/create and /materials, read-only text. Failed job
logs not inspected; no CI rerun or source change.
