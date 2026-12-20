-- 0013_sales_kpis.sql — Sales metric functions, fingerprint extension, reconciliation and
-- data-quality support (Release 2, Phase 8). Forward-only, idempotent (CREATE OR REPLACE,
-- IF NOT EXISTS, guarded constraint swaps). Requires 0012_real_sales_sync.sql. Does not edit
-- 0001–0012: no Release 1 table, function, figure or permission changes.
-- Spec: specs/010-real-sales-data/data-model.md §3–§6; definitions in docs/metrics/sales.md.

-- ============================================================================
-- 1. mabna.fn_sales_lines(): the sales range base (data-model.md §3). One row per line of every
--    non-cancelled sales document whose Jalali day key lies in [p_from_key, p_to_key] (yyyymmdd).
--    Line amount = gross_amount − line_discount, minus the line's share of the header discount
--    under basis 'lineAndDocument': exact-share allocation in integer units of 0.0001 (round half
--    away from zero), remainder to the largest line, ties to the lowest line key (COLLATE "C"),
--    partitioned over all lines of the document (a document is wholly inside the range or outside).
--    The allocation rules are implemented independently in
--    backend/Zharfa.Api/Purchasing/DiscountAllocator.cs; the reconciliation compares the two.
--    sign = +1 invoices, −1 returns. STABLE, read-only, SECURITY INVOKER.
-- ============================================================================
CREATE OR REPLACE FUNCTION mabna.fn_sales_lines(
    p_from_key int,
    p_to_key int,
    p_basis text DEFAULT 'line')
RETURNS TABLE (
    doc_type text,
    document_id bigint,
    line_id bigint,
    jalali_year smallint,
    jalali_month smallint,
    jalali_key integer,
    pharmacy_id bigint,
    pharmacy_source_key text,
    product_id bigint,
    product_source_key text,
    quantity numeric,
    gross_amount numeric,
    line_discount numeric,
    doc_discount_share numeric,
    discount_amount numeric,
    line_amount numeric,
    vat_amount numeric,
    sign integer)
LANGUAGE sql
STABLE
SECURITY INVOKER
AS $$
    WITH lines_all AS (
        SELECT d.document_id,
               d.doc_type,
               d.jalali_year,
               d.jalali_month,
               (d.jalali_year * 10000 + d.jalali_month * 100 + d.jalali_day) AS jalali_key,
               d.pharmacy_id,
               d.pharmacy_source_key,
               l.line_id,
               l.source_key AS line_key,
               l.product_id,
               l.product_source_key,
               l.quantity,
               l.gross_amount,
               l.line_discount,
               l.vat_amount,
               ((l.gross_amount - l.line_discount) * 10000)::numeric AS amount_units,
               (d.doc_discount * 10000)::numeric AS discount_units
        FROM mabna.sales_document d
        JOIN mabna.sales_line l ON l.document_id = d.document_id
        WHERE NOT d.cancelled
          AND (d.jalali_year * 10000 + d.jalali_month * 100 + d.jalali_day) BETWEEN p_from_key AND p_to_key
    ),
    ranked AS (
        SELECT la.*,
               sum(la.amount_units) OVER (PARTITION BY la.document_id) AS doc_units,
               row_number() OVER (PARTITION BY la.document_id
                                  ORDER BY la.amount_units DESC, la.line_key COLLATE "C") AS line_rank
        FROM lines_all la
    ),
    raw_shares AS (
        SELECT r.*,
               CASE WHEN p_basis = 'lineAndDocument' AND r.discount_units <> 0 AND r.doc_units <> 0
                    THEN sign(r.discount_units * r.amount_units) * sign(r.doc_units)
                         * div(2 * abs(r.discount_units * r.amount_units) + abs(r.doc_units),
                               2 * abs(r.doc_units))
                    ELSE 0 END AS raw_units
        FROM ranked r
    ),
    shares AS (
        SELECT w.*,
               CASE WHEN p_basis = 'lineAndDocument'
                    THEN w.raw_units
                         + CASE WHEN w.line_rank = 1
                                THEN w.discount_units - sum(w.raw_units) OVER (PARTITION BY w.document_id)
                                ELSE 0 END
                    ELSE 0 END AS share_units
        FROM raw_shares w
    )
    SELECT s.doc_type,
           s.document_id,
           s.line_id,
           s.jalali_year,
           s.jalali_month,
           s.jalali_key,
           s.pharmacy_id,
           s.pharmacy_source_key,
           s.product_id,
           s.product_source_key,
           s.quantity,
           s.gross_amount,
           s.line_discount,
           (s.share_units / 10000)::numeric(24,4),
           (s.line_discount + s.share_units / 10000)::numeric(24,4),
           ((s.amount_units - s.share_units) / 10000)::numeric(24,4),
           s.vat_amount,
           CASE WHEN s.doc_type = 'return' THEN -1 ELSE 1 END
    FROM shares s
