# Quickstart and Validation Flows: Sales Returns and Header Tax (011)

**Feature**: `specs/011-sales-returns-and-tax` · **Model**: [data-model.md](data-model.md) ·
**Contracts**: [source-map.md](contracts/source-map.md), [api.md](contracts/api.md),
[cli-and-config.md](contracts/cli-and-config.md)

Tester/PR-walkthrough flows. All data is synthetic (`Sim*` names, demo mode) unless stated;
Flow 11 is the owner/orchestrator on-site step. Each flow states the exact commands and the
assertion that proves it. No real Mabna name, customer name, row or amount appears.

## 0. Prerequisites and setup

- Docker Desktop (Rosetta on Apple Silicon, ≥ 4 GB RAM for SQL Server), .NET 10 SDK, Node 20+.
- `deploy/.env` (gitignored) has `POSTGRES_PASSWORD`, `MABNA_SIM_SA_PASSWORD`,
  `MABNA_SIM_RO_PASSWORD`, `ZHARFA_DATA_MODE=demo`, `ConnectionStrings__Mabna`.
- The tracked example capture is the source of the simulator fixture; generated files stay
  gitignored. Regenerate the example simulator:

```bash
python3 deploy/mabna-sim/gen_schema.py deploy/mabna-sim/example/schema-capture.example.txt
python3 deploy/mabna-sim/gen_seed.py --capture deploy/mabna-sim/example/schema-capture.example.txt
```

- Merge the two example maps into the ONE generated map and concatenate the allowlists:

```bash
mkdir -p deploy/mabna-sim/generated
python3 - <<'EOF'
import json
p = json.load(open('deploy/mabna-sim/example/purchase-source-map.example.json'))
s = json.load(open('deploy/mabna-sim/example/sales-source-map.example.json'))
merged = dict(p)
merged.update({k: v for k, v in s.items() if k != 'entities'})
merged['entities'] = dict(p['entities'])
merged['entities'].update(s['entities'])
json.dump(merged, open('deploy/mabna-sim/generated/source-map.json', 'w'),
          ensure_ascii=False, indent=2)
EOF
cat deploy/mabna-sim/example/purchase-allowlist.example.txt \
    deploy/mabna-sim/example/sales-allowlist.example.txt \
    > deploy/mabna-sim/generated/allowlist.txt
cp deploy/mabna-sim/example/purchase-source-map.example.json deploy/mabna-sim/generated/purchase-only-map.json
cat deploy/mabna-sim/example/purchase-allowlist.example.txt > deploy/mabna-sim/generated/purchase-only-allowlist.txt
```

- Start the simulator and the demo stack (the dev override mounts
  `deploy/mabna-sim/generated/source-map.json` and `allowlist.txt`):

```bash
docker compose -f deploy/docker-compose.mabna-sim.yml down -v && \
  docker compose -f deploy/docker-compose.mabna-sim.yml up -d
docker compose -f deploy/docker-compose.yml -f deploy/docker-compose.purchasing-dev.yml up --build -d
curl -s --retry 60 --retry-delay 1 --retry-all-errors --fail localhost:8080/api/health     # ok, demoData true
```

Helpers:

```bash
login() { curl -s -c /tmp/z_$1 -H 'Content-Type: application/json' \
  -d "{\"username\":\"$1\",\"password\":\"$2\"}" localhost:8080/api/auth/login >/dev/null; }
login admin admin123; login manager manager123
A="-b /tmp/z_admin"; M="-b /tmp/z_manager"
psql_q() { docker compose -f deploy/docker-compose.yml exec -T db \
  psql -U zharfa -d zharfa -At -c "$1"; }
SIM_DB=$(sed -n '/^[[:space:]]*ConnectionStrings__Mabna=/{s/.*Database=\([^;"]*\).*/\1/p;}' deploy/.env | head -n 1 | tr -d '\r')
[ -n "$SIM_DB" ] || { echo "Database= not found in ConnectionStrings__Mabna in deploy/.env" >&2; exit 1; }
sim_q() { docker compose -f deploy/docker-compose.mabna-sim.yml --profile tools \
  run --rm -T sqlcmd -S mabna-sim -U sa -C -d "$SIM_DB" -Q "$1"; }
sync_now() {
  # A restarted api needs a moment; until then the web proxy answers 502 and no sync would start.
  for i in $(seq 1 60); do curl -sf localhost:8080/api/health >/dev/null && break; sleep 1; done
  job=$(curl -s -X POST $A localhost:8080/api/admin/sync/run | jq -r '.job.id')
  case "$job" in ""|null) echo "sync: not started"; return 1;; esac
  for i in $(seq 1 60); do
    s=$(curl -s $A localhost:8080/api/admin/sync/jobs/$job | jq -r '.status')
    [ "$s" = "succeeded" -o "$s" = "failed" ] && break; sleep 2
  done
  echo "sync: $s"
}
```

## Flow 0 — Validation suite (no DB, no network)

