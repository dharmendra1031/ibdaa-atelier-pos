# Client demo rehearsal — IBDAA Atelier (development only)
    
Baseline: aaad1c5bca650e8268d100a2bb0d2f58b73b1d0d; browser evidence:
https://github.com/dharmendra1031/ibdaa-atelier-pos/actions/runs/47779228460

## Environment gate
- Use only a dedicated isolated FreshAuth development database and local/private HTTPS. Follow tests/fresh-v13/README.md for the tested stack. The disposable CI harness is not a persistent demo installation.
- Do not use database/029_demo_seed.sql or 030_demo_media_and_details.sql: those are for the separate legacy IBDAA_TEST schema and 16-item seed.
- Do not expose FreshAuth publicly, relax its Development/Enabled gate, reuse CI credentials, or restore over client data. Use dedicated restricted SQL identities and secure local configuration.
- Confirm approved shop name, address, receipt details, business hours, holiday calendar, staff roles and tailor capacity. Use existing Owner configuration screens; no guessed settings in the real store.

## Original catalogue preparation (manual, owner-reviewed)
- The baseline has 45 imported inactive products and 191 original WebP images verified in CI; do not assume those products are active in the demo database.
- In Product Master, select a small representative approved set (suggested 3–5 garments, including made-to-measure and ready-made if approved). Review each product's bilingual identity, category, KWD price, required duration, measurements and units, applicable sizes/colours, chart/guide and actual original image files.
- Use Product activation review, then the existing confirmation and activation workflow only for approved items. Activation includes scoped category/shared-field/option/image dependencies. Never issue a bulk UPDATE or bypass verified-image, permission or validation checks. Do not guess production duration, chart values or prices.
- In cashier POS, verify each selected item is searchable, image loads, sizes/colours match, three-decimal totals are correct, measurements remain on size change; verify ready-made stock separately if applicable.
- If approval is unavailable, use clearly labelled synthetic test items only; never represent them as the client's approved catalogue. No activation or data changes are performed by this document.

## Rehearsal data (proposed; create through existing UI only in isolated demo)
- A synthetic customer named DEMO Customer A (Arabic name: عميل تجريبي أ); use a unique non-contacted test phone chosen for the isolated environment. No actual contact details, messages or real payments.
- One approved made-to-measure item, with actual approved price. Example only: 39.000 KWD total, 20.000 advance, 19.000 balance. Replace amounts with the actual chosen product price.
- A separate ready-to-deliver order and a pending order to demonstrate the dashboard; one demo tailor with approved working hours and capacity. Use only existing workflows and clearly labelled synthetic records.
- Cash demo uses an opened demo register. KNET/card references in tests are simulated external confirmations, not gateway charges. No real terminal charge.
- Take a backup of the prepared demo state, then rehearse with a separate copy and restore to that known state before the client meeting. Do not delete financial history by SQL.

## Acceptance checklist
| Screen | Required demonstration |
|---|---|
| Login | Branding, anonymous English and Arabic mobile/desktop, role sign-in |
| Owner dashboard | Real demo order counts and balances, delivery alerts |
| Customer | Kuwait creation, mobile search, no cart loss |
| POS | Approved item, original image, size/colour, exact KWD amount |
| Measurements | Applicable units/methods and saved history; no automatic conversion |
| Order | Delivery preview, confirmation, one invoice, correct assignment |
| Payment | Advance then remaining balance; duplicate prevention |
| Tailor | Assigned job, original measurements, production status |
| Calendar/delivery | Feasible date, working calendar and permission checks; show existing capabilities only |
| Quality and delivery | QC/alteration if needed; full payment and delivery handover |
| Invoice | A4/80mm bilingual rendering, final zero balance; physical print separately |
| Reports | Reconcile demo dashboard and order/payment register against actual orders; demonstrate only existing verified reports |
    
Capture desktop and Arabic RTL evidence; review screenshots manually for clipping, unreadable text, empty screens, placeholders and inconsistent labels. A successful CI run does not replace a persistent demo environment rehearsal. Client branding approval, catalogue approval, physical printers, live gateway/courier and production deployment remain separate gates. Do not claim the demo ready until the rehearsal passes.
