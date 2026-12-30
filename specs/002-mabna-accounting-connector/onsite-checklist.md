# On-site Verification Checklist: Mabna Read-Only Connector

**Feature**: specs/002-mabna-accounting-connector | **Date**: 2026-11-14

Short verification sessions against the live Mabna server (`TotalSystem`, read-only login `userds` until `zharfa_ro` exists). Development happens offline against the local SQL Server simulator (schema-only copy of `TotalSystem`, synthetic data); the live server is reachable on-site, or from the development Mac as described in `AGENTS.md` (since 2026-12-30). Rules: `AGENTS.md`, FR-01..FR-08 and SC-01..SC-03 in [spec.md](spec.md). Nothing from Mabna is committed; no write is ever attempted.

Scripts (maintained separately, gitignored, not part of this doc): `scratch/mabna-schema-capture.sql`, `scratch/mabna-value-probes.sql`, `scratch/mabna-onsite-run.md`.

Legend: **Who** = Dev (runs it), Owner (decides or watches). **OPEN** = depends on an open question in the spec; do not run the step until the owner answers.

## 1. Before going

- [ ] **Dev** Laptop has the latest build (backend, frontend, desktop shell) and the simulator still starts. Pass: the app runs offline against the simulator.
- [ ] **Dev** The three scripts exist in `scratch/` and have been dry-run against the simulator. Pass: no errors, output folder produced.
- [ ] **Dev** `deploy/.env` holds the live connection string (`ConnectionStrings__...`), is gitignored, and was never committed. Pass: `git check-ignore deploy/.env` prints the path.
- [ ] **Dev** An empty, dated output folder is prepared under `scratch/` (for example `scratch/onsite-YYYY-MM-DD/`).
- [x] **Owner** The company allows schema metadata (catalog, columns, partition row counts) to leave the site. Approved 2026-11-15.
- [x] **Owner** Value probes (`scratch/mabna-value-probes.sql`) approved by the owner on 2026-11-14. P1–P10 were run on-site; they returned aggregates only. Results stay gitignored and are never committed.
- [ ] **Dev** Remember: no write attempts against Mabna, ever. Write-denial is proven by permission metadata and the connector guard (section 3), not by trying.

## 2. Schema drift check

- [ ] **Dev** Rerun `scratch/mabna-schema-capture.sql` against live; save output to `scratch/onsite-YYYY-MM-DD/schema/`.
- [ ] **Dev** Diff against the previous capture folder:
  `git diff --no-index --stat scratch/<previous>/schema scratch/onsite-YYYY-MM-DD/schema` (then without `--stat` for detail).
  Pass: no differences in tables, columns, types, keys, or indexes of the accounting slice (see Key Entities in the spec).
- [ ] **Dev** On drift: update the simulator create script, rerun the connector tests against the updated simulator, and add a dated note to the spec (Clarifications). Pass: simulator matches live again; drift recorded.
- [ ] **Dev** Row counts that differ are expected (live data moves); only schema differences count as drift.

## 3. Connector smoke test against live

- [ ] **Dev** Switch the connection by env only (`deploy/.env`); no code or config change. Pass: `git status` shows no tracked file changed.
- [ ] **Dev** Connector connects and runs one allowlisted metadata-only read. Pass: succeeds, no business rows displayed or stored.
- [ ] **Dev** Write guard: submit an INSERT/UPDATE/DELETE/DDL statement to the connector's guard (unit/guard level, not the live server). Pass: refused before reaching the server.
- [ ] **Dev** Permission metadata for the login (`fn_my_permissions`): SELECT only, no write or DDL. Pass: matches the 2026-11-14 clarification.
- [ ] **Dev** Allowlist: request `scuUser`, `UserRights`, `users`, one `scu*` table and one `msg*` table through the connector. Pass: every one refused by the connector (the DB itself may still allow `scuUser`; see Clarifications 2026-11-14).
- [ ] **Dev** Confirm secrets are absent from logs and from the frontend bundle. Pass: grep finds none.

