# Feature Specification: Real Sales Data (Release 2, Phase 8)

**Feature Branch**: `zharfa-prd-phase-8`

**Created**: 2026-12-19

**Status**: Draft

**Input**: User description: "phase: zharfa-prd.phases.md#8"

**Scope authority**: `zharfa-prd.md` v4.0, Phase 8 of `zharfa-prd.phases.md` ("Real sales data"), covering F34 (Mabna sales-data sync and source verification) in full, F35 (sales metric definitions and reconciliation) AC1, AC4 and AC5 for **net sales only**, and F19 (sales analytics) AC1 (sales on the Overview). `AGENTS.md` rules bind every decision. Release 1 behavior from specs 003–009 (read-only connector, sync, guards, metric definitions, reports, permissions, audit, data quality, AI, vendor financials, laptop release) is existing behavior this phase protects and must not change.

**Phase goal**: The manager sees verified net sales next to purchases on the Overview, synced from Mabna by the same safe sync.

## Clarifications

### Session 2026-12-19

- Q: Should «gross sales» be the invoice line amount after the chosen discount basis (as gross purchases is) or the pre-discount invoice amount? → A: Gross sales = Σ line amount of non-cancelled sales invoice lines under the chosen discount basis (after line and document discounts), before subtracting returns, excluding VAT; the discount is reported separately and no pre-discount amount is displayed (when one is needed it is computed server-side, invoice-only — invoice gross before discounts plus invoice line and document discounts, never return discounts — and never derived client-side as `gross + discounts`); neither is labelled gross sales; net sales may be negative in a month where returns exceed invoices and is shown as it is; top-list ties break by lowest source key.
- Q: When only some Release 2 source items are verified, does one unverified item blank every sales figure or only the figures that need it? → A: Per-figure availability: each sales figure shows "data unavailable" only when one of the source items it depends on is not `confirmed` or `corrected`; independent sales figures stay shown.
- Q: What filter and command shape should the Phase 8 reconciliation check use? → A: Extend the existing reconciliation command as `reconcile sales --month YYYY-MM [--pharmacy key | --product key] [--basis line|lineAndDocument] [--show-amounts]`, mirroring `reconcile purchasing`, and run it on the simulator for one Jalali month plus one pharmacy filter (plus the direct-source comparison); on-site it runs for one real month and the same filter.
- Q: Which allowlist does the committed `Sim*` example map feed into? → A: The committed `Sim*` example allowlist is used only by the simulator/demo install; the production live allowlist keeps the Release 1 verified objects and gains a Release 2 object only after the on-site source map marks its item `confirmed` or `corrected`.
- Q: What is the exact set of Release 2 Data quality issue types? → A: Four stable types: a sales line with no product key or a product key missing from the product master; a non-cancelled sales document with no pharmacy key or a pharmacy key missing from the pharmacy master (covering its lines); a receivable document without a known pharmacy; a receivable cheque without a known pharmacy.

No other clarification session was held at this stage (operator keyword `skip`); the remaining open points (sales VAT, discount treatment, return month, shared product master, per-table change markers) stay on-site verification items with documented defaults in the Assumptions section.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Map and simulate the seven Release 2 source items off-site (Priority: P1)

Before any sales formula is built on assumed structures, the developer prepares a candidate mapping for each of the seven Release 2 source items (sales invoice, sales return, sales line, pharmacy, sales representative, receivable document, receivable cheque) from the 2026-11 schema capture. The simulator holds synthetic data for each of those tables, the committed example map uses made-up names, and a committed logical-name verification record lists the items awaiting on-site confirmation. Nothing real leaves the on-site source map.

**Why this priority**: Release 2 sources are mapped only as candidates and may be wrong (PRD risk R11). No sales figure may use a source item until the on-site map marks it confirmed or corrected.

**Independent Test**: Start the simulator and confirm it holds synthetic data for all seven Release 2 tables; inspect the committed example map and the Phase 8 source-verification record and confirm they use logical names and made-up example names only, with every item marked candidate or unknown.

**Acceptance Scenarios**:

1. **Given** the 2026-11 schema capture, **When** the off-site candidate mapping is prepared, **Then** each of the seven Release 2 source items (sales invoice, sales return, sales line, pharmacy, sales representative, receivable document, receivable cheque) has a candidate object, key, column set, filter/cancelled rule and change strategy recorded in the gitignored source-map contract, and every item carries status `candidate` or `unknown`.
2. **Given** the simulator, **When** it is started, **Then** it holds synthetic data for every one of the seven Release 2 tables (alongside the existing Release 1 tables), created by the committed example structure with made-up `Sim*` names.
3. **Given** the committed example source map and allowlist, **When** they are inspected, **Then** they use made-up `Sim*` names only, an item marked `candidate` or `unknown` is never usable in production, and no real Mabna object or column name, row or amount is present in the repository.
4. **Given** the Phase 8 source-verification record (`specs/010-real-sales-data/source-verification.md`), **When** it is read, **Then** it lists the Release 2 logical items with logical names only and status `unknown` or `candidate`, and holds no real names, rows or amounts.
5. **Given** a source item that is not `confirmed` or `corrected` in the source map, **When** a production figure needs it, **Then** that figure shows "data unavailable" instead of a number.
6. **Given** the on-site checklist, **When** Phase 8 off-site work is complete, **Then** the checklist has a Release 2 section (§7.9) covering all seven source items, the F35 accounting questions and the production-mode real-month reconciliation, and a visit runbook covers §7.7, §7.8, a one-month vendor-balance reconcile and §7.9.