$$;

-- ============================================================================
-- 2. mabna.fn_sales_totals(): one definition per metric (docs/metrics/sales.md, data-model.md §3).
--      gross    = Σ line amount of non-cancelled sales invoices (after the basis, excl. VAT);
--      returns  = Σ line amount of non-cancelled sales returns (positive figure);
--      net      = gross − returns (may be negative, shown as is);
--      discounts= Σ (line discount + document-discount share) of invoices and returns;
--      vat_invoice / vat_return / vat = Σ VAT of invoices / returns / the difference.
--    No pre-discount field is returned and none is displayed. A needed pre-discount figure
--    is computed server-side and is invoice-only: invoice gross before discounts plus invoice
--    line and document discounts (return discounts never enter it). It is never derived as
--    gross + discounts — that sum adds return discounts to an invoice-only gross.
--    The pharmacy filter selects whole documents (header pharmacy_source_key); the product
--    filter applies to lines after the document-discount allocation. Month day keys are
--    [yyyymm01, yyyymm31]; jalali_day <= 31 by CHECK. STABLE, read-only, SECURITY INVOKER.
-- ============================================================================
CREATE OR REPLACE FUNCTION mabna.fn_sales_totals(
    p_year smallint,
    p_month smallint,
    p_pharmacy_key text DEFAULT NULL,
    p_product_key text DEFAULT NULL,
    p_basis text DEFAULT 'line')
RETURNS TABLE (
    gross numeric,
    returns numeric,
    net numeric,
    discounts numeric,
    vat_invoice numeric,
    vat_return numeric,
    vat numeric)
LANGUAGE sql
STABLE
SECURITY INVOKER
AS $$
    WITH month_lines AS (
        SELECT a.*
        FROM mabna.fn_sales_lines(
                 (p_year * 10000 + p_month * 100 + 1)::int,
                 (p_year * 10000 + p_month * 100 + 31)::int,
                 p_basis) a
        WHERE (p_pharmacy_key IS NULL OR a.pharmacy_source_key = p_pharmacy_key)
          AND (p_product_key IS NULL OR a.product_source_key = p_product_key)
    )
    SELECT coalesce(sum(m.line_amount) FILTER (WHERE m.doc_type = 'invoice'), 0) AS gross,
           coalesce(sum(m.line_amount) FILTER (WHERE m.doc_type = 'return'), 0) AS returns,
           coalesce(sum(m.line_amount) FILTER (WHERE m.doc_type = 'invoice'), 0)
             - coalesce(sum(m.line_amount) FILTER (WHERE m.doc_type = 'return'), 0) AS net,
           coalesce(sum(m.discount_amount), 0) AS discounts,
           coalesce(sum(m.vat_amount) FILTER (WHERE m.doc_type = 'invoice'), 0) AS vat_invoice,
           coalesce(sum(m.vat_amount) FILTER (WHERE m.doc_type = 'return'), 0) AS vat_return,
           coalesce(sum(m.vat_amount) FILTER (WHERE m.doc_type = 'invoice'), 0)
             - coalesce(sum(m.vat_amount) FILTER (WHERE m.doc_type = 'return'), 0) AS vat
    FROM month_lines m
$$;