## 4. API-vs-DB reconciliation (sign-off gate)

Demo 1 has `GET /api/admin/reconciliation` (admin only; query params `from`, `to`; returns `match`, `apiTotals`, `viewTotals`, `signOffBlocked`; mismatch writes an audit entry), implemented in `backend/Zharfa.Api/Analytics/Reconciliation.cs`. It covers synthetic Postgres views only. For Mabna, use the same contract once a Mabna reconciliation exists.

- [ ] **Owner** OPEN — owner decision: first report (spec Open Question 1). Choose one period (one Jalali month) and one filter. Record both before running.
- [ ] **Dev** Run the API figure for that period and filter (admin session, Mabna reconciliation endpoint or the nearest equivalent).
- [ ] **Dev** Run the same query directly against live (read-only, aggregates only). Pass: totals equal for each formula separately.
- [ ] Keep the three formulas separate and compare each on its own:
  - [ ] Sales revenue total.
  - [ ] Cash received total (never treated as, or compared with, sales revenue). Uncleared cheques are excluded and shown separately.
  - [ ] Receivables balance.
- [ ] **Dev** OPEN — owner decision: which `ChqStateValue` values count as cash received (Open Question 4) and how cancelled/returned invoices are treated (Open Question 5). Pass: the rule used is the one the owner stated; record it in the log.
- [ ] **Dev** Any mismatch blocks sign-off. Pass: `signOffBlocked: false`; on mismatch, log it (section 6), do not adjust the formula on-site.
- [ ] **Dev** Check that Arabic/Persian character normalization (ي/ك to ی/ک) and Jalali-to-Gregorian conversion do not shift period edges (first and last day of the month).

## 5. Comparison with Mabna's own reports

- [ ] **Owner** Open the matching Mabna report (for example the receivables report `darusaleprj.txt` for receivables) for the same period and filter.
- [ ] **Dev** Compare Zharfa's total with the report total. Record only: report name, period, filter, pass/fail, and the totals difference.
- [ ] **Owner** OPEN — owner decision: whether aggregate totals (and the totals difference) may leave the site. If not allowed, record pass/fail only, and keep totals on-site on paper or on the owner's screen.
- [ ] **Dev** Do not copy, photograph, export, or paste business rows (customers, invoices, cheque rows) off-site. Pass: nothing but pass/fail and allowed totals in the log.
- [ ] **Dev** Explain any difference with a documented rule (cancelled invoices, uncleared cheques, date edges). An unexplained difference counts as a mismatch.

## 6. Before leaving

- [ ] **Dev** `git status` shows no Mabna output, no `deploy/.env`, no tracked changes beyond intended docs. Pass: clean.
- [ ] **Dev** `git check-ignore scratch/` prints `scratch/` (it is gitignored); `deploy/.env` is ignored too.
- [ ] **Dev** Output folders under `scratch/` hold metadata only (schema capture; value-probe aggregates, approved 2026-11-14). No row extracts anywhere on the laptop. Pass: owner agrees on a quick listing.
- [ ] **Dev** Close the live connection and remove the live string from the shell history/environment; keep `deploy/.env` only if the owner allows it on the laptop.
- [ ] **Dev** Session log written to `scratch/onsite-YYYY-MM-DD/log.md` (gitignored; also see `scratch/mabna-onsite-run.md`): date, who attended, checks run, pass/fail per check, drift found, reconciliation period and filter, totals difference (only if allowed), owner decisions made, follow-ups.
- [ ] **Owner** What may leave the site: schema metadata (approved), the log with pass/fail, and aggregates only if the owner allowed them. Nothing else.
- [ ] **Dev** After the visit: update the spec Clarifications with decisions and results, and the simulator script if drift was found.

## 7. Purchasing slice