```bash
npm --prefix frontend install --no-audit --no-fund
npm --prefix frontend run build
PATH="$HOME/.dotnet:$PATH" DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 dotnet build backend/Zharfa.Api/Zharfa.Api.csproj
PATH="$HOME/.dotnet:$PATH" DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 dotnet build desktop/Zharfa.Desktop/Zharfa.Desktop.csproj
PATH="$HOME/.dotnet:$PATH" dotnet test backend/Zharfa.Api.Tests/Zharfa.Api.Tests.csproj
```

**Assertion**: every command exits 0; no new project/package; new suites cover validator,
mappers, availability, calculator/reconciliation, Overview contract, Data quality, migration
text/fingerprint (0015, resolved from the copied test-output file) and old-map loading, the
updated committed-record status assertion accepting `confirmed`/`corrected`/`unknown`, and the
named `Release1PurchasingPathTests`/`SyncFingerprintMigrationTests` Release 1 purchasing-path
regression cases; all prior Release 1/010 suites remain green.

## Flow 1 — Simulator and example map reproduce the verified shapes

```bash
sim_q "SELECT COUNT(*) FROM dbo.SimInvDocItem i JOIN dbo.SimInvDoc d ON d.SimDocYear=i.SimDocYear AND d.SimDocNo=i.SimDocNo AND d.SimDocSerial=i.SimDocSerial WHERE d.SimOpCode=23"
sim_q "SELECT COUNT(*) FROM dbo.SimInvDoc WHERE SimOpCode=23 AND (SimDocNumber IS NULL OR SimDocNumber=0 OR LTRIM(RTRIM(SimDocNumber))='')"
sim_q "SELECT COUNT(DISTINCT SimPharmacyType) FROM dbo.SimPharmacy"
sim_q "SELECT COUNT(*) FROM dbo.SimSalesItem WHERE SimLineAmount IS NULL AND SimQty IS NOT NULL"
sim_q "SELECT COUNT(*) FROM dbo.SimInvDoc r JOIN dbo.SimSalesDoc s ON r.SimDocYear=s.SimDocYear AND r.SimDocNo=s.SimDocNo AND r.SimDocSerial=s.SimDocSerial WHERE r.SimOpCode=23 AND s.SimDocKind=21"
python3 - <<'EOF'
import json, re
for f in ('deploy/mabna-sim/example/sales-source-map.example.json',
          'deploy/mabna-sim/example/schema-capture.example.txt'):
    text = open(f).read()
    for ident in re.findall(r'(?:dbo\.)?(Sim[A-Za-z0-9_]+)', text):
        assert ident.startswith('Sim'), ident
print('Sim-only identifiers: OK')
EOF
```

**Assertion**: shared line table holds return lines beside purchase lines (>0) and carries the
new sales-side `Sim*` columns (`SimLineId`, `SimProductId`, `SimLineDiscount`, `SimPrice`,
`SimPlaceholderPrice`, composite key columns) beside the unchanged purchase columns; not-final
returns exist in the source (>0); three customer types plus a blank/NULL-type master row;
NULL-price line present; a return's composite key equals an invoice's key; every identifier in
the committed sales example/map is `Sim*`; the example map maps `salesReturnLine` to
`dbo.SimInvDocItem` using only those `Sim*` columns with a two-column `multiply` (verified price,
not the placeholder column), `tax` on both headers, `customerTypes`, and no `salesLine.vat`;
the purchase example map/columns stay unchanged.

## Flow 2 — Release 1 purchasing figures identical before and after sales sync

