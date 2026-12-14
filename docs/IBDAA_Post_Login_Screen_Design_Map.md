# IBDAA Atelier — Post-login Screen Design Map

> 14 Dec 2026 · UX design and client acceptance baseline · source snapshot `69fc993a8a8382a98985de4d20b93f0d78d9d437` (application source unchanged from `3f4be05`). This is a documentation-only proposal, not a live redesign, visual audit score, or UAT pass.

## 1. Design goal

Owner and staff should understand each screen immediately: what it is for, what must be entered, what is automatic, and what happens after saving. One clear primary action per independent form. Keep existing security, validation, transaction boundaries, and historical data. No generic form engine, new framework, duplicate modules, or architecture rewrite. Login excluded by request.

## 2. Common form rules

- Header: plain task title and concise record context; primary action at top for lists, bottom/sticky for entry forms. Back returns to previous filtered list.
- Form order follows actual work: identity/selection → required details → conditional fields → optional details → review/save. Two columns on desktop for short related inputs; one column on phone. Long notes full width. Do not hide required fields in collapsed sections.
- Set safe defaults only: today, existing values, quantity 1, approved Kuwait country where eligible. Never guess prices, workload, approval, payment status, or promised dates. Required marker and plain help text; field error beside field, focus first invalid field, keep all entries.
- Search supports typing/Enter and useful autocomplete; never require duplicate searches. Tab/Shift+Tab logical order; Enter submits only the intended action, not midway in POS item entry. Escape closes a safe dialog without losing work silently.
- Save once per atomic task; ordinary success inline/toast, no mandatory OK. While saving disable duplicate action, show processing; restore on error; uncertain network outcome uses existing idempotency/recovery. Keep explicit authorization/confirmation for financial, cancellation, shipment, schedule and permission risk.
- Role-based menus and fields; no prices, customer phone/address, financial or cost information for tailors. Permission enforced on server, not just hidden UI.
- Suggested visual standard: brand navy/gold accents subject to website theme approval; clear dark text, one primary button, neutral secondary, danger only for destructive actions. English/Arabic RTL, phone/invoice/number LTR, KWD 3 decimals, user-facing dd-MM-yyyy; Kuwait time. Test keyboard, 1366×768, 768px, 390px and zoom 200%.
- Click accounting: count purposeful mouse/tap actions from named starting screen, separately count field focus, typed values, selections, dialog opens, confirmations, navigation, and keyboard shortcuts. The targets below are proposed core action counts, NOT measured current clicks or total physical clicks. Never remove necessary user choice to hit a target.

## 3. Navigation proposal

Owner: Dashboard | Orders | Production | Reports | Masters (Customers, Products, Categories, Measurements, Tailors, Alteration) | Settings. Cashier: New Order | Orders | Receive Payment | Cash Register | Customers | QC/Delivery as permitted. Tailor: My Jobs. Inventory/purchase/supplier/material/unit screens remain separately mapped below pending signed scope; no deletion or automatic menu change authorized. Avoid unnecessary nested menus for daily actions. Owner can drill from exception to underlying record.

## 4. Screen map — each page and form

Every entry includes source Razor view, current evidence, proposed field order and layout, controls/behaviour and click target. Create/edit variants sharing a view are explicitly identified; modal and embedded actions are in section 5. Actual fields and role-dependent branches must be verified in running software before changing code.

### S01 — Owner dashboard

**Route:** `/dashboard`  
**Source:** [Auth/Workspace.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Auth/Workspace.cshtml)

**Current finding:** Order overview, due alerts, recent orders and daily shortcuts exist; invoice links may lead to payment instead of a complete order overview.

**Proposed visual layout and field sequence:** Top: period (Today default) | Orders, Outstanding, Due today, Overdue, Ready for delivery | net collections if permitted. Middle: exception queue: invoice, customer, due, stage, assigned tailor, reason when known. Bottom: recent orders. Tailor sees My Jobs, cashier own operational tasks.

**Behaviour and acceptance:** Each KPI opens matching filtered list; row opens contextual order detail; permission-scope money and customer data.

**Core click target:** 1 KPI + 1 row; verify counts against matching records.

### S02 — Employee register

**Route:** `/users`  
**Source:** [Auth/Staff.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Auth/Staff.cshtml)

**Current finding:** Existing combined list/editor and separate create paths may obscure task.

**Proposed visual layout and field sequence:** Search name/code/mobile | role/status | Add Employee. Table: name, code, role, active, Edit, Permissions, Reset password. No large permission matrix in list.

**Behaviour and acceptance:** Open selected employee; preserve search on back.

**Core click target:** 1 Add/Edit action.

### S03 — Customer register

**Route:** `/customers`  
**Source:** [Customers/Index.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Customers/Index.cshtml)

**Current finding:** Name and Arabic name concatenated; duplicate display possible; Search button.

**Proposed visual layout and field sequence:** Search by name/partial mobile (debounce/Enter) | New Customer. Table: name in selected language, mobile, country, History, Edit; balance only if authorized and already available.

**Behaviour and acceptance:** Exact normalized mobile identifies existing record; no duplicate customer.

**Core click target:** 1 matching row/action after typing.

### S04 — New customer

**Route:** `/customers/create`  
**Source:** [Customers/Create.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Customers/Create.cshtml)

**Current finding:** Shared fields require English name; Arabic optional; multiple country-specific fields.

**Proposed visual layout and field sequence:** Country (KW default if eligible) → customer name → mobile with prefix. Other-language name and alternate phone optional. Address only when applicable/required; Save Customer.

**Behaviour and acceptance:** Arabic-only name subject to policy approval; mandatory GCC fields expand automatically; Kuwait address optional for pickup; Oman ID protected.