---

### User Story 2 - Admin syncs the sales tables and sees per-table row counts (Priority: P1)

An Admin clicks "Sync now" and the existing sync also copies the allowlisted Release 2 tables (sales invoices, sales returns, sales lines, pharmacies, sales representatives, receivable documents, receivable cheques) into the reporting copy through the read-only connector. The Data sync page shows the run with status, duration and row counts for every Release 2 table. If any table fails, the previous data of every table stays in place.

**Why this priority**: Without synced real data there is nothing to reconcile or show. F34 requires the same safe sync to carry the sales tables.

**Independent Test**: Against the simulator, trigger "Sync now" and confirm the Data sync page shows row counts for every Release 2 table matching the simulator's row counts, then force a failure and confirm every previously synced table is unchanged.

**Acceptance Scenarios**:

1. **Given** an Admin on the Data sync page and the simulator reachable, **When** the Admin clicks "Sync now", **Then** the run copies the allowlisted Release 2 tables through the read-only connector and the page shows row counts per table for every Release 2 table when it finishes.
2. **Given** a previous successful sync of Release 1 and Release 2 tables, **When** a sync run is forced to fail (for example the source is unreachable, a source query times out, or one Release 2 table fails), **Then** the previous data of every table in that run is kept unchanged, the run is marked failed, and its error is shown on the Data sync page.
3. **Given** each Release 2 table, **When** it is synced, **Then** it uses the change strategy recorded for it on-site (row version, modified time, increasing key, or full read), and source deletions are detected for every table not read in full.
4. **Given** the candidate maps before the on-site visit, **When** the simulator exercises each supported change strategy, **Then** a later incremental sync produces the same synced data as a full load and reflects added, changed and deleted source rows.
5. **Given** a sync run already in progress, **When** an Admin clicks "Sync now", **Then** no second run starts and the page shows the running job; a non-Admin calling the sync actions is refused by the server.
6. **Given** any Release 2 source table, **When** the sync completes, **Then** the Release 1 sync behavior, the unused nightly schedule on the laptop, the last-sync indicator and the pre-sync backup are unchanged.

---

### User Story 3 - Connector safety covers the Release 2 tables (Priority: P1)

Every read from Mabna still goes through the read-only login and the connector's table allowlist. A non-allowlisted table, a non-SELECT statement, or any `HOST_ID()`-filtered report view is refused by the connector before it reaches the server.

**Why this priority**: Mabna must never be written to. New sales and receivable tables join the allowlist only once verified, and the `HOST_ID()` rule is a project rule.

**Independent Test**: Run the connector guard tests with a non-allowlisted Release 2 table name and with a `HOST_ID()`-filtered view; confirm both are refused before any call reaches the server.

**Acceptance Scenarios**:

1. **Given** the connector, **When** a query names a Release 2 table not on the allowlist, **Then** it is refused before reaching the server.
2. **Given** the connector, **When** a query names a `HOST_ID()`-filtered view, or the source map marks a view with `hostFiltered` true or missing, **Then** it is refused or rejected before any read reaches the server.
3. **Given** the live allowlist, **When** Release 2 tables are added, **Then** only objects whose source items are `confirmed` or `corrected` are added, and no `candidate` or `unknown` object is on the live allowlist.
4. **Given** an INSERT, UPDATE, DELETE, MERGE, EXEC or DDL statement submitted to the connector, **When** it is submitted, **Then** it is refused before reaching the server, as in Phase 1.

---

### User Story 4 - One net-sales definition, reconciled on the simulator (Priority: P1)

The system computes net sales with one documented definition: sales invoices minus sales returns, net of line and document discounts, excluding VAT, dated by invoice date. Gross sales, returns, discounts and VAT are shown separately. A developer-run reconciliation check compares the system's net sales for a month and filter with the same query run directly against the source data on the simulator and logs the result; a mismatch blocks sign-off.

**Why this priority**: The manager must be able to trust Zharfa instead of re-checking it. Reconciliation is a sign-off gate in `AGENTS.md` and F35.

**Independent Test**: For one Jalali month and one filter on the simulator, run the net-sales reconciliation and confirm the system's totals equal the direct-source query and the result is logged.

**Acceptance Scenarios**:

1. **Given** synced simulator data, **When** the net-sales reconciliation check runs for at least one Jalali month and at least one filter, **Then** the system's net sales, gross sales, returns, discounts and VAT totals equal the direct-source query totals and the result is logged.
2. **Given** a reconciliation run where totals differ, **When** the mismatch is detected, **Then** it is recorded with period, filter, both totals and the difference, and the phase is not signed off until resolved.
3. **Given** a source item needed by a metric, **When** it is not confirmed or corrected, **Then** that metric is listed as unavailable and does not count as a pass: it blocks sign-off, the run outcome is not `pass`, and the command exits non-zero; production figures show "data unavailable".
4. **Given** a sales return dated in a different month from its original invoice, **When** the period is computed, **Then** the return reduces net sales in the month of its own document date (the assumption confirmed or corrected with accounting on-site).
5. **Given** the metric definitions document `docs/metrics/sales.md`, **When** a reader looks up net sales, gross sales, returns, discounts or VAT, **Then** they find one definition for each, used unchanged by the Overview and the reconciliation check (and in later phases by reports, exports and AI answers).
6. **Given** the sales figures, **When** they are presented, **Then** net sales, cash received and the receivables balance are kept as separate formulas, none is presented as another, and a price difference is never shown as profit or margin.
7. **Given** a pharmacy name or product name containing Arabic ي or ك, **When** it is synced, **Then** it is stored with Persian ی and ک; **and given** a sales document with a Jalali date in the source, **When** it is synced, **Then** it is assigned to the correct Jalali month in every figure.

---

### User Story 5 - Manager sees net sales next to purchases on the Overview (Priority: P2)

A Manager opens the Overview, picks a Jalali month, and sees net sales next to the purchasing figures, with the previous-period comparison, the monthly sales trend, the number of active pharmacies, and the top 5 pharmacies and top 5 products by net sales for that month, plus the last-sync time. A figure whose source item is unverified shows "data unavailable".

**Why this priority**: This is the visible outcome of the phase for the primary persona, but it depends on the synced copy, the verified map and the reconciled definition.

**Independent Test**: With synced simulator data and a confirmed candidate map, open the Overview as a Manager, choose a month, and confirm the sales figures match the reconciled totals for that month while the Release 1 purchasing figures are unchanged; then mark a source item unverified and confirm the dependent figure reads "data unavailable".

**Acceptance Scenarios**:

1. **Given** a Manager signed in and synced data, **When** the Manager opens the Overview and chooses a Jalali month, **Then** next to the purchasing figures it shows net sales, the comparison with the preceding Jalali month, the 12-month monthly sales trend, the number of active pharmacies, the top 5 pharmacies and the top 5 products by net sales for that month, and the last-sync time.
2. **Given** the Overview, **When** the Manager changes the Jalali period, **Then** every purchasing and sales figure on the page updates to the new period.
3. **Given** the Overview net sales for a month, **When** compared with the reconciliation check for the same month, **Then** the values are equal.
4. **Given** a sales figure whose source item is recorded as unknown or candidate in production mode, or no successful sync yet, **When** the Overview is shown, **Then** that figure reads "data unavailable" instead of a number, while any independent purchasing figures and any sales figure whose own source items are verified still show their values.
5. **Given** the Overview after Phase 8, **When** a purchasing figure or page is viewed, **Then** every Release 1 figure and behavior is unchanged.
6. **Given** figures on the Overview, **When** displayed, **Then** they use Persian digits, amounts in Rial labeled "ریال" and Jalali dates in an RTL layout, and are labeled as real company data in a production install (or demonstration data in a demo install).

---

### User Story 6 - Sales data quality on the simulator (Priority: P2)

After a sync with seeded bad sales records, the Admin opens Data quality and sees the Release 2 issue types with counts, examples and affected reports, alongside the existing purchasing issue types.

**Why this priority**: The manager must see data problems before they mislead anyone, and F34 requires the validation checks to cover the new tables.

**Independent Test**: Seed the simulator with synthetic bad sales records for each Release 2 issue type, run "Sync now", open Data quality and confirm each stable issue type is listed with the right count and an example matching a seeded record.

**Acceptance Scenarios**:

1. **Given** a simulator seeded with bad sales records, **When** a sync completes and the Admin opens Data quality, **Then** the Release 2 issue types are listed with exact counts and examples, including sales lines without a known product or pharmacy and receivable items without a known pharmacy.
2. **Given** an issue type with records, **When** the Admin opens it, **Then** up to 10 example records are shown with document number, Jalali date, pharmacy/product where available and the field at fault, plus the list of reports the issue affects.
3. **Given** a sync run that fails, **When** the Admin opens Data quality, **Then** the issues from the last successful sync remain shown and the page states that the latest sync failed.
4. **Given** Release 1 purchasing data and issue types, **When** Data quality runs after Phase 8, **Then** the existing purchasing issue types, counts and notices are unchanged.
5. **Given** a non-Admin user, **When** they open Data quality or call its API, **Then** the server refuses the request.

---

### User Story 7 - Full-volume sync meets the PRD §8 duration target (Priority: P2)

The simulator is seeded with the full sales volume from the 2026-11 capture (tens of thousands of sales documents and hundreds of thousands of sales lines) and a full and a later incremental sync are timed. The first full load including the sales tables completes within 30 minutes; a later "Sync now" completes within 15 minutes.

