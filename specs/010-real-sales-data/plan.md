# Implementation Plan: Real Sales Data (Release 2, Phase 8)

**Branch**: `zharfa-prd-phase-8` | **Date**: 2026-12-19 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/010-real-sales-data/spec.md` · Phase ref `zharfa-prd.phases.md#8` · Governing PRD `zharfa-prd.md` v4.0 (F34, F35 AC1/AC4/AC5, F19 AC1) · Rules `AGENTS.md`

## Summary

Extend the verified Release 1 read-only Mabna pipeline to the seven Release 2 sales and receivables
source items: candidate-map them off-site, hold synthetic data for every table in the simulator,
sync them with the existing guarded connector, sync engine and Data sync page, extend Data quality
with four stable sales issue types, define net sales once in `docs/metrics/sales.md`, and show
verified net sales next to purchases on the Overview. Nothing from Release 1 changes.

Technical approach (details in [research.md](research.md)):

- **Verify before use, per figure.** Reuse the spec 003 source-map contract and status gate. The
  seven Release 2 logical entities (`pharmacy`, `salesRepresentative`, `salesInvoice`, `salesReturn`,
  `salesLine`, `receivableDocument`, `receivableCheque`) join the map as optional candidates with
  status `unknown`/`candidate`. Production uses only `confirmed`/`corrected` items and only those
  objects join the live allowlist; the simulator/demo uses the committed `Sim*` example map. Every
  Overview figure has its own dependency set, so one unverified item blanks only the figures that
  need it (R1–R3).
- **Reuse the sync engine unchanged in shape.** Add the Release 2 logical tables to `SyncRunner`
  with the existing per-table change strategies (`rowversion`, `modifiedAt`, `idWatermark`, `full`),
  key-diff deletion detection, full-read line replacement, one PostgreSQL transaction and
  job/log/failure semantics. Restore and extend the reserved `mabna` tables, never replace them
  (R4–R7).
- **Storage and migrations.** Forward-only, idempotent `0012_real_sales_sync.sql` (new synced copy
  tables, reserved-table seed of the new `sync_log.table_logical` values, metric helpers) and
  `0013_sales_kpis.sql` (single-definition metric functions, sealed `fn_sales_*`, fingerprint
  extension, quality support, additive `reconciliation_run.metric`/`filter_kind` extensions for
  `pharmacy`, and `data_quality_issue` record-kind/scope columns). Exact column sets in
  [data-model.md](data-model.md).
- **One sales definition.** `docs/metrics/sales.md` is the single definition: net sales =
  non-cancelled sales invoices − sales returns, net of line and document discounts under the
  verified basis, excluding VAT, by document date (a return in its own document month). Gross,
  returns, discounts, VAT, pharmacy count and top lists are separate figures; net sales may be
  negative; no pre-discount amount is displayed (when one is needed it is computed server-side,
  invoice-only — invoice gross before discounts plus invoice discounts, never return discounts). The
  basis comes from the sales-specific map item `salesDiscountBasis` (value + status), independent
  of purchasing; `Sales__DiscountBasis` defaults to it. Discount allocation reuses the exact-share
  rule verified for purchasing (R8–R10).
- **Reconciliation CLI.** Extend `reconcile` with `reconcile sales --month YYYY-MM
  [--pharmacy key | --product key] [--basis line|lineAndDocument] [--show-amounts]`, mirroring
  `reconcile purchasing`: system side reads `mabna.fn_sales_totals`, source side independently
  reads guarded source rows and sums in C# (`SalesSourceTotalsCalculator`). Logs
  `reconciliation_run` rows (including `filter_kind` `pharmacy`) and a mismatch audit row; sales
  uses strict unavailable handling (an unavailable metric blocks sign-off, keeps the run outcome
  not `pass`, exits non-zero) via an opt-in comparator flag; Release 1 commands keep their
  behavior. Exit 0/1/2 (R11).
- **Data quality.** Add four stable issue types to `DataQualityCatalog`/`DataQualitySql`: non-cancelled
  sales line without a known product; non-cancelled sales document without a known pharmacy;
  non-cancelled receivable document without a known pharmacy; non-cancelled receivable cheque
  without a known pharmacy. Existing seven types and counts unchanged (R12).