-- ============================================================================
-- 3. mabna.fn_first_sales_data_month(): the earliest Jalali month with synced sales documents
--    (no row when the copy is empty). Comparison/trend availability ordering. STABLE.
-- ============================================================================
CREATE OR REPLACE FUNCTION mabna.fn_first_sales_data_month()
RETURNS TABLE (jalali_year smallint, jalali_month smallint)
LANGUAGE sql
STABLE
SECURITY INVOKER
AS $$
    SELECT d.jalali_year, d.jalali_month
    FROM mabna.sales_document d
    ORDER BY d.jalali_year, d.jalali_month
    LIMIT 1
$$;

-- ============================================================================
-- 4. mabna.fn_active_pharmacies(): distinct pharmacy source keys with at least one non-cancelled
--    sales document (invoice or return) in the Jalali month. A key missing from the pharmacy
--    master still counts; a document with no pharmacy key (the unknown bucket) does not. STABLE.
-- ============================================================================
CREATE OR REPLACE FUNCTION mabna.fn_active_pharmacies(p_year smallint, p_month smallint)
RETURNS integer
LANGUAGE sql
STABLE
SECURITY INVOKER
AS $$
    SELECT count(DISTINCT d.pharmacy_source_key)::integer
    FROM mabna.sales_document d
    WHERE d.jalali_year = p_year
      AND d.jalali_month = p_month
      AND NOT d.cancelled
      AND d.pharmacy_source_key IS NOT NULL
$$;

-- ============================================================================
-- 5. mabna.fn_top_sales_pharmacies() / mabna.fn_top_sales_products(): net sales (invoice line
--    amounts minus return line amounts) of one Jalali month grouped by pharmacy (document
--    header) or product (line), highest first, at most p_limit rows. Groups sum to
--    fn_sales_totals().net. A NULL pharmacy_id / product_id is the one unknown bucket:
--    key NULL (the service formats '~unknown'), name «نامشخص», is_unknown true, and it can
--    appear in the list (R8: lines with no key or a key missing from the master form one
--    bucket included in totals). Ties break by lowest source key (COLLATE "C" NULLS LAST).
--    STABLE, read-only, SECURITY INVOKER.
-- ============================================================================
CREATE OR REPLACE FUNCTION mabna.fn_top_sales_pharmacies(
    p_year smallint,
    p_month smallint,
    p_limit int DEFAULT 5,
    p_basis text DEFAULT 'line')
RETURNS TABLE (
    key text,
    name_fa text,
    net numeric,
    is_unknown boolean)
LANGUAGE sql
STABLE
SECURITY INVOKER
AS $$
    WITH amounts AS (
        SELECT a.doc_type, a.line_amount, d.pharmacy_id
        FROM mabna.fn_sales_lines(
                 (p_year * 10000 + p_month * 100 + 1)::int,
                 (p_year * 10000 + p_month * 100 + 31)::int,
                 p_basis) a
        JOIN mabna.sales_document d ON d.document_id = a.document_id
    ),
    grouped AS (
        SELECT am.pharmacy_id,
               sum(CASE WHEN am.doc_type = 'invoice' THEN am.line_amount ELSE -am.line_amount END) AS group_net
        FROM amounts am
        GROUP BY am.pharmacy_id
    )
    SELECT p.source_key,
           coalesce(p.name_fa, 'نامشخص'),
           g.group_net,
           g.pharmacy_id IS NULL
    FROM grouped g
    LEFT JOIN mabna.pharmacy p ON p.pharmacy_id = g.pharmacy_id
    ORDER BY g.group_net DESC, p.source_key COLLATE "C" NULLS LAST
    LIMIT p_limit
$$;

CREATE OR REPLACE FUNCTION mabna.fn_top_sales_products(
    p_year smallint,
    p_month smallint,
    p_limit int DEFAULT 5,
    p_basis text DEFAULT 'line')
RETURNS TABLE (
    key text,
    name_fa text,
    net numeric,
    is_unknown boolean)
