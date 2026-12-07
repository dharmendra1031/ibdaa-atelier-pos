# POS focused audit — 2026-12-07
Audited development c7f751e15bee096bcba59d05370c4173dc0c8cf1. CI 5/5 passed (47788152928, 47788153110, 47788153086). Source audit, not a new live browser run or physical receipt inspection. Findings OPEN unless implementation and targeted acceptance are recorded below. P0 business-policy items require reconciliation with approved SRS; do not silently change rules.
| ID | Finding | Priority / acceptance |
|---|---|---|
| POS-01 | Two cart rows per page | P1 scrollable cart, fixed checkout |
| POS-02 | Missing size/colour/measurement summary | P1 readable line details |
| POS-03 | Adding third line does not navigate to it | P1 all lines accessible |
| POS-04 | Duplicated sales channel controls | P1 single channel state |
| POS-05 | Separate sales catalogue/item preview accepts unsaved inputs | P1 one booking entry point |
| POS-06 | Products filter combines ready-made and custom | P1 distinct types |
| POS-07 | Changing customer clears cart after warning | P1 retain only when explicitly safe and approved |
| POS-08 | Cart/request recovery state is memory-only | P0 refresh/lost-response recovery without duplicate order; protect PII |
| POS-09 | No direct next-order action after booking | P1 explicit new sale after settlement or unpaid decision |
| POS-10 | Desktop booking result clipped | P1 visible invoice/status/errors |
| POS-11 | Service shows empty size/colour selectors | P1 relevant fields only |
| POS-12 | Applicable size/colour optional | P0 verify product-specific requirements, not blanket mandatory |
| POS-13 | Ready-made dialog not stock-focused | P1 show variant availability |
| POS-14 | Numeric measurement method optional | P0 policy: require only where applicable; no invented conversion |
| POS-15 | Moroccan rule depends on category label substring | P1 stable configured identity |
| POS-16 | Suggested vs entered measurement unclear | P1 show source, preserve edits |
| POS-17 | Qty shares same measurements | P1 explicit same-person/measurements rule |
| POS-18 | Edit reloads price silently | P0 changed price requires review before replacing cart line |
| POS-19 | Material endpoint returns all active materials | P1 mapped first, optional search |
| POS-20 | Quantity input clears all manual material choices | P0 preserve explicit choices; clarify total vs per-piece |
| POS-21 | Customer fabric optional fields coexist with all shop rows | P1 explicit fabric source without dropping accessories |
| POS-22 | Shortage warning only for planned material | Policy review: distinguish future procurement from reserved stock |
| POS-23 | No combined planned material total by cart | P1 combined visibility, not automatic reservation |
| POS-24 | Planned vs actual stock workflow exposed to cashier | P1 simplify planning, actual consumption stays production |
| POS-25 | Quote includes dates but not tailor | P1 show authorized assignment summary |
| POS-26 | Quote hash omits tailor identity | P0 if assignment confirmed: bind confirmed allocation or explicitly provisional |
| POS-27 | Earliest finish ties favor lower ID | P1 verify fairness rule |
| POS-28 | Ready-made shop pickup inherits country lead time | P0 verify immediate pickup policy |
| POS-29 | No stock quantity in POS product/item DTO | P0 show correct available stock, preserve commit guard |
| POS-30 | Ready-made oversell caught at commit not preview | P0 preview availability and atomic commit recheck |
| POS-31 | Shipping only included in grand total preview | P1 subtotal, shipping, total |
| POS-32 | Booking then separate payment link | P1 confirm-and-pay UX, preserve separate atomic writes |
| POS-33 | No advance/full/unpaid shortcuts | P1 explicit amount, unpaid opt-in |
| POS-34 | Cash tender default doesn't follow amount; change not previewed | P1 clear cash received and change |
| POS-35 | Register closed failure requires separate navigation | P1 authorized register open and return to same invoice |
| POS-36 | 409/403 booking freezes cart with no explicit safe recovery | P0 distinguish known rejection vs ambiguous response; lookup/retry same key |
| POS-37 | Payment unknown state held only in memory | P0 recover same request, do not double charge |
| POS-38 | Payment/booking errors raw English and generic | P1 inline bilingual errors, preserve data |
| POS-39 | Home channel can be selected with GCC customer despite SQL restriction | P1 prevent invalid choice early; server guard remains |
| POS-40 | Saved GCC address not shown for verification | P1 display authorized summary without sensitive ID |
| POS-41 | Website reference requested late in dialog | P1 show at source choice, preserve duplicate guard |
| POS-42 | Ready-made/alteration/custom mixed cart and multi-tailor acceptance gaps | QA — tests cover separate paths; add real mixed-order scenario |
| POS-43 | Full ready-made sale, home/website/GCC, register recovery and physical printing browser rehearsal | QA — not certified from existing CI |
## Evidence
- Views/FreshPos/Booking.cshtml; wwwroot/js/fresh-booking.js (cart lines 10–13, customer 31–41, materials 133–154, quantity 167, edit 230–258, quote/submit 263–281).
- Data/Fresh/FreshPosCatalogue.cs, FreshPosBooking.cs; tests/fresh-v13/pos-booking.sql (baseline, scheduling, quote, ready-made issue), product-materials.sql (all active materials), ready-made-http.py (oversell preview succeeds, commit denied).
- Views/FreshPos/Payment.cshtml; wwwroot/js/fresh-payment.js; tests/fresh-v13/pos-payment-http.py (cash/register, duplicate and overpayment guards).
- Existing browser acceptance includes measurement reload 503, cart edit/cancel, Arabic mobile, one service purchase-to-delivery, payment history. Not proof of every user journey or visual acceptance.
## Minimal correction sequence
1. Cart correctness/recovery and compact layout. 2. Product-type relevant fields and stock/measurement review. 3. Mapped material planning with explicit manual overrides. 4. Quote/assignment/fulfillment consistency. 5. Confirm-and-pay with recoverable request keys, existing ledger and receipt. 6. Full four-role acceptance, no product activation or production deployment.