**Core click target:** 1 Save after entry; 2 from list.

### S05 — Edit customer

**Route:** `/customers/edit?id=…`  
**Source:** [Customers/Edit.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Customers/Edit.cshtml)

**Current finding:** Versioned shared fields; country change affects address.

**Proposed visual layout and field sequence:** Customer header | same sequence as create | saved address | optional details collapsed | Save Changes.

**Behaviour and acceptance:** Auto-fill non-sensitive fields; show masked ID only; revalidate changed country; historical orders unchanged.

**Core click target:** 1 Save; stale version recoverable.

### S06 — Customer order history

**Route:** `/customers/history?id=…`  
**Source:** [Customers/History.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Customers/History.cshtml)

**Current finding:** Invoice, dates, status; measurements require further drilldown.

**Proposed visual layout and field sequence:** Customer header | latest orders first: invoice, garment summary, due, stage, authorized balance | View order / Measurements.

**Behaviour and acceptance:** Keep customer context; no re-search.

**Core click target:** 1 click order; 1 measurement shortcut if approved.

### S07 — Past order details

**Route:** `/customers/history-order`  
**Source:** [Customers/HistoryOrder.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Customers/HistoryOrder.cshtml)

**Current finding:** Garment, qty, size, colour, measurements link.

**Proposed visual layout and field sequence:** Invoice/date/customer header | garment rows with expandable measurement snapshot | permitted invoice/production links; read-only.

**Behaviour and acceptance:** No update to historical snapshot.

**Core click target:** 1 expand selected garment.

### S08 — Historical measurements

**Route:** `/customers/measurements`  
**Source:** [Customers/Measurements.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Customers/Measurements.cshtml)

**Current finding:** Separate table: value, unit, entry unit, method.

**Proposed visual layout and field sequence:** Garment and original order date/size | readable values with units/method. Optional reuse only in compatible POS context after approval.

**Behaviour and acceptance:** Compare unit/method; no silent overwrite; history immutable.

**Core click target:** 0 to read; 1 reuse + review if approved.

### S09 — Category register

**Route:** `/categories`  
**Source:** [Catalogue/CategoryList.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Catalogue/CategoryList.cshtml)

**Current finding:** Search, Add Category, sort/status; separate Measurement Master link.

**Proposed visual layout and field sequence:** Search | Add Category | bilingual name (avoid repeated display), status, sort, measurement/product count if inexpensive, Edit.

**Behaviour and acceptance:** No compulsory visit to Measurement Master before editing.

**Core click target:** 1 Add/Edit.

### S10 — Category form

**Route:** `/categories/create; /categories/edit`  
**Source:** [Catalogue/CategoryForm.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Catalogue/CategoryForm.cshtml)

**Current finding:** Dynamic catalogue editor; searchable checkbox measurement selection exists.

**Proposed visual layout and field sequence:** Basic: EN/AR names, sort auto-next, active default. Measurements: checklist and selected count; configure individual fields only when needed. Single Save Category.

**Behaviour and acceptance:** Use shared master; keep historical measurements; no duplicate definitions.

**Core click target:** 1 Save, 1 toggle each selection.

### S11 — Product register

**Route:** `/products`  
**Source:** [Catalogue/ProductList.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Catalogue/ProductList.cshtml)

**Current finding:** Search/type/status and category column; category filter not visible in inspected view though controller accepts categoryId.

**Proposed visual layout and field sequence:** Search | Category | approved type | Active | Add Product. Rows: photo, code/name, category, price, production time when relevant, state, Edit.

**Behaviour and acceptance:** Keep filters on return; exclude retired services; verify all categories searchable.

**Core click target:** 1 Add/Edit after search.

### S12 — Product create/edit

**Route:** `/products/create; /products/edit`  
**Source:** [Catalogue/ProductForm.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Catalogue/ProductForm.cshtml)

**Current finding:** Latest JS supports types 1/2; auto code if blank, production minutes for active made-to-measure, inheritance, options/chart/photos. Old local tab had type-3 option; deployed version may differ.

**Proposed visual layout and field sequence:** Basic: Category → approved product type → EN/AR names → KWD price → production minutes when applicable → Active. Measurements: inherit category template; edit only exceptions. Sizes/colours: searchable multi-select. Size chart only if relevant. Photos: select/preview/primary. Advanced: code override (create), descriptions, discount, requirement flags. Single Save.

**Behaviour and acceptance:** No alteration fields; no mandatory field hidden; duplicate/name/price/chart/photo validation; retain inputs on error; preserve past orders. Ready-made scope requires decision.

**Core click target:** 2 Add+Save from list, plus actual option choices; eliminate repeated Add Selected per option.

### S13 — Measurement master

**Route:** `/measurement-master`  
**Source:** [Catalogue/MeasurementMaster.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Catalogue/MeasurementMaster.cshtml)

**Current finding:** Inline EN/AR name, type, Save, search already simple; no visible edit action.

**Proposed visual layout and field sequence:** Search to prevent duplicates | Add Measurement: EN name, AR name, Numeric/Text/Selection; save inline; list name/type and usage if supported.

**Behaviour and acceptance:** Clarify where selection choices configured. Protect referenced measurement definitions.

**Core click target:** 1 Save.

### S14 — Tailor capacity overview

**Route:** `/tailors`  
**Source:** [Tailors/Index.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Tailors/Index.cshtml)

**Current finding:** Date filter, shared capacity, category totals warning, tailor list.

**Proposed visual layout and field sequence:** Today default; previous/next date; available/allocated hours; category availability (not additive); tailor name, skills, free time, next available when known, Manage.