LANGUAGE sql
STABLE
SECURITY INVOKER
AS $$
    WITH amounts AS (
        SELECT a.doc_type, a.line_amount, l.product_id
        FROM mabna.fn_sales_lines(
                 (p_year * 10000 + p_month * 100 + 1)::int,
                 (p_year * 10000 + p_month * 100 + 31)::int,
                 p_basis) a
        JOIN mabna.sales_line l ON l.line_id = a.line_id
    ),
    grouped AS (
        SELECT am.product_id,
               sum(CASE WHEN am.doc_type = 'invoice' THEN am.line_amount ELSE -am.line_amount END) AS group_net
        FROM amounts am
        GROUP BY am.product_id
    )
    SELECT p.source_key,
           coalesce(p.name_fa, 'نامشخص'),
           g.group_net,
           g.product_id IS NULL
    FROM grouped g
    LEFT JOIN mabna.product p ON p.product_id = g.product_id
    ORDER BY g.group_net DESC, p.source_key COLLATE "C" NULLS LAST
    LIMIT p_limit
$$;

-- ============================================================================
-- 6. mabna.fn_sales_trend(): the p_months Jalali months ending at (p_year, p_month), oldest
--    first. net = fn_sales_totals().net for the month; a month with no sales is 0. A month
--    before the first month with synced sales documents has has_data = false and net NULL
--    ("data unavailable"). STABLE, read-only, SECURITY INVOKER.
-- ============================================================================
CREATE OR REPLACE FUNCTION mabna.fn_sales_trend(
    p_year smallint,
    p_month smallint,
    p_months int DEFAULT 12,
    p_basis text DEFAULT 'line')
RETURNS TABLE (
    jalali_year smallint,
    jalali_month smallint,
    net numeric,
    has_data boolean)
LANGUAGE sql
STABLE
SECURITY INVOKER
AS $$
    WITH first_month AS (
        SELECT f.jalali_year * 12 + f.jalali_month - 1 AS first_index
        FROM mabna.fn_first_sales_data_month() f
    ),
    window_months AS (
        SELECT s.idx / 12 AS y,
               s.idx % 12 + 1 AS m,
               s.i
        FROM (
            SELECT p_year * 12 + p_month - 1 - (p_months - 1 - g.i) AS idx,
                   g.i
            FROM generate_series(0, p_months - 1) AS g(i)
        ) s
    )
    SELECT w.y::smallint,
           w.m::smallint,
           CASE WHEN EXISTS (SELECT 1 FROM first_month fm WHERE fm.first_index <= w.y * 12 + w.m - 1)
                THEN (SELECT t.net FROM mabna.fn_sales_totals(w.y::smallint, w.m::smallint, NULL, NULL, p_basis) t)
           END,
           EXISTS (SELECT 1 FROM first_month fm WHERE fm.first_index <= w.y * 12 + w.m - 1)
    FROM window_months w
    ORDER BY w.i
$$;