**Why this priority**: Sales lines are the largest tables in Release 2 (PRD risk R13); a sync that misses the target would make the monthly refresh impractical on the laptop.

**Independent Test**: Seed the simulator at full sales volume, run a first full load and a later incremental sync, and record per-table and total durations against the 30-minute and 15-minute targets.

**Acceptance Scenarios**:

1. **Given** the simulator seeded at the capture's full sales volume, **When** a first full sync including the sales tables runs, **Then** it completes within 30 minutes.
2. **Given** a completed full load, **When** a later incremental "Sync now" runs, **Then** it completes within 15 minutes and produces the same synced data as a full load.
3. **Given** each benchmark run, **When** it finishes, **Then** the measured per-table and total durations are recorded with pass/fail against the §8 target.
4. **Given** the measured duration misses the target, **When** the benchmark is recorded, **Then** the phase is not signed off until the sync strategy is corrected (for example by a verified change marker) and the benchmark passes.

---

### User Story 8 - Prepare and run the on-site verification visit (Priority: P2)

The developer prepares the checklist §7.9 Release 2 section and a visit runbook that also covers the Release 1 items still open (§7.7, §7.8 and a one-month vendor-balance reconcile), so one early on-site visit can confirm the sales sources, answer the accounting questions and reconcile one real month. Until that visit happens, the on-site exit criterion stays pending.

**Why this priority**: Real sales sources can only be verified at the company; the visit is one event covering Release 1 leftovers and Release 2 sources. The off-site deliverables prepare it; the visit itself is tracked as pending.

**Independent Test**: Inspect the committed checklist §7.9, the visit runbook and the Phase 8 source-verification record and confirm they cover every Release 2 item, the F35 accounting questions, §7.7, §7.8 and the vendor-balance reconcile, with logical names only and the on-site exit criterion unticked.

**Acceptance Scenarios**:

1. **Given** the on-site checklist, **When** the Release 2 section §7.9 is read, **Then** it covers each of the seven Release 2 source items (object, key, columns, filters/codes, cancelled rule, date format, amount unit and sign, change marker, the shared-product-master question) and the F35 accounting questions (VAT, discounts, return month, cash-received states, due date), using catalog metadata and owner-approved aggregates only.
2. **Given** the visit runbook, **When** the developer prepares the visit, **Then** it covers §7.7, §7.8 (payables source items and the accounting-confirmed balance formula), the one-month vendor-balance reconcile, the §7.9 sales verification and the production-mode real-month net-sales reconcile, with the gitignored output folder and recording rules.
3. **Given** the off-site deliverables, **When** the on-site visit has not yet happened, **Then** the on-site exit criterion stays unticked/pending, and no production figure uses a `candidate` or `unknown` source item.
4. **Given** the visit completes, **When** results are recorded, **Then** every Release 2 source item is recorded as confirmed, corrected or unknown (logical names only in `specs/010-real-sales-data/source-verification.md`), accounting's answers are recorded, and the one-real-month net-sales reconcile pass/fail is recorded there — and the vendor-balance reconcile pass/fail is recorded in `specs/008-vendor-financials/source-verification.md` — with no amounts, rows or real names.
5. **Given** the on-site real-month reconcile, **When** it runs on a production-mode install against live Mabna, **Then** API net sales equal the direct-source query for the chosen month and filter, and a mismatch blocks sign-off.

---

### Edge Cases

- No successful sync has run yet: Overview purchasing and sales figures show "data unavailable" and the last-sync indicator states that no sync has completed.
- The source server is unreachable or a source query exceeds its timeout (default 60 seconds): the run fails, previous data of every table is kept, and the error is shown.
- A sync run fails on one Release 2 table after other tables were read: no table's previous data changes and nothing partially applied is visible to reports.
- A sync is interrupted midway (service restart): the run is marked failed, and partially applied changes are not visible to reports.
- The source map marks a Release 2 entity `candidate` or `unknown` (or a column `null`): dependent figures show "data unavailable" in production; the sync still runs for the items that are usable.
- A Release 2 entity's `object` is a view with `hostFiltered` true or missing, or an object is not on the allowlist: the map is rejected and the sync does not read it.
- A sales return is dated in a different month from its original invoice: it reduces net sales in the month of the return document date (subject to accounting confirmation on-site).
- A cancelled sales document: excluded from every figure and document count following the rule verified on-site; for a table with no cancelled marker, a deleted document leaves the copy on the next sync.
- A sales line has no pharmacy or no product, or references one missing from the master: amounts still count in company totals and appear under an explicit "نامشخص" (unknown) entry in top lists rather than being dropped; Data quality flags it.
- A receivable document or cheque has no known pharmacy: Data quality flags it; no receivables figure is computed in this phase.
- A selected month with no sales: sales figures show zero (not "data unavailable"), and the previous-period comparison handles a zero base without a misleading percentage.
- A month where sales returns exceed sales invoices: net sales is negative and shown as it is, while gross sales, returns, discounts and VAT stay positive/shown separately.
- A month has confirmed document and line items but the pharmacy item is still candidate: net sales, the comparison, the trend, top products and VAT show their numbers, while active pharmacies and top pharmacies show "data unavailable".
- Two pharmacies or products tie on net sales at the top-5 boundary: the lower source key ranks first.
- Demo-mode install: the committed `Sim*` example allowlist backs the simulator; a production install never reads it and keeps only verified objects on the live allowlist.
- The selected month is the first month with synced data: the previous-month comparison shows "data unavailable" for the missing base, and the 12-month trend shows only months that have data.
- Fewer than 5 pharmacies or products in the period: the top lists show only those that exist.
- A pharmacy or product name differs only by ي/ك vs ی/ک: after normalization they are treated as the same text.
- Jalali leap year (Esfand with 30 days): month boundaries are correct.
- A month has sales but the sales source items are unverified: the sales section shows "data unavailable" while the verified purchasing figures on the same Overview still show numbers.
- Accounting corrects the net-sales treatment (VAT, discounts or return month) on-site: the definition in `docs/metrics/sales.md` is updated, the reconciliation is rerun, and the figure changes without losing stored gross/returns/discounts/VAT.
- Full-volume sync misses the §8 target: the benchmark records fail and the phase is not signed off until the strategy is corrected and the benchmark passes.
- Demo-mode install: the Overview and Data quality are labeled as demonstration data like every other page; production mode labels real company data.