**Behaviour and acceptance:** Owner can locate capacity bottleneck without reading raw reservations; no invented capacity.

**Core click target:** 1 Manage; 1 date preset.

### S15 — Tailor configuration

**Route:** `/tailors?id=…`  
**Source:** [Tailors/Index.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Tailors/Index.cshtml)

**Current finding:** Daily hours/minutes, weekly off, leave date picker plus raw ISO textarea, category skills.

**Proposed visual layout and field sequence:** Identity read-only | hours/minutes | weekdays as chips | leave dates as removable list | searchable skills, optional minutes/piece | Save.

**Behaviour and acceptance:** Auto-fill existing values; don't guess minutes; never overbook shared staff.

**Core click target:** 1 Save; toggle each skill once.

### S16 — Sales catalogue

**Route:** `/sales-catalogue`  
**Source:** [Pos/Index.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Pos/Index.cshtml)

**Current finding:** Product grid and filters, product tile opens booking.

**Proposed visual layout and field sequence:** Optional browse page: search, category, photo/name/price; tile opens selected product in POS. New Order direct.

**Behaviour and acceptance:** No compulsory catalogue detour.

**Core click target:** 1 product click.

### S17 — Product preview

**Route:** `/pos/item?id=…`  
**Source:** [Pos/Item.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Pos/Item.cshtml)

**Current finding:** Size then Load size measurements; New Order carries product ID.

**Proposed visual layout and field sequence:** Read-only preview or direct POS item editor; changing size auto-loads suggestions; reviewed selection explicitly carried forward if supported.

**Behaviour and acceptance:** No duplicate measurement entry or lost values.

**Core click target:** 0 extra Load clicks; 1 open booking.

### S18 — New order workspace

**Route:** `/pos`  
**Source:** [Pos/Booking.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Pos/Booking.cshtml)

**Current finding:** Debounced customer/product searches, cart, delivery/payment dialog. Shop defaults in dropdown contrary to explicit-channel SRS; GCC forces website/shipping.

**Proposed visual layout and field sequence:** Top: Shop | Home Visit | Website explicit buttons. Customer search + New Customer. Left product search/category/grid; right cart with garment, qty, due, amount, edit/remove. Sticky summary: subtotal, shipping, total, earliest complete date, Payment. Mobile stacked cart summary.

**Behaviour and acceptance:** Keep origin and fulfillment distinct; GCC origin restriction requires approval. Preserve cart on error. No success OK blocking next order.

**Core click target:** Target 6 core clicks for existing customer + one garment: channel, result, product, Add, Payment, Confirm; payment method and garment choices additional.

### S19 — Order register

**Route:** `/orders`  
**Source:** [Pos/Orders.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Pos/Orders.cshtml)

**Current finding:** Search/date/stage/channel/payment filters; totals/balance; urgent/cancel actions.

**Proposed visual layout and field sequence:** Search | Today/Late/Ready/Outstanding/All | More filters. Rows: invoice, customer, channel, due, production, payment status, balance, next action, View, Invoice.

**Behaviour and acceptance:** One status language; retain filters; contextual next action; role-scoped contact/finance.

**Core click target:** 1 quick filter; 1 View/Invoice.

### S20 — Receive payment

**Route:** `/payments?invoice=…`  
**Source:** [Pos/Payment.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Pos/Payment.cshtml)

**Current finding:** Find invoice, items/history, collect and refund/reverse.

**Proposed visual layout and field sequence:** Invoice/customer + total/paid/balance. Amount prefilled balance; Full/Partial; method; cash tender/reference conditional; Record Payment. History below with authorized reversal/refund.

**Behaviour and acceptance:** No invoice retyping from order; immediately refresh balance/history; insufficient cash error keeps form.

**Core click target:** 1 open + method selection + 1 Record.

### S21 — Cash register

**Route:** `/cash-register`  
**Source:** [Pos/Register.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Pos/Register.cshtml)

**Current finding:** Opening/closing amount form already compact.

**Proposed visual layout and field sequence:** Cashier/date/session state. Open: opening cash only. Close: opening, cash in, refunds, expected, counted, difference; Close Register. Noncash separate.

**Behaviour and acceptance:** Numeric focus; discrepancy before close; approved reason/confirmation policy retained.

**Core click target:** 1 submit after amount; additional confirmation for risky close if required.

### S22 — Production / My Jobs

**Route:** `/production`  
**Source:** [JobCards/Index.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/JobCards/Index.cshtml)

**Current finding:** Stage/scope/priority filters; server/local filter branches reuse IDs; verify rendered branch.

**Proposed visual layout and field sequence:** Owner/cashier: active jobs by stage, due, tailor if supported; Tailor: My Jobs, urgent/due first, thumbnail, due, next action. Single search.

**Behaviour and acceptance:** Tailor privacy; no duplicate unsafe stage controls; Active default.

**Core click target:** 1 open job; 1 quick filter.

### S23 — Job card

**Route:** `/production/card?id=…`  
**Source:** [JobCards/Card.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/JobCards/Card.cshtml)

**Current finding:** Date change, reassignment, material info, stage action, QC, corrections, labour cost conditional.

**Proposed visual layout and field sequence:** Header invoice/item/photo/qty/due/urgent/tailor/stage. Measurements, units, colour/fabric, notes. Primary next-stage action. Other permitted actions in compact More section. Actual history timeline. Print clean job card.

**Behaviour and acceptance:** Tailor only assigned work and customer name; no price/contact/payment/cost. Show rework reason and old/new measurement audit.

**Core click target:** 1 next-stage action; 1 print.

### S24 — Shipment

**Route:** `/pos/shipment?id=…`  
**Source:** [Pos/Shipment.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Pos/Shipment.cshtml)

