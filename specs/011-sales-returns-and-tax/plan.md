# Implementation Plan: Sales Returns and Header Tax (finish Phase 8)

**Branch**: `feat/sales-returns-and-tax` | **Date**: 2026-12-30 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/011-sales-returns-and-tax/spec.md`; governing phase
`zharfa-prd.phases.md` Phase 8 (`**Spec:** specs/010-real-sales-data` stays unchanged); PRD v4.1
F34, F35 (AC1, AC4, AC5), F19 AC1; rules `AGENTS.md`; prior feature `specs/010-real-sales-data`
(93 tasks done, T063 sales part open).

**Reading**: [research.md](research.md) (decisions), [data-model.md](data-model.md) (schema,
ingestion, metrics, availability), [contracts/](contracts/) (source-map, API, CLI), and
[quickstart.md](quickstart.md) (tester flows with exact commands).

## Summary

Finish the sales half of Phase 8 by replacing the four corrected 010 assumptions with the
verified shapes from the 2026-12-28/30 source verification, without touching Release 1:

1. **Return lines get their own entity and synced table.** `salesReturnLine` maps to the shared
   inventory-line object that Release 1 `purchaseLine` already reads; `salesLine` becomes
   invoice-only. Lines attach only to the matching header type, so header key collisions between
   invoices and returns are harmless. Lines of purchases/vendor returns/other operations in the
   shared table are skipped before mapping with a note, never rejected.
2. **Tax moves to the headers.** `salesInvoice.tax` and `salesReturn.tax` carry one header tax
   each; net tax = invoice tax − return tax, VAT = net tax, with-tax total = net sales + net tax.
   `salesLine.vat` is retired (parsed for old maps, never read). Product-filter VAT is
   unavailable (header tax cannot be split by product); pharmacy-filter VAT is available because
   the filter selects whole documents.
3. **Customer type classifies pharmacies.** `pharmacy.type` (column + status) and top-level
   `customerTypes.pharmacyValues` (`+ status`) classify the master row. Only pharmacy-kind
   customers count in active/top pharmacies; all kinds count in company totals; the Overview
   shows one server-computed non-pharmacy net-sales figure. Single-column customer and
   representative keys keep `pageColumn` optional (fallback to the key itself), and the
   simulator/example map exercises the optional page column.
4. **A forward-only migration `0015`** adds `sales_document.tax_amount`,
   `sales_line.price_was_null`, the new `sales_return_line` table, `pharmacy.type_value`, and a
   `sales_copy_format` marker with one deterministic canonical `signatures jsonb` value holding
   the per-table fully-read signature (object, filters, cancelled rule, date format, amount
   sign/combination and usable logical-item → resolved source columns); rebuilds the sales SQL
   functions, fingerprint, constraint lists and Data-quality support; and leaves every Release 1
   table/function/figure untouched.
5. **No wrong figures after upgrade.** An install that synced under the old rules is marked
   format 1, and a stale/missing marker treats saved signatures as never read; map reasons always
   win, and a usable item whose signature is missing or differs gives `resync-required` only for
   its dependent figures; `reconcile sales` records those unavailable and exits 1. The next sync
   is forced to a full read only when the marker is stale/missing or a mapped entity actually
   read in the run has a differing signature; every successful sync writes the resulting per-table
   signature map in the same transaction (removing signatures of tables not in the current mapping,
   keeping incremental signatures, replacing fully-read ones), including when no table was fully
   read and for a map with no sales entity (empty map, no failure), replaces the old sales copy and
   sets format 2 only when at least one sales entity is mapped and every mapped sales entity has a
   recorded full load; failure rolls back data, signatures and marker. No stored-data checks:
   blank customer types on every row give `0` / `[]` / `0`; a values-only
   `customerTypes.pharmacyValues` change needs no resync. Saved source column names are never
   exposed through any API, log or error message.
6. **NULL-price sales lines** are imported with quantity and zero amount, flagged by the new
   Data-quality issue type `sales-line-null-price`; NULL quantity/product and return lines keep
   today's behavior.
7. **Reconciliation is independent.** The source side reads invoice lines from `salesLine`,
   return lines from `salesReturnLine` and tax from the headers (fresh guarded keyset reads,
   C# computation, no shared SQL); `reconcile sales` compares net, gross, returns, discounts and
   vat exactly.
8. **Counts, simulator, docs and record complete the phase.** Data sync shows `sales_line` and
   `sales_return_line` counts; the simulator captures every verified shape with `Sim*` names;
   `docs/metrics/sales.md`, `specs/010-real-sales-data/source-verification.md`, the T063 sales
   part and `AGENTS.md`'s Workflow bullets are updated. The live production-mode real-month
   reconcile and owner approval stay with the orchestrator/owner.

No new packages, no new test project, no new endpoint, no Release 1 behavior change.

## Technical Context

**Language/Version**: C# .NET 10 (`net10.0`), TypeScript 7 / React 19, PostgreSQL 18, SQL Server
2019 simulator (read-only `zharfa_ro`).

**Primary Dependencies**: existing ASP.NET Core Web API, Npgsql, Microsoft.Data.SqlClient
connector (`IMabnaReader`, SELECT-only guard, allowlist), Vite 8 + Tailwind 4, xunit 2.9.
**No new packages.**

**Storage**: PostgreSQL `mabna` synced copy; forward-only idempotent migration
`db/migrations/0015_sales_returns_and_tax.sql` (latest is `0014`). Source is Mabna SQL Server
(read-only) / the synthetic simulator.

**Testing**: existing `backend/Zharfa.Api.Tests` (pure logic, no DB/network) plus the simulator
end-to-end flows in [quickstart.md](quickstart.md); validation commands in
`.ainative/project.yaml` (frontend build, API build, desktop build, backend tests). Workers do
not run installs or validation; the tester does.

**Target Platform**: Linux containers (Docker Compose) / Windows laptop bundle unchanged;
Overview page is React RTL Persian.

**Project Type**: Web application (ASP.NET Core API + React SPA) with a reconcile CLI mode.

**Performance Goals**: same as 010: first full load ≤ 30 min, later incremental ≤ 15 min,
Overview p95 < 2 s with three years of data; every source read keyset-paged under the 60 s
query timeout. Return-line reads use the existing `KeysetPager` (bounded pages, map change
strategy) and skip foreign rows in memory without mapping.

**Constraints**: Mabna read-only (SELECT only, bounded reads, never `HOST_ID()` views); no real
Mabna object/column/code names, customer names, rows or amounts in the repo (logical names and
`Sim*` only); live map statuses stay `candidate` until owner approval; production uses only
`confirmed`/`corrected`; real and synthetic data never mix; every KPI computed server-side;
migrations forward-only and idempotent; Release 1 purchasing behavior/figures frozen.

**Scale/Scope**: sales source volumes from the verification brief (~51k invoices, ~421k invoice
lines, ~4k returns, ~6k return lines); the shared inventory-line table also holds Release 1
purchase lines, so return-line sync relies on skipping non-return lines and keyset paging. One
new entity, one new column on three tables, one new CT/sync copy table, one new table, two
new SQL functions/function signatures, one new Data-quality issue type, additive Overview
fields, one updated UI section.

**Unknowns**: none blocking. Open live facts are configuration (captured in the gitignored
map), not code; all live statuses remain `candidate`. `specs/010-real-sales-data/source-verification.md`
records the verified statuses; the live map stays candidate until owner approval.

## Constitution Check

*The `.specify/memory/constitution.md` in this repository is an unfilled template (no ratified
principles). The gates below are the binding project constraints from `AGENTS.md`, the PRD and
the feature brief.*

- **Read-only Mabna**: all new reads go through `IMabnaReader`/`KeysetPager` with SELECT-only
  guard, allowlist, map filters and timeout; no writes, no per-request live queries, no
  `HOST_ID()` views. Pass.
- **No real names/secrets**: all new identifiers are logical (`salesReturnLine`, `tax`,
  `customerTypes`, `sales_return_line`, `sales-line-null-price`, `resync-required`); simulator
  uses `Sim*` only; real map stays gitignored; no newly added real names beyond the documented
  pre-existing baseline exception, which is not copied into added lines. Pass.
- **Release 1 protection**: no edit to migrations 0001–0014, `PurchaseMapping`,
  `PurchaseRowMapper` semantics, purchase tables/figures, `purchaseLine` sync or Release 1
  reconciliation; migration 0015 only adds Release 2 objects/columns and replaces
  `fn_sync_fingerprint` retaining Release 1 branches verbatim. Pass.
- **Verified before used**: production uses only `confirmed`/`corrected`; missing/unusable new
  items make dependent figures unavailable with their own reason; never substitute zero. Pass.
- **Server-side KPIs / separation of formulas**: all figures computed in SQL/C# on the server;
  net sales, VAT, with-tax, non-pharmacy line are distinct; no profit/margin/cash fields. Pass.
- **Real/synthetic separation, forward-only migrations, no new packages**: migration 0015 is
  additive/idempotent; xunit tests join the existing project; UI reuses existing components. Pass.
- **Persian RTL/Jalali/Rial**: all labels, reasons and amounts follow existing formatting. Pass.

No violations; Complexity Tracking stays empty.

## Settled design points

### 1. Return/invoice line attachment, collision, storage, staging, deletion, fingerprint

- **Storage keys**: `mabna.sales_document` already has `UNIQUE (doc_type, source_key)`, so an
  invoice and a return may hold the same source key. Invoice lines stay in `mabna.sales_line`
  linked to an `invoice` document; return lines go to new `mabna.sales_return_line` linked to a
  `return` document. Each has `UNIQUE (document_id, source_key)`, its own product FK and
  `ON DELETE CASCADE` from `sales_document`. The `sales_line.vat_amount` column stays for
  compatibility but the new sync writes NULL (retired), and no SQL/metric reads it.
- **Master relink and cascade counters**: `RelinkSalesSqls` gains a `sales_return_line` product
  relink update mirroring `sales_line`; the product delete path detaches both line tables
  before the product delete and relink restores `product_id` from the source key. Header
  delete SQL (unseen and rejected) counts cascaded `sales_line` and `sales_return_line` rows
  separately, with separate cascade counters (`CascadedSalesLineDeletes`,
  `CascadedSalesReturnLineDeletes` or equivalent) so each line table's deleted counter includes
  only its own cascaded rows.
- **Staging/collision isolation**: `stage_sales_line(document_id, source_key)` and new
  `stage_sales_return_line(document_id, source_key)` are separate; deletion detection uses the
  matching `stage_*` table by `(document_id, source_key)`. A key collision across header types
  therefore touches two different line tables/document ids and can never collide in staging or
  deletion. Rejected-line deletion is scoped by document type + source key, not key alone.
- **Attachment rule**: the sync loads the existing document index (`key → {Invoice, Return}`).
  `salesLine` (invoice entity) keeps today's rule: a NULL document key is not skipped and
  mapping rejects it as `document-key-missing`; a non-null key whose value is unknown or
  resolves only to a return header is skipped before mapping/change/reject counting with a note
  (`non-sales-document` / `non-invoice-document`), never rejected; a key with both headers
  attaches to the invoice id. `salesReturnLine` resolves only `ids.Return`: a NULL document
  key, unknown key or key that resolves only to an invoice/no header is skipped before
  mapping/change/reject counting with `Note("non-return-document")`, never rejected. A key
  with both headers attaches the invoice line to the invoice and the return line to the return;
  no `ambiguous-document` rejection.
- **Fingerprint**: `sales_invoice`/`sales_return` branches add `tax_amount`; `pharmacy` adds
  `type_value`; `sales_line` hashes `price_was_null` and drops retired `vat_amount`; a new
  `sales_return_line` branch hashes document+line keys, product key, quantity, gross, line
  discount, ordered by `(doc_type, source_key, line source_key)`. Release 1 branches and prior
  Release 2 branch order are preserved; `sales_return_line` is appended last. See
  [data-model.md](data-model.md) §2.

### 2. Shared inventory-line table

- `salesReturnLine` may share its `object` with `purchaseLine`; the validator performs no
  object-uniqueness check between line entities and requires no line-level filter. Both entities
  are authorized against the existing allowlist individually; the shared object is already
  Release-1 allowlisted, so production needs no new allowlist object for return lines. Two
  entities on one object are valid as long as each entity's own identifier/column/filter/linkage
  rules pass.
- **`purchaseLine` untouched**: same mapping, table, mapper, sync method (`SyncLinesAsync`),
  staging and deletion. The purchase line sync already skips rows whose header is not a synced
  purchase document (`non-purchase-document` note), so return lines beside purchase lines are
  expected and ignored.
- **Foreign-line skip without rejects**: in the return-line sync, a row whose `documentKey` is
  null or does not resolve to a synced return header is skipped before mapping/change-marker/
  reject counting. A line whose header is not a synced sales return is neither a reject nor a
  Data-quality issue nor counted against `MaxRejectedRows`. Same skip in the reconciliation
  source read.
- **Validator**: `salesLine.documentKey` arity must match `salesInvoice.key` **only**;
  `salesReturnLine.documentKey` arity must match `salesReturn.key` **only**; missing
  `documentKey`, arity mismatch, or invalid `multiply` rejects the map. `salesReturnLine.grossAmount`
  must use `multiply` with exactly two valid columns (quantity × verified price); the placeholder
  price-like column is simply never mapped/read. `multiply` is allowed on
  `purchaseLine`/`salesLine`/`salesReturnLine` `grossAmount` only.
- **Bounded read**: return lines are read through `KeysetPager` using the map's `key`/`pageColumn`
  and change strategy (change predicate applied when incremental); every page is bounded by
  `Sync__PageSize` and the command timeout, the read is never an unbounded query, and foreign
  rows are discarded in memory before mapping. No join/filter to the header table is issued.
  The entity's essential items are `key`, `pageColumn` (composite key only), `documentKey`,
  `grossAmount` (`SalesEntityRequirements.Line`).

### 3. Independent source-side recomputation

- `SalesReconciliation` source side performs fresh guarded keyset-paged reads through
  `IMabnaReader`: invoice headers (`salesInvoice`, incl. `tax`), return headers (`salesReturn`,
  incl. `tax`), invoice lines (`salesLine`, attached only to invoice header keys) and return
  lines (`salesReturnLine`, attached only to return header keys). It uses the sync row mappers
  and `SalesSourceTotalsCalculator` in C#; it shares no SQL with `mabna.fn_sales_totals`.
- `SalesSourceTotalsCalculator` uses header tax: `vatInvoice = Σ invoice header tax`,
  `vatReturn = Σ return header tax`, `vat = vatInvoice − vatReturn`, over non-cancelled headers
  of the month (whole-document filter for `--pharmacy`; product filter leaves VAT null because
  header tax cannot be split by product). Mapped-null header tax is 0. `withTax` is not a
  reconcile metric but equals `net + vat` when both are available.
- System side `fn_sales_totals` computes VAT from the same headers independently; with
  `p_product_key IS NOT NULL` it returns NULL for vat columns. Both sides yield identical
  decimals for net/gross/returns/discounts/vat; unavailable metrics (including product-filter
  VAT) are logged `unavailable`, never a pass, outcome not `pass`, exit 1.

### 4. Upgrade path (migration 0015 → next full sync)

- Migration 0015 creates `mabna.sales_copy_format` (`id smallint PRIMARY KEY CHECK (id = 1)`,
  `format smallint NOT NULL`, `signatures jsonb NOT NULL DEFAULT '{}'::jsonb`) and inserts
  `(1, 1)` if absent (idempotent); existing unreleased installs get `signatures` via
  `ADD COLUMN IF NOT EXISTS`. New code's current format is 2.
- When `format < 2` (or the row is missing) saved signatures are treated as never read. Map
  reasons always win; otherwise a usable item whose per-table signature is missing (never read)
  or differs gives `resync-required` only for the figures that depend on it (confirming tax does
  not hide net; confirming a representative hides nothing). `reconcile sales` records only the
  affected metrics `unavailable` with that reason, does not pass and exits 1 through the same
  `SalesMetricAvailability.Evaluate` as Overview. Purchasing figures and Data sync job history
  are unaffected. No stored-data checks: blank customer types on every row yield active `0` /
  top `[]` / non-pharmacy `0`; a values-only customerTypes change needs no resync.
- The sync reads the marker and signatures inside its transaction and forces a full read of
  mapped sales entities only when the marker is stale/missing or an entity actually mapped/read
  in this run has a usable item/filter/rule/column signature differing from its saved value
  (missing saved value = never read); an entity not read never forces it. A full read replaces
  header tax, drops old return rows from `sales_line` via the unseen-key diff, fills
  `sales_return_line`, applies the return finality filter, refreshes pharmacy type and clears
  retired `vat_amount`; every successful sync writes the resulting per-table signature map in the
  same transaction (removing signatures of tables not in the current mapping, keeping incremental
  signatures, replacing fully-read ones), including when no table was fully read and for a map with
  no sales entity (empty map, no failure), and sets `format` to 2 only when at least one sales
  entity is mapped and every mapped sales entity has a recorded full load. Any failure rolls back
  data, signatures and format. After a successful full read nothing is forced on the next sync. A
  stale copy with no mapped sales entities keeps format 1 until sales entities are mapped and synced.
- Never between migration and sync: no zero tax (VAT is suppressed), no net sales without
  returns (net family suppressed). Saved signatures hold source column names and are never
  exposed through any API, log or error message. Tests cover migration text/idempotency,
  canonical signature equality and change detection, per-figure resync, forced-full sync,
  incremental/rollback behavior and fingerprint parity.

### 5. Old maps still load

- Release-1-only maps: unchanged load/validate/sync; no sales figures.
- 010-style maps with `salesLine.vat` (and without `salesReturnLine`, `tax`, `customerTypes`):
  still parse and validate (`vat` remains an accepted parsed field, ignored by `SalesMapping`,
  never read or stored; `tax`/`customerTypes`/`salesReturnLine` absent are valid optional
  items). Sync succeeds for mapped entities, but net/gross/returns/discounts and dependent
  figures are unavailable (`salesReturnLine` missing → `source-item-unmapped`) and VAT/with-tax
  are unavailable (header `tax` missing → `source-item-unmapped`); no figure is ever computed
  from a retired line VAT or from a missing return-line table. Release 1 authorization,
  guards and allowlist behavior are unchanged.
- Validation additions apply only when a new item is present: invalid `salesReturnLine`
  linkage/arity/multiply, invalid `customerTypes` shape (invalid shape always rejected; a
  `confirmed`/`corrected` `customerTypes` with no pharmacy value rejected; `candidate`/`unknown`
  without values accepted for loading but unusable).

### 6. NULL-price vs NULL-quantity lines

- Scope: sales-invoice lines (`salesLine`) only. A row with a usable mapped quantity column
  whose quantity value is non-null, and whose mapped gross input(s) are all NULL (single amount
  column NULL, or any `multiply` factor NULL), is imported with its parsed quantity, gross
  amount 0, and `price_was_null = true`; it is not rejected and contributes 0. A non-numeric
  gross/price/quantity remains a reject (`amount-invalid` / `quantity-invalid`). If quantity is
  NULL or no quantity column is mapped, today's behavior stays (`amount-invalid` when the
  amount cannot be computed; a NULL quantity beside a valid price is stored NULL with the valid
  amount). NULL product keeps today's behavior (`sales-line-unknown-product`). Negatives keep
  today's rejection. Return lines keep the strict rule: any NULL amount/price factor rejects
  `amount-invalid`.
- Data quality: new rule `SLP2` / `sales-line-null-price` over non-cancelled invoice lines
  where `price_was_null` is true, scope `sales_line` + document/line ids, field `price`
  (Persian label added), affected report `overview-sales`; exact count, up to 10 examples.

### 7. Customer type on the customer master

- Map: optional `pharmacy.type` `{ column, status }` and top-level `customerTypes`
  `{ pharmacyValues: [<string|number>...], status }`. Values normalize via the row mapper's
  text conversion (trim; numeric invariant text). Sync stores the raw trimmed text in
  `mabna.pharmacy.type_value` (`NULL` when missing/blank/unmapped). The master is read in full
  every sync with key diff, so a changed type or re-sync updates it; a removed master detaches
  documents as today.
- Classification is applied at query time from the stored raw value plus the map's
  `pharmacyValues` passed as a parameter (changing the mapping needs no re-sync):
  **pharmacy-kind** = master row exists and `type_value = ANY(pharmacyValues)` (case-sensitive
  trimmed text); **known non-pharmacy (other/staff)** = master row exists, `type_value` is
  non-null/non-blank and not in `pharmacyValues`; **unknown** = key missing from master or
  `type_value` NULL/blank. Unknown stays in company totals, is excluded from active/top
  pharmacies and the non-pharmacy line; known non-pharmacy is excluded from active/top
  pharmacies and included in the non-pharmacy line; pharmacy-kind is in all. This three-kind
  rule is final and the spec wording is aligned to it (research R8).
- SQL: `fn_active_pharmacies(year, month, pharmacy_values)` and
  `fn_top_sales_pharmacies(year, month, limit, basis, pharmacy_values)` filter to
  pharmacy-kind; new `fn_non_pharmacy_net_sales(year, month, basis, pharmacy_values)` sums net
  sales of known non-pharmacy customers' non-cancelled documents (invoices − returns by own
  document date), excluding unknown keys. Company totals/top products/comparison/trend keep
  every kind. The non-pharmacy line and top pharmacies are available only when net, the
  customer-type mapping (`pharmacy.type` + `customerTypes` + pharmacy master) and both header
  `pharmacyKey` fields are usable; an unusable header pharmacy key makes `activePharmacies`,
  `topPharmacies` and `nonPharmacyNet` unavailable with their own reasons.
- Single-column keys: `pharmacy`/`salesRepresentative` keep single-column keys; `pageColumn` is
  optional, used when mapped and usable, otherwise paging falls back to the key column with no
  skip. A composite key without a usable `pageColumn` still skips the entity with the existing
  Data sync warning (unchanged code path; add tests and example-map coverage).

### 8. Simulator shapes and test flows

The tracked `deploy/mabna-sim/example/` capture, seedgen, maps and allowlist are extended with
made-up `Sim*` names only (details in [research.md](research.md) R11 and
[data-model.md](data-model.md) §9): return lines in the shared `dbo.SimInvDocItem` beside
purchase lines, with new `Sim*` sales-side columns (`SimLineId`, `SimProductId`,
`SimLineDiscount`, `SimPrice`, `SimPlaceholderPrice`, composite document keys) added beside the
unchanged purchase example columns; sales returns in the shared purchase-header table
`dbo.SimInvDoc` (op filter + `Ne 0` finality) with composite business keys colliding with an
invoice line's document key; header tax columns; returns without representative; not-final
returns; placeholder price column beside the verified price column; unusual return type; no
original-invoice link; NULL-price invoice line; three customer types plus blank/NULL-type and
missing-master rows with non-pharmacy sales large enough to enter the top 5; single-column keys
with unique page columns; new map/allowlist contract. Tester flows with exact commands and
proving assertions are in [quickstart.md](quickstart.md); they include a flow that captures
Release 1 purchase fingerprint row counts and Overview purchasing payload before, then proves
them identical after syncing the sales entities. The named
`backend/Zharfa.Api.Tests/Purchasing/Release1PurchasingPathTests.cs` suite (plus named cases in
existing purchasing tests and `SyncFingerprintMigrationTests`) is the automated companion:
`purchaseLine` sync skips return lines with no rejects, and purchase mapping, fingerprint,
Overview and reconcile are unchanged.

### 9. Work split for tasks (small, independently testable slices)

Proposed task order (tasks.md will number these in this order):

1. **Map model + parser + validator** (new fields/entities/top-level item, old-map acceptance,
   validation rules, entity requirements) — unit tests only; no DB.
2. **Row mappers** (return line multiply/NULL strictness, header tax, return no representative,
   NULL-price sales line, customer type) — pure unit tests.
3. **Migration 0015 + SQL functions** (tables/columns/constraints, `fn_sales_lines`,
   `fn_sales_totals` incl. `with_tax`, `fn_active_pharmacies`, `fn_top_sales_pharmacies`,
   `fn_top_sales_products`, `fn_non_pharmacy_net_sales`, `fn_sales_trend`,
   `fn_sync_fingerprint`, data-quality constraint; migration copied to test output, named
   Release 1 fingerprint cases) — textual migration/fingerprint tests.
4. **Sync engine** (return-line sync + shared-table skip + collision attachment, header tax,
   return representative NULL, forced-full copy format + marker write, NULL-price flag, type
   column, new staging/deletion/counts, `sales_return_line` relink and separate cascade
   counters, Data sync logical table, named Release 1 purchasing-path regression suite) — code
   review + unit tests of pure helpers/mapping; simulator flows later.
5. **Availability + independent recomputation + reconciliation** (per-figure dependencies incl.
   `withTax`, `nonPharmacyNet`, `resync-required`, header-tax VAT, product-filter VAT,
   calculator, source reads) — unit tests.
6. **Overview API + Data quality + frontend** (`withTax`, `nonPharmacyNet`, reason rendering,
   separate with-tax card/label, non-pharmacy line, Data quality catalog/rule/example,
   `sales_return_line` label) — contract/reflection/tsx tests + build.
7. **Simulator example/schema/seedgen/map/allowlist + quickstart** — regenerate from example
   capture; tester flows.
8. **Documentation and records** (`docs/metrics/sales.md`, `AGENTS.md` Workflow first two
   bullets to Claude Code, `specs/010-real-sales-data/source-verification.md` statuses/answers,
   T063 sales part done with vendor-balance open, `.ainative/project.yaml` comments if needed) —
   review + leak check.
9. **Owner/orchestrator step (not a worker)**: production-mode real-month `reconcile sales`
   with the owner-approved map, record pass/fail only in the verification record, approve live
   statuses. Plan leaves the live map candidate.

Each slice compiles and its unit tests pass on its own; Release 1 tests remain untouched and
green after every slice.

## Project Structure

### Documentation (this feature)

```text
specs/011-sales-returns-and-tax/
├── plan.md            # this file
├── research.md        # decisions and rationale
├── data-model.md      # schema, ingestion, metrics, availability, quality
├── contracts/
│   ├── source-map.md  # map contract additions/changes
│   ├── api.md         # additive Overview/Data sync/Data quality contract
│   └── cli-and-config.md
├── quickstart.md      # tester flows with exact commands and proving assertions
└── tasks.md           # created by /speckit.tasks (not this command)
```

### Source Code (repository root, existing structure)

```text
backend/Zharfa.Api/
├── Mabna/Sync/
│   ├── SourceMap.cs                 # parse salesReturnLine, tax, pharmacy.type, customerTypes
│   ├── SourceMapValidator.cs        # linkage/multiply/customerTypes validation, shared object
│   ├── SalesMapping.cs              # return-line source, tax, type, retired vat; pageColumn fallback
│   ├── SalesEntityRequirements.cs   # ReturnLine essentials; tax/type not essentials
│   ├── SalesRowMapper.cs            # return lines, header tax, NULL-price, customer type
│   └── SyncRunner.cs                # return-line sync/table/collision/skip/forced-full marker
├── Purchasing/
│   ├── SalesMetricAvailability.cs   # dependencies, withTax, nonPharmacyNet, resync-required
│   ├── SalesOverviewService.cs      # with-tax, non-pharmacy line, copy-format gate
│   ├── SalesSourceTotalsCalculator.cs # header tax, product-filter VAT none
│   ├── SalesReconciliation.cs       # source reads return lines + header tax, copy gate
│   └── SalesOptions.cs              # unchanged
├── DataQuality/
│   ├── DataQualityCatalog.cs        # sales-line-null-price, price label
│   ├── DataQualitySql.cs            # SLP2 rule
│   └── DataQualityService.cs        # examples (existing join covers sales_line)
└── Controllers/PurchasingOverview... # unchanged endpoint; payload gains fields