```bash
cp deploy/mabna-sim/generated/purchase-only-map.json deploy/mabna-sim/generated/source-map.json
cp deploy/mabna-sim/generated/purchase-only-allowlist.txt deploy/mabna-sim/generated/allowlist.txt
# restart api after the allowlist change (the allowlist is read at startup only)
docker compose -f deploy/docker-compose.yml -f deploy/docker-compose.purchasing-dev.yml up -d --build api
sync_now
psql_q "select table_name,row_count,content_hash from mabna.fn_sync_fingerprint() where table_name in ('vendor','product','product_category','purchase_invoice','purchase_return','purchase_line') order by 1" > /tmp/r1_fp_before
psql_q "select 'payable_document' as table_name, count(*), md5(coalesce(string_agg(concat_ws('|', source_key, vendor_source_key, doc_date::text, doc_number, remaining_amount::text, cancelled::text), E'\n' order by source_key), '')) from mabna.payable_document
union all select 'payable_cheque', count(*), md5(coalesce(string_agg(concat_ws('|', source_key, vendor_source_key, issue_date::text, reference, instrument_type, state, amount::text, remaining_amount::text, cleared_at::text, cancelled::text), E'\n' order by source_key), '')) from mabna.payable_cheque
union all select 'vendor_payment', count(*), md5(coalesce(string_agg(concat_ws('|', source_key, vendor_source_key, paid_at::text, reference, instrument_type, amount::text, instrument_source_key, cancelled::text), E'\n' order by source_key), '')) from mabna.vendor_payment
union all select 'payment_allocation', count(*), md5(coalesce(string_agg(concat_ws('|', source_key, instrument_source_key, vendor_source_key, amount::text), E'\n' order by source_key), '')) from mabna.payment_allocation order by 1" > /tmp/r1_fin_before
psql_q "select count(*) from mabna.purchase_line" > /tmp/r1_lines_before
curl -s $M "localhost:8080/api/overview/purchasing?month=1405-07" \
  | jq 'del(.sales, .lastSuccessfulSync) | {month,monthLabel,dataLabel,currency,currencyLabel,discountBasis,totals,comparison,trend,activeVendors,topVendors,topProducts,unavailable}' > /tmp/r1_overview_before
docker compose -f deploy/docker-compose.yml run --rm api reconcile purchasing --month 1405-07 > /tmp/r1_rec_before; echo "purchasing reconcile before: $?"

# now restore the merged map (purchase + new sales contract) and sync again
python3 - <<'EOF'
import json
p = json.load(open('deploy/mabna-sim/example/purchase-source-map.example.json'))
s = json.load(open('deploy/mabna-sim/example/sales-source-map.example.json'))
merged = dict(p); merged.update({k: v for k, v in s.items() if k != 'entities'})
merged['entities'] = dict(p['entities']); merged['entities'].update(s['entities'])
json.dump(merged, open('deploy/mabna-sim/generated/source-map.json', 'w'), ensure_ascii=False, indent=2)
EOF
cat deploy/mabna-sim/example/purchase-allowlist.example.txt deploy/mabna-sim/example/sales-allowlist.example.txt > deploy/mabna-sim/generated/allowlist.txt
# restart api after the allowlist change (the allowlist is read at startup only)
docker compose -f deploy/docker-compose.yml -f deploy/docker-compose.purchasing-dev.yml up -d --build api
sync_now
psql_q "select table_name,row_count,content_hash from mabna.fn_sync_fingerprint() where table_name in ('vendor','product','product_category','purchase_invoice','purchase_return','purchase_line') order by 1" > /tmp/r1_fp_after
psql_q "select 'payable_document' as table_name, count(*), md5(coalesce(string_agg(concat_ws('|', source_key, vendor_source_key, doc_date::text, doc_number, remaining_amount::text, cancelled::text), E'\n' order by source_key), '')) from mabna.payable_document
union all select 'payable_cheque', count(*), md5(coalesce(string_agg(concat_ws('|', source_key, vendor_source_key, issue_date::text, reference, instrument_type, state, amount::text, remaining_amount::text, cleared_at::text, cancelled::text), E'\n' order by source_key), '')) from mabna.payable_cheque
union all select 'vendor_payment', count(*), md5(coalesce(string_agg(concat_ws('|', source_key, vendor_source_key, paid_at::text, reference, instrument_type, amount::text, instrument_source_key, cancelled::text), E'\n' order by source_key), '')) from mabna.vendor_payment
union all select 'payment_allocation', count(*), md5(coalesce(string_agg(concat_ws('|', source_key, instrument_source_key, vendor_source_key, amount::text), E'\n' order by source_key), '')) from mabna.payment_allocation order by 1" > /tmp/r1_fin_after
psql_q "select count(*) from mabna.purchase_line" > /tmp/r1_lines_after
curl -s $M "localhost:8080/api/overview/purchasing?month=1405-07" \
  | jq 'del(.sales, .lastSuccessfulSync) | {month,monthLabel,dataLabel,currency,currencyLabel,discountBasis,totals,comparison,trend,activeVendors,topVendors,topProducts,unavailable}' > /tmp/r1_overview_after
docker compose -f deploy/docker-compose.yml run --rm api reconcile purchasing --month 1405-07 > /tmp/r1_rec_after; echo "purchasing reconcile after: $?"
diff /tmp/r1_fp_before /tmp/r1_fp_after && diff /tmp/r1_fin_before /tmp/r1_fin_after \
  && diff /tmp/r1_lines_before /tmp/r1_lines_after \
  && diff /tmp/r1_overview_before /tmp/r1_overview_after && diff /tmp/r1_rec_before /tmp/r1_rec_after
```

**Assertion**: the sync with the merged map succeeds; the Release 1 fingerprint snapshot, the
separate payable/cheque/payment/allocation table snapshot, stored `purchase_line` count,
purchasing Overview payload and `reconcile purchasing` output are byte-identical before and after;
exit 0 for `reconcile purchasing` in both runs. (Only the
per-type sync log's read counter for the shared line table may include the skipped return rows,
as a `non-purchase-document` note, not a reject.) The named automated companion
`backend/Zharfa.Api.Tests/Purchasing/Release1PurchasingPathTests.cs` plus named
`SyncFingerprintMigrationTests` cases (T038, run in Flow 0) asserts the same invariants without
docker: `purchaseLine` sync skips return lines without rejects and purchase
mapping/fingerprint/Overview/reconcile are unchanged.

## Flow 3 — Return lines from the shared table, collision-safe attachment

