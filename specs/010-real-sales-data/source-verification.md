# Source verification record: sales (Release 2, Phase 8)

**Feature**: specs/010-real-sales-data | **Checklist**:
`specs/002-mabna-accounting-connector/onsite-checklist.md` §7.9 | **FR**: FR-001–FR-006

This is the committed, logical-name record of the Release 2 sales source items. It holds **no real
Mabna object, column or code names, no rows and no amounts**. The real names and statuses live
only in the gitignored on-site source map (`MabnaSync__SourceMapFile`), which is what the code
enforces. The committed example map (`deploy/mabna-sim/example/`, made-up `Sim*` names) shows the
off-site candidate pattern.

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

None of these is copied into any Phase 8 file, map, example or document, and this record
deliberately does not repeat the names. The quickstart Flow 11 leak-check step points here.

Status vocabulary: `unknown` (not checked) | `candidate` (off-site candidate exists; unusable in
production) | `confirmed` (verified on-site) | `corrected` (verified and corrected on-site).
Production figures use only `confirmed`/`corrected` items; an unverified item makes only the
figures that depend on it read «داده در دسترس نیست» ("data unavailable"). The `Status` column of
the logical-items table below is the machine-checked status field; the legend and notes use the
status words for explanation only.

Verified date: Jalali `yyyy/mm/dd`, filled in when the item is checked on-site.

**Status 2026-12-19:** off-site candidate mapping prepared from the 2026-11 schema capture. **Not
verified on-site yet**; the on-site exit criterion stays unticked/pending until the visit. Real
Mabna names and the verification results are never committed.

## Logical items

