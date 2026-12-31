namespace Zharfa.Api.DataQuality;

using System.Collections.Generic;

/// <summary>
/// One validation rule: a single <c>INSERT INTO data_quality_issue … SELECT … ON CONFLICT DO NOTHING</c> over the
/// synced <c>mabna.*</c> copy (data-model §3.2). Reads only; the rules never change a mabna row.
/// </summary>
public sealed record DataQualityRule(string Id, string IssueType, string RecordKind, string Field, string Reason, string Sql);

/// <summary>
/// The rules of data-model §3.2 and the statements that manage a run (§3.1). Every value is a bound parameter
/// (<c>@runId</c>, <c>@todayKey</c>, <c>@earliestKey</c> and the mapped flags); no text from the source reaches SQL.
/// Only non-cancelled documents are checked (product rules PI1 and BR3 do not read documents).
/// </summary>
public static class DataQualitySql
{
    public const string InsertRun =
        "INSERT INTO data_quality_run (sync_job_id, started_at, status) VALUES (@syncJobId, now(), 'running') RETURNING id";

    public const string CompleteRun =
        "UPDATE data_quality_run SET status = 'succeeded', checked_at = now() WHERE id = @runId";

    public const string DeleteOlderIssues =
        "DELETE FROM data_quality_issue WHERE run_id <> @runId";

    public const string InsertFailedRun =
        "INSERT INTO data_quality_run (sync_job_id, started_at, status, error_code) " +
        "VALUES (@syncJobId, now(), 'failed', @errorCode)";

    private const string DocumentRef = "'document:' || d.document_id";
    private const string LineRef = "'line:' || l.line_id";
    private const string ProductRef = "'product:' || p.product_id";

    private const string SalesDocumentRef = "'sales_document:' || d.document_id";
    private const string SalesLineRef = "'sales_line:' || l.line_id";
    private const string ReceivableDocumentRef = "'receivable_document:' || d.document_id";
    private const string ReceivableChequeRef = "'receivable_cheque:' || c.cheque_id";

    /// <summary>Jalali day key of a sales/receivable document (the tables store the date parts).</summary>
    private const string SalesJalaliKey = "(d.jalali_year * 10000 + d.jalali_month * 100 + d.jalali_day)";

    private const string LineFrom = "mabna.purchase_line l JOIN mabna.purchase_document d ON d.document_id = l.document_id";

    private const string SalesLineFrom = "mabna.sales_line l JOIN mabna.sales_document d ON d.document_id = l.document_id";
    private const string SalesReturnLineFrom = "mabna.sales_return_line l JOIN mabna.sales_document d ON d.document_id = l.document_id";

