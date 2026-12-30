# Source verification record: sales (Release 2, Phase 8)

**Feature**: specs/010-real-sales-data (updated by specs/011-sales-returns-and-tax) | **Checklist**:
`specs/002-mabna-accounting-connector/onsite-checklist.md` §7.9 | **FR**: FR-001–FR-006

This is the committed, logical-name record of the Release 2 sales source items. It holds **no real
Mabna object, column or code names, no customer names, no rows and no amounts**. The real names and
statuses live only in the gitignored on-site source map (`MabnaSync__SourceMapFile`), which is what
the code enforces. The committed example map (`deploy/mabna-sim/example/`, made-up `Sim*` names)
shows the off-site candidate pattern.

## Leak-check baseline exception (SC-008, T072)

SC-008's zero-real-names check is scoped to what Release 2 Phase 8 adds or changes: the sweep for
this phase (git diff against master plus untracked non-ignored files, covering committed `specs/`,
`docs/`, `deploy/mabna-sim/example/` and the READMEs) is clean — every real identifier the sweep
found in a Phase 8 file was scrubbed to logical or made-up `Sim*` names. Pre-existing occurrences
from the Release 1 baseline stay committed **outside this phase's scope**, owner-accepted for now
and reserved for a separate documentation clean-up; a phase run does not edit the governing PRD,
the phase plan or other phases' spec folders to remove them. They live in:

- the governing PRD's risk table (one risk names the real sales report view) and the superseded
  spec 002 (its source-candidates list and its cancelled/returned-invoices answer name the real
  cheque and sales objects);
- other Release 1 baseline files: the simulator example capture and the simulator README carry a
  few real column names; Release 1 test fixtures and record properties reuse a few generic
  source-style column names; the simulator's database name mirrors the real database name by
  design.

None of these is copied into any Phase 8 or 011 file, map, example or document, and this record
deliberately does not repeat the names. The quickstart Flow 11 leak-check step points here.

Status vocabulary: `unknown` (not verified / not usable) | `candidate` (off-site candidate exists;
unusable in production) | `confirmed` (verified on-site) | `corrected` (verified and corrected
on-site). Production figures use only `confirmed`/`corrected` items; an unverified item makes only
the figures that depend on it read «داده در دسترس نیست» ("data unavailable"). The `Status` column
of the logical-items table below is the machine-checked status field; the legend and notes use
the status words for explanation only. The live map keeps every entity/item `candidate` until the
owner explicitly approves it.

Verified date: 2026-12-28/30 verification (Jalali `1405/10/07–09`), recorded here with logical
names only.

**Status 2026-12-30:** the 2026-12-28/30 owner/team verification recorded every sales logical
item below as `confirmed`, `corrected` or `unknown`; the live source map stays `candidate` until
the owner approves it, and the on-site real-month reconciliation row stays **pending** for the
owner step (T031/T063). Real Mabna names and the verification results are never committed.

## Logical items