backend/Zharfa.Api.Tests/
├── Sync/SalesMappingTests.cs / SalesExampleMapTests.cs / SourceMapValidationTests.cs
├── Purchasing/SalesMetricAvailabilityTests.cs / SalesSourceTotalsCalculatorTests.cs
│   / SalesReconciliationTests.cs / SalesOverviewContractTests.cs / SalesOverviewTotalsAvailabilityTests.cs
│   / Release1PurchasingPathTests.cs
├── DataQuality/DataQualityCatalogTests.cs / DataQualitySqlTests.cs
└── Migrations/SyncFingerprintMigrationTests.cs (+ 0015 tests)

db/migrations/0015_sales_returns_and_tax.sql   # new, forward-only, idempotent

deploy/mabna-sim/
├── example/schema-capture.example.txt          # shared line/header shapes, tax, type, page cols
├── example/sales-source-map.example.json       # new contract (Sim* names)
├── example/sales-allowlist.example.txt         # objects already listed; verify complete
├── seedgen.py                                  # Sim* sales shapes
└── README.md                                   # scenario documentation

frontend/src/
├── pages/OverviewPurchasing.tsx                # with-tax card, non-pharmacy line, new reasons
└── services/api.ts                             # additive types

docs/metrics/sales.md                           # confirmed definitions
AGENTS.md                                       # Workflow first two bullets -> Claude Code
specs/010-real-sales-data/source-verification.md # statuses/answers (logical names only)
specs/010-real-sales-data/tasks.md               # T063 sales part done; vendor-balance open
```

**Structure Decision**: reuse the existing ASP.NET Core solution, React app, simulator tooling
and xunit test project exactly as laid out by specs 002–010; no new projects, packages or
endpoints.

## Contracts summary

- **Source map** ([contracts/source-map.md](contracts/source-map.md)): adds `salesReturnLine`,
  `salesInvoice.tax`, `salesReturn.tax`, `pharmacy.type`, `pharmacy.pageColumn` optional,
  `salesRepresentative.pageColumn` optional, top-level `customerTypes`; retires `salesLine.vat`;
  documents finality filter, no representative on returns, shared object with `purchaseLine`,
  linkage/arity and multiply rules, essential items, old-map compatibility.
- **API** ([contracts/api.md](contracts/api.md)): `GET /api/overview/purchasing` additive fields
  `sales.totals.withTax`, `sales.nonPharmacyNet`, new reason `resync-required`; Data sync table
  `sales_return_line`; Data quality issue type `sales-line-null-price`; purchasing unchanged.
- **CLI/config** ([contracts/cli-and-config.md](contracts/cli-and-config.md)): `reconcile sales`
  reads return lines/header tax independently; VAT unavailable for `--product` (run not `pass`,
  exit 1); stale/missing signatures mark only dependent metrics `resync-required` through the
  shared evaluation; no new configuration keys.

## Risks

- **Old copy/shortcut risk**: per-table fully-read signatures in `sales_copy_format` are
  load-bearing; if any path reads the copy without the evaluation (reports later),
  net-without-returns or a stale zero discount/tax returns. Mitigate by keeping the signature
  comparison inside `SalesMetricAvailability.Evaluate` (shared by Overview and `reconcile sales`)
  and the forced-full check in the sync transaction, and testing both. Saved source column names
  must never be exposed in an API, log or error message.
- **Fingerprint regression**: 0015 rewrites `fn_sync_fingerprint()`; keep Release 1 prefix
  verbatim and extend the migration text test (mirrors T078/T082).
- **Shared-table volume**: return-line reads scan the whole shared table in full strategy; keep
  keyset paging/page size/timeout and skip before mapping. Incremental change strategy on the
  real map narrows the read.
- **SQL signature changes**: `fn_sales_lines`/`fn_sales_totals`/`fn_active_pharmacies`/
  `fn_top_sales_pharmacies` signatures change; 0015 must drop dependencies safely and recreate
  all consumers in order (idempotent), never editing 0013/0014.
- **Customer-type rule**: see R8; the three-kind rule is final and the spec wording is
  aligned (non-blank non-pharmacy values are known other/staff; blank/NULL or missing master
  is unknown).

## Complexity Tracking

No constitution violations; no added projects or packages.
