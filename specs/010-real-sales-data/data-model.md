# Data Model: Real Sales Data (Release 2, Phase 8)

**Feature**: `specs/010-real-sales-data` | **Date**: 2026-12-19 | **Plan**: [plan.md](plan.md) |
**Research**: [research.md](research.md)

PostgreSQL 18, forward-only idempotent migrations. Two new migrations:

- `0012_real_sales_sync.sql` — `mabna` Release 2 synced tables, reserved-table extensions and
  indexes.
- `0013_sales_kpis.sql` — single-definition sales metric functions, fingerprint extension,
  reconciliation metric values, data-quality support indexes.

Real Mabna table and column names never appear here; they live only in the gitignored source map
([contracts/source-map.md](contracts/source-map.md)). All synced business data lives in schema
`mabna`. Release 1 tables (`vendor`, `product`, `purchase_document`, `purchase_line`,
`payable_*`, `vendor_payment`, `payment_allocation`) and functions are unchanged.

---

## 1. Synced copy (schema `mabna`)

### `mabna.pharmacy`

| Column | Type | Rules |
|---|---|---|
| `pharmacy_id` | `bigint` identity PK | Zharfa surrogate key |
| `source_key` | `text` NOT NULL UNIQUE | Source primary key as text |
| `name_fa` | `text` NOT NULL | Normalized (`PersianText`: ي→ی, ك→ک, trim, collapse spaces); empty → `'(بدون نام)'` |
| `code` | `text` NULL | Optional code if mapped/verified |
| `is_active_source` | `boolean` NULL | Source active flag if mapped |
| `synced_at` | `timestamptz` NOT NULL | Commit time of the run |

### `mabna.sales_representative`

| Column | Type | Rules |
|---|---|---|
| `representative_id` | `bigint` identity PK | |
| `source_key` | `text` NOT NULL UNIQUE | |
| `name_fa` | `text` NOT NULL | Normalized |
| `synced_at` | `timestamptz` NOT NULL | |

### `mabna.sales_document`

Header for both sales invoices and sales returns.

| Column | Type | Rules |
|---|---|---|
| `document_id` | `bigint` identity PK | |
| `source_key` | `text` NOT NULL | Source header key |
| `doc_type` | `text` NOT NULL CHECK IN (`invoice`, `return`) | From verified filter/codes |
| `doc_number` | `text` NULL | Display only |
| `pharmacy_source_key` | `text` NULL | NULL when source has no pharmacy |
| `pharmacy_id` | `bigint` NULL → `mabna.pharmacy` | NULL when missing from master (unknown bucket) |
| `representative_source_key` | `text` NULL | NULL when unmapped/missing |
| `representative_id` | `bigint` NULL → `mabna.sales_representative` | |
| `doc_date` | `date` NOT NULL | Gregorian, converted at ingestion |
| `jalali_year` / `jalali_month` / `jalali_day` | `smallint` NOT NULL | month 1..12, day 1..31 |
| `cancelled` | `boolean` NOT NULL DEFAULT false | From map rule (`column` or `none`; `zeroHeader` is not applied, see "Ingestion rules") |
| `doc_discount` | `numeric(24,4)` NOT NULL DEFAULT 0 | ≥ 0; 0 when unmapped |
| `synced_at` | `timestamptz` NOT NULL | |

Unique: (`doc_type`, `source_key`).
Indexes: (`jalali_year`, `jalali_month`) WHERE NOT `cancelled`; (`pharmacy_id`); (`doc_date`);
(`representative_id`).

### `mabna.sales_line`

| Column | Type | Rules |
|---|---|---|
| `line_id` | `bigint` identity PK | |
| `document_id` | `bigint` NOT NULL → `mabna.sales_document` ON DELETE CASCADE | Lines replaced as a set per document |
| `source_key` | `text` NOT NULL | Source line key |
| `product_source_key` | `text` NULL | |
| `product_id` | `bigint` NULL → `mabna.product` | Shared product master until on-site decides; NULL → "unknown product" |
| `quantity` | `numeric(24,4)` NULL | As recorded |
| `gross_amount` | `numeric(24,4)` NOT NULL | Before discounts, excl. VAT, positive (sign normalized) |
| `line_discount` | `numeric(24,4)` NOT NULL DEFAULT 0 | ≥ 0 |
| `vat_amount` | `numeric(24,4)` NULL | NULL when VAT unmapped → VAT unavailable |

Unique: (`document_id`, `source_key`). Index: (`product_id`).

### `mabna.receivable_document`

Synced for F34 and data quality; no Phase 8 figure reads it.