## Requirements *(mandatory)*

### Functional Requirements

**Source verification and candidate mapping (F34)**

- **FR-001**: All seven Release 2 source items — sales invoice, sales return, sales line, pharmacy (customer), sales representative, receivable document and receivable cheque — and every column, code and rule used by a Phase 8 formula MUST have a candidate mapping from the 2026-11 schema capture before development relies on them, and each item MUST carry status `candidate` or `unknown` until verified on-site.
- **FR-002**: A Release 2 source item MUST NOT be used in any production figure until the on-site source map records it as `confirmed` or `corrected`; until then the dependent figure MUST show "data unavailable".
- **FR-003**: Candidate mappings, the committed example map and the allowlist MUST use logical names and made-up `Sim*` names only; the real source map MUST stay gitignored. No real Mabna object or column name, business row or amount MAY be committed.
- **FR-004**: The development simulator MUST hold synthetic data for every one of the seven Release 2 tables (matching the candidate/verified structure, created by committed `Sim*` names), so sync, data quality, reconciliation and the full-volume benchmark can be tested off-site.
- **FR-005**: The Phase 8 source-verification record (`specs/010-real-sales-data/source-verification.md`) MUST list the Release 2 logical items and statuses using logical names only, and the on-site checklist MUST gain a Release 2 section (§7.9) covering the seven source items and the F35 accounting questions.
- **FR-006**: A visit runbook MUST cover checklist §7.7, §7.8 (Release 1 payables source items and the accounting-confirmed balance formula), the one-month vendor-balance reconcile, the §7.9 sales verification and the production-mode real-month net-sales reconcile; on-site verification MUST use catalog metadata and owner-approved aggregate probes only and record logical names only.

**Sync (F34 AC1, AC3, AC4, AC6; F1 behavior reused)**

- **FR-007**: A sync run MUST copy the allowlisted sales invoice, sales return, sales line, pharmacy, sales representative, receivable document and receivable cheque tables into the reporting copy through the read-only connector, and MUST record row counts per table in the sync job and show them on the Data sync page.
- **FR-008**: Each Release 2 table MUST sync using the change strategy recorded for it on-site (row version, modified time, increasing key, or full read), and source deletions MUST be detected for every table it does not read in full.
- **FR-009**: If any table of a sync run fails, the system MUST keep the previous data of every table in that run unchanged, mark the run failed, and show the error on the Data sync page; partial changes MUST NOT become visible to reports.
- **FR-010**: Existing sync behavior MUST be preserved: Admin-only server enforcement, one run at a time, each source query timeout (default 60 seconds), pre-sync backup, last-sync time shown, and the nightly schedule disabled on the laptop install.
- **FR-011**: A full sync at the simulator's full sales volume (the 2026-11 capture's volume) MUST complete the first full load including the sales tables within 30 minutes, and a later "Sync now" within 15 minutes (PRD §8); measured per-table and total durations MUST be recorded with pass/fail, and a miss MUST block sign-off.
- **FR-012**: When a sync completes successfully, the existing data-quality validation MUST also validate the Release 2 tables with four stable issue types — sales line with an unknown or missing product, non-cancelled sales document with an unknown or missing pharmacy (covering its lines), receivable document without a known pharmacy, receivable cheque without a known pharmacy; Data quality MUST list each issue type with exact counts, up to 10 examples and affected reports.

**Connector safety (F34 AC5; project rule)**

- **FR-013**: Every source read MUST go through the read-only login and the connector's table allowlist; any non-SELECT statement and any non-allowlisted table MUST be refused before reaching the server.
- **FR-014**: Only Release 2 objects whose source items are `confirmed` or `corrected` MAY join the production live allowlist, and Mabna views that filter on `HOST_ID()` MUST NEVER be read or allowlisted; the source map MUST reject an entity whose view is `hostFiltered` true or missing. The committed `Sim*` example allowlist MUST be used only by the simulator/demo install; until the on-site visit the production allowlist holds the Release 1 verified objects only.

