# Client-approved customer invoice visual reference
User directive, 2026-12-07: reproduce the supplied image as closely as possible ("same to same") for customer invoices. Do not redesign.
Original image saved privately in ChatGPT Library as **IBDAA Atelier - Client Invoice Reference.webp** (original attachment 1000052111.jpg; actual WebP). SHA-256 of mounted original: e2a76b13c805ffc32078ed0cecf2db487bc97f30b88a031d411b31f68b847835. Original image is not embedded in this repository.
## Common design
- Use the existing English 80 mm receipt requirement; match reference composition, spacing, type hierarchy, logo/monogram and rules. Channel tint for color/PDF, legible monochrome thermal equivalent.
- Top centered IA monogram, IBDAA ATELIER, Mariam Commercial Center, 4th Floor / Mubarakiya Souq, Kuwait.
- Full-width channel label; invoice no., date/time in Kuwait, channel and channel-specific metadata; then customer and phone separated by dashed lines.
- Item columns Item | Size | Qty | Price | Total; name bold, colour on second line if applicable, long names wrap. Monetary amounts three decimals, total with KD.
- Subtotal, applicable shipping, prominent TOTAL, payment method and boxed payment status; reflect actual committed ledger, not sample values. Never invent a gateway or payment confirmation.
- Center functional website QR for ibdaaatelier.com, text "ibdaaatelier.com", "Scan to visit our website", dashed line, "WhatsApp 00965 98713551", "Home delivery • Delivery to GCC countries", "Thank you for choosing IBDAA Atelier".
## Channel variations
| Field | SHOP | HOME VISIT | WEBSITE |
|---|---|---|---|
| Header | pale blue gray | pale rose | pale cream |
| Channel strip | navy / white | burgundy / white, diagonal texture | gold / dark text, outlined |
| Invoice prefix | IBD-S- | IBD-H- | IBD-W- |
| Metadata | Location, Cashier | Area, Tailor | Cashier (reference says Online) |
| Total panel | pale blue gray | pale rose | pale cream |
| Payment illustration | Cash / Paid | KNET link / Paid | Online (Tap), supported instrument text / Pending |
| Shipping illustration | absent | absent | Free |
Actual names, dates, prices, location/area, assignments, payment and shipping must come from authorized invoice data/snapshots; never hardcode illustrative customer records or mark payment Paid unless ledger supports it. Multiple assigned tailors, partial payment, and unavailable metadata need faithful layout handling without making up data. Do not print internal material/labour costs, measurement details or separate discount/refund ledger lines on the customer invoice. Keep financial accounting intact. Do not introduce new database tables solely for styling.
## Acceptance (OPEN)
Match three channel renders against original image, verify QR scan, page width, line wrapping, payment/status/shipping, no clipping and correct historical snapshot. Check HTML preview and actual RDLC output, PDF and physical 80mm print separately. Do not claim exact color on monochrome thermal hardware. Use original logo asset if available; do not use screenshot as a static invoice or reproduce sample customer data. This commit records reference only; implementation and visual verification pending.

## Mandatory implementation constraint (user, 2026-12-07)
Invoice design corrections must be made directly in the static RDLC report definition, primarily `src/IbdaaAtelier.Web/Reports/Invoice80mm.rdlc` (existing A4 template only where its scope requires a corresponding correction). Define layout, channel-dependent visibility/colors/text expressions, tablix, font, borders, embedded logo/website QR and page dimensions in RDLC itself. Normal RDLC field binding and native expressions are allowed; no runtime XML editing, dynamic template generation, runtime layout/style rewriting, HTML-to-PDF workaround, duplicate rendering engine or new report framework. Preserve existing renderer, data contract, financial calculations and printing flow. If the existing dataset lacks a required field, report the gap separately instead of inventing data or silently modifying runtime code. No new tables or unnecessary templates. This is a design constraint, not a completed visual correction.

## Static 80mm implementation (CODE; acceptance pending)
Existing Invoice80mm.rdlc replaced with channel-themed English layout, native RDLC expressions, five item columns, reference-derived monogram and embedded website QR, customer/contact and settlement summary. Existing XSD, renderer, SQL and A4 unchanged. Channel derived from committed invoice prefix, unknown prefix remains unknown. Missing dataset fields: cashier/location/area/tailor and separate size/colour identities; cannot faithfully reproduce these without a data contract change. Fresh single untyped size/colour value is printed under item rather than guessed. Shipping is derived from existing delivery charge line. Net subtotal avoids separate discount disclosure; outstanding displayed for payment reconciliation. Original image cropped monogram, not original vector asset. Native tests updated for approved 80mm spec while retaining A4 checks; Windows smoke renders all channels. No visual/physical acceptance claimed.

## Dataset correction (CODE; acceptance pending)
Additive XSD header fields and typed size/colour/line-kind columns. Existing scoped FreshCustomerReceipt query returns sales channel, cashier, recorded delivery area and distinct assigned tailor names. Location uses configured receipt address; names are current staff records, not new historical snapshots. Home visit with shop pickup may not have saved visit area: leave blank rather than infer. Actual payment methods come from posted payment entries; no invented Tap or KNET link. Net subtotal and shipping from mapped monetary values; no string parsing of size/colour or product-name-based synthetic row detection in 80mm RDLC. Legacy mapping remains compatible; A4 and renderer unchanged. Added three-channel dataset assertions. No schema-table changes, no runtime RDLC rewriting. CI and visual acceptance pending.
