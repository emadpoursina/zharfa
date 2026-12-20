# Quickstart and Validation Flows: Real Sales Data (Phase 8)

**Feature**: `specs/010-real-sales-data` | **Contracts**: [api.md](contracts/api.md),
[source-map.md](contracts/source-map.md), [cli-and-config.md](contracts/cli-and-config.md) |
**Model**: [data-model.md](data-model.md)

These flows are the tester's end-to-end checks and the PR walkthrough script. Each flow lists the
spec acceptance scenarios it proves and its pass condition. Flows 0–11 run against the
**simulator** (synthetic data, `Sim*` names); Flow 12 is the on-site run and stays pending until
the visit. No real Mabna name, row or amount appears in committed output.

## 0. Prerequisites and setup

- Docker Desktop (Rosetta on Apple Silicon, ≥ 4 GB RAM for SQL Server), .NET 10 SDK, Node 20+.
- Simulator built/regenerated per `deploy/mabna-sim/README.md` with the Release 1 purchasing roots
  plus the seven Release 2 roots and synthetic scenario. Generated files stay gitignored; in a
  fresh worktree copy them from the main checkout if present (adjust path):
  `cp -R ../../../zharfa/deploy/mabna-sim/generated/. deploy/mabna-sim/generated/`.
- Candidate-mapping inputs (2026-11 schema metadata/notes, capture row counts, `onsite-2026-12/`)
  are read-only in the main checkout's gitignored `scratch/` (`../../../zharfa/scratch/`:
  `mabna-schema-verified.md`, `mabna-schema-notes.md`, `mabna-capture-output/`, `onsite-2026-12/`),
  outside this worktree; never copy their real names or rows into committed files.
- Gitignored generated files include the simulator map/allowlist for both release sets: build ONE merged
  map at `deploy/mabna-sim/generated/source-map.json` (the purchase example plus the sales example merged,
  per `deploy/mabna-sim/README.md` "Phase 8 sales scenario" — the dev override
  `docker-compose.purchasing-dev.yml` mounts exactly that path) and the merged example allowlist at
  `deploy/mabna-sim/generated/allowlist.txt`. The committed examples in
  `deploy/mabna-sim/example/` must use `Sim*` names only. The real source map is never stored in
  `deploy/mabna-sim/generated/`; keep it under gitignored `deploy/mabna-config/` or `scratch/` with
  a distinct name.
- `deploy/.env` (gitignored) has `POSTGRES_PASSWORD`, `MABNA_SIM_SA_PASSWORD`,
  `MABNA_SIM_RO_PASSWORD`, `ZHARFA_DATA_MODE=demo`, and `ConnectionStrings__Mabna`.

```bash
docker compose -f deploy/docker-compose.mabna-sim.yml up -d
docker compose -f deploy/docker-compose.yml -f deploy/docker-compose.purchasing-dev.yml up --build -d
curl -s localhost:8080/api/health            # ok, demoData true
```

Helpers (cookie jars per role):

```bash
login() { curl -s -c /tmp/z_$1 -H 'Content-Type: application/json' -d "{\"username\":\"$1\",\"password\":\"$2\"}" localhost:8080/api/auth/login >/dev/null; }
login admin admin123; login manager manager123
A="-b /tmp/z_admin"; M="-b /tmp/z_manager"
psql_q() { docker compose -f deploy/docker-compose.yml exec -T db psql -U zharfa -d zharfa -At -c "$1"; }
```

## 1. Validation suite (no DB, no network)

```bash
npm --prefix frontend run build
dotnet build backend/Zharfa.Api/Zharfa.Api.csproj
dotnet test backend/Zharfa.Api.Tests
```

Pass: all green. New/updated unit suites cover guard refusals (Release 2 non-allowlisted table,
`HOST_ID()` view, non-SELECT), source-map validation for seven entities and `salesDiscountBasis`,
sales row mapping (composite keys, dates, ي/ك, sign), change strategies/key diff, per-figure
availability, discount allocation, `Sales__DiscountBasis` parsing/default/production mismatch,
`SalesSourceTotalsCalculator`, reconciliation comparator/CLI parsing (strict unavailable handling
for sales, Release 1 default unchanged), comparison math (zero base, negative net, tie-break),
and data-quality catalog/SQL rules (incl. cancelled exclusion). Release 1 tests remain unchanged
and green.

## Flow 1 — Simulator and example map hold the seven Release 2 tables (US1 AC1–AC4, SC-001, SC-008)

```bash
psql_q "select table_logical from (values ('pharmacy'),('sales_representative'),('sales_invoice'),('sales_return'),('sales_line'),('receivable_document'),('receivable_cheque')) v(table_logical)" # list present in scenario
# count rows per Release 2 table in the simulator as sa (data-only check) and confirm > 0 for all seven
grep -RInE "..." deploy/mabna-sim/example/ specs/010-real-sales-data/source-verification.md  # leak check: no real names
```

