# Project rules — Zharfa

## Project context

- **Purpose:** Self-hosted BI & AI analytics platform for a pharmaceutical
  distribution company. Persian (RTL) dashboards and an AI Business Analyst
  layered *around* the existing operational system (`سیستم جامع شرکت مبنا`) —
  never replacing it and never writing to it.
- **Name:** the project is **Zharfa**; older PRDs carry the working product
  name "Pharmacy Analytics". Use *Zharfa* in repo docs, cards and commit messages.
- **Scope authority:** `zharfa-prd.md` (v4.1, 2026-12-30) governs all work
  after Demo 1: three releases (1 Vendors & Purchasing — live; 2 Pharmacy
  Sales — detailed; 3 Warehouse — outlined) on read-only Mabna data. Its phase
  plan `zharfa-prd.phases.md` orders Release 1 (Phases 1–7) and Release 2
  (Phases 8–15) into feature runs (`phase: zharfa-prd.phases.md#N`). It is the only PRD in scope. Everything
  in `docs/prd-archive/` (Demo 1 PRD v2.0, PRD v1.1, the three-release
  direction draft) is history/reference and yields to `zharfa-prd.md`. Spec 002 is superseded: its connector,
  guards and simulator are the Release 1 foundation, and its receivables/cash
  stories move to Release 2.
- **Stack (locked since Demo 1, confirmed by `zharfa-prd.md` §9):** React +
  TypeScript (+ Tailwind or equivalent), ASP.NET Core Web API, PostgreSQL,
  WebView2 + .NET thin desktop shell, Docker Compose, read-only Mabna SQL
  Server connector, local AI via Ollama (default) with the cloud provider
  opt-in. Not used: Metabase, Wren AI.
- **Layout:** app code scaffolded by the bootstrap job — `frontend/` (React +
  TypeScript + Vite + Tailwind, Persian RTL), `backend/Zharfa.Api` (ASP.NET
  Core Web API), `desktop/Zharfa.Desktop` (WebView2 + WPF thin shell),
  `db/migrations` + `db/seed` (PostgreSQL, synthetic demo data),
  `deploy/` (docker-compose.yml, `.env.example`, nginx reverse proxy).
  Docs: `zharfa-prd.md` + `zharfa-prd.phases.md` (governing),
  `docs/prd-archive/` (superseded PRDs, history only), `README.md`,
  `AGENTS.md`, `.ainative/project.yaml`, Spec Kit layout in `.specify/` +
  `.pi/prompts/speckit.*.md`. `scratch/` is for throwaway notes and is
  gitignored. Spec 002 adds `deploy/mabna-sim/` (offline Mabna SQL Server
  simulator, synthetic data) and `backend/Zharfa.Api.Tests` (xunit tests).
  `deploy/release/` builds the laptop's release bundles (`build-release.sh`)
  and holds the install helper that runs and updates them (`zharfa.ps1`).

## Workflow

- Development happens in Claude Code; follow the spec/plan/tasks workflow and
  its reviews for each feature from the repository's `specs/` and docs.
- Keep `validation_commands` in `.ainative/project.yaml` accurate; the tester
  state runs them for managed work.
- For a `feature`, follow the spec/plan/tasks workflow and its reviews. A
  `change` is already specified; a `job` runs only its named skill.
- Each phase is done when its exit criteria in `zharfa-prd.phases.md` hold;
  phases run strictly in order, one feature run each. Release 1 is done after
  Phase 7 (go-live, `specs/009-laptop-go-live`; its vendor-financials on-site
  verification moves to the Phase 8 visit and its outstanding reconciliation
  months to Phase 15);
  Release 2 is done after Phase 15. Demo 1 was done when its
  §4 five checks held (history).
- Ask rather than guessing when a consequential project decision is unclear.
- Update related project documentation when behavior or interfaces change.

## Code and design constraints

- Persian-first RTL: Jalali calendar, Persian typography, labels, search and
  number/currency formatting; responsive, desktop-first layouts.
- All authorization and every KPI calculation is enforced server-side;
  frontend hiding is not enforcement, and no client may talk to a database
  directly.
- AI answers only through approved read-only views/tools with allowlist,
  limits and timeouts; every answer cites its period and filters and says
  "data unavailable" rather than guessing. Facts stay separate from
  interpretation.
- Secrets (AI keys, DB credentials) live in server env / Docker secrets only —
  never in the frontend bundle, the repo, or logs. Exception (PRD v3.3): the
  cloud AI key an Admin saves in Settings → AI, encrypted in the api's
  `zharfa-secrets` volume — never the database, backups, or any response.
- Real and synthetic data never mix: production installs show real data only;
  demo installs label everything as demonstration data; the AI uses one
  dataset per install. Real Mabna data leaves the company site on the
  manager's laptop install (PRD v3.1) and, as restored dumps, on development
  machines (`make load-real`, PRD v3.2); it never reaches the repo.
- Mabna is read-only: the read-only login is the primary control; the
  connector's SELECT-only guard and table allowlist are secondary. Never read
  Mabna's `HOST_ID()`-filtered report views on live Mabna.