## POS correction batch 01 (acceptance pending)
CODE: POS-01/03 scrollable cart, POS-02 size/colour and measurement count, POS-09 explicit new order, POS-11 irrelevant service options hidden, POS-18 explicit price-change confirmation, POS-20 manual material totals preserved. Partial POS-08 beforeunload warning only (no persistent recovery), POS-10 scrollable result. No policy changes, new tables or customer data in browser storage. Automated browser checks added for three rows, material override and next-order link. Full CI and manual visual review still required.

## POS correction batch 02 (acceptance pending)
CODE POS-19/24: mapped materials first; optional searchable extra material picker, no stock-cost disclosure. CODE POS-29/30: ready-made stock readback, cart quantity validation and aggregate stock check at preview/confirmation, actual lot deduction remains atomic. Variant-level inventory remains unsupported and explicitly blocked; POS-13 partial (stock-focused availability within existing item dialog). Browser/HTTP assertions added. No changes to fulfillment dates or product activation. Batch 01 CI not yet complete at start of this batch.

## POS correction batch 03 (acceptance pending)
Batch 01 097a4ff: 5/5 CI passed. Batch 02 04ccd16: 3/5 passed; both integration suites failed at initial tailoring booking (required measurement assertion). Source shows stock table reads before inventory installation; isolate validation in inventory helper invoked only for ready-made carts, retain commit guard. Add sanitized booking diagnostics. CODE POS-25/26/31: quote shows allocated tailor and binds identity, subtotal and shipping breakdown. CODE POS-33/34: full/half balance and change preview, no auto payment; unpaid and integrated checkout still open. Preserve approved lead-time and assignment policies. New regression assertions; CI pending. No product activation.

## POS checkout direction (user approved)
Cart auto-calculates delivery when customer, channel and applicable fulfillment details are available; changes invalidate the preview. Confirm opens existing dialog with allocated tailor per line, subtotal/shipping and explicit unpaid/cash/KNET/card choice. Booking and payment retain separate atomic APIs; known payment rejection leaves booked invoice accessible, unknown outcome retries same payment in current page. No actual external gateway charge; no persistent refresh recovery yet. Browser advance moved into popup and later balance reconciliation remains. CODE POS-25/31/32/33/34; POS-08/36/37 remain partial/open. CI pending.

## User-approved sales channel placement
Single required Shop / Home Visit / Website dropdown alongside customer search, replacing catalogue channel buttons and duplicate delivery-dialog selector. On narrow mobile widths it wraps below search. Existing values 1/2/3, quote invalidation, frozen booking payload, website reference validation and SQL invoice prefixes unchanged. POS-04 CODE; browser and HTTP acceptance updated; CI pending.

## Billing blocker diagnostics
User reports customer created but billing blocked. Live client DB/browser unavailable. Source confirms ambiguous 52504 and 52501 mapping and payment controls participating in delivery validity. Split configuration checks; expose allowlisted business errors; show missing customer/channel/cart guidance; isolate delivery validation and disable inactive payment inputs. Retain existing calendar, terminal, capacity, stock, permissions and idempotency guards. New browser regression assertions. No data or policy bypass, CI pending. Actual customer-specific blocker unconfirmed.

## Checkout autofill and invoice tab
Payment method selection defaults to full total, unpaid sets zero, 50%/Full presets and balance remain editable, external payment reference never auto-generated. A blank tab is reserved on explicit confirmation for users with receipt permission, navigates to the saved receipt after successful booking and confirmed payment (or explicit unpaid booking); failed/uncertain attempts close it, same-key retry preserved. Popup-blocked or closed tab falls back to Open invoice link. Known payment rejection shows saved-order link without auto-opening. Existing RDLC templates, schema and transactional posting unchanged. Browser assertions added; CI pending.
