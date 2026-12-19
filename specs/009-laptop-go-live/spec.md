# Phase record: Go-live on the manager's laptop (Release 1, Phase 7)

**Phase:** `zharfa-prd.phases.md#7` | **PRD:** `zharfa-prd.md` F18, F1 AC6–AC7 (v3.1; outcome recorded in v4.0)
**Recorded:** 2026-12-19
**Status:** Live — Release 1 runs on the manager's laptop. Items still open are carried into Release 2 (below).

Phase 7 ran as deployment work, not as a spec/plan/tasks feature run, so this file is its record instead of a
specification. It holds logical outcomes only: no real names, no amounts, no rows, and no copy of the signed
checklist (that stays with the owner).

## Exit criteria

| # | Exit criterion (phase plan) | Outcome | Evidence |
|---|---|---|---|
| 1 | README install on the laptop starts database, API, frontend and proxy on localhost only | Done | Release bundle and `zharfa.ps1` (`deploy/release/README.md`, commit `065d84b`); go-live checklist signed by the owner |
| 2 | No Zharfa port accepts a connection from another machine | Done | Proxy published on localhost only (commit `f85d65a`); go-live checklist |
| 3 | On the LAN the first full load and a later Sync now complete; off the LAN Sync now says the company network is not reachable, keeps the data, and every report opens | Done | Two successful sync jobs on the real install (2026-12-09); unreachable-Mabna handling (commits `b996e09`, `9152389`, `7498eb3`) |
| 4 | Nightly schedule disabled; stale-data notice after 35 days | Done | `Sync__NightlyEnabled` switch (commit `16728ae`), stale notice (commit `e0a70ca`) |
| 5 | Backup before each sync and on demand; restore to a clean install tested once | Done | Backups (commit `65c5f92`); restore test confirmed by the owner/developer at go-live |
| 6 | Purchase totals (F2) and vendor balances (F17) reconcile for three sample months on real data | **Partly — carried over** | F2: one real month passes (`specs/003-real-purchase-data/source-verification.md`). The other F2 months and all F17 months move to Release 2 Phase 14. F17 cannot run until the payables sources are verified on the Phase 8 visit (`specs/008-vendor-financials/source-verification.md`) |
| 7 | Desktop shell off the company network signs in and runs Journey 1 (AI answers with internet) | Done | Go-live checklist |
| 8 | Go-live checklist signed (owner accepts real data on the laptop under the sign-in only; cloud-AI approval, aggregates only; secrets in server env only; manager and Admin accounts only; timed vendor report under 1 minute) | Done | Signed by the owner; kept off the repository |

## Carried into Release 2

- **Vendor financials on real data (Phase 6 on-site):** the payables source items, the balance formula
  confirmed by accounting, and the `reconcile vendor-balance` pass/fail. Done on the Phase 8 visit. Until then
  the laptop shows «داده در دسترس نیست» for every vendor-financial figure.
- **Reconciliation months:** the F2 and F17 sample months not yet reconciled go to Phase 14 (F36 AC4).
- **Checklist §7.7** (data-quality refinements) runs on the Phase 8 visit as well.
