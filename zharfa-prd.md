# Product Requirements Document: Zharfa

**Version:** 4.1
**Date:** 2026-12-30 (v4.0: 2026-12-18; v3.3: 2026-12-10; v3.2: 2026-12-10; v3.1: 2026-11-29; v3.0: 2026-11-16)
**Status:** Governing — confirmed in discovery 2026-11-16 (Release 1) and 2026-12-18 (Release 2); Releases 1–2 detailed, Release 3 outlined
**Author:** PRD Writer Agent, based on discovery with Emad Poursina
**Supersedes:** [`docs/prd-archive/PRD-v1.1.md`](docs/prd-archive/PRD-v1.1.md) (vision reference) and [`docs/prd-archive/zharfa-demo1-prd.md`](docs/prd-archive/zharfa-demo1-prd.md) v2.0 (Demo 1 history)
**Product direction from:** [`docs/prd-archive/prd-direction-three-releases.md`](docs/prd-archive/prd-direction-three-releases.md) ("Approved Project Direction"), reconciled with Demo 1 and spec 002 findings
**Phase plan:** [`zharfa-prd.phases.md`](./zharfa-prd.phases.md) (Release 1: Phases 1–7; Release 2: Phases 8–15)
**v3.1 change (2026-11-29):** Release 1 no longer deploys to a company LAN server. It runs on the manager's Windows laptop with a local copy of the data. The manager refreshes that copy with "Sync now" while on the company LAN (about monthly), then uses Zharfa off-site, disconnected from Mabna. The owner accepts that real data leaves the site on this laptop, protected by the Zharfa sign-in only. The manager is the only live user, and the AI uses the cloud provider with aggregates only. Affected: F1, F12, F18, §4, §8, §9, §11, §12, §13 and Phase 7.
**v3.2 change (2026-12-10):** By owner decision, real data may also be used on development machines. A developer may restore a dump of the real install into a local development stack (`make load-real`) to build and test against it. That stack runs in `demo` mode with `ASPNETCORE_ENVIRONMENT=Development`, which skips the data-mode mismatch check. Data integrity in development is not a goal. Real data still never reaches the repo, and production installs keep the full data-mode gate. Affected: F3, §9, R7, A2.
**v3.3 change (2026-12-10):** The Admin may configure both AI providers from Settings → AI instead of only through the install's `.env`: name, endpoint, API type (OpenAI-compatible chat completions only in Release 1), model and reasoning effort, plus save, replace, test and delete of the cloud provider's key. Saved keys live in an encrypted key file in a server-only volume, outside the database and its backups, and are never returned to any client; `.env` values stay the fallback. Changing the cloud provider's name or endpoint withdraws the owner approval and turns the cloud provider off until a new approval note is recorded. Affected: F12, §8.
**v4.0 change (2026-12-18):** Release 1 is live on the manager's laptop (go-live checklist signed, restore tested; record in `specs/009-laptop-go-live/spec.md`). Two Release 1 items stay open and move into Release 2: the vendor-financials on-site verification (payables sources and the accounting-confirmed balance formula), which runs on the Phase 8 visit, so the laptop shows "data unavailable" for vendor financials until then; and the outstanding real-data reconciliation months (F2, F17), which move to the Release 2 delivery (F36). Release 2 — Pharmacy Sales Analytics — is now detailed with EARS criteria (F19–F24) plus three new features: sales-data sync and source verification (F34), sales metric definitions and reconciliation (F35), and delivery to the laptop by update link (F36). Release 2 runs on the same laptop install for the same users. It is built and tested on the development machine, and the manager installs it with `zharfa.ps1 update`. Release 2 sources are mapped as candidates from the 2026-11 schema capture, and one early on-site visit verifies them before the receivables phase. The `Sales` role is seeded with no users. The cloud AI covers sales with aggregates only, after a new owner approval. Affected: §1–§8, §11–§13 and the phase plan (Phases 8–14).
**v4.1 change (2026-12-30):** At the manager's request, one warehouse report moves forward from Release 3 into Release 2: stock and movement history (گردش کالا) for a chosen product, as of the last sync, with sale and consumer prices per movement but no cost or stock value (F37). It is the new Phase 10, right after the sales reports; the former Phases 10–14 become 11–15. The rest of F25–F31 stays in Release 3. Affected: F24, F25, F26, F36, §6, §7, §8, §9, §11, §12, §13.

---

## 1. Executive Summary

Zharfa is a self-hosted, Persian (RTL) business-intelligence and AI reporting application for a pharmaceutical distribution company. It reads the company's operational system, سیستم جامع شرکت مبنا (Mabna), through a read-only connection, copies the needed data into its own reporting database, and presents it as dashboards, reports, and answers from one central AI agent. It never writes to Mabna or replaces it. The product ships as three independently usable releases on one shared foundation: **Release 1 — Vendor & Purchasing Analytics**, Release 2 — Pharmacy Sales Analytics, and Release 3 — Warehouse & Inventory Analytics. Demo 1 (accepted by the company) proved the stack on synthetic data; Release 1 is the first release built on real company data and is live on the manager's laptop. Release 2 adds sales, pharmacy customers, receivables and collections, purchasing-vs-sales comparisons, and AI over that data to the same install (v4.0).

## 2. Business Model

| Element | Detail |
|---------|--------|
| **Who** | Management, purchasing staff, and finance staff of one pharmaceutical distribution company, working on Windows PCs. Releases 1 and 2 serve the manager alone, on their own laptop; one administrator (the developer) installs and maintains it |
| **Problem** | Purchasing, vendor, sales, and inventory information sits in Mabna and is hard to combine and analyze. Answers need manually prepared reports, and cross-department questions (what we buy vs what we sell vs what we hold) cannot be answered quickly |
| **Solution** | A read-only analytics layer around Mabna: a periodically synced local reporting database, reconciled metric definitions, Persian dashboards and reports, export, and a central AI agent that answers questions only from approved metrics and cites its period, filters, and source |
| **Name** | Zharfa (PRDs before v3.0 used the working name "Pharmacy Analytics") |
| **Business model** | Internal tool for one company; self-hosted, no licensing or monetization. Cost drivers: the manager's laptop, cloud AI usage |

## 3. User Personas

### Primary Persona: Manager (role `Management`)

- **Who they are**: Company owner or senior manager; reads numbers, not SQL. Saw and accepted Demo 1.
- **Goals**: See total purchasing, top vendors and products, trends, and vendor balances at a glance; from Release 2 also sales, top and declining pharmacies, sales representatives, what pharmacies owe and collections, and how buying relates to selling; ask follow-up questions in Persian.
- **Pain points**: Waits for staff to prepare reports from Mabna; cannot compare vendors or periods quickly.
- **Context**: Their own Windows laptop (desktop shell or browser), a few times a week, often before vendor meetings, usually away from the company network. Brings the laptop to the company about once a month to refresh the data.

### Secondary Persona: Purchasing Officer (role `Purchasing`)

- **Who they are**: Staff member who places and tracks orders with vendors.
- **Goals**: Purchase history per vendor and product, returns, price and volume trends, vendor comparison, Excel export.
- **Pain points**: Mabna's printed reports are fixed and hard to filter or combine.
- **Context**: Daily, on an office PC; does not see vendor financials. No live Purchasing users in Release 1 (laptop install, manager only); the role stays seeded and tested.

### Secondary Persona: Finance Officer (role `Finance`)

- **Who they are**: Accounting staff responsible for vendor payments.
- **Goals**: Vendor balances, outstanding payments, payment history, purchases vs payments.
- **Pain points**: Balances are spread across accounting documents and cheques in Mabna.
- **Context**: Weekly and at month end; confirms Zharfa's formulas against Mabna before sign-off. Not a Zharfa user in Releases 1–2; the role stays seeded and tested. From Release 2 the role also holds receivables and collections (F21, F24).