```bash
sync_now
psql_q "select d.doc_type, count(*) from mabna.sales_line l join mabna.sales_document d on d.document_id=l.document_id group by 1"
psql_q "select d.doc_type, count(*) from mabna.sales_return_line l join mabna.sales_document d on d.document_id=l.document_id group by 1"
psql_q "select count(*) from mabna.sales_document i join mabna.sales_document r on i.source_key=r.source_key and i.doc_type='invoice' and r.doc_type='return' where exists (select 1 from mabna.sales_line l where l.document_id=i.document_id) and exists (select 1 from mabna.sales_return_line rl where rl.document_id=r.document_id)"
psql_q "select count(*) from mabna.sales_document where doc_type='return' and (doc_number is null or btrim(doc_number) in ('','0'))"
psql_q "select count(*) from mabna.sales_document where doc_type='return' and representative_source_key is not null"
psql_q "select count(*) from mabna.sales_document where doc_type='return'"
psql_q "select table_logical, rows_read, rows_inserted, rows_rejected, message from sync_log where sync_job_id=(select max(id) from sync_job) and table_logical in ('sales_line','sales_return_line')"
docker compose -f deploy/docker-compose.yml run --rm api reconcile sales --month 1404-01; echo "exit=$?"
```

**Assertion**: `sales_line` rows belong to `invoice` headers only (`return` count 0) and
`sales_return_line` rows belong to `return` headers only (`invoice` count 0); the collided key has
both an invoice line and a return line attached to their own header (count ≥ 1); 0 not-final
returns in the copy; 0 return representatives; unusual-type and no-original-invoice returns are
present in the return count; `sales_return_line` has `rows_rejected = 0` and a
`non-return-document` note (not a reject) for foreign lines; `reconcile sales --month 1404-01`
exits 0 with all five metrics `pass`.

### Forced sync failure keeps the previous sales data (US1 AC7)

Snapshot the sales tables, per-table signatures, sales Overview and Data-quality issues, force a
dev-only sync failure after a few tables, then prove nothing changed and restart without the knob
(Development + demo override only, `Sync__FaultInjection__FailAfterTables`):

```bash
psql_q "select 'sales_document' as table_name, count(*), md5(coalesce(string_agg(t::text, E'\n' order by t::text), '')) from mabna.sales_document t
union all select 'sales_line', count(*), md5(coalesce(string_agg(t::text, E'\n' order by t::text), '')) from mabna.sales_line t
union all select 'sales_return_line', count(*), md5(coalesce(string_agg(t::text, E'\n' order by t::text), '')) from mabna.sales_return_line t
union all select 'pharmacy', count(*), md5(coalesce(string_agg(t::text, E'\n' order by t::text), '')) from mabna.pharmacy t
union all select 'sales_representative', count(*), md5(coalesce(string_agg(t::text, E'\n' order by t::text), '')) from mabna.sales_representative t
union all select 'receivable_document', count(*), md5(coalesce(string_agg(t::text, E'\n' order by t::text), '')) from mabna.receivable_document t
union all select 'receivable_cheque', count(*), md5(coalesce(string_agg(t::text, E'\n' order by t::text), '')) from mabna.receivable_cheque t order by 1" > /tmp/sales_tables_before
psql_q "select format, signatures::text from mabna.sales_copy_format" > /tmp/sales_signatures_before
psql_q "select issue_type, record_kind, record_ref, field from data_quality_issue order by 1,2,3,4" > /tmp/sales_dq_before
curl -s $M "localhost:8080/api/overview/purchasing?month=1404-01" | jq -S '.sales' > /tmp/sales_overview_before
Sync__FaultInjection__FailAfterTables=3 docker compose -f deploy/docker-compose.yml -f deploy/docker-compose.purchasing-dev.yml up -d api
sync_now
psql_q "select status, error_message from sync_job order by id desc limit 1"
psql_q "select 'sales_document' as table_name, count(*), md5(coalesce(string_agg(t::text, E'\n' order by t::text), '')) from mabna.sales_document t
union all select 'sales_line', count(*), md5(coalesce(string_agg(t::text, E'\n' order by t::text), '')) from mabna.sales_line t
union all select 'sales_return_line', count(*), md5(coalesce(string_agg(t::text, E'\n' order by t::text), '')) from mabna.sales_return_line t
union all select 'pharmacy', count(*), md5(coalesce(string_agg(t::text, E'\n' order by t::text), '')) from mabna.pharmacy t
union all select 'sales_representative', count(*), md5(coalesce(string_agg(t::text, E'\n' order by t::text), '')) from mabna.sales_representative t
union all select 'receivable_document', count(*), md5(coalesce(string_agg(t::text, E'\n' order by t::text), '')) from mabna.receivable_document t
union all select 'receivable_cheque', count(*), md5(coalesce(string_agg(t::text, E'\n' order by t::text), '')) from mabna.receivable_cheque t order by 1" > /tmp/sales_tables_after
psql_q "select format, signatures::text from mabna.sales_copy_format" > /tmp/sales_signatures_after
psql_q "select issue_type, record_kind, record_ref, field from data_quality_issue order by 1,2,3,4" > /tmp/sales_dq_after
curl -s $M "localhost:8080/api/overview/purchasing?month=1404-01" | jq -S '.sales' > /tmp/sales_overview_after
diff /tmp/sales_tables_before /tmp/sales_tables_after && diff /tmp/sales_signatures_before /tmp/sales_signatures_after \
  && diff /tmp/sales_dq_before /tmp/sales_dq_after && diff /tmp/sales_overview_before /tmp/sales_overview_after
# restart without the dev fault knob so later flows run normally
docker compose -f deploy/docker-compose.yml -f deploy/docker-compose.purchasing-dev.yml up -d --build api
curl -s --retry 60 --retry-delay 1 --retry-all-errors --fail localhost:8080/api/health
```

