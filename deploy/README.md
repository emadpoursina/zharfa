# Deploy — Docker Compose (Demo 1 and Release 1, Phase 1)

Services: `db` (PostgreSQL 18), `api` (ASP.NET Core), `web` (static frontend +
nginx reverse proxy for `/api`).

## Quick start (helper scripts)

Copy the env file once and set `POSTGRES_PASSWORD` and `ZHARFA_DATA_MODE`, then use the helper for your OS:

```bash
cp deploy/.env.example deploy/.env       # Windows: copy deploy\.env.example deploy\.env
```

| Action | macOS / Linux | Windows (PowerShell) |
| --- | --- | --- |
| Start (build if needed) | `./deploy/zharfa.sh up` | `.\deploy\zharfa.ps1 up` |
| Stop (keeps data) | `./deploy/zharfa.sh down` | `.\deploy\zharfa.ps1 down` |
| Rebuild and restart | `./deploy/zharfa.sh restart` | `.\deploy\zharfa.ps1 restart` |
| Status | `./deploy/zharfa.sh status` | `.\deploy\zharfa.ps1 status` |
| API logs | `./deploy/zharfa.sh logs` | `.\deploy\zharfa.ps1 logs` |
| Delete database (asks first) | `./deploy/zharfa.sh reset` | `.\deploy\zharfa.ps1 reset` |
| Back up the database now | `./deploy/zharfa.sh backup` | `.\deploy\zharfa.ps1 backup` |
| List backups | `./deploy/zharfa.sh backups` | `.\deploy\zharfa.ps1 backups` |
| Restore a backup (asks first) | `./deploy/zharfa.sh restore <file>` | `.\deploy\zharfa.ps1 restore <file>` |

From the repository root, `make up` and `make down` run the same helper
(`make up` = `./deploy/zharfa.sh up`, `make down` = `./deploy/zharfa.sh down`).

`down`, `status` and `reset` keep working even when `deploy/.env` is incomplete
(for example `ZHARFA_DATA_MODE` not yet set): they never start containers, so
the helper supplies placeholders. `up` still requires a complete `deploy/.env`
and fails loudly when a required value is missing.

If PowerShell blocks the script, run it once as
`powershell -ExecutionPolicy Bypass -File .\deploy\zharfa.ps1 up`.

The helpers include `deploy/docker-compose.9router.yml` automatically when that
file exists (the local 9router network override). When `ZHARFA_DATA_MODE=demo`,
`up` / `restart` also start `deploy/docker-compose.mabna-sim.yml` (if present)
and include `deploy/docker-compose.purchasing-dev.yml` so the API mounts the
simulator source map and allowlist. Production mode never adds that override.
Requires the merged simulator map `deploy/mabna-sim/generated/source-map.json`
(the purchase example plus the sales example, built per `deploy/mabna-sim/README.md`
§3 "Gitignored outputs") and `allowlist.txt`.

## Release bundles (the manager's laptop)

The laptop runs prebuilt images from a release bundle, not a source checkout:
no build tools or internet are needed there, and updates are one step.

```bash
./deploy/release/build-release.sh 1.4.0          # -> dist/release/zharfa-1.4.0.zip (linux/amd64)
```

- The version (`x.y.z` or `x.y.z-pre`) is stamped into both images (label
  `org.opencontainers.image.version`) and the API assembly; `GET /api/health`
  reports it as `version` (a source build reports `0.0.0-dev`).
- The script refuses a dirty working tree (`--allow-dirty` marks the commit
  `-dirty` in the manifest), builds for `linux/amd64` (`--platform` to change) and
  checks the images' platform and version label. The SDK and Node stages run
  on the build machine's own platform, so an Apple Silicon Mac builds without emulation.
- The bundle's `docker-compose.yml` is generated from `deploy/docker-compose.yml`
  (no second copy to maintain): `build:` removed, image tags pinned to the
  version, `pull_policy: never`. Compose project `zharfa` and volume
  `zharfa-postgres` are unchanged, so a checkout install's data carries over.
