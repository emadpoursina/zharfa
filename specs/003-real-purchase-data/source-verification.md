# Source verification record: purchasing (Release 1, Phase 1)

**Feature**: specs/003-real-purchase-data | **Checklist**: `specs/002-mabna-accounting-connector/onsite-checklist.md` section 7 | **FR**: FR-002, spec 002 FR-02

This is the committed, logical-name record of what each purchasing source item has been verified as. It holds **no real object, column, or code names, no rows, and no amounts**. The real names and statuses live only in the gitignored on-site source map (`MabnaSync__SourceMapFile`), which is what the code enforces.

Status vocabulary: `unknown` (not checked) | `candidate` (an off-site candidate exists; unusable in production) | `confirmed` | `corrected`. The statuses below are the on-site results; the committed example map (`deploy/mabna-sim/example/purchase-source-map.example.json`, made-up names) still shows the off-site candidate pattern.

Verified date: Jalali `yyyy/mm/dd`, filled in when the item is checked on-site.

**On-site visit 1405/09/18 (2026-12-09):** checklist sections 7.1–7.6 were run with the read-only login against live Mabna (catalog metadata and owner-approved aggregates only), followed by a full and an incremental sync of a production-mode install and the reconciliation below. Item 34 was confirmed by the owner on 1405/09/27.

## Logical items

| # | Logical item | Status | Verified (Jalali) | Note |
|---|---|---|---|---|
| 1 | Vendor master: key | confirmed | 1405/09/18 |  |
| 2 | Vendor master: name | confirmed | 1405/09/18 |  |
| 3 | Vendor master: active marker | confirmed | 1405/09/18 | An active-marker column exists and is mapped |
| 4 | Vendor master: change marker | confirmed | 1405/09/18 | Strategy `full` |
| 5 | Product master: key | confirmed | 1405/09/18 |  |
| 6 | Product master: name | confirmed | 1405/09/18 |  |
| 7 | Product master: change marker | confirmed | 1405/09/18 | Strategy `full` |
| 8 | Purchase invoice header: key | confirmed | 1405/09/18 | Composite key |
| 9 | Purchase invoice header: document number | corrected | 1405/09/18 | Corrected on-site from the off-site candidate |
| 10 | Purchase invoice header: vendor key | confirmed | 1405/09/18 |  |
| 11 | Purchase invoice header: document date and format | confirmed | 1405/09/18 | Format `jalaliInt` |
| 12 | Purchase invoice header: operation code (filter) | confirmed | 1405/09/18 | Selects purchase invoices only |
| 13 | Purchase invoice header: cancelled rule | confirmed | 1405/09/18 | Rule `none`: drafts are deleted and final receipts are corrected by a purchase return; no cancelled marker exists |
| 14 | Purchase invoice header: document discount | confirmed | 1405/09/18 | Mapped; enables basis `lineAndDocument` |
| 15 | Purchase invoice header: change marker | confirmed | 1405/09/18 | Strategy `full` (header read in full each run, key-diff deletes) |
| 16 | Purchase return header: key | confirmed | 1405/09/18 | Composite key |
| 17 | Purchase return header: document number | corrected | 1405/09/18 | Corrected on-site from the off-site candidate |
| 18 | Purchase return header: vendor key | confirmed | 1405/09/18 |  |
| 19 | Purchase return header: document date and format | confirmed | 1405/09/18 | Format `jalaliInt` |
| 20 | Purchase return header: operation code (filter) | confirmed | 1405/09/18 | Selects purchase returns only |
| 21 | Purchase return header: cancelled rule | confirmed | 1405/09/18 | Rule `none` (as item 13) |
| 22 | Purchase return header: document discount | confirmed | 1405/09/18 | Mapped |
| 23 | Purchase return header: change marker | confirmed | 1405/09/18 | Strategy `full` (header read in full each run, key-diff deletes) |
| 24 | Purchase line: key | confirmed | 1405/09/18 | Composite key |
| 25 | Purchase line: document key (link to header) | confirmed | 1405/09/18 | Composite key; lines of non-purchase documents are skipped |
| 26 | Purchase line: product key | confirmed | 1405/09/18 | Top products depend on this item (data-model.md, Metric availability) |
| 27 | Purchase line: quantity | confirmed | 1405/09/18 |  |
| 28 | Purchase line: gross amount | confirmed | 1405/09/18 |  |
| 29 | Purchase line: gross amount sign | confirmed | 1405/09/18 | Sign `abs` |
| 30 | Purchase line: line discount | confirmed | 1405/09/18 |  |
| 31 | Purchase line: VAT | confirmed | 1405/09/18 |  |
| 32 | Purchase line: change marker | confirmed | 1405/09/18 | Strategy `full` |
| 33 | Discount basis of Mabna's purchase report total | corrected | 1405/09/18 | Basis `lineAndDocument`; reproduced the reconciled month; `Purchasing__DiscountBasis=lineAndDocument` on the real install |
| 34 | Amount unit | confirmed | 1405/09/27 | Rial, confirmed by the owner |
| 35 | Vendor master: table (object and entity status) | confirmed | 1405/09/18 | Entity `vendor`; the on-site object name stays in the gitignored source map |
| 36 | Product master: table (object and entity status) | confirmed | 1405/09/18 | Entity `product`; the on-site object name stays in the gitignored source map |
| 37 | Purchase invoice header: table (object, operation filter and entity status) | confirmed | 1405/09/18 | Entity `purchaseInvoice`; filter and object verified together |
| 38 | Purchase return header: table (object, operation filter and entity status) | confirmed | 1405/09/18 | Entity `purchaseReturn`; distinct filter from the invoice header (map rule 6) |
| 39 | Purchase line: table (object and entity status) | confirmed | 1405/09/18 | Entity `purchaseLine`; read in full on every run |
| 40 | Vendor code shown to users (column) | confirmed | 1405/09/18 | Phase 2 (spec 004). Optional: without it the vendor code and code search are unavailable; map field `vendor.code` |
| 41 | Product drug group key (column) | confirmed | 1405/09/18 | Phase 2 (spec 004). Optional: without it the by-category report is unavailable; map field `product.categoryKey` |
| 42 | Drug group master: table (object and entity status) | confirmed | 1405/09/18 | Phase 2 (spec 004). Entity `productCategory`; joins the live allowlist only once confirmed or corrected |
| 43 | Drug group master: key (column) | confirmed | 1405/09/18 | Phase 2 (spec 004). Must match the product's drug group key exactly after normalization |
| 44 | Drug group master: name (column) | confirmed | 1405/09/18 | Phase 2 (spec 004). Shown in reports and filters |
| 45 | Drug group master: change marker | confirmed | 1405/09/18 | Phase 2 (spec 004). Strategy `full`, key diff on every run |
| 46 | Drug class second level | unknown |  | Phase 2 (spec 004). Not built in Phase 2; recorded only so that a later release can verify it |

## On-site reconciliation

Pass or fail only. No amounts, no rows, no real names.

| Month (Jalali label) | Outcome (pass / fail) | Recorded (Jalali) | Note |
|---|---|---|---|
| 1405-08 | pass | 1405/09/18 | Production install against live Mabna, basis `lineAndDocument`: net, gross, returns and VAT all pass (stored in that install's `reconciliation_run`) |