- Real data goes to a cloud AI provider only as aggregates, and only after an
  Admin enables it with recorded owner approval; the local model is default.
- Prefer existing project abstractions; justify new dependencies.

## Project-specific notes

- Mabna data reaches Zharfa through an incremental sync (Admin "sync now"; an
  optional nightly schedule, disabled on the laptop install) into PostgreSQL via the reserved `SourceRecord/SyncJob/SyncLog`
  tables; reports read the synced copy, never Mabna per request.
- Live Mabna is reachable from Emad's Mac without an on-site visit (development
  checks only, read-only, approved by the manager 2026-12-30). Before asking for
  a visit or querying Mabna, read `scratch/remote-access/README.md` in the main
  checkout (gitignored, so it is missing from worktrees and other machines). Its
  addresses stay out of tracked files.
- Reports are never built on assumed Mabna structures: verify the source
  tables on-site (`specs/002-mabna-accounting-connector/onsite-checklist.md`)
  before any formula uses them.
- Every reconciled metric must match the same query against the source data;
  a mismatch blocks sign-off. Release 1 reconciles purchase totals and vendor
  balances.
- Keep financial formulas separate and documented: purchases vs payments vs
  vendor balance (Release 1); sales revenue vs cash received vs receivables
  balance (Release 2, from Demo 1/spec 002). Never present one as another, and
  never present a price difference as profit.
- Roles are permission sets enforced server-side; Release 1 seeds Admin,
  Management, Purchasing and Finance (vendor financials: Management + Finance);
  Release 2 adds `Sales` (sales, pharmacy, receivables), seeded with no users.
- Release 1 deploys to the manager's Windows laptop (Docker Desktop, localhost
  only, no network listener). The manager refreshes the data with "sync now"
  on the company LAN about monthly, then works offline. Only the manager (and
  the Admin) use it; the AI runs on the cloud provider, aggregates only, with
  owner approval. Data at rest is protected by the Zharfa sign-in only, an
  owner-accepted risk (PRD v3.1).
- The laptop runs a release bundle (prebuilt images, `deploy/release/README.md`),
  not a source checkout. Updates go through `zharfa.ps1 update`, which is
  non-interactive, writes `state/update-status.json`, and rolls back (database
  included, from the `pre-update` backup) when the new version is not healthy.
  Keep that contract stable: Settings → به‌روزرسانی برنامه launches the same
  script via the `zharfa:` protocol (`update-url` / `update-latest`).
  Database migrations stay forward-only; a bundle older than the install is refused.

## Repository commands

```bash
npm --prefix frontend install && npm --prefix frontend run build  # frontend build (tsc -b + vite)
npm --prefix frontend run dev                                     # dev server on :5173, /api -> :5080
dotnet run --project backend/Zharfa.Api                           # API on :5080, GET /api/health
dotnet build backend/Zharfa.Api/Zharfa.Api.csproj                 # backend compile
dotnet build desktop/Zharfa.Desktop/Zharfa.Desktop.csproj         # desktop shell compile (any OS)
docker compose -f deploy/docker-compose.yml up --build -d         # db + api + web/proxy
docker compose -f deploy/docker-compose.mabna-sim.yml up -d       # Mabna simulator, synthetic data (deploy/mabna-sim/README.md)
make up                                                           # ./deploy/zharfa.sh up (demo: + mabna-sim + purchasing-dev)
make down                                                         # same as ./deploy/zharfa.sh down (stops, keeps data)
dotnet test backend/Zharfa.Api.Tests                              # backend unit tests (no DB or network)
./deploy/release/build-release.sh <x.y.z>                         # laptop release bundle -> dist/release/zharfa-<x.y.z>.zip
```

- The tester runs `.ainative/project.yaml` `validation_commands`; workers do
  not run installs or validation.
- Backend/desktop builds need the .NET 10 SDK (`net10.0` / `net10.0-windows`);
  the shell compiles cross-platform via `EnableWindowsTargeting`, but runs
  only on Windows with the WebView2 Runtime.
- Secrets are supplied as environment variables
  (`ConnectionStrings__Zharfa`, `AiProvider__*`) or via `deploy/.env`
  (gitignored) — never committed, never in the frontend.

## Out of scope

- Replacing Mabna, editing operational transactions, writes to the legacy
  database, ERP functionality, automated accounting or business decisions.
- In Release 2: warehouse/inventory modules (Release 3) except stock and
  movement of one chosen product (گردش کالا, F37, Phase 10: as of the last
  sync, no cost or stock value), Warehouse/Viewer
  roles, margin or profit from a costing method, purchasing–sales–inventory
  reports, other users or office PCs, custom PDF pipeline (browser-print only).
- Platform Assistant, MCP tool catalog, AI anomaly/pattern engine, Metabase
  and Wren AI.
- Remote/VPN/internet access for the product or its users, native mobile apps, PWA/Capacitor packaging,
  push, PWA offline mode, biometric auth, English UI. (Off-network use of
  the laptop install is in scope.)
