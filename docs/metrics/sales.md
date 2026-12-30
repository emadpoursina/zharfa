# Sales metrics: definitions

**Scope**: Release 2, Phase 8 (`zharfa-prd.md` v4.0, F35 AC1/AC4/AC5 for net sales and the with-tax total, F34;
`specs/010-real-sales-data` and `specs/011-sales-returns-and-tax`).
**Single source**: each metric has exactly one definition here. The SQL in `db/migrations/0015_sales_returns_and_tax.sql`
(`mabna.fn_sales_lines`, `mabna.fn_sales_totals`, `mabna.fn_first_sales_data_month`, `mabna.fn_active_pharmacies`,
`mabna.fn_top_sales_pharmacies`, `mabna.fn_top_sales_products`, `mabna.fn_non_pharmacy_net_sales`, `mabna.fn_sales_trend`)
and the independent C# recomputation in `backend/Zharfa.Api/Purchasing/SalesSourceTotalsCalculator.cs` (reusing
`DiscountAllocator.cs`) implement it. `reconcile sales` compares the two. A change to a definition changes both, and
the change is recorded here.

**Consumers**: the Overview sales section (Phase 8, F19 AC1), `reconcile sales` (Phase 8), and, in later phases,
sales reports, pharmacy pages, exports and AI answers. Every consumer uses these definitions unchanged.

## Confirmed rules (2026-12-28/30 verification; owner/accounting answers)

- **Line sources**: sales invoice lines live in the sales-line table and belong only to invoice headers
  (`salesLine`). Sales return lines live in the shared inventory-line table in their own entity
  (`salesReturnLine`) and belong only to return headers; the same physical table also holds purchase lines and
  other operations, which are expected and skipped before mapping (never a reject or Data-quality issue). An
  invoice-line key and a return-line key may collide without ambiguity.
- **Return line amount**: quantity × the verified price column (never the placeholder price-like column), with
  the mapped sign normalized non-negative; line discount is read.
- **Header tax**: tax is one header-level amount on the invoice header and on the return header, on top of the
  sales amount after discounts. There is no usable line-level tax and no line VAT is read or stored; the retired
  `salesLine.vat` map item is ignored.
- **Discounts**: `lineAndDocument` — line discount plus the exact-share header (document) discount — is confirmed
  for sales. There is no fallback to the purchasing discount basis. A post-invoice discount lowers only the
  pharmacy's debt and never reduces sales.
- **Return month**: a return counts in the month of its own document date (the month the goods come back), not
  the invoice's month.
- **Cancelled rule**: `none` — staff register a cancelled invoice as a return; no cancelled column is assumed.
- **Units**: amounts are in Rial, stored as `numeric(24,4)` and rounded to 4 decimals as storage does.
- **Shared product master**: purchases and sales share one product master (`productMaster.shared`), including the
  unknown-product bucket in top products.
- **Customer types**: the customer master has a type code with three kinds (pharmacy, other, staff). The map
  records which value(s) mean pharmacy (`customerTypes.pharmacyValues`). Only pharmacy-kind customers count in
  active pharmacies and top pharmacies; all customer kinds count in company totals. Any non-blank type value not in
  the pharmacy values is a known non-pharmacy customer (other/staff); a blank/NULL type or a missing master row is
  unknown and counts in company totals only.
- **Returns have no representative**, returns with no original-invoice link still count, and every final return
  counts regardless of return type. Not-final return headers (document number 0 or blank) are excluded by the map's
  `Ne 0` finality filter.

## Conventions

- **Sign**: every stored amount is non-negative, normalized at ingestion with the map's `amountSign`
  (`asIs`/`negate`/`abs`). The direction of a figure comes from the document type (invoice or return).
- **Period**: a Jalali month, taken from the document date (`jalali_year`, `jalali_month`). A sales return counts
  in the month of its own document date.
- **Cancelled documents**: excluded from every figure (rule `none`, as above).
- **Pharmacy filter**: on the document header (`pharmacy_source_key`). It selects whole documents, so header tax
  is filtered with the document.
- **Product filter**: on the line (`product_source_key`), applied after the document-discount allocation.
- **Separation**: net sales, cash received and the receivables balance are **three separate formulas**. None is
  presented as another, and a price difference between purchase and selling prices is never presented as profit
  or margin. Phase 8 defines the sales net-sales family, VAT, with-tax total and the non-pharmacy line; the
  receivables/cash formulas come in Phase 11.
- **Receivables data**: receivable documents and cheques are synced and quality-checked, but no sales figure reads
  them.

## Discount basis