    /// <summary>The twenty-four rules MV1–MV5, DU1–DU2, BR1–BR6, PI1, DT1–DT5, QT1 and AM1–AM4 in the data-model order,
    /// then the Phase 8 rules (the four spec 010 rules and spec 011's SLP2). The Phase 6 additions (MV5, DU2, BR4–BR6, DT3–DT5, AM4) cover the synced payables, cheques and payments.</summary>
    public static IReadOnlyList<DataQualityRule> Rules { get; } =
    [
        Document("MV1", "missing-values", "number", "missing",
            "mabna.purchase_document d",
            "NOT d.cancelled AND @numberMapped AND (d.doc_number IS NULL OR btrim(d.doc_number) = '')"),
        Document("MV2", "missing-values", "vendor", "missing",
            "mabna.purchase_document d",
            "NOT d.cancelled AND @vendorMapped AND d.vendor_source_key IS NULL"),
        Line("MV3", "missing-values", "product", "missing",
            "NOT d.cancelled AND @productMapped AND l.product_source_key IS NULL"),
        Line("MV4", "missing-values", "quantity", "missing",
            "NOT d.cancelled AND @quantityMapped AND l.quantity IS NULL"),

        // DU1: the lowest document of each (type, normalized number, vendor) group is kept (owner decision 2026-11-18).
        new DataQualityRule(
            "DU1", "duplicate-records", "document", "number", "duplicate-number",
            Insert("duplicate-records", "document", DocumentRef, "number", "duplicate-number",
                "d.document_id", "NULL::bigint", "NULL::bigint",
                "(SELECT x.document_id, x.keeper FROM (" +
                "SELECT d.document_id, min(d.document_id) OVER (PARTITION BY d.doc_type, d.vendor_source_key, mabna.fn_search_key(d.doc_number)) AS keeper " +
                "FROM mabna.purchase_document d " +
                "WHERE NOT d.cancelled AND btrim(coalesce(d.doc_number, '')) <> '' AND d.vendor_source_key IS NOT NULL" +
                ") x) d",
                "d.document_id <> d.keeper")),

        Document("BR1", "broken-relationships", "vendor", "not-in-master",
            "mabna.purchase_document d",
            "NOT d.cancelled AND d.vendor_source_key IS NOT NULL AND d.vendor_id IS NULL"),
        Line("BR2", "broken-relationships", "product", "not-in-master",
            "NOT d.cancelled AND l.product_source_key IS NOT NULL AND l.product_id IS NULL"),
        new DataQualityRule(
            "BR3", "broken-relationships", "product", "category", "not-in-master",
            Insert("broken-relationships", "product", ProductRef, "category", "not-in-master",
                "NULL::bigint", "NULL::bigint", "p.product_id",
                "mabna.product p",
                "@categoryMapped AND p.drug_group_key IS NOT NULL AND NOT EXISTS (" +
                "SELECT 1 FROM mabna.product_category c WHERE c.source_key = p.drug_group_key)")),

        // PI1: heuristic in Release 1 (labelled on the page): the lowest product of each normalized non-empty name is kept.
        new DataQualityRule(
            "PI1", "inconsistent-product-ids", "product", "name", "duplicate-name",
            Insert("inconsistent-product-ids", "product", ProductRef, "name", "duplicate-name",
                "NULL::bigint", "NULL::bigint", "p.product_id",
                "(SELECT x.product_id, x.keeper FROM (" +
                "SELECT p.product_id, min(p.product_id) OVER (PARTITION BY p.search_key) AS keeper " +
                "FROM mabna.product p WHERE btrim(p.name_fa) <> ''" +
                ") x) p",
                "p.product_id <> p.keeper")),

        Document("DT1", "invalid-dates", "date", "future",
            "mabna.purchase_document d",
            "NOT d.cancelled AND d.jalali_key > @todayKey"),
        Document("DT2", "invalid-dates", "date", "too-early",
            "mabna.purchase_document d",
            "NOT d.cancelled AND d.jalali_key < @earliestKey"),

        Line("QT1", "unexpected-quantities", "quantity", "non-positive",
            "NOT d.cancelled AND l.quantity IS NOT NULL AND l.quantity <= 0"),

        Line("AM1", "inconsistent-amounts", "discount", "discount-exceeds-gross",
            "NOT d.cancelled AND l.line_discount > l.gross_amount"),
        Line("AM2", "inconsistent-amounts", "vat", "negative-vat",
            "NOT d.cancelled AND l.vat_amount < 0"),
        Document("AM3", "inconsistent-amounts", "document-discount", "doc-discount-exceeds-lines",
            "mabna.purchase_document d",
            "NOT d.cancelled " +
            "AND EXISTS (SELECT 1 FROM mabna.purchase_line x WHERE x.document_id = d.document_id) " +
            "AND d.doc_discount > (SELECT sum(x.gross_amount - x.line_discount) FROM mabna.purchase_line x " +
            "WHERE x.document_id = d.document_id) + 1"),

        // Phase 6 (spec 008 US1, research R13, FR-031): the financial rules over the synced payables, cheques
        // and payments. They flag rows for the Admin Data quality page and the Financials notice; the figures
        // still compute from the same copy. record_kind = payable | payment; scope columns (vendor_source_key,
        // jalali_key) let the Financials notice select hits in one vendor/period.
        Financial("MV5", "missing-values", "payable", "vendor", "missing",
            "payable_document", "d.payable_document_id", "mabna.payable_document d",
            "NOT d.cancelled AND @financialVendorMapped AND d.vendor_source_key IS NULL"),
        Financial("BR4", "broken-relationships", "payable", "vendor", "not-in-master",
            "payable_cheque", "d.payable_cheque_id", "mabna.payable_cheque d",
            "NOT d.cancelled AND @chequeVendorMapped AND d.vendor_source_key IS NOT NULL AND d.vendor_id IS NULL"),
        // BR5/BR6: the document and payment twins of BR4. A vendor that leaves the source drops off the Financials
        // list, so these hits are where an Admin sees that its payables and payments remain.
        Financial("BR5", "broken-relationships", "payable", "vendor", "not-in-master",
            "payable_document", "d.payable_document_id", "mabna.payable_document d",
            "NOT d.cancelled AND @financialVendorMapped AND d.vendor_source_key IS NOT NULL AND d.vendor_id IS NULL"),
        Financial("BR6", "broken-relationships", "payment", "vendor", "not-in-master",
            "vendor_payment", "d.vendor_payment_id", "mabna.vendor_payment d",
            "NOT d.cancelled AND @paymentVendorMapped AND d.vendor_source_key IS NOT NULL AND d.vendor_id IS NULL"),
        Financial("DT3", "invalid-dates", "payable", "date", "future",
            "payable_document", "d.payable_document_id", "mabna.payable_document d",
            "NOT d.cancelled AND d.jalali_key > @todayKey"),
        Financial("DT4", "invalid-dates", "payable", "date", "too-early",
            "payable_cheque", "d.payable_cheque_id", "mabna.payable_cheque d",
            "NOT d.cancelled AND d.jalali_key < @earliestKey"),
        Financial("DT5", "invalid-dates", "payment", "date", "future",
            "vendor_payment", "d.vendor_payment_id", "mabna.vendor_payment d",
            "NOT d.cancelled AND d.jalali_key > @todayKey"),
        Financial("AM4", "inconsistent-amounts", "payable", "amount", "remaining-exceeds-face",
            "payable_cheque", "d.payable_cheque_id", "mabna.payable_cheque d",
            "NOT d.cancelled AND d.remaining_amount > d.amount"),

        // DU2: the lowest payment of each (vendor, normalized reference) group is kept (same rule shape as DU1).
        new DataQualityRule(
            "DU2", "duplicate-records", "payment", "number", "duplicate-reference",
            "INSERT INTO data_quality_issue " +
            "(run_id, issue_type, record_kind, record_ref, field, reason, document_id, line_id, product_id, vendor_source_key, jalali_key) " +
            "SELECT @runId, 'duplicate-records', 'payment', 'payment:' || d.vendor_payment_id, 'number', 'duplicate-reference', " +
            "NULL::bigint, NULL::bigint, NULL::bigint, d.vendor_source_key, d.jalali_key " +
            "FROM (SELECT x.vendor_payment_id, x.keeper, x.vendor_source_key, x.jalali_key FROM (" +
            "SELECT d.vendor_payment_id, min(d.vendor_payment_id) OVER " +
            "(PARTITION BY d.vendor_source_key, mabna.fn_search_key(d.reference)) AS keeper, " +
            "d.vendor_source_key, d.jalali_key " +
            "FROM mabna.vendor_payment d " +
            "WHERE NOT d.cancelled AND btrim(coalesce(d.reference, '')) <> '' AND d.vendor_source_key IS NOT NULL" +
            ") x) d " +
            "WHERE d.vendor_payment_id <> d.keeper " +
            "ON CONFLICT DO NOTHING"),

        // Phase 8 (spec 010, T052, data-model.md §6): the four sales/receivables rules. Cancelled rows are
        // excluded explicitly on every rule (the sales-line rule joins its non-cancelled document); the
        // record_kind values are sales_document | sales_line | receivable_document | receivable_cheque and
        // the scope columns are the new sales/receivable ids plus pharmacy_source_key and jalali_key. The
        // no-key branch of each rule is silent while the map does not map the key column (the mapped flags).
        SalesUnknownProduct("SLP1", DataQualityCatalog.SalesLineUnknownProduct, "product", "unknown-product",
            "NOT d.cancelled AND (" +
            "(@salesProductMapped AND l.product_source_key IS NULL) OR " +
            "(l.product_source_key IS NOT NULL AND l.product_id IS NULL))",
            "NOT d.cancelled AND (" +
            "(@salesReturnProductMapped AND l.product_source_key IS NULL) OR " +
            "(l.product_source_key IS NOT NULL AND l.product_id IS NULL))"),
        SalesDocument("SDP1", DataQualityCatalog.SalesDocumentUnknownPharmacy, "pharmacy", "unknown-pharmacy",
            "NOT d.cancelled AND (" +
            "(@salesPharmacyMapped AND d.pharmacy_source_key IS NULL) OR " +
            "(d.pharmacy_source_key IS NOT NULL AND d.pharmacy_id IS NULL))"),
        ReceivableDocument("RDP1", DataQualityCatalog.ReceivableDocumentUnknownPharmacy, "pharmacy", "unknown-pharmacy",
            "NOT d.cancelled AND (" +
            "(@receivablePharmacyMapped AND d.pharmacy_source_key IS NULL) OR " +
            "(d.pharmacy_source_key IS NOT NULL AND d.pharmacy_id IS NULL))"),
        ReceivableCheque("RCP1", DataQualityCatalog.ReceivableChequeUnknownPharmacy, "pharmacy", "unknown-pharmacy",
            "NOT c.cancelled AND (" +
            "(@chequePharmacyMapped AND c.pharmacy_source_key IS NULL) OR " +
            "(c.pharmacy_source_key IS NOT NULL AND c.pharmacy_id IS NULL))"),
        SalesLine("SLP2", DataQualityCatalog.SalesLineNullPrice, "price", "null-price",
            "NOT d.cancelled AND l.price_was_null"),
    ];