-- ============================================================================
-- 7. mabna.fn_sync_fingerprint(): extended with one UNION ALL branch per Release 2 table
--    (business key, amounts, dates and status fields in key order; surrogate ids and
--    synced_at excluded), so an incremental load and a full load compare equal when the
--    data is equal. The Release 1 branches are the latest body verbatim (0007: vendor.code,
--    product.drug_group_key and the product_category branch), then the seven sales branches.
--    The sales header branches hash BOTH header parties — pharmacy_source_key and the synced
--    representative_source_key (0012) — mirroring the purchase branches' vendor_source_key,
--    so a representative-only change still breaks fingerprint equality.
-- ============================================================================
CREATE OR REPLACE FUNCTION mabna.fn_sync_fingerprint()
RETURNS TABLE (table_name text, row_count bigint, content_hash text)
LANGUAGE sql
STABLE
SECURITY INVOKER
AS $$
    SELECT 'vendor'::text,
           count(*),
           md5(coalesce(string_agg(concat_ws('|', source_key, name_fa, is_active_source::text, code), E'\n' ORDER BY source_key), ''))
    FROM mabna.vendor
    UNION ALL
    SELECT 'product'::text,
           count(*),
           md5(coalesce(string_agg(concat_ws('|', source_key, name_fa, drug_group_key), E'\n' ORDER BY source_key), ''))
    FROM mabna.product
    UNION ALL
    SELECT 'product_category'::text,
           count(*),
           md5(coalesce(string_agg(concat_ws('|', source_key, name_fa), E'\n' ORDER BY source_key), ''))
    FROM mabna.product_category
    UNION ALL
    SELECT 'purchase_invoice'::text,
           count(*),
           md5(coalesce(string_agg(concat_ws('|', source_key, doc_number, vendor_source_key, doc_date::text,
                                             cancelled::text, doc_discount::text),
                                   E'\n' ORDER BY source_key), ''))
    FROM mabna.purchase_document
    WHERE doc_type = 'invoice'
    UNION ALL
    SELECT 'purchase_return'::text,
           count(*),
           md5(coalesce(string_agg(concat_ws('|', source_key, doc_number, vendor_source_key, doc_date::text,
                                             cancelled::text, doc_discount::text),
                                   E'\n' ORDER BY source_key), ''))
    FROM mabna.purchase_document
    WHERE doc_type = 'return'
    UNION ALL
    SELECT 'purchase_line'::text,
           count(*),
           md5(coalesce(string_agg(concat_ws('|', d.doc_type, d.source_key, l.source_key, l.product_source_key,
                                             l.quantity::text, l.gross_amount::text, l.line_discount::text,
                                             l.vat_amount::text),
                                   E'\n' ORDER BY d.doc_type, d.source_key, l.source_key), ''))
    FROM mabna.purchase_line l
    JOIN mabna.purchase_document d ON d.document_id = l.document_id
    UNION ALL
    SELECT 'pharmacy'::text,
           count(*),
           md5(coalesce(string_agg(concat_ws('|', source_key, name_fa, code, is_active_source::text),
                                   E'\n' ORDER BY source_key), ''))
    FROM mabna.pharmacy
    UNION ALL
    SELECT 'sales_representative'::text,
           count(*),
           md5(coalesce(string_agg(concat_ws('|', source_key, name_fa), E'\n' ORDER BY source_key), ''))
    FROM mabna.sales_representative
    UNION ALL
    SELECT 'sales_invoice'::text,
           count(*),
           md5(coalesce(string_agg(concat_ws('|', source_key, doc_number, pharmacy_source_key,
                                             representative_source_key, doc_date::text, cancelled::text,
                                             doc_discount::text),
                                   E'\n' ORDER BY source_key), ''))
    FROM mabna.sales_document
    WHERE doc_type = 'invoice'
    UNION ALL
    SELECT 'sales_return'::text,
           count(*),
           md5(coalesce(string_agg(concat_ws('|', source_key, doc_number, pharmacy_source_key,
                                             representative_source_key, doc_date::text, cancelled::text,
                                             doc_discount::text),
                                   E'\n' ORDER BY source_key), ''))
    FROM mabna.sales_document
    WHERE doc_type = 'return'
    UNION ALL
    SELECT 'sales_line'::text,
           count(*),
           md5(coalesce(string_agg(concat_ws('|', d.doc_type, d.source_key, l.source_key, l.product_source_key,
                                             l.quantity::text, l.gross_amount::text, l.line_discount::text,
                                             l.vat_amount::text),
                                   E'\n' ORDER BY d.doc_type, d.source_key, l.source_key), ''))
    FROM mabna.sales_line l
    JOIN mabna.sales_document d ON d.document_id = l.document_id
    UNION ALL
    SELECT 'receivable_document'::text,
           count(*),
           md5(coalesce(string_agg(concat_ws('|', source_key, doc_number, pharmacy_source_key, doc_date::text,
                                             amount::text, cancelled::text),
                                   E'\n' ORDER BY source_key), ''))
    FROM mabna.receivable_document
    UNION ALL
    SELECT 'receivable_cheque'::text,
           count(*),
           md5(coalesce(string_agg(concat_ws('|', source_key, pharmacy_source_key, issue_date::text,
                                             due_date::text, amount::text, instrument_type, state,
                                             cancelled::text),
                                   E'\n' ORDER BY source_key), ''))
    FROM mabna.receivable_cheque
$$;