| # | Logical item | Status | Verified (Jalali) | Note |
|---|---|---|---|---|
| 1 | Pharmacy (customer) master: table (object and entity status) | confirmed | 1405/10/07–09 | Entity `pharmacy`; customer master verified |
| 2 | Pharmacy (customer) master: key | corrected | 1405/10/07–09 | Single code column (not centre + code); separate unique page column, `pageColumn` optional for this single-column key |
| 3 | Pharmacy master: name | unknown | | Not addressed by the 2026-12-28/30 brief; not relied on for the verified rules |
| 4 | Pharmacy master: optional code | unknown | | Not needed by Phase 8 figures |
| 5 | Pharmacy master: active marker | unknown | | Optional |
| 6 | Pharmacy master: change marker | confirmed | 1405/10/07–09 | Full read strategy with keyset paging (bounded pages) |
| 7 | Sales representative master: table (object and entity status) | confirmed | 1405/10/07–09 | Entity `salesRepresentative`; stored, no Phase 8 figure depends on it |
| 8 | Sales representative master: key | corrected | 1405/10/07–09 | Single code column; separate unique page column, `pageColumn` optional for this single-column key |
| 9 | Sales representative master: name | unknown | | Not addressed by the 2026-12-28/30 brief |
| 10 | Sales representative master: change marker | confirmed | 1405/10/07–09 | Full read strategy with keyset paging (bounded pages) |
| 11 | Sales invoice header: table, operation filter and entity status | confirmed | 1405/10/07–09 | Entity `salesInvoice`; header table and operation filter separate it from return/purchase headers |
| 12 | Sales invoice header: key | corrected | 1405/10/07–09 | Composite business key (shared header key shape); separate unique page column |
| 13 | Sales invoice header: document number | confirmed | 1405/10/07–09 | Every 1405 invoice has a final number |
| 14 | Sales invoice header: pharmacy key | confirmed | 1405/10/07–09 | Customer key used for customer-type classification |
| 15 | Sales invoice header: sales representative key | unknown | | Optional for Phase 8 figures; not addressed by the brief |
| 16 | Sales invoice header: document date and format | confirmed | 1405/10/07–09 | Document date is the month basis; format recorded in the map |
| 17 | Sales invoice header: operation code(s) selecting invoices | confirmed | 1405/10/07–09 | Operation filter separates invoice, return and purchase document kinds |
| 18 | Sales invoice header: cancelled rule | confirmed | 1405/10/07–09 | Rule `none`: staff register a cancelled invoice as a return; no cancelled column read |
| 19 | Sales invoice header: document discount | confirmed | 1405/10/07–09 | Header (document) discount on the invoice header; basis `lineAndDocument` |
| 20 | Sales invoice header: change marker | confirmed | 1405/10/07–09 | Full read strategy with keyset paging (bounded pages) |
| 21 | Sales return header: table, operation filter and entity status | corrected | 1405/10/07–09 | Entity `salesReturn`; shares the physical header table with purchase headers, separated by operation filters |
| 22 | Sales return header: key | corrected | 1405/10/07–09 | Composite business key (same shape as purchase headers); may equal an invoice line's document key without misattaching |
| 23 | Sales return header: document number | corrected | 1405/10/07–09 | Finality filter `Ne 0` excludes documents with number 0 or empty; unusual return types count like any final return |
| 24 | Sales return header: pharmacy key | confirmed | 1405/10/07–09 | Customer key used for customer-type classification |
| 25 | Sales return header: sales representative key | corrected | 1405/10/07–09 | Returns have no representative of their own (always empty); not mapped/read, stored NULL |
| 26 | Sales return header: document date and format | confirmed | 1405/10/07–09 | Document date equals execution date on every final return; return counts in its own document month |
| 27 | Sales return header: operation code(s) selecting returns | confirmed | 1405/10/07–09 | Operation filter separates returns from purchase headers on the shared table; combined with the `Ne 0` finality filter |
| 28 | Sales return header: cancelled rule | confirmed | 1405/10/07–09 | Rule `none` (same as invoice; a cancelled invoice is registered as a return) |
| 29 | Sales return header: document discount | confirmed | 1405/10/07–09 | Header (document) discount on the return header; basis `lineAndDocument` |
| 30 | Sales return header: change marker | confirmed | 1405/10/07–09 | Full read strategy with keyset paging (bounded pages) |
| 31 | Sales line: table (object and entity status) | corrected | 1405/10/07–09 | Entity `salesLine` holds sales-invoice lines only; return lines are the separate `salesReturnLine` entity on the shared inventory-line table |
| 32 | Sales line: key | confirmed | 1405/10/07–09 | Line key unique within its invoice document |
| 33 | Sales line: document key (link to header) | corrected | 1405/10/07–09 | Links only to `salesInvoice` header key and matching arity; never attaches to `salesReturn` |
| 34 | Sales line: product key | confirmed | 1405/10/07–09 | Shared product master with purchases; unknown-product bucket |
| 35 | Sales line: quantity | confirmed | 1405/10/07–09 | Non-null quantity kept for NULL-price lines; NULL quantity keeps existing behavior |
| 36 | Sales line: gross amount | corrected | 1405/10/07–09 | A NULL price/amount line is imported with its quantity and gross 0, flagged `sales-line-null-price`; never rejected for NULL price; no negatives |
| 37 | Sales line: gross amount sign | confirmed | 1405/10/07–09 | Sign normalized non-negative; no negatives in verified data; negative rejects |
| 38 | Sales line: line discount | confirmed | 1405/10/07–09 | Line discount read; basis `lineAndDocument` |
| 39 | Sales invoice header: tax (replaces retired sales line VAT) | confirmed | 1405/10/07–09 | One header-level tax amount on top of the sales amount after discounts, equal to the detailed tax-line total; no usable line-level tax; old line VAT item retired and never read |
| 40 | Sales line: change marker | confirmed | 1405/10/07–09 | Full read strategy with keyset paging (bounded pages) |
| 41 | Receivable document: table (object and entity status) | corrected | 1405/10/07–09 | Role corrected: opening balances only, still unusable as the receivables source; no receivables figure computed (Phase 12) |
| 42 | Receivable document: key | unknown | | Not usable as the receivables source; Phase 12 |
| 43 | Receivable document: document number | unknown | | Phase 12 |
| 44 | Receivable document: pharmacy key | unknown | | Phase 12 |
| 45 | Receivable document: document date and format | unknown | | Phase 12 |
| 46 | Receivable document: amount | unknown | | Stored only; Phase 12 |
| 47 | Receivable document: cancelled rule | unknown | | Phase 12 |
| 48 | Receivable document: change marker | unknown | | Phase 12 |
| 49 | Receivable cheque: table (object and entity status) | unknown | | Synced and validated only, no Phase 8 figure; customer link and last state not in the cheque table itself, Phase 12 |
| 50 | Receivable cheque: key | unknown | | Phase 12 |
| 51 | Receivable cheque: pharmacy key | unknown | | Customer link not in the cheque table itself and not expressible by the map yet; stays unknown/candidate, Phase 12 |
| 52 | Receivable cheque: issue date and format | unknown | | Not used in Phase 8; Phase 12 |
| 53 | Receivable cheque: due date | unknown | | Corrected semantics for Phase 12: overdue counts from the invoice due date |
| 54 | Receivable cheque: amount | unknown | | Stored only; Phase 12 |
| 55 | Receivable cheque: instrument type | unknown | | Stored for later phases |
| 56 | Receivable cheque: state | unknown | | Last state not in the cheque table itself and not expressible by the map yet; stays unknown/candidate, Phase 12 |
| 57 | Receivable cheque: cancelled rule | unknown | | Phase 12 |
| 58 | Receivable cheque: change marker | unknown | | Phase 12 |
| 59 | Amount unit | confirmed | 1405/10/07–09 | Rial for every sales/receivables amount |
| 60 | Discount basis of Mabna's own sales report total (map item `salesDiscountBasis`, own status, independent of purchasing) | confirmed | 1405/10/07–09 | `lineAndDocument`: line discount + header (document) discount both subtracted; no purchasing fallback |
| 61 | Shared product master (purchases and sales) | confirmed | 1405/10/07–09 | `productMaster.shared = true`; purchases and sales share the same product master/codes |
| 62 | Sales return header: tax (replaces retired VAT-treatment item) | confirmed | 1405/10/07–09 | One header-level tax amount on the return header, on top of the sales amount after discounts, equal to the detailed tax-line total; net tax = invoice tax − return tax; with-tax total = net sales + net tax; product-filter VAT unavailable |
| 63 | Sales discount treatment | confirmed | 1405/10/07–09 | Sales total is after line and header discounts (`lineAndDocument`); a post-invoice discount lowers only debt and never reduces sales |
| 64 | Sales return month | confirmed | 1405/10/07–09 | A return counts in the month the goods come back = its own document date (equals execution date on final returns) |
| 65 | Cash-received states (for later receivables formulas) | corrected | 1405/10/07–09 | Corrected semantics for Phase 12: a cheque counts as received on the day it clears (clearance date); no receivables figure computed now |
| 66 | Due date semantics (for later receivables formulas) | corrected | 1405/10/07–09 | Corrected for Phase 12: overdue counts from the invoice due date; no receivables figure computed now |
| 67 | Sales return line (`salesReturnLine`): table, object and entity status | corrected | 1405/10/07–09 | Lives in the shared inventory-line table with `purchaseLine`, same link shape; entity `salesReturnLine` |
| 68 | Sales return line: key | confirmed | 1405/10/07–09 | Line key unique within its return document |
| 69 | Sales return line: document key (link to header) | corrected | 1405/10/07–09 | Links only to `salesReturn` composite header key and matching arity; never attaches to an invoice line's document key |
| 70 | Sales return line: product key | confirmed | 1405/10/07–09 | Shared product master; unknown-product bucket |
| 71 | Sales return line: quantity | confirmed | 1405/10/07–09 | Read with the line |
| 72 | Sales return line: gross amount | corrected | 1405/10/07–09 | `quantity × verified price` (map `grossAmount.multiply` with two columns); sign normalized non-negative; NULL factor rejects `amount-invalid`; no sales-line leniency |
| 73 | Sales return line: placeholder price-like column | confirmed | 1405/10/07–09 | Present in the shared table as a placeholder; never mapped or read; the verified price column is used |
| 74 | Sales return line: line discount | confirmed | 1405/10/07–09 | Read as line discount; basis `lineAndDocument` |
| 75 | Sales return line: change marker | confirmed | 1405/10/07–09 | Full read strategy with keyset paging; bounded pages; shared table also holds purchase lines |
| 76 | Sales return line: foreign rows in the shared table | confirmed | 1405/10/07–09 | Lines of purchases, vendor returns and other operations are expected; skipped before mapping, never a reject, Data-quality issue or rejection-limit count |
| 77 | Sales return header: finality filter | corrected | 1405/10/07–09 | Document number `Ne 0` filter excludes not-final returns (0 or empty) from the synced copy and every figure |
| 78 | Sales return header: unusual return type | confirmed | 1405/10/07–09 | Every final return counts like any other; no return-type filter |
| 79 | Sales return header: original-invoice link | corrected | 1405/10/07–09 | No link to the original invoice is required or read; returns/lines without one count in their own document month |
| 80 | Sales return header: representative | corrected | 1405/10/07–09 | None (always empty); stored NULL regardless of an old map's `representativeKey` |
| 81 | Customer type: three kinds and pharmacy value mapping | confirmed | 1405/10/07–09 | Customer master type code has three kinds (pharmacy, other, staff); map `pharmacy.type` + `customerTypes.pharmacyValues` expresses which value(s) mean pharmacy (real code values never committed); any other non-blank value is known non-pharmacy (other/staff); blank/NULL type or missing master row is unknown |
| 82 | Sales invoice line / return line key collision isolation | confirmed | 1405/10/07–09 | Invoice lines attach only to invoices and return lines only to returns; a colliding key is harmless, never an ambiguous reject |
| 83 | Sales customer-type reporting rule | confirmed | 1405/10/07–09 | Only pharmacy-kind counts in active/top pharmacies; all kinds count in company totals; staff/other enter the server-computed non-pharmacy net-sales line |