**Expected result**: `sync_now` prints `sync: failed` and the newest `sync_job` status is
`failed`; every `diff` exits 0 — all previous sales data (including `sales_line` and
`sales_return_line` counts/content), the `sales_copy_format` format/signatures, the previous
Data-quality issues and the sales Overview payload stay unchanged with no partial changes; after
the restart without `Sync__FaultInjection__FailAfterTables` the API health check is ok.

## Flow 4 — Header tax drives VAT and the with-tax total

```bash
docker compose -f deploy/docker-compose.yml run --rm api reconcile sales --month 1404-01; echo "no filter exit=$?"
docker compose -f deploy/docker-compose.yml run --rm api reconcile sales --month 1404-01 --pharmacy 1; echo "pharmacy exit=$?"
docker compose -f deploy/docker-compose.yml run --rm api reconcile sales --month 1404-01 --product 501; echo "product exit=$?"
psql_q "select jalali_month, metric, filter_kind, outcome from reconciliation_run where jalali_month='1404-01' order by id desc limit 12"
psql_q "select gross, returns, net, discounts, vat_invoice, vat_return, vat, with_tax from mabna.fn_sales_totals(1404::smallint,1::smallint,null,null,'lineAndDocument')"
psql_q "select (select coalesce(sum(tax_amount),0) from mabna.sales_document where not cancelled and doc_type='invoice' and jalali_year=1404 and jalali_month=1) - (select coalesce(sum(tax_amount),0) from mabna.sales_document where not cancelled and doc_type='return' and jalali_year=1404 and jalali_month=1)"
curl -s $M "localhost:8080/api/overview/purchasing?month=1404-01" | jq '.sales | {totals, unavailable}'
```

**Assertion**: no-filter and `--pharmacy` runs exit 0 with `net`,`gross`,`returns`,
`discounts`,`vat` all `pass`; `fn_sales_totals.vat` equals the direct header-tax difference
(invoice tax − return tax) and `with_tax = net + vat`; `--product` exits 1, records `vat`
`unavailable` (the other four not unavailable) and its JSON outcome is not `pass`; Overview
`totals.withTax` equals `net + vat` and `vat` is present (not unavailable).

Tax-unverified path (demo map is re-read per request; back up and restore):

```bash
cp deploy/mabna-sim/generated/source-map.json /tmp/source-map.new.json
jq '.entities.salesInvoice.tax.status="unknown"' /tmp/source-map.new.json > deploy/mabna-sim/generated/source-map.json
curl -s $M "localhost:8080/api/overview/purchasing?month=1404-01" | jq '.sales | {totals, unavailable}'
cp /tmp/source-map.new.json deploy/mabna-sim/generated/source-map.json
```

**Assertion**: with `salesInvoice.tax` unusable, `totals.net/gross/returns/discounts` still
show values; `totals.vat`, `vatInvoice`, `vatReturn`, `withTax` are `null` with
`source-item-unverified` entries; restoring the map restores them. A zero-tax month shows VAT
`0.0000` and `withTax = net` (unit test + simulator assertion via `fn_sales_totals` where no
tax is seeded).

## Flow 5 — NULL-price sales lines: zero amount, flagged, not rejected

```bash
psql_q "select count(*) from mabna.sales_line where price_was_null"
psql_q "select count(*) from mabna.sales_line where price_was_null and gross_amount=0 and quantity is not null"
curl -s $A localhost:8080/api/admin/data-quality \
  | jq '.issueTypes[] | select(.type=="sales-line-null-price") | {count, examples, affectedReports}'
psql_q "select rows_inserted, rows_rejected from sync_log where sync_job_id=(select max(id) from sync_job) and table_logical='sales_line'"
psql_q "select metric, system_total, source_total, outcome from reconciliation_run where jalali_month='1404-01' and metric in ('net','gross') order by id desc limit 4"
```

**Assertion**: NULL-price lines are stored with quantity and `gross_amount = 0`
(`price_was_null` count equals the seeded count, ≥1); they are not rejected (`rows_rejected`
only reflects any deliberately seeded bad rows, zero for NULL price); Data quality lists
`sales-line-null-price` with exact count, ≥1 example (document number, Jalali date,
pharmacy/product where available, `price` field) and affected report `overview-sales`; a
reconcile run over a month containing the line still passes (zero contribution matches the
source side). Unit suites prove NULL quantity with valid price keeps today's behavior (stored
quantity NULL) and NULL product still `sales-line-unknown-product`; the explicit simulator step
below proves a NULL-price return line is rejected as `amount-invalid` and is not imported as
zero.