Pass: simulator holds synthetic rows for all seven Release 2 tables alongside the Release 1 tables;
the committed example map/allowlist (including `salesDiscountBasis` candidate) and
`source-verification.md` use `Sim*`/logical names only and every item is `candidate` or `unknown`
(parse the logical-items table Status column only — the prose legend mentions
`confirmed`/`corrected`); the real map is gitignored (never under `deploy/mabna-sim/generated/`) and
`git status` clean of it.

## Flow 2 — Connector safety for Release 2 tables (US3 AC1–AC4, SC-007)

```bash
dotnet test backend/Zharfa.Api.Tests --filter "FullyQualifiedName~Mabna"
```

Pass: a non-allowlisted Release 2 table, a `Sim*` view with `hostFiltered` true or missing, and
INSERT/UPDATE/DELETE/MERGE/EXEC/DDL are refused **before any connection opens** (fake connection
factory records zero opens). Only `confirmed`/`corrected` objects may join the production
allowlist; the committed `Sim*` example allowlist is used only in demo/simulator mode.

## Flow 3 — Admin "Sync now" with per-table Release 2 counts (US2 AC1, AC6, SC-002)

```bash
curl -s -X POST $A localhost:8080/api/admin/sync/run      # 202 running
sleep 15; curl -s $A localhost:8080/api/admin/sync/jobs | jq '.jobs[0] | {status,mode,durationMs,tables}'
```

Pass: UI Data sync page shows row counts for every Release 2 table matching the simulator's counts
for the mapped filters; `status=succeeded`, duration set, Release 1 counts/last-sync behavior
unchanged; an admin already running blocks a second run (409 with running job); a non-Admin is
refused.

## Flow 4 — Forced failure keeps every previous table (US2 AC2, SC-002)

```bash
psql_q "select * from mabna.fn_sync_fingerprint()" > /tmp/fp_before
# (a) stop the simulator container, then Sync now; (b) dev-only fault injection after N tables
psql_q "select * from mabna.fn_sync_fingerprint()" > /tmp/fp_after; diff /tmp/fp_before /tmp/fp_after
curl -s $A localhost:8080/api/admin/sync/jobs | jq '.jobs[0] | {status,error}'
```

Pass: failed job with scrubbed error (no host/login/database), every Release 1 and Release 2 table
fingerprint identical, `source_record` watermarks unchanged, Overview keeps previous figures.

## Flow 5 — Change strategies and incremental = full (US2 AC3–AC4)

Apply source changes per strategy in the simulator only (scripts under gitignored
`deploy/mabna-sim/generated/`): add a sales invoice with lines, edit a line amount, delete a
recent sales return and an old one, and exercise each supported strategy (`rowversion`,
`modifiedAt`, `idWatermark`, `full`). Run Sync now, record `fn_sync_fingerprint()`; compare with a
fresh full load in a second empty database.

Pass: in every supported strategy an incremental run produces the same fingerprint as a full load
and reflects added, changed and deleted rows; tables not read in full detect deletions; lines
removed with their header are counted in deleted.

## Flow 6 — Reconcile sales on the simulator (US4 AC1–AC4, SC-004)

```bash
docker compose -f deploy/docker-compose.yml run --rm api reconcile sales --month 1405-07
docker compose -f deploy/docker-compose.yml run --rm api reconcile sales --month 1405-07 --pharmacy <sim-key>
echo $?   # 0
psql_q "select metric,filter_kind,outcome,difference from reconciliation_run order by id desc limit 10"
```

Pass: exit 0; `net`, `gross`, `returns`, `discounts`, `vat` all `pass` with difference
`0.0000` for the month and for the pharmacy filter; the pharmacy rows log `filter_kind = 'pharmacy'`
(no-filter `none`, `--product` `product`); default basis comes from the map's `salesDiscountBasis`
and `--basis`/`--show-amounts` work. Mismatch path: edit one line in the sim without syncing →
rerun exits 1 and writes a `reconciliation.mismatch` audit row; sync again → exit 0. Unavailable
item path (remove or mark an item candidate in production mode) → listed `unavailable`, not counted
as pass; it blocks sign-off, the JSON run `outcome` is not `pass`, and the command exits non-zero
(1); `reconcile purchasing`/`reconcile vendor-balance` keep their prior behavior. Overview sales
net equals the reconciliation `system` net for the same month.

## Flow 7 — Normalization and Jalali month edges (US4 AC4, AC7)

```bash
psql_q "select count(*) from mabna.pharmacy where name_fa ~ '[يك]'"   # 0
# Scenario has repo/return dated 1403/12/30 and 1404/01/01; reconcile 1403-12 and 1404-01 pass.
# A return dated in a later month than its invoice reduces net in its own month.
```

Pass: Arabic ي/ك stored as Persian ی/ک; Esfand 30 leap day and Farvardin 1 fall in the right Jalali
month; return counts in its own document month; a month where returns exceed invoices shows a
negative net sales figure while gross/returns/discounts/VAT stay separate and positive.

## Flow 8 — Overview as Manager (US5 AC1–AC4, SC-003, SC-010)

