# Contract: CLI and Configuration (011 additions)

Builds on `specs/010-real-sales-data/contracts/cli-and-config.md`. No new configuration keys
or commands.

## 1. `reconcile sales`

```bash
dotnet run --project backend/Zharfa.Api -- reconcile sales \
  --month YYYY-MM [--pharmacy <key> | --product <key>] \
  [--basis line|lineAndDocument] [--show-amounts]
```

- Same options, parsing and exit codes as 010 (0 all pass; 1 mismatch or unavailable; 2
  usage/config/error).
- **System side**: `mabna.fn_sales_totals(year, month, pharmacy, product, basis)` (now returns
  VAT from headers and `with_tax`; product filter yields NULL VAT).
- **Source side**: fresh guarded keyset-paged reads through `IMabnaReader` of
  `salesInvoice`/`salesReturn` headers (incl. `tax`), `salesLine` (invoice lines attached only
  to invoice headers) and `salesReturnLine` (return lines attached only to return headers;
  foreign rows in the shared table skipped without counting toward rejects), mapped by the
  sync mappers and summed in C# (`SalesSourceTotalsCalculator`); shares no SQL with the system
  side.
- Metrics: `net`, `gross`, `returns`, `discounts`, `vat`; exact decimal equality.
  - `--pharmacy` filters whole documents, so header tax is filtered and `vat` is compared.
  - `--product` filters lines; VAT cannot be derived from header tax, so `vat` is recorded
    `unavailable`, the run outcome is not `pass`, and the CLI exits 1.
- **Stale copy / signatures**: when `mabna.sales_copy_format.format < 2` (or the row is
  missing), saved per-table fully-read signatures are treated as never read; a usable item whose
  signature is missing (never read) or differs marks only the metrics that depend on it
  `unavailable` with reason `resync-required` through the same evaluation as the Overview (map
  reasons win; a missing saved value counts as never read). Every successful sync writes the
  resulting signature map in the transaction (including when no table was fully read), removing
  signatures of sales tables not in the current mapping, keeping incremental values and replacing
  fully-read tables, and sets format 2 on success; a re-confirmed table counts as never read until
  one forced full read, while an unmapped table never forces one. The outcome is not `pass` and
  the CLI exits 1. Saved source column names are never logged or returned.
- **Filter key item**: a filtered reconciliation also depends on the filter's own key item.
  `--pharmacy` requires header `pharmacyKey` on both `salesInvoice` and `salesReturn` (map reason
  and signature check of its slot on both header tables) for the compared metrics; `--product`
  requires line `productKey` on both `salesLine` and `salesReturnLine` for net/gross/returns/
  discounts while `vat` stays unavailable. A production candidate/unverified key records the
  affected metrics `unavailable` with the map reason; a key confirmed after a sync that omitted it
  records `resync-required`; either keeps the outcome not `pass`, exits 1, and never produces a
  false system-zero/source-real mismatch or `reconciliation.mismatch` audit row. Unfiltered runs
  are unchanged.
- Mismatch logs `reconciliation.mismatch` (unchanged). Amounts redacted in production unless
  `--show-amounts`. Release 1 commands (`reconcile purchasing`, `reconcile vendor-balance`)
  unchanged.
