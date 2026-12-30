# Sales metrics: definitions

**Scope**: Release 2, Phase 8 (`zharfa-prd.md` v4.0, F35 AC1/AC4/AC5 for net sales only, F34; `specs/010-real-sales-data`).
**Single source**: each metric has exactly one definition here. The SQL in `db/migrations/0013_sales_kpis.sql`
and, for active pharmacies, `0014_active_pharmacies_need_lines.sql`
(`mabna.fn_sales_lines`, `mabna.fn_sales_totals`, `mabna.fn_first_sales_data_month`, `mabna.fn_active_pharmacies`,
`mabna.fn_top_sales_pharmacies`, `mabna.fn_top_sales_products`, `mabna.fn_sales_trend`) and the independent C#
recomputation in `backend/Zharfa.Api/Purchasing/SalesSourceTotalsCalculator.cs` (reusing `DiscountAllocator.cs`)
implement it. The reconciliation (`reconcile sales`) compares the two. A change to a definition changes both, and
the change is recorded here.

**Consumers**: the Overview sales section (Phase 8, F19 AC1), `reconcile sales` (Phase 8), and, in later phases,
sales reports, pharmacy pages, exports and AI answers. Every consumer uses these definitions unchanged.

**On-site confirmation (F35, PRD §13)**: the sales discount basis, the VAT treatment and the return month are
candidate defaults until accounting confirms or corrects them on the Phase 8 visit. Stored raw components
(gross amount, line discount, document discount, VAT) do not change, so a corrected presentation needs no resync:
update the map's `salesDiscountBasis`, this document and the reconciliation basis, then rerun.

## Conventions

- **Units**: Rial (ریال), stored as `numeric(24,4)` exactly as the source records them. The unit itself (Rial) is
  confirmed with the owner on-site. Displayed with Persian digits.
- **Sign**: every stored amount is non-negative, normalized at ingestion with the map's `amountSign`
  (`asIs`/`negate`/`abs`). The direction of a figure comes from the document type (invoice or return).
- **Period**: a Jalali month, taken from the document date (`jalali_year`, `jalali_month`). **A sales return counts
  in the month of its own document date**, not the month of the invoice it corrects (candidate default, PRD F35;
  accounting confirms on-site).
- **Cancelled documents**: excluded from every figure. The cancelled rule is a header column + value
  (`rule: column`) or `rule: none` when the source deletes cancelled documents (real Mabna cancels a sale by
  deleting its lines and zeroing the header, so an itemless header contributes nothing; a deleted document
  disappears from the copy on the next sync). The sync cannot apply any other rule, `zeroHeader` included: the
  sales figures are then «داده در دسترس نیست».
- **Pharmacy filter**: on the document header (`pharmacy_source_key`). A document with no pharmacy, or a key
  missing from the pharmacy master, is counted in the company totals under the unknown bucket «نامشخص».
- **Product filter**: on the line (`product_source_key`), applied after the document-discount allocation.
- **Separation**: net sales, cash received and the receivables balance are **three separate formulas**. None is
  presented as another, and a price difference between purchase and selling prices is never presented as profit
  or margin. Phase 8 defines the net-sales family only; the receivables/cash formulas come in Phase 12.
- **Receivables data**: receivable documents and cheques are synced and quality-checked in this phase, but no
  figure reads them.

## Discount basis

The sales discount basis is the sales-specific source-map item `salesDiscountBasis` (`value` + its own `status`),
**independent of the purchasing `discountBasis`**. `Sales__DiscountBasis`, when set, must equal the verified map
value in production (startup refusal otherwise); when unset it follows the map value. A missing or unverified
`salesDiscountBasis` leaves the sales line-amount figures «داده در دسترس نیست» — it never falls back to the
purchasing basis.