| Column | Type | Rules |
|---|---|---|
| `document_id` | `bigint` identity PK | |
| `source_key` | `text` NOT NULL UNIQUE | |
| `doc_number` | `text` NULL | |
| `pharmacy_source_key` | `text` NULL | |
| `pharmacy_id` | `bigint` NULL → `mabna.pharmacy` | NULL when missing from master |
| `doc_date` | `date` NOT NULL | |
| `jalali_year` / `jalali_month` / `jalali_day` | `smallint` NOT NULL | |
| `amount` | `numeric(24,4)` NULL | As mapped (sign per map) |
| `cancelled` | `boolean` NOT NULL DEFAULT false | |
| `synced_at` | `timestamptz` NOT NULL | |

Indexes: (`jalali_year`, `jalali_month`), (`pharmacy_id`), (`doc_date`).

### `mabna.receivable_cheque`

| Column | Type | Rules |
|---|---|---|
| `cheque_id` | `bigint` identity PK | |
| `source_key` | `text` NOT NULL UNIQUE | |
| `pharmacy_source_key` | `text` NULL | |
| `pharmacy_id` | `bigint` NULL → `mabna.pharmacy` | |
| `issue_date` | `date` NULL | |
| `jalali_year` / `jalali_month` / `jalali_day` | `smallint` NULL | When issue date present |
| `due_date` | `date` NULL | When mapped |
| `amount` | `numeric(24,4)` NULL | |
| `instrument_type` | `text` NULL | Mapped, not used by a formula yet |
| `state` | `text` NULL | Mapped, not used by a formula yet |
| `cancelled` | `boolean` NOT NULL DEFAULT false | |
| `synced_at` | `timestamptz` NOT NULL | |

Indexes: (`pharmacy_id`), (`issue_date`).

### Ingestion rules (all Release 2 tables)

- Text: `PersianText.Normalize` for all name columns.
- Dates: map format `jalaliText` | `jalaliInt` | `gregorian`; unparseable → row rejected,
  `sync_log.rows_rejected`, run fails above `Sync__MaxRejectedRows` (default 0).
- Amounts: `decimal` end to end; positive sign normalized with `amountSign`; direction from
  `doc_type`.
- Cancelled: map rule `column` (header column equals value) or `none` (source deletes cancelled
  documents; nothing stored cancelled, deleted rows disappear via key diff). `zeroHeader` (total 0
  and no lines) loads but the sync does not apply it, because the map has no header total: every
  figure that reads the document is unavailable (`source-item-unmapped`) and, once the rule is
  confirmed, the Data sync page warns in production.
- Composite keys allowed on all keys as in the Release 1 contract.

---

## 2. Sync bookkeeping (reserved tables, extended additively)

### `sync_job` / `sync_log` / `source_record`

- `sync_job`: unchanged columns and semantics; one run covers Release 1 and Release 2 tables with
  a single transaction. `trigger`, `mode`, `status`, `duration_ms`, scrubbed `error_message`.
- `sync_log`: `table_logical` accepts the seven new names (`pharmacy`,
  `sales_representative`, `sales_invoice`, `sales_return`, `sales_line`,
  `receivable_document`, `receivable_cheque`); per-table counters `rows_read`, `rows_inserted`,
  `rows_updated`, `rows_deleted`, `rows_rejected`. Constraint updated in `0012`.
- `source_record`: one row per new logical table with the map's strategy and committed watermark;
  masters always stored as `full`. `payload` unused.

State transitions are unchanged from Phase 1:

```
running --all tables ok, single commit--> succeeded
        --any error/timeout/fault-------> failed (all tables rolled back; watermarks unchanged)
running --API restart at startup--------> failed ("interrupted (service restart)")
scheduled while running-----------------> skipped with skip_reason
```

Application tables written in the data transaction: new rows for a table are staged/upserted and
unseen keys deleted; a failed run leaves previous data and watermarks untouched.

---

## 3. Metrics (single definition: `docs/metrics/sales.md`)

Implemented once in `0013_sales_kpis.sql`; `SalesSourceTotalsCalculator` recomputes the same
definition in C# for reconciliation.

### Discount basis

The sales discount basis is the sales-specific top-level source-map item `salesDiscountBasis`
(`value`: `line` | `lineAndDocument`, with its own `status`), independent of the Release 1
purchasing `discountBasis`. `Sales__DiscountBasis`, when set, must match the verified map value in
production; when unset it defaults to `salesDiscountBasis.value`. In production a `salesDiscountBasis`
with unusable status makes the line-amount figures unavailable (see §4). Under `lineAndDocument`,
each document's `doc_discount` is allocated across its lines by `DiscountAllocator` (exact-share at
4 decimals; rounding remainder to the largest line, ties to lowest line key), then line amount =
`gross_amount − line_discount − share`. `line` uses `gross_amount − line_discount`.