-- ============================================================================
-- 8. reconciliation_run: the sales metrics and the pharmacy filter, added additively.
--    The metric CHECK already holds net/gross/returns/vat/vendor_balance (0011); only
--    'discounts' is missing. filter_kind gains 'pharmacy' (0011 left it at none/vendor/product).
-- ============================================================================
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_reconciliation_run_metric') THEN
        ALTER TABLE reconciliation_run DROP CONSTRAINT chk_reconciliation_run_metric;
    END IF;
    -- The Phase 1 column check was created inline and carries the auto-generated name.
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'reconciliation_run_metric_check') THEN
        ALTER TABLE reconciliation_run DROP CONSTRAINT reconciliation_run_metric_check;
    END IF;

    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_reconciliation_run_metric') THEN
        ALTER TABLE reconciliation_run ADD CONSTRAINT chk_reconciliation_run_metric CHECK (
            metric IN ('net', 'gross', 'returns', 'discounts', 'vat', 'vendor_balance')
        );
    END IF;

    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_reconciliation_run_filter_kind') THEN
        ALTER TABLE reconciliation_run DROP CONSTRAINT chk_reconciliation_run_filter_kind;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'reconciliation_run_filter_kind_check') THEN
        ALTER TABLE reconciliation_run DROP CONSTRAINT reconciliation_run_filter_kind_check;
    END IF;

    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_reconciliation_run_filter_kind') THEN
        ALTER TABLE reconciliation_run ADD CONSTRAINT chk_reconciliation_run_filter_kind CHECK (
            filter_kind IN ('none', 'vendor', 'product', 'pharmacy')
        );
    END IF;
END $$;

-- ============================================================================
-- 9. data_quality_issue: the four Release 2 issue types (data-model.md §6) and the
--    sales/receivable record kinds with their scope columns. No FKs: the mabna.* copy is
--    replaced by each sync. vendor_source_key stays vendor-only; jalali_key (0011) is reused.
-- ============================================================================
ALTER TABLE data_quality_issue ADD COLUMN IF NOT EXISTS sales_document_id bigint NULL;
ALTER TABLE data_quality_issue ADD COLUMN IF NOT EXISTS sales_line_id bigint NULL;
ALTER TABLE data_quality_issue ADD COLUMN IF NOT EXISTS receivable_document_id bigint NULL;
ALTER TABLE data_quality_issue ADD COLUMN IF NOT EXISTS receivable_cheque_id bigint NULL;
ALTER TABLE data_quality_issue ADD COLUMN IF NOT EXISTS pharmacy_source_key text NULL;

CREATE INDEX IF NOT EXISTS idx_data_quality_issue_sales_document ON data_quality_issue (run_id, sales_document_id);
CREATE INDEX IF NOT EXISTS idx_data_quality_issue_sales_line ON data_quality_issue (run_id, sales_line_id);
CREATE INDEX IF NOT EXISTS idx_data_quality_issue_receivable_document ON data_quality_issue (run_id, receivable_document_id);
CREATE INDEX IF NOT EXISTS idx_data_quality_issue_receivable_cheque ON data_quality_issue (run_id, receivable_cheque_id);

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_data_quality_issue_issue_type') THEN
        ALTER TABLE data_quality_issue DROP CONSTRAINT chk_data_quality_issue_issue_type;
    END IF;
    -- The Phase 3 column check was created inline and carries the auto-generated name.
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'data_quality_issue_issue_type_check') THEN
        ALTER TABLE data_quality_issue DROP CONSTRAINT data_quality_issue_issue_type_check;
    END IF;

    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_data_quality_issue_issue_type') THEN
        ALTER TABLE data_quality_issue ADD CONSTRAINT chk_data_quality_issue_issue_type CHECK (
            issue_type IN (
                'missing-values', 'duplicate-records', 'broken-relationships', 'inconsistent-product-ids',
                'invalid-dates', 'unexpected-quantities', 'inconsistent-amounts',
                'sales-line-unknown-product', 'sales-document-unknown-pharmacy',
                'receivable-document-unknown-pharmacy', 'receivable-cheque-unknown-pharmacy')
        );
    END IF;

    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_data_quality_issue_record_kind') THEN
        ALTER TABLE data_quality_issue DROP CONSTRAINT chk_data_quality_issue_record_kind;
    END IF;

    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'chk_data_quality_issue_record_kind') THEN
        ALTER TABLE data_quality_issue ADD CONSTRAINT chk_data_quality_issue_record_kind CHECK (
            record_kind IN ('document', 'line', 'product', 'payable', 'payment',
                            'sales_document', 'sales_line', 'receivable_document', 'receivable_cheque')
        );
    END IF;
END $$;
