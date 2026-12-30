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

**Not run yet (2026-12-19):** the off-site Phase 8 work (spec 010, `specs/010-real-sales-data/`) prepared a
candidate mapping for all seven Release 2 logical source items from the 2026-11 capture; every item is
`candidate`/`unknown` and production treats both as unusable. Run this section on the Release 2 Phase 8 visit,
with 7.7, 7.8 and the one-month vendor-balance reconcile. Same rules as 7.1–7.8: **catalog metadata and
owner-approved aggregate probes only**; the repository records logical item names, statuses and pass/fail only —
never amounts, rows or real object names (the real names live only in the gitignored map
`deploy/mabna-config/sales-source-map.candidate.json` and its corrected successor). Mabna stays read-only:
`HOST_ID()`-filtered report views are never read or allowlisted for these items either, the live allowlist gains
a Release 2 object only after its items are marked `confirmed`/`corrected`, and the committed `Sim*` example
map/allowlist stays simulator/demo-only. The candidate map is a worksheet, not the live map: an unconfirmed table
stays out of the live map, because one table that is not on the allowlist stops the whole sync, purchasing included,
and blanks the purchasing and vendor-financial figures until it is fixed. For a confirmed table: allowlist first,
restart the api, then the live map (`specs/010-real-sales-data/contracts/source-map.md`, "Unconfirmed entities in
production"). For every table with a composite key, also confirm its **page column** (`pageColumn`: one unique,
non-null column). While it is unconfirmed the app skips the whole table: the figures that read it show «داده در دسترس
نیست» and, in production, the Data sync page shows a warning. With no page column mapped at all, the whole map is
rejected. **The on-site exit criterion stays unticked until this section runs.**

- [ ] **Dev** Pharmacy (customer) master: object, key (captured PK is composite — center + code), name column and
  collation (Arabic ي vs Persian ی), optional display code, active marker (a lookup code, not boolean — decide
  how or whether it maps). Pass: recorded `confirmed`/`corrected` per item in the gitignored map; an
  owner-approved customer count matches the catalog row count.
- [ ] **Dev** Sales representative master: object, key, name column; the representative link on the sales
  headers. Pass: recorded; stored but no Phase 8 figure depends on it.
- [ ] **Dev** Sales invoice header: object, key (composite), document number column, pharmacy key, representative
  key, document date column and its stored format (the capture shows `yyyymmdd` Jalali ints in a char column),
  the operation code or filter that selects invoices (the capture shows the operation code living in Mabna's own
  view layer, not on the table — confirm which filter keeps final invoices only), the cancelled treatment (the
  capture shows cancel-by-deleting-lines + zeroed header: confirm the `none` rule), and the document-discount
  column. Pass: recorded per item.
- [ ] **Dev** Sales return header: object, key, filter/operation code that selects customer returns and keeps
  them apart from purchase returns on the same object, the account-table filter question (the purchase side
  filters by the company account table — confirm the customer equivalent or that the operation code alone
  separates them), pharmacy key, date, cancelled rule, document discount. Pass: recorded.
- [ ] **Dev** Sales line: object, key, the **document-key link** and its arity against both headers, product key
  (the shared-product-master question below), quantity, gross amount (one column or quantity × price), amount
  sign, line discount, **and which table holds the return lines** — the capture shows return headers and return
  lines in the inventory document tables, so confirm how return lines are selected and whether the map contract
  needs an extension for them. Pass: recorded; until the return-line source is answered, the returns figure
  stays a candidate value.
- [ ] **Dev** Receivable document: object, key, document number, pharmacy link, date format, amount, cancelled
  rule — and the higher question of **which object the Phase 11 receivables formula should read** (the capture
  shows several candidates: the sales open-items set, the receipt voucher pair, the opening table). Record the
  candidate; Phase 11 decides the formula. Pass: recorded `candidate`.
- [ ] **Dev** Receivable cheque: object, key, pharmacy link (the capture's merged-person link is indirect —
  confirm the join to the customer master), issue-date column and format (the raw column holds `yy/mm/dd` with
  placeholder values; the expanded column holds `yyyymmdd`), due date, amount and sign, instrument type, the
  state source (the capture holds states in a separate process table keyed by cheque — confirm the last-state
  rule), the cancelled treatment, and **which filter keeps customer (incoming) cheques apart from outgoing
  payments on the same object**. Pass: recorded.
- [ ] **Dev** Amount unit: confirm Rial with the owner for every sales/receivables amount column.
- [ ] **Dev** Change markers: the capture shows no rowversion/modified columns on any sales object — confirm
  with the owner/operator which change marker (if any) each table has, or that the full-read strategy stays.
  Pass: strategy recorded per table; the full-volume benchmark stays binding either way.
- [ ] **Dev** `salesDiscountBasis` (the sales-specific basis, its own status, independent of purchasing): walk
  the owner's own "what does your sales report total subtract" answer — line discounts only, or line + document
  discounts. Pass: value + status recorded in the map and in `docs/metrics/sales.md`.
- [ ] **Dev** `productMaster.shared`: confirm whether sales lines reference the same product master as
  purchases. Pass: recorded `confirmed` (true/false); while unverified only top products reads «داده در
  دسترس نیست».
- [ ] **Dev** F35 accounting questions, answered by the owner/accounting:
  - [ ] Sales VAT treatment: which column holds it (the capture suggests a discount-table-derived amount, not a
    line column), exclusive or inclusive, and how a return's VAT is treated.
  - [ ] Sales discount treatment: line and document discounts as the net-sales definition assumes; any
    post-invoice discounts that belong to cash received instead.
  - [ ] Return month: a return counts in its own document month (the default), or in the original invoice's month.
  - [ ] Cash-received states (for Phase 11): which instrument states and receipt types count as cash received,
    and the date basis (cleared date vs receipt date).
  - [ ] Due date semantics (for Phase 11): what the cheque due date means for aging.
- [ ] **Dev** Production-mode real-month net-sales reconcile: run `reconcile sales --month YYYY-MM --pharmacy
  <key>` on a production-mode install against live Mabna (`--show-amounts` only on the on-site screen; the
  command exits non-zero when any metric is unavailable and unavailable blocks sign-off). Pass: every metric
  `pass`; record ONLY pass/fail in `specs/010-real-sales-data/source-verification.md` (no amounts, rows or real
  names). A mismatch blocks sign-off.
- [ ] **Dev** Copy the logical statuses, accounting's answers and the verification date into
  `specs/010-real-sales-data/source-verification.md`. Pass: the file holds logical names only, every item
  `confirmed`/`corrected`/`unknown`, and the on-site exit criterion is ticked only after this visit.
