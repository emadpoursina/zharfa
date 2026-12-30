namespace Zharfa.Api.Tests.Purchasing;

using System.Reflection;
using System.Text.RegularExpressions;
using Zharfa.Api.Mabna;
using Zharfa.Api.Mabna.Sync;
using Zharfa.Api.Purchasing;

/// <summary>
/// Spec 011 US1 (T038): named Release 1 purchasing-path regression suite. Purchase line sync
/// skips return lines in the shared inventory-line table with a note and zero rejects, purchase
/// mapping/mapper behavior and the Release 1 Overview/reconcile payload/path stay unchanged.
/// Pure: source assertions and pure mapping tests, no database or network.
/// </summary>
public class Release1PurchasingPathTests
{
    private static readonly string Runner =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "SyncRunner.cs"));

    private static readonly string OverviewService =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "PurchasingOverviewService.cs"));

    private static readonly string SalesReconciliationSource =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "SalesReconciliation.cs"));

    private static readonly string PurchaseMapPath =
        Path.Combine(AppContext.BaseDirectory, "example", "purchase-source-map.example.json");

    private static string Slice(string source, string start, string end)
    {
        var from = source.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, $"missing source marker: {start}");
        var to = source.IndexOf(end, from + start.Length, StringComparison.Ordinal);
        Assert.True(to > from, $"missing source end marker: {end}");
        return source[from..to];
    }

    [Fact]
    public void Release1PurchasingPath_purchase_line_sync_skips_return_lines_without_rejects()
    {
        var syncLines = Slice(Runner,
            "private async Task<SyncTableCounts> SyncLinesAsync(",
            "private static async Task<(int Inserted, int Updated)> UpsertLinesAsync(");

        // Unchanged Release 1 core: purchase mapping/mapper/table load and counters.
        Assert.Contains("var source = run.Mapping.Line;", syncLines);
        Assert.Contains("var counters = new TableCounters(LogicalTables.Line);", syncLines);
        Assert.Contains("var documents = await LoadDocumentIndexAsync(run, cancellationToken);", syncLines);
        Assert.Contains("run.Mapper.MapLine(row)", syncLines);
        Assert.DoesNotContain("SalesMapping", syncLines);
        Assert.DoesNotContain("SalesReturnLine", syncLines);
        Assert.DoesNotContain("sales_return_line", syncLines);

        // Shared inventory-line rows whose document is not a synced purchase document are skipped
        // before mapping with a note, never a reject, and the change/reject path is not reached.
        var documentLookup = syncLines.IndexOf("var documentKey = PurchaseRowMapper.KeyOf(row, source.DocumentKey);", StringComparison.Ordinal);
        var skipCondition = syncLines.IndexOf("if (documentKey is not null &&", StringComparison.Ordinal);
        var note = syncLines.IndexOf("counters.Note(\"non-purchase-document\");", StringComparison.Ordinal);
        var continueAfterNote = syncLines.IndexOf("continue;", note, StringComparison.Ordinal);
        var mapLine = syncLines.IndexOf("run.Mapper.MapLine(row)", StringComparison.Ordinal);
        var reject = syncLines.IndexOf("counters.Reject(", StringComparison.Ordinal);

        Assert.True(documentLookup >= 0 && skipCondition > documentLookup && note > skipCondition &&
                    continueAfterNote > note && mapLine > continueAfterNote && reject > mapLine,
            "purchase line foreign rows must be skipped with the note before mapping/reject counting");
        Assert.DoesNotContain("Reject", syncLines[note..continueAfterNote], StringComparison.Ordinal);

        // Notes are stored separately from rejects, so the rejection budget never counts them.
        Assert.Contains("public void Note(string code) => Count(_notes, code);", Runner);
        Assert.Contains("Rejected++;", Runner);
        Assert.Contains("EnsureWithinRejectLimit(run.Request.MaxRejectedRows)", syncLines);
    }

    [Fact]
    public void Release1PurchasingPath_purchase_mapping_and_mapper_behavior_is_unchanged()
    {
        var load = SourceMap.LoadFromFile(PurchaseMapPath);
        Assert.True(load.IsValid, string.Join("; ", load.Problems.Select(p => p.Code)));

        var mapping = new PurchaseMapping(load.Map!, isProduction: false);
        Assert.Equal("dbo.SimInvDocItem", mapping.Line.Object);
        Assert.Equal("ItemID", mapping.Line.Key);
        Assert.Equal(["DocID"], mapping.Line.DocumentKey);
        Assert.Equal("PrdID", mapping.Line.ProductKey);
        Assert.Equal("SimQuantity", mapping.Line.Quantity);
        Assert.Equal(["SimLineAmount"], mapping.Line.Gross);
        Assert.Equal("abs", mapping.Line.GrossSign);
        Assert.Equal("Disc", mapping.Line.LineDiscount);
        Assert.Equal("Vat", mapping.Line.Vat);

        var mapper = new PurchaseRowMapper(mapping);
        var row = SourceRow.Create(
            ["ItemID", "DocID", "PrdID", "SimQuantity", "SimLineAmount", "Disc", "Vat"],
            [101, 1001, 1, 10m, 8_000_000m, 50_000m, 64_000m]);
        var mapped = mapper.MapLine(row);
        Assert.Null(mapped.RejectReason);
        Assert.Equal(new LineRecord("1001", "101", "1", 10m, 8_000_000m, 50_000m, 64_000m), mapped.Record);

        // Existing rejection/sign behavior stays unchanged.
        var negative = mapper.MapLine(SourceRow.Create(
            ["ItemID", "DocID", "PrdID", "SimQuantity", "SimLineAmount"],
            [102, 1001, 1, 1m, -5m]));
        Assert.Null(negative.RejectReason);
        Assert.Equal(5m, negative.Record!.GrossAmount); // amountSign abs

        var invalid = mapper.MapLine(SourceRow.Create(
            ["ItemID", "DocID", "PrdID", "SimQuantity", "SimLineAmount"],
            [103, 1001, 1, 1m, "not-a-number"]));
        Assert.Equal(PurchaseRowMapper.AmountInvalid, invalid.RejectReason);
    }

    [Fact]
    public void Release1PurchasingPath_overview_payload_and_purchasing_queries_are_unchanged()
    {
        static IReadOnlyList<string> PropertiesOf(Type type) =>
            type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Select(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..])
                .ToList();

        Assert.Equal(
            ["net", "gross", "returns", "vat", "vatInvoice", "vatReturn"],
            PropertiesOf(typeof(OverviewTotals)));
        Assert.Equal(
            ["month", "monthLabel", "dataLabel", "lastSuccessfulSync", "currency", "currencyLabel",
             "discountBasis", "totals", "comparison", "trend", "activeVendors", "topVendors",
             "topProducts", "unavailable", "dataQuality", "sales"],
            PropertiesOf(typeof(PurchasingOverviewResult)));

        Assert.Contains("SELECT gross, returns, net, vat_invoice, vat_return, vat ", OverviewService);
        Assert.Contains("FROM mabna.fn_purchase_totals(@year::smallint, @month::smallint, NULL::text, NULL::text, @basis::text)", OverviewService);
        Assert.Contains("FROM mabna.fn_purchase_trend(@year::smallint, @month::smallint, @months::int, @basis::text)", OverviewService);
        Assert.Contains("SELECT mabna.fn_active_vendors(@year::smallint, @month::smallint)", OverviewService);
        Assert.Contains("FROM mabna.fn_top_vendors(@year::smallint, @month::smallint, @limit::int, @basis::text)", OverviewService);
        Assert.Contains("FROM mabna.fn_top_products(@year::smallint, @month::smallint, @limit::int, @basis::text)", OverviewService);

        // Sales fault isolation stays wrapped around the sales section only.
        Assert.Contains("GetSalesSectionAsync(", OverviewService);
        Assert.Contains("catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)", OverviewService);
        Assert.Contains("FaultedSalesSection(month)", OverviewService);
        Assert.DoesNotContain("mabna.fn_sales_totals", OverviewService); // sales lives in SalesOverviewService
    }

    [Fact]
    public void Release1PurchasingPath_reconcile_purchasing_and_vendor_balance_commands_are_unchanged()
    {
        Assert.NotNull(ReconcileCommandLine.Parse(["reconcile", "purchasing", "--month", "1405-07"]).Command);
        Assert.NotNull(ReconcileCommandLine.ParseVendorBalance(["reconcile", "vendor-balance", "--month", "1405-07"]).Command);

        // The sales parser still refuses the Release 1 commands and vice versa.
        Assert.NotNull(ReconcileCommandLine.ParseSales(["reconcile", "purchasing", "--month", "1405-07"]).Error);
        Assert.NotNull(ReconcileCommandLine.Parse(["reconcile", "sales", "--month", "1405-07"]).Error);

        // Default (Release 1) unavailable handling stays pass, unlike strict sales.
        var comparison = ReconciliationComparator.Compare("net", null, null, SalesMetricAvailability.SourceItemUnverified);
        Assert.Equal(ReconcileOutcome.Unavailable, comparison.Outcome);
        var report = new ReconciliationReport(
            "1405-07", "none", null, "line", "demo",
            [comparison], StrictUnavailable: false);
        Assert.Equal(ReconcileOutcome.Pass, report.Outcome);
        Assert.False(report.SignOffBlocked);
        Assert.Equal(0, report.ExitCode);

        // The sales reconciliation source still owns sales only; Release 1 has its own reconcilers.
        Assert.DoesNotContain("fn_purchase_totals", SalesReconciliationSource);
        Assert.Contains("fn_sales_totals", SalesReconciliationSource);
    }

    [Fact]
    public void Release1PurchasingPath_0015_keeps_release1_fingerprint_branches_and_tables_verbatim()
    {
        var migration0015 = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "migrations", "0015_sales_returns_and_tax.sql"));
        var migration0007 = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "migrations", "0007_purchasing_reports.sql"));

        Assert.DoesNotContain("ALTER TABLE mabna.purchase_", migration0015);
        Assert.DoesNotContain("ALTER TABLE mabna.vendor", migration0015);
        Assert.DoesNotContain("CREATE OR REPLACE FUNCTION mabna.fn_purchase_", migration0015);
        Assert.DoesNotContain("DROP FUNCTION IF EXISTS mabna.fn_purchase_", migration0015);

        var body0007 = FingerprintBody(migration0007);
        var body0015 = FingerprintBody(migration0015);
        var branches0007 = body0007.Split("UNION ALL", StringSplitOptions.RemoveEmptyEntries).Select(b => b.Trim()).ToList();
        var branches0015 = body0015.Split("UNION ALL", StringSplitOptions.RemoveEmptyEntries).Select(b => b.Trim()).ToList();
        Assert.True(branches0015.Count >= branches0007.Count);
        for (var i = 0; i < branches0007.Count; i++)
        {
            Assert.Equal(branches0007[i], branches0015[i]);
        }

        var flattened = Regex.Replace(body0015, @"\s+", " ");
        Assert.Contains("concat_ws('|', source_key, name_fa, is_active_source::text, code)", flattened);
        Assert.Contains("concat_ws('|', source_key, name_fa, drug_group_key)", flattened);
        Assert.Contains("l.vat_amount::text", flattened);
        Assert.Contains("FROM mabna.purchase_line l", flattened);
    }

    private static string FingerprintBody(string text)
    {
        var marker = "CREATE OR REPLACE FUNCTION mabna.fn_sync_fingerprint()";
        var start = text.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, "fn_sync_fingerprint is missing");
        var bodyStart = text.IndexOf("AS $$", start, StringComparison.Ordinal) + 4;
        var terminator = text.IndexOf("\n$$;", bodyStart, StringComparison.Ordinal);
        Assert.True(terminator > bodyStart, "fn_sync_fingerprint body is not closed");
        return text[bodyStart..terminator];
    }
}