| # | Logical item | Status | Verified (Jalali) | Note |
|---|---|---|---|---|
| 1 | Pharmacy master: table (object and entity status) | candidate | | Entity `pharmacy` |
| 2 | Pharmacy master: key | candidate | | |
| 3 | Pharmacy master: name | candidate | | Normalized at ingestion |
| 4 | Pharmacy master: optional code | unknown | | Not needed by Phase 8 figures |
| 5 | Pharmacy master: active marker | unknown | | Optional |
| 6 | Pharmacy master: change marker | candidate | | Strategy `full` |
| 7 | Sales representative master: table (object and entity status) | candidate | | Entity `salesRepresentative`; stored, no Phase 8 figure depends on it |
| 8 | Sales representative master: key | candidate | | |
| 9 | Sales representative master: name | candidate | | |
| 10 | Sales representative master: change marker | candidate | | Strategy `full` |
| 11 | Sales invoice header: table, operation filter and entity status | candidate | | Entity `salesInvoice` |
| 12 | Sales invoice header: key | candidate | | |
| 13 | Sales invoice header: document number | candidate | | |
| 14 | Sales invoice header: pharmacy key | candidate | | |
| 15 | Sales invoice header: sales representative key | candidate | | Optional for Phase 8 figures |
| 16 | Sales invoice header: document date and format | candidate | | Candidate `jalaliInt`; format to confirm |
| 17 | Sales invoice header: operation code(s) selecting invoices | candidate | | Confirm no other code included |
| 18 | Sales invoice header: cancelled rule | candidate | | Candidate `none`; confirm on-site |
| 19 | Sales invoice header: document discount | candidate | | Enables basis `lineAndDocument` if mapped |
| 20 | Sales invoice header: change marker | candidate | | Strategy `full` |
| 21 | Sales return header: table, operation filter and entity status | candidate | | Entity `salesReturn`; distinct filter from invoice header |
| 22 | Sales return header: key | candidate | | |
| 23 | Sales return header: document number | candidate | | |
| 24 | Sales return header: pharmacy key | candidate | | |
| 25 | Sales return header: sales representative key | candidate | | Optional for Phase 8 figures |
| 26 | Sales return header: document date and format | candidate | | Candidate `jalaliInt`; format to confirm |
| 27 | Sales return header: operation code(s) selecting returns | candidate | | |
| 28 | Sales return header: cancelled rule | candidate | | Candidate `none`; confirm on-site |
| 29 | Sales return header: document discount | candidate | | |
| 30 | Sales return header: change marker | candidate | | Strategy `full` |
| 31 | Sales line: table (object and entity status) | candidate | | Entity `salesLine` |
| 32 | Sales line: key | candidate | | |
| 33 | Sales line: document key (link to header) | candidate | | Matches header key arity |
| 34 | Sales line: product key | candidate | | Shared product master question (item 61); top products depends on it |
| 35 | Sales line: quantity | candidate | | |
| 36 | Sales line: gross amount | candidate | | |
| 37 | Sales line: gross amount sign | candidate | | Candidate `abs`; confirm on-site |
| 38 | Sales line: line discount | candidate | | |
| 39 | Sales line: VAT | candidate | | Needed for VAT figure |
| 40 | Sales line: change marker | candidate | | Strategy `full` |
| 41 | Receivable document: table (object and entity status) | candidate | | Entity `receivableDocument`; synced and validated only, no Phase 8 figure |
| 42 | Receivable document: key | candidate | | |
| 43 | Receivable document: document number | candidate | | |
| 44 | Receivable document: pharmacy key | candidate | | Data quality dependency |
| 45 | Receivable document: document date and format | candidate | | |
| 46 | Receivable document: amount | candidate | | Stored only |
| 47 | Receivable document: cancelled rule | candidate | | |
| 48 | Receivable document: change marker | candidate | | Candidate `full` |
| 49 | Receivable cheque: table (object and entity status) | candidate | | Entity `receivableCheque`; synced and validated only, no Phase 8 figure |
| 50 | Receivable cheque: key | candidate | | |
| 51 | Receivable cheque: pharmacy key | candidate | | Data quality dependency |
| 52 | Receivable cheque: issue date and format | candidate | | |
| 53 | Receivable cheque: due date | unknown | | Not used in Phase 8 |
| 54 | Receivable cheque: amount | candidate | | Stored only |
| 55 | Receivable cheque: instrument type | candidate | | Stored for later phases |
| 56 | Receivable cheque: state | candidate | | Stored for later phases |
| 57 | Receivable cheque: cancelled rule | candidate | | |
| 58 | Receivable cheque: change marker | candidate | | Candidate `full` |
| 59 | Amount unit | unknown | | Confirm Rial with owner on-site |
| 60 | Discount basis of Mabna's own sales report total (map item `salesDiscountBasis`, own status, independent of purchasing) | candidate | | Candidate `lineAndDocument`; confirm/correct on-site, record in `docs/metrics/sales.md` and the map |
| 61 | Shared product master (purchases and sales) | candidate | | Candidate `shared: true`; confirm or map a separate sales product entity |
| 62 | Sales VAT treatment | unknown | | Confirm whether line VAT is exclusive/inclusive and how returns' VAT is treated |
| 63 | Sales discount treatment | unknown | | Confirm line and document discount handling with accounting |
| 64 | Sales return month | unknown | | Candidate default: return counts in its own document month |
| 65 | Cash-received states (for later receivables formulas) | unknown | | Confirm states on-site; not used in Phase 8 |
| 66 | Due date semantics (for later receivables formulas) | unknown | | Not used in Phase 8 |

## On-site reconciliation (Release 2)

Pass or fail only. No amounts, no rows, no real names. Pending until the visit.

| Month (Jalali label) | Filter | Outcome (pass / fail / unavailable) | Recorded (Jalali) | Note |
|---|---|---|---|---|
| _pending on-site visit_ | _pharmacy key_ | | | Production-mode install against live Mabna: `reconcile sales --month YYYY-MM --pharmacy <key>` (default basis from the map's `salesDiscountBasis`; `--show-amounts` only on the on-site screen). All metrics `pass` required for sign-off; an unavailable metric blocks sign-off and the outcome stays not `pass` (exit non-zero). Only pass/fail is recorded here — never amounts, rows or real names. |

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