### Figures (per Jalali month, optional pharmacy or product filter)

| Figure | Definition |
|---|---|
| Line amount | After line discount and (under `lineAndDocument`) document-discount share |
| Gross sales | Σ line amount of non-cancelled sales **invoices** |
| Returns | Σ line amount of non-cancelled sales **returns** (positive figure) |
| Net sales | Gross sales − Returns (may be negative, shown as is); excludes VAT |
| Discounts | Σ line discounts (+ document discounts under `lineAndDocument`) of invoices and returns |
| Pre-discount amount | Not displayed; when needed it is computed server-side, invoice-only (invoice gross before discounts + invoice line and document discounts, never return discounts); never derived as `gross + discounts`, which adds return discounts to an invoice-only gross. Never labelled gross sales |
| VAT (net) | invoice line VAT − return line VAT; invoice/return VAT returned separately |
| Active pharmacies | Count of distinct pharmacy source keys with ≥1 non-cancelled sales document that has ≥1 line in the month; unknown bucket excluded |
| Top 5 pharmacies | Top 5 by net sales grouped by pharmacy source key; ties → lowest source key; unknown pharmacy bucket `~unknown` ("نامشخص"); fewer than 5 shown as exist |
| Top 5 products | Same by product source key; shared product master; unknown product bucket `~unknown` |
| Comparison | Net sales vs immediately preceding Jalali month; percent null when base is zero; whole comparison unavailable when previous month precedes first synced month |
| Trend | Net sales for the 12 Jalali months ending at selected month; months before first synced month unavailable; month with no activity is zero |

Filters: `--pharmacy key` applies to the document header's `pharmacy_source_key`;
`--product key` applies to lines' `product_source_key` (after document-discount allocation).
All figures by document date (return in its own document month).

SQL functions:

- `mabna.fn_sales_lines(from_day, to_day, basis)` — base line-amount set for non-cancelled sales
  documents in a day range (mirrors `fn_purchase_lines`).
- `mabna.fn_sales_totals(year, month, pharmacy_key, product_key, basis)` — gross, returns, net,
  discounts, vat_invoice, vat_return, vat.
- `mabna.fn_sales_trend(year, month, months, basis)` — month series with `has_data`.
- `mabna.fn_top_sales_pharmacies(year, month, limit, basis)` and
  `mabna.fn_top_sales_products(year, month, limit, basis)` — key, name, net, is_unknown.
- `mabna.fn_active_pharmacies(year, month)` (redefined in `0014_active_pharmacies_need_lines.sql`).
- `mabna.fn_first_sales_data_month()` — first month with synced data for comparison/trend
  availability ordering (also derived from release data availability).
- `mabna.fn_sync_fingerprint()` extended with one `UNION ALL` branch per new table hashing
  business key + amounts + dates + status fields in key order (surrogate ids/synced_at excluded).

---

## 4. Metric availability (per figure)

A figure is available only when a successful sync exists and every source item it needs is usable
(`confirmed`/`corrected` in production; `candidate` also in demo). Otherwise returned as `null`
with an `unavailable` entry: reason codes reuse `no-successful-sync`, `source-item-unverified`,
`source-item-unmapped`, `no-previous-data`.

| Figure | Required map items |
|---|---|
| Net sales, Gross sales, Returns, Discounts | `salesDiscountBasis` (value + usable status), `salesInvoice` (entity, key, page column\*, date, filter, cancelled; docDiscount when `lineAndDocument`), `salesReturn` (same), `salesLine` (entity, key, page column\*, documentKey, grossAmount, lineDiscount) |
| VAT | `salesInvoice` (entity, key, page column\*, date, filter, cancelled), `salesReturn` (same), `salesLine` (entity, key, page column\*, documentKey, grossAmount, vat); a line without a usable grossAmount is never synced; does not depend on the discount basis |
| Comparison | Net sales + previous-month data exists |
| Trend | Net sales + month ordering; unavailable months reported per point |
| Active pharmacies | Sales documents (entity, key, page column\*, date, filter, cancelled) + `salesLine` (entity, key, page column\*, documentKey, grossAmount) + document `pharmacyKey` + `pharmacy` entity/key/page column\*/filter (name not needed) |
| Top pharmacies | Net sales + `pharmacy` entity/key/page column\*/filter/name + document `pharmacyKey` |
| Top products | Net sales + `productMaster.shared` usable (or separate `salesProduct` entity/key/name) + `product` entity/key/name (shared master) + `salesLine.productKey` |

\* `pageColumn` is needed only when the entity's `key` is composite; a single key column pages the read
itself.

