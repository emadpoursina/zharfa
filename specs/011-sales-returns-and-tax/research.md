# Research: Sales Returns and Header Tax

Feature `specs/011-sales-returns-and-tax`; date 2026-12-30. Each section records the decision,
rationale and alternatives, including the resolution of every open point in the feature brief.
No newly added real Mabna names, rows or amounts appear; documented pre-existing baseline
exceptions stay untouched and are not copied into added lines.

## R1. Colliding keys: attaching lines only to their header type

**Decision**: keep `mabna.sales_line` as invoice-line storage and add a separate
`mabna.sales_return_line` for return lines; attach invoice lines only to the `invoice` document
id and return lines only to the `return` document id from the document index; separate staging
tables `stage_sales_line` / `stage_sales_return_line`; delete detection per table by
`(document_id, source_key)`; reconcile source side keeps separate invoice/return line lists.

**Rationale**: `mabna.sales_document` is already keyed `(doc_type, source_key)`, so invoice and
return headers can share a source key. Separate line tables make the header-type attachment a
property of the table, not a runtime `documentKey` guess: a collision cannot misattach, cannot
collide in staging/deletion, and the fingerprint can hash the return-line table on its own.
It also mirrors the source (return lines live in a different table from invoice lines) and
keeps `sales_line` row semantics for existing SQL/Data-quality joins. For `salesReturnLine`, a
NULL document key or a key that does not resolve to a return header (unknown key or a
return-only collision) is skipped with a note, never rejected. `salesLine` keeps today's rule:
a NULL document key rejects as `document-key-missing`; an unknown key or a key that resolves
only to a return is skipped with a note (`non-sales-document` / `non-invoice-document`), never
rejected. A key with both headers attaches the invoice line to the invoice and the return line
to the return, so a collision yields zero rejects and correct net sales.

**Alternatives considered**: (a) one `sales_line` table with a `doc_type` column and composite
FK — fewer tables but changes every existing query/index/upsert and makes deletion/staging
share keys; (b) reject on `ambiguous-document` as today — wrong for legitimate collisions;
(c) let the calculator keep one lines list and infer type from the header — ambiguous when both
headers share a key. Rejected.

## R2. Shared inventory-line table for `salesReturnLine`

**Decision**: `salesReturnLine` maps to the same physical object as `purchaseLine`; the
validator allows two entities on one object and requires no line-level filter. New validation:
`salesLine.documentKey` arity matches `salesInvoice.key` only; `salesReturnLine.documentKey`
arity matches `salesReturn.key` only; `salesReturnLine` requires `documentKey` and a two-column
`grossAmount.multiply`; `multiply` is allowed on `purchaseLine`/`salesLine`/`salesReturnLine`
`grossAmount` only. In sync and reconciliation source read, a return-line row whose
`documentKey` is null or not a synced return header is skipped before mapping/change tracking/
reject counting (`Note("non-return-document")`).

**Rationale**: the verified source shares the inventory-line table with Release 1 purchases and
other operations. The purchase sync already skips non-purchase-document rows by header key, so
the same shape on the return side is expected, not an error. `purchaseLine` mapping, mapper,
sync, staging and deletion stay untouched. The shared object is already on the Release 1
allowlist; `policy.Authorize` runs per entity, so no new allowlist object is needed for return
lines, and no object-uniqueness rule exists between entities.

**Bounded read**: return lines are read with the existing `KeysetPager` (map `key`/`pageColumn`,
map change predicate when incremental, `Sync__PageSize`, command timeout) and foreign rows are
discarded in memory before mapping. No join/filter against the header table is issued, so the
read is bounded by paging and timeout, not an unbounded query. Full strategy reads all pages
(like the purchase line table today); an incremental change marker on the real map narrows it.

**Alternatives considered**: a line-level filter on the map (e.g. line type column) — not
verified, and validating rows of other operations in SQL cannot exclude them without a join;
requiring a header join in the connector — the connector is query-only on one object. Rejected.

## R3. Header tax, VAT and the with-tax total

