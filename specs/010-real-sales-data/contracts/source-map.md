# Contract: Sales Source Map (gitignored JSON, Release 2 extension)

The Release 1 contract (`specs/003-real-purchase-data/contracts/source-map.md`) still applies in
full. This document adds the seven Release 2 logical entities. The real file is never committed:
it lives at `MabnaSync__SourceMapFile` (gitignored, under `deploy/mabna-config/` or `scratch/` with
a distinct name) and is **never** stored in `deploy/mabna-sim/generated/`, which is reserved for the
simulator's `Sim*` map/allowlist and generated outputs. The simulator map lives under
`deploy/mabna-sim/generated/`. The repository carries only the example with made-up `Sim*` names
(`deploy/mabna-sim/example/sales-source-map.example.json` / merged example) and this contract.

`version` stays `1`; all seven entities are optional so a Release 1 map loads and validates
exactly as before (missing sales entities = sales figures unavailable, sync unchanged).

## Added entities (shape)

```jsonc
{
  "version": 1,
  "verifiedOn": "1405-10-01",
  "salesDiscountBasis": { "value": "lineAndDocument", "status": "candidate" },  // sales-specific basis: line | lineAndDocument
  "productMaster": { "shared": true, "status": "candidate" },   // on-site question (Phase 12 dependency)

  "entities": {
    "pharmacy": {
      "object": "dbo.SimPharmacy", "kind": "table", "hostFiltered": false, "status": "candidate",
      "key":    { "column": "SimPharmacyId", "status": "candidate" },
      "name":   { "column": "SimPharmacyName", "status": "candidate" },
      "code":   { "column": "SimPharmacyCode", "status": "candidate" },   // optional
      "active": { "column": null, "status": "unknown" },
      "change": { "strategy": "full" }
    },
    "salesRepresentative": {
      "object": "dbo.SimRepresentative", "kind": "table", "hostFiltered": false, "status": "candidate",
      "key":  { "column": "SimRepId", "status": "candidate" },
      "name": { "column": "SimRepName", "status": "candidate" },
      "change": { "strategy": "full" }
    },
    "salesInvoice": {
      "object": "dbo.SimSalesDoc", "kind": "table", "hostFiltered": false, "status": "candidate",
      "filter":   [ { "column": "SimDocKind", "op": "Eq", "value": 21, "status": "candidate" } ],
      "key":      { "column": "SimDocId", "status": "candidate" },
      "number":   { "column": "SimDocNo", "status": "candidate" },
      "pharmacyKey": { "column": "SimPharmacyId", "status": "candidate" },
      "representativeKey": { "column": "SimRepId", "status": "candidate" },
      "date":     { "column": "SimDocDate", "format": "jalaliInt", "status": "candidate" },
      "docDiscount": { "column": "SimDocDisc", "status": "candidate" },
      "cancelled": { "rule": "none", "status": "candidate" },
      "change":   { "strategy": "rowversion", "column": "SimRowVer" }
    },
    "salesReturn": {
      "object": "dbo.SimSalesDoc", "kind": "table", "hostFiltered": false, "status": "candidate",
      "filter":   [ { "column": "SimDocKind", "op": "Eq", "value": 22, "status": "candidate" } ],
      // same fields as salesInvoice; separate filter/codes
      "key":      { "column": "SimDocId", "status": "candidate" },
      "number":   { "column": "SimDocNo", "status": "candidate" },
      "pharmacyKey": { "column": "SimPharmacyId", "status": "candidate" },
      "representativeKey": { "column": "SimRepId", "status": "candidate" },
      "date":     { "column": "SimDocDate", "format": "jalaliInt", "status": "candidate" },
      "docDiscount": { "column": "SimDocDisc", "status": "candidate" },
      "cancelled": { "rule": "none", "status": "candidate" },
      "change":   { "strategy": "rowversion", "column": "SimRowVer" }
    },
    "salesLine": {
      "object": "dbo.SimSalesItem", "kind": "table", "hostFiltered": false, "status": "candidate",
      "key":         { "column": "SimItemId", "status": "candidate" },
      "documentKey": { "column": "SimDocId", "status": "candidate" },
      "productKey":  { "column": "SimProductId", "status": "candidate" },
      "quantity":    { "column": "SimQty", "status": "candidate" },
      "grossAmount": { "column": "SimLineAmount", "amountSign": "abs", "status": "candidate" },
      "lineDiscount":{ "column": "SimDisc", "status": "candidate" },
      "vat":         { "column": "SimVat", "status": "candidate" },
      "change":      { "strategy": "idWatermark", "column": "SimItemId" }
    },
    "receivableDocument": {
      "object": "dbo.SimReceivableDoc", "kind": "table", "hostFiltered": false, "status": "candidate",
      "key":      { "column": "SimRecDocId", "status": "candidate" },
      "number":   { "column": "SimRecDocNo", "status": "candidate" },
      "pharmacyKey": { "column": "SimPharmacyId", "status": "candidate" },
      "date":     { "column": "SimRecDate", "format": "jalaliText", "status": "candidate" },
      "amount":   { "column": "SimRecAmount", "amountSign": "asIs", "status": "candidate" },
      "cancelled": { "rule": "column", "column": "SimIsCancelled", "value": 1, "status": "candidate" },
      "change":   { "strategy": "full" }
    },
    "receivableCheque": {
      "object": "dbo.SimReceivableCheque", "kind": "table", "hostFiltered": false, "status": "candidate",
      "key":        { "column": "SimChequeId", "status": "candidate" },
      "pharmacyKey":{ "column": "SimPharmacyId", "status": "candidate" },
      "date":       { "column": "SimChequeDate", "format": "jalaliText", "status": "candidate" },
      "dueDate":    { "column": "SimDueDate", "format": "jalaliText", "status": "unknown" },
      "amount":     { "column": "SimChequeAmount", "amountSign": "abs", "status": "candidate" },
      "instrumentType": { "column": "SimChequeType", "status": "candidate" },
      "state":      { "column": "SimChequeState", "status": "candidate" },
      "cancelled":  { "rule": "column", "column": "SimIsCancelled", "value": 1, "status": "candidate" },
      "change":     { "strategy": "full" }
    }
  }
}
```