```bash
curl -s $M "localhost:8080/api/overview/purchasing?month=1405-07" | jq '{purchasing: ..., sales: ...}'
```

Pass: Overview shows purchases and sales for the chosen Jalali month; net sales, previous-month
comparison, 12-month trend, active pharmacies, top 5 pharmacies, top 5 products, last-sync time;
changing month updates both purchasing and sales; purchasing figures identical to pre-Phase-8;
top-list ties break by lowest source key; fewer than 5 entries shows those that exist; unknown
bucket shown as «نامشخص»; zero-sales month shows zero not unavailable; first data month comparison
shows unavailable; 12-month trend only marks months from first synced month; Persian digits, Rial,
RTL labels; demo/production label correct; no pre-discount amount is displayed (when one is
needed it is computed server-side, invoice-only — never derived client-side as `gross + discounts`)
and no separate field is returned or labelled gross sales; API p95 < 2 s with three years of data measured
and recorded in `benchmark.md` (T068). Mark a source item unverified in production mode → only
dependent figures read «داده در دسترس نیست», while purchasing and independent sales figures remain
(e.g. marking `pharmacy.name` unverified blanks top pharmacies only, not active pharmacies;
unverifying `productMaster.shared` blanks top products only).

## Flow 9 — Data quality Release 2 (US6 AC1–AC5, SC-006)

Seed the simulator with bad sales records covering all four types (gitignored seeded script, e.g.
`deploy/mabna-sim/dq_bad_records.py` extended), sync, then:

```bash
curl -s $A localhost:8080/api/admin/data-quality | jq '.issueTypes[] | select(.id|test("sales|receivable"))'
curl -s -o /dev/null -w '%{http_code}\n' $M localhost:8080/api/admin/data-quality  # refused
```

Pass: UI/API lists the four types with exact counts, up to 10 examples (document number, Jalali
date, pharmacy/product where available, field at fault) and affected reports (`overview-sales` for
the sales types, the defined `receivables` placeholder key for the receivable types); cancelled rows
are excluded from all four rules; existing seven Release 1 types/counts unchanged; failed sync
keeps previous issues and shows failure notice; non-Admin refused by server.

## Flow 10 — Full-volume benchmark (US7, FR-011, SC-005, SC-010)

Seed the simulator at the capture's full sales volume using gitignored scripts in demo mode (`Sim*`
synthetic data, not production-mode real data); measure a first full load including sales tables
and a later incremental "Sync now". Record per-table and total durations and pass/fail against
30 min / 15 min targets in `specs/010-real-sales-data/benchmark.md` (no rows/amounts/real names).
Also seed three years of synthetic synced data and measure the Overview API p95 as Manager; record
the measured p95 and pass/fail against the < 2 s target in `benchmark.md` (SC-010, T068).

Pass: first full load ≤ 30 min, later incremental ≤ 15 min, data equal to a full load; Overview p95
≤ 2 s with three years of data; a miss is recorded as fail and blocks sign-off until the strategy
is corrected and the benchmark passes.

## Flow 11 — Authorization, mode and leak checks (US3, US5 AC6, US6 AC5, SC-008)

- Non-Admin sync actions refused (server 403); Manager has Overview; Admin has both.
- Production mode: unverified `candidate`/`unknown` items make dependent figures unavailable;
  `Sim*` example allowlist is never used; demo-mode overview/quality labeled demonstration data;
  production labeled real data.
- Repository leak check: grep the files Phase 8 adds or changes (git diff against master plus
  untracked non-ignored files, covering committed `specs/`, `docs/`, `deploy/mabna-sim/example/`
  and the READMEs) for real names/large amounts; zero matches. The grep's token set is the real
  table/view/column identifiers from the gitignored capture notes **plus the hard-exclusion
  object names already committed in the Release 1 baseline
  `backend/Zharfa.Api/Mabna/MabnaObjectPolicy.cs`** (its `ExcludedExactNames` members, read
  from that committed file — not repeated here), so a Phase 8 line reusing a baseline-accepted
  name is still caught. Pre-existing Release 1 baseline
  occurrences (the governing PRD's risk table, the superseded spec 002, and Release 1 simulator
  capture/README/fixture names) are recorded — without repeating any real name — in
  `source-verification.md`'s "Leak-check baseline exception", for a separate clean-up outside
  this phase. `git status` shows no `generated/` or real map file.

## Flow 12 — On-site verification visit (US8, SC-004, SC-009) — pending

Run the gitignored visit runbook (`scratch/onsite-2026-12/`) covering checklist §7.7, §7.8
(payables source items, accounting-confirmed balance formula), one-month vendor-balance
reconciliation, §7.9 (all seven Release 2 items and the F35 accounting questions), and the
production-mode real-month `reconcile sales --month YYYY-MM --pharmacy <key>` against live Mabna.
Record only logical statuses and pass/fail (no names/rows/amounts) in
`specs/010-real-sales-data/source-verification.md` and
`specs/008-vendor-financials/source-verification.md`; the on-site exit criterion stays unticked
until this flow runs.