- **Overview.** Extend `GET /api/overview/purchasing` (same permission/role gate, unchanged
  purchasing figures) with a sales section: net sales, previous-Jalali-month comparison, 12-month
  trend, active pharmacies, top 5 pharmacies and top 5 products by net sales, and a per-figure
  `unavailable` list with reason codes. Frontend reuses `KpiCard`, `TrendChart`, `TopList`,
  `JalaliMonthPicker`, `UnavailableNote`, `LastSyncIndicator`; no new packages (R13–R14).
- **Off-site verification deliverables.** `specs/010-real-sales-data/source-verification.md`
  (logical names only, all candidate/unknown), checklist §7.9 in
  `specs/002-mabna-accounting-connector/onsite-checklist.md`, and a gitignored visit runbook under
  `scratch/onsite-2026-12/` covering §7.7, §7.8, the one-month vendor-balance reconcile and §7.9.
  The on-site exit criterion stays unticked until the visit (R15). Candidate inputs are read from
  the main checkout's read-only gitignored `scratch/` (`../../../zharfa/scratch/`: schema metadata
  notes, `mabna-capture-output/` row counts, `onsite-2026-12/`); the real source map stays under
  gitignored `deploy/mabna-config/` or `scratch/` with a distinct name, never under
  `deploy/mabna-sim/generated/`.

## Technical Context

**Language/Version**: C# .NET 10 (`net10.0`), TypeScript 7 / React 19, SQL (PostgreSQL 18; T-SQL SELECTs
generated by the existing connector only)

**Primary Dependencies**: ASP.NET Core Web API, Npgsql + EF Core, Microsoft.Data.SqlClient (spec 002
connector), Vite 8 + Tailwind 4. **No new packages** in backend, tests, frontend or simulator.

**Storage**: PostgreSQL 18. Existing schema `mabna` gains `sales_document`, `sales_line`, `pharmacy`,
`sales_representative`, `receivable_document`, `receivable_cheque`; the reserved `sync_job`,
`sync_log`, `source_record`, `reconciliation_run`, `data_quality_issue` are extended. Source is Mabna
SQL Server (read-only): `deploy/mabna-sim/` synthetic simulator in development, live Mabna database
on-site only.

**Testing**: xunit 2.9 in `backend/Zharfa.Api.Tests` — pure logic only, no DB or network. End-to-end
flows run with Docker Compose + simulator per [quickstart.md](quickstart.md). Frontend checked by
`tsc -b` + Vite build and quickstart UI steps.

**Target Platform**: Linux containers with Docker Compose on the company LAN server; WebView2 desktop
shell unchanged.

**Project Type**: Web application (ASP.NET Core API + React SPA) plus the CLI mode of the same API
for reconciliation.

**Performance Goals**: Overview API p95 < 2 s with three years of synced data (SC-010), seeded and
measured on the simulator; full-volume first sync (including sales tables) ≤ 30 min on the
simulator seeded at the 2026-11 capture's full sales volume in demo mode (`Sim*` synthetic data,
not a production-mode real-data install); later "Sync now" ≤ 15 min (FR-011); each source query
under its 60 s timeout.

**Constraints**: Mabna read-only (login primary, guard + allowlist secondary); never read or
allowlist `HOST_ID()`-filtered views; real and synthetic data never mix; no real Mabna names, rows
or amounts committed; all KPIs computed server-side; Persian RTL, Jalali dates, Persian digits,
Rial («ریال»); migrations forward-only, idempotent; next migrations `0012` then `0013`.

**Scale/Scope**: 20 concurrent users. Seven new logical source tables (sales invoice, sales return,
sales line, pharmacy, sales representative, receivable document, receivable cheque). Full-volume
simulator: tens of thousands of sales documents, hundreds of thousands of sales lines. One extended
Overview endpoint/page, two extended admin pages (Data sync row counts, Data quality types), one
extended CLI command. Sales report pages, pharmacy pages, receivables formulas, Sales role, AI and
laptop delivery are out of scope.