### NULL-price return line is rejected and not imported as zero (US5 AC4)

Temporarily set one seeded final return line's verified price column (`SimPrice`) to NULL in the
simulator inventory-line table, sync, observe the strict reject, then restore the original value
and resync so the baseline returns:

```bash
psql_q "select table_name,row_count,content_hash from mabna.fn_sync_fingerprint() where table_name in ('sales_invoice','sales_return','sales_line','sales_return_line') order by 1" > /tmp/fp_seed_baseline
sim_q "SELECT SimLineId, SimPrice FROM dbo.SimInvDocItem WHERE SimLineId = 801"
orig=$(docker compose -f deploy/docker-compose.mabna-sim.yml --profile tools run --rm -T sqlcmd \
  -S mabna-sim -U sa -C -d "$SIM_DB" -h -1 -W -Q "SET NOCOUNT ON; SELECT CONVERT(varchar(40), SimPrice) FROM dbo.SimInvDocItem WHERE SimLineId = 801" \
  | tr -d '\r' | sed '/^[[:space:]]*$/d' | tail -n 1)
echo "saved SimPrice=$orig"
null_changed=$(docker compose -f deploy/docker-compose.mabna-sim.yml --profile tools run --rm -T sqlcmd \
  -S mabna-sim -U sa -C -d "$SIM_DB" -h -1 -W \
  -Q "SET NOCOUNT ON; UPDATE dbo.SimInvDocItem SET SimPrice = NULL WHERE SimLineId = 801; SELECT @@ROWCOUNT" \
  | tr -d '\r' | sed '/^[[:space:]]*$/d' | tail -n 1)
echo "SimPrice NULL update changed rows=$null_changed"
[ "$null_changed" = "1" ] || { echo "expected UPDATE to change 1 row, got $null_changed"; exit 1; }
# default Sync__MaxRejectedRows=0: the run fails and keeps the previous copy (the line is not imported as zero)
sync_now
psql_q "select status, error_message from sync_job order by id desc limit 1"
psql_q "select source_key, quantity, gross_amount from mabna.sales_return_line where source_key='801'"
# raise the reject limit temporarily to observe the reject and the skipped zero import
Sync__MaxRejectedRows=1 docker compose -f deploy/docker-compose.yml -f deploy/docker-compose.purchasing-dev.yml up -d api
sync_now
psql_q "select rows_rejected, message from sync_log where sync_job_id=(select max(id) from sync_job) and table_logical='sales_return_line'"
psql_q "select count(*) from mabna.sales_return_line where source_key='801'"
psql_q "select count(*) from mabna.sales_return_line where source_key='801' and gross_amount=0"
# restore the simulator row and the default api configuration, then resync to baseline
restore_changed=$(docker compose -f deploy/docker-compose.mabna-sim.yml --profile tools run --rm -T sqlcmd \
  -S mabna-sim -U sa -C -d "$SIM_DB" -h -1 -W \
  -Q "SET NOCOUNT ON; UPDATE dbo.SimInvDocItem SET SimPrice = $orig WHERE SimLineId = 801; SELECT @@ROWCOUNT" \
  | tr -d '\r' | sed '/^[[:space:]]*$/d' | tail -n 1)
echo "SimPrice restore changed rows=$restore_changed"
[ "$restore_changed" = "1" ] || { echo "expected UPDATE to change 1 row, got $restore_changed"; exit 1; }
docker compose -f deploy/docker-compose.yml -f deploy/docker-compose.purchasing-dev.yml up -d --build api
sync_now
psql_q "select source_key, quantity, gross_amount from mabna.sales_return_line where source_key='801'"
psql_q "select table_name,row_count,content_hash from mabna.fn_sync_fingerprint() where table_name in ('sales_invoice','sales_return','sales_line','sales_return_line') order by 1" > /tmp/fp_seed_restored
diff /tmp/fp_seed_baseline /tmp/fp_seed_restored
```

**Expected result**: the `UPDATE ... WHERE SimLineId = 801` changed exactly 1 row
(`changed rows=1`); with `SimPrice = NULL` on line 801, the default `Sync__MaxRejectedRows=0`
run ends `failed` and keeps the previous sales copy (line 801 still has its original quantity and
non-zero `gross_amount`); with the temporary `Sync__MaxRejectedRows=1` the run succeeds (or
records the reject in `sync_log`) with `rows_rejected = 1` and message containing
`rejected:amount-invalid=1`, line `source_key='801'` is absent from `mabna.sales_return_line`
and no zero-amount return line is imported for it (`count(*) where source_key='801' and
gross_amount=0` is 0); after restoring the original `SimPrice` and default API configuration and
resyncing, line 801 returns with its baseline quantity and gross amount and the fingerprint
`diff` is empty — seeded totals return to baseline.

## Flow 6 — Customer type: pharmacies vs staff/other