The sales discount basis is the sales-specific source-map item `salesDiscountBasis` (`value` + its own `status`),
**independent of the purchasing `discountBasis`**. `Sales__DiscountBasis`, when set, must equal the verified map
value in production (startup refusal otherwise); when unset it follows the map value. A missing or unverified
`salesDiscountBasis` leaves the sales line-amount figures «داده در دسترس نیست» — it never falls back to the
purchasing basis.

| Basis | Line amount | Status |
|---|---|---|
| `line` | `gross_amount − line_discount` | Not the confirmed sales rule; kept only as an explicit alternative. |
| `lineAndDocument` | `gross_amount − line_discount − share of doc_discount` | **Confirmed** for sales. |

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

**Line amount** (per line): as above. Excludes tax.

**Gross sales** = Σ line amount of non-cancelled sales **invoices** (after the chosen basis, before subtracting
returns, excluding tax). The discount is shown separately; **no pre-discount amount is displayed**. When a
pre-discount figure is ever needed it is computed server-side and is **invoice-only**: Σ invoice line amounts
before discounts + Σ invoice discounts (line discounts and document-discount shares of invoices only — return
discounts never enter it). It is never derived as `gross + discounts`. Neither amount is labelled «فروش ناخالص»
other than gross sales itself.

**Returns** = Σ line amount of non-cancelled sales **returns** (a positive figure).

**Net sales** = gross sales − returns. **May be negative** in a month where returns exceed invoices and is shown
as it is, never floored at zero. **Excludes tax**; dated by document date.

**Discounts** = Σ (line discounts + document-discount shares under `lineAndDocument`) of invoices and returns
(a positive figure; the return discounts are part of it).

**VAT (net)** = Σ invoice header tax − Σ return header tax, with **invoice tax** and **return tax** shown
separately. A header amount is read from the invoice/return header tax column; a mapped NULL header tax is zero;
a non-numeric or negative header tax rejects the row. VAT is available when a successful sync exists and both
header entities and their `tax` map items are usable; it does **not** depend on the discount basis, the line
entities or the retired line VAT item. When a tax item is unmapped or unverified, VAT and the with-tax total are
«داده در دسترس نیست» with their own reason, never zero. **Under a product filter VAT is unavailable** because a
product-level tax total cannot be split out of the header amount; a pharmacy filter selects whole documents, so
VAT is available there. A zero-tax month has VAT zero (not unavailable).

**With-tax total** = net sales + net tax (the VAT above). It is null when net sales or VAT is null; a zero-tax
month makes it equal to net sales; it may be negative and is shown as it is. It is always shown separately from
net sales and is never labelled net sales; net sales stays excluding tax.

**Active pharmacies** = count of distinct **pharmacy-kind** customer keys with ≥1 non-cancelled sales document
(invoice or return) that has ≥1 line in the month (`sales_line` for invoices, `sales_return_line` for returns).
A document without lines does not count. Non-pharmacy customers, documents with no pharmacy key and keys missing
from the master do not count. Classification: pharmacy-kind = master row exists and its non-blank type value is
one of `customerTypes.pharmacyValues`.

**Top 5 pharmacies** = net sales grouped by **pharmacy-kind** customer (document header), highest first, at most 5
rows; fewer are shown when fewer exist. A tie at the boundary goes to the **lowest source key**. Non-pharmacy and
unknown/missing-master customers never appear. The top-pharmacy groups do not sum to the company net sales
because other/staff and unknown customers are included in company totals only.

**Top 5 products** = net sales grouped by product (line), over all customer kinds, highest first, at most 5 rows;
fewer are shown when fewer exist. Lines without a product or a missing product master form ONE unknown bucket
«نامشخص» (`~unknown`). A tie goes to the **lowest source key**. Top products needs the shared-master decision
(`productMaster.shared`): while it is unverified, only top products reads «داده در دسترس نیست».

**Non-pharmacy net sales** = the month's net sales (invoices − returns by own document date) from known
non-pharmacy customers: master row exists and its non-blank type value is not in `customerTypes.pharmacyValues`.
Blank/NULL type values and keys missing from the master are unknown and excluded from this line (they stay in
company totals). It is computed server-side and available only when net sales, the customer-type mapping and both
header pharmacy links are usable.

**Company totals** (net, gross, returns, discounts, VAT, with-tax total, comparison, trend, top products and the
non-pharmacy line) include every customer kind, including unknown blank/NULL types and missing-master keys.
Return lines have no representative and do not require a linked original invoice; unusual return types count
like any other final return.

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
(`no-successful-sync`, `source-item-unverified`, `source-item-unmapped`, `no-previous-data`, `resync-required`).
Map reasons always win: an unmapped or unverified item returns its own reason before any resync check, so a
Release-1-only map never becomes `resync-required`.