**Metrics and reconciliation (F35 AC1, AC4, AC5 — net sales)**

- **FR-015**: Net sales MUST be computed as sales invoices minus sales returns, net of line and document discounts, excluding VAT, dated by invoice date (a return counts in the month of its own document date); gross sales, returns, discounts and VAT MUST be available as separate figures. Gross sales MUST be the sum of sales invoice line amounts under the chosen discount basis (after line and document discounts), before subtracting returns and excluding VAT; the discount is shown separately and no pre-discount amount is displayed — when one is needed it is computed server-side, invoice-only (invoice gross before discounts plus invoice line and document discounts; return discounts never enter it), never derived client-side as `gross + discounts`, which would add return discounts to an invoice-only gross; neither is labelled gross sales. Net sales may be negative in a month where returns exceed invoices and is shown as it is. The sales discount basis lives in the sales-specific source-map item `salesDiscountBasis` (value + status), independent of the purchasing basis, and `Sales__DiscountBasis` defaults to it; the discount basis and return-month treatment MUST be confirmed or corrected with accounting on-site, and the basis in use MUST be stated in `docs/metrics/sales.md`.
- **FR-016**: Each sales metric MUST have exactly one documented definition in `docs/metrics/sales.md`, used unchanged by the Overview and the reconciliation check (and in later phases by reports, exports and AI answers).
- **FR-017**: All KPI calculations MUST be performed on the server; Jalali dates MUST be converted and Arabic ي/ك normalized to Persian ی/ک at ingestion; figures MUST follow Persian-first conventions (RTL, Jalali dates, Persian digits, amounts in Rial labeled "ریال").
- **FR-018**: Net sales, cash received and the receivables balance MUST remain three separate formulas; none MAY be presented as another, and a price difference between purchase and selling prices MUST NOT be presented as profit or margin.
- **FR-019**: A reconciliation check, run by the developer as the `reconcile sales --month YYYY-MM [--pharmacy key | --product key] [--basis line|lineAndDocument] [--show-amounts]` command (no UI in this phase), MUST compare the system's net sales (with gross, returns, discounts and VAT) for a given period and filter with the same query run directly against the source data, and MUST log period, filter (recorded as `filter_kind` `none`, `pharmacy` or `product`), both totals, difference and outcome (`pass` | `mismatch` | `unavailable` | `error`); a mismatch MUST be recorded and MUST block sign-off; a metric whose source item is unverified MUST be listed unavailable and not counted as a pass: it MUST block sign-off, keep the run outcome not `pass`, and make the command exit non-zero. On the simulator it MUST pass for at least one Jalali month with one pharmacy filter.
- **FR-020**: On-site, the reconciliation check MUST run for one real month on a production-mode install against live Mabna, and only its pass/fail outcome MAY be recorded in the repository (no amounts, rows or real names).

**Overview (F19 AC1; F4 behavior reused)**

- **FR-021**: The Overview MUST show, next to the purchasing figures and for the selected Jalali month, net sales, the comparison with the immediately preceding Jalali month, a monthly sales trend over the 12 Jalali months ending at the selected month, the number of active pharmacies, and the top 5 pharmacies and top 5 products by net sales, together with the last-sync time.
- **FR-022**: Changing the Jalali period MUST update every Overview figure (purchasing and sales) to that period.
- **FR-023**: Each sales figure MUST be computed from the source items it depends on, and a sales figure whose source item is unverified or that cannot be computed from synced data MUST show "data unavailable" instead of a number, while purchasing figures and other sales figures whose own items are verified remain shown. Top 5 products additionally depends on the verified shared-product-master decision (`productMaster.shared`, or a mapped separate sales product entity) and the line product-key link; while that decision is unverified, only top products reads "data unavailable". Top-list ties break by lowest source key.
- **FR-024**: The Overview MUST remain visible to users with the existing Overview permission, enforced on the server; no new role or permission is added in this phase.
- **FR-025**: Every Release 1 behavior and figure (sync, guards, reports, permissions, audit, data quality, AI, vendor financials, laptop release, production/demo split) MUST remain unchanged by this phase.

### Key Entities

