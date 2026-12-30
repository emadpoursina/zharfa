# Contract: Sales Source Map (011 additions)

Builds on `specs/003-real-purchase-data/contracts/source-map.md` and
`specs/010-real-sales-data/contracts/source-map.md`. `version` stays `1`. All new entities/items
are optional so Release 1-only maps and 010-style maps still load; additions are described as
logical names only. The real file stays gitignored (`MabnaSync__SourceMapFile`); the committed
example uses `Sim*` names only.

## Changed/new entities

```jsonc
{
  "customerTypes": {
    "pharmacyValues": ["<made-up pharmacy code>"],   // one or more strings/numbers; real values never committed
    "status": "candidate"                             // confirmed | corrected | candidate | unknown
  },
  "entities": {
    "pharmacy": {
      // ... 010 fields ...
      "type": { "column": "SimPharmacyType", "status": "candidate" },
      "pageColumn": { "column": "SimPharmacyPage", "status": "candidate" }   // optional for a single-column key
    },
    "salesRepresentative": {
      // ... 010 fields ...
      "pageColumn": { "column": "SimRepPage", "status": "candidate" }        // optional for a single-column key
    },
    "salesInvoice": {
      // ... 010 fields ...
      "tax": { "column": "SimTax", "status": "candidate" }                   // one header tax amount
    },
    "salesReturn": {
      "object": "dbo.SimInvDoc",                    // shared with purchase headers
      "filter": [
        { "column": "SimOpCode", "op": "Eq", "value": 23, "status": "candidate" },
        { "column": "SimDocNumber", "op": "Ne", "value": 0, "status": "candidate" }   // finality: excludes 0/empty
      ],
      "key": { "columns": ["SimDocYear", "SimDocNo", "SimDocSerial"], "status": "candidate" },
      "tax": { "column": "SimTax", "status": "candidate" }
      // representativeKey MUST NOT be mapped for returns (ignored if present)
      // no return-type filter; no link to the original invoice required
    },
    "salesLine": {
      // ... 010 fields ... ; documentKey arity matches salesInvoice.key ONLY
      // "vat" is RETIRED: accepted in old maps, never read
    },
    "salesReturnLine": {
      "object": "dbo.SimInvDocItem",                // SAME object as purchaseLine
      "kind": "table", "hostFiltered": false, "status": "candidate",
      "key": { "column": "SimLineId", "status": "candidate" },        // pageColumn optional if single key
      "documentKey": { "columns": ["SimDocYear", "SimDocNo", "SimDocSerial"], "status": "candidate" },
      "productKey": { "column": "SimProductId", "status": "candidate" },
      "quantity": { "column": "SimQuantity", "status": "candidate" },
      "grossAmount": {
        "multiply": ["SimQuantity", "SimPrice"],    // quantity × verified price; placeholder price never mapped
        "amountSign": "abs",
        "status": "candidate"
      },
      "lineDiscount": { "column": "SimLineDiscount", "status": "candidate" },
      "change": { "strategy": "full" }
    }
  }
}
```

- `salesInvoice.tax` / `salesReturn.tax`: single column + status. Missing/unverified does not
  reject the map; it makes VAT and the with-tax total unavailable
  (`source-item-unmapped`/`source-item-unverified`), never zero. The old `salesLine.vat` is
  parsed for compatibility and ignored.
- `salesReturn` finality: map filter `Ne 0` on the document number (like purchasing) excludes
  not-final documents (0 or empty). Missing filter is allowed for old-map loading; the
  example/contract map includes it.
- `salesReturn` representative: no representative is mapped or read; stored NULL.
- `salesReturnLine`: same object as `purchaseLine` is valid; no line-level filter is required.
  Essential items: `key`, `pageColumn` (composite key only), `documentKey`, `grossAmount`.
  The sales side uses new made-up `Sim*` columns added to the example shared table beside the
  unchanged purchase columns (`SimLineId`, `SimProductId`, `SimLineDiscount`, `SimPrice`,
  `SimPlaceholderPrice`, composite document-key columns); the purchase example map stays as-is.
- `pharmacy.type` + `customerTypes`: classify pharmacy-kind at query time; every other
  non-blank value is non-pharmacy (other/staff); missing/blank or missing master key is unknown.
- `pageColumn` on `pharmacy`/`salesRepresentative`: optional for the single-column key. If
  mapped and usable the sync pages by it; if absent or unusable with a single usable key, the
  sync pages by the key itself (no skip). A composite key requires a usable `pageColumn`;
  otherwise the entity is skipped with a Data sync warning (unchanged).
- `customerTypes` validation: invalid shape (not an array of strings/numbers, blank item) is
  rejected; a `confirmed`/`corrected` item with no pharmacy value is rejected; `candidate`/
  `unknown` (including without values) is accepted for loading but unusable in production.
- `salesDiscountBasis`, `productMaster`: unchanged from 010.

## Validation rule additions

Reject the map (`source-map-invalid`) when any holds:
1. `salesLine.documentKey` missing or arity ≠ `salesInvoice.key` arity.
2. `salesReturnLine.documentKey` missing or arity ≠ `salesReturn.key` arity.
3. `salesReturnLine` (present) lacks `grossAmount.multiply` with exactly two valid column
   identifiers, or uses `multiply` on any field other than `purchaseLine`/`salesLine`/
   `salesReturnLine` `grossAmount`.
4. `customerTypes` invalid shape/status, or confirmed/corrected with no usable pharmacy value.
5. Existing rules (identifiers, exclusions, allowlist, `hostFiltered`, filter op/value, date
   format, amount sign, change strategy, composite-key `pageColumn`, `salesDiscountBasis`,
   `productMaster`, header filter separability) unchanged.

## Allowlist and production gate

- Two entities may share one object. The return-line object is the Release 1 inventory-line
  object already allowlisted; the production allowlist gains no Release 2 object until its
  entity is confirmed/corrected (existing rule).
- An entity whose own status or essential item is unusable is skipped with a production Data
  sync warning naming logical items; a skipped `salesReturnLine` blanks net/gross/returns/
  discounts and dependents (never net sales without returns); missing `tax` blanks only VAT and
  with-tax; missing `customerTypes`/`pharmacy.type` or unusable header `pharmacyKey` blanks
  active/top pharmacies and the non-pharmacy line only.

## Old-map compatibility

- Release 1-only map: loads/validates/syncs unchanged.
- 010-style map (`salesLine.vat`, no `salesReturnLine`/`tax`/`customerTypes`): loads and
  validates; `salesLine` is invoice-only; figures needing missing return-line/tax items are
  unavailable (never computed from retired line VAT or net without returns).
