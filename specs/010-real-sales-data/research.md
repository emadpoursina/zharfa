# Research: Real Sales Data (Release 2, Phase 8)

**Feature**: `specs/010-real-sales-data` | **Date**: 2026-12-19 | **Plan**: [plan.md](plan.md)

Each item resolves a technical or design unknown. The clarify step ran in `skip` mode; the
remaining decisions are documented assumptions the owner can overturn without reworking the
design. No real Mabna object, column, code, row or amount appears here.

---

## R1. Where Release 2 source structures live

- **Decision**: Extend the existing gitignored source-map JSON (spec 003 contract) with seven
  optional logical entities: `pharmacy`, `salesRepresentative`, `salesInvoice`, `salesReturn`,
  `salesLine`, `receivableDocument`, `receivableCheque`. The same status vocabulary
  (`confirmed`, `corrected`, `candidate`, `unknown`) applies per entity, key, date, filter, field
  and cancelled rule. The repository holds the updated contract
  ([contracts/source-map.md](contracts/source-map.md)), a committed example map
  (`deploy/mabna-sim/example/sales-source-map.example.json` or merged into the example map) using
  made-up `Sim*` names only, and the logical record
  `specs/010-real-sales-data/source-verification.md`. The live map stays gitignored
  (`MabnaSync__SourceMapFile`).
- **Rationale**: Reuses the verified Phase 1 mechanism; the 2026-11 capture gives candidate
  metadata only, and on-site corrections must land as configuration without a code release.
- **Alternatives considered**: Committing real names (forbidden by AGENTS.md / FR-003); a second
  map file format (duplicate validation and two sources of truth).

## R2. Enforcing per-figure availability for sales

- **Decision**: `SalesMetricAvailability` maps each sales figure to the set of source items it
  depends on. A figure is available only when every required item is usable (status
  `confirmed`/`corrected` in production; `candidate` also usable in demo) and a successful sync
  exists. Independent figures remain shown. The overview response returns `null` for an
  unavailable figure plus an `unavailable` entry with the figure name and reason code.
  - Net/gross/returns/discounts: `salesDiscountBasis` (value + usable status) + `salesInvoice`
    (entity, key, date, filter, cancelled, and document discount when the basis is
    `lineAndDocument`) + `salesReturn` (same) + `salesLine` (entity, document key, gross amount,
    line discount).
  - VAT: header/line items (`salesInvoice`/`salesReturn` entity, key, date, filter, cancelled;
    `salesLine` entity, document key, vat); does not depend on the discount basis.
  - Comparison: net sales availability + previous-month data.
  - Trend: net sales availability over each month; months before the first synced month are
    `unavailable`, not zero.
  - Active pharmacies: sales document availability + a readable `salesLine` + the document's
    `pharmacyKey` + `pharmacy` entity/key (name not needed).
  - Top pharmacies: net sales availability + `pharmacy` entity/key/name + the document's
    pharmacy link.
  - Top products: net sales availability + `productMaster.shared` usable (or mapped separate
    `salesProduct` entity) + `product` entity/key/name (shared master) + the line's product link.
  - Receivable documents/cheques feed no Phase 8 figure.
  - Every figure also needs the essential items of each entity it reads (the line's own key and gross
    amount, master filters, the page column of a composite key): without one the sync skips the whole
    table. Full list: data-model.md §4 and contracts/source-map.md "Essential items".
  - The same availability gates the CLI: an unavailable metric is listed as `unavailable` and never
    counted as a pass; for sales it blocks sign-off, keeps the run outcome not `pass`, and exits
    non-zero (see R11).
- **Rationale**: Directly implements the clarified per-figure availability rule and FR-023.
- **Alternatives considered**: All-or-nothing availability for the whole sales section (rejected
  by clarification); hiding the section entirely (hides verified figures and weakens trust).

## R3. Candidate mapping from the 2026-11 capture and simulator data

