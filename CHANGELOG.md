# Changelog

## [Unreleased] - Zharfa Release 2, Phase 8: Real Sales Data
### Added
- Sales and receivables sync (F34): the seven Release 2 source items (sales invoice, sales return, sales line, pharmacy, sales representative, receivable document, receivable cheque) join the map as optional candidates, sync through the same guarded read-only engine ("Sync now" shows per-table row counts; a failed run keeps every previous table), and are recorded off-site in `specs/010-real-sales-data/source-verification.md` with a committed `Sim*` example map/allowlist for the simulator only. The real candidate map (prepared from the 2026-11 capture) stays gitignored under `deploy/mabna-config/`.
- Net sales on the Overview (F19 AC1): a sales section beside the unchanged purchasing figures — net sales with the previous-Jalali-month comparison, a 12-month trend, active pharmacies, top 5 pharmacies and top 5 products, per-figure «داده در دسترس نیست» with reason codes for unverified items, and the sales discount basis from the map's `salesDiscountBasis` (never the purchasing basis).
- One net-sales definition (F35 AC1/AC4/AC5): `docs/metrics/sales.md` — gross sales after the chosen basis, returns in their own document month, discounts and VAT as separate figures, net sales possibly negative, pre-discount derived (gross + discounts) and never a stored field; net sales, cash received and receivables balance stay separate, and a price difference is never profit or margin.
- `reconcile sales --month YYYY-MM [--pharmacy <key> | --product <key>] [--basis line|lineAndDocument] [--show-amounts]`: metric-by-metric exact comparison (net, gross, returns, discounts, vat) of `mabna.fn_sales_totals` against an independent C# recomputation, logged per metric with `filter_kind` pharmacy; a mismatch blocks sign-off, and for sales an unavailable metric also blocks sign-off (outcome not `pass`, exit non-zero). Release 1 `reconcile purchasing`/`reconcile vendor-balance` keep their behavior.
- `Sales__DiscountBasis` configuration (optional; defaults to the map's sales basis; a production value that differs from the verified map refuses startup).
- Data quality (F34): four stable Release 2 issue types (sales line without a known product, sales document without a known pharmacy covering its lines, receivable document/cheque without a known pharmacy) with counts, up to 10 examples and affected reports (`overview-sales`; the defined `receivables` placeholder), cancelled rows excluded; the existing seven types are unchanged.
- Connector safety for the Release 2 tables: the same allowlist/SELECT-only/`HOST_ID()` rules, and a production gate that refuses a production configuration pointing at the committed `Sim*` example objects while surfacing skipped unverified sales entities on Data sync.
- Migrations `db/migrations/0012_real_sales_sync.sql` (synced sales/receivables tables) and `0013_sales_kpis.sql` (single-definition sales functions, extended fingerprint, additive reconciliation/data-quality constraints): forward-only and idempotent.
- Simulator: the committed example capture carries the seven `Sim*` sales tables and the seed generator covers the Phase 8 edge cases (Jalali month edges, a later-month return, discounts and VAT, missing product/pharmacy rows, cancelled receivables, an empty month) plus a full-volume scenario and the three-year Overview-latency seed (`deploy/mabna-sim/README.md`).
- On-site preparation: checklist §7.9 (all seven items and the F35 accounting questions) and a gitignored visit runbook covering §7.7, §7.8, the one-month vendor-balance reconcile and §7.9; the on-site exit criteria stay unticked until the visit.
### Fixed
- Vendor financials: a cancelled rule the sync cannot apply (`zeroHeader`) on payable documents, payable cheques or vendor payments now makes the dependent figures «داده در دسترس نیست», with a Data sync warning in production, and the vendor balance now also checks the cancelled rule of payable documents.
- Vendor financials: an unverified cheque amount, cheque clear date or table filter now makes the dependent figures «داده در دسترس نیست»; before, the sync skipped the table (or stored cheques as never cleared) while the figures stayed visible.
- Active pharmacies: a sales document without lines (a sale cancelled at the source by deleting its lines) no longer makes its pharmacy active; the figure now needs the sales line table (migration `0014_active_pharmacies_need_lines.sql`).
- Sales figures: a cancelled rule the sync cannot apply (`zeroHeader`) now makes the sales figures «داده در دسترس نیست», with a Data sync warning in production, instead of counting cancelled documents as active.
- Data quality: payable documents and vendor payments whose vendor is not in the vendor list are now flagged under «ارتباط‌های ناقص» (rules BR5 and BR6), as payable cheques already were; cancelled rows are excluded and no financial figure changes.
- Data quality examples: payables and payments now show their number, date and vendor; a vendor that is no longer in the vendor list shows its source key.

## [Unreleased] - Manager-laptop update from a link
### Added
- Settings → به‌روزرسانی برنامه: paste a Google Drive or HTTPS zip link (or use a zip already on the Desktop/Downloads) and run the existing `zharfa.ps1` updater via a `zharfa:` protocol, with no file server.
### Changed
- `zharfa.ps1 update-latest` also finds `zharfa-*.zip` on the Desktop and in Downloads, starts Docker Desktop if it is stopped, and `install-shortcut` registers the protocol.

## [Unreleased] - Zharfa Release 1, Phase 5: AI Reports, Saved Reports, and Excel Export
### Added
- Dynamic AI reports (F14): assistant returns a server-built Persian table and optional bar chart (inline SVG) for ranking and comparison purchasing questions; canonical top-10 products over the last six Jalali months matches live reports.
- Saved reports (F15): users can save any standard or generated report as a named query specification (not a row snapshot), list own reports, and reopen them on current synced data. Generated reports require `ai.query` on save and reopen. Cap of 50 saved reports per user with duplicate name overwrite confirmation.
- Excel export (F16): ClosedXML server-built `.xlsx` export for report tables and generated tables, with RTL sheet direction, Persian headers, metadata (period, filters, Jalali export time, last-sync, demo/real label, data quality notice), and 10,000-row cap with truncation warning. Admin does not hold export permission.
- Audit events (F10): `report.exported` on successful Excel exports; `saved_report.saved`, `saved_report.replaced`, `saved_report.opened`, and `saved_report.deleted` on saved report actions; access denied logged without result rows.
- Migration `db/migrations/0010_ai_reports_export.sql`: `saved_report` table with user ownership, unique name keys, kind checks, and JSON specifications.

## [Unreleased] - Zharfa Release 1, Phase 2: Vendor and Purchasing Reports
### Added
- Vendor directory and vendor profile for Managers and Admins: net purchases, last purchase date, search by vendor name or code, a 12-month trend, top products, returns and the documents of one vendor.
- Seven purchasing reports (by vendor, by product, by category, monthly trend, top products, returns, transaction history) with period and previous-period comparison, sorting, paging and the filters each report declares.
- Drill-down from any report row to its documents and their lines, and a vendor comparison of two to five vendors.
- Print view for each report, directory, profile and comparison, limited to 1,000 rows.
- Migration `db/migrations/0007_purchasing_reports.sql`: drug group master (`mabna.product_category`), vendor code, product drug group key, search keys, the `mabna.fn_purchase_lines` range base, and the extended sync fingerprint.
- Source map items 40–46 (vendor code, product drug group key, drug group master) as candidates for on-site verification, recorded in `specs/003-real-purchase-data/source-verification.md` and `specs/002-mabna-accounting-connector/onsite-checklist.md` §7.6.
- Synthetic three-year load generator fills the drug groups, vendor codes and product categories (`db/perf/purchasing-3y.sql`).
### Changed
- `mabna.fn_purchase_line_amounts` is now a wrapper over `mabna.fn_purchase_lines`; Phase 1 Overview figures are unchanged.
- Metric definitions for the reports are in `docs/metrics/purchasing.md` ("Reports").
- Reports never show payments, vendor balance, credit, price differences or profit.

## [Unreleased] - Zharfa Release 1, Phase 1: Real Purchase Data
### Changed
- `make up` / `deploy/zharfa.sh` / `deploy/zharfa.ps1` in demo mode start the Mabna simulator and include `docker-compose.purchasing-dev.yml`, so purchasing KPIs are not stuck as `source-item-unmapped` after a plain stack start.
### Added
- Install data mode `ZHARFA_DATA_MODE` (required, `production` or `demo`). Production shows real Mabna purchasing data only and hides the demo pages and the AI chat; demo labels all data as demonstration data.
- Purchasing Overview for Managers and Admins (`GET /api/overview/purchasing`): net, gross, returns and VAT for a Jalali month, comparison with the previous month, a 12-month trend, active vendors, and the top five vendors and products.
- Read-only purchasing sync from Mabna: a nightly incremental run, a Friday weekly full load, an Admin "sync now" and the Data sync page.
- `reconcile purchasing` command: compares each purchasing total with the same query on the source data; a mismatch blocks sign-off.
- Metric definitions in `docs/metrics/purchasing.md`.
### Changed
- Demo seeds apply in demo mode only. Production accounts come from `Bootstrap__*` on first start.
- Startup refuses an install whose stored data mode differs from `ZHARFA_DATA_MODE`.
- The real source map and allowlist stay outside git (`deploy/mabna-config/`, mounted read-only).

## [0.1.3] - 2026-11-04
### Added
- Link to the live Demo 1 instance (`https://demo.mosaddeghian.com/`) in the proposal's closing section, labeled as synthetic demonstration data

## [0.1.2] - 2026-11-03
### Changed
- Richer visual design for the Persian proposal HTML (hero, cards, timeline, callouts)

## [0.1.1] - 2026-11-03
### Added
- Printable RTL HTML version of the Persian proposal (`docs/پیشنهاد-ژرفا.html`)

## [0.1.0] - 2026-11-03
### Added
- Persian stakeholder proposal for Demo 1 (`docs/پیشنهاد-ژرفا.md`)