**Current finding:** Manual-only screen; markup says fully paid; SRS allows unpaid GCC COD exception. Reference/tracking/weight/pieces/cost/status.

**Proposed visual layout and field sequence:** Order and QC state | full address formatted | balance/COD when approved | customer charge vs courier cost | reference, tracking, weight, package count | Record shipment; status timeline.

**Behaviour and acceptance:** Disable with explicit reason for incomplete address/QC/payment; COD policy decision; actual provider vs manual clearly separate; no duplicate shipment.

**Core click target:** 1 record after fields + deliberate confirmation where needed.

### S25 — Invoice / receipt

**Route:** `/pos/receipt?id=…`  
**Source:** [Pos/Receipt.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Pos/Receipt.cshtml)

**Current finding:** A4 and 80mm links; HTML shows discount/refunded/payment history; actual RDLC print not tested.

**Proposed visual layout and field sequence:** Customer document: brand, invoice/channel, customer, items/size/colour, totals, payment state, delivery, WhatsApp, QR as SRS; actions A4, 80mm, Download/Print. Internal ledger separate.

**Behaviour and acceptance:** No measurements, discount rows, refund/return policy or AI label on 80mm customer receipt; actual document test mandatory.

**Core click target:** 1 invoice open in new tab; 1 print/download.

### S26 — Shop settings

**Route:** `/settings`  
**Source:** [Products/ShopSetup.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Products/ShopSetup.cshtml)

**Current finding:** Separate store code, receipt profile, payment method and tailor assignment forms.

**Proposed visual layout and field sequence:** Plain sections: Store identity (code, bilingual name, address, phone/email, receipt footer, preview if feasible); Payment methods (checkboxes); Assignment (auto/manual). One Save per independent section; no full-page repeated Save.

**Behaviour and acceptance:** Show changed/saved status per section. Keep server version and approved confirmations; do not create unnecessary settings tabs.

**Core click target:** 1 Save per edited section.

### S27 — Delivery & calendar

**Route:** `/settings/delivery`  
**Source:** [Products/DeliverySettings.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Products/DeliverySettings.cshtml)

**Current finding:** Per-country days/rate Save; workday checkboxes, holiday picker/add + raw textarea, alert days form.

**Proposed visual layout and field sequence:** Country table: Country | Working days | Shipping KWD | Save row. Calendar: seven working-day chips, holiday list add/remove; alert threshold field. Keep independent saves unless atomic bulk change required.

**Behaviour and acceptance:** Show 10/14 policy and client-confirmed rates only after approval/config verification; no silent bulk change; working date sample preview if feasible.

**Core click target:** 1 Save changed row; 1 calendar Save after edits; 1 alert Save.

### S28 — Reports hub and follow-up

**Route:** `/reports`  
**Source:** [Reports/Index.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Reports/Index.cshtml)

**Current finding:** Only Order Follow-up inspected; date/status/channel/tailor filters, PDF/Excel links and 1,000-row limit.

**Proposed visual layout and field sequence:** Report selector (Follow-up, Collections, Daily Sales/Closing, Sales by Channel, Production by Tailor only when implemented). Period presets, report-specific filters, totals, table, Export PDF/Excel.

**Behaviour and acceptance:** Default Today or relevant period; filter results and exports consistent; no fake unavailable report links; owner sees scoped totals.

**Core click target:** 1 report + 1 period + 1 export; Enter search.

### S29 — Alteration service register

**Route:** `/alteration-master`  
**Source:** [Alteration/Index.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Alteration/Index.cshtml)

**Current finding:** Search, code/name, fixed/from price, minutes, measurement count, status.

**Proposed visual layout and field sequence:** Search | Add service; rows show service, price type/amount, work time, measurements count, state, Edit. Separate from products.

**Behaviour and acceptance:** Do not require category/product/measurement-master mapping for standalone services.

**Core click target:** 1 Add/Edit.

### S30 — Alteration service form

**Route:** `/alteration-master/edit`  
**Source:** [Alteration/Edit.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Alteration/Edit.cshtml)

**Current finding:** Names, fixed/from price, minutes, description, inline measurements with EN/AR, unit, required/optional.

**Proposed visual layout and field sequence:** Basic: service names, Fixed/Starting from, KWD price, work minutes if known, active. Optional description. Measurement rows only if needed: name EN/AR, cm/inch, required. Single Save.

**Behaviour and acceptance:** Do not force measurements for zipper/simple repair; no assumed work minutes; no duplicate service.

**Core click target:** 1 Save; 1 Add per necessary measurement.

### S31 — Alteration draft entry

**Route:** `/alteration-booking`  
**Source:** [AlterationBooking/Index.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/AlterationBooking/Index.cshtml)

**Current finding:** Separate customer name/mobile, service dropdown+Add, draft total/Save Draft; not final sale.

**Proposed visual layout and field sequence:** Customer details as existing draft snapshots (reuse master only if approved); service search/select opens line with qty, current/target values only when configured, price/notes, Add; draft cart total; Save Draft.

**Behaviour and acceptance:** Clearly mark draft; no false booking, reservation, invoice or payment; starting price needs authorized review. Future final flow separate requirement.

**Core click target:** 1 select service + 1 Add + 1 Save Draft after entry.

### S32 — Alteration draft details

**Route:** `/alteration-booking/draft?id=…`  
**Source:** [AlterationBooking/Draft.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/AlterationBooking/Draft.cshtml)

**Current finding:** Read-only service lines/current-target measurements and New Draft.

**Proposed visual layout and field sequence:** Header DRAFT number/customer, services, qty, current/target and price, total; status Draft. New Draft. Future finalization not shown as working.