### Secondary Persona: Sales Supervisor (role `Sales`, Release 2)

- **Who they are**: Staff member who follows sales representatives and pharmacy customers.
- **Goals**: Sales by product, pharmacy and representative; declining pharmacies; what each pharmacy owes and has paid.
- **Pain points**: Mabna's sales and receivables reports are fixed per screen and cannot be combined or compared across periods.
- **Context**: Would use an office PC; does not see purchasing or vendor financials. No live Sales users in Release 2 (laptop install, manager only); the role is seeded and tested (F24).

### Supporting Persona: Administrator (role `Admin`)

- **Who they are**: The developer, who installs and maintains Zharfa on the manager's laptop.
- **Goals**: Run and monitor the Mabna sync, see data-quality issues, manage users and permissions, configure AI providers, back up and restore.
- **Pain points**: Must guarantee nothing writes to Mabna and that secrets never leak.
- **Context**: Occasional; the laptop's Docker Desktop console and the Settings section.

## 4. User Journeys

### Journey 1: Manager reviews vendor purchasing (Release 1 core path)

1. Manager opens the Zharfa desktop app on their laptop, anywhere and with no company network connection, and signs in.
2. Overview shows this month's net purchases, the trend, top vendors and products, and the last-sync time.
3. Manager opens Vendors, picks a vendor, and sees its profile, purchase history, trend, and returns for the selected Jalali period.
4. Manager compares that vendor with two others over the last six months.
5. Manager asks the AI agent in Persian: "Which vendor's purchases grew most this quarter?" The answer shows a table, cites period, filters, and source, and matches the report figures.
6. Manager saves the comparison as a report and exports it to Excel.

### Journey 2: Finance checks vendor balances

1. Finance officer opens Vendors → Financials (hidden for roles without the financial permission, and refused by the API for them).
2. Sees balances and outstanding payments per vendor, then one vendor's payment history and purchases vs payments.
3. Exports the list to Excel; the export is audit-logged.

### Journey 3: Administrator runs and checks the sync

1. At the company, the manager connects the laptop to the company LAN, opens Settings → Data sync, and sees the last run, its row counts and status.
2. Clicks "Sync now"; the run appears with progress and finishes. The manager disconnects and the laptop keeps the refreshed copy.
3. Opens Data quality, sees validation issues (for example missing vendor on a purchase line) with counts and examples, and which reports they affect.

### Journey 4: Admin configures the AI provider

1. Admin opens Settings → AI and sees the providers and their connection test. The local model stays the code default. The Admin can edit each provider's name, endpoint, API type, model and reasoning effort, and save, replace, test or delete the cloud key there (v3.3); the local provider may only point at this machine or the private network.
2. On the manager's laptop install, the Admin enables the cloud provider after recording owner approval; the screen states that only aggregated results are sent. The laptop is too weak to host a local model (v3.1).

### Journey 5: Manager reviews pharmacy sales and collections (Release 2 core path)

1. Manager opens Zharfa on the laptop, off the company network, and signs in. Overview shows this month's net sales next to net purchases, the sales trend, top pharmacies and products, and the last-sync time.
2. Manager opens Sales → Pharmacies, sees the declining pharmacies list, and opens one pharmacy's profile: its purchases from the company, trend, top products, representative, segment, balance and aging.
3. Manager opens Sales → Receivables and sees what pharmacies owe by aging bucket, then cash received this month and sales vs collections per representative.
4. Manager opens the purchasing-vs-sales report for a product group and compares what was bought and sold, and the average purchase and selling prices; the page states that the price gap is not profit.
5. Manager asks the AI agent: "Which pharmacies in the top tier bought less this quarter than last?" The answer shows a table, cites period, filters, and metric, and matches the pharmacy report.
6. Manager saves the list and exports it to Excel.

### Journey 6: Manager updates the laptop to Release 2

1. The Admin publishes the Release 2 bundle and sends the manager an update link.
2. Manager opens Settings → به‌روزرسانی برنامه and starts the update from the link; the updater takes a `pre-update` backup, installs the bundle, migrates the database forward, and reports success (or rolls back automatically).
3. At the company, the manager connects the laptop by cable and clicks "Sync now"; the first run loads the sales, pharmacy, representative and receivables tables in full, and Release 1 reports keep their figures.
4. The Sales section appears with the new reports, each figure verified on-site or shown as "data unavailable".

## 5. Feature Set

### MVP (Must-Have) — Release 1: Vendor & Purchasing Analytics

| # | Feature | Description | Priority |
|---|---------|-------------|----------|
| F1 | Mabna purchase-data sync | Read-only full load, incremental "sync now" (run on the company LAN), and an optional nightly schedule, for vendors, products, purchase documents and returns into PostgreSQL | P0 |
| F2 | Purchase metric definitions and reconciliation | Documented purchase formulas (net, gross, returns, VAT) with an API-vs-Mabna reconciliation gate | P0 |
| F3 | Demo-data mode | Production installs show real data only; synthetic Demo 1 data and pages exist only in demo installs. Development stacks may load a real dump (v3.2) | P0 |
| F4 | Overview dashboard (purchasing) | Company overview with Release 1 purchasing KPIs and last-sync time | P0 |
| F5 | Vendor directory and profile | List and search vendors; per-vendor profile with purchase summary and history | P0 |
| F6 | Purchasing reports | Purchases by vendor, product, and category; trends; most purchased products; returns; transaction history | P0 |
| F7 | Vendor comparison | Compare two to five vendors over a period | P0 |
| F8 | Report capabilities | Jalali date range, vendor/product/category filters, search, sort, pagination, drill-down to transactions, period comparison, browser-print | P0 |
| F9 | Roles and permissions | Server-side permission sets; seeded roles Admin, Management, Purchasing, Finance | P0 |
| F10 | Audit log | Record sign-ins, report access, exports, AI queries, admin and permission changes | P0 |
| F11 | Data-quality page | Sync status and validation issues visible to Admin | P0 |
| F12 | AI provider configuration | Local model provider (default) with model benchmark; cloud provider opt-in, aggregates only | P0 |
| F13 | Central AI agent — purchasing | Persian Q&A over approved purchasing metrics with citations and permission enforcement | P0 |
| F14 | AI dynamic reports | AI answers can return a table or chart built from approved metrics | P0 |
| F15 | Saved reports | Save a report's filters and reopen it | P0 |
| F16 | Excel export | Export report tables to .xlsx, permission-checked and audited | P0 |
| F17 | Vendor financials | Vendor balances, outstanding payments, payment history, purchases vs payments, reconciled with Mabna | P0 |
| F18 | Manager-laptop deployment | Docker Desktop install on the manager's laptop on localhost only, monthly on-LAN data refresh, offline use, backup/restore, and a go-live checklist | P0 |

### V1.1 (Should-Have) — Release 2: Pharmacy Sales Analytics (detailed in v4.0)

