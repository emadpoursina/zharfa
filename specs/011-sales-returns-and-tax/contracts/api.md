# Contract: API (011 additions)

Builds on `specs/010-real-sales-data/contracts/api.md`. No new endpoints, roles or permissions.
All Release 1 and 010 fields keep their names/semantics; 011 adds fields and values additively.

## 1. `GET /api/overview/purchasing?month=YYYY-MM`

Additive fields inside the existing `sales` object:

```jsonc
{
  "sales": {
    "totals": {
      "net": "…", "gross": "…", "returns": "…", "discounts": "…",
      "vat": "…", "vatInvoice": "…", "vatReturn": "…",
      "withTax": "…"                 // net + net tax; null + unavailable entry when net or VAT unavailable
    },
    "nonPharmacyNet": "…",           // net sales from known other/staff customers (any non-blank type not in pharmacyValues); null + unavailable entry when unavailable
    "unavailable": [
      { "figure": "vat", "reason": "source-item-unmapped" },
      { "figure": "withTax", "reason": "source-item-unmapped" },
      { "figure": "nonPharmacyNet", "reason": "source-item-unmapped" },
      { "figure": "net", "reason": "resync-required" }
    ]
  }
}
```

- `vat` = Σ invoice header `tax_amount` − Σ return header `tax_amount`; available when both
  headers and their `tax` items are usable and a current successful sync exists; independent
  of discount basis and line tables. With a product filter (CLI) VAT is unavailable; the
  Overview has no product filter. Zero-tax month → `"0.0000"`.
- `withTax` is never labelled net sales; net sales stays without tax. May be negative.
- `nonPharmacyNet` includes every non-blank customer type value not in `pharmacyValues` (known
  other/staff) and excludes unknown/missing pharmacy keys and missing/blank types; available
  only when net, the header pharmacy key links and the customer-type mapping are usable.
  Company totals/top lists include all kinds; active/top pharmacies include pharmacy-kind
  only.
- New reason code `resync-required`: the synced sales copy lacks a current per-table fully-read
  signature for a usable item (a missing/stale format marker counts every signature as never
  read, and a missing saved value counts as never read). Map reasons (`source-item-unmapped` /
  `source-item-unverified`) always win; `resync-required` applies only to figures depending on
  the differing item (confirming header tax does not hide net; confirming a representative hides
  nothing). Every successful sync writes the resulting per-table signature map in the same transaction: it removes signatures for tables not in the current mapping, keeps incremental signatures and replaces fully-read ones; this includes when no table was fully read and for a map with no sales entity (empty map, no failure), and sets format 2 only when at least one sales entity is mapped and every mapped sales entity has a recorded full load; failure rolls back data, signatures and marker. Changing
  only `customerTypes.pharmacyValues` needs no resync. Saved signatures hold source column names
  and are never returned by any API. Blank customer types on every row give `0` / `[]` / `0`,
  not `resync-required`.
- Existing reason codes and pairings unchanged; every null figure has a matching unavailable
  entry. Amounts 4-decimal Rial strings; Persian labels/formatting client-side. Purchasing
  fields unchanged.
- Sales section fault isolation unchanged (`sales-section-fault` on all figures including the
  new ones).

## 2. Sync endpoints

`GET /api/admin/sync/jobs` table list adds `sales_return_line` with `read`, `inserted`,
`updated`, `deleted`, `rejected`, `warnings` (logical table name). `sales_line` remains.
Foreign rows skipped in the shared table appear only as a note in the sync log message, not as
rejects. One run at a time, rollback, backup, timeout, Admin-only unchanged.

## 3. Data quality endpoints

`GET /api/admin/data-quality` adds one issue type:
- type `sales-line-null-price`, label/description in Persian, affected report `overview-sales`,
  field label for `price`; count = non-cancelled invoice lines whose imported price/amount was
  NULL; up to 10 examples (document number, Jalali date, pharmacy/product where available,
  field at fault). It stays invoice-only because return lines reject a NULL price at sync.
- existing type `sales-line-unknown-product` now also covers non-cancelled return lines in
  `mabna.sales_return_line` whose mapped product key is missing or unresolved (same issue type
  and field `product`, reason `unknown-product`, record_kind `sales_line`, distinct
  `sales_return_line:<line_id>` record ref), without a new type or migration change; its
  return-line examples show document number, Jalali date, pharmacy, product where available and
  field label «کالا».
Existing 11 issue types keep their ids, labels, scope and counts (only `sales-line-unknown-product`
gains the return-line branch) and Admin-only enforcement is unchanged; the new type makes 12
total; failed sync keeps previous issues and notice.

## 4. Frontend contract

Overview sales section shows:
- net sales without tax card (unchanged label «فروش خالص»),
- a separate clearly labelled with-tax card (e.g. «فروش با احتساب ارزش افزوده»), never labelled
  net sales, unavailable with reason when null,
- the one short non-pharmacy line (e.g. «سهم مشتریان غیرداروخانه از فروش خالص» with amount or
  unavailable text + reason),
- VAT card from header tax; active/top pharmacies from the pharmacy-kind rule; new reason
  `resync-required` with a Persian explanation;
- all existing purchasing figures and behavior unchanged; Persian digits, Rial, Jalali, RTL.