**Behaviour and acceptance:** No misleading payment/confirmed delivery status.

**Core click target:** 0 read; 1 New Draft.

### S33 — Alteration tailor capacity

**Route:** `/alteration-capacity`  
**Source:** [AlterationCapacity/Index.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/AlterationCapacity/Index.cshtml)

**Current finding:** Tailor dropdown + Configure; allocated minutes, weekly off, leave textarea, service checkboxes.

**Proposed visual layout and field sequence:** Tailor searchable list → selected staff | allocated minutes | weekly off | leave list | service skills | Save. Inactive skills clearly marked.

**Behaviour and acceptance:** Do not treat configuration as available capacity; shared physical time policy must be approved before reservation.

**Core click target:** 1 select/open + 1 Save.

### S34 — Alteration policy

**Route:** `/settings/alteration`  
**Source:** [AlterationSettings/Index.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/AlterationSettings/Index.cshtml)

**Current finding:** Separate assignment and Kuwait/GCC days, one Save; unconfigured initial state.

**Proposed visual layout and field sequence:** Auto/Manual assignment | Kuwait working days | GCC working days | Save Settings; link capacity. Clearly show Not configured until saved.

**Behaviour and acceptance:** No guessed durations; independent from tailoring; verify schedule still draft-only.

**Core click target:** 1 Save.

### S35 — Material category register

**Route:** `/material-categories`  
**Source:** [MaterialCategories/Index.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/MaterialCategories/Index.cshtml)

**Current finding:** Search/status, code/name, Edit.

**Proposed visual layout and field sequence:** Search | Active filter | New category | code, name, state, Edit.

**Behaviour and acceptance:** Only keep if latest scope approved; no repeated catalogue category creation.

**Core click target:** 1 Add/Edit.

### S36 — Material category form

**Route:** `/material-categories/edit`  
**Source:** [MaterialCategories/Edit.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/MaterialCategories/Edit.cshtml)

**Current finding:** Code/name required, Arabic optional, active; code fixed on edit.

**Proposed visual layout and field sequence:** Code → name → optional Arabic → Active → Save. Code locked after creation.

**Behaviour and acceptance:** Unique code; maintain historical usage.

**Core click target:** 1 Save.

### S37 — Material register

**Route:** `/materials`  
**Source:** [Materials/Index.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Materials/Index.cshtml)

**Current finding:** Search, category/status, base unit, tracking, threshold.

**Proposed visual layout and field sequence:** Search code/name | Category | Active | New material. Rows: name/code, category, unit, colour, tracking, status, Edit; show stock only if available and authorized.

**Behaviour and acceptance:** Separate master from inventory; no confusing stock threshold as stock.

**Core click target:** 1 Add/Edit.

### S38 — Material form

**Route:** `/materials/edit`  
**Source:** [Materials/Edit.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Materials/Edit.cshtml)

**Current finding:** Auto code, names, category, base unit, optional colour, tracking, min stock, notes, active; unit/tracking fixed after creation.

**Proposed visual layout and field sequence:** Category → name → base unit → tracking (quantity or individual fabric piece) → optional colour → min stock alert → notes collapsed → Save.

**Behaviour and acceptance:** MTR rule for individual fabric; explain immutable fields; no opening stock entry here.

**Core click target:** 1 Save.

### S39 — Unit register

**Route:** `/units`  
**Source:** [Units/Index.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Units/Index.cshtml)

**Current finding:** Search/status, code/name, decimals.

**Proposed visual layout and field sequence:** Search | New unit | code, name, decimals, status, Edit.

**Behaviour and acceptance:** No unnecessary pack conversion UI.

**Core click target:** 1 Add/Edit.

### S40 — Unit form

**Route:** `/units/edit`  
**Source:** [Units/Edit.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Units/Edit.cshtml)

**Current finding:** Code, name, Arabic, decimal places, active; code/decimals immutable.

**Proposed visual layout and field sequence:** Code → name → quantity precision (whole/decimal) → optional Arabic → active → Save. Show 1 vs 1.250 example.

**Behaviour and acceptance:** Reject invalid fractional quantities; protect history.

**Core click target:** 1 Save.

### S41 — Supplier register

**Route:** `/suppliers`  
**Source:** [Suppliers/Index.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Suppliers/Index.cshtml)

**Current finding:** Counts, search, country/type/status, activate/deactivate confirmation.

**Proposed visual layout and field sequence:** Search name/mobile/code | Country | Type | Active | New supplier. Rows name, country/city, mobile, currency, state, Edit; outstanding link only authorized.

**Behaviour and acceptance:** Retain list filters; deactivation deliberate; no deletion.

**Core click target:** 1 Add/Edit; action+confirm for status.

### S42 — Supplier form

**Route:** `/suppliers/edit`  
**Source:** [Suppliers/Edit.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Suppliers/Edit.cshtml)

**Current finding:** Auto code, name, type/country/currency/credit days, contact data; duplicate confirmation.

**Proposed visual layout and field sequence:** Name → type → country → default currency → mobile → credit days (0 due now). Optional contact/city/address/email/notes collapsed. Active default; Save.

**Behaviour and acceptance:** Currency default only from approved policy; duplicate warning only when match detected; history retained.

**Core click target:** 1 Save; extra confirmation only on possible duplicate.

### S43 — Purchase register

**Route:** `/purchases`  
**Source:** [Purchases/Index.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Purchases/Index.cshtml)

**Current finding:** Date/supplier/invoice/type/status; draft creation and supplier outstanding; pagination.

**Proposed visual layout and field sequence:** Search invoice/supplier and date/status filters where supported | New Purchase | supplier outstanding link. Rows invoice/date/supplier/total/status/View.