Release 1 Phase 1 (spec 003, `specs/003-real-purchase-data/`). Run after sections 1–3 pass on the same visit. Only catalog metadata (names, types, keys, nullability) and owner-approved aggregate probes are used; no business rows. **Who** = Dev for every step; the Owner approves any aggregate probe before it runs. Record each item's status in the on-site source map (gitignored, `MabnaSync__SourceMapFile`) and the logical status only in `specs/003-real-purchase-data/source-verification.md`.

Status vocabulary: `unknown` (not checked) | `candidate` (off-site candidate, unusable in production) | `confirmed` | `corrected`. Only `confirmed`/`corrected` count in production and only those objects join the live allowlist.

### 7.1 Master data

- [x] **Dev** Vendor master: key column, name column, and whether an active marker exists (or none). Pass: each identified by catalog metadata; the key is unique (a duplicate-count aggregate, owner-approved).
- [x] **Dev** Product master: key column and name column. Pass: identified by catalog metadata; the key is unique (same rule as the vendor key).

### 7.2 Invoice and return headers

- [x] **Dev** Header key, document number, vendor key and document date. Pass: each identified by catalog metadata. Confirm the date format (Jalali text, Jalali integer, or Gregorian) with one owner-approved aggregate (min and max per format, not rows).
- [x] **Dev** Operation code that selects purchase invoices, and the one that selects purchase returns. Pass: each code confirmed with an owner-approved count per code for one period; no other code is used.
- [x] **Dev** Cancelled rule: a flag column with its cancelled value, or a zero-header rule. Pass: rule identified; the owner-approved count of cancelled documents per rule matches the owner's expectation.
- [x] **Dev** Document-level discount column on invoice and return headers. Pass: mapped, or recorded as absent (`unknown`). This decides whether the `lineAndDocument` basis below is possible.

### 7.3 Lines

- [x] **Dev** Line key, document key (link to the header), product key and quantity. Pass: identified by catalog metadata; the document key joins each line to exactly one header type (owner-approved aggregate: count of unlinked lines is zero).
- [x] **Dev** Gross line amount column and its sign convention (as stored, negated, or absolute). Pass: the sign is confirmed against the owner's report total for one period (aggregate only).
- [x] **Dev** Line discount column and VAT column. Pass: each mapped, or recorded as absent (`unknown`).

### 7.4 Change markers, units and discount basis

- [x] **Dev** Change marker per table (row version, modified time, increasing key, or `full`). Header tables with an increasing key are read in full on every run; row-version and modified-time header tables also need a key-only read to find deletions (spec 003 Phase 13). Pass: each table has a recorded strategy; no table is left without one.
- [x] **Owner** Amount unit: confirm the stored amounts are Rial. Pass: the owner confirms against a report figure (aggregate only).
- [x] **Dev** Discount basis of Mabna's own purchase report total: `line` only, or `line` plus document discount. Pass: the basis that reproduces the owner's report total for one period. Set the map's `discountBasis` and `Purchasing__DiscountBasis` to the same value.

### 7.5 Allowlist and recording rules

- [x] **Dev** Every purchasing item in the on-site source map is `confirmed` or `corrected` before any sync is run against live. Pass: no item left as `candidate` or `unknown` on the items a figure needs.
- [x] **Dev** The live allowlist holds only the objects whose items are `confirmed` or `corrected`. Pass: no `candidate` or `unknown` object on the live allowlist.
- [x] **Dev** Mabna's report views that filter on `HOST_ID()` are never read: every entity in the map sets `hostFiltered: false` and none of those views is on the allowlist. Pass: grep of the map and allowlist finds none.
- [x] **Dev** Copy the logical statuses and the verification date into `specs/003-real-purchase-data/source-verification.md`, and the on-site reconciliation pass or fail (no amounts). Pass: the file holds logical item names only; no real names and no rows.
- [x] **Dev** Nothing from this section is committed. Pass: `git status` clean (section 6).