- **Decision**: Off-site, all seven logical entities are candidate-mapped from approved 2026-11
  capture metadata and notes in the main checkout's read-only gitignored `scratch/`
  (`../../../zharfa/scratch/`: schema notes, capture metadata/row counts, `onsite-2026-12/`) —
  logical names in the repo, real names only in the gitignored `scratch/` or `deploy/mabna-config/`,
  never in the simulator's `deploy/mabna-sim/generated/`. Each candidate declares object, kind,
  hostFiltered, key (single or composite), fields, filters/codes, cancelled rule, date format,
  amount sign and change strategy with status `candidate` or `unknown`. The simulator is regenerated to include synthetic tables
  for all seven entities, using committed `Sim*` names, including the purchasing tables so the
  same sync run covers both. Its example map/allowlist back demo installs only.
- **Rationale**: Satisfies SC-001/SC-008 and lets sync, Data quality, reconciliation, Overview
  and the benchmark be developed and tested before the visit.
- **Alternatives considered**: Waiting for the visit before any development (blocks Phase 8
  off-site deliverables); using generic names not matching the row shapes (would not exercise
  real column types/filters).

## R4. Sync table set, order and reuse

- **Decision**: Add seven logical sync tables:
  `pharmacy`, `sales_representative`, `sales_invoice`, `sales_return`, `sales_line`,
  `receivable_document`, `receivable_cheque`. Run order: masters first (`vendor`, `product`,
  `pharmacy`, `sales_representative`), then documents (`sales_invoice`, `sales_return`,
  `receivable_document`), then dependent rows (`sales_line`, `receivable_cheque`). The existing
  `SyncRunner` transaction, job/log writes, single-run guard, scheduler and fault injection are
  reused; only table-specific sync methods are added.
- **Rationale**: Reuses the verified atomic sync; master-before-detail order lets foreign-key
  resolution and unknown buckets work as in purchasing.
- **Alternatives considered**: Separate sales sync job (second lock, duplicate UI, breaks
  "same safe sync" FR-007); reading receivables in a later phase (F34 requires them synced now).

## R5. Change strategies and deletion detection for Release 2 tables

- **Decision**: Each entity uses the strategy in the map, one of `rowversion`, `modifiedAt`,
  `idWatermark`, `full`. Masters (`pharmacy`, `sales_representative`) follow the Phase 14 rule
  already applied to `vendor`/`product`: read in full with a key diff every run, whatever the
  map says. Document headers and lines support all four strategies:
  - `idWatermark`: increasing key; headers read in full with key diff, lines replaced as a set.
  - `rowversion`/`modifiedAt`: changed rows plus a key-only pass so deletions/cancellations reach
    the copy.
  - `full`: full read with key diff.
  Lines are replaced as a set per document; deleted headers cascade to lines and the deleted line
  count includes cascaded lines. A row with an unparseable date or missing key part is rejected,
  counted in `rows_rejected`, and subject to `Sync__MaxRejectedRows` (default 0).
  Candidate defaults (overridable on-site): sales invoice and return `rowversion`, sales line
  `idWatermark`, pharmacy and representative `full`, receivable document and cheque `full`.
- **Rationale**: Satisfies US2 AC3–AC4 with the existing planner; no new change-tracking features
  on Mabna (forbidden writes).
- **Alternatives considered**: Forcing `full` on every table (simplest but may miss the §8 sync
  target at 416k lines); SQL Server Change Tracking (requires writes on Mabna).

## R6. Sync atomicity, failure and counts

- **Decision**: Unchanged from Release 1: all data changes of one run in one PostgreSQL
  transaction; `sync_log` gets one row per Release 2 table with `rows_read`, `rows_inserted`,
  `rows_updated`, `rows_deleted`, `rows_rejected`; a failure rolls back every table of the run,
  records `sync_job.status = 'failed'` and a scrubbed error. `sync_log.table_logical` gains a
  CHECK-compatible set of the new names (migration `0012`). Data sync page shows per-table counts
  for all tables including the seven new ones.
- **Rationale**: Directly meets FR-007–FR-009 and the failure scenario.
- **Alternatives considered**: Per-table commits (partial data visible; rejected in Phase 1).

## R7. Storage model and migrations