- `--include-postgres` adds `postgres:18-alpine` for a machine that has never pulled it.
- The bundle never holds `.env`, mabna-config contents or backups (checked before zipping);
  `.dockerignore` keeps them, and host `bin/obj/node_modules`, out of the build context.

Install, update (non-interactive, status file, automatic rollback), the desktop
**Zharfa update** shortcut and the one-time move from a checkout:
`deploy/release/README.md` (shipped inside every bundle).

## Install (manual)

```bash
cp deploy/.env.example deploy/.env   # then set POSTGRES_PASSWORD, ZHARFA_DATA_MODE, and the AI provider values
docker compose -f deploy/docker-compose.yml up --build -d
curl -s http://localhost:8080/api/health   # proxied to the API health endpoint; reports status, version, demoData
```

Open http://localhost:8080. What you see depends on the data mode (below): the
demonstration data in `demo`, the real purchasing data in `production`.

## Data mode (FR-020, FR-021, FR-022)

`ZHARFA_DATA_MODE` is **required** in `deploy/.env` and must be `production` or `demo`.
Compose refuses to start the stack without it, and the API refuses to start when it is missing or invalid.

- `production`: the company install. It shows real Mabna purchasing data only. Demo pages,
  the synthetic seed and the AI chat are hidden in the UI and refused by the API (404). Startup
  is refused if the synthetic seed was ever loaded into this database.
- `demo`: the synthetic demonstration install. Every page, report and AI answer is labeled as demonstration data.
  Seeds (demo accounts, synthetic data) apply here only.

**Development exception:** when the API runs with `ASPNETCORE_ENVIRONMENT=Development` in `demo` mode,
the database may hold any data, including a restored production dump, and the mode-mismatch refusal
is skipped (a warning is logged). This lets developers test with real data. Production installs
(`ASPNETCORE_ENVIRONMENT=Production`) keep the full gate.

Load the newest real dump (from `~/zharfa-real-backups`, or `make load-real REAL_DUMP_DIR=<folder>`)
into the development database with `make load-real`. It starts the stack, then replaces the
database contents (the current development data is backed up first as `pre-restore`).

The mode is stored in the database on first start. A later start with a different
`ZHARFA_DATA_MODE` is refused: an existing install cannot be flipped from the outside.
Use a fresh database (`./deploy/zharfa.sh reset`, which deletes data) to change it.

### Demo accounts (demo mode only)

Seed demonstration accounts (documented demonstration credentials, change before any real use):
- Administrator: `admin` / `admin123` (role `admin`: overview, purchasing reports, purchasing transactions, admin)
- Management: `manager` / `manager123` (role `management`: overview, purchasing reports, purchasing transactions, vendor financials, AI query, export)
- Purchasing: `purchasing` / `purchasing123` (role `purchasing`: overview, purchasing reports, purchasing transactions, AI query, export)
- Finance: `finance` / `finance123` (role `finance`: overview, purchasing reports, purchasing transactions, vendor financials, AI query, export)

### Production bootstrap accounts & Docker secret

In `production`, the first Admin comes from the environment or a secret file. It is created only while no active Admin exists:
`Bootstrap__AdminUsername` and either `Bootstrap__AdminPassword` or `Bootstrap__AdminPasswordFile` (a file path).
The password must be at least 12 characters. The first Admin must change the password at the first sign-in (`must_change_password`).
Missing or short values refuse startup. The passwords are never logged. Leave them blank in demo installs.
The Demo 1 Manager bootstrap keys (`Bootstrap__ManagerUsername` / `Bootstrap__ManagerPassword`) are retired and removed.

**Docker secret example:**
To supply the initial admin password via Docker secrets without embedding it in environment files, define a secret in `docker-compose.yml`:
```yaml
services:
  api:
    secrets:
      - zharfa_admin_password
    environment:
      Bootstrap__AdminUsername: admin
      Bootstrap__AdminPasswordFile: /run/secrets/zharfa_admin_password

secrets:
  zharfa_admin_password:
    file: ./secrets/admin_password.txt  # file with >= 12 characters password, trailing newline stripped
```