- **Sales invoice / sales return**: A sales document header; source identifier, type (invoice or return), pharmacy, sales representative, Jalali and Gregorian document date, cancelled rule, document discount and totals.
- **Sales line**: A line on a sales document; product, quantity, gross amount, line discount and VAT as recorded in the source.
- **Pharmacy (customer)**: A buyer from the Mabna customer master; source identifier, normalized Persian name, and optional code/active marker as verified on-site.
- **Sales representative**: The sales representative master and the representative on a sales invoice; source identifier and normalized Persian name.
- **Receivable document**: A receivable header/document synced in this phase for later receivables formulas (Phase 11); source identifier, pharmacy link, date, amounts and cancelled rule as verified on-site. Not used in any Phase 8 figure.
- **Receivable cheque**: A receivable cheque row synced in this phase for later cash-received formulas (Phase 11); source identifier, pharmacy link, dates, amounts, instrument type and state as verified on-site. Not used in any Phase 8 figure.
- **Release 2 source item**: One logical element (table, key, column, filter/code, rule, change marker) mapped in the gitignored source map with status `unknown`, `candidate`, `confirmed` or `corrected`; production uses only `confirmed` or `corrected`.
- **Sync job / sync log entry**: Reused from Release 1; status, trigger, duration, and per-table rows read/inserted/updated/deleted with errors, extended to the Release 2 tables.
- **Net sales metric definition**: The documented formula in `docs/metrics/sales.md` for net sales, gross sales, returns, discounts and VAT, used by the Overview and the reconciliation check.
- **Reconciliation result**: Reused from Release 1; period, filter, metric, system total, direct-source total, difference, outcome (`pass` | `mismatch` | `unavailable` | `error`), run time.
- **Data quality issue**: Reused from Release 1, extended to the Release 2 tables and issue types (including sales lines without a known product or pharmacy and receivable items without a known pharmacy).
- **Visit deliverables**: The committed checklist §7.9, the Phase 8 `source-verification.md` (logical names only), and the visit runbook covering §7.7, §7.8, the vendor-balance reconcile and §7.9.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: 7 of 7 Release 2 source items (sales invoice, sales return, sales line, pharmacy, sales representative, receivable document, receivable cheque) have a candidate mapping from the 2026-11 capture, and the simulator holds synthetic data for 7 of 7 tables.
- **SC-002**: A "Sync now" run on the simulator shows row counts for every Release 2 table on the Data sync page; a forced failure leaves 100% of previously synced data unchanged for every table, marks the run failed and shows the error.
- **SC-003**: The Overview shows net sales, previous-period comparison, monthly sales trend, active pharmacies, top 5 pharmacies and top 5 products for a chosen Jalali month, with "data unavailable" for every figure whose source item is unverified; 100% of Release 1 purchasing figures are unchanged.
- **SC-004**: System net sales (and gross, returns, discounts, VAT) equal the direct-source query exactly for at least one month and one filter on the simulator, and for one real month on-site; any mismatch is recorded and blocks sign-off.
- **SC-005**: A full sync at the simulator's full sales volume completes the first full load within 30 minutes and a later "Sync now" within 15 minutes; the measured durations are recorded with pass/fail.
- **SC-006**: After a sync with seeded bad sales records, Data quality lists every Release 2 issue type with exact counts, at least one matching example and its affected reports; 100% of Release 1 issue types are unchanged.
- **SC-007**: 100% of non-allowlisted tables, non-SELECT statements and `HOST_ID()`-filtered views are refused before reaching the server; zero `HOST_ID()`-filtered views are read or allowlisted.
- **SC-008**: The committed repository contains zero real Mabna names, rows or amounts; the example map and simulator use made-up `Sim*` names, and the real source map stays gitignored.
- **SC-009**: Off-site deliverables prepare the on-site visit: `specs/010-real-sales-data/source-verification.md` lists every Release 2 logical item, the checklist gains §7.9, and the visit runbook covers §7.7, §7.8, the one-month vendor-balance reconcile and §7.9; the on-site exit criterion remains unticked/pending until the visit.
- **SC-010**: The Overview loads within 2 seconds with three years of synced data (PRD §8), and every page still shows the last-sync time and stale-data notice as in Release 1.

## Assumptions

