# Full-volume sync and Overview latency benchmark (Phase 8, US7)

**Feature**: specs/010-real-sales-data | **Flows**: quickstart Flow 10 | **FR-011, SC-005, SC-010**

The benchmark runs on the **simulator** seeded at the 2026-11 capture's full sales volume, in **demo
mode** (`Sim*` synthetic data — never a production-mode real-data install). It is executed by the
developer/tester with the gitignored helpers under `deploy/mabna-sim/generated/src/`
(`sales-full-volume.py`, `sales-benchmark.sh`, `overview-three-year.sql`); the procedure is
documented in `deploy/mabna-sim/README.md` ("Phase 8 sales scenario" and "Full-volume benchmark").

**Only durations, latencies and pass/fail are recorded here — no row counts, amounts or real
names.** A miss is recorded as FAIL and blocks sign-off until the sync strategy/map is corrected and
the benchmark passes.

**Measured 2026-12-20 (Jalali 1405/09/29) by the tester, on the branch build** (uncommitted
`zharfa-prd-phase-8` worktree on base `97c8363`): the simulator built from a fresh volume with the
committed example capture and the gitignored `sales-full-volume.py` scenario (`Sim*` synthetic data,
demo mode), the API at the default production page size (`Sync__PageSize=5000`), pre-sync backup
enabled. Host: Apple M4, Docker Desktop (10 CPUs, ~10 GB), SQL Server 2019 amd64 under Rosetta.

## 1. Sync duration (FR-011, PRD §8)

| Run | Target | Measured | Result |
|---|---|---|---|
| First full load including the sales tables | ≤ 30 min | 23.4 s (job duration; 25.2 s wall from request to completion) | PASS |
| Later incremental "Sync now" (no source changes) | ≤ 15 min | 9.6 s (job; 10.6 s wall) | PASS |
| Later incremental "Sync now" after the Flow 5 change script | ≤ 15 min | 9.1 s (job; 10.5 s wall) | PASS |
| Repeat full load into a second empty database | ≤ 30 min | 23.4 s (job) | PASS |

Per-table durations of the measured first full load: the sync commits every table in one
transaction and writes all `sync_log` rows at commit, so per-table durations are not separately
observable (every row carries the same timestamp, and the API logs only the job total). Each table's
share is bounded by the job total, so every table is within target:

| Table (logical) | Duration | Result |
|---|---|---|
| pharmacy | ≤ 23.4 s (within the job total) | PASS |
| sales_representative | ≤ 23.4 s (within the job total) | PASS |
| sales_invoice | ≤ 23.4 s (within the job total) | PASS |
| sales_return | ≤ 23.4 s (within the job total) | PASS |
| sales_line | ≤ 23.4 s (within the job total) | PASS |
| receivable_document | ≤ 23.4 s (within the job total) | PASS |
| receivable_cheque | ≤ 23.4 s (within the job total) | PASS |
| **Total (all Release 1 + Release 2 tables)** | 23.4 s | PASS |

Volume note: the scenario's sales-line total is set by documents × lines per document, so it lands
somewhat below the scenario's own line cap (the cap is not reached). With a first load of 23.4 s
against a 30 min target, the gap does not change the result.

**Full-load vs incremental equality**: the incremental run's `mabna.fn_sync_fingerprint()` equals a
fresh full load in a second empty database — PASS (all 13 fingerprint rows identical after the
change script's added, edited and deleted rows).

## 2. Overview latency with three years of synced data (SC-010, T068)

Procedure: apply `generated/src/overview-three-year.sql` to the local benchmark database (three
Jalali years of synthetic synced sales data at a representative volume), sign in as the Manager
(demo users), and measure `GET /api/overview/purchasing?month=YYYY-MM` — the p95 of a series of
requests (for example 100 requests; the gitignored helper list is in the README).

| Measurement | Target | Measured | Result |
|---|---|---|---|
| Overview API p95 (Manager, three years of data) | < 2 s | 0.682 s (100 requests over 36 months; median 0.588 s, max 0.742 s; all HTTP 200) | PASS |

Measured on the same benchmark database after the full-volume sync plus `overview-three-year.sql`
(the three-year seed on top of the six-year synced sales copy).

A miss blocks sign-off until the query/index is corrected and the latency passes.