### Account lockout

5 consecutive failed sign-in attempts lock the account for 15 minutes.
Lockout events are audited (`auth.locked`). An Admin can unlock a locked account prematurely from the **کاربران و نقش‌ها** settings page.

### Settings pages (Admin only)

- **تنظیمات ← کاربران و نقش‌ها** (`#/settings/users`): user creation, role assignments, password reset, unlock, activate/deactivate.
- **تنظیمات ← گزارش رویدادها** (`#/settings/audit`): append-only audit trail filterable by user, action and Jalali date range; server-paged, no secrets or report figures.
- **تنظیمات ← کیفیت داده** (`#/settings/data-quality`): 7 issue types with counts, examples, affected reports, deferred sub-checks and rejected-at-sync counts.
- **تنظیمات ← همگام‌سازی داده** (`#/settings/sync`): manual sync trigger, status and job logs.

## Purchasing sync (Mabna, read-only)

Real purchasing data reaches the install through a read-only sync. The API reads Mabna
through the read-only login only, writes its copy to PostgreSQL (`mabna` schema), and never writes to Mabna.
Reports read the synced copy, never Mabna per request.

- **Nightly run**: an incremental sync at `Sync__NightlyTime` (default `02:00`, `Sync__TimeZone` default `Asia/Tehran`).
  The weekly full load runs on `Sync__WeeklyFullLoadDay` (default `Friday`; `None` disables it).
  `Sync__NightlyEnabled=false` turns the nightly run off entirely (default `true`); the Data sync page then says so.
  The laptop install sets it to `false`: the data is refreshed only by "Sync now" on the company network.
- **Off the company network**: when Mabna does not answer (network or server unreachable, not a login error), the run
  fails fast with «شبکه شرکت در دسترس نیست…» and the data already synced stays as it was. No backup is taken.
- **Backup before every run**: the sync first asks the `backup` service for a dump (see Restore / backup). If the
  backup fails, the sync does not start reading and the data stays untouched.
- **Stale data**: once the last successful sync is older than `Sync__StaleAfterDays` (default `35`), every page shows a
  notice with the data age (PRD F1 AC7). It also shows when no sync has ever succeeded.
- **Sync now**: an Admin starts a run from the **تنظیمات ← همگام‌سازی داده** page (`POST /api/admin/sync/run`).
  Only one run can be active; a second request is answered 409.
- **Status**: the Data sync page lists the runs, their row counts per table and the last successful sync.
  Error text is scrubbed of connection strings, hosts and database names.
- **Source map and allowlist**: the real purchasing source map and the table allowlist are never committed.
  Put them in `deploy/mabna-config/` (gitignored except `.gitkeep`). Compose mounts that folder read-only at
  `/etc/zharfa/mabna`, and `MabnaSync__SourceMapFile` and `MabnaSource__AllowlistFile` point at the container paths.
  Unset `MabnaSync__SourceMapFile` keeps sync disabled (`source-not-configured`).
- **Discount basis**: `Purchasing__DiscountBasis` (`line` or `lineAndDocument`) must equal the basis verified in the
  source map. In `production` a mismatch refuses startup. See `docs/metrics/purchasing.md`.
- **Time zone**: the container runs in `TZ=Asia/Tehran`, matching the default `Sync__TimeZone`.
- **Composite keys**: a Mabna document whose identity spans several columns (for example year + operation + serial)
  is mapped with `"columns": [...]` on `key` / `documentKey` plus a unique single `pageColumn` for paging; a line amount
  that is not stored can be computed with `grossAmount.multiply` (quantity × unit price). See
  `specs/003-real-purchase-data/contracts/source-map.md`.

## Reconciliation CLI (FR-017, FR-018)

The reconciliation compares each purchasing total (net, gross, returns, VAT) with the same query run on the
source data. A mismatch blocks sign-off. It runs in the API image and does not start the web host:

```bash
docker compose -f deploy/docker-compose.yml run --rm api reconcile purchasing --month 1405-08
docker compose -f deploy/docker-compose.yml run --rm api reconcile purchasing --month 1405-08 --vendor <sourceKey>
docker compose -f deploy/docker-compose.yml run --rm api reconcile purchasing --month 1405-08 --basis lineAndDocument
docker compose -f deploy/docker-compose.yml run --rm api reconcile sales --month 1405-08                 # Phase 8 (spec 010)
docker compose -f deploy/docker-compose.yml run --rm api reconcile sales --month 1405-08 --pharmacy <sourceKey>
```

- It needs at least one succeeded sync, `ConnectionStrings__Mabna`, the allowlist, the source map and `ZHARFA_DATA_MODE`.
- It prints one JSON line on stdout. In `production` the amounts are left out unless `--show-amounts` is given, so real
  totals stay on the screen and in the database.
- Exit codes: `0` all metrics pass (for Release 1 commands unavailable metrics are listed but do not fail), `1` a
  mismatch or, for `reconcile sales`, any unavailable metric (sign-off blocked),
  `2` an error (source unreachable, invalid map, no successful sync).

## Release 2, Phase 8 finish: Sales Returns and Header Tax (specs 011)

- **Return lines and headers:** `salesLine` carries sales-invoice lines only; return lines sync from the new
  `salesReturnLine` entity mapped to the shared inventory-line table that Release 1 `purchaseLine` also reads
  (same object and link shape, no line-level filter). Invoice lines attach only to invoices and return lines only
  to returns, so a colliding key is harmless; foreign shared-table rows (purchase lines, vendor returns, other
  operations) are skipped before mapping with no rejects or Data-quality issues. Return headers exclude not-final
  documents (document number 0 or empty, `Ne 0` filter), store no representative, and include every final return
  (unusual return types and returns without an original invoice link count). Data sync shows `sales_line` and
  `sales_return_line` counts separately; `purchaseLine` and Release 1 purchasing are unchanged.
- **Header tax and with-tax:** `salesInvoice.tax` and `salesReturn.tax` carry one header-level tax amount each; VAT
  = invoice header tax − return header tax and with-tax total = net sales + VAT (a separate Overview card, never
  labelled net sales). A mapped NULL header tax is zero; unmapped/unverified tax makes only VAT and with-tax
  unavailable. Product-filter VAT is unavailable because header tax cannot be split by product.
- **Customer type:** `pharmacy.type` + top-level `customerTypes.pharmacyValues` classify the customer master
  (pharmacy/other/staff). Only pharmacy-kind counts in active/top pharmacies; all kinds count in company totals;
  the Overview shows the server-computed `nonPharmacyNet` line. Single-column customer/representative keys keep
  `pageColumn` optional (key paging fallback); a composite key requires a usable one.
- **Data quality:** new issue type `sales-line-null-price` (12 types total) for non-cancelled invoice lines whose
  price/amount was NULL and was imported with quantity and zero amount; NULL quantity/product keep prior
  behavior and return lines reject a NULL price/amount as `amount-invalid`.
- **Migration and stale copy:** `db/migrations/0015_sales_returns_and_tax.sql` (forward-only, idempotent) adds
  header tax, `sales_line.price_was_null`, `pharmacy.type_value`, `sales_return_line`, `sales_copy_format` with
  one deterministic per-table fully-read `signatures` jsonb value (source column names never exposed) and
  rebuilds the sales functions/fingerprint. Map reasons always win; a missing/stale marker treats saved
  signatures as never read, and a usable item whose signature is missing or differs makes only its dependent
  figures unavailable with `resync-required`. Every successful sync writes the resulting per-table signature map in the same transaction: it removes signatures for tables not in the current mapping, keeps incremental signatures and replaces fully-read ones; this includes when no table was fully read and for a map with no sales entity (empty map, no failure), and sets format 2 only when at least one sales entity is mapped and every mapped sales entity has a recorded full load; failure rolls back data, signatures and marker.
  It forces a full read only for a stale/missing marker or a differing mapped/read entity.
