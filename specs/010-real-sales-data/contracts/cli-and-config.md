# Contract: CLI and Configuration (Phase 8)

All Release 1 configuration keys and commands keep their behavior. Additions only.

## 1. `reconcile sales`

Run inside the API project (same DI, connectors, guards and configuration as the API, no web
host):

```bash
dotnet run --project backend/Zharfa.Api -- reconcile sales \
  --month YYYY-MM \
  [--pharmacy <key> | --product <key>] \
  [--basis line|lineAndDocument] \
  [--show-amounts]
```

- `--month` required, Jalali `YYYY-MM` (Latin or Persian digits accepted; 1..12).
- `--pharmacy` and `--product` mutually exclusive; optional; each value is a source key.
- `--basis` optional; defaults to the configured `Sales__DiscountBasis` (or the map's sales-specific
  `salesDiscountBasis.value` when the configuration is unset); values `line` | `lineAndDocument`.
- `--show-amounts` prints totals in production mode too (default hides amounts in production).

Behavior mirrors `reconcile purchasing`:

1. **System side**: `mabna.fn_sales_totals(year, month, pharmacy, product, basis)`.
2. **Source side**: fresh guarded keyset-paged read through `IMabnaReader` of mapped sales
   documents/lines for the period and filter, summed independently in C#
   (`SalesSourceTotalsCalculator`), sharing no SQL with the system side.
3. Compare separately and exactly: `net`, `gross`, `returns`, `discounts`, `vat`.
4. Log one `reconciliation_run` row per metric with month, filter (`filter_kind = 'none'` with no
   filter, `'pharmacy'` for `--pharmacy`, `'product'` for `--product`; `0013` extends the CHECK
   additively to accept `pharmacy`), basis, system total, source total, difference, outcome
   (`pass` | `mismatch` | `unavailable` | `error`).
5. Unavailable metrics (source item not usable, no successful sync, missing map item) are listed
   and logged as `unavailable`; they never count as a pass: they block sign-off, the run outcome is
   not `pass` (precedence `error` > `mismatch` > `unavailable` > `pass`), and the CLI exits
   non-zero. Sales uses strict handling in the reused comparator (an opt-in flag); Release 1
   `reconcile purchasing` and `reconcile vendor-balance` keep their current behavior unchanged.
6. Any mismatch writes `audit_log` action `reconciliation.mismatch` (actor `cli:reconcile`) with
   period, filter, both totals and difference, and the command does not pass.
7. Exit codes: `0` all compared metrics pass; `1` any mismatch or any unavailable metric blocking
   a pass; `2` usage/config/error.
8. Output is a single JSON result line plus a summary; in production amounts are redacted unless
   `--show-amounts`.

Other commands (`reconcile purchasing`, `reconcile vendor-balance`) are unchanged; unknown
subcommands and options exit 2 with Persian + English usage.

## 2. Configuration keys (existing, reused, plus one new optional sales key)

No new required environment variables. Existing keys reused:

| Key | Use |
|---|---|
| `Zharfa__DataMode` | `production` or `demo`; required; determines map item usability and example allowlist use |
| `MabnaSync__SourceMapFile` | Gitignored map file; now may include the seven Release 2 entities and `salesDiscountBasis`; never stored under `deploy/mabna-sim/generated/` |
| `MabnaSync__AllowlistFile` | Allowlist; production gains a Release 2 object only after confirmation; simulator/demo uses the committed `Sim*` example |
| `Sync__PageSize`, `Sync__MaxRejectedRows`, `Sync__CommandTimeoutSeconds` (default 60), `Sync__NightlyTime`, `Sync__TimeZone`, `Sync__WeeklyFullLoadDay` | Unchanged sync options |
| `Sync__FaultInjection__FailAfterTables` | Dev+demo only; still forces mid-run failure |
| `ConnectionStrings__Zharfa`, `ConnectionStrings__Mabna` | Unchanged |

New optional key (Phase 8):

| Key | Use |
|---|---|
| `Sales__DiscountBasis` (optional) | `line` | `lineAndDocument`; if unset defaults to the map's sales-specific `salesDiscountBasis.value`; in production an explicit value must match the verified `salesDiscountBasis.value` (usable status) or startup/sync is refused like purchasing |

The new optional key must be documented in `deploy/.env.example` and READMEs. Secrets stay in env /
Docker secrets only.

## 3. Benchmark recording

The full-volume benchmark is executed by the developer via gitignored scripts under
`deploy/mabna-sim/generated/` against the simulator seeded at full capture volume in demo mode
(`Sim*` synthetic data, not production-mode real data). Only the measured per-table and total
durations and pass/fail against §8 targets (30-minute first full load, 15-minute later incremental)
are recorded in the feature docs; no rows, real names or amounts.