Migration `0015` gives `mabna.sales_copy_format` one deterministic jsonb value holding, per sales table, a
fully-read signature: object, applied filters (column/op/value), cancelled rule, date format, amount
sign/combination and a logical-item → resolved source-column(s) map containing only items usable in that data
mode at the time. Serialization is canonical (fixed key/array ordering, absent rather than null for unused
items), so an unchanged map never looks changed. The saved value holds source column names and is never returned
through any API response, log or error message. The sync writes a table's signature in the same transaction only
when that table was fully read in this run; every successful sync writes the resulting signature map in the same
transaction, including when no table was fully read. It removes the saved signature of every sales table that is
not in the current mapping (not read in this run), keeps the saved value for a mapped table read incrementally,
and replaces it for a mapped table read fully. A map with no sales entity writes an empty map without failing
and without changing any Release 1 table, marker or behaviour; an unmapped table never forces a read. A failed
run rolls both data and signatures back. A table whose entity was skipped because it was unusable or unmapped
(for example confirmed -> candidate during a sync) and is then confirmed again counts as never read until one
forced full read writes its signature; after that successful full read no difference remains, so the next sync
is not forced again.

When the format marker is missing or `< 2` (or a table signature is missing), the saved signatures are treated as
never read. Otherwise a usable item whose signature differs from the saved value, or was never read, gives
`resync-required` ONLY for the figures that depend on that item: confirming header tax blanks VAT and with-tax
but not net; confirming a representative blanks nothing. There are no stored-data checks: blank customer types
on every row yield active pharmacies `0`, top pharmacies `[]` and non-pharmacy net `0`, not `resync-required`.
`customerTypes.pharmacyValues` is applied at query time, so changing only the values list needs no resync.

Net/gross/returns/discounts depend on both headers, both line entities (`salesLine` and `salesReturnLine`) and the
discount fields; VAT depends only on both headers and both header `tax` items; with-tax depends on net and VAT;
active/top pharmacies and non-pharmacy net additionally depend on the header pharmacy keys, pharmacy master and
customer type mapping; top products additionally depends on the shared product master and the product key on both
line entities. Each figure shows `null` with its own reason and independent figures stay shown. When a confirmed
table is still skipped by the sync because an essential item is unusable, the dependent figures are unavailable
and the Data sync page shows a warning naming logical items only. Overview and `reconcile sales` use this same
evaluation. Purchasing figures are never affected by a sales unavailability, and vice versa.

## Reconciliation

`reconcile sales --month YYYY-MM [--pharmacy key | --product key] [--basis line|lineAndDocument] [--show-amounts]`
compares `mabna.fn_sales_totals` (the system side) with `SalesSourceTotalsCalculator` over a fresh guarded
keyset-paged source read (the source side: `salesInvoice`/`salesReturn` headers including `tax`, `salesLine`
invoice lines attached only to invoice headers, `salesReturnLine` return lines attached only to return headers
with foreign shared-table rows skipped), metric by metric: `net`, `gross`, `returns`, `discounts`, `vat` — exact
decimal equality, sharing no SQL with the system side. A mismatch writes a `reconciliation.mismatch` audit row and
blocks sign-off. An unavailable metric is listed `unavailable`, never counted as a pass: under a product filter
VAT is unavailable because header tax cannot be split by product; a stale marker or a per-table signature gap
marks only the affected metrics `resync-required` through the same `SalesMetricAvailability.Evaluate` the
Overview uses (map reasons win; saved source column names are never logged); **for sales unavailable also blocks
sign-off** — the run outcome is not `pass` and the CLI exits non-zero (unavailable/mismatch 1, error 2, all-pass
0). A filtered run also depends on the filter's own key item: `--pharmacy` requires header `pharmacyKey` on
both `salesInvoice` and `salesReturn` (map reason and `items.pharmacyKey` signature check on both header
tables), and `--product` requires line `productKey` on both `salesLine` and `salesReturnLine` (map reason and
`items.productKey` signature check on both line tables) for the four line metrics. A production candidate or
unusable key item records the affected metrics `unavailable` with the map reason; a key item confirmed after a
sync that omitted it records `resync-required`; either keeps the outcome not `pass`, exits 1, and never produces
a false system-zero/source-real mismatch or a `reconciliation.mismatch` audit row. Unfiltered runs are
unchanged. Release 1 `reconcile purchasing` and `reconcile vendor-balance` keep their current behavior. In
production the amounts are not printed unless `--show-amounts`.