- **Decision**: Migration `0012_real_sales_sync.sql` creates `mabna.pharmacy`,
  `mabna.sales_representative`, `mabna.sales_document` (header for invoice/return with
  `doc_type`, `pharmacy_source_key`, `representative_source_key`, `doc_number`, `doc_date`,
  Jalali parts, `cancelled`, `doc_discount`), `mabna.sales_line`, `mabna.receivable_document`,
  `mabna.receivable_cheque`; extends `sync_log.table_logical` constraint and indexes.
  Migration `0013_sales_kpis.sql` adds sales metric functions, extends
  `mabna.fn_sync_fingerprint()` with the seven tables, adds indexes needed by the Overview, and
  additively extends `reconciliation_run.metric` for `discounts`, `reconciliation_run.filter_kind`
  for `pharmacy`, and `data_quality_issue.record_kind` plus the sales/receivable scope columns for
  the four quality rules. All statements are `IF NOT EXISTS` / `CREATE OR REPLACE`, forward-only,
  idempotent.
  Receivable tables store amount/date/state fields as mapped but no figure reads them in this
  phase.
- **Rationale**: Mirrors Phase 1/6 schema style and keeps real and demo data separated in
  `mabna`.
- **Alternatives considered**: Generic JSON payload table (slower queries, harder quality rules);
  reusing purchasing tables (wrong relationships and metric semantics).

## R8. Net sales definition, sign and return month

- **Decision**: `docs/metrics/sales.md` defines one formula:
  - Line amount = `gross_amount − line_discount` under basis `line`; under `lineAndDocument`
    subtract the document discount share allocated by the verified exact-share rule (same
    `DiscountAllocator` as purchasing). The sales basis comes from the sales-specific map item
    `salesDiscountBasis` (`value` + own `status`), independent of the purchasing `discountBasis`;
    `Sales__DiscountBasis` defaults to it.
  - Gross sales = Σ non-cancelled sales invoice line amounts (after the chosen basis, before
    returns; excludes VAT). Discounts are reported separately; no pre-discount amount is displayed
    (when one is needed it is computed server-side, invoice-only — invoice gross before discounts
    plus invoice line and document discounts, never return discounts) and neither is labelled gross
    sales.
  - Returns = Σ non-cancelled sales return line amounts (positive as a figure).
  - Net sales = Gross sales − Returns. Can be negative and is shown as stored. By document date;
    a return counts in its own document month.
  - Discounts = line discounts (+ document discounts under `lineAndDocument`); VAT = invoice VAT
    − return VAT (net VAT), with invoice and return VAT returned separately by the API/CLI.
  - Active pharmacies = distinct pharmacies (by source key) with at least one non-cancelled sales
    document (invoice or return) that has at least one line in the month; the unknown-pharmacy bucket is not counted.
  - Top 5 pharmacies/products = grouped by source key by net sales descending; ties break by
    lowest source key; lines with no key or key missing from the master form one "نامشخص"
    (`~unknown`) bucket included in totals.
  - All amounts positive in storage; direction from `doc_type`; sign normalized at ingestion.
- **Rationale**: Matches the clarified default and purchasing conventions, and docs/metrics is
  the single definition consumed by Overview, CLI and later reports/AI.
- **Alternatives considered**: Defining gross before discounts (rejected by clarification);
  attaching returns to the original invoice month (spec default is the return's own month,
  pending accounting confirmation on-site).

## R9. Sales VAT, discount and return-month assumptions pending on-site

- **Decision**: Defaults above apply until accounting confirms or corrects them on-site. If
  corrected, update the map `salesDiscountBasis`/rule, `docs/metrics/sales.md` and rerun reconciliation; stored
  raw components (gross, line discount, document discount, VAT) remain so no resync/data loss is
  needed for discount/VAT presentation changes.
- **Rationale**: Spec Assumptions and FR-015; keeps on-site corrections configuration-driven.
- **Alternatives considered**: Hard-coding final answers now (impossible without the visit).

## R10. Dates, normalization and amount scale

- **Decision**: Reuse `SourceDateParser` and `PersianText`: Jalali text (`1403/12/30`), Jalali int
  (`14031230`) or Gregorian; store both Gregorian `doc_date` and `jalali_year/month/day`; normalize
  ي→ی, ك→ک, trim, collapse whitespace (keep ZWNJ) for pharmacy, representative, product names;
  amounts stored `numeric(24,4)` in Rial with `amountSign` handling (`asIs`/`negate`/`abs`).
  Esfand 30 leap-year and Farvardin 1 boundaries reuse the existing Jalali conversion.