**Unknowns**: None blocking planning. On-site verification items (true source objects, columns,
codes, change markers, shared product master, sales VAT/discount/return-month treatment, amount
unit) are configuration enforced by the source-map status gate (research R1–R3, R8, R15). The
remaining design assumptions are recorded in research.md.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

`.specify/memory/constitution.md` is still the unfilled template, so the binding gates are
`AGENTS.md`, `zharfa-prd.md` v4.0 and `zharfa-prd.phases.md#8`.

| Gate (AGENTS.md / PRD) | Pre-design | Post-design | How the design satisfies it |
|---|---|---|---|
| Mabna read-only; login primary, guard + allowlist secondary | Pass | Pass | All reads go through `IMabnaReader`; new map objects must be on the allowlist and pass `MabnaObjectPolicy` (R3, contracts/source-map.md) |
| Never read or allowlist `HOST_ID()`-filtered report views | Pass | Pass | Map entries with `hostFiltered` true/missing are rejected for every new entity; views require explicit `false` |
| Reports never built on assumed Mabna structures | Pass | Pass | Per-figure `MetricAvailability`: production uses only `confirmed`/`corrected` items, otherwise "data unavailable" |
| Sync via reserved `SourceRecord/SyncJob/SyncLog`; reports read synced copy | Pass | Pass | Reserved tables extended; Overview reads `mabna.*` only; no per-request Mabna queries |
| Every reconciled metric matches the source; mismatch blocks sign-off | Pass | Pass | `reconcile sales` exits 1 and writes `reconciliation_run` + audit on mismatch; an unavailable sales metric also blocks sign-off, keeps the run outcome not `pass`, and exits non-zero via an opt-in strict comparator flag without changing Release 1 commands (R11) |
| Separate financial formulas; no price difference as profit | Pass | Pass | Net sales, cash received and receivables balance remain separate; only net-sales family defined now; price difference never profit ([docs/metrics/sales.md] plan) |
| All authorization and KPI calculations server-side | Pass | Pass | Existing Overview permission policy; SQL metric functions; CLI uses server config; UI only hides/renders |
| Secrets in env only; never in repo/bundle/logs | Pass | Pass | No secrets added; errors scrubbed with `RedactionHelper` |
| Real and synthetic never mix | Pass | Pass | Mode-gated map/allowlist; `Sim*` example map only in demo; production never reads `db/seed` |
| Persian-first RTL, Jalali, Rial | Pass | Pass | Persian normalization (`PersianText`), Jalali conversion at ingestion, stored Jalali month, Persian digits, «ریال» |
| Prefer existing abstractions; justify dependencies | Pass | Pass | Reuses connector, sync engine, source-map contract, reconciliation CLI, Data quality engine, Overview service/components; zero new packages |
| Update docs when behaviour changes | Pass | Pass | `docs/metrics/sales.md`, `source-verification.md`, checklist §7.9, visit runbook, README/CHANGELOG/deploy docs |
| Release 1 behavior unchanged | Pass | Pass | Additive migrations; existing tables/endpoints/figures untouched; regression flows in quickstart |

No violations; Complexity Tracking is empty.

## Project Structure

### Documentation (this feature)

```text
specs/010-real-sales-data/
├── spec.md
├── plan.md                    # this file
├── research.md                # Phase 0: decisions R1–R16
├── data-model.md              # Phase 1: tables, metrics, availability, quality
├── quickstart.md              # Phase 1: validation flows 0–12
├── source-verification.md     # committed logical record (candidate/unknown; no real names)
├── contracts/
│   ├── source-map.md          # Release 2 entities + validation rules
│   ├── api.md                 # extended Overview, sync, data-quality contracts
│   └── cli-and-config.md      # reconcile sales CLI + config keys
├── checklists/
├── benchmark.md               # sync full-volume + Overview latency record (T058, T068)
└── tasks.md                   # task list T001–T069
```

### Source Code (repository root)