- **Clarified choices (2026-12-19)**: The five clarification answers are settled: gross sales definition (after discounts, mirroring purchasing conventions including signed negative net and lowest-key tie-break), per-figure availability on the Overview, the `reconcile sales` command with a month + pharmacy filter, the simulator-only `Sim*` allowlist versus the verified production allowlist, and the four Release 2 Data quality issue types. They do not resolve the on-site items below.
- **Net sales default formula**: Net sales = sales invoices − sales returns, net of line and document discounts, excluding VAT, dated by invoice date (PRD F35 AC1), matching the PRD default. Accounting still confirms sales VAT, discount treatment and the return month on the Phase 8 visit (PRD §13 open questions); gross sales, returns, discounts and VAT are shown separately so the definition can change without data loss.
- **Return month**: A sales return reduces net sales in the month of its own document date, not the original invoice's month, mirroring the verified purchase-return rule; accounting confirmation is pending on-site.
- **Discount basis and gross sales**: Line discounts plus document-level discounts by default, mirroring the verified purchasing basis (`lineAndDocument`); the document-discount allocation follows the same exact-share rule as purchasing (share by line amount, rounding remainder to the largest line). The sales basis is carried by the sales-specific source-map item `salesDiscountBasis` (value + its own status), independent of the purchasing `discountBasis`; `Sales__DiscountBasis` defaults to it. Gross sales is the invoice line amount under that basis (after discounts, before returns, excluding VAT), mirroring «خرید ناخالص»; the discount is shown separately and no pre-discount amount is displayed (when one is needed it is computed server-side, invoice-only — invoice gross before discounts plus invoice discounts, never return discounts). The on-site verification confirms or corrects the basis and records it in `docs/metrics/sales.md`.
- **Overview period and comparisons**: Jalali month only (default current Jalali month), compared with the immediately preceding Jalali month; monthly sales trend over the 12 Jalali months ending at the selected month; this mirrors Phase 1 exactly.
- **Active pharmacies, top lists and unknown buckets**: "Active pharmacies" = distinct pharmacies with at least one non-cancelled sales document (invoice or return) that has at least one line in the selected month (a sale cancelled by deleting its lines does not count). Top 5 pharmacies and top 5 products are by net sales; top products requires the source map's `productMaster.shared` decision to be usable (or a separate sales product entity to be mapped); while it is `candidate`/`unknown` in production only top products reads "data unavailable". A line without a pharmacy or product, or a key missing from its master, forms one "نامشخص" (unknown) bucket counted in totals; fewer than five entries shows those that exist.
- **Roles and permissions**: No new roles or permissions in this phase. Until Phase 11 adds the `Sales` role and its permissions, the existing Overview permission (Release 1 Management/Admin) applies to sales on the Overview; server-side enforcement and existing audit events are unchanged.
- **Source candidates**: All seven Release 2 source items are candidate-mapped off-site from the 2026-11 schema capture; off-site statuses are `candidate`/`unknown`, production treats `candidate` as unusable, and the real map stays gitignored. The real Zharfa dump has no sales tables and no payables rows, so source verification happens only at the early on-site visit.
- **Change markers and full volume**: Each table's real change marker is unknown until the visit; candidate maps declare a strategy (row version, modified time, increasing key, or full read), the simulator exercises each supported strategy and deletion detection, and the full-volume benchmark validates the §8 target on the simulator. On-site records each real strategy; a table without a reliable marker is read in full with key-diff deletions, and the §8 target remains binding.
- **Receivables data in this phase**: Receivable documents and cheques are synced, counted and validated (F34 all) but no receivables balance, aging, cash-received or cheque-state formula is computed in Phase 8; those are Phase 11. Data quality only flags missing/unknown relationships such as receivable items without a known pharmacy.
- **On-site visit scope**: One visit covers checklist §7.7, §7.8 (payables source items, accounting-confirmed balance formula and one-month vendor-balance reconcile recorded in `specs/008-vendor-financials/source-verification.md`) and §7.9 (Release 2); the on-site exit criterion stays unticked/pending until that visit happens. The visit runbook is a working document kept gitignored like the Release 1 runbook; the committed checklist is the authority for the steps.
- **Visit recording**: On-site verification uses catalog metadata and owner-approved aggregate probes only; only pass/fail outcomes and logical names are recorded in the repository, never amounts, rows or real names. The real source map and working scripts stay under the gitignored `scratch/` area.
- **Migrations and Release 1**: Database migrations stay forward-only and idempotent; the next migrations are `0012` and `0013`. No Release 1 page, figure or API behavior changes; Release 1 reconciliation results remain valid, and `reconcile purchasing`/`reconcile vendor-balance` keep their current behavior (including their unavailable-metric handling) via sales-specific strict handling.
- **Dependencies**: The spec 002 read-only connector, SELECT-only guard, allowlist and simulator; the spec 003 sync, source-map contract, metric-definition pattern, reconciliation command and Overview; the spec 005 data-quality engine, permissions and audit; the spec 008 payables source-verification record and vendor-balance reconcile; the 2026-11 schema capture and the gitignored on-site source map; the existing Release 1 install and real dump on the development machine.

## Out of Scope

- Sales report pages: reports by product, pharmacy, representative and category, trend, most/least sold, returns, transaction history, drill-down, saved reports, export and print (Phase 9: F19 AC2–AC5).
- Pharmacy directory, profiles, tiers, declining/inactive lists and search (Phase 10: F20 AC1, AC2, AC4–AC6).
- Receivables balance, aging, cash received, payment history, sales vs collections, the receivables/cash-received formulas and reconciliation, F20 AC3, and the `Sales` role and its permissions (Phase 11: F21, F35 AC2–AC3, F24).
- Purchasing-vs-sales reports and product matching between purchases and sales (Phase 12: F22, F35 AC6).
- AI questions over sales, pharmacy, receivables or cross-domain data, the cloud-AI approval covering sales, and the 20-question sales test set (Phase 13: F23).
- Release 2 delivery to the laptop: update link, upgrade and rollback, first on-LAN real load, three-month real reconciliations, owner re-acceptance (Phase 14: F36).
- Any change to Release 1 behavior or figures (purchasing sync, guards, reports, permissions, audit, data quality, AI, vendor financials, laptop release).
- Deferred items F25–F33: inventory and warehouse analytics, cross-domain full reports, Warehouse/Viewer roles, AI pattern detection, remote access, mobile/PWA, English UI, Platform Assistant.
- Writes to Mabna, live per-request queries to Mabna for reports, reading `HOST_ID()`-filtered report views, and economic or automated business decisions.