- **Rationale**: FR-017 and the Phase 1 verified conventions.
- **Alternatives considered**: Converting dates at query time (slow, duplicates logic).

## R11. Reconciliation command and direct-source comparison

- **Decision**: Extend the CLI with `reconcile sales --month YYYY-MM [--pharmacy key |
  --product key] [--basis line|lineAndDocument] [--show-amounts]`. System side reads
  `mabna.fn_sales_totals(...)`; source side performs a fresh guarded keyset-paged read of the
  mapped sales tables for that month and filter and computes totals in C#
  (`SalesSourceTotalsCalculator`) using the same documented definition but no shared SQL.
  Metrics compared: net, gross, returns, discounts, vat. Each metric is logged to
  `reconciliation_run` with period, filter (`filter_kind` `none`/`pharmacy`/`product`, with
  `pharmacy` added additively in `0013`), basis, system total, source total, difference and outcome
  (`pass`/`mismatch`/`unavailable`/`error`); any mismatch writes an audit row
  (`reconciliation.mismatch`) and exits 1. Unavailable metrics are printed and logged as
  `unavailable` and never counted as pass: for sales they block sign-off, keep the run outcome not
  `pass` (precedence `error` > `mismatch` > `unavailable` > `pass`), and exit 1 (2 for error).
  This strict handling is an opt-in flag in the reused `ReconciliationComparator`; Release 1
  `reconcile purchasing`/`reconcile vendor-balance` keep their current behavior (unavailable alone
  exits 0 and does not block them). In production, amounts are not printed unless `--show-amounts`
  (same rule as purchasing).
- **Rationale**: Mirrors the proven Phase 1 reconciliation and satisfies FR-019/FR-020 and the
  clarified command shape.
- **Alternatives considered**: Adding aggregates/joins to the connector (widens attack surface);
  a UI (out of scope).

## R12. Data quality issue types for Release 2

- **Decision**: Four stable issue type ids added to `DataQualityCatalog` and
  `DataQualitySql`:
  1. `sales-line-unknown-product` — non-cancelled sales line (non-cancelled document) with no
     product key or a product key missing from `mabna.product`.
  2. `sales-document-unknown-pharmacy` — non-cancelled sales document with no pharmacy key or a
     pharmacy key missing from `mabna.pharmacy` (its lines are covered through the document).
  3. `receivable-document-unknown-pharmacy` — non-cancelled receivable document without a known pharmacy.
  4. `receivable-cheque-unknown-pharmacy` — non-cancelled receivable cheque without a known pharmacy.
  All four rules exclude cancelled rows explicitly (the sales-line rule joins its document and
  requires `NOT d.cancelled`; receivable rules require `NOT cancelled`). Each type reports exact
  counts, up to 10 examples (document number, Jalali date, pharmacy/product where available, field
  at fault) and affected reports (`overview-sales` for the sales types; the defined placeholder key
  `receivables` for the receivable types, with later report keys added when those reports exist).
  `0013` extends `data_quality_issue.record_kind` with `sales_document`, `sales_line`,
  `receivable_document`, `receivable_cheque` and adds the sales/receivable/`pharmacy_key` scope
  columns while reusing `jalali_key`. The existing seven types and
  their counts/report mappings are unchanged; validation runs after a successful sync inside the
  existing validator flow. On a failed sync the previous issues remain and the page shows the
  failure notice as today.
- **Rationale**: FR-012, clarified issue set, US6.
- **Alternatives considered**: One generic sales issue type (less actionable, breaks stable-count
  acceptance); flagging cancelled documents (excluded like purchasing).

## R13. Overview API and sales calculation

- **Decision**: Keep `GET /api/overview/purchasing?month=YYYY-MM` and its existing permission
  (`Permissions.Overview`, Management + Admin server-side). Add a `sales` object to the response
  containing: `totals` (net, gross, returns, discounts, vat, vatInvoice, vatReturn),
  `comparison` (previous month, previous net, delta, percent null when base zero),
  `trend` (12 Jalali months ending at selected month with availability),
  `activePharmacies`, `topPharmacies`, `topProducts`, `unavailable[]` and `discountBasis`.
  Calculations live in PostgreSQL functions in `0013_sales_kpis.sql`; the service only composes
  availability and DTOs. Purchasing fields stay byte-compatible in meaning and values, and the
  sales section queries are skipped for unavailable figures.