**Decision**: add `salesInvoice.tax` and `salesReturn.tax` `{ column, status }` to the map;
store `sales_document.tax_amount numeric(24,4) NULL` (NULL when the field is unmapped/
unusable; mapped NULL → 0; non-numeric/negative rejects the row). `fn_sales_totals` returns
VAT from headers (invoice tax − return tax) and a new `with_tax = net + vat`; for
`p_product_key IS NOT NULL` VAT/with_tax are NULL. If any matching non-cancelled header in the
period has NULL `tax_amount` while VAT is otherwise requested, SQL returns NULL (never 0), so
an incomplete copy cannot show a fake zero tax. Availability makes VAT depend only on both
header entities, their essential items/cancelled rules and both `tax` items; it does not depend
on the discount basis, line entities or the retired `salesLine.vat`. With-tax depends on net +
VAT. `SalesSourceTotalsCalculator` computes VAT from header tax and leaves VAT null for a
product filter.

**Rationale**: verified: tax is one header amount on each header on top of the discounted
sales amount; no usable line-level tax; product-level tax cannot be derived; pharmacy filter
selects whole documents so header tax stays valid. A mapped NULL header tax is zero per the
clarification; a zero-tax month therefore shows VAT zero, with-tax = net. Non-numeric/negative
rejects like other amounts.

**Alternatives considered**: keep line VAT fallback — superseded, never usable; apportion header
tax over lines for product filter — explicitly forbidden (guessed, not derivable); store a
boolean "tax captured" — a nullable column plus availability already distinguishes unmapped
from zero.

## R4. Independent source-side recomputation and reconciliation

**Decision**: extend `SalesReconciliation` source reads with `SalesReturnLine` (attached only to
return headers) and header tax on `SalesDocumentRecord`; `SalesSourceTotalsCalculator` takes
documents (with tax), invoice lines and return lines separately and computes net/gross/
returns/discounts/VAT per `docs/metrics/sales.md`, sharing no SQL with the system side. Product
filter sets VAT null (unavailable); `--pharmacy` filters headers so VAT is included.
Unavailable metrics (including product-filter VAT) log `unavailable`, keep the run outcome not
`pass` and exit 1; mismatch logs `reconciliation.mismatch` as today.

**Rationale**: reconciliation is the sign-off gate; using the same mapper and pure calculator as
the sync but a fresh guarded read keeps it independent of `mabna.fn_sales_totals`. Header tax
is only available per document, so the calculator's product-filter VAT is honest null.

## R5. Upgrade path, per-table fully-read signatures and the copy-format marker

**Decision**: migration `0015` adds `mabna.sales_copy_format` with a single row `id=1,
format=1` (insert if absent; idempotent) and one deterministic canonical
`signatures jsonb NOT NULL DEFAULT '{}'::jsonb` value (also added idempotently with
`ADD COLUMN IF NOT EXISTS` for unreleased installs). New code's current format is 2. Per sales
table the signature records object, applied filters (column/op/value), cancelled rule, date
format, amount sign/combination and logical-item → resolved source-column(s) containing only
items usable in that data mode at the time; serialization has fixed key/array ordering and
absent-not-null optional items so an unchanged map never looks changed. The saved value holds
source column names and is never returned through any API response, log or error message. The
sync reads the marker and saved signatures inside its transaction. It forces a full read of
mapped sales entities only when the marker is stale/missing or a sales entity actually mapped and
read in this run has a usable item/filter/rule/column signature differing from its saved value
(a missing saved value counts as never read); an entity not read (unmapped or unusable) never
forces it. The sync writes the resulting signature map in the same transaction on every successful sync,
including when no table was fully read: a sales table not in the current mapping (skipped because
its entity is unusable or unmapped at that moment) loses its saved signature, a mapped table read
incrementally keeps the old value, and a mapped table fully read in the run is replaced; a map
with no sales entity writes an empty map without failing and without changing any Release 1
table, marker or behaviour. A failed run rolls back data, signatures and marker. A table
confirmed -> candidate + sync (signature removed) -> confirmed therefore counts as never read
until one forced full read writes its signature; an unmapped table never forces a read while it is
unmapped. On success it sets format 2 when every mapped sales entity has a recorded full load. `SalesMetricAvailability.Evaluate` (shared by Overview and `reconcile sales`) checks
map reasons first — they always win — then returns `resync-required` ONLY for the figures that
depend on a usable item whose signature is missing (never read; a stale/missing marker treats
all signatures as never read) or differs. There are no stored-data checks: blank customer types
on every row yield active pharmacies `0`, top pharmacies `[]` and nonPharmacyNet `0`, not
`resync-required`; `customerTypes.pharmacyValues` is applied at query time, so changing only the
values list needs no resync. `reconcile sales` records only the affected metrics unavailable
(outcome not pass, exit 1). A filtered reconciliation also depends on the filter's own key item:
`--pharmacy` checks header `pharmacyKey` on both headers (map reason + signature) for the compared
metrics, `--product` checks line `productKey` on both line entities (map reason + signature) for
net/gross/returns/discounts while VAT stays unavailable; a candidate key records unavailable with
the map reason and a key confirmed after a sync that omitted it records `resync-required`, so
neither produces a false system-zero/source-real mismatch or `reconciliation.mismatch` row.