**Behaviour and acceptance:** Draft never represented as stock receipt. Add filters only if backed by existing safe query.

**Core click target:** 1 New/View.

### S44 — Purchase draft form

**Route:** `/purchases/edit`  
**Source:** [Purchases/Edit.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Purchases/Edit.cshtml)

**Current finding:** JS date, supplier, invoice reference, local/import, currency/rate, notes, item lines, qty/unit cost, draft save then post/cancel.

**Proposed visual layout and field sequence:** Header: supplier → date (today default) → supplier invoice → local/import; supplier currency auto-fill; FX only when non-KWD. Lines: item search → unit auto → conditional size/colour/piece → qty/length → cost → Add next row. Totals summary. Save Draft; Post Saved Draft explicit separate action.

**Behaviour and acceptance:** No inventory/ledger effect until posting; one fabric piece per line; KWD rate 1 read-only; show unsaved changes warning and prevent duplicate supplier invoice.

**Core click target:** 1 Save after entry; 1 separate Post + confirm; never combine if it weakens review.

### S45 — Opening stock

**Route:** `/inventory/opening`  
**Source:** [Purchases/Opening.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Purchases/Opening.cshtml)

**Current finding:** Item, size/colour, qty/length, total value, notes; final posting.

**Proposed visual layout and field sequence:** Item search → conditional variant → qty/length + unit → total cost KWD (not unit cost) → notes optional → preview → Save Opening Stock.

**Behaviour and acceptance:** No supplier invoice or payment; final action visible; one physical fabric piece each.

**Core click target:** 1 deliberate final Save after entry; confirmation if policy.

### S46 — Inventory receipts

**Route:** `/inventory`  
**Source:** [Purchases/Stock.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Purchases/Stock.cshtml)

**Current finding:** Received/available quantities, historical value, ledger; opening stock/purchase links.

**Proposed visual layout and field sequence:** Search item/category when supported | available qty and unit | received qty/value labeled historical | receipt drilldown. Opening Stock action separate.

**Behaviour and acceptance:** No current valuation claim from received value; no silent adjustments.

**Core click target:** 1 row drilldown.

### S47 — Supplier outstanding / payment

**Route:** `/purchases/payments`  
**Source:** [Purchases/Payments.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Purchases/Payments.cshtml)

**Current finding:** Supplier balances, posted invoices, pay/reverse, amount/method/reference.

**Proposed visual layout and field sequence:** Supplier list with total/paid/outstanding → posted invoice selection → amount prefilled outstanding → method → conditional reference → Record Payment. History/reverse authorized.

**Behaviour and acceptance:** Actual recorded settlement, not bank transfer initiated by POS; separate landed expenses; cash register constraints retained.

**Core click target:** 1 invoice + method + 1 Record; reverse requires reason and confirm.

### S48 — Product material requirements (BOM)

**Route:** `/products/material-requirements`  
**Source:** [Purchases/Requirements.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Purchases/Requirements.cshtml)

**Current finding:** Material selection and qty per garment; save upserts existing material; remove action.

**Proposed visual layout and field sequence:** Product read-only header | material search → base unit auto → qty per garment → Add/Update; rows material/unit/qty/remove. Clearly separate estimate from actual usage.

**Behaviour and acceptance:** No change historical booking; no customer-owned fabric deduction; keep only if approved scope.

**Core click target:** 1 Save per changed requirement; avoid reselecting material for update.

### S49 — Job material issue/return/waste

