# Contract: API (Phase 8 additions)

All Release 1 endpoints and payloads remain valid. Additions are additive fields on existing
endpoints; no new roles or permissions. Authorization is enforced server-side with the existing
policies.

## 1. `GET /api/overview/purchasing?month=YYYY-MM`

- Auth: existing `Permissions.Overview` (Management, Admin).
- Existing purchasing fields unchanged (same names, values, availability reasons).
- New additive `sales` object:

```jsonc
{
  "month": "1405-08",
  "monthLabel": "مرداد ۱۴۰۵",
  "dataLabel": "real",                       // or "demo"
  "currency": "IRR",
  "currencyLabel": "ریال",
  "lastSuccessfulSync": { "at": "2026-12-19T...", "atJalali": "۱۴۰۵/۰۹/۲۸ ۱۰:۳۰" },
  "discountBasis": "lineAndDocument",
  "sales": {
    "totals": {
      "net": "123456.0000",       // or null when unavailable
      "gross": "150000.0000",
      "returns": "26544.0000",
      "discounts": "3000.0000",
      "vat": "9000.0000",
      "vatInvoice": "10500.0000",
      "vatReturn": "1500.0000"
    },
    "comparison": {                // null when unavailable
      "previousMonth": "1405-07",
      "previousNet": "120000.0000",
      "delta": "3456.0000",
      "percent": "2.8800"          // null when base is zero; no percentage
    },
    "trend": [
      { "month": "1404-09", "net": null, "available": false },   // before first synced month
      { "month": "1405-08", "net": "123456.0000", "available": true }
    ],
    "activePharmacies": 42,        // null when unavailable
    "topPharmacies": [             // null when unavailable; up to 5; fewer if fewer exist
      { "key": "~unknown", "name": "نامشخص", "net": "5000.0000", "unknown": true }
    ],
    "topProducts": [ /* same shape */ ],
    "unavailable": [
      { "figure": "topProducts", "reason": "source-item-unverified" }
    ]
  }
}
```

- `sales` may be present with individual `null` figures and matching `unavailable` entries when
  source items are unverified/unmapped or no successful sync exists. Purchasing figures stay
  shown independently.
- Reason codes: `no-successful-sync`, `source-item-unverified`, `source-item-unmapped`,
  `no-previous-data`, and `sales-section-fault` — set by the Overview service when the sales
  section itself faults (for example a sales query fails): the whole sales section degrades to
  null figures with this one reason while the purchasing figures return unchanged.
- Amounts are decimal strings with 4 decimals in Rial; dates Jalali labels with Persian digits
  on the UI. A month with no sales figures returns zero (not unavailable) when the definition
  items are verified and a sync exists; net sales may be negative.
- `totals` carries no separate pre-discount field and none is displayed: when a pre-discount
  amount is needed it is computed server-side, invoice-only (invoice gross before discounts plus
  invoice line and document discounts; return discounts never enter it), never derived client-side
  as `gross + discounts`; it is never labelled gross sales. The discount is shown separately.
- Tie-break: lowest source key first at the top-5 boundary.

## 2. Sync endpoints (unchanged shapes, extended table list)

- `POST /api/admin/sync/run` (Admin only): 202 with job (or 409 with running job), 503
  `source-map-invalid` with validation problems.
- `GET /api/admin/sync/jobs` / job detail: each job's `tables` array includes the Release 2
  logical tables (`pharmacy`, `sales_representative`, `sales_invoice`, `sales_return`,
  `sales_line`, `receivable_document`, `receivable_cheque`) with `read`, `inserted`, `updated`,
  `deleted`, `rejected`, `warnings`, matching `sync_log`. Failure error text is scrubbed (no
  host, login, database names or secrets).
- One run at a time; job write and data transaction semantics unchanged.

## 3. Data quality endpoints (unchanged shapes)

- `GET /api/admin/data-quality` (Admin only, existing policy) returns the existing issue types
  unchanged plus the four Release 2 types with exact counts, up to 10 examples and affected
  reports:
  - `sales-line-unknown-product`
  - `sales-document-unknown-pharmacy`
  - `receivable-document-unknown-pharmacy`
  - `receivable-cheque-unknown-pharmacy`
- A failed latest sync keeps the previous issues and the failure notice.
- Non-Admin calls are refused by the server (existing 403 behavior).

## 4. No new endpoints in Phase 8

- No sales report, pharmacy directory, receivables or AI sales endpoint.
- The reconciliation command is CLI only (no UI).