## Accounting / owner answers (2026-12-28/30 verification)

Logical names only; no real code values, customer names, rows or amounts.

- **Sales total:** stated after line and header (document) discounts (`lineAndDocument`); tax is one
  header-level amount on top of that sales amount, equal to the detailed tax-line total.
- **Tax:** net tax = invoice header tax − return header tax; with-tax total = net sales + net tax.
  The manual source verification of 2026-12-28/30 found that the source-side sales total with tax
  matches Mabna's own sales report total within 1–2 Rial rounding; that is a manual
  source-to-report check, not a comparison of Zharfa's own figures with Mabna's report. A
  real-month comparison of Zharfa's own sales figures against Mabna's report is still pending
  the owner/on-site step. A product filter cannot derive a product-level tax total, so
  product-filter VAT is unavailable.
- **Return month:** a return counts in the month the goods come back (its own document date).
- **Customer kinds:** staff and other customers count in company totals but not in pharmacy
  reports; only pharmacy-kind counts in active and top pharmacies; the Overview shows the
  server-computed non-pharmacy net-sales line.
- **Units:** everything is in Rial.
- **Product master:** purchases and sales share one product master and product codes.
- **Cancelled rule:** `none`; staff register a cancelled invoice as a return.

## On-site reconciliation (Release 2)