- **Rationale**: Reuses the existing endpoint/permission/last-sync plumbing; satisfies FR-021–FR-025
  and server-side calculation rule.
- **Alternatives considered**: A new `/api/overview/sales` endpoint (splits the page's period
  selection and duplicates auth/last-sync; later phases may add report endpoints separately).

## R14. Frontend approach

- **Decision**: Extend `OverviewPurchasing.tsx` with a sales section rendered with existing
  components (`KpiCard`, `ComparisonCells`, `TrendChart`, `TopList`, `UnavailableNote`,
  `JalaliMonthPicker`, `StaleDataNotice`/`LastSyncIndicator`). Changing the month refetches both
  purchasing and sales. No new npm dependencies. Demo/production labels come from existing
  `DataModeBadge`/`DemoDataBanner` and `dataLabel`. Data sync and Data quality pages already
  iterate server-provided table/type lists; extend payload/DTOs and labels only, with Persian
  digits and Rial labeling.
- **Rationale**: Matches project rule to reuse abstractions and add no unjustified packages.
- **Alternatives considered**: New chart library or router (not needed for one page section).

## R15. Off-site verification deliverables and visit runbook

- **Decision**: Commit (a) `specs/010-real-sales-data/source-verification.md` with all seven
  logical items and candidate/unknown statuses (no real names, rows, amounts),
  (b) checklist section §7.9 in
  `specs/002-mabna-accounting-connector/onsite-checklist.md` covering each Release 2 item
  (object, key, columns, filters/codes, cancelled rule, date format, amount unit/sign, change
  marker, shared-product-master question) and the F35 accounting questions (VAT, discounts,
  return month, cash-received states, due date), using catalog metadata and owner-approved
  aggregates only, and (c) a gitignored visit runbook under `scratch/onsite-2026-12/` covering
  §7.7, §7.8 (payables source items, accounting-confirmed balance formula), one-month
  vendor-balance reconcile, §7.9 and the production-mode real-month net-sales reconcile, with
  output folder and recording rules (logical names and pass/fail only in the repo). The on-site
  exit criterion stays unticked/pending until the visit completes.
- **Rationale**: US8 and SC-009; one early visit covers both Release 1 leftovers and Release 2.
- **Alternatives considered**: A second separate visit for sales (spec puts it in one visit);
  committing the runbook (it may reference live paths/names; keep it gitignored like the Phase 1
  working notes and keep the committed checklist authoritative).

## R16. Small assumptions (owner can overturn)

- **Assumption**: Receivable document/cheque change marker defaults to `full`; they are synced
  and quality-checked but no receivables figure is computed in Phase 8.
- **Assumption**: Sales documents that are neither `invoice` nor `return` under the verified
  filter/codes are skipped like non-purchase documents.
- **Assumption**: The product master is shared by purchases and sales by default (top products
  use `mabna.product`); the on-site visit confirms or maps a separate sales product entity.
- **Assumption**: A sales line without a product and a sales document without a pharmacy remain
  in company totals (spec Edge Cases) and appear under "نامشخص" in top lists; only Data quality
  flags them.
- **Assumption**: `reconcile sales` logs metrics `net`, `gross`, `returns`, `discounts`, `vat` in
  `reconciliation_run`; the existing metric constraint in `0011`/`0005` is extended additively in
  `0013`, and `filter_kind` is extended additively for `pharmacy` in the same migration.
- **Assumption**: Full-volume benchmark scripts live under gitignored
  `deploy/mabna-sim/generated/`; only pass/fail and durations (no rows/amounts/names) are recorded
  in the feature docs.
- **Assumption**: Existing `MabnaSync__AllowlistFile` remains the single allowlist; the simulator
  uses the committed `Sim*` example allowlist, and production adds only objects whose map items
  are `confirmed`/`corrected` (checked by map validation and an allowlist-leak test).