| # | Feature | Description | Priority |
|---|---------|-------------|----------|
| F34 | Mabna sales-data sync and source verification | Sales invoices, returns and lines, pharmacies, sales representatives, receivable documents and cheques synced read-only; every source item verified on-site before a figure uses it | P1 |
| F35 | Sales metric definitions and reconciliation | Net sales, receivables balance and cash received as three documented formulas, each with an API-vs-Mabna reconciliation gate | P1 |
| F19 | Sales analytics | Sales on the Overview; sales by product, pharmacy, sales representative, category; trend; most and least sold; returns; transaction history | P1 |
| F20 | Pharmacy analysis | Pharmacy directory and profiles, purchasing history, volume tiers and activity status, top, declining and inactive pharmacies | P1 |
| F21 | Sales financials | Receivables balance, aging, cash received, payment history, sales vs collections per pharmacy and representative (spec 002's three-formula work) | P1 |
| F22 | Vendor–sales cross-domain reports | Per product: purchased vs sold quantity and amount, average purchase vs selling price, trends; never presented as profit | P1 |
| F23 | AI agent — sales and cross-domain | Extend F13/F14 to sales, pharmacy, receivables and purchasing-vs-sales questions | P1 |
| F24 | Sales role | Seeded `Sales` role and Release 2 permissions; no users at delivery | P1 |
| F36 | Release 2 delivery to the laptop | Install by update link, first on-LAN load of the sales tables, real-data reconciliation and owner re-acceptance | P1 |
| F37 | Product stock and movement (گردش کالا) | Pick a product; see its stock as of the last sync and its movement history with a running balance, sale and consumer prices, and a link to its sales documents; no cost or stock value (v4.1) | P1 |

### Future (Nice-to-Have) — Release 3 and later

| # | Feature | Description | Priority |
|---|---------|-------------|----------|
| F25 | Inventory analysis | Stock levels across products and warehouses, valuation, stock history (stock of one chosen product: F37) | P2 |
| F26 | Warehouse operations | Incoming, outgoing, transfers, adjustments, movement history (movement of one chosen product: F37) | P2 |
| F27 | Inventory risk | Expired and expiring products, low stock, overstock, slow-moving, dead stock, turnover | P2 |
| F28 | Full cross-domain reports | Purchasing vs sales vs inventory, inventory investment, turnover vs purchasing frequency | P2 |
| F29 | AI agent — warehouse and full cross-domain | Extend the agent to all three domains | P2 |
| F30 | Warehouse and Viewer roles | Seeded `Warehouse` and `General Viewer` roles | P2 |
| F31 | AI pattern detection | Agent flags unusual patterns, with facts kept separate from interpretation | P2 |
| F32 | Remote access | VPN or internet access with MFA and hardening | P2 |
| F33 | Mobile and PWA, English UI, Platform Assistant | Carried from PRD v1.1 as long-term vision | P2 |

## 6. Page / Screen List

```
/
├── Sign in
├── Overview                       (F4; R2/R3 add sales and inventory KPIs)
├── Vendors                        (Release 1)
│   ├── Vendor directory           (F5)
│   ├── Vendor profile             (F5, F6)
│   ├── Purchasing reports         (F6: by vendor / product / category, trends, top products, returns, transactions)
│   ├── Vendor comparison          (F7)
│   └── Financials                 (F17; Management + Finance only)
├── Sales                          (Release 2; each page hidden in production until its phase ships)
│   ├── Sales reports              (F19: by product / pharmacy / representative / category, trend, most and least sold, returns, transactions)
│   ├── Pharmacies                 (F20: directory, profile, segments, top / declining / inactive)
│   ├── Receivables                (F21: balances, aging, cash received, sales vs collections; receivables permission only)
│   ├── Purchasing vs sales        (F22; roles with both purchasing and sales report permissions)
│   └── Product movement           (F37: product search, stock as of last sync, گردش کالا; product-movement permission only)
├── Warehouse                      (Release 3 — not shown in production until built)
├── AI Assistant                   (F13, F14)
├── Reports
│   └── Saved reports              (F15)
├── Settings                       (Admin)
│   ├── Users and roles            (F9)
│   ├── Data sync                  (F1)
│   ├── Data quality               (F11)
│   ├── AI providers               (F12)
│   └── Audit log                  (F10)
└── Demo pages (demo installs only: Demo 1 sales, inventory alerts, receivables)   (F3)
```

## 7. Functional Requirements

Release 1 (F1–F18) and Release 2 (F19–F24, F34–F37) requirements are binding for the phase plan. Release 3 entries are outlines; they get EARS criteria in a later PRD revision once their Mabna domain is verified (§16 of the three-release direction: reports are never built on assumed structures). Release 2 criteria apply only once their source items are verified on-site (F34); until then the affected figure shows "data unavailable".

### F1: Mabna purchase-data sync

**User Story:** As an Admin, I want Zharfa to copy the purchasing data it needs from Mabna on a schedule, so that reports are current without loading Mabna during work hours.

#### Acceptance Criteria

1. THE System SHALL read Mabna only through a read-only login and the connector's table allowlist, and SHALL refuse any statement other than SELECT before it reaches the server.
2. WHERE the nightly schedule is enabled, WHEN it fires (default 02:00 local time), THE System SHALL run an incremental sync of the allowlisted purchasing tables into PostgreSQL and record a SyncJob with start time, end time, status, and row counts per table.
3. WHEN an Admin clicks "Sync now", THE System SHALL start a sync run unless one is already running, in which case it SHALL show the running job instead.
4. IF a sync run fails, THEN THE System SHALL keep the last successful data, mark the run failed with its error in SyncLog, and show the failure on the Data sync page.
5. WHILE data is shown on any page, THE System SHALL display the completion time of the last successful sync.
6. IF Mabna cannot be reached when a sync starts, THEN THE System SHALL fail the run with a message saying the company network is not reachable, and SHALL keep the existing data.
7. WHILE the last successful sync is older than a configurable threshold (default 35 days), THE System SHALL show a stale-data notice on every page.

### F2: Purchase metric definitions and reconciliation

**User Story:** As a Manager, I want purchase figures that match Mabna, so that I can trust Zharfa instead of re-checking it.

#### Acceptance Criteria

1. THE System SHALL compute net purchases as purchase invoices minus purchase returns, excluding VAT, dated by document date, and SHALL show gross purchases, returns, and VAT as separate figures.
2. THE System SHALL use one documented definition per metric for dashboards, reports, exports, and AI answers.
3. WHEN the reconciliation check runs for a period and filter, THE System SHALL compare the API totals with the same query run directly against the source data and SHALL log the result.
4. IF the reconciliation totals differ, THEN THE System SHALL record the mismatch and the release SHALL NOT be signed off until it is resolved.
5. THE System SHALL convert Jalali dates and normalize Arabic ي/ك to Persian ی/ک at ingestion.

### F3: Demo-data mode

**User Story:** As an Admin, I want real and synthetic data kept apart, so that no one mistakes demo numbers for company figures.

#### Acceptance Criteria

1. WHERE the install runs in production mode, THE System SHALL show only real-data modules and SHALL NOT load the synthetic dataset.
2. WHERE the install runs in demo mode, THE System SHALL label every page, report, export, and AI answer as demonstration data.
3. THE AI agent SHALL answer from only one dataset per install and SHALL NOT combine real and synthetic figures.

### F4: Overview dashboard (purchasing)

**User Story:** As a Manager, I want one screen with the main purchasing numbers, so that I understand the current position in seconds.

#### Acceptance Criteria

1. WHEN a user with Overview permission opens Overview, THE System SHALL show net purchases for the selected period, the previous-period comparison, a monthly trend, the number of active vendors, the top 5 vendors, and the top 5 products by net purchases.
2. WHEN the user changes the Jalali period, THE System SHALL update every Overview figure to that period.
3. IF a figure cannot be computed from the synced data, THEN THE System SHALL show "data unavailable" for that figure instead of a number.

### F5: Vendor directory and profile

**User Story:** As a Purchasing Officer, I want to find a vendor and see its purchasing summary, so that I can prepare for vendor discussions.

#### Acceptance Criteria

1. WHEN a user searches the vendor directory by name or code in Persian, THE System SHALL return matching vendors, matching ی/ک variants as equal.
2. WHEN a user opens a vendor profile, THE System SHALL show the vendor's net purchases for the selected period, its trend, its top products, its returns, and its purchase documents.
3. WHERE the user has the vendor-financial permission, THE System SHALL also show the vendor's balance on the profile.

### F6: Purchasing reports

**User Story:** As a Purchasing Officer, I want standard purchasing reports, so that I can analyze what we buy, from whom, and how it changes.

#### Acceptance Criteria

1. THE System SHALL provide reports of purchases by vendor, by product, and by product category, each with amount and quantity for the selected period.
2. THE System SHALL provide a purchase trend report by Jalali month, a most-purchased-products report, a purchase-returns report, and a purchase transaction history.
3. WHEN a user opens a row in a purchasing report, THE System SHALL show the purchase documents and lines behind that row.

### F7: Vendor comparison

**User Story:** As a Manager, I want to compare vendors side by side, so that I can see which relationships need attention.

#### Acceptance Criteria

1. WHEN a user selects two to five vendors and a period, THE System SHALL show for each vendor net purchases, quantity, number of documents, returns, and monthly trend in one view.
2. IF a user selects more than five vendors, THEN THE System SHALL refuse the selection and state the limit.

### F8: Report capabilities

**User Story:** As any report user, I want consistent filtering and navigation, so that every report works the same way.

#### Acceptance Criteria

1. THE System SHALL let users filter every Release 1 report by Jalali date range (month presets and custom), vendor, product, and product category, as applicable to the report.
2. THE System SHALL support search, column sorting, and server-side pagination on every report table.
3. WHEN a user selects period comparison, THE System SHALL show the selected period next to the previous period of equal length.
4. WHEN a user prints a report from the browser or desktop shell, THE System SHALL produce a readable Persian RTL page that states the period and filters.

### F9: Roles and permissions

**User Story:** As an Admin, I want permission sets enforced by the server, so that each person sees only what their job needs.

#### Acceptance Criteria

1. THE System SHALL enforce permissions server-side for each section, report, financial data, detailed transactions, AI queries, and exports.
2. THE System SHALL seed the roles Admin, Management, Purchasing, and Finance, where only Management and Finance hold the vendor-financial permission and only Admin holds administrative permissions.
3. IF a request calls an API without the required permission, THEN THE System SHALL return 403 and log the attempt, regardless of what the frontend displays.
4. WHEN an Admin changes a user's role, THE System SHALL apply the change on the user's next request.

### F10: Audit log

**User Story:** As an Admin, I want a record of important actions, so that data access can be reviewed.

#### Acceptance Criteria

1. WHEN a user signs in, opens a report, exports data, asks the AI agent a question, or changes administrative settings or permissions, THE System SHALL write an audit entry with user, time, action, and target.
2. THE System SHALL NOT write secrets, passwords, or full result rows into audit entries or application logs.
3. WHEN an Admin opens the audit log, THE System SHALL list entries filterable by user, action, and date.

### F11: Data-quality page

**User Story:** As an Admin, I want to see data problems from the sync, so that bad source data never silently produces misleading reports.

#### Acceptance Criteria

1. WHEN a sync run completes, THE System SHALL validate the synced data for missing values, duplicate records, broken relationships, inconsistent product identifiers, invalid dates, unexpected quantities, and inconsistent amounts.
2. WHEN an Admin opens Data quality, THE System SHALL list each issue type with its count, example records, and the reports it affects.
3. IF a report's figures depend on records with open validation issues, THEN THE System SHALL show a data-quality notice on that report.

### F12: AI provider configuration

**User Story:** As an Admin, I want to run the AI on a local model by default, so that real company data stays on our server.

#### Acceptance Criteria

1. THE System SHALL implement a local model provider behind the existing provider interface and SHALL use it as the default provider.
2. THE System SHALL include a benchmark procedure that runs a fixed Persian purchasing question set against two to three candidate local models on the target server and records accuracy and response time.
3. WHERE an Admin enables the cloud provider, THE System SHALL require an owner-approval note and SHALL send only aggregated tool results, never raw rows or personal data. *(v4.0: pharmacy names in sales aggregates are business names, approved by the owner for F23; representative names stay personal data and are not sent.)*
4. WHEN an Admin runs a connection test, THE System SHALL report success or the failure reason without exposing keys.
5. THE System SHALL keep provider keys in server environment, Docker secrets, or the server-side encrypted key file written by the Admin UI (criterion 6) only, SHALL keep them out of the database and its backups, and SHALL NOT return them to any client or write them to logs or audit entries.
6. WHEN an Admin edits a provider in Settings → AI, THE System SHALL let the Admin set its name, endpoint, API type, model and reasoning effort, and save, replace, test or delete the cloud provider's key; values saved there override the install's environment values, and the environment stays the fallback. *(v3.3)*
7. IF an Admin changes the cloud provider's name or endpoint while the cloud provider is enabled, THEN THE System SHALL turn the cloud provider off and SHALL require a new owner-approval note before it answers again. *(v3.3)*

*v3.1 note:* The Release 1 laptop install runs the cloud provider (criterion 3), approved by the owner, because the laptop cannot host a Persian-capable local model. The local provider stays the code default for future server installs. Without internet access the assistant reports that it is unavailable, and dashboards keep working.

### F13: Central AI agent — purchasing

**User Story:** As a Manager, I want to ask purchasing questions in Persian, so that I get answers without building reports.

#### Acceptance Criteria

1. WHEN a user asks a question, THE System SHALL answer only through approved read-only purchasing tools with an allowlist, row limits, and timeouts.
2. THE System SHALL state the period, filters, and source metric in every answer, and SHALL separate figures from interpretation.
3. IF the data needed is unavailable or incomplete, THEN THE System SHALL say "data unavailable" and SHALL NOT estimate.
4. THE System SHALL apply the asking user's permissions to every tool call, so that a question cannot return data the user's role cannot see in reports.
5. WHEN the AI provider is unavailable or times out, THE System SHALL tell the user and leave dashboards and reports unaffected.

### F14: AI dynamic reports

**User Story:** As a Manager, I want the agent to build a table or chart for my question, so that I can see answers that no predefined report covers.

#### Acceptance Criteria

1. WHEN a question asks for a comparison or ranking, THE System SHALL return a table, and where it fits, a chart, built only from approved metric results.
2. THE System SHALL show, under each generated table or chart, the period, filters, and metrics used.
3. WHEN a user chooses to keep a generated report, THE System SHALL save it as a saved report (F15).

### F15: Saved reports

**User Story:** As a report user, I want to save a report with its filters, so that I can reopen it later.

#### Acceptance Criteria

1. WHEN a user saves a report, THE System SHALL store its report type, filters, and name for that user.
2. WHEN a user opens a saved report, THE System SHALL re-run it on current data with the user's current permissions.
3. IF the user no longer has permission for the saved report, THEN THE System SHALL refuse to open it and say why.

### F16: Excel export

**User Story:** As a Purchasing or Finance officer, I want to export report tables to Excel, so that I can share and work with them.

#### Acceptance Criteria

1. WHERE the user has the export permission, THE System SHALL export the current report table with its filters to an .xlsx file with Persian headers and RTL sheet direction.
2. THE System SHALL include the period, filters, export time, and last-sync time in the exported file.
3. WHEN a user exports, THE System SHALL write an audit entry.
4. IF a user without the export permission requests an export, THEN THE System SHALL return 403.

### F17: Vendor financials

**User Story:** As a Finance Officer, I want vendor balances and payments from Mabna, so that I can track what we owe.

#### Acceptance Criteria

1. WHEN the vendor financial source tables are verified, THE System SHALL show each vendor's balance, outstanding payments, payment history, and purchases vs payments for the selected period.
2. THE System SHALL keep purchases, payments, and balance as separately documented formulas and SHALL NOT present purchases as payments.
3. WHEN the reconciliation check runs, THE System SHALL compare vendor balance totals with the same query against the source data, and a mismatch SHALL block sign-off.
4. IF a financial figure's source data is missing or unverified, THEN THE System SHALL show "data unavailable" for it.
5. THE System SHALL show vendor financials only to roles with the vendor-financial permission.

### F18: Manager-laptop deployment

**User Story:** As the Manager, I want Zharfa on my own laptop with a local copy of the data, so that I can read reports anywhere and refresh the data when I visit the company.

#### Acceptance Criteria

1. WHEN the README install steps are followed on the manager's Windows laptop, THE System SHALL start the database, API, web frontend, and reverse proxy with Docker Compose (Docker Desktop) and serve them on localhost only.
2. THE System SHALL NOT accept connections from any network, at the company or elsewhere; its only outbound connections are the read-only Mabna connection during a sync and the cloud AI provider.
3. WHEN the laptop is connected to the company LAN by Ethernet cable (Wi-Fi does not reach Mabna) and the manager clicks "Sync now", THE System SHALL run an incremental sync from Mabna through the read-only connector. WHEN the laptop is off the LAN, every report SHALL keep working from the last synced copy.
4. THE System SHALL keep the nightly schedule disabled on the laptop install.
5. THE System SHALL back up the Zharfa PostgreSQL database before each sync run and on demand, keep the last backups on the laptop, and have the restore procedure tested once before go-live.
6. WHEN the go-live checklist is complete, THE System SHALL have passed the F2 and F17 reconciliation checks on real data for three sample months, and the owner's acceptance of real data on the laptop SHALL be recorded in it.

*v4.0 note:* Release 1 went live with the checklist signed and the restore tested. The F17 payables sources were not verified before go-live, so vendor financials show "data unavailable" until the Phase 8 on-site visit verifies them. The F2 and F17 sample months not yet reconciled are carried into the Release 2 delivery (F36 criterion 4).

### Release 2 — Pharmacy Sales Analytics (v4.0)

Release 2 reuses every Release 1 capability unchanged: the read-only connector and its guards, the sync and its backups (F1), demo mode (F3), report capabilities (F8), permissions and audit (F9, F10), data quality (F11), AI providers (F12), saved reports (F15) and export (F16). Where a criterion below says "as F*n*", the Release 1 criterion applies to the new data as written.

### F34: Mabna sales-data sync and source verification

**User Story:** As an Admin, I want the sales, pharmacy and receivables data copied from Mabna by the same safe sync, so that Release 2 reports read only verified local data.

#### Acceptance Criteria

1. WHEN a sync run executes, THE System SHALL also copy the allowlisted sales invoice, sales return, sales line, pharmacy (customer), sales representative, receivable document and receivable cheque tables into PostgreSQL through the read-only connector, and SHALL record row counts per table in the SyncJob.
2. THE System SHALL NOT use a Release 2 source item in any figure until the on-site source map records it as `confirmed` or `corrected`; until then that figure SHALL show "data unavailable".
3. THE System SHALL sync each Release 2 table with the change strategy recorded for it on-site (row version, modified time, increasing key, or full read), and SHALL detect source deletions for every table it does not read in full.
4. IF any table of a sync run fails, THEN THE System SHALL keep the previous data of every table in that run, as F1 criterion 4.
5. THE System SHALL NOT read or allowlist Mabna views that filter on `HOST_ID()`.
6. WHEN a sync completes, THE System SHALL run the F11 validation checks on the Release 2 tables, including sales lines without a known product or pharmacy and receivable items without a known pharmacy.

### F35: Sales metric definitions and reconciliation

**User Story:** As a Manager, I want sales, receivables and cash figures that match Mabna, so that I can trust them without re-checking.

#### Acceptance Criteria

1. THE System SHALL compute net sales as sales invoices minus sales returns, net of line and document discounts, excluding VAT, dated by invoice date, and SHALL show gross sales, returns, discounts, and VAT as separate figures.
2. THE System SHALL compute the receivables balance as the signed amount pharmacies owe as of the period end, and cash received as the amount collected within the period by collection date over the instrument types verified as completed, each as one documented formula.
3. THE System SHALL keep net sales, cash received, and receivables balance as three separate formulas and SHALL NOT present one as another.
4. THE System SHALL use one documented definition per metric for dashboards, reports, exports, saved reports, and AI answers.
5. WHEN the reconciliation check runs for a period and filter, THE System SHALL compare the API totals of net sales, receivables balance, and cash received with the same query run directly against the source data and SHALL log each result; a mismatch SHALL block sign-off.
6. THE System SHALL NOT present a difference between purchase and selling prices as profit or margin.

### F19: Sales analytics

**User Story:** As a Manager, I want standard sales reports, so that I can see what we sell, to whom, through which representative, and how it changes.

#### Acceptance Criteria

1. WHEN a user with the sales-report permission opens Overview, THE System SHALL show, next to the purchasing figures, net sales for the selected period, the previous-period comparison, a monthly sales trend, the number of active pharmacies, and the top 5 pharmacies and top 5 products by net sales.
2. THE System SHALL provide reports of sales by product, by pharmacy, by sales representative, and by product category, each with net amount and quantity for the selected period.
3. THE System SHALL provide a sales trend report by Jalali month, a most-sold and a least-sold products report (among products with at least one sale in the period), a sales-returns report, and a sales transaction history.
4. WHEN a user opens a row in a sales report, THE System SHALL show the sales documents and lines behind that row, and their sum SHALL equal the row.
5. THE System SHALL give every sales report the F8 capabilities, with pharmacy and sales representative added to the filters, and SHALL support saving it (F15) and exporting it (F16).

### F20: Pharmacy analysis

**User Story:** As a Manager, I want to find a pharmacy and see how it buys from us, so that I can act on top and declining customers.

#### Acceptance Criteria

1. WHEN a user searches the pharmacy directory by name or code in Persian, THE System SHALL return matching pharmacies, matching ی/ک variants as equal.
2. WHEN a user opens a pharmacy profile, THE System SHALL show its net purchases from the company for the selected period, its monthly trend, its top products, its returns, its sales documents, its sales representative, its volume tier, and its activity status.
3. WHERE the user has the receivables permission, THE System SHALL also show the pharmacy's balance, aging, and payment history on the profile.
4. THE System SHALL assign each pharmacy with sales in the selected period a volume tier by net sales: top (the highest 20% of those pharmacies by count), middle (the next 30%), and bottom (the rest), with the percentages configurable by an Admin.
5. THE System SHALL mark a pharmacy declining WHEN its net sales in the last 3 full Jalali months before the period end are at least 30% below the 3 full months before them, and inactive WHEN it has no sales invoice in the 90 days before the period end, with both thresholds configurable by an Admin.
6. THE System SHALL list the top pharmacies, the declining pharmacies, and the inactive pharmacies for the selected period, each row opening the pharmacy profile.

### F21: Sales financials

**User Story:** As a Manager, I want to see what pharmacies owe and what they have paid, so that I can follow collections and credit risk.

#### Acceptance Criteria

1. WHEN the receivables source items are verified, THE System SHALL show the receivables balance per pharmacy and in total as of the period end, using the F35 formula.
2. THE System SHALL show receivables aging in the buckets 0–30, 31–60, 61–90, and over 90 days past due, aged by due date where the due date is verified and by invoice date otherwise, and SHALL state the basis used on the report.
3. THE System SHALL show cash received for the selected period by instrument type, and each pharmacy's payment history.
4. THE System SHALL show sales vs collections by month, per pharmacy, and per sales representative for the selected period.
5. IF a financial figure's source data is missing or unverified, THEN THE System SHALL show "data unavailable" for it.
6. THE System SHALL show receivables, aging, cash received, and payment history only to roles with the receivables permission.

### F22: Vendor–sales cross-domain reports

**User Story:** As a Manager, I want to compare what we buy with what we sell, so that I can see how buying decisions relate to sales.

#### Acceptance Criteria

1. THE System SHALL show, per product and for the selected period, purchased quantity and net purchase amount (F2), sold quantity and net sales amount (F35), average purchase unit price, and average selling unit price.
2. THE System SHALL show a monthly purchasing-vs-sales trend, filterable by product and product category.
3. THE System SHALL match purchases and sales by the product identity verified on-site, and SHALL list products that appear on only one side separately instead of dropping them.
4. THE System SHALL label every price comparison as not profit and state that inventory costing is not included.
5. THE System SHALL show cross-domain reports only to roles holding both the purchasing-report and the sales-report permission.

### F23: AI agent — sales and cross-domain

**User Story:** As a Manager, I want to ask sales, pharmacy, receivables and purchasing-vs-sales questions in Persian, so that I get answers without building reports.

#### Acceptance Criteria

1. WHEN a user asks a sales, pharmacy, receivables, or cross-domain question, THE System SHALL answer only through approved read-only tools over the F19–F22 metrics, with an allowlist, row limits, and timeouts, citing period, filters, and source metric as F13.
2. THE System SHALL return tables and charts for comparison and ranking questions and let the user save them, as F14.
3. THE System SHALL apply the asking user's permissions to every tool call, so that a Sales user gets no purchasing or vendor-financial figures and a Purchasing user gets no sales or receivables figures.
4. WHERE the cloud provider is used, THE System SHALL send only aggregated tool results, which may include pharmacy names, and SHALL NOT send sales representative names, invoice-level rows, cheque numbers, or contact details.
5. IF the recorded owner approval for the cloud provider does not cover sales data, THEN THE System SHALL refuse sales, pharmacy, receivables, and cross-domain questions on the cloud provider until a new owner-approval note covering sales data is recorded.
6. THE System SHALL include a fixed 20-question Persian sales and cross-domain test set, and every answer on it SHALL be correct and cited or say "data unavailable".

### F24: Sales role

**User Story:** As an Admin, I want a Sales permission set ready, so that sales staff can be given access later without exposing purchasing or vendor financials.

#### Acceptance Criteria

1. THE System SHALL seed the role `Sales` with the sales-report, pharmacy, and receivables permissions, and without purchasing reports, vendor financials, cross-domain reports, or administrative permissions.
2. THE System SHALL grant every Release 2 permission to Management, the sales-report and receivables permissions to Finance, and no Release 2 permission to Purchasing. The product-movement permission (F37) goes to Management only.
3. IF a user calls a Release 2 API without the required permission, THEN THE System SHALL return 403 and log the attempt, as F9.
4. THE System SHALL deliver Release 2 with no user assigned to the `Sales` role.

### F36: Release 2 delivery to the laptop

**User Story:** As the Manager, I want to get Release 2 through the update I already use, so that my laptop gains the sales reports without a reinstall.

#### Acceptance Criteria

1. WHEN the manager starts the update from the Release 2 link, THE System SHALL install the bundle through `zharfa.ps1 update`, migrate the database forward, and roll back to the `pre-update` backup if the new version is not healthy.
2. WHEN the first sync after the update runs on the company LAN, THE System SHALL load the Release 2 tables in full and SHALL keep every Release 1 figure unchanged.
3. THE Release 2 bundle SHALL pass an upgrade of a copy of the Release 1 install on the development machine, with Release 1 reports showing the same figures after the upgrade, before its update link is sent.
4. WHEN the Release 2 go-live checklist is complete, THE System SHALL have passed the F35 reconciliation for three real months, and the F2 and F17 reconciliation for the Release 1 sample months still outstanding, and the F37 comparison for three real products.
5. THE Release 2 go-live checklist SHALL record the owner's acceptance that sales, pharmacy, receivables, and stock-movement data are held on the laptop under the Zharfa sign-in only, and the owner's cloud-AI approval covering sales aggregates, which the Admin SHALL record on the laptop during the Release 2 on-LAN visit (F23 criterion 5).

### F37: Product stock and movement (گردش کالا)

**User Story:** As a Manager, I want to pick a product and see its stock and every movement behind it, so that I can follow a product without opening Mabna's stock and گردش کالا screens.

Stock here is a copy as of the last sync, about monthly on the laptop. It does not replace Mabna for checking what is available at the moment of a sale.

**Reference screens** (manager's photos, 2026-12-28; kept out of the repo). In Mabna the manager opens یافتن موجودی در دفتر مرکزی, picks a product in انتخاب کالا, and presses F6 for گردش کالا. Zharfa needs one page: the product search is on the گردش کالا page itself. The Mabna list shows, in order: تاریخ اجرا، سریال برگه، تاریخ برگه، شماره برگه، کد عمل، نوع عملیات، تعداد، شماره بچ، تاریخ انقضا، موجودی (running)، نوع معامله، نام طرف حساب، شماره عطف. It filters by year, period, center, warehouse, batch, and document type, and opens on the current fiscal year to date. The company has one warehouse (انبار مرکزی), so Zharfa needs no center or warehouse filter; the sync still stores the warehouse of each document.

#### Acceptance Criteria

1. WHEN a user searches for a product by name or code in Persian, THE System SHALL return matching products, matching ی/ک variants as equal, and SHALL open گردش کالا for the chosen product directly, with no step in between.
2. WHEN a product page opens, THE System SHALL show the product's code, name, supplier, manufacturer, group, and packaging, and its physical stock quantity per batch and in total, labeled as of the last sync with the sync time.
3. THE System SHALL list the product's movements for the selected Jalali period, by default the current fiscal year up to the last sync, with the columns of the reference screen, showing the quantity as in or out, ordered by execution date (تاریخ اجرا), and SHALL start the running balance from the opening balance of the period. Period and stock date use the execution date, not the document date; the two can differ.
4. THE System SHALL compute stock as one documented formula, incoming minus outgoing quantities over the operation types verified as moving stock, and SHALL NOT count a year's opening-stock document in addition to the movements it already carries forward.
5. THE System SHALL use the same formula for the stock figure and the running balance, so that the closing balance at the last sync equals the stock shown.
6. THE System SHALL copy the stock documents and lines through the read-only connector under the F34 rules (verified source items only, previous data kept on failure, no `HOST_ID()` views), and SHALL NOT execute Mabna's report procedures.
7. WHEN the reconciliation check runs for a product and date, THE System SHALL compare its stock and movement totals with the same query run directly against the source data and log the result; a mismatch SHALL block sign-off.
8. THE System SHALL show, on each movement, the sale price (قیمت فروش) and consumer price (قیمت مصرف‌کننده) recorded on that stock line, each only once its source item is verified ("data unavailable" until then), and SHALL NOT show cost, stock value, or any price difference as profit in this report. Stock is physical stock: Mabna's موجودی نهایی, which subtracts open orders and their bonus quantities, is not shown, because open orders are not synced.
9. THE System SHALL give the report the F8 capabilities that apply to one product, with batch and operation type added to the filters, and SHALL support saving it (F15) and exporting it (F16).
10. THE System SHALL show the report only to roles with the product-movement permission, and SHALL return 403 and log the attempt otherwise, as F9.
11. WHERE the user has the sales-report permission, THE System SHALL link from the product page to the F19 sales transaction history filtered to that product and period, in place of Mabna's فاکتورها tab.

### F25–F31: Release 3 — Warehouse & Inventory Analytics (outline)

**User Story:** As a Manager, I want inventory, expiry, and stock-movement analytics combined with purchasing and sales, so that I can manage inventory risk and investment.

Outline: per the three-release direction §7; batch and expiry data must be verified in Mabna first; inventory valuation needs an approved costing method. EARS criteria are written when Release 3 is phased. Stock and movement history of one chosen product moved to Release 2 as F37 (v4.1).

### F32–F33: Future (outline)

Remote access, mobile/PWA, English UI, and Platform Assistant stay as long-term vision from PRD v1.1 and need their own security design.

## 8. Non-Functional Requirements

| Category | Requirement | Target |
|----------|-------------|--------|
| Data safety | Writes to Mabna | None: read-only login is the primary control; SELECT-only guard and allowlist are secondary |
| Data safety | Mabna load | Syncs run on demand during the manager's visit (incremental after the first full load); each Mabna query has a timeout (default 60 s) |
| Data freshness | Sync | Manual "sync now" on the company LAN, about monthly; last-sync time on every page and a stale-data notice after 35 days (configurable) |
| Performance | Dashboard and report API on synced data | p95 < 2 s for 3 years of data |
| Performance | First screen load on the laptop | < 3 s |
| Performance | Sync duration (Release 2) | The first full load including the sales and stock-movement tables completes on the company LAN within 30 minutes; a later "Sync now" within 15 minutes |
| Performance | AI answer (cloud provider) | Target < 30 s |
| Availability | Service hours | Whenever the laptop is on; reports work offline; no formal SLA in Release 1 |
| Recovery | Backup | PostgreSQL backup before each sync and on demand, on the laptop; restore tested before go-live. The data itself can be re-synced from Mabna; backups protect app data (users, saved reports, audit log) |
| Security | Authentication | Username and password with hashed storage, server sessions; MFA deferred with remote access |
| Security | Transport | Localhost only, no network listener; TLS on the Mabna connection where Mabna's SQL Server supports it |
| Security | Authorization | Server-side permission checks on every API; direct-API negative tests per role |
| Security | Data at rest | Owner-accepted: real data on the laptop is protected by the Zharfa sign-in only (no disk or database encryption required in Releases 1–2); Release 2 adds sales, pharmacy, receivables and stock-movement data, re-accepted in its go-live checklist (F36) |
| Security | Secrets | Laptop server env or Docker secrets (Mabna read-only login, cloud AI key), or for the cloud AI key the encrypted key file the Admin UI writes to a server-only volume (v3.3); never in frontend bundle, repo, database, backups, or logs |
| Privacy | Cloud AI | Off by default in code; enabled on the laptop install with recorded owner approval; aggregates only. Release 2 aggregates may name pharmacies, never representatives, invoice rows, cheque numbers or contact details, and need an approval that covers sales data (F23) |
| Integrity | Reconciliation | API totals equal direct-source totals for every reconciled metric; mismatch blocks sign-off |
| Scalability | Concurrent users (Releases 1–2) | 1 (the manager), plus the Admin for maintenance |
| Localization | Language and calendar | Persian RTL, Jalali dates, Persian digits, Rial/Toman formatting, ی/ک normalization |
| Accessibility | Level | WCAG 2.1 AA contrast and full keyboard navigation for dashboards and reports |
| Labeling | Data source | Real company data labeled as such; demo installs labeled as demonstration data |

## 9. Tech Stack Recommendations

| Layer | Recommended | Rationale |
|-------|-------------|-----------|
| Backend | ASP.NET Core Web API (.NET 10) | Locked since Demo 1; all authorization and KPI calculation already server-side |
| Auth | ASP.NET Core Identity-style local accounts with role/permission tables | Self-hosted, no external identity provider; extends Demo 1's Manager/Admin RBAC |
| Frontend | React + TypeScript + Vite + Tailwind, Vazirmatn font | Locked since Demo 1; shared by browser and desktop shell |
| Desktop | WebView2 + WPF thin shell | Locked since Demo 1; the manager's laptop runs Windows |
| Database | PostgreSQL (reporting copy + app data) | Locked; reserved SourceRecord/SyncJob/SyncLog tables already exist for the sync |
| Source connector | Microsoft.Data.SqlClient read-only connector (spec 002 code) | Already built with allowlist, SELECT-only guard, and write checks; tested against the simulator |
| Sync scheduler | .NET hosted background service | No new dependency for a nightly job at this data volume (largest table ~554k rows, the stock lines of F37); disabled on the laptop install |
| Dev source | `deploy/mabna-sim/` SQL Server simulator with synthetic data; optionally a restored dump of the real install (`make load-real`, v3.2) | Real data never reaches the repo; schema captured as metadata only |
| AI (code default) | Local model via Ollama behind the existing `IAiProvider` | Default for future server installs |
| AI (laptop install) | Existing cloud provider, aggregates only | The laptop cannot host a local model; enabled with owner approval |
| Excel export | Server-side .xlsx library (for example ClosedXML, MIT) | Exports must be permission-checked and audited server-side; final choice justified in the phase's plan |
| Charts | Existing frontend chart components; add a library only if the plan justifies it | Avoid new dependencies without need |
| Hosting | Docker Compose on Docker Desktop (WSL2) on the manager's laptop, nginx reverse proxy bound to localhost | Reports work offline; data refreshed on the company LAN |
| CI/CD | `.ainative/project.yaml` validation commands run by the tester state | Existing project workflow |
| Monitoring | Sync status page, structured application logs, audit log | Enough for a single-user laptop install; full monitoring later |

### Liberties and Alternatives

- Assumes the laptop can run Docker Desktop (WSL2) and, on the company LAN, reach Mabna's SQL Server port. If Docker Desktop is not possible, the API and database can run as Windows services with the same configuration.
- The local model stays in code for a later server install; the laptop uses the cloud provider (aggregates only, owner approval).
- A company LAN server install (the v3.0 plan) remains possible later with the same stack, re-enabling the nightly schedule.

## 10. Design Direction

- **Visual tone**: Clean, professional, data-dense but calm; consistent with Demo 1's dashboard.
- **Key interaction patterns**: Summary cards above tables, filter bar per report, click-through drill-down to documents, side-by-side vendor comparison, AI chat with inline tables and charts and a "save as report" action.
- **Accessibility targets**: WCAG 2.1 AA contrast, keyboard navigation, readable Persian typography at default zoom, print-friendly layouts.
- **Responsive strategy**: Desktop-first for office PCs; layouts adapt to smaller windows; no mobile packaging.
- **Design system**: Extend the existing Demo 1 Tailwind components and Persian formatting helpers.

## 11. Success Metrics

| Metric | Target | Measurement |
|--------|--------|-------------|
| Reconciliation | Purchase and vendor totals equal Mabna for 3 sample months (100%) | Reconciliation check log, before sign-off |
| Adoption | The manager signs in at least weekly for the first 2 months after go-live | Audit log |
| Time to report | A vendor purchase report in under 1 minute, compared with today's manual process | Timed walkthrough with the manager at go-live |
| AI accuracy | On a fixed 20-question Persian purchasing test set, every answer is correct and cited or says "data unavailable" | Test set run at Phase 4 and at go-live |
| Data quality | No report shows figures from records with unflagged validation issues | Data-quality page review at go-live |
| Mabna safety | Zero write statements reach Mabna | Login permission check plus connector guard tests |
| Reconciliation (Release 2) | Net sales, receivables balance and cash received equal Mabna for 3 real months (100%), plus the outstanding Release 1 months (F2, F17) | Reconciliation check log, before Release 2 sign-off |
| AI accuracy (Release 2) | On a fixed 20-question Persian sales and cross-domain test set, every answer is correct and cited or says "data unavailable" | Test set run at Phase 14 and at Release 2 go-live |
| Time to report (Release 2) | A pharmacy sales and receivables view in under 1 minute | Timed walkthrough with the manager at Release 2 go-live |
| Release 2 safe delivery | The update installs from the link with no manual step and no rollback, or rolls back with Release 1 intact | `state/update-status.json` on the laptop |

## 12. Risks and Assumptions

| # | Risk / Assumption | Impact | Mitigation |
|---|-------------------|--------|------------|
| R1 | Mabna's purchasing, vendor, and payables tables are not yet verified (schema work so far covers sales, receivables, and cheques) | High | Phase 1 starts with on-site verification of purchase tables per `onsite-checklist.md`; no report is built on assumed structures |
| R2 | The purchase formula default (net of returns, excl. VAT, by document date) may differ from the company's accounting practice | High | Accounting confirms before sign-off; gross, returns, and VAT are shown separately so the definition can change without data loss |
| R3 | Vendor balances may be spread across accounting documents and payable cheques in ways that are hard to reproduce | High | Vendor financials are the last Release 1 phase, reconciliation-gated, with "data unavailable" when unverified |
| R4 | The local model may be too slow or weak in Persian on the available hardware | Medium | F12 benchmark; cloud fallback with aggregates and owner approval |
| R5 | Mabna's per-user report views filter on `HOST_ID()` and return no rows to a read-only client | Medium | Compute from base tables or non-host-filtered views only (spec 002 FR-09) |
| R6 | Data is up to a month old between visits | Medium | Last-sync time on every page, stale-data notice after 35 days, sync on every company visit |
| R9 | Laptop loss or theft exposes real company data; the Zharfa sign-in is the only protection (no disk encryption) | High | Accepted by the owner (confirmed 2026-11-29); the signed record goes in the go-live checklist; Release 1 syncs purchasing and vendor-financial data only; strong Admin and manager passwords |
| R10 | Cloud AI needs internet and sends aggregates outside the company | Medium | Owner approval recorded; aggregates only (F12); the assistant reports unavailability offline and dashboards still work |
| R7 | Real data on development machines may be lost or exposed with the machine (v3.2) | Medium | Accepted by the owner (2026-12-10); dumps stay outside the repo (`deploy/backups` is gitignored); development uses the synthetic simulator by default; reconciliation sign-off still runs against Mabna on-site |
| R8 | Scope growth from new report requests during Release 1 | Medium | New requests go to a report catalogue and a later phase or release |
| R11 | Release 2 sources are mapped from the 2026-11 schema capture (metadata only) and may be wrong or structured differently from the candidates | High | Candidates are config in the gitignored source map, so name and code corrections need no code change; one early on-site visit (Phase 8) verifies every Release 2 item before the receivables phase is designed; figures stay "data unavailable" until confirmed |
| R12 | Receivables and cash received depend on cheque states, allocations and partial payments that are hard to reproduce (as vendor balances were) | High | Mabna's own `vAllSls` definition (captured) guides the candidate formula; accounting confirms it on-site; reconciliation-gated with "data unavailable" when unverified |
| R13 | Sales lines (~416k rows at capture) make full-read syncs slow on the laptop | Medium | Verify a change marker per table on-site and read incrementally where one exists; §8 sync-duration target tested on the simulator at full volume |
| R14 | The laptop is not available during Release 2 development | Medium | Built and tested on the development machine; delivered by update link with automatic rollback; an upgrade of a copy of the Release 1 install is tested before the link is sent (F36) |
| R15 | Sales and pharmacy customer data on the laptop widen the exposure accepted in R9 | High | The owner re-accepts it in the Release 2 go-live checklist (F36); cloud AI covers sales only after a new approval note (F23) |
| R16 | Stock lines (~554k rows at capture) are the largest synced table and add to the R13 sync time | Medium | Verify a change marker on live Mabna and read incrementally where one exists; test the §8 sync-duration target at real volume in Phase 10 |
| R17 | The manager may read the synced stock as live stock and act on a figure up to a month old | High | Stock is always labeled as of the last sync, with the time; the manager accepted stock as of the last sync (2026-12-30) |
| A1 | The manager's laptop runs Windows with Docker Desktop and, on the company LAN, can reach Mabna's SQL Server | — | Confirmed 2026-11-29: Docker Desktop runs on the laptop, no paid licence needed, Mabna reachable over wired LAN only |
| A2 | Real company data leaves the site on the manager's laptop (v3.1) and, as restored dumps, on development machines (v3.2), by owner decision; it never reaches the repo | — | Recorded in the go-live checklist; aggregates-only cloud AI (F12) |

## 13. Open Questions

- Which Mabna tables and operation codes hold purchase invoices, purchase returns, and the vendor (supplier) master? (On-site verification, Phase 1.)
- Does the company's accounting treat purchase VAT and purchase discounts the way the default formula assumes? (Accounting, before Phase 1 sign-off.)
- How does Mabna compute a vendor balance: accounting documents, payable cheques (ChqTp 4/6/8/18), allocations, or a mix? (On-site verification, Phase 6.)
- Can the laptop run Docker Desktop? (Answered 2026-11-29: yes.)
- Does the company need a paid Docker Desktop subscription? (Answered 2026-11-29: no.)
- Can the laptop reach Mabna's SQL Server on the company network? (Answered 2026-11-29: yes, over a wired LAN connection only, not Wi-Fi.)
- Does the owner approve real data on the laptop protected by the sign-in only, and the cloud AI with aggregates only? (Answered 2026-11-29: yes; both signed in the go-live checklist.)
- Who in the company holds each seeded role at go-live? (Answered in v3.1: the manager only, with the developer as Admin.)
- Does management want any product categorization beyond Mabna's own drug groups and classes for the category filter? (Owner, Phase 2.)
- When should Release 2 planning start, and does the spec 002 receivables work need refreshing against newer Mabna data by then? (Answered 2026-12-18: planning starts now; the receivables candidates are re-verified on the Phase 8 on-site visit.)
- Which Mabna tables, operation codes and columns hold sales invoices, sales returns, lines, pharmacies, representatives, receivable documents and cheques, and which change marker does each have? (On-site verification, Phase 8.)
- Does accounting treat sales VAT, discounts and the return month the way the F35 default assumes? (Accounting, Phase 8 visit.)
- Which cheque states count as cash received (endorsed-out cheques, credit-note receipts), and by which date? (Accounting, Phase 8 visit; spec 002 open question 4.)
- Is a verified due date available for aging, or does aging fall back to invoice date? (On-site verification, Phase 8.)
- Do purchases and sales share one product master, so products match one-to-one for F22? (On-site verification, Phase 8.)
- Is the sales representative on the invoice the one to report collections under, or a separate collector? (Owner, Phase 8 visit.)
- Does the manager need live stock, or mainly the movement history? (Answered 2026-12-30: stock as of the last sync is enough.)
- Which columns do the manager's stock and گردش کالا screens show, and for which period? (Answered 2026-12-30 from the manager's photos: recorded in F37.)
- Is the central warehouse (انبار مرکزی) the only one the manager needs? (Answered 2026-12-30: yes, the company has one warehouse.)
- Does the manager use the current prices at the top of the screen, or the other tabs (price, status, bonus and credit-term changes, commission)? F37 includes only the prices recorded on each movement and a link to the product's sales documents. Cost is left out: Mabna's two screens show different costs for one product, so accounting must first say which is right. (Manager, before Phase 10.)
- Which operation types move stock, in which direction, do unfinalized documents count, and how is opening stock carried into a new fiscal year? (Live Mabna and the manager's screen, Phase 10.)
- Should anyone besides Management see product movement? It names vendors and pharmacies next to quantities. (Owner, before Phase 10; default Management only.)

---

*Generated by the PRD Writer agent. Review with stakeholders before committing to implementation.*