### 7.6 Phase 2 items

Release 1 Phase 2 (spec 004, `specs/004-vendor-purchasing-reports/`). Run with 7.1–7.5 on the same visit. Same rules: catalog metadata only, owner-approved aggregates only, statuses recorded in the gitignored map and, as logical names only, in `specs/003-real-purchase-data/source-verification.md` (items 40–46).

- [x] **Dev** Item 40, vendor code shown to users: identify the column by catalog metadata and confirm with the owner which code users see. Pass: the column is mapped as `vendor.code` (`candidate` until confirmed); no code value is copied into the repository.
- [x] **Dev** Item 41, product drug group key: identify the product column that holds the group key. Pass: identified by catalog metadata; nullability recorded (NULL means uncategorized).
- [x] **Dev** Items 42–45, drug group master: object, key column, name column and change marker. Pass: each identified by catalog metadata; the key is unique (owner-approved duplicate-count aggregate). The object joins the live allowlist only once its items are `confirmed` or `corrected`; until then the category figures stay unavailable.
- [x] **Dev** Item 46, drug class second level: recorded as `unknown`. Not built in Phase 2; no check is run.
- [x] **Dev** The views that filter on `HOST_ID()` are never read for these items either, and none of them is added to the allowlist. Pass: grep of the map and allowlist finds none.

### 7.7 Phase 3 items (Permissions, Audit, Data Quality)

Release 1 Phase 3 (spec 005, `specs/005-permissions-audit-quality/`). Run with 7.1–7.6 on the same visit. Same rules: catalog metadata only, owner-approved aggregates only.

- [ ] **Dev** First fiscal year start date: verify the start date of Mabna's first fiscal year and set `DataQuality__EarliestJalaliDate` (e.g. `1390-01-01`). Purchase documents dated earlier are flagged as invalid dates (rule DT2).
- [ ] **Dev** Line net-amount and document-total columns: verify whether a line net-amount column and a document-total column exist in Mabna's purchase tables. Confirming and mapping these columns will enable the deferred `line-net-mismatch` and `document-total-mismatch` sub-checks in data quality (currently listed under «بررسی نشده»).
- [ ] **Dev** Product code column(s): verify the product code column(s) in the product master and whether one code can map to several products. This will enable replacing the Release 1 name-based heuristic for `inconsistent-product-ids` (rule PI1) with a code-level verification rule.
- [ ] **Dev** Purchase document number uniqueness: confirm whether purchase document numbers in Mabna are unique per document type alone or per vendor and document type. Release 1 duplicate rule DU1 partitions by `(doc_type, vendor_source_key, doc_number)`. Pass: confirmed with the owner / verified by catalog metadata and aggregates.

### 7.8 Phase 6 items (Vendor financials payables)

**Not run yet (2026-12-19):** the 2026-12-09 visit covered 7.1–7.6 only. Run 7.7 and 7.8 on the Release 2 Phase 8 visit, with the Release 2 items.

Release 1 Phase 6 (spec 008, `specs/008-vendor-financials/`). Run with 7.1–7.7 on the same visit. Same rules:
catalog metadata only, owner-approved aggregates only (counts and totals the owner signs off — never a row, a
cheque number or a document line in the repository); logical names only in
`specs/008-vendor-financials/source-verification.md`. Mabna stays read-only; no `HOST_ID()`-filtered view is
read or allowlisted for these items either.