**Route:** `/inventory/usage`  
**Source:** [Purchases/Usage.cshtml](https://github.com/dharmendra1031/ibdaa-atelier-pos/blob/69fc993a8a8382a98985de4d20b93f0d78d9d437/src/IbdaaAtelier.Web/Views/Purchases/Usage.cshtml)

**Current finding:** Movement, receipt/source or original issue, qty, notes, Save; history.

**Proposed visual layout and field sequence:** Job reference | Take / Return / Waste choice; conditional source or original issue; available/issued balance and unit; qty; reason for waste; Save. History below.

**Behaviour and acceptance:** Waste not second deduction; return limited to issue; customer-owned fabric no shop stock entry; permitted job stages only.

**Core click target:** 1 movement + 1 Save after entries.

## 5. Embedded forms and feature maps

Each sub-form must have its own test, not merely a parent page PASS. Existing endpoints and controls are reused where practical; new behaviour is proposed, not claimed implemented.

### F01 — Add / edit employee (S02)

**Form order:** Role → name → username → code (auto only if policy permits) → initial password (create only) → active. Optional Arabic/mobile. Permission groups below only when allowed.

**Validation and behaviour:** Create role change preserves entries; Save once; role cannot grant above ceiling.

**Core click target:** 2 Add+Save, choices extra.

### F02 — Permissions (S02)

**Form order:** Read-only employee identity → grouped capabilities by daily task; show allowed ceiling; delegate controls only for eligible Admin. One Save permissions.

**Validation and behaviour:** No Select All beyond caller grantable flags; explain permission names in plain language.

**Core click target:** 1 open + 1 Save.

### F03 — Reset / deactivate (S02)

**Form order:** Show employee name/code; reset password field only for reset; deactivate impact and confirm.

**Validation and behaviour:** Never show current password; deliberate confirm; preserve history.

**Core click target:** 1 action + 1 confirm.

### F04 — POS new customer (S18)

**Form order:** Use same fields as Customer Create; modal keeps order/cart and auto-selects saved customer.

**Validation and behaviour:** No duplicate create; close on save; focus returns to product search.

**Core click target:** 1 New + 1 Save.

### F05 — POS item / measurements (S18)

**Form order:** Garment photo/name/price; quantity default 1; size and colour only when required; measurement unit/method and values; optional notes; delivery estimate; auto tailor or eligible manual selection. Add to Cart.

**Validation and behaviour:** Suggested values labeled; required fields obvious; one dialog not nested; preserve when edit; no hidden validation.

**Core click target:** 1 product + 1 Add, plus required field choices.

### F06 — Home Visit information (S18)

**Form order:** Show visit area separately from delivery address; visit address/contact/appointment only according to approved client requirement; no shipping-only dependency.

**Validation and behaviour:** Shop/Website hide visit-only fields; Home Visit pickup still records required visit info; not yet proven in current form.

**Core click target:** 0 expand clicks when Home Visit selected.

### F07 — Website PDF import (S18)

**Form order:** Website only: Import PDF → file chooser → processing → review extracted customer/order/item/measurement values and unmatched fields; manual entry stays available.

**Validation and behaviour:** Invalid/duplicate PDFs friendly; never auto-book; customer confirms imported values; original PDF test required.

**Core click target:** 1 Import + file chooser + 1 review/apply.

### F08 — Fulfillment & delivery address (S18)

**Form order:** Pickup/Delivery always visible. Pickup hides shipping address; shipping shows saved formatted address and Edit; country-specific missing fields expanded. Order notes optional.

**Validation and behaviour:** Use complete saved address by default only after visible review; avoid separate Use address if safe; no silent address change.

**Core click target:** 0 address clicks for pickup; 1 Edit only if needed.

### F09 — Checkout / payment (S18)

**Form order:** Total, due date, shipping, balance. Method buttons; full amount prefilled after selecting method, Partial / Unpaid where permitted. Cash tender and change or reference conditional. Confirm Order & Payment.

**Validation and behaviour:** One atomic final save; keep cart for retry; no extra Collect step; new-tab invoice; no success OK; explicit outstanding and payment confirmation.

**Core click target:** 1 Payment + 1 method + 1 Confirm; optional partial amount.

### F10 — Urgent order (S19)

**Form order:** Current promised date → requested new date → reason → authorized admin re-authentication → approve.

**Validation and behaviour:** Show impact/capacity; preserve original date in history; no bypass of authority.

**Core click target:** 1 Urgent + 1 Approve after fields.

### F11 — Cancel order (S19)

**Form order:** Invoice, current stage and paid/balance → reason → settlement requirement if paid → confirm cancellation.

**Validation and behaviour:** No delete or refund by accident; block incompatible stage; release reservations once.

**Core click target:** 1 Cancel + 1 Confirm after reason/settlement.

### F12 — Refund / reversal (S20)

**Form order:** Original payment/date/method/refundable amount → choose Refund amount or reverse exact payment → reason/reference → Confirm.

**Validation and behaviour:** Show new balance/ledger impact; authorization retained; no duplicate reversal.

**Core click target:** 1 action + 1 Confirm.

### F13 — Tailor stage transition (S23)

**Form order:** Current stage → one allowed next action: Receive, Start, Ready for QC.

**Validation and behaviour:** No stage dropdown with invalid transitions; update job list immediately; guard stale/duplicate.

**Core click target:** 1 next action.

### F14 — Quality check (S23)

**Form order:** Garment and measurements → Pass QC or Return for rework. Reason appears and becomes required for return; tailor sees it.

**Validation and behaviour:** Rework is production, never financial refund; history date/user; no premature delivery.

**Core click target:** 1 Pass; 1 Return after reason.

### F15 — Reassign tailor (S23)

**Form order:** Old tailor/due read-only → eligible new tailor with capacity → reason → Confirm.

**Validation and behaviour:** Show if insufficient capacity; release old/reserve new atomically; date unchanged unless approved separately.

**Core click target:** 1 Reassign + 1 Confirm.

### F16 — Revise delivery date (S23)

**Form order:** Old due → new due → reason → summary of affected order lines → Approve.

**Validation and behaviour:** Permission and calendar/capacity validation; explicit confirmation for all affected items.

**Core click target:** 1 open + 1 Approve after fields.

### F17 — Measurement correction (S23)

**Form order:** Selected measurement old value/unit → new value → reason → Save measurement.

**Validation and behaviour:** Only assigned tailor in permitted stage per approved rule; keep old/new/date/user; no hidden financial fields.

**Core click target:** 1 Edit + 1 Save.

### F18 — Labour cost (scope approval) (S23)

**Form order:** Read-only job → cost KWD → cost basis/reason → confirm cost.

**Validation and behaviour:** Restricted cost role; not wage payment; no tailoring employee sees labour price.

**Core click target:** 1 open + 1 Save after reason.

### F19 — Shipment status (S24)

**Form order:** Current status/tracking → only allowed next statuses → reason/confirmation if required → Update.

**Validation and behaviour:** Never falsely mark delivered; provider/manual source visible; returned/failed requires follow-up.

**Core click target:** 1 status selection + 1 Update.

### F20 — Country rates, calendar, alerts (S27)

**Form order:** Edit days/rate in affected country row; weekday toggles and date list; alert threshold separately.

**Validation and behaviour:** Do not force every country save for one edit; protect prior promised dates; show configured vs proposed.

**Core click target:** 1 Save per independent change.

### F21 — Payment methods / assignment (S26)

**Form order:** Checkbox payment methods; auto/manual tailor toggle as separate section.

**Validation and behaviour:** Show currently enabled methods; prevent invalid checkout configuration; save changes once per section.

**Core click target:** 1 Save each.

### F22 — Measurement selection / size chart (S10 / S12 / S13)

**Form order:** Search existing measurement checkbox → selected order; expand settings (required, unit, input type/choices, limits) where applicable. Chart grid rows sizes, columns numeric measurements.

**Validation and behaviour:** No duplicate labels/semantic field; inherit defaults, preserve manually edited values; no horizontal clipping on mobile (scroll table).

**Core click target:** 1 toggle per measurement; no per-row Save unless separate master creation.

### F23 — Size / colour / photo selection (S12)

**Form order:** Existing option multi-select and inline New only when necessary; photo preview + primary; remove/disable according to existing policy.

**Validation and behaviour:** No separate Add Selected for each existing option if safe; show selected counts; no hidden mandatory variants; server validation.

**Core click target:** 1 toggle per existing option; 1 file picker.

### F24 — Alteration service line (S31)

**Form order:** Selected service → qty default 1 → current/target pairs only configured → starting price inspection if authorized → note → Add.

**Validation and behaviour:** Fixed price locked; missing required pair blocks; no category/product mapping; draft only.

**Core click target:** 1 service + 1 Add.

### F25 — Post / cancel purchase draft (S44)

**Form order:** Saved totals/status → deliberate Post confirmation or Cancel Draft; warning when unsaved edits exist.

**Validation and behaviour:** Posting changes stock and financial records; no duplicate or silent post; cancel draft only within valid rules.

**Core click target:** 1 action + 1 confirm.

### F26 — Supplier payment reversal (S47)

**Form order:** Original entry and actual cash movement → reason → Reverse Entry.

**Validation and behaviour:** Original open register required when applicable; show revised balance; authorized only.

**Core click target:** 1 action + 1 confirm.

### F27 — Alteration measurement definition (S30)

**Form order:** Name EN/AR → unit → Required/Optional; Add/remove local row; Save parent once.

**Validation and behaviour:** No mandatory measurement for simple repair; no global dependency; retained service snapshot.

**Core click target:** 1 Add per actual field.

### F28 — Leave and skill editor (S15 / S33)

**Form order:** Date picker → add/remove date chips; searchable skills list and selected count; per-skill minutes only for tailoring where applicable.

**Validation and behaviour:** No raw YYYY-MM-DD textarea for normal users; reject duplicate dates and shared time overbooking.

**Core click target:** 1 toggle per skill, 1 Add per selected date.

## 6. Proposed wireframes (not screenshots)

### Owner dashboard

```text
[Dashboard]                          [Today ▾]
[Orders] [Outstanding] [Due today] [Overdue] [Ready]
---------------------------------------------------
Needs attention
Invoice | Customer | Due | Stage | Tailor | View
---------------------------------------------------
Recent orders                  [View all orders]
```

### Product form

```text
Add Product                               [Back]
Category *              Product type *
English name *          Arabic name *
Price (KWD) *           Production minutes (if applicable)
[✓] Active
Measurements (inherited)     [Search] [selected count]
[ ] Length   [ ] Chest   [ ] Sleeve    [Configure if needed]
Sizes / colours (only applicable options)
Photos: [Choose files] [Preview]
▸ Additional settings (optional)
                                    [Cancel] [Save Product]
```

### POS workspace

```text
New Order   [Shop] [Home Visit] [Website]
Customer [Search name / mobile] [+ New customer]
Product search / category       | Order cart
[Garment] [Garment] [Garment]    | Item Qty Due KWD Edit
[Garment] [Garment] [Garment]    | Fulfillment: Pickup / Delivery
                                | Subtotal / Shipping / Total
                                | Due date           [Payment]
```

### Tailor job card

```text
My Job: IBD-… | Garment | Due date | Priority
[Photo]  Customer name   Qty   Colour / fabric
Measurements                 Value / unit
Length                       …
Chest                        …
Instructions / rework reason
[Stage history]   [Print]       [Next allowed stage]
```

## 7. Owner approval and acceptance tracking

For EVERY S/F entry capture: actual route and role; screen screenshot before; required/optional/default/conditional fields; real current click count (including inputs and choices), proposed click count under same scenario; time to finish; errors/duplicate submit behaviour; mobile/Arabic RTL screenshot; exact SHA; pass/fail; defect and corrected screenshot. Current actual click counts, screenshots, latency, focus, visual contrast and UAT results remain NOT RUN. Do not mark implemented from this document alone.

Suggested order: first Dashboard, Customer, Product, POS, Orders, Payment, Job card and QC; then category/measurement/tailor settings; then receipt/shipping/reports; then standalone alteration once workflow approved; inventory only within approved scope. Fix existing workflow without architecture changes. CI for 3f4be05 had catalogue and gallery failures; verify latest CI separately before release.

## 8. Evidence and open decisions

- GitHub: [source snapshot](https://github.com/dharmendra1031/ibdaa-atelier-pos/commit/69fc993a8a8382a98985de4d20b93f0d78d9d437), repository tree, post-login Razor views listed above, relevant controllers, catalogue-editor.js, fresh-booking.js and purchase-draft.js. Shared layout/navigation and every JavaScript/runtime branch were not exhaustively exercised. No live visual or interactive audit, no pixel inspection, no measured clicks.
- Requirements: [Master SRS & acceptance audit](./IBDAA_Master_SRS_Client_Audit.md), based on SRS 05-12-2026 and client review 8–9 Dec. Prior local Add Product and Materials tab text read in that audit may be older than this source snapshot.
- Confirm: approved product types, material/inventory scope, GCC origin vs customer country, home visit appointment requirements, Arabic-only name policy, COD exception, alteration scheduling/price/booking finalization, receipt content, report scope. Proposed usability changes require acceptance; do not deploy directly.
- No application source, SQL, permissions, live data or deployment changed by this document.