- **Reconciliation:** `reconcile sales` reads invoice lines from `salesLine`, return lines from `salesReturnLine`
  and header tax from the headers through fresh guarded keyset-paged source reads (no SQL shared with the system
  functions), comparing `net`, `gross`, `returns`, `discounts` and `vat` exactly. A product-filter run records VAT
  unavailable and is not `pass` (exit 1); a pharmacy filter selects whole documents so VAT is available; a stale
  marker or per-table signature gap marks only the affected metrics unavailable with `resync-required` through
  the same evaluation as Overview (not `pass`, exit 1). Release 1 `reconcile purchasing`/`reconcile
  vendor-balance` are unchanged.
- **Verification record:** the 2026-12-28/30 verified logical statuses and accounting answers are recorded in
  `specs/010-real-sales-data/source-verification.md` (logical names only). The live source map stays `candidate`
  until owner approval and the production-mode real-month reconcile remains the pending owner step.

## Development override (simulator data only)

`deploy/docker-compose.purchasing-dev.yml` runs the API in `Development` with `demo` data against the offline Mabna
simulator (`deploy/mabna-sim/`, synthetic data). It mounts the simulator's map and allowlist under
`/etc/zharfa/mabna-sim`, a folder separate from the production `/etc/zharfa/mabna` mount.

In demo mode, `make up` / `./deploy/zharfa.sh up` already starts the simulator and applies this override.
The manual equivalent:

```bash
docker compose -f deploy/docker-compose.mabna-sim.yml up -d
docker compose -f deploy/docker-compose.yml -f deploy/docker-compose.purchasing-dev.yml up --build -d
```

Never use this override against real Mabna or a production install.

### sqlcmd 18 client (optional)

Microsoft publishes no standalone `mssql-tools18` image (`mcr.microsoft.com/mssql-tools18`
does not exist; the archived `mcr.microsoft.com/mssql-tools` is sqlcmd 13). The simulator
compose builds `zharfa-mssql-tools18:latest` from `deploy/mssql-tools/Dockerfile`, pinned to
the simulator network, for hosts without `sqlcmd`:

```bash
docker compose -f deploy/docker-compose.mabna-sim.yml --profile tools run --rm sqlcmd \
  -S mabna-sim -U sa -C -Q "SELECT name FROM sys.databases"
```