```text
backend/Zharfa.Api/
├── Mabna/Sync/
│   ├── SourceMap.cs                   # + seven Release 2 entities, salesDiscountBasis, productMaster
│   ├── SourceMapValidator.cs          # + Release 2 validation rules 1–8
│   ├── SalesMapping.cs                # new: logical sales entities from SourceMap
│   ├── SalesRowMapper.cs              # new: mapped rows → synced records (dates, normalization, signs)
│   ├── SyncRunner.cs                  # + Release 2 table sync methods (masters, documents, lines, receivables)
│   ├── SyncModels.cs                  # + logical table names and sync order
│   ├── SyncPreflight.cs / SyncCoordinator.cs / SyncJobStore.cs  # + production gate/table counts
│   └── (PurchaseMapping/RowMapper, VendorFinancialMapping/RowMapper unchanged)
├── Purchasing/
│   ├── SalesOptions.cs                # new: Sales__DiscountBasis configuration/default/mismatch refusal
│   ├── SalesOverviewService.cs        # new: sales section of Overview, per-figure availability
│   ├── SalesMetricAvailability.cs     # new: per-figure dependency map for sales
│   ├── SalesReconciliation.cs         # new: reconcile sales CLI command, logging, exit codes
│   ├── SalesSourceTotalsCalculator.cs # new: independent C# recomputation from source rows
│   ├── ReconcileCommandLine.cs        # + sales command parse (mirrors purchasing/vendor-balance)
│   ├── ReconcileCli.cs                # + sales dispatch
│   ├── PurchasingOverviewService.cs   # + compose sales section; purchasing figures unchanged
│   ├── DiscountAllocator.cs           # reused exact-share allocation for sales lines
│   ├── ReconciliationComparator.cs    # + opt-in strict unavailable handling for sales; Release 1 default unchanged
│   ├── MetricAvailability.cs          # unchanged purchasing rules
│   └── (PurchasingReconciliation.cs, VendorBalanceReconciliation.cs unchanged)
├── DataQuality/
│   ├── DataQualityCatalog.cs          # + 4 sales issue types (stable ids, examples, affected reports)
│   ├── DataQualitySql.cs              # + 4 sales rules; existing rules untouched
│   ├── DataQualityService.cs          # + sales/receivable record kinds and example display names
│   └── DataQualityValidator.cs        # unchanged runner
├── Audit/
│   └── ReportKeys.cs                  # + overview-sales and receivables placeholder key
├── Controllers/
│   ├── OverviewController.cs          # GET /api/overview/purchasing now includes sales section
│   ├── SyncAdminController.cs         # unchanged endpoints; per-table counts include new tables
│   └── DataQualityController.cs       # unchanged endpoints; catalog serves new types
├── Program.cs                         # + CLI dispatch for reconcile sales + SalesOptions validation
└── Data/MigrationRunner.cs            # unchanged

backend/Zharfa.Api.Tests/
├── Mabna/MabnaGuardTests.cs           # + Release 2 non-allowlisted table and HOST_ID() view refusal
├── Sync/SourceMapValidationTests.cs   # + seven sales entities validation and salesDiscountBasis
├── Sync/SourceMapGuardTests.cs        # new/extended: map allowlist, hard exclusion, HOST_ID() view refusals
├── Sync/CompositeKeySourceMapTests.cs # extended: composite sales keys, documentKey linkage, example map
├── Sync/SalesMappingTests.cs          # new: row mapping, composite keys, date formats, ي/ك, sign
├── Sync/SalesIncrementalPlannerTests.cs # new: four strategies, key-diff deletes, full line replace
├── Sync/SalesSyncOrderTests.cs        # new: logical table order, optional entities skipped
├── Sync/SalesExampleMapTests.cs       # new: committed Sim* example map/allowlist and status-column check
├── Purchasing/SalesMetricAvailabilityTests.cs # new: per-figure dependency matrix
├── Purchasing/DiscountAllocationTests.cs # + sales allocation cases
├── Purchasing/SalesDiscountBasisTests.cs # new: Sales__DiscountBasis parse/default/mismatch refusal
├── Purchasing/SalesSourceTotalsCalculatorTests.cs # new: independent totals
├── Purchasing/SalesReconciliationTests.cs # new: CLI parse/compare/log/exit codes + strict unavailable
├── Purchasing/ReconciliationComparatorTests.cs # existing purchasing default behavior unchanged
├── Purchasing/SalesComparisonMathTests.cs # new: zero base, negative net, tie-break
├── Purchasing/SalesOverviewContractTests.cs # new: additive sales payload, availability, no pre-discount field
├── Security/PermissionMatrixTests.cs  # extended: no new role/permission, Admin-only admin APIs
├── DataQuality/DataQualityCatalogTests.cs # + 4 types present, Release 1 types unchanged
├── DataQuality/DataQualitySqlTests.cs     # + sales rule SQL shape/guards/cancelled exclusion
├── Audit/AuditActionsTests.cs         # + ReportKeys list (overview-sales, receivables)
└── (existing suites unchanged)

db/migrations/
├── 0012_real_sales_sync.sql           # new synced tables, reserved-table extensions
└── 0013_sales_kpis.sql                # sales metric functions, fingerprint, reconciliation/quality CHECK extensions

docs/metrics/
├── purchasing.md                      # unchanged
├── vendor-financials.md               # unchanged
└── sales.md                           # new single definition document

deploy/mabna-config/ (gitignored)      # real source map (distinct name) and live allowlist; never under mabna-sim/generated

deploy/mabna-sim/
├── gen_schema.py / gen_seed.py / seedgen.py / check_order.py / depclosure.py / dq_bad_records.py # extended for sales roots, quality and full volume
├── example/sales-source-map.example.json  # new: made-up Sim* names incl. salesDiscountBasis, all candidate/unknown
├── example/sales-allowlist.example.txt    # new: Sim* objects only
├── example/sales-seed-map.example.json    # new (optional): made-up seed hints
└── generated/ (gitignored)            # simulator Sim* map/allowlist, roots, full-volume/three-year scenarios, benchmark scripts; never the real map

frontend/src/
├── pages/OverviewPurchasing.tsx       # + sales KPI cards, comparison, trend, active pharmacies, top lists
├── pages/DataSync.tsx                 # + Release 2 per-table rows
├── pages/DataQuality.tsx              # + Release 2 issue types/examples (generic catalog already driven)
├── components/UnavailableNote.tsx     # used per sales figure
└── services/api.ts                    # extended Overview response types

specs/002-mabna-accounting-connector/onsite-checklist.md   # + §7.9 Release 2 items and accounting questions
scratch/onsite-2026-12/visit-runbook.md                    # gitignored runbook (§7.7, §7.8, vendor-balance, §7.9)
zharfa-prd.phases.md                                       # Phase 8 exit criteria: only proven off-site boxes ticked (T069)
.ainative/project.yaml comment # Phase 8 unit suites stay in the existing test project (T065)
```