**Rationale**: after migration the old copy has return lines inside `sales_line`, empty
`sales_return_line`, NULL header tax and unfiltered return headers; and a copy synced while an
item was still unverified cannot be trusted once that item is confirmed. Showing those would
present net sales without returns, a zero tax or a zero document discount as real. Storing what
each table was last fully read with catches every such change per figure (confirming tax must
not hide net; confirming a representative must hide nothing) and still never re-forces a full
read once a successful full read has written the signature. An incremental first run would not
rewrite unchanged headers under rowversion, so the upgrade forces full reads.

**Alternatives considered**: modify data in migration (delete sales copy) — figures would show
zero as real and migration should be schema-only; one global marker only — cannot distinguish a
partial map or a newly confirmed item; stored-data checks (null tax/type) — cannot detect a
newly usable item with zero/NULL default columns and wrongly turn blank data into resync;
recompute availability from data shape (detect empty `sales_return_line` vs non-empty
`sales_line`) — ambiguous for a genuine zero-return month; per-table version columns — more state,
same effect. Rejected.

## R6. Old maps still load

**Decision**: `SourceMap` continues to parse `salesLine.vat` but `SalesMapping` ignores it
(never read, not in read columns or mapped flags); `tax`, `customerTypes`, `salesReturnLine`,
`pharmacy.type` and `pageColumn` are optional. Validation only rejects new-item problems when
those items are present. A 010-style map loads; figures needing the missing return-line table
or header tax are unavailable (`source-item-unmapped`), never computed from stale/retired data.
Release-1-only maps are unchanged.

**Rationale**: maps are gitignored configuration that must survive code upgrades without a hard
startup failure; the availability layer already turns missing items into `data unavailable`.
The feature explicitly requires old maps to load.

## R7. NULL-price versus NULL-quantity lines

**Decision**: leniency only for `salesLine` (invoice lines). When the mapped quantity column is
usable and its value is non-null, and mapped gross input(s) are NULL (single amount column
NULL, or a `multiply` factor NULL), import the line with parsed quantity, gross 0 and
`price_was_null=true` (own boolean column, synced and fingerprinted). Non-numeric gross/price/
quantity still rejects (`amount-invalid`/`quantity-invalid`); NULL quantity (with valid price)
keeps today's storage (quantity NULL, amount used); a NULL quantity with a NULL price cannot
be imported with a quantity and rejects as before; NULL product keeps
`sales-line-unknown-product`; negatives reject. Return lines have no leniency: any NULL amount/
price factor rejects `amount-invalid`. New Data-quality rule `SLP2` flags non-cancelled invoice
lines with `price_was_null` under trait `sales-line-null-price` (field `price`, report
`overview-sales`).

**Rationale**: matches verified source behavior (NULL-price lines contribute zero in Mabna's
totals) and the clarification; the boolean preserves the signal SQL could not infer from a
legitimately zero-priced line. Scoping to sales lines keeps return strictness.

**Alternatives considered**: treat NULL as zero silently — hides the data-quality signal;
reject — the real sync would exceed rejects; infer from gross=0 — false positives.

## R8. Customer type and non-pharmacy classification

**Decision**: map `pharmacy.type` and top-level `customerTypes.pharmacyValues` + status.
Store raw trimmed text in `mabna.pharmacy.type_value` (NULL when unmapped/missing). At query
time pass `pharmacyValues` (normalized via the same text conversion) into the SQL functions.
Classification: pharmacy-kind = master row exists and `type_value = ANY(values)`;
known non-pharmacy (other/staff) = master row exists, `type_value` non-null/non-blank and not
in values; unknown = key missing from master or `type_value` NULL/blank. Active/top pharmacies
include only pharmacy-kind and exclude unknown; company totals include all; the non-pharmacy
line sums known non-pharmacy only; unknown is excluded from it.