The password comes from `MABNA_SIM_SA_PASSWORD` (deploy/.env) via `SQLCMDPASSWORD`. See
[`mabna-sim/README.md`](mabna-sim/README.md#sqlcmd-18-client-container). Dev tooling only.

### Configuration & environment variables

All configuration is supplied via environment variables (`deploy/.env` or server env). `deploy/.env.example`
documents every key with an empty value:
- `ZHARFA_DATA_MODE`: required, `production` or `demo` (see Data mode above).
- `Bootstrap__AdminUsername`, `Bootstrap__AdminPassword`, `Bootstrap__AdminPasswordFile`: production first Admin (see above).
- `ZHARFA_MABNA_CONFIG_DIR`: host folder with the source map and allowlist (default `./mabna-config`, i.e. `deploy/mabna-config/`).
- `ConnectionStrings__Mabna`: read-only Mabna login. Blank keeps the connector disabled. Never commit it.
- `MabnaSource__AllowlistFile`, `MabnaSource__CommandTimeoutSeconds` (default `60`): the read allowlist and per-query timeout.
- `MabnaSync__SourceMapFile`: container path of the source map. Phase 8: the map may carry the seven
  Release 2 sales/receivables entities and the sales-specific `salesDiscountBasis`; the real map keeps a
  distinct name under `deploy/mabna-config/` (or `scratch/`) and is never stored under
  `deploy/mabna-sim/generated/`, which holds the simulator's `Sim*` map/allowlist only.
- `Sales__DiscountBasis` (optional, Phase 8): the sales discount basis, `line` or `lineAndDocument`;
  blank follows the map's `salesDiscountBasis.value`, and a production value that differs from the
  verified map item refuses startup.
- `Sync__NightlyEnabled` (`true`), `Sync__NightlyTime` (`02:00`), `Sync__TimeZone` (`Asia/Tehran`), `Sync__WeeklyFullLoadDay` (`Friday`), `Sync__PageSize` (`5000`, at most `MabnaSource__MaxRows`), `Sync__MaxRejectedRows` (`0`), `Sync__StaleAfterDays` (`35`). Blank means the default.
- `ZHARFA_BACKUP_DIR` (default `./backups`, i.e. `deploy/backups/`, gitignored), `BACKUP_KEEP` (`10`), `Backup__TimeoutSeconds` (`900`): database backups (see Restore / backup).
- `Purchasing__DiscountBasis`: `line` (default) or `lineAndDocument`.
- `DataQuality__EarliestJalaliDate`: default `1390-01-01`. Set on-site to the start date of Mabna's first fiscal year. Purchase documents dated earlier are flagged.
- `AI_PROVIDER_NAME`: Display name of the cloud AI provider (e.g. OpenAI).
- `AI_PROVIDER_ENDPOINT`: API base URL including any `/v1` path (e.g. `https://api.openai.com/v1`).
- `AI_PROVIDER_MODEL`: Model identifier (e.g. `gpt-4o-mini`).
- `AI_PROVIDER_EFFORT` / `LOCAL_AI_EFFORT`: optional reasoning effort (`none`, `minimal`, `low`, `medium`, `high`), sent as `reasoning_effort`; blank = not sent.
- `AI_PROVIDER_API_KEY`: API secret key.
  * These `AI_PROVIDER_*` / `LOCAL_AI_*` values are the fallback. An Admin can override every field, and save, replace, test or delete the cloud key, in Settings → AI (`#/settings/ai`, PRD v3.3). Those fields go to `install_setting`; the key goes, encrypted with ASP.NET Data Protection, to the api's `zharfa-secrets` volume (`AiSecrets__Directory=/var/lib/zharfa/secrets`), never to the database or a backup, and is never returned to the browser. Deleting the saved key falls back to `AI_PROVIDER_API_KEY`.
  * The volume also holds the Data Protection key ring, so sign-in sessions and the saved key survive restarts and updates. `zharfa.sh reset` (`down -v`) removes it: save the key again afterwards.
  * Changing the cloud provider's name or endpoint while it is enabled turns it off and clears the owner approval; enable it again with a new approval note.
- `INVENTORY_LOW_STOCK_THRESHOLD`: Optional threshold for low-stock inventory alerts (default `10`, one server-side threshold for all products).
- `POSTGRES_DB`, `POSTGRES_USER`, `POSTGRES_PASSWORD`: PostgreSQL connection credentials.
- `ZHARFA_PORT`: Published port for the reverse proxy (default `8080`). It is bound to `127.0.0.1` only, so no other machine on the network can connect (laptop install, PRD v3.1 F18).

## Migration & seed behavior

- Migrations run automatically at API startup:
  * Forward-only SQL migrations located in `db/migrations`.
  * Tracked in the `schema_migrations` table.
  * Each migration file runs inside its own database transaction.
  * The API fails fast on any migration error and halts startup.
- Seeds (`db/seed`) apply only in `demo` mode, and only when the `app_user` table is empty. `production` never applies them.
- NO manual DB edits and NO Mabna access at any point outside the read-only sync and the reconciliation (FR-014).

## Restore / backup

The `backup` service (`deploy/backup/backup-agent.sh`, same `postgres:18-alpine` image as `db`, so the
`pg_dump` / `pg_restore` versions match) writes PostgreSQL custom-format dumps to the host folder
`ZHARFA_BACKUP_DIR` (default `deploy/backups/`, gitignored; on an install, a folder outside the repository,
e.g. `C:/Users/<user>/zharfa-backups`). The newest `BACKUP_KEEP` files (default 10) are kept.
File names: `zharfa-<yyyymmdd-HHMMSS>-<reason>.dump`, reason `pre-sync`, `manual` or `pre-restore`.

- **Automatic**: before every sync run (manual or nightly). A failed backup fails the run with the data untouched.
- **On demand**: the Admin's **پشتیبان‌گیری اکنون** button on the Data sync page (`POST /api/admin/backups`,
  audited as `backup.created` / `backup.failed`), or `zharfa.sh backup` / `zharfa.ps1 backup`.