**Structure Decision**: Keep the existing web-application layout and feature folders. Release 2 sync
uses the same sync engine and connector; sales-specific mapping and reconciliation sit beside the
purchasing equivalents, and the Overview composes both sections under the existing endpoint and
permission.

## Implementation order (for /speckit.tasks)

1. **Verification scaffolding and map contract**: source-map contract extension, example
   `Sim*` sales map/allowlist, validator and mapping types, checklist §7.9, visit runbook,
   `source-verification.md` candidate record, simulator schema/seed roots and scenario.
2. **Sync foundation**: migration `0012`, logical tables in planner/runner, row mapper, allowlist
   guard tests, Data sync row counts for the new tables.
3. **Metrics and quality**: migration `0013`, `docs/metrics/sales.md`, sales metric functions,
   Data quality catalog/rules, tests.
4. **Reconciliation CLI**: `reconcile sales` parsing, system/source sides, comparator (opt-in
   strict unavailable handling), logging incl. `filter_kind` `pharmacy`, audit, exit codes, tests.
5. **Overview**: extended endpoint payload and `SalesOverviewService`, per-figure availability,
   frontend sales section, Persian/Jalali rendering, comparison/trend/top-list rules.
6. **Benchmark and docs**: full-volume simulator seed + sync benchmark and three-year Overview
   latency recording, README/CHANGELOG, end-to-end quickstart Flows 1–12 on the simulator; Flow 12
   on-site is pending until the visit; polish ticks only proven off-site Phase 8 exit criteria.