Pass or fail only. No amounts, no rows, no real names. **Pending** until the owner/on-site step
runs the production-mode reconcile against live Mabna with the owner-approved map.

| Month (Jalali label) | Filter | Outcome (pass / fail / unavailable) | Recorded (Jalali) | Note |
|---|---|---|---|---|
| _pending owner step_ | _pharmacy key_ | | | Production-mode install against live Mabna: `reconcile sales --month YYYY-MM --pharmacy <key>` and no filter (default basis from the map's `salesDiscountBasis`; `--show-amounts` only on the on-site screen). Compare with Mabna's own 1405/01–09 export (includes tax; 1–2 Rial rounding permitted on the with-tax figure). All five metrics `pass` required for sign-off; an unavailable metric (including product-filter VAT) blocks sign-off and the outcome stays not `pass` (exit non-zero). Only pass/fail is recorded here — never amounts, rows or real names. |

## Related on-site records

- Release 1 purchasing: `specs/003-real-purchase-data/source-verification.md`
- Vendor financials (§7.8 items and one-month vendor-balance reconcile):
  `specs/008-vendor-financials/source-verification.md`
- Checklist: `specs/002-mabna-accounting-connector/onsite-checklist.md` §7.9
- One early visit covers all of it — the gitignored runbook `scratch/onsite-2026-12/visit-runbook.md`
  walks §7.7 (Release 1 Phase 3 items), §7.8 (payables and the accounting-confirmed balance formula),
  the one-month vendor-balance reconcile (recorded in the 008 file), §7.9 (every item above and the F35
  accounting questions) and the production-mode real-month net-sales reconcile of this file, in that
  order. The on-site exit criterion stays unticked until that visit runs; afterwards only logical
  statuses and pass/fail outcomes are recorded (never amounts, rows or real names).