```bash
psql_q "select mabna.fn_active_pharmacies(1404::smallint,1::smallint,array['SimKindPharmacy']::text[])"
psql_q "select key, name_fa, net from mabna.fn_top_sales_pharmacies(1404::smallint,1::smallint,5,'lineAndDocument',array['SimKindPharmacy']::text[])"
psql_q "select mabna.fn_non_pharmacy_net_sales(1404::smallint,1::smallint,'lineAndDocument',array['SimKindPharmacy']::text[])"
psql_q "select p.source_key, p.type_value from mabna.pharmacy p order by 1"
curl -s $M "localhost:8080/api/overview/purchasing?month=1404-01" \
  | jq '.sales | {activePharmacies, topPharmacies, nonPharmacyNet, totals, unavailable}'
psql_q "select coalesce(sum(case when d.doc_type='invoice' then a.line_amount else -a.line_amount end),0) from mabna.fn_sales_lines(14040101::int,14040131::int,'lineAndDocument') a join mabna.sales_document d on d.document_id=a.document_id join mabna.pharmacy p on p.pharmacy_id=d.pharmacy_id where p.type_value in ('SimKindOther','SimKindStaff')"
```

**Assertion**: active pharmacies equals the pharmacy-kind count only (excludes
`SimKindOther`/`SimKindStaff` customers and any missing-master or blank/NULL-type key); top
pharmacies contain no non-pharmacy customer, even though the unfiltered all-kinds ranking would
place one in the top 5 (verify by grouping `fn_sales_lines` by pharmacy without the type
filter); company totals (`net`, `gross`, `returns`, `discounts`, `vat`, `withTax`) include every
kind, including the blank/NULL-type and missing-master rows; the Overview `nonPharmacyNet`
equals the direct sum over every non-blank customer type value not in `pharmacyValues`
(`SimKindOther`, `SimKindStaff`) and excludes blank/NULL-type and missing-master rows;
Data quality still flags the missing-master pharmacy key under
`sales-document-unknown-pharmacy`.

## Flow 7 — Old copy after migration is stale, never wrong; next sync refreshes fully

```bash
# Simulate a pre-0015 copy: move a return line into sales_line, clear header tax, mark format 1.
psql_q "with moved as (delete from mabna.sales_return_line returning *) insert into mabna.sales_line (document_id, source_key, product_source_key, quantity, gross_amount, line_discount, vat_amount) select document_id, source_key, product_source_key, quantity, gross_amount, line_discount, 999 from moved"
psql_q "update mabna.sales_document set tax_amount = null; update mabna.sales_copy_format set format = 1"
curl -s $M "localhost:8080/api/overview/purchasing?month=1404-01" | jq '.sales | {totals, unavailable}'
docker compose -f deploy/docker-compose.yml run --rm api reconcile sales --month 1404-01; echo "stale exit=$?"
psql_q "select metric, outcome from reconciliation_run where jalali_month='1404-01' order by id desc limit 5"

sync_now
psql_q "select format from mabna.sales_copy_format"
psql_q "select count(*) from mabna.sales_line l join mabna.sales_document d on d.document_id=l.document_id where d.doc_type='return'"
psql_q "select count(*) from mabna.sales_return_line"
psql_q "select count(*) from mabna.sales_document where tax_amount is null"
psql_q "select table_name,row_count,content_hash from mabna.fn_sync_fingerprint() order by 1" > /tmp/fp_after_upgrade
docker compose -f deploy/docker-compose.yml run --rm api reconcile sales --month 1404-01; echo "fresh exit=$?"

# fingerprint parity: forcing a full sync yields the same fingerprint
psql_q "update mabna.sales_copy_format set format = 1"
sync_now
psql_q "select table_name,row_count,content_hash from mabna.fn_sync_fingerprint() order by 1" > /tmp/fp_forced_full
diff /tmp/fp_after_upgrade /tmp/fp_forced_full
```

**Assertion**: before the sync (stale copy), a usable confirmed map's sales figures are `null`
with reason `resync-required` (map reasons win; a partial/unusable item keeps its own reason), and
`reconcile sales` exits 1 with all five metrics `unavailable` — never net without returns or a
zero tax. After Sync now, `format = 2`, no return-doc rows in `sales_line`, `sales_return_line`
is repopulated, no current sales header has NULL tax, the signatures match and nothing is forced
(including `vat` and `withTax`), `reconcile sales` exits 0, and the fingerprint after upgrade
equals the forced-full fingerprint.

## Flow 8 — Old maps still load (Release 1-only and 010-style)

```bash
PATH="$HOME/.dotnet:$PATH" dotnet test \
  backend/Zharfa.Api.Tests/Zharfa.Api.Tests.csproj --filter "FullyQualifiedName~SourceMap|FullyQualifiedName~SalesMapping"
# 010-style map: remove new items, keep salesLine.vat, sync still succeeds, figures unavailable (not wrong)
cp deploy/mabna-sim/generated/source-map.json /tmp/source-map.new.json
jq 'del(.entities.salesReturnLine, .customerTypes)
    | .entities.salesInvoice.tax = {"column": null, "status": "unknown"}
    | .entities.salesReturn.tax = {"column": null, "status": "unknown"}
    | .entities.salesLine.vat = {"column": "SimVat", "status": "candidate"}' \
  /tmp/source-map.new.json > deploy/mabna-sim/generated/source-map.json
sync_now
curl -s $M "localhost:8080/api/overview/purchasing?month=1404-01" | jq '.sales | {totals, activePharmacies, topPharmacies, unavailable}'
cp /tmp/source-map.new.json deploy/mabna-sim/generated/source-map.json
sync_now
```