## Test flows (summary; full commands in [quickstart.md](quickstart.md))

| Flow | Proves | Spec |
|---|---|---|
| 0 Validation suite | Builds + pure unit tests: guards, map validator, sales mapping/date/ی-ک, planner strategies, availability matrix, discount allocation, totals, comparator, CLI parse, comparison/tie-break, quality catalog | SC-001, SC-006, SC-007 |
| 1 Simulator data | All seven Release 2 tables exist with synthetic rows from committed `Sim*` structure; example map and allowlist use `Sim*` only | US1 AC1–AC3 |
| 2 Guard refusals | Non-allowlisted Release 2 table, non-SELECT and `HOST_ID()`-filtered view refused before connection | US3 AC1–AC4 |
| 3 Sync now | Release 2 row counts per table shown on Data sync page matching simulator; last-sync unchanged | US2 AC1, AC6 |
| 4 Forced failure | Previous data and watermarks unchanged for all tables; failed job with scrubbed error | US2 AC2, SC-002 |
| 5 Change strategies | Incremental equals full for each strategy incl. added/changed/deleted rows; old-document cases | US2 AC3–AC4 |
| 6 Reconcile sales (sim) | Exit 0 with all metrics pass for one month + pharmacy filter; mismatch exit 1 + audit; unavailable item blocks sign-off, run outcome not pass, exit non-zero; `filter_kind` pharmacy logged; Release 1 purchasing unchanged | US4 AC1–AC4, SC-004 |
| 7 Norm/date/month edges | ي/ك normalization; `1403/12/30` and `1404/01/01`; return in own month; negative net month | US4 AC4, AC7 |
| 8 Overview as Manager | Net sales next to purchases; period switch; comparison/trend/active pharmacies/top 5; unavailable per figure; equality with reconciliation; < 2 s with three years of data recorded in benchmark.md | US5, SC-003, SC-010 |
| 9 Data quality | Four Release 2 types with exact counts, examples, affected reports; Release 1 unchanged; failed sync notice | US6, SC-006 |
| 10 Full-volume benchmark | First full load incl. sales ≤ 30 min; later incremental ≤ 15 min; recorded pass/fail; miss blocks sign-off; three-year Overview p95 < 2 s recorded | US7, FR-011, SC-005, SC-010 |
| 11 Authorization & mode | Non-Admin sync/DQ refused; Manager/Admin Overview; production unverified item = "data unavailable"; demo labels; no real names committed | US3, US5 AC6, US6 AC5 |
| 12 On-site (pending) | §7.7/§7.8/§7.9, one-month vendor-balance and real-month net-sales reconciles pass/fail only; statuses recorded logical-only | US8, SC-004, SC-009 |

## Risks

| Risk | Mitigation |
|---|---|
| Real sales structures differ from candidate map (PRD R11) | Map-driven sync and availability; statuses `candidate`/`unknown` unusable in production until confirmed; on-site corrections are map config changes and a reconciliation rerun |
| Sales tables have no usable change marker | All four strategies supported; `full` with key diff still meets the target or the benchmark fails sign-off until corrected |
| Full sales-line volume exceeds §8 targets | Key-diff/full-read measured on simulated full volume; benchmark records fail and blocks sign-off; strategy can be corrected via map without code release |
| Unverified item silently used in a figure | `MetricAvailability` per-figure dependency map tested by matrix unit tests; production map gate |
| Real names/rows leak into repo | Only logical names in committed docs/records; `Sim*` example map; real map under gitignored `deploy/mabna-config/` or `scratch/`, never `deploy/mabna-sim/generated/`; quickstart leak check |
| Receivables sync built but unused | Entities synced and quality-checked only; no receivables formula or figure added before Phase 11 |
| Release 1 regression | Additive migrations; existing functions untouched; quickstart checks Release 1 counts, Overview purchasing totals and reconciliation still pass |

## Complexity Tracking

No Constitution Check violations.
