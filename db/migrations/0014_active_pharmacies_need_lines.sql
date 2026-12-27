-- 0014_active_pharmacies_need_lines.sql — Active pharmacies count only sales documents with lines
-- (Release 2, Phase 8). Forward-only and idempotent (CREATE OR REPLACE). Requires 0013_sales_kpis.sql.
-- The source can cancel a sale by deleting its lines and zeroing the header. That header stays in the
-- copy as non-cancelled (cancelled rule `none`), so 0013 still counted its pharmacy as active.
-- No table, other function or stored row changes.

-- ============================================================================
-- mabna.fn_active_pharmacies(): distinct pharmacy source keys with at least one non-cancelled sales
--    document (invoice or return) that has at least one line, in the Jalali month. A key missing from
--    the pharmacy master still counts; a document with no pharmacy key (the unknown bucket) does not.
--    STABLE.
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
      AND EXISTS (SELECT 1 FROM mabna.sales_line l WHERE l.document_id = d.document_id)
$$;
