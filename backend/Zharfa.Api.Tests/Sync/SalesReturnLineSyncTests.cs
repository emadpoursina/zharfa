namespace Zharfa.Api.Tests.Sync;

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Zharfa.Api.Mabna;
using Zharfa.Api.Mabna.Sync;

/// <summary>
/// Spec 011 US1 (T011): return lines sync from the shared inventory-line table into their own
/// table, attach only to synced return headers, skip foreign shared-table rows before mapping
/// (never a reject), and keep separate counters/cascades/relink/detach from invoice lines.
/// Pure tests over the SyncRunner source and the pure attachment helpers (no database).
/// </summary>
public class SalesReturnLineSyncTests
{
    private static readonly string Runner =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "SyncRunner.cs"));

    private static string Normalize(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private static string Slice(string source, string start, string end)
    {
        var from = source.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, $"missing source marker: {start}");
        var to = source.IndexOf(end, from + start.Length, StringComparison.Ordinal);
        Assert.True(to > from, $"missing source end marker: {end}");
        return source[from..to];
    }

    private static string SqlConstBody(string source, string name)
    {
        var declaration = $"private const string {name} = \"\"\"";
        var start = source.IndexOf(declaration, StringComparison.Ordinal);
        Assert.True(start >= 0, $"{name} is not declared in SyncRunner.cs");
        var bodyStart = start + declaration.Length;
        var end = source.IndexOf("\"\"\";", bodyStart, StringComparison.Ordinal);
        Assert.True(end >= 0, $"{name} body is not closed");
        return source[bodyStart..end];
    }

    private static int Count(string text, string needle)
    {
        var count = 0;
        for (var i = text.IndexOf(needle, StringComparison.Ordinal);
             i >= 0;
             i = text.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private sealed class ScriptedReader(IReadOnlyList<IReadOnlyDictionary<string, object?>[]> pages) : IMabnaReader
    {
        private int _call;

        public List<MabnaQuery> Queries { get; } = new();

        public bool IsEnabled => true;

        public Task<MabnaReadResult> ReadAsync(MabnaQuery query, CancellationToken cancellationToken = default)
        {
            Queries.Add(query);
            var rows = _call < pages.Count ? pages[_call] : Array.Empty<IReadOnlyDictionary<string, object?>>();
            _call++;
            var values = rows
                .Select(row => query.Columns.Select(column => row.TryGetValue(column, out var value) ? value : null).ToArray())
                .ToArray();
            return Task.FromResult(new MabnaReadResult(
                new MabnaObjectName("dbo", "SimInvDocItem"), query.Columns, values, Truncated: false));
        }
    }

    private static SourceMap MergedExampleMap()
    {
        var purchase = JsonNode.Parse(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "example", "purchase-source-map.example.json")))!.AsObject();
        var sales = JsonNode.Parse(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "example", "sales-source-map.example.json")))!.AsObject();
        var entities = purchase["entities"]!.AsObject();
        foreach (var (name, entity) in sales["entities"]!.AsObject())
        {
            entities[name] = entity!.DeepClone();
        }

        foreach (var top in new[] { "salesDiscountBasis", "productMaster", "customerTypes" })
        {
            purchase[top] = sales[top]!.DeepClone();
        }

        var result = SourceMap.Parse(purchase.ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        return result.Map!;
    }

    [Fact]
    public void Return_lines_sync_after_sales_lines_and_before_receivables_with_their_own_table()
    {
        var run = Slice(Runner, "public async Task<SyncRunResult> RunAsync(", "private static void AfterTable(");
        var salesLine = run.IndexOf("SyncSalesLinesAsync(run, LogicalTables.SalesLine", StringComparison.Ordinal);
        var returnLine = run.IndexOf("SyncSalesReturnLinesAsync(run, LogicalTables.SalesReturnLine", StringComparison.Ordinal);
        var cheque = run.IndexOf("SyncReceivableChequesAsync(run, LogicalTables.ReceivableCheque", StringComparison.Ordinal);

        Assert.True(salesLine >= 0, "salesLine sync is not wired");
        Assert.True(returnLine >= 0, "salesReturnLine sync is not wired");
        Assert.True(cheque >= 0, "receivableCheque sync is not wired");
        Assert.True(salesLine < returnLine && returnLine < cheque,
            "salesReturnLine must run after sales_line and before receivable_cheque");

        Assert.Contains("CREATE TEMP TABLE stage_sales_return_line (document_id bigint NOT NULL, source_key text NOT NULL",
            Runner);
        Assert.Contains("mabna.sales_return_line", SqlConstBody(Runner, "UpsertSalesReturnLineSql"));
        Assert.Contains("mabna.sales_return_line", SqlConstBody(Runner, "DeleteUnseenSalesReturnLinesSql"));
        Assert.Contains("stage_sales_return_line", SqlConstBody(Runner, "DeleteUnseenSalesReturnLinesSql"));
    }

    [Fact]
    public void Foreign_shared_table_rows_are_skipped_before_mapping_and_never_rejected()
    {
        // Known return header attaches; unknown, invoice-only and null document keys all skip.
        Assert.Equal((false, (string?)null), SyncRunner.SalesReturnLineDocumentDisposition(known: true, hasReturn: true));
        Assert.Equal((true, "non-return-document"), SyncRunner.SalesReturnLineDocumentDisposition(known: false, hasReturn: false));
        Assert.Equal((true, "non-return-document"), SyncRunner.SalesReturnLineDocumentDisposition(known: true, hasReturn: false));
        Assert.Equal((true, "non-return-document"), SyncRunner.SalesReturnLineDocumentDisposition(known: false, hasReturn: true));

        var method = Slice(Runner, "private async Task<SyncTableCounts> SyncSalesReturnLinesAsync(", "private static async Task StageAllSalesReturnLineKeysAsync(");
        var lookup = method.IndexOf("PurchaseRowMapper.KeyOf(row, source.DocumentKey)", StringComparison.Ordinal);
        var disposition = method.IndexOf("SalesReturnLineDocumentDisposition(", StringComparison.Ordinal);
        var note = method.IndexOf("counters.Note(note!)", StringComparison.Ordinal);
        var skipContinue = method.IndexOf("continue;", note, StringComparison.Ordinal);
        var observe = method.IndexOf("tracker.Observe(row)", StringComparison.Ordinal);
        var map = method.IndexOf("mapper.MapReturnLine(row)", StringComparison.Ordinal);

        Assert.True(lookup >= 0 && disposition > lookup && note > disposition && skipContinue > note &&
                    observe > skipContinue && map > skipContinue,
            "foreign rows must be skipped (note only) before change tracking and mapping");
        Assert.DoesNotContain("Reject", method[note..skipContinue], StringComparison.Ordinal);
        Assert.Contains("non-return-document", Runner);
    }

    [Fact]
    public void A_key_colliding_with_both_header_types_attaches_each_line_to_its_own_header()
    {
        // Invoice line: known key with an invoice header (even with a return of the same key) attaches.
        Assert.Equal((false, (string?)null), SyncRunner.SalesLineDocumentDisposition(known: true, hasInvoice: true, hasReturn: false));
        Assert.Equal((false, (string?)null), SyncRunner.SalesLineDocumentDisposition(known: true, hasInvoice: true, hasReturn: true));
        Assert.Equal((true, "non-invoice-document"), SyncRunner.SalesLineDocumentDisposition(known: true, hasInvoice: false, hasReturn: true));
        Assert.Equal((true, "non-sales-document"), SyncRunner.SalesLineDocumentDisposition(known: false, hasInvoice: false, hasReturn: false));
        // Return line: the same colliding key attaches to the return header.
        Assert.Equal((false, (string?)null), SyncRunner.SalesReturnLineDocumentDisposition(known: true, hasReturn: true));

        var salesLine = Slice(Runner, "private async Task<SyncTableCounts> SyncSalesLinesAsync(", "private static void AddRejectedLinePair(");
        Assert.Contains("documents[record.DocumentSourceKey].Invoice!.Value", salesLine);
        Assert.DoesNotContain("ambiguous-document", salesLine);

        var returnLine = Slice(Runner, "private async Task<SyncTableCounts> SyncSalesReturnLinesAsync(", "private static async Task StageAllSalesReturnLineKeysAsync(");
        Assert.Contains("known!.Return!.Value", returnLine);
        Assert.DoesNotContain("ambiguous-document", returnLine);
    }

    [Fact]
    public void Invoice_and_return_line_staging_page_only_their_own_header_type()
    {
        var stageInvoice = Slice(Runner, "private static async Task StageAllSalesLineKeysAsync(", "private static long? ResolveSalesInvoiceDocumentId(");
        Assert.Contains("ResolveSalesInvoiceDocumentId(run, documentKey)", stageInvoice);
        var stageReturn = Slice(Runner, "private static async Task StageAllSalesReturnLineKeysAsync(", "private static async Task<(int Inserted, int Updated)> UpsertSalesReturnLinesAsync(");
        Assert.Contains("ResolveSalesReturnDocumentId(run, documentKey)", stageReturn);

        var resolve = Slice(Runner, "private static long? ResolveSalesInvoiceDocumentId(", "private static long? ResolveSalesReturnDocumentId(");
        Assert.Contains("private static long? ResolveSalesReturnDocumentId(", Runner);
        var returnResolve = Slice(Runner, "private static long? ResolveSalesReturnDocumentId(", "private async Task<Dictionary<string, SalesDocumentIds>> LoadSalesDocumentIndexAsync(");
        Assert.Contains("ids.Invoice", resolve);
        Assert.Contains("ids.Return", returnResolve);
        Assert.DoesNotContain("ids.Invoice ?? ids.Return", resolve + returnResolve);
        // The loader keeps both header ids for a colliding key.
        var loader = Slice(Runner, "private async Task<Dictionary<string, SalesDocumentIds>> LoadSalesDocumentIndexAsync(", "/// <summary>Receivable documents:");
        Assert.Contains("current with { Invoice = id }", loader);
        Assert.Contains("current with { Return = id }", loader);
    }

    [Fact]
    public void Null_document_key_is_skipped_for_return_lines_and_rejected_for_invoice_lines()
    {
        var salesLine = Slice(Runner, "private async Task<SyncTableCounts> SyncSalesLinesAsync(", "private static void AddRejectedLinePair(");
        // The invoice-line pre-skip only applies when a document key is present; the mapper then
        // rejects a missing document key as before.
        Assert.Contains("if (documentKey is not null)", salesLine);
        Assert.Contains("var mapped = mapper.MapLine(row);", salesLine);

        var returnLine = Slice(Runner, "private async Task<SyncTableCounts> SyncSalesReturnLinesAsync(", "private static async Task StageAllSalesReturnLineKeysAsync(");
        // The return-line path calls the disposition for every row (null key => known false => skip).
        Assert.Contains("SalesReturnLineDocumentDisposition(known is not null, known?.Return is not null)", returnLine);
        Assert.Contains("counters.Note(note!)", returnLine);
    }

    [Fact]
    public void Not_final_returns_are_filtered_by_the_map_and_no_representative_is_mapped()
    {
        var map = MergedExampleMap();
        var mapping = new SalesMapping(map, isProduction: false);

        var filters = mapping.SalesReturn!.Filters;
        Assert.Contains(filters, f => f.Column == "SimDocNumber" && f.Op == MabnaFilterOp.Ne && Convert.ToInt32(f.Value) == 0);
        Assert.Contains(filters, f => f.Column == "SimOpCode" && f.Op == MabnaFilterOp.Eq && Convert.ToInt32(f.Value) == 23);
        Assert.Equal(2, filters.Count);
        Assert.Null(mapping.SalesReturn.RepresentativeKey);

        var mapper = new SalesRowMapper(mapping);
        var mapped = mapper.MapReturn(SourceRow.Create(
            ["SimDocYear", "SimDocNo", "SimDocSerial", "SimDocNumber", "SimPharmacyId", "SimRepId", "SimDocDate"],
            [(short)1404, 1002, 1, "R-1004", "1", "7", "1404/02/10"]));
        Assert.Null(mapped.RejectReason);
        Assert.Null(mapped.Record!.RepresentativeSourceKey);
    }

    [Fact]
    public void Return_lines_are_read_with_bounded_keyset_paging()
    {
        var method = Slice(Runner, "private async Task<SyncTableCounts> SyncSalesReturnLinesAsync(", "private static async Task StageAllSalesReturnLineKeysAsync(");
        Assert.Contains("await foreach (var page in run.Pager.ReadPagesAsync(", method);
        Assert.Contains("new KeysetRequest(source.Object, source.Columns, plan.PageColumn,", method);
        Assert.Contains("WithChangePredicate(Array.Empty<MabnaFilter>(), plan)", method);

        var stage = Slice(Runner, "private static async Task StageAllSalesReturnLineKeysAsync(", "private static async Task<(int Inserted, int Updated)> UpsertSalesReturnLinesAsync(");
        Assert.Contains("new KeysetRequest(source.Object,", stage);
        Assert.DoesNotContain("HOST_ID", Runner, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_page_ending_on_null_key_foreign_rows_pages_by_the_non_null_page_column()
    {
        var mapping = new SalesMapping(MergedExampleMap(), isProduction: false);
        var source = mapping.SalesReturnLine!;

        // The single-column return-line key is nullable on foreign shared-table rows, so the
        // example map pages by the non-null unique shared page column instead.
        Assert.Equal(["SimLineId"], source.KeyColumns);
        Assert.Equal("SimLinePage", source.Key);
        Assert.Contains("SimLinePage", source.Columns, StringComparer.OrdinalIgnoreCase);

        var foreign = new Dictionary<string, object?>
        {
            ["SimLineId"] = null,
            ["SimLinePage"] = 20,
            ["SimDocYear"] = (short)1404,
            ["SimDocNo"] = 1005,
            ["SimDocSerial"] = 2,
        };
        var reader = new ScriptedReader(
        [
            [
                new Dictionary<string, object?>
                {
                    ["SimLineId"] = 201,
                    ["SimLinePage"] = 10,
                    ["SimDocYear"] = (short)1404,
                    ["SimDocNo"] = 1002,
                    ["SimDocSerial"] = 1,
                },
                foreign,
            ],
            [
                new Dictionary<string, object?>
                {
                    ["SimLineId"] = 202,
                    ["SimLinePage"] = 30,
                    ["SimDocYear"] = (short)1404,
                    ["SimDocNo"] = 1005,
                    ["SimDocSerial"] = 2,
                },
            ],
        ]);
        var pager = new KeysetPager(reader, pageSize: 2);
        var pages = new List<IReadOnlyList<SourceRow>>();

        await foreach (var page in pager.ReadPagesAsync(
                           new KeysetRequest(source.Object, source.Columns, source.Key, Array.Empty<MabnaFilter>())))
        {
            pages.Add(page);
        }

        Assert.Equal(2, pages.Count);
        Assert.Equal(3, pages.Sum(p => p.Count));
        Assert.Null(pages[0][1].Get("SimLineId"));
        Assert.Equal(2, reader.Queries.Count);
        Assert.Equal("SimLinePage", reader.Queries[0].OrderBy![0].Column);
        Assert.Equal("SimLinePage", reader.Queries[1].Filters![0].Column);
        Assert.Equal(MabnaFilterOp.Gt, reader.Queries[1].Filters![0].Op);
        Assert.Equal(20, reader.Queries[1].Filters![0].Value);
    }

    [Fact]
    public void Return_line_upsert_and_deletes_use_the_return_line_table_without_vat()
    {
        var upsert = Normalize(SqlConstBody(Runner, "UpsertSalesReturnLineSql"));
        Assert.Contains("INSERT INTO mabna.sales_return_line", upsert);
        Assert.Contains("(document_id, source_key, product_source_key, quantity, gross_amount, line_discount)", upsert);
        Assert.Contains("ON CONFLICT (document_id, source_key) DO UPDATE", upsert);
        Assert.DoesNotContain("vat", upsert, StringComparison.OrdinalIgnoreCase);

        var deleteUnseen = Normalize(SqlConstBody(Runner, "DeleteUnseenSalesReturnLinesSql"));
        Assert.Contains("DELETE FROM mabna.sales_return_line l", deleteUnseen);
        Assert.Contains("stage_sales_return_line s", deleteUnseen);
        Assert.Contains("s.document_id = l.document_id AND s.source_key = l.source_key", deleteUnseen);

        var deleteRejected = Normalize(SqlConstBody(Runner, "DeleteRejectedSalesReturnLinesSql"));
        Assert.Contains("DELETE FROM mabna.sales_return_line l", deleteRejected);
        Assert.Contains("d.doc_type = 'return'", deleteRejected);
        Assert.Contains("d.source_key = ANY(@docKeys::text[])", deleteRejected);

        var invoiceRejected = Normalize(SqlConstBody(Runner, "DeleteRejectedSalesLinesSql"));
        Assert.Contains("d.doc_type = 'invoice'", invoiceRejected);
    }

    [Fact]
    public void Return_line_counters_and_header_cascades_are_separate_from_sales_lines()
    {
        var returnMethod = Slice(Runner, "private async Task<SyncTableCounts> SyncSalesReturnLinesAsync(", "private static async Task StageAllSalesReturnLineKeysAsync(");
        Assert.Contains("counters.Deleted += run.CascadedSalesReturnLineDeletes;", returnMethod);

        var salesMethod = Slice(Runner, "private async Task<SyncTableCounts> SyncSalesLinesAsync(", "private static void AddRejectedLinePair(");
        Assert.Contains("counters.Deleted += run.CascadedSalesLineDeletes;", salesMethod);

        var documentsMethod = Slice(Runner, "private async Task<SyncTableCounts> SyncSalesDocumentsAsync(", "private static async Task StageAllSalesDocumentKeysAsync(");
        Assert.Contains("run.CascadedSalesLineDeletes += salesLines;", documentsMethod);
        Assert.Contains("run.CascadedSalesReturnLineDeletes += returnLines;", documentsMethod);
        Assert.Contains("var (documents, salesLines, returnLines) = await DeleteRejectedSalesDocumentsAsync(", documentsMethod);
        Assert.Contains("var (documents, salesLines, returnLines) = await DeleteUnseenSalesDocumentsAsync(", documentsMethod);

        foreach (var name in new[] { "DeleteUnseenSalesDocumentsSql", "DeleteRejectedSalesDocumentsSql" })
        {
            var body = Normalize(SqlConstBody(Runner, name));
            Assert.Contains("(SELECT count(*) FROM mabna.sales_line l WHERE l.document_id IN (SELECT g.document_id FROM gone g))", body);
            Assert.Contains("(SELECT count(*) FROM mabna.sales_return_line l WHERE l.document_id IN (SELECT g.document_id FROM gone g))", body);
            Assert.Equal(2, Count(body, "SELECT count(*) FROM mabna.sales_"));
        }

        Assert.Contains("private static async Task<(int Documents, int SalesLines, int ReturnLines)> ReadSalesDeleteCountsAsync(", Runner);
    }

    [Fact]
    public void Return_lines_have_no_null_price_leniency_and_reject_a_null_amount_factor()
    {
        var map = MergedExampleMap();
        var mapper = new SalesRowMapper(new SalesMapping(map, isProduction: false));

        var nullPrice = mapper.MapReturnLine(SourceRow.Create(
            ["SimDocYear", "SimDocNo", "SimDocSerial", "SimLineId", "SimProductId", "SimQuantity", "SimPrice", "SimLineDiscount"],
            [(short)1404, 1005, 2, 801, 501, 3m, null, 0m]));
        Assert.Null(nullPrice.Record);
        Assert.Equal(SalesRowMapper.AmountInvalid, nullPrice.RejectReason);

        // The return-line sync path rejects the mapped row (no zero-amount leniency) and its
        // upsert never carries a NULL-price flag.
        var method = Slice(Runner, "private async Task<SyncTableCounts> SyncSalesReturnLinesAsync(", "private static async Task StageAllSalesReturnLineKeysAsync(");
        Assert.Contains("var mapped = mapper.MapReturnLine(row);", method);
        Assert.Contains("if (mapped.RejectReason is not null)", method);
        Assert.Contains("counters.Reject(mapped.RejectReason, keyText);", method);
        Assert.DoesNotContain("PriceWasNull", method, StringComparison.Ordinal);
        Assert.DoesNotContain("price_was_null", SqlConstBody(Runner, "UpsertSalesReturnLineSql"), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Product_delete_detaches_and_relink_restores_both_line_tables()
    {
        var detachInvoice = Normalize(SqlConstBody(Runner, "DetachSalesLineProductSql"));
        var detachReturn = Normalize(SqlConstBody(Runner, "DetachSalesReturnLineProductSql"));
        Assert.Equal(detachInvoice.Replace("sales_line", "sales_return_line"), detachReturn);

        var deletePath = Slice(Runner, "private static async Task<int> DeleteUnseenMastersAsync(", "// ---------------------------------------------------------------- headers");
        var invoiceDetach = deletePath.IndexOf("DetachSalesLineProductSql", StringComparison.Ordinal);
        var returnDetach = deletePath.IndexOf("DetachSalesReturnLineProductSql", StringComparison.Ordinal);
        var productDelete = deletePath.IndexOf("DeleteProductSql", StringComparison.Ordinal);
        Assert.True(invoiceDetach >= 0 && returnDetach > invoiceDetach && productDelete > returnDetach,
            "both sales line tables must be detached before the product delete");

        var relink = Slice(Runner, "private static readonly string[] RelinkSalesSqls =", "/// <summary>Upsert of a financial table");
        Assert.Contains("UPDATE mabna.sales_line l", relink);
        Assert.Contains("UPDATE mabna.sales_return_line l", relink);
        Assert.Contains("SET product_id = (SELECT pr.product_id FROM mabna.product pr WHERE pr.source_key = l.product_source_key)", relink);
        Assert.Equal(2, Count(relink, "SET product_id = (SELECT pr.product_id FROM mabna.product pr WHERE pr.source_key = l.product_source_key)"));
    }
}