**Assertion**: unit suites show a Release 1-only map and a 010-style map with `salesLine.vat`
load and validate; the 010-style sync succeeds, but `net/gross/returns/discounts` are `null`
with `source-item-unmapped` (missing `salesReturnLine`) and `vat/withTax` are `null`
(`tax` unusable) — no net sales without returns and no line-level VAT figure; restoring the
new map restores the figures.

## Flow 9 — Data sync, Data quality and Overview UI

```bash
curl -s $A localhost:8080/api/admin/sync/jobs \
  | jq '.jobs[0].tables[] | select(.table=="sales_line" or .table=="sales_return_line")'
curl -s $A localhost:8080/api/admin/data-quality | jq '.issueTypes | map({type, count})'
curl -s -o /dev/null -w '%{http_code}\n' $M localhost:8080/api/admin/data-quality   # 403
curl -s $M "localhost:8080/api/overview/purchasing?month=1404-01" | jq '.sales'
```

**Assertion**: Data sync job shows separate counts for `sales_line` and `sales_return_line`;
Data quality lists the existing 11 types with their ids/labels/scope (only
`sales-line-unknown-product` also covers return lines, so its count includes the seeded
return line without a product) plus `sales-line-null-price` (12 total)
(Admin only; Manager 403); the explicit Flow 3 forced-failure step proves a failed sync leaves
all previous sales data, signatures and Data-quality issues unchanged, and the explicit Flow 5
simulator step proves a NULL-price return line is rejected as `amount-invalid` and not
imported as zero. Manager UI (browser, RTL Persian):
Overview sales section shows net sales without tax and a separate clearly labelled with-tax
card (not labelled net sales), VAT card with invoice/return split, one short non-pharmacy
share line with an amount or reason, active pharmacies and top pharmacies obey the type rule,
new reason `resync-required` renders in Persian, all figures use Persian digits/Rial/Jalali;
every purchasing card/trend/top-list matches the Flow 2 snapshot; calendar/month change
refetches.

## Flow 10 — Documentation, record, workflow, leak check

```bash
grep -n "Hermes\|Kanban" AGENTS.md || echo "no Hermes/Kanban"
sed -n '/^## Workflow/,/^## /p' AGENTS.md | head -8
grep -n "کل ارزش افزوده\|line VAT\|every customer\|همه مشتری\|هر مشتری" docs/metrics/sales.md || echo "superseded statements absent"
git diff origin/master...HEAD -- zharfa-prd.phases.md                 # empty: Phase 8 **Spec:** unchanged
git diff --stat origin/master...HEAD -- specs/010-real-sales-data/spec.md specs/010-real-sales-data/plan.md specs/010-real-sales-data/tasks.md
grep -n "T063" specs/010-real-sales-data/tasks.md                    # sales part done, vendor-balance/§7.7/§7.8 open
grep -n "| 39 \|| 62 \|header tax\|customer type\|return line" specs/010-real-sales-data/source-verification.md | head
git status --short                                                   # no generated/ files, no real map
```

**Assertion**: `AGENTS.md` Workflow's first two bullets state development happens in Claude
Code and mention neither Hermes nor Kanban; `docs/metrics/sales.md` states the confirmed rules
(net sales without tax, header tax, with-tax total, return lines from their own source,
customer-type rule, lineAndDocument, return month, cancelled rule `none`, shared product
master, Rial, post-invoice discount, product-filter VAT limitation) with no superseded
statement; `source-verification.md` marks every sales logical item `confirmed`/`corrected`/
`unknown` with accounting's answers (logical names only), keeps the receivable roles
corrected/unusable/unknown, and the on-site real-month row pending; T063 shows the sales part
done and the vendor-balance part open; only those two 010 deliverables changed; the
source-verification record includes corrected cheque semantics for Phase 12; leak check of
**added lines only** (new files and added/modified diff lines) finds zero newly added real
Mabna names, customer names, rows or amounts — existing occurrences covered by the
`specs/010-real-sales-data/source-verification.md` leak-check baseline exception in pre-existing
baseline files are excluded and not copied into added lines; `git status` shows no generated or
real map file. Finally rerun Flow 0 validation commands — all exit 0.

## Flow 11 — On-site real-month verification (owner/orchestrator, not a worker)

Production-mode install with the owner-approved (`confirmed`/`corrected`) map; run
`reconcile sales --month YYYY-MM --pharmacy <key>` (and no filter) against live Mabna; compare
with Mabna's own 1405/01-09 export (includes tax; 1–2 Rial rounding permitted on the with-tax
figure). Record only pass/fail in `specs/010-real-sales-data/source-verification.md`; never
record amounts, rows or real names. A mismatch or unavailable metric blocks sign-off. Live map
statuses stay `candidate` until the owner approves them.