Notes:

- `salesDiscountBasis` is the sales-specific discount basis (`value`: `line` or `lineAndDocument`,
  with its own `status`), independent of the Release 1 purchasing `discountBasis` /
  `Purchasing__DiscountBasis`. `Sales__DiscountBasis` defaults to this map value; in production an
  explicit `Sales__DiscountBasis` that differs from the verified `salesDiscountBasis.value` is
  refused, and a missing/unusable `salesDiscountBasis` makes the sales line-amount figures
  unavailable (data-model.md §4).
- `kind: "view"` requires an explicit `hostFiltered: false`; `hostFiltered: true` or missing on a
  view is rejected for every Release 2 entity like every Release 1 entity. `HOST_ID()`-filtered
  report views are never read or allowlisted.
- `salesLine.documentKey` arity must match the invoice/return header `key` arity; the document
  key's columns must be able to identify which header type (`invoice` filter vs `return` filter)
  the line belongs to.
- `productMaster.shared` (`true` | `false` | `null` with status) records the on-site answer to
  whether sales lines use the purchasing product master. While `candidate`/`unknown` in production,
  top products is unavailable; in demo/shared mode `salesLine.productKey` resolves against
  `mabna.product`. When on-site finds a separate master, an optional `salesProduct` entity
  (same fields as `product`: object, key, name, change) may be added and top products reads it.
- `receivableDocument` / `receivableCheque` map only fields needed for sync and the pharmacy
  quality rule in this phase; instrument type and state are stored for later phases but no
  figure uses them.
- Optional `memberKey`/fields for sales representative on invoices are stored for later phases;
  no Phase 8 figure depends on the representative entity. A missing/unverified representative map
  does not blank sales figures (it is not in any Phase 8 metric dependency).
- Missing entity/field or status `unknown`/`candidate` in production does not fail map loading; it
  makes dependent figures unavailable (see data-model.md §4). Status does not exempt an entity from
  the allowlist rule: see "Unconfirmed entities in production" below.
- All Release 1 validation rules still apply to each entity: identifier policy, hard exclusions,
  allowlist membership, filter op/value, date format, change strategy, composite key/page column
  rules, amount sign, cancelled rule.
- `cancelled.rule` for the sales and receivable entities is `column` (with `column` and `value`) or
  `none`. Any other rule, `zeroHeader` included, does not reject the map, but the sync cannot apply it:
  the table is still synced, the sales figures that read the document are unavailable
  (`source-item-unmapped`) and a confirmed rule shows a Data sync warning in production.

## Allowlist (production vs simulator/demo)

- The simulator/demo allowlist comes from the committed example file with made-up `Sim*` object
  names (`deploy/mabna-sim/example/sales-allowlist.example.txt`, or merged example) and is used
  only by the simulator/demo install.