    private static DataQualityRule Document(string id, string issueType, string field, string reason, string from, string where) =>
        new(id, issueType, "document", field, reason,
            Insert(issueType, "document", DocumentRef, field, reason, "d.document_id", "NULL::bigint", "NULL::bigint", from, where));

    /// <summary>
    /// Rule SLP1 covers both line tables under the same issue type: non-cancelled sales invoice lines
    /// (<c>mabna.sales_line</c>) and non-cancelled sales return lines (<c>mabna.sales_return_line</c>)
    /// whose mapped product key is missing or does not resolve to a product master row. record_kind stays
    /// <c>sales_line</c> (the existing allowed value); return lines use the distinct
    /// <c>sales_return_line:&lt;line_id&gt;</c> record_ref so counts never collide with invoice line ids.
    /// The no-key branch is silent while the corresponding map item is unusable (the bound flags).
    /// </summary>
    private static DataQualityRule SalesUnknownProduct(
        string id, string issueType, string field, string reason, string invoiceWhere, string returnWhere) =>
        new(id, issueType, "sales_line", field, reason,
            "INSERT INTO data_quality_issue " +
            "(run_id, issue_type, record_kind, record_ref, field, reason, sales_document_id, sales_line_id, pharmacy_source_key, jalali_key) " +
            "SELECT * FROM (" +
            "SELECT @runId, '" + issueType + "', 'sales_line', " + SalesLineRef + ", '" + field + "', '" + reason + "', " +
            "d.document_id, l.line_id, NULL::text, " + SalesJalaliKey + " " +
            "FROM " + SalesLineFrom + "\nWHERE " + invoiceWhere + " " +
            "UNION ALL " +
            "SELECT @runId, '" + issueType + "', 'sales_line', 'sales_return_line:' || l.line_id, '" + field + "', '" + reason + "', " +
            "d.document_id, l.line_id, NULL::text, " + SalesJalaliKey + " " +
            "FROM " + SalesReturnLineFrom + "\nWHERE " + returnWhere +
            ") branch_rows ON CONFLICT DO NOTHING");