- [ ] **Dev** Vendor balance source tables: identify the accounting object(s) that hold open vendor payables and
  credit notes. Verify object, key, vendor link, document date and the **signed** remaining-amount column
  (negative = credit in the vendor's favour). Pass: each item recorded as `candidate` in the gitignored map,
  confirmed with the owner by catalog metadata plus an owner-approved open-items count.
- [ ] **Dev** Payable cheque source table: object, key, vendor link, issue date, face amount, unpaid
  **remaining** amount, cheque number reference, clear/settlement date. Pass: recorded as `candidate`; an
  owner-approved count of open vs cleared cheques matches the source.
- [ ] **Dev** Cheque instrument type and state: the columns the balance/outstanding formulas use (type, and
  open/paid/cancelled state) and the distinct values each holds. Pass: values listed for the owner to confirm;
  `payableCheque.instrumentType` and `payableCheque.state` carry a column or an explicit `unknown` in the map.
- [ ] **Dev** Payment source table: object, key, vendor link, payment/clear date, amount (**paid portion**
  only — never the unpaid remainder), instrument type and the optional instrument link. Pass: recorded as
  `candidate`; owner-approved monthly payment-count aggregate matches.
- [ ] **Dev** Accounting-confirmed balance formula: walk the owner's own "what we owe a vendor" calculation and
  record it as `balanceFormula` in the map (`confirmed` or `corrected`). Pass: one formula documented; until
  then production reporting keeps the candidate mix unusable («داده در دسترس نیست»).
- [ ] **Dev** Allocations: whether one instrument can settle several vendors and which object records the
  split. Pass: recorded; while unverified, `paymentAllocation` stays unmapped and allocation-dependent figures
  stay unavailable.
- [ ] **Dev** Partial-payment rule: confirm how a partially paid instrument stores its paid portion and its
  remainder (payment row vs instrument remainder), so the two never double-count. Pass: rule confirmed with the
  owner; if it needs a split the map's `partialPayment.status` is set accordingly, otherwise split-dependent
  figures stay unavailable.
- [ ] **Dev** Copy the logical statuses and the verification date into
  `specs/008-vendor-financials/source-verification.md`, and the on-site `reconcile vendor-balance` pass or fail
  (no amounts). Pass: the file holds logical item names only.

### 7.9 Release 2 items (sales and receivables)

**Status (2026-12-30):** the 2026-12-28/30 verification recorded every sales logical item as
`confirmed`/`corrected`/`unknown` and accounting's answers in
`specs/010-real-sales-data/source-verification.md` (logical names only). The live map stays
`candidate` until the owner approves it, and the production-mode real-month reconcile remains
**pending**. Run the checklist items below on the Release 2 Phase 8 visit with 7.7, 7.8 and the
one-month vendor-balance reconcile. Same rules as 7.1–7.8: **catalog metadata and
owner-approved aggregate probes only**; the repository records logical item names, statuses and
pass/fail only — never amounts, rows, customer names or real object/code names (the real names
live only in the gitignored map `deploy/mabna-config/sales-source-map.candidate.json` and its
corrected successor). Mabna stays read-only: `HOST_ID()`-filtered report views are never read or
allowlisted for these items either, the live allowlist gains a Release 2 object only after its
items are marked `confirmed`/`corrected`, and the committed `Sim*` example map/allowlist stays
simulator/demo-only. The candidate map is a worksheet, not the live map: an unconfirmed table
stays out of the live map, because one table that is not on the allowlist stops the whole sync,
purchasing included, and blanks the purchasing and vendor-financial figures until it is fixed.
For a confirmed table: allowlist first, restart the api, then the live map
(`specs/010-real-sales-data/contracts/source-map.md`, "Unconfirmed entities in production").

**Keys and page columns:** the customer and representative masters use a single-column key (the
customer/representative code), not centre + code. A separate unique `pageColumn` may be recorded
in the map and stays optional for these single-column keys: with no `pageColumn` mapped the sync
pages by the key itself and does not skip the entity; a mapped but unusable `pageColumn` with a
single usable key also falls back to key paging (no whole-map rejection for a single-column key
without `pageColumn`). A `pageColumn` is required only for a composite key (the shared
purchase/sales-return headers and line document keys); a composite key with a missing or unusable
`pageColumn` skips the entity with a Data sync warning and makes dependent figures unavailable
(never silently paged by a guessed key). **The on-site exit criterion stays unticked until this
section runs.**

- [ ] **Dev** Pharmacy (customer) master: object, single-column key (customer code), separate unique
  page column (`pageColumn` optional), name column and collation (Arabic ي vs Persian ی), optional
  display code, active marker (a lookup code, not boolean — decide how or whether it maps), and the
  customer-type column (`pharmacy.type`): confirm the three kinds (pharmacy, other, staff), which
  code value(s) mean pharmacy for `customerTypes.pharmacyValues` (real code values never committed),
  and that any other non-blank value is known non-pharmacy (other/staff) while blank/NULL or a
  missing master row is unknown. Pass: recorded `confirmed`/`corrected` per item in the gitignored
  map; an owner-approved customer count matches the catalog row count; the classification boundary
  is recorded.
- [ ] **Dev** Sales representative master: object, single-column key (code), separate unique page
  column (`pageColumn` optional), name column; the representative link on the sales invoice header.
  Returns have no representative of their own (always empty; never mapped/read, stored NULL). Pass:
  recorded; stored but no Phase 8 figure depends on it.
- [ ] **Dev** Sales invoice header: object, key (composite business key; separate unique page
  column), document number column, pharmacy key, representative key, document date column and its
  stored format, the operation code or filter that selects invoices, the cancelled rule (`none`
  confirmed: staff register a cancelled invoice as a return), the document-discount column, and one
  header-level tax amount (`salesInvoice.tax`: tax on top of the sales amount after discounts,
  equal to the detailed tax-line total; no usable line-level tax; mapped NULL = 0, non-numeric or
  negative rejects the row; unmapped/unverified makes only VAT and the with-tax total unavailable).
  Pass: recorded per item.
- [ ] **Dev** Sales return header: object (shared physical header table with purchase headers),
  operation filter selecting customer returns apart from purchase headers, composite key, and the
  finality filter `Ne 0` on the document number excluding 0 or empty; pharmacy key, document date
  (equals execution date on every final return; a return counts in its own document month),
  cancelled rule `none`, document discount, and header tax (`salesReturn.tax`); no representative
  (stored NULL; not mapped/read), no return-type filter (every final return counts, including
  unusual types), and no link to the original invoice required. Pass: recorded.
- [ ] **Dev** Sales line (invoice lines only): object, key, the document-key link matching the
  `salesInvoice` key arity only (never return headers), product key (shared product master),
  quantity, gross amount (one column or quantity × price), amount sign, line discount — and note
  that the old line-level VAT item is retired and never read. Pass: recorded; a NULL-price
  sales-invoice line is imported with its quantity and a zero amount and flagged by the
  `sales-line-null-price` Data-quality issue; NULL quantity/product keep existing behavior;
  negatives reject.
- [ ] **Dev** Sales return line (`salesReturnLine`): object is the shared inventory-line table also
  read by `purchaseLine` (same link shape; no line-level filter required); key, document-key link
  matching the `salesReturn` key arity only (never sales invoices; a colliding key is harmless),
  product key, quantity, gross amount = quantity × the verified price (`grossAmount.multiply` with
  exactly two valid columns; the placeholder price-like column is never used), line discount, and
  full read strategy with bounded keyset paging. Lines of purchases, vendor returns or other
  operations whose header is not a synced sales return are expected and skipped before mapping —
  never rejects, Data-quality issues or rejection-limit counts. Return lines keep strict NULL
  amount/price rejection (`amount-invalid`). Pass: recorded; the return-line source is answered and
  `salesReturnLine` is mapped.
- [ ] **Dev** Receivable document: object, key, document number, pharmacy link, date format, amount,
  cancelled rule — and the higher question of **which object the Phase 12 receivables formula
  should read**. Corrected role: the source is opening balances only and remains unusable as the
  receivables source; no receivables figure is computed now. Pass: recorded
  corrected/unusable; Phase 12 decides the formula.
- [ ] **Dev** Receivable cheque: object, key, customer link, issue-date column and format, due date,
  amount and sign, instrument type, state source, cancelled treatment, and **which filter keeps
  customer (incoming) cheques apart from outgoing payments on the same object**. The customer link
  and last state are not in the cheque table itself and cannot be expressed by the map yet: they
  stay unknown/candidate for Phase 12. Corrected semantics recorded for Phase 12: a cheque counts
  as received on the day it clears (clearance date), and overdue counts from the invoice due date.
  Pass: recorded unknown/candidate; no receivables figure computed now.
- [ ] **Dev** Amount unit: confirm Rial with the owner for every sales/receivables amount column.
  Pass: recorded confirmed Rial.
- [ ] **Dev** Change markers and reads: the capture shows no rowversion/modified columns on any
  sales object — confirm with the owner/operator which change marker (if any) each table has, or
  that the full-read strategy with bounded keyset paging stays (return-line reads stay bounded even
  though the shared inventory-line table also holds purchase lines). Pass: strategy recorded per
  table; the full-volume benchmark stays binding either way.
- [ ] **Dev** `salesDiscountBasis` (the sales-specific basis, its own status, independent of
  purchasing): confirmed `lineAndDocument` — line discount + header (document) discount both
  subtracted; no purchasing fallback. Pass: value + status recorded in the map and in
  `docs/metrics/sales.md`.
- [ ] **Dev** `productMaster.shared`: confirmed true — purchases and sales share one product master
  and product codes. Pass: recorded confirmed.
- [ ] **Dev** F35 accounting questions, answered by the owner/accounting:
  - [ ] Sales VAT treatment: tax is one header-level amount on the invoice header and the return
    header, on top of the sales amount after discounts and equal to the detailed tax-line total;
    net tax = invoice header tax − return header tax; with-tax total = net sales + net tax; Mabna's
    own sales report total includes tax and matches within 1–2 Rial rounding. There is no usable
    line-level tax; product-filter VAT is unavailable because header tax cannot be split by product.
    Pass: recorded in `docs/metrics/sales.md` and the map.
  - [ ] Sales discount treatment: line and header (document) discounts (`lineAndDocument`) are both
    subtracted from the sales total; a post-invoice discount lowers only the pharmacy's debt and
    never reduces sales. Pass: recorded.
  - [ ] Return month: a return counts in the month the goods come back = its own document date
    (confirmed; document date equals execution date on final returns). Pass: recorded.
  - [ ] Cash-received states (for Phase 12): corrected semantics — a cheque counts as received on
    the day it clears (clearance date); no receivables figure is computed now. Pass: recorded for
    Phase 12.
  - [ ] Due date semantics (for Phase 12): corrected — overdue counts from the invoice due date; no
    receivables figure is computed now. Pass: recorded for Phase 12.
- [ ] **Dev** Production-mode real-month net-sales reconcile (pending owner step): run
  `reconcile sales --month YYYY-MM --pharmacy <key>` and no filter on a production-mode install
  against live Mabna with the owner-approved map (`--show-amounts` only on the on-site screen; the
  command exits non-zero when any metric is unavailable and unavailable blocks sign-off). Compare
  with Mabna's own 1405/01–09 export (includes tax; 1–2 Rial rounding permitted on the with-tax
  figure). Pass: every metric `pass`; record ONLY pass/fail in
  `specs/010-real-sales-data/source-verification.md` (no amounts, rows or real names). A mismatch
  blocks sign-off.
- [ ] **Dev** Copy the logical statuses, accounting's answers and the verification date into
  `specs/010-real-sales-data/source-verification.md`. Pass: the file holds logical names only,
  every item is `confirmed`/`corrected`/`unknown`, and the on-site exit criterion is ticked only
  after this visit; the live real-month reconciliation row stays pending until the owner step.
