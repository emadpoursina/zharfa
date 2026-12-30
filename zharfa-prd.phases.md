# Phase plan: Zharfa — Release 1 (Vendor & Purchasing Analytics) and Release 2 (Pharmacy Sales Analytics)

**PRD:** ./zharfa-prd.md
**Date:** 2026-11-16 (Phase 7 revised 2026-11-29 for PRD v3.1: manager-laptop deployment; Phases 8–14 added 2026-12-18 for PRD v4.0: Release 2; Phase 10 inserted 2026-12-30 for PRD v4.1)
**MVP complete after:** Phase 7
**Release 2 complete after:** Phase 15
**Numbering:** Phase 10 (گردش کالا) was inserted on 2026-12-30, so the former Phases 10–14 are now 11–15. Specs 009 and 010 and code comments written before that date use the old numbers.

## Phase 1: Real purchase data

**Goal:** An Admin syncs real purchasing data from Mabna, and a Manager sees reconciled purchase totals on the Overview instead of demo numbers.
**Scope:**
- F1 — all
- F2 — all
- F3 — all
- F4 — all
**Exit criteria:**
- [x] Purchase invoice, purchase return, vendor, and product tables are verified on-site and recorded (confirmed, corrected, or unknown) before any formula uses them
- [x] Admin runs "Sync now" against the simulator; the Data sync page shows the job with status, duration, and row counts per table
- [x] A forced sync failure keeps the previous data, marks the run failed, and shows the error
- [x] The nightly schedule runs an incremental sync without Admin action
- [x] Overview shows net purchases, gross, returns, VAT, previous-period comparison, monthly trend, active vendors, and top 5 vendors and products for a chosen Jalali month, with the last-sync time
- [x] API purchase totals equal the direct-source query for at least one month and one filter on the simulator, and for one real month on-site
- [x] A production-mode install shows no synthetic data or Demo 1 pages; a demo-mode install labels everything as demonstration data
- [x] An attempted non-SELECT statement or a non-allowlisted table is refused by the connector before reaching the server
**Out of scope:** Vendor and purchasing report pages (Phase 2), new roles (Phase 3; Demo 1's Manager/Admin apply until then), AI over real data (Phase 4), vendor financials (Phase 6).
**Spec:** specs/003-real-purchase-data

## Phase 2: Vendor and purchasing reports

**Goal:** Managers and purchasing staff find any vendor and analyze purchases by vendor, product, category, and period, down to the documents.
**Scope:**
- F5 — part: AC1–AC2 (directory, search, profile without balance)
- F6 — all
- F7 — all
- F8 — all
**Exit criteria:**
- [x] Searching a vendor name with Arabic ي/ك finds the Persian ی/ک spelling and vice versa
- [x] A vendor profile shows net purchases, trend, top products, returns, and documents for the selected period, matching the Overview figures for that vendor
- [x] Reports by vendor, product, and category, the monthly trend, most-purchased products, returns, and transaction history all open, filter, sort, search, and paginate
- [x] Clicking a report row shows the purchase documents and lines behind it, and their sum equals the row
- [x] Comparing three vendors over six months shows all five measures per vendor; selecting six vendors is refused with the limit stated
- [x] Period comparison: presets compare with the previous Jalali month, quarter, or year; a custom range compares with the same number of days just before it
- [x] Browser-print of a report yields a readable Persian RTL page stating period and filters
**Out of scope:** Vendor balance on the profile (Phase 6), role-specific visibility (Phase 3), export and saved reports (Phase 5).
**Spec:** specs/004-vendor-purchasing-reports

## Phase 3: Permissions, audit, and data quality

**Goal:** Each user sees only what their role allows, important actions are recorded, and the Admin can see data problems before they mislead anyone.
**Scope:**
- F9 — all
- F10 — all
- F11 — all
**Exit criteria:**
- [x] Roles Admin, Management, Purchasing, and Finance exist; Admin assigns them to users
- [x] A Purchasing user calling a vendor-financial or admin API directly gets 403, and the attempt is logged
- [x] A role change takes effect on the user's next request
- [x] Sign-in, report opens, admin changes, and permission changes appear in the audit log, filterable by user, action, and date, with no secrets or result rows
- [x] After a sync with seeded bad records in the simulator, Data quality lists each issue type with count, examples, and affected reports
- [x] A report that depends on flagged records shows a data-quality notice
**Out of scope:** Export and AI audit events (added by Phases 4–5 when those actions exist), Sales/Warehouse/Viewer roles (Releases 2–3).
**Spec:** specs/005-permissions-audit-quality

## Phase 4: Local AI over purchasing

**Goal:** A Manager asks purchasing questions in Persian and gets cited answers from a model running on the company's own server.
**Scope:**
- F12 — all
- F13 — all
**Exit criteria:**
- [x] The local model provider answers through the existing provider interface and is the default
- [ ] The benchmark runs the fixed Persian purchasing question set on two to three candidate models and records accuracy and response time; the default model is chosen from it *(not run: the laptop uses the cloud provider since v3.1; run before any local-model server install)*
- [ ] On the 20-question Persian test set, every answer is correct and states period, filters, and source metric, or says "data unavailable" *(no recorded run; rerun on the cloud provider with Phase 14's sales set)*
- [x] A Purchasing user asking about vendor balances gets no financial figures
- [x] Enabling the cloud provider requires an owner-approval note, and a captured request shows only aggregated results
- [x] With the AI provider stopped, the assistant reports it and dashboards still work
- [x] AI questions appear in the audit log; provider keys never appear in the frontend bundle, API responses, or logs
**Out of scope:** Tables and charts in answers and saving them (Phase 5), sales and inventory questions (Releases 2–3).
**Spec:** specs/006-local-ai-purchasing

## Phase 5: AI reports, saved reports, and Excel export

**Goal:** Users turn questions into tables and charts, save any report for later, and take report tables into Excel.
**Scope:**
- F14 — all
- F15 — all
- F16 — all
**Exit criteria:**
- [x] "Compare the top 10 purchased products over the last six months" returns a table and a chart, each labeled with period, filters, and metrics, matching the purchasing reports
- [x] A generated report and a standard report can be saved, then reopened on current data
- [x] A saved report whose permission was removed is refused with a reason
- [x] Export of a filtered report produces an .xlsx with Persian headers, RTL sheet, period, filters, export time, and last-sync time
- [x] An export is audit-logged; a user without export permission gets 403
**Out of scope:** Vendor financial exports beyond the permission rules (Phase 6 adds the data), scheduled or emailed reports.
**Spec:** specs/007-ai-reports-export

## Phase 6: Vendor financials

**Goal:** Finance and Management see what the company owes each vendor, its payments, and purchases vs payments, reconciled with Mabna.
**Scope:**
- F17 — all
- F5 — part: AC3 (vendor balance on the profile)
**Exit criteria:**
- [ ] Vendor balance, payable cheque, and payment source tables are verified on-site before any formula uses them, and the balance formula is confirmed by accounting *(moved to the Phase 8 visit)*
- [x] Financials show balance, outstanding payments, payment history, and purchases vs payments per vendor for a chosen period
- [ ] Vendor balance totals equal the direct-source query on the simulator and for one real month on-site *(simulator passes; the real month moves to the Phase 8 visit)*
- [x] A figure whose source is unverified shows "data unavailable"
- [x] Purchasing users cannot see financials in pages, exports, saved reports, or AI answers
**Out of scope:** Customer receivables and cash received (Release 2), profitability and inventory valuation (Releases 2–3).
**Spec:** specs/008-vendor-financials

## Phase 7: Go-live on the manager's laptop

**Goal:** The manager uses Zharfa on their own laptop anywhere, refreshes the local data on the company LAN about once a month, and the real-data reconciliation is signed off.
**Scope:**
- F18 — all
- F1 — part: AC6–AC7 (unreachable-Mabna message, stale-data notice)
**Exit criteria:**
- [x] Following the README on the manager's Windows laptop starts database, API, frontend, and proxy with Docker Desktop and serves them on localhost only
- [x] No Zharfa port accepts a connection from another machine, on the company LAN or elsewhere
- [x] On the company LAN (wired), the first full load and a later "Sync now" complete from Mabna; off the LAN, Sync now fails with the "company network not reachable" message and keeps the data, and every report still opens
- [x] The nightly schedule is disabled; with the last sync set older than 35 days, every page shows the stale-data notice
- [x] A backup is taken before each sync and on demand, and a restore to a clean install is tested once
- [ ] Purchase totals (F2) and vendor balances (F17) reconcile with Mabna for three sample months on real data (months not reconciled at go-live carry over to Phase 15) *(F2: one month passes)*
- [x] The desktop shell on the laptop, off the company network, signs in and runs Journey 1 end to end (AI answers when the laptop has internet)
- [x] Go-live checklist signed: owner accepts real data on the laptop protected by the Zharfa sign-in only; owner approval for the cloud AI recorded, aggregates only; secrets only in the laptop's server env; manager and Admin accounts only; timed vendor report under 1 minute
**Out of scope:** Disk or database encryption (owner-accepted risk), a company LAN server install, other users or office PCs, automatic or scheduled syncs, remote or VPN access, Release 2 work.
**Spec:** specs/009-laptop-go-live

## Phase 8: Real sales data

**Goal:** The manager sees verified net sales next to purchases on the Overview, synced from Mabna by the same safe sync.
**Scope:**
- F34 — all
- F35 — part: AC1, AC4 and AC5 for net sales
- F19 — part: AC1 (sales on the Overview)
**Exit criteria:**
- [x] Every Release 2 source item (sales invoice, sales return, sales line, pharmacy, sales representative, receivable document, receivable cheque) has a candidate mapping from the 2026-11 schema capture, and the simulator holds synthetic data for each of those tables
- [x] Admin runs "Sync now" against the simulator; the Data sync page shows row counts for every Release 2 table, and a forced failure keeps the previous data of every table
- [x] Overview shows net sales, previous-period comparison, monthly sales trend, active pharmacies, and top 5 pharmacies and products for a chosen Jalali month; a figure whose source item is unverified shows "data unavailable"
- [x] API net sales equal the direct-source query for at least one month and one filter on the simulator
- [x] A full sync at the simulator's full sales volume meets the §8 sync-duration target
- [x] After a sync with seeded bad sales records, Data quality lists the Release 2 issue types with counts and examples
- [x] A non-allowlisted table or a `HOST_ID()`-filtered view is refused by the connector before reaching the server *(proven by the guard suites: MabnaConnectorRefusalTests, MabnaSqlGuardTests and SourceMapGuardTests refuse the Release 2 tables, non-SELECT statements and host-filtered views with zero connection opens — quickstart Flow 2's proving test, passing; the simulator end-to-end flows and the full-volume benchmark stay with the tester/developer)*
- [ ] On the same visit, the Release 1 items still open are verified: the Phase 6 payables source items and the accounting-confirmed balance formula (checklist §7.8), with vendor balances reconciling for one real month, and checklist §7.7
- [ ] On-site visit: every Release 2 source item is recorded as confirmed, corrected, or unknown (logical names only in the repo); accounting answers the F35 open questions (VAT, discounts, return month, cash-received states, due date); net sales reconcile for one real month on a production-mode install against live Mabna
**Out of scope:** Sales report pages (Phase 9), pharmacy pages (Phase 11), receivables figures and the Sales role (Phase 12), the laptop update (Phase 15).
**Spec:** specs/010-real-sales-data

## Phase 9: Sales reports

**Goal:** The manager analyzes sales by product, pharmacy, representative, and category, down to the documents.
**Scope:**
- F19 — part: AC2–AC5
**Exit criteria:**
- [ ] Reports by product, pharmacy, representative, and category, the monthly trend, most- and least-sold products, returns, and transaction history all open, filter (including pharmacy and representative), sort, search, and paginate
- [ ] Clicking a sales report row shows the sales documents and lines behind it, and their sum equals the row
- [ ] Report totals for a month equal the Phase 8 Overview net sales for that month
- [ ] A sales report can be saved and reopened on current data, and exported to .xlsx with Persian headers, period, filters, and last-sync time
- [ ] Browser-print of a sales report yields a readable Persian RTL page stating period and filters
**Out of scope:** Pharmacy profiles and segments (Phase 11), receivables and collections (Phase 12), stock and product movement (Phase 10).
**Spec:** none

## Phase 10: Product stock and movement (گردش کالا)

**Goal:** The manager picks a product and sees its stock as of the last sync and every movement behind it, without opening Mabna.
**Precondition:** Met 2026-12-30: the manager accepts stock as of the last sync. Live stock is not part of this phase; Zharfa never reads Mabna per request.
**Scope:**
- F37 — all
**Exit criteria:**
- [x] The manager's Mabna screens (product stock and گردش کالا) are recorded as the reference in F37: columns, filters, and default period, with no real data in the repo
- [ ] Every stock source item (stock document, stock line, operation type and its direction, warehouse, opening stock, sale price, consumer price) is recorded as confirmed, corrected, or unknown against live Mabna (logical names only in the repo); a figure whose item is unverified shows "data unavailable"
- [ ] The simulator holds synthetic data for every stock operation type; "Sync now" shows row counts for the stock tables, and a forced failure keeps the previous data of every table
- [ ] Searching a product by name or code, with ی/ک variants equal, opens گردش کالا for it directly, with product details and physical stock per batch and in total, labeled "as of last sync" with the sync time
- [ ] گردش کالا lists the product's movements with every column of the F37 reference screen, ordered by execution date with a running balance, opens on the current fiscal year, and filters by Jalali period, batch, and operation type
- [ ] Opening balance plus in minus out equals the closing balance for every filter by period and batch, and the closing balance at the last sync equals the stock shown
- [ ] Stock and movements equal the direct-source query for at least three products on the simulator and three real products on live Mabna, and the manager's Mabna screen shows the same figures for the real ones at the same date
- [ ] The report can be saved, exported to .xlsx, and printed in Persian RTL; each states the period, filters, and last-sync time
- [ ] Each movement shows the sale price and consumer price recorded on its stock line, equal to live Mabna for the three real products; an unverified price shows "data unavailable"
- [ ] With the sales-report permission, a link on the product page opens the Phase 9 sales transaction history filtered to that product and period; without it, the link is absent and the sales API returns 403
- [ ] No cost, stock value, or profit appears on the page, its export, or its print
- [ ] A user without the product-movement permission gets 403, and the attempt is logged
- [ ] A full sync with the stock tables at real volume meets the §8 sync-duration target
**Out of scope:** Live stock, stock after open orders (موجودی نهایی), current list prices, the other tabs of the Mabna screen (price, status, bonus and credit-term changes, unfinalized orders, commission), stock valuation and costing, expiry and low-stock alerts, a stock list across all products, transfer and adjustment reports (Release 3), AI questions over stock and movement (Release 3).
**Spec:** none

## Phase 11: Pharmacy analysis

**Goal:** The manager finds any pharmacy, sees how it buys from the company, and spots top, declining, and inactive pharmacies.
**Scope:**
- F20 — part: AC1, AC2, AC4–AC6 (directory, profile without receivables, tiers, activity, lists)
**Exit criteria:**
- [ ] Searching a pharmacy name with Arabic ي/ك finds the Persian ی/ک spelling and vice versa
- [ ] A pharmacy profile shows net purchases from the company, trend, top products, returns, documents, representative, tier, and activity status, matching the sales reports for that pharmacy
- [ ] On seeded data, pharmacies fall into top 20% / next 30% / rest by net sales, and changing the percentages in Settings changes the tiers
- [ ] Seeded pharmacies are flagged declining (last 3 months at least 30% below the 3 before) and inactive (no invoice in 90 days) as defined, and changing the thresholds changes the flags
- [ ] The top, declining, and inactive lists open, filter, and drill to the pharmacy profile
**Out of scope:** Balance, aging, and payment history on the profile (Phase 12).
**Spec:** none

## Phase 12: Sales financials and the Sales role

**Goal:** The manager sees what pharmacies owe, how old it is, what was collected, and sales vs collections, reconciled with Mabna; the Sales role is ready for later users.
**Scope:**
- F21 — all
- F20 — part: AC3 (receivables on the pharmacy profile)
- F35 — part: AC2, AC3 and AC5 for receivables balance and cash received
- F24 — all
**Exit criteria:**
- [ ] Before any receivables figure is shown on real data, the receivables and cash-received source items are confirmed or corrected on-site and accounting has confirmed both formulas (recorded with logical names only)
- [ ] Receivables show balance per pharmacy and in total, aging in 0–30 / 31–60 / 61–90 / 90+ days with the aging basis stated, cash received by instrument type, payment history, and sales vs collections by month, pharmacy, and representative
- [ ] Receivables balance and cash received equal the direct-source query on the simulator for at least one month and one filter
- [ ] A figure whose source item is unverified shows "data unavailable"
- [ ] The pharmacy profile shows balance, aging, and payment history only for roles with the receivables permission
- [ ] A Sales user calling a purchasing, vendor-financial, cross-domain, or admin API gets 403, and the attempt is logged; a Purchasing user calling a Release 2 API gets 403
- [ ] The `Sales` role exists with no user assigned after a fresh install and after an upgrade
**Out of scope:** Purchasing-vs-sales reports (Phase 13), AI over sales (Phase 14), real-month reconciliation on the laptop (Phase 15).
**Spec:** none

## Phase 13: Purchasing vs sales

**Goal:** The manager compares what the company buys with what it sells, per product, without mistaking a price gap for profit.
**Scope:**
- F22 — all
- F35 — part: AC6
**Exit criteria:**
- [ ] For a chosen period, the per-product report shows purchased and sold quantity and net amount, and average purchase and selling unit price; its totals equal the purchasing report and the sales report for the same period
- [ ] The monthly purchasing-vs-sales trend filters by product and category
- [ ] Products that appear only in purchases or only in sales are listed separately, not dropped
- [ ] The page, its export, and its print each state that the price comparison is not profit and excludes inventory costing
- [ ] A user without both the purchasing-report and the sales-report permission gets 403
**Out of scope:** Margin or profitability with a costing method (Release 3), AI questions over this report (Phase 14).
**Spec:** none

## Phase 14: AI over sales

**Goal:** The manager asks sales, pharmacy, receivables, and purchasing-vs-sales questions in Persian and gets cited answers.
**Scope:**
- F23 — all
**Exit criteria:**
- [ ] On the 20-question Persian sales and cross-domain test set, every answer is correct and states period, filters, and source metric, or says "data unavailable"
- [ ] "Which top-tier pharmacies bought less this quarter than last?" returns a table and chart that match the pharmacy reports, and the result can be saved and reopened
- [ ] A Sales user asking about purchases or vendor balances gets no such figures; a Purchasing user asking about sales or receivables gets none
- [ ] A captured cloud request carries only aggregates: pharmacy names may appear; representative names, invoice rows, cheque numbers, and contact details do not
- [ ] With an owner approval recorded before v4.0, sales questions on the cloud provider are refused until a new approval note covering sales data is recorded; purchasing questions keep working
- [ ] Release 2 AI questions appear in the audit log
**Out of scope:** AI pattern detection (F31), inventory questions (Release 3).
**Spec:** none

## Phase 15: Release 2 on the manager's laptop

**Goal:** The manager updates the laptop from a link, loads the sales data on the company LAN, and Release 2 is signed off on real data.
**Scope:**
- F36 — all
**Exit criteria:**
- [ ] Upgrading a copy of the Release 1 install (restored real dump) to the Release 2 bundle on the development machine succeeds, and Release 1 reports show the same figures before and after
- [ ] The manager installs the bundle from the update link on the laptop; `state/update-status.json` reports success, or a forced unhealthy start rolls back with Release 1 intact
- [ ] On the company LAN, the first "Sync now" after the update loads every Release 2 table within the §8 target, and off the LAN every Release 2 report opens from the local copy
- [ ] Net sales, receivables balance, and cash received reconcile with Mabna for three real months
- [ ] Stock and movements (F37) match Mabna for three real products after the first sync on the laptop
- [ ] Purchase totals (F2) and vendor balances (F17) reconcile for the Release 1 sample months still outstanding from Phase 7
- [ ] Release 2 go-live checklist signed: owner accepts sales, pharmacy, receivables, and stock-movement data on the laptop under the Zharfa sign-in only; the Admin records on the laptop, during this visit, the owner's cloud-AI approval covering sales aggregates (sales AI stays off until then); `Sales` role unassigned; timed pharmacy sales and receivables view under 1 minute
**Out of scope:** Other users or office PCs, a company LAN server install, Release 3 work.
**Spec:** none

## Deferred

| Item | Reason |
|------|--------|
| F25 Inventory analysis | Release 3, except stock quantity per product (F37, Phase 10); batch, warehouse, and costing data unverified |
| F26 Warehouse operations | Release 3, except movement history per product (F37, Phase 10) |
| F27 Inventory risk | Release 3; expiry data unverified |
| F28 Full cross-domain reports | Release 3; needs all three domains |
| F29 AI agent — warehouse and full cross-domain | Release 3 |
| F30 Warehouse and Viewer roles | Release 3 |
| F31 AI pattern detection | Future; needs validated history across domains |
| F32 Remote access | Future; Release 1 is LAN-only by decision, needs MFA and security design |
| F33 Mobile/PWA, English UI, Platform Assistant | Future vision carried from PRD v1.1 |