- **List**: the Data sync page, or `zharfa.sh backups` / `zharfa.ps1 backups`.
- **Restore** (operator only, never a button):

```bash
./deploy/zharfa.sh backups                                    # pick a file
./deploy/zharfa.sh restore zharfa-20261207-090000-pre-sync.dump
```

  Windows: `.\deploy\zharfa.ps1 restore zharfa-20261207-090000-pre-sync.dump`. The helper asks for `yes`,
  takes a `pre-restore` backup of the current data, stops the API, restores with
  `pg_restore --clean --if-exists --single-transaction` (a failed restore leaves the database as it was), and
  starts the API again. Then sign in and check the last sync time on the Data sync page.

The API and the agent share the folder: the API writes a request file under `.requests/` and waits up to
`Backup__TimeoutSeconds` for the answer; the API container never runs `pg_dump` and has no Docker access.
Dumps contain the install's data (real data on a production install): keep the folder on the same machine,
never in the repository or a synced cloud folder.

## Local AI over Purchasing (Release 1, Phase 4)

- The assistant runs by default on a local model on the company server (`LocalAi__*`).
- Optional sibling Ollama container:
  ```bash
  docker compose -f deploy/docker-compose.yml -f deploy/docker-compose.ollama.yml --profile ollama up -d
  ```
- Admins configure AI providers (name, endpoint, API type, model, effort, cloud key), list models and run connection tests via `#/settings/ai` (`/api/admin/ai*`, contract: [api.md §3–§5](../specs/006-local-ai-purchasing/contracts/api.md)).
- The default model is selected via the documented benchmark procedure:
  * Benchmark procedure & criteria: [contracts/benchmark.md](../specs/006-local-ai-purchasing/contracts/benchmark.md)
  * Pinned 7–8B candidate models: `qwen2:7b`, `qwen2.5:7b`, `llama3.1:8b` (research R24).
  * Benchmark runner script: `specs/006-local-ai-purchasing/scripts/run-benchmark.py`
  * Sample benchmark record: [specs/006-local-ai-purchasing/benchmark/SAMPLE.md](../specs/006-local-ai-purchasing/benchmark/SAMPLE.md)
  * Set `LOCAL_AI_MODEL` in `deploy/.env` to the benchmark winner (highest accuracy across the 20-question fixture; ties broken by faster median response time).
- Development outbound capture: set `AiProvider__CapturePath` in `deploy/.env` to record outbound chat-completions JSON for verification against the 9router overlay.

## Desktop Shell

The desktop shell connects to this deployment by setting:
`ZHARFA_FRONTEND_URL=http://localhost:8080` for the WebView2 shell.

## Vendor Financials & Balance Reconciliation (Release 1, Phase 6)

- Financials UI (`#/financials`) is visible only to roles with `vendor.financials` (`management`, `finance`).
- Run vendor balance reconciliation against synced Mabna data:
  ```bash
  docker compose -f deploy/docker-compose.yml run --rm api reconcile vendor-balance --month 1405-08
  ```
- Demo mode allows `candidate` balance formulas for simulation. Production requires accounting-confirmed formulas; unconfirmed candidate formulas return «داده در دسترس نیست».

## Notes

- Nothing here connects to any legacy system unless `ConnectionStrings__Mabna` is set in `deploy/.env`; left blank, the Mabna connector and the purchasing sync stay disabled.
- The API container mounts `deploy/mabna-config/` (gitignored except `.gitkeep`) read-only at `/etc/zharfa/mabna`. It holds the purchasing source map and the allowlist; their contents never enter git.
- AI keys and DB credentials live in `deploy/.env` / Docker secrets only.
- Release 1 deploys to the company LAN server only (HTTPS, no remote access).