**Classification rule (final)**: any non-blank type value on an existing master row that is
not in `pharmacyValues` is known non-pharmacy (other/staff) and is included in the
non-pharmacy line; a blank/NULL type value or a master row missing for the customer key is
unknown and is excluded from active/top pharmacies and from the non-pharmacy line (missing
keys stay flagged by Data quality). The feature spec uses this same three-kind wording.
Availability for `nonPharmacyNet` (like `topPharmacies` and `activePharmacies`) also requires
the header `pharmacyKey` fields, not just the customer-type mapping.

**Resync**: the customer master is read in full every sync with a key diff, so a changed type
reaches the copy on the next sync; the classification itself follows the map values without a
resync. `fn_sync_fingerprint` hashes `type_value`.

**Rationale**: raw storage plus query-time classification avoids tying a synced copy to one
map value set and makes missing/unknown distinguishable from known non-pharmacy. SQL functions
remain the server-side single definition.

## R9. Return headers: finality, representative, unusual type, no original invoice

**Decision**: `salesReturn` map uses a `Ne 0` filter on the document-number column (plus the
operation filter) to exclude not-final returns; the sync applies map filters normally. No
return-type filter exists. `SalesMapping.BuildDocument` ignores `representativeKey` for the
return doc type (stored NULL, never read), accepting an old map that still carries it. Return
headers need no link to an original invoice; the document date is used (document date equals
execution date on final returns). Final returns with unusual type or without an original
invoice sync and count in their own month.

**Rationale**: verified finality shape mirrors purchasing; returns never have a representative;
filtering or joining by return type/original invoice would drop valid returns (3 unusual-type
returns are in the verified totals).

## R10. Availability matrix updates

**Decision**: update `SalesMetricAvailability` (and the docs) to:
- `net`/`gross`/`returns`/`discounts`: basis + both header entities(essentials, cancelled) +
  `salesLine` + `salesReturnLine` (entities, essentials, lineDiscount) + header `docDiscount`
  under `lineAndDocument`;
- `vat`: both headers (entities, essentials, cancelled) + both `tax` fields; independent of
  basis and line entities;
- `withTax`: net + VAT (first reason of either);
- `activePharmacies`: headers, both line entities, header `pharmacyKey`, pharmacy entity +
  essentials, `pharmacy.type`, `customerTypes` usable;
- `topPharmacies`: net + header `pharmacyKey` (invoice & return) + pharmacy entity/name/key +
  `pharmacy.type` + `customerTypes`;
- `topProducts`: net + productMaster + product entity/key/name + `productKey` on both line
  entities;
- `nonPharmacyNet`: net + header `pharmacyKey` (invoice & return) + pharmacy
  entity/essentials + `pharmacy.type` + `customerTypes`;
- `comparison`/`trend`: net.
Map reasons always win. New reason `resync-required` is per figure from the per-table
fully-read signature comparison (missing/stale marker treats signatures as never read; a
missing saved value counts as never read) and applies only to the figures depending on the
differing item. No stored-data checks: blank customer types everywhere give `0` / `[]` / `0`,
not resync-required; changing only `customerTypes.pharmacyValues` needs no resync. Overview and
`reconcile sales` share the evaluation and never expose saved source column names. New figures
added to `AllFigures`. UI maps the new reason and figure labels.

**Rationale**: every figure must depend exactly on what it reads; a skipped return-line table
must blank net rather than show net without returns; VAT must not depend on the retired line
VAT.

## R11. Simulator example shapes (`Sim*` only)

**Decision**: extend the tracked example capture/seedgen/map/allowlist:
- `dbo.SimInvDoc` (shared purchase/sales-return header table) gains `SimPharmacyId`,
  header tax column `SimTax`, `SimDocDisc`, composite business key columns
  (`SimDocYear`, `SimDocNo`, `SimDocSerial`), and a sales-return op code (e.g. `23`) beside the
  purchase invoice op (`11`), all beside the unchanged purchase example columns; `salesReturn`
  maps to it with op filter and `number Ne 0` finality, no representative mapping.
- `dbo.SimSalesDoc` (invoice header) gets composite business key columns, `SimTax`, and keeps
  kind `21`; `salesInvoice` maps composite key `[SimDocYear, SimDocNo, SimDocSerial]` and
  `tax`.
- `dbo.SimSalesItem` (invoice lines) gets the composite document-key columns; no `vat` mapping;
  one NULL-price line (quantity non-null, amount NULL) and one NULL-quantity line with valid
  amount.