    /// <summary>
    /// A Phase 8 sales rule over <c>mabna.sales_line</c> joined to its non-cancelled document: record_kind
    /// sales_line, scope sales_line_id + sales_document_id + jalali_key (the pharmacy name is resolved in the
    /// examples query through the document). Arguments are fixed text chosen above (never user input).
    /// </summary>
    private static DataQualityRule SalesLine(string id, string issueType, string field, string reason, string where) =>
        new(id, issueType, "sales_line", field, reason,
            "INSERT INTO data_quality_issue " +
            "(run_id, issue_type, record_kind, record_ref, field, reason, sales_document_id, sales_line_id, pharmacy_source_key, jalali_key) " +
            "SELECT @runId, '" + issueType + "', 'sales_line', " + SalesLineRef + ", '" + field + "', '" + reason + "', " +
            "d.document_id, l.line_id, NULL::text, " + SalesJalaliKey + " " +
            "FROM " + SalesLineFrom + "\nWHERE " + where + "\nON CONFLICT DO NOTHING");

    /// <summary>A Phase 8 sales document rule: record_kind sales_document, scope sales_document_id + pharmacy_source_key + jalali_key.</summary>
    private static DataQualityRule SalesDocument(string id, string issueType, string field, string reason, string where) =>
        new(id, issueType, "sales_document", field, reason,
            "INSERT INTO data_quality_issue " +
            "(run_id, issue_type, record_kind, record_ref, field, reason, sales_document_id, sales_line_id, pharmacy_source_key, jalali_key) " +
            "SELECT @runId, '" + issueType + "', 'sales_document', " + SalesDocumentRef + ", '" + field + "', '" + reason + "', " +
            "d.document_id, NULL::bigint, d.pharmacy_source_key, " + SalesJalaliKey + " " +
            "FROM mabna.sales_document d\nWHERE " + where + "\nON CONFLICT DO NOTHING");