- The production live allowlist keeps the Release 1 verified objects and gains a Release 2 object
  only after the on-site visit marks every entity the object backs as `confirmed` or `corrected`
  (the entity's own `status`). A single field may stay `candidate`/`unknown` inside a confirmed
  entity: it is never read, and only the figures that need it are unavailable. The
  essential items ("Essential items" below) are the exception: without any one of them the whole entity
  is skipped, so treat it as unconfirmed. The figures that read it are then unavailable, and in
  production the Data sync page shows a warning.
- The committed example map/allowlist contains zero real Mabna object or column names.

### Unconfirmed entities in production

Decided 2026-12-26: **an unconfirmed entity stays out of the production map.** It is kept in a
separate gitignored worksheet map, and is added to the live allowlist and the production map once it
is confirmed, in the order given below.

- A mapped entity whose object is not on the allowlist rejects the whole map, whatever its status, so
  the Release 1 sync and the reconcile commands are refused too. Nothing is read, the synced copy is
  kept, and the Data sync page lists the problem. Until the map is fixed, the purchasing Overview and
  reports, the sales Overview and the vendor financials also show «داده در دسترس نیست».
- An entity left out is unmapped: its table is not synced, its figures are unavailable and the Data
  sync page shows no warning for it.
- A mapped, allowlisted `candidate`/`unknown` entity is still skipped with a Data sync warning. That
  is a second line of defence; do not allowlist an unconfirmed object to reach it.
- The allowlist is read only at startup; the map is re-read before every run and every report. So to add
  an entity: add its object to the allowlist, restart the api, then add the entity to the map. To remove
  one, take it out of the map first, then out of the allowlist, and restart the api.

## Validation rule additions (startup and before every run)

Reject the map (`source-map-invalid`) when any of these holds for a Release 2 entity or the top-level sales item:

1. Identifier policy violation, hard-excluded name, or object not on the allowlist.
2. `hostFiltered` is `true` or missing for a view.
3. Invalid filter op/value, date format, amount sign or change strategy (same allowed sets as
   Release 1).
4. `salesLine.documentKey` missing or arity differs from `salesInvoice`/`salesReturn` keys.
5. `salesLine.grossAmount.multiply` (if used) invalid or applied to another field.
6. Composite key without `pageColumn`, or `idWatermark` header with composite key missing
   `change.column`. A `pageColumn` that is present but not usable is accepted here and skips the entity
   ("Essential items" below).
7. `productMaster.shared` missing/not boolean when status is confirmed/corrected; unknown is
   accepted and makes top products unavailable in production.
8. `salesDiscountBasis.value`, when present, is not `line` or `lineAndDocument`, or its `status` is
   not one of `confirmed`/`corrected`/`candidate`/`unknown` when present (`sales-discount-basis-invalid`).
   A missing `salesDiscountBasis` or `unknown`/`candidate` status is accepted for map loading but is
   not usable in production and makes the dependent sales line-amount figures unavailable.

## Essential items

An entity is synced only when its own `status` **and** every essential item below are usable
(`confirmed`/`corrected` in production). Otherwise the whole table is skipped, even when the entity
itself is confirmed.

| Entity | Essential items |
|---|---|
| `pharmacy`, `salesRepresentative`, `receivableCheque` | `key`, `pageColumn` (composite key only), every `filter` |
| `salesInvoice`, `salesReturn`, `receivableDocument` | `key`, `pageColumn` (composite key only), `date`, every `filter` |
| `salesLine` | `key`, `pageColumn` (composite key only), `documentKey`, `grossAmount` |

- A skipped entity makes every figure that reads it unavailable: `source-item-unverified` when the item
  is mapped but its status is not usable, `source-item-unmapped` when it has no column. For example, a
  `salesReturn` with a composite key and a `candidate` `pageColumn` makes net sales unavailable; it never
  shows net sales without the returns.
- In production the Data sync page shows one warning per skipped entity. For a confirmed entity it lists
  the blocking items by logical name (`salesReturn.pageColumn`), never a real object or column name.
- An item that is mapped but not usable does not reject the map: Release 1 tables and the other sales
  entities still sync. A composite key with no `pageColumn` at all, or a `salesLine` with no
  `documentKey`, does reject it (validation rules 4 and 6 above).
- Any other item may stay `candidate`/`unknown` inside a confirmed entity: it is never read, and only the
  figures that need it are unavailable (data-model.md §4).