- `dbo.SimInvDocItem` (shared inventory-line table for `purchaseLine` and `salesReturnLine`)
  keeps its existing purchase columns and adds new made-up `Sim*` sales-side columns:
  `SimPrice` (verified return price), `SimPlaceholderPrice` (deliberately wrong value, never
  mapped), `SimLineId`, `SimProductId`, `SimLineDiscount`, and the composite document-key
  columns (`SimDocYear`, `SimDocNo`, `SimDocSerial`); `SimQuantity` is shared, and purchase
  lines keep using the existing purchase columns and `SimLineAmount` mapping unchanged.
  Return-line rows include a discount, a return with unusual type, one without
  original-invoice link, and one whose composite header key equals an invoice's key
  (collision). A not-final return (doc number 0 or blank) exists in the source and is excluded
  by the map filter.
- `dbo.SimPharmacy` gains `SimPharmacyType` with three made-up values (pharmacy/other/staff)
  and a unique `SimPharmacyPage`; three kinds seeded, other/staff customers carry sales large
  enough to enter the top 5 if the rule were missing, plus one blank/NULL-type master row and
  one pharmacy key missing from the master. `dbo.SimRepresentative` gains a unique
  `SimRepPage`. The example map maps
  `pageColumn` (candidate) on both; unit tests cover absent/unusable fallback.
- Example map/allowlist updated to the new contract using only made-up `Sim*` names on the
  sales side (the purchase example columns and map stay unchanged); `salesReturnLine` maps to
  `dbo.SimInvDocItem` with `key = { column: SimLineId }`, `documentKey = [SimDocYear, SimDocNo,
  SimDocSerial]`, `productKey = { column: SimProductId }`, `quantity = { column: SimQuantity }`,
  `grossAmount.multiply = [SimQuantity, SimPrice]`, `lineDiscount = { column: SimLineDiscount }`;
  `salesLine` drops `vat`; top-level `customerTypes` (`pharmacyValues` containing the made-up
  pharmacy value) and `salesDiscountBasis` stay candidate. Allowlist already lists the shared
  objects; verify no new object is missing.

**Rationale**: reproduces every verified shape needed by the unit suites and tester flows
without real names; the shared-table/header-table shapes are what make the skip and collision
rules testable.

## R12. Tests and migration checks

**Decision**: add xunit tests only in existing `backend/Zharfa.Api.Tests` (no packages):
validator (shared object, arity, multiply, customerTypes, old maps), mapper (return lines,
header tax incl. NULL/negative, no representative, NULL-price vs NULL-quantity, return strict,
type), availability (per-figure dependencies, product-filter VAT, resync-required, customer
types), calculator/reconciliation (header tax, pharmacy vs product filter, independent lines),
Overview contract/payload (withTax, nonPharmacyNet, reason), Data quality catalog/SQL/rule
counts, migration text tests for 0015 (Release 1 prefix verbatim, branch names/order, new
hashes, constraint lists, idempotent guard markers) with `0015` copied into the test output,
updated committed-record status-cell assertion accepting `confirmed`/`corrected`/`unknown`,
and the named Release 1 purchasing-path regression suite (`Release1PurchasingPathTests` plus
named cases in existing purchasing tests and `SyncFingerprintMigrationTests`) asserting
`purchaseLine` sync skips return lines without rejects and purchase
mapping/fingerprint/Overview/reconcile are unchanged. Textual migration tests mirror
`SyncFingerprintMigrationTests`. Simulator end-to-end is covered by quickstart flows.

## R13. Documentation, workflow and verification record

**Decision**: `docs/metrics/sales.md` states the confirmed rules (header tax, with-tax, return
line source, customer-type rule, lineAndDocument, return month, cancelled rule none, shared
product master, Rial, post-invoice discount, product-filter VAT limitation). `AGENTS.md`
Workflow's first two bullets are replaced with a statement that development happens in Claude
Code (no Hermes/Kanban). `specs/010-real-sales-data/source-verification.md` records every sales
logical item as confirmed/corrected/unknown per the verified facts, the accounting answers
(logical names only), the corrected cheque semantics for Phase 11 (received on clearance day;
overdue from invoice due date), and keeps the on-site real-month row pending for the
owner/orchestrator;
T063's sales part is marked done while the vendor-balance/§7.7/§7.8 part stays open; no other
010 spec/plan/tasks text changes and the Phase 8 `**Spec:**` line stays. `.ainative/project.yaml`
validation commands stay the same (comments updated if useful).