    /// <summary>A Phase 8 receivable document rule: record_kind receivable_document, scope receivable_document_id + pharmacy_source_key + jalali_key.</summary>
    private static DataQualityRule ReceivableDocument(string id, string issueType, string field, string reason, string where) =>
        new(id, issueType, "receivable_document", field, reason,
            "INSERT INTO data_quality_issue " +
            "(run_id, issue_type, record_kind, record_ref, field, reason, receivable_document_id, pharmacy_source_key, jalali_key) " +
            "SELECT @runId, '" + issueType + "', 'receivable_document', " + ReceivableDocumentRef + ", '" + field + "', '" + reason + "', " +
            "d.document_id, d.pharmacy_source_key, " + SalesJalaliKey + " " +
            "FROM mabna.receivable_document d\nWHERE " + where + "\nON CONFLICT DO NOTHING");

    /// <summary>
    /// A Phase 8 receivable cheque rule: record_kind receivable_cheque, scope receivable_cheque_id +
    /// pharmacy_source_key + jalali_key (the cheque's own nullable issue-date parts).
    /// </summary>
    private static DataQualityRule ReceivableCheque(string id, string issueType, string field, string reason, string where) =>
        new(id, issueType, "receivable_cheque", field, reason,
            "INSERT INTO data_quality_issue " +
            "(run_id, issue_type, record_kind, record_ref, field, reason, receivable_cheque_id, pharmacy_source_key, jalali_key) " +
            "SELECT @runId, '" + issueType + "', 'receivable_cheque', " + ReceivableChequeRef + ", '" + field + "', '" + reason + "', " +
            "c.cheque_id, c.pharmacy_source_key, " +
            "CASE WHEN c.jalali_year IS NULL THEN NULL ELSE c.jalali_year * 10000 + c.jalali_month * 100 + c.jalali_day END " +
            "FROM mabna.receivable_cheque c\nWHERE " + where + "\nON CONFLICT DO NOTHING");

    private static DataQualityRule Line(string id, string issueType, string field, string reason, string where) =>
        new(id, issueType, "line", field, reason,
            Insert(issueType, "line", LineRef, field, reason, "d.document_id", "l.line_id", "l.product_id", LineFrom, where));

    /// <summary>
    /// A Phase 6 financial rule: record_kind payable | payment, no document/line/product ids, and the scope
    /// columns (vendor_source_key, jalali_key) copied from the flagged row so the Financials notice can filter by
    /// vendor and period. Arguments are fixed text chosen above (never user input).
    /// </summary>
    private static DataQualityRule Financial(
        string id, string issueType, string recordKind, string field, string reason,
        string refPrefix, string idExpr, string from, string where) =>
        new(id, issueType, recordKind, field, reason,
            "INSERT INTO data_quality_issue " +
            "(run_id, issue_type, record_kind, record_ref, field, reason, document_id, line_id, product_id, vendor_source_key, jalali_key) " +
            "SELECT @runId, '" + issueType + "', '" + recordKind + "', '" + refPrefix + ":' || " + idExpr + ", '" + field + "', '" + reason + "', " +
            "NULL::bigint, NULL::bigint, NULL::bigint, d.vendor_source_key, d.jalali_key " +
            "FROM " + from + "\nWHERE " + where + "\nON CONFLICT DO NOTHING");

    private static string Insert(
        string issueType,
        string recordKind,
        string recordRef,
        string field,
        string reason,
        string documentId,
        string lineId,
        string productId,
        string from,
        string where) =>
        "INSERT INTO data_quality_issue (run_id, issue_type, record_kind, record_ref, field, reason, document_id, line_id, product_id) " +
        "SELECT @runId, '" + issueType + "', '" + recordKind + "', " + recordRef + ", '" + field + "', '" + reason + "', " +
        documentId + ", " + lineId + ", " + productId + " " +
        "FROM " + from + " " +
        "WHERE " + where + " " +
        "ON CONFLICT DO NOTHING";
}