The items without which the sync skips a whole table (the entity's essential items, listed in
[contracts/source-map.md](contracts/source-map.md) "Essential items") are always among the items its
figures need, so a skipped table never leaves a figure available with a partial total. One shared rule
(`SalesEntityRequirements`) drives both this check and the Data sync warning.

A missing `salesDiscountBasis` gives `source-item-unmapped`; `candidate`/`unknown` in production
gives `source-item-unverified` on every line-amount figure (net, gross, returns, discounts) and on
the figures built on net sales (comparison, trend, top pharmacies, top products). `salesDiscountBasis`
status `confirmed`/`corrected` is usable in production; `candidate` is usable in demo only.

Purchasing figures use `MetricAvailability` unchanged; a sales unavailability never affects them
and vice versa.

---

## 5. Reconciliation (`reconciliation_run`)

Extend allowed metric values additively in `0013_sales_kpis.sql`: `net`, `gross`, `returns`,
`discounts`, `vat` (in addition to the existing `net`, `gross`, `returns`, `vat`,
`vendor_balance`; add only missing values). Extend `filter_kind` additively in `0013` so the CHECK
accepts `none`, `vendor`, `product` and `pharmacy`; sales rows use `none` (no filter), `pharmacy`
(`--pharmacy key`) or `product` (`--product key`). One row per metric per run with period, filter
(`filter_kind`/`filter_value`), basis, system total, source total, difference, outcome
(`pass` | `mismatch` | `unavailable` | `error`), run time. A mismatch writes `audit_log` action
`reconciliation.mismatch` with actor `cli:reconcile`. Unavailable metrics are recorded with
outcome `unavailable` and never counted as pass: they block sign-off, the run outcome is not
`pass` (outcome precedence `error` > `mismatch` > `unavailable` > `pass`), and the CLI exits
non-zero (1 for mismatch/unavailable, 2 for error). This strict handling is sales-specific (an
opt-in flag on the reused comparator); `reconcile purchasing` and `reconcile vendor-balance` keep
their current behavior (unavailable alone does not fail them).

---

## 6. Data quality

Four new stable issue type ids in `data_quality_issue.issue_type` CHECK constraint (extended in
`0013`), catalog entries, SQL rules and affected-report lists:

| Issue type id | Rule | Example fields | Affected reports |
|---|---|---|---|
| `sales-line-unknown-product` | Non-cancelled sales line (its document must be non-cancelled) has no `product_source_key` or no matching `mabna.product` row | document number, Jalali date, pharmacy/product name, field `product` | `overview-sales`; later sales report keys are added when those reports exist |
| `sales-document-unknown-pharmacy` | Non-cancelled sales document has no `pharmacy_source_key` or no matching `mabna.pharmacy` row (its lines are covered by this one issue on the document) | document number, Jalali date, pharmacy name, field `pharmacy` | `overview-sales`; later sales report keys are added when those reports exist |
| `receivable-document-unknown-pharmacy` | Non-cancelled receivable document has no `pharmacy_source_key` or no matching `mabna.pharmacy` row | document number, Jalali date, field `pharmacy` | `receivables` (defined placeholder key for the planned Phase 11 receivables reports); current `overview-sales` does not read receivables |
| `receivable-cheque-unknown-pharmacy` | Non-cancelled receivable cheque has no `pharmacy_source_key` or no matching `mabna.pharmacy` row | cheque reference where allowed, Jalali issue date, field `pharmacy` | `receivables` (defined placeholder key for the planned Phase 11 receivables reports) |

Cancelled exclusion is explicit for all four rules: `sales-line-unknown-product` joins the line's
`sales_document` and requires `NOT d.cancelled`; `sales-document-unknown-pharmacy` requires
`NOT d.cancelled`; both receivable rules require `NOT cancelled` on their row. Existing seven issue
types, their SQL, counts, examples and report mappings are unchanged. Examples capped at 10 per
type. A failed sync leaves prior issues and shows the failure notice.

`data_quality_issue` support added in `0013_sales_kpis.sql`: extend the `record_kind` CHECK
additively with `sales_document`, `sales_line`, `receivable_document`, `receivable_cheque`; add scope
columns `sales_document_id bigint NULL`, `sales_line_id bigint NULL`, `receivable_document_id bigint
NULL`, `receivable_cheque_id bigint NULL` and `pharmacy_source_key text NULL`; reuse the existing
generic `jalali_key integer NULL` for all four new rules. `vendor_source_key` stays vendor-only;
`document_id`/`line_id`/`product_id` stay purchase-only (no table is mixed). `record_ref` uses
`sales_document:<id>`, `sales_line:<id>`, `receivable_document:<id>`, `receivable_cheque:<id>`.
The examples query joins the matching sales/receivable table by these scope ids and shows
«نامشخص» when the product or pharmacy is unknown.