| Basis | Line amount | Status |
|---|---|---|
| `line` | `gross_amount − line_discount` | Fallback until the basis of Mabna's own sales report total is verified on-site. |
| `lineAndDocument` | `gross_amount − line_discount − share of doc_discount` | Candidate default (mirrors the verified purchasing rule; Mabna's own sales-report total subtracts both the header and the line discounts). |

Under `lineAndDocument` the document discount is allocated over every line of its document, by line amount,
with the exact-share rule verified for purchasing (`DiscountAllocator`, mirrored by `mabna.fn_sales_lines`):

1. Amounts are taken in units of 0.0001 (the storage scale), so the arithmetic is exact.
2. Each line's share is `round(doc_discount × line amount ÷ sum of the document's line amounts)`, rounded half away
   from zero to 4 decimals. The share is zero when the discount or the line total is zero.
3. The rounding remainder (`doc_discount − sum of shares`) goes to the largest line; a tie goes to the lowest line
   key. The shares add up to the document discount exactly.
4. The product filter applies after the allocation, so a product's share uses the document's other lines too.
5. A document with no line has nothing to allocate to, so its document discount is not applied.

## Figures (per Jalali month, optional pharmacy or product filter)

**Line amount** (per line): as above. Excludes VAT.

**Gross sales** = Σ line amount of non-cancelled sales **invoices** (after the chosen basis, before subtracting
returns, excluding VAT). The discount is shown separately; **no pre-discount amount is displayed**. When a
pre-discount figure is ever needed it is computed server-side and is **invoice-only**: Σ invoice line amounts
before discounts + Σ invoice discounts (line discounts and document-discount shares of invoices only — return
discounts never enter it). It is never derived as `gross + discounts`: that sum adds the return discounts to an
invoice-only gross and overstates the figure. Neither amount is labelled «فروش ناخالص» other than gross sales itself.

**Returns** = Σ line amount of non-cancelled sales **returns** (a positive figure).

**Net sales** = gross sales − returns. **May be negative** in a month where returns exceed invoices and is shown
as it is, never floored at zero. Excludes VAT; dated by document date.

**Discounts** = Σ (line discounts + document-discount shares under `lineAndDocument`) of invoices and returns
(a positive figure; the return discounts are part of it, which is exactly why the pre-discount identity above is
invoice-only).

**VAT (net)** = Σ invoice line VAT − Σ return line VAT, with **invoice VAT** and **return VAT** shown separately.
The VAT column is a mapped source item: when it is unmapped (`salesLine.vat` unknown), every VAT figure is
«داده در دسترس نیست» rather than zero. VAT does not depend on the discount basis.

**Active pharmacies** = count of distinct pharmacy source keys with ≥1 non-cancelled sales document (invoice or
return) that has ≥1 line, in the month. A document without lines (for example a sale cancelled by deleting its lines
and zeroing the header) does not count. The figure therefore needs the sales line table. A key missing from the pharmacy master still counts; a document with no pharmacy key
(the unknown bucket) does not.

**Top 5 pharmacies** / **Top 5 products** = net sales grouped by the pharmacy (document header) or product (line),
highest first, at most 5 rows; fewer are shown when fewer exist. A missing or unknown key forms ONE bucket
«نامشخص» (`~unknown`) included in the totals. A tie at the boundary goes to the **lowest source key**. Top products
needs the shared-master decision (`productMaster.shared`, on-site): while it is unverified, only top products reads
«داده در دسترس نیست».

**Comparison** = net sales vs the immediately preceding Jalali month. The percent is null when the previous net is
zero (no misleading percentage); the whole comparison is «داده در دسترس نیست» (`no-previous-data`) when the previous
month precedes the first month with synced sales documents.

**Trend** = net sales for the 12 Jalali months ending at the selected month. A month before the first synced month
is unavailable, not zero; a month with no sales activity is zero.

**Zero-sales month**: a month with no sales figures returns zero (not «داده در دسترس نیست») when the definition
items are verified and a successful sync exists.

## Availability

A figure is available only when a successful sync exists and every source item it depends on is usable
(`confirmed`/`corrected` in production, `candidate` also in demo); otherwise it is `null` with a reason code
(`no-successful-sync`, `source-item-unverified`, `source-item-unmapped`, `no-previous-data`). The per-figure
dependency map lives in `specs/010-real-sales-data/data-model.md` §4 and `SalesMetricAvailability`. When a
confirmed table is still skipped by the sync because an essential item is unusable (for example the page column of
a composite key), the figures that read it are unavailable and the Data sync page shows a warning. Purchasing
figures are never affected by a sales unavailability, and vice versa.

## Reconciliation

`reconcile sales --month YYYY-MM [--pharmacy key | --product key] [--basis line|lineAndDocument] [--show-amounts]`
compares `mabna.fn_sales_totals` (the system side) with `SalesSourceTotalsCalculator` over a fresh guarded source
read (the source side), metric by metric: `net`, `gross`, `returns`, `discounts`, `vat` — exact decimal equality.
A mismatch writes a `reconciliation.mismatch` audit row and blocks sign-off. An unavailable metric is listed
`unavailable`, never counted as a pass: **for sales it also blocks sign-off** — the run outcome is not `pass`
and the CLI exits non-zero (unavailable/mismatch 1, error 2, all-pass 0). Release 1 `reconcile purchasing` and
`reconcile vendor-balance` keep their current behavior. In production the amounts are not printed unless
`--show-amounts`.
