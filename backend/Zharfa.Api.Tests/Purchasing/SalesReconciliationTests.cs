namespace Zharfa.Api.Tests.Purchasing;

using System.Text.Json;
using System.Text.Json.Nodes;
using Zharfa.Api.Mabna.Sync;
using Zharfa.Api.Purchasing;

/// <summary>
/// T034 (spec 010, US4): <c>reconcile sales</c> parsing, the comparator's outcome vocabulary, and the
/// strict-unavailable flag (sales-only): an unavailable metric blocks sign-off, the run outcome is
/// not pass (precedence error &gt; mismatch &gt; unavailable &gt; pass), and the exit is non-zero —
/// while the default comparator and <c>reconcile purchasing</c>/<c>reconcile vendor-balance</c>
/// behavior stays unchanged. Pure: no database, no network.
/// </summary>
public class SalesReconciliationTests
{
    // ---- parsing ----

    private static ReconcileCommand Parse(params string[] args)
    {
        var result = ReconcileCommandLine.ParseSales(args);
        Assert.NotNull(result.Command);
        return result.Command!;
    }

    private static string? ParseError(params string[] args)
    {
        var result = ReconcileCommandLine.ParseSales(args);
        return result.Command is null ? result.Error : null;
    }

    [Fact]
    public void The_sales_command_parses_its_month_and_defaults()
    {
        var command = Parse("reconcile", "sales", "--month", "1405-07");

        Assert.Equal(1405, command.Year);
        Assert.Equal(7, command.Month);
        Assert.Equal("1405-07", command.MonthText);
        Assert.Equal("none", command.FilterKind);
        Assert.Null(command.FilterValue);
        Assert.Null(command.Basis); // defaults to the configured/map basis at run time
        Assert.False(command.ShowAmounts);
    }

    [Theory]
    [InlineData("۱۴۰۵-۰۷")]
    [InlineData("1405-7")]
    public void The_month_accepts_persian_digits_and_single_digit_months(string month)
    {
        var command = Parse("reconcile", "sales", "--month", month);

        Assert.Equal(1405, command.Year);
        Assert.Equal(7, command.Month);
    }

    [Fact]
    public void The_pharmacy_filter_maps_to_its_filter_kind()
    {
        var command = Parse("reconcile", "sales", "--month", "1405-07", "--pharmacy", "31|77");

        Assert.Equal("pharmacy", command.FilterKind);
        Assert.Equal("31|77", command.FilterValue);
    }

    [Fact]
    public void The_product_filter_maps_to_its_filter_kind()
    {
        var command = Parse("reconcile", "sales", "--month", "1405-07", "--product", "501");

        Assert.Equal("product", command.FilterKind);
        Assert.Equal("501", command.FilterValue);
    }

    [Fact]
    public void Pharmacy_and_product_are_mutually_exclusive()
    {
        Assert.NotNull(ParseError("reconcile", "sales", "--month", "1405-07", "--pharmacy", "P", "--product", "X"));
    }

    [Theory]
    [InlineData("line")]
    [InlineData("lineAndDocument")]
    [InlineData("LINE")]
    public void The_basis_option_accepts_the_two_known_values(string basis)
    {
        var command = Parse("reconcile", "sales", "--month", "1405-07", "--basis", basis);

        Assert.NotNull(command.Basis);
        Assert.Contains(command.Basis, new[] { SalesDiscountBasis.Line, SalesDiscountBasis.LineAndDocument });
    }

    [Fact]
    public void ShowAmounts_parses()
    {
        var command = Parse("reconcile", "sales", "--month", "1405-07", "--show-amounts");

        Assert.True(command.ShowAmounts);
    }

    [Theory]
    [InlineData("reconcile", "sales")]                                     // no month
    [InlineData("reconcile", "sales", "--month", "1405-13")]                // month out of range
    [InlineData("reconcile", "sales", "--month", "1405/07")]                 // wrong shape
    [InlineData("reconcile", "sales", "--month")]                           // missing value
    [InlineData("reconcile", "sales", "--month", "1405-07", "--basis", "documentOnly")] // unknown basis
    [InlineData("reconcile", "sales", "--month", "1405-07", "--vendor", "V")] // purchasing-only option
    [InlineData("reconcile", "sales", "--month", "1405-07", "--nope")]      // unknown option
    [InlineData("reconcile", "sales", "--month", "1405-07", "--month", "1405-08")] // repeated
    public void Invalid_usage_reports_an_error_for_exit_two(params string[] args)
    {
        Assert.NotNull(ParseError(args));
    }

    [Fact]
    public void The_other_commands_still_parse()
    {
        // Release 1 behavior: purchasing and vendor-balance keep their own parsers.
        var purchasing = ReconcileCommandLine.Parse(["reconcile", "purchasing", "--month", "1405-07"]);
        Assert.NotNull(purchasing.Command);

        var balance = ReconcileCommandLine.ParseVendorBalance(["reconcile", "vendor-balance", "--month", "1405-07"]);
        Assert.NotNull(balance.Command);

        // The sales parse refuses the other subcommands and vice versa.
        Assert.NotNull(ReconcileCommandLine.ParseSales(["reconcile", "purchasing", "--month", "1405-07"]).Error);
        Assert.NotNull(ReconcileCommandLine.Parse(["reconcile", "sales", "--month", "1405-07"]).Error);
        Assert.NotNull(ReconcileCommandLine.ParseVendorBalance(["reconcile", "sales", "--month", "1405-07"]).Error);
    }

    // ---- comparator outcomes ----

    [Fact]
    public void Equal_totals_pass_with_difference_zero()
    {
        var comparison = ReconciliationComparator.Compare("net", 100m, 100m, unavailableReason: null);

        Assert.Equal(ReconcileOutcome.Pass, comparison.Outcome);
        Assert.Equal(0m, comparison.Difference);
    }

    [Fact]
    public void The_difference_is_system_minus_source()
    {
        var comparison = ReconciliationComparator.Compare("gross", 90m, 100m, unavailableReason: null);

        Assert.Equal(ReconcileOutcome.Mismatch, comparison.Outcome);
        Assert.Equal(-10m, comparison.Difference);
    }

    [Fact]
    public void A_missing_side_is_an_error_not_a_mismatch()
    {
        var comparison = ReconciliationComparator.Compare("vat", null, 10m, unavailableReason: null);

        Assert.Equal(ReconcileOutcome.Error, comparison.Outcome);
    }

    [Fact]
    public void An_unavailable_metric_is_listed_not_compared()
    {
        var comparison = ReconciliationComparator.Compare("net", null, null, unavailableReason: SalesMetricAvailability.SourceItemUnverified);

        Assert.Equal(ReconcileOutcome.Unavailable, comparison.Outcome);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, comparison.UnavailableReason);
        Assert.Null(comparison.System);
        Assert.Null(comparison.Source);
    }

    // ---- the strict-unavailable flag (sales) vs the default (Release 1) ----

    private static ReconciliationReport Report(
        bool strict,
        params (string Metric, string Outcome)[] results)
    {
        var comparisons = results
            .Select(r => r.Outcome == ReconcileOutcome.Unavailable
                ? new MetricComparison(r.Metric, null, null, null, r.Outcome, SalesMetricAvailability.SourceItemUnverified)
                : new MetricComparison(r.Metric, 1m, 1m, 0m, r.Outcome))
            .ToList();
        return new ReconciliationReport("1405-07", "none", null, "lineAndDocument", "demo", comparisons, StrictUnavailable: strict);
    }

    [Fact]
    public void Sales_unavailable_blocks_sign_off_and_keeps_the_outcome_not_pass()
    {
        var report = Report(strict: true,
            ("net", ReconcileOutcome.Unavailable),
            ("gross", ReconcileOutcome.Unavailable),
            ("returns", ReconcileOutcome.Unavailable),
            ("discounts", ReconcileOutcome.Unavailable),
            ("vat", ReconcileOutcome.Unavailable));

        Assert.Equal(ReconcileOutcome.Unavailable, report.Outcome);
        Assert.True(report.SignOffBlocked);
        Assert.Equal(1, report.ExitCode);
    }

    [Fact]
    public void The_default_comparator_keeps_unavailable_alone_as_pass()
    {
        var report = Report(strict: false, ("net", ReconcileOutcome.Unavailable));

        Assert.Equal(ReconcileOutcome.Pass, report.Outcome);
        Assert.False(report.SignOffBlocked);
        Assert.Equal(0, report.ExitCode);
    }

    [Fact]
    public void The_outcome_precedence_is_error_mismatch_unavailable_pass()
    {
        Assert.Equal(ReconcileOutcome.Error, Report(strict: true,
            ("net", ReconcileOutcome.Unavailable), ("gross", ReconcileOutcome.Mismatch), ("vat", ReconcileOutcome.Error)).Outcome);
        Assert.Equal(ReconcileOutcome.Mismatch, Report(strict: true,
            ("net", ReconcileOutcome.Unavailable), ("gross", ReconcileOutcome.Mismatch), ("vat", ReconcileOutcome.Pass)).Outcome);
        Assert.Equal(ReconcileOutcome.Unavailable, Report(strict: true,
            ("net", ReconcileOutcome.Unavailable), ("gross", ReconcileOutcome.Pass), ("vat", ReconcileOutcome.Pass)).Outcome);
        Assert.Equal(ReconcileOutcome.Pass, Report(strict: true,
            ("net", ReconcileOutcome.Pass), ("gross", ReconcileOutcome.Pass)).Outcome);
    }

    [Fact]
    public void The_exit_codes_are_zero_pass_one_mismatch_or_unavailable_two_error()
    {
        Assert.Equal(0, Report(strict: true, ("net", ReconcileOutcome.Pass), ("vat", ReconcileOutcome.Pass)).ExitCode);
        Assert.Equal(1, Report(strict: true, ("net", ReconcileOutcome.Mismatch)).ExitCode);
        Assert.Equal(1, Report(strict: true, ("net", ReconcileOutcome.Unavailable)).ExitCode);
        Assert.Equal(2, Report(strict: true, ("net", ReconcileOutcome.Error)).ExitCode);
        Assert.Equal(2, ReconciliationReport.Failed("1405-07", "none", null, null, "demo", "no sync").ExitCode);
    }

    [Fact]
    public void The_sales_metrics_are_five_with_their_filter_kinds()
    {
        // One row per metric: net, gross, returns, discounts, vat (contracts/cli-and-config.md §1);
        // a pharmacy run logs filter_kind=pharmacy, a product run product, no filter none.
        Assert.Equal(["net", "gross", "returns", "discounts", "vat"], SalesReconcileMetrics.All);

        var command = Parse("reconcile", "sales", "--month", "1405-07", "--pharmacy", "P1");
        Assert.Equal("pharmacy", command.FilterKind);
        command = Parse("reconcile", "sales", "--month", "1405-07", "--product", "X1");
        Assert.Equal("product", command.FilterKind);
    }

    // ---- the printed line ----

    [Fact]
    public void The_json_line_hides_amounts_in_production_unless_showAmounts()
    {
        var comparisons = new List<MetricComparison>
        {
            new("net", 123.45m, 123.45m, 0m, ReconcileOutcome.Pass),
        };
        var production = new ReconciliationReport("1405-07", "none", null, "line", "production", comparisons);
        var line = JsonDocument.Parse(production.ToJsonLine(showAmounts: false));
        var result = line.RootElement.GetProperty("results")[0];
        Assert.False(result.TryGetProperty("system", out _));
        Assert.Equal("pass", result.GetProperty("outcome").GetString());

        var shown = JsonDocument.Parse(production.ToJsonLine(showAmounts: true));
        Assert.Equal("123.4500", shown.RootElement.GetProperty("results")[0].GetProperty("system").GetString());
    }

    [Fact]
    public void The_json_line_carries_the_strict_unavailable_outcome_and_signoff()
    {
        var comparisons = new List<MetricComparison>
        {
            new("net", null, null, null, ReconcileOutcome.Unavailable, SalesMetricAvailability.SourceItemUnverified),
        };
        var report = new ReconciliationReport("1405-07", "pharmacy", "P1", "lineAndDocument", "production", comparisons, StrictUnavailable: true);

        var line = JsonDocument.Parse(report.ToJsonLine(showAmounts: false));

        Assert.Equal("unavailable", line.RootElement.GetProperty("outcome").GetString());
        Assert.True(line.RootElement.GetProperty("signOffBlocked").GetBoolean());
        Assert.Equal("pharmacy", line.RootElement.GetProperty("filter").GetProperty("kind").GetString());
        Assert.Equal("P1", line.RootElement.GetProperty("filter").GetProperty("value").GetString());
    }

    // ---- T086 (tester flow6): the VAT-unavailable path ----

    [Fact]
    public void Vat_unmapped_keeps_the_other_metrics_compared_and_exits_one()
    {
        // The report ComputeAsync must produce when salesLine.vat is unmapped (the candidate map
        // keeps it unknown): the system side is still read, so net/gross/returns/discounts are
        // compared (pass when equal), vat alone is listed unavailable, the run outcome is not pass
        // and the CLI exits 1 (contracts/cli-and-config.md §1 items 5 and 7). With the old guard
        // the four line-amount metrics got a null system side and were reported `error` (exit 2).
        var results = new List<MetricComparison>
        {
            ReconciliationComparator.Compare(SalesReconcileMetrics.Net, 100m, 100m, unavailableReason: null),
            ReconciliationComparator.Compare(SalesReconcileMetrics.Gross, 100m, 100m, unavailableReason: null),
            ReconciliationComparator.Compare(SalesReconcileMetrics.Returns, 10m, 10m, unavailableReason: null),
            ReconciliationComparator.Compare(SalesReconcileMetrics.Discounts, 5m, 5m, unavailableReason: null),
            ReconciliationComparator.Compare(SalesReconcileMetrics.Vat, null, null, unavailableReason: SalesMetricAvailability.SourceItemUnmapped),
        };

        var report = new ReconciliationReport(
            "1404-01", "none", null, "lineAndDocument", "demo", results, StrictUnavailable: true);

        Assert.Equal(ReconcileOutcome.Pass, results[0].Outcome);
        Assert.Equal(ReconcileOutcome.Pass, results[1].Outcome);
        Assert.Equal(ReconcileOutcome.Pass, results[2].Outcome);
        Assert.Equal(ReconcileOutcome.Pass, results[3].Outcome);
        Assert.Equal(ReconcileOutcome.Unavailable, results[4].Outcome);
        Assert.Equal(SalesMetricAvailability.SourceItemUnmapped, results[4].UnavailableReason);

        Assert.Equal(ReconcileOutcome.Unavailable, report.Outcome);
        Assert.True(report.SignOffBlocked);
        Assert.Equal(1, report.ExitCode);
    }

    [Fact]
    public void The_system_side_is_read_whenever_any_metric_is_comparable()
    {
        // The fix itself, pinned at the source (a live ComputeAsync needs a database): the guard for
        // reading the system totals is "any metric comparable", not "vat comparable". With the old
        // `hasVat = reasons[4] is null` guard a map with salesLine.vat unmapped read no system
        // totals, and the comparator turned the null system side into `error` (exit 2) for every
        // line-amount metric.
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "SalesReconciliation.cs"));

        Assert.Contains("var anyComparable = reasons.Any(reason => reason is null);", text);
        Assert.DoesNotContain("var hasVat = reasons[4] is null;", text);

        var call = text.IndexOf("await ReadSystemTotalsAsync(command", StringComparison.Ordinal);
        Assert.True(call >= 0, "the system totals read is missing");
        var guard = text.LastIndexOf("anyComparable", call, StringComparison.Ordinal);
        Assert.True(guard >= 0, "the system totals read must be guarded by anyComparable");
    }
    // ---- spec 011 header tax, independent return lines, stale copy and product-filter VAT ----

    private static SourceMap MergedExampleMap(Action<JsonObject>? edit = null, bool confirmed = false)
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

        purchase["salesDiscountBasis"] = sales["salesDiscountBasis"]!.DeepClone();
        purchase["productMaster"] = sales["productMaster"]!.DeepClone();
        purchase["customerTypes"] = sales["customerTypes"]!.DeepClone();
        if (confirmed)
        {
            ConfirmAllStatuses(purchase);
        }

        edit?.Invoke(purchase);
        var result = SourceMap.Parse(purchase.ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        return result.Map!;
    }

    private static void ConfirmAllStatuses(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                if (obj["status"] is JsonValue value && value.TryGetValue<string>(out var status) &&
                    status == "candidate")
                {
                    obj["status"] = "confirmed";
                }

                foreach (var property in obj.ToList())
                {
                    ConfirmAllStatuses(property.Value);
                }

                break;
            case JsonArray array:
                foreach (var item in array)
                {
                    ConfirmAllStatuses(item);
                }

                break;
        }
    }

    [Fact]
    public void A_product_filter_records_vat_unavailable_and_keeps_the_other_four_metrics_available()
    {
        var map = MergedExampleMap();

        var product = SalesReconciliation.MetricReasons(map, isProduction: false, "lineAndDocument", copyCurrent: true, "product");
        Assert.Equal(SalesReconcileMetrics.All.Count, product.Count);
        Assert.Equal(SalesMetricAvailability.SourceItemUnmapped, product[4]);
        for (var i = 0; i < 4; i++)
        {
            Assert.Null(product[i]);
        }

        // No filter and a pharmacy filter select whole documents, so header tax (VAT) stays comparable.
        Assert.All(SalesReconciliation.MetricReasons(map, false, "lineAndDocument", true, "none"), Assert.Null);
        Assert.All(SalesReconciliation.MetricReasons(map, false, "lineAndDocument", true, "pharmacy"), Assert.Null);
    }

    [Fact]
    public void A_product_filter_run_is_not_pass_and_exits_one()
    {
        var reasons = SalesReconciliation.MetricReasons(
            MergedExampleMap(), isProduction: false, "lineAndDocument", copyCurrent: true, filterKind: "product");
        var results = SalesReconcileMetrics.All
            .Select((metric, i) => ReconciliationComparator.Compare(
                metric, reasons[i] is null ? 1m : null, reasons[i] is null ? 1m : null, reasons[i]))
            .ToList();
        var report = new ReconciliationReport("1404-01", "product", "501", "lineAndDocument", "demo", results, StrictUnavailable: true);

        Assert.Equal(ReconcileOutcome.Unavailable, results[4].Outcome);
        Assert.Equal(ReconcileOutcome.Pass, results[0].Outcome);
        Assert.Equal(ReconcileOutcome.Unavailable, report.Outcome);
        Assert.True(report.SignOffBlocked);
        Assert.Equal(1, report.ExitCode);
    }

    [Fact]
    public void A_stale_copy_marks_all_five_metrics_resync_required_and_not_pass()
    {
        var map = MergedExampleMap();
        var reasons = SalesReconciliation.MetricReasons(map, isProduction: false, "lineAndDocument", copyCurrent: false, "none");

        Assert.All(reasons, reason => Assert.Equal(SalesMetricAvailability.ResyncRequired, reason));

        var results = SalesReconcileMetrics.All
            .Select((metric, i) => ReconciliationComparator.Compare(metric, null, null, reasons[i]))
            .ToList();
        var report = new ReconciliationReport("1404-01", "none", null, "lineAndDocument", "demo", results, StrictUnavailable: true);

        Assert.All(results, result =>
        {
            Assert.Equal(ReconcileOutcome.Unavailable, result.Outcome);
            Assert.Equal(SalesMetricAvailability.ResyncRequired, result.UnavailableReason);
        });
        Assert.Equal(ReconcileOutcome.Unavailable, report.Outcome);
        Assert.True(report.SignOffBlocked);
        Assert.Equal(1, report.ExitCode);
    }

    [Fact]
    public void An_unverified_return_tax_blanks_only_vat_in_availability()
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

        purchase["salesDiscountBasis"] = sales["salesDiscountBasis"]!.DeepClone();
        purchase["productMaster"] = sales["productMaster"]!.DeepClone();
        purchase["customerTypes"] = sales["customerTypes"]!.DeepClone();
        purchase["entities"]!["salesReturn"]!["tax"]!["status"] = "unknown";
        var map = SourceMap.Parse(purchase.ToJsonString()).Map!;

        var reasons = SalesReconciliation.MetricReasons(map, isProduction: false, "lineAndDocument", copyCurrent: true, "none");

        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, reasons[4]);
        for (var i = 0; i < 4; i++)
        {
            Assert.Null(reasons[i]);
        }
    }

    [Fact]
    public void The_source_side_reads_invoice_and_return_lines_independently_and_shares_no_sql()
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "SalesReconciliation.cs"));

        Assert.Contains("ReadInvoiceLinesAsync(", text, StringComparison.Ordinal);
        Assert.Contains("ReadReturnLinesAsync(", text, StringComparison.Ordinal);
        Assert.Contains("mapping.SalesReturnLine", text, StringComparison.Ordinal);
        Assert.Contains("mapper.MapReturnLine", text, StringComparison.Ordinal);
        Assert.Contains("mapping.SalesInvoice!.Tax is not null && mapping.SalesReturn!.Tax is not null", text, StringComparison.Ordinal);
        Assert.Contains("documentKey is null || !returnKeys.Contains(documentKey)", text, StringComparison.Ordinal);
        Assert.Contains("documentKey is not null && !invoiceKeys.Contains(documentKey)", text, StringComparison.Ordinal);
        Assert.Contains("SalesCopyStateReader.ReadAsync", text, StringComparison.Ordinal);
        Assert.Contains("reader.IsDBNull(4)", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ReadSalesCopyFormatAsync", text, StringComparison.Ordinal);
        Assert.DoesNotContain("StoredDataSql", text, StringComparison.Ordinal);

        // Source reads go through IMabnaReader/KeysetPager, never SQL on the synced line tables,
        // and share no SQL with the system-side fn_sales_totals call.
        Assert.DoesNotContain("mabna.sales_line", text, StringComparison.Ordinal);
        Assert.DoesNotContain("mabna.sales_return_line", text, StringComparison.Ordinal);
        var from = text.IndexOf("private async Task<Totals?> ReadSourceTotalsAsync(", StringComparison.Ordinal);
        var to = text.IndexOf("private static async Task<List<SalesDocumentRecord>> ReadHeadersAsync(", from, StringComparison.Ordinal);
        Assert.True(from >= 0 && to > from);
        var sourceRead = text[from..to];
        Assert.DoesNotContain("fn_sales_totals", sourceRead, StringComparison.Ordinal);
        Assert.Contains("ReadPagesAsync(", text, StringComparison.Ordinal);
    }


    // ---- spec 011 T048–T050: per-table signatures and map-reason precedence in reconcile sales ----

    private static SourceMap Release1OnlyMergedMap()
    {
        var purchase = JsonNode.Parse(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "example", "purchase-source-map.example.json")))!.AsObject();
        var result = SourceMap.Parse(purchase.ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        return result.Map!;
    }

    private static IReadOnlyDictionary<string, string> Snapshot(SourceMap map, bool isProduction) =>
        SalesCopySignatures.Build(new SalesMapping(map, isProduction));

    private static IReadOnlyDictionary<string, string> FullSync(
        SourceMap map, IReadOnlyDictionary<string, string>? saved, bool isProduction) =>
        SalesCopySignatures.UpdateAfterFullReads(
            saved, new SalesMapping(map, isProduction), SalesCopySignatures.Tables);

    [Fact]
    public void A_release1_only_map_with_a_stale_marker_reports_map_reasons_not_resync_required()
    {
        var map = Release1OnlyMergedMap();
        var copy = new SalesCopyState(
            CopyCurrent: false,
            SavedSignatures: new Dictionary<string, string>());

        var reasons = SalesReconciliation.MetricReasons(
            map, isProduction: false, "lineAndDocument", copyCurrent: false, filterKind: "none", copyState: copy);

        Assert.All(reasons, reason => Assert.Equal(SalesMetricAvailability.SourceItemUnmapped, reason));
        Assert.DoesNotContain(SalesMetricAvailability.ResyncRequired, reasons);
    }

    [Fact]
    public void Confirming_return_tax_after_sync_marks_vat_unavailable_with_resync_required_and_exits_one()
    {
        var before = MergedExampleMap(root => root["entities"]!["salesReturn"]!["tax"]!["status"] = "unknown");
        var saved = Snapshot(before, isProduction: false);
        var map = MergedExampleMap();
        var copy = new SalesCopyState(CopyCurrent: true, SavedSignatures: saved);

        var reasons = SalesReconciliation.MetricReasons(
            map, isProduction: false, "lineAndDocument", copyCurrent: true, filterKind: "none", copyState: copy);

        Assert.Equal(SalesMetricAvailability.ResyncRequired, reasons[4]);
        for (var i = 0; i < 4; i++)
        {
            Assert.Null(reasons[i]);
        }

        var results = SalesReconcileMetrics.All
            .Select((metric, i) => ReconciliationComparator.Compare(
                metric, reasons[i] is null ? 1m : null, reasons[i] is null ? 1m : null, reasons[i]))
            .ToList();
        var report = new ReconciliationReport("1404-01", "none", null, "lineAndDocument", "demo", results, StrictUnavailable: true);

        Assert.Equal(ReconcileOutcome.Pass, results[0].Outcome);
        Assert.Equal(ReconcileOutcome.Unavailable, results[4].Outcome);
        Assert.Equal(SalesMetricAvailability.ResyncRequired, results[4].UnavailableReason);
        Assert.Equal(ReconcileOutcome.Unavailable, report.Outcome);
        Assert.Equal(1, report.ExitCode);

        // After the forced full sync the signatures match and VAT is available again.
        var syncedCopy = new SalesCopyState(
            CopyCurrent: true, SavedSignatures: FullSync(map, saved, isProduction: false));
        var afterSync = SalesReconciliation.MetricReasons(
            map, isProduction: false, "lineAndDocument", copyCurrent: true, filterKind: "none", copyState: syncedCopy);
        Assert.All(afterSync, reason => Assert.Null(reason));
    }

    [Fact]
    public void A_newly_usable_return_line_marks_only_net_family_metrics_resync_required()
    {
        var before = MergedExampleMap(root => root["entities"]!["salesReturnLine"]!["status"] = "unknown");
        var saved = Snapshot(before, isProduction: false);
        var map = MergedExampleMap();
        var copy = new SalesCopyState(CopyCurrent: true, SavedSignatures: saved);
        var reasons = SalesReconciliation.MetricReasons(
            map, isProduction: false, "lineAndDocument", copyCurrent: true, filterKind: "none", copyState: copy);

        Assert.All(reasons.Take(4), reason => Assert.Equal(SalesMetricAvailability.ResyncRequired, reason));
        Assert.Null(reasons[4]); // VAT stays available
    }

    [Fact]
    public void Reconcile_and_overview_use_the_same_evaluation_and_saved_columns_never_leak()
    {
        var before = MergedExampleMap(root => root["entities"]!["salesInvoice"]!["tax"]!["status"] = "unknown");
        var saved = Snapshot(before, isProduction: false);
        var map = MergedExampleMap();
        var copy = new SalesCopyState(CopyCurrent: true, SavedSignatures: saved);

        var reconcileReasons = SalesReconciliation.MetricReasons(
            map, isProduction: false, "lineAndDocument", copyCurrent: true, filterKind: "none", copyState: copy);
        var availability = SalesMetricAvailability.Evaluate(
            map, isProduction: false, hasSucceededSync: true,
            salesBasis: SalesDiscountBasis.LineAndDocument, copyCurrent: true, copy: copy);

        Assert.Equal(
            availability[SalesMetricAvailability.FigureVat],
            reconcileReasons[SalesReconcileMetrics.All.ToList().IndexOf(SalesReconcileMetrics.Vat)]);
        Assert.Equal(
            availability[SalesMetricAvailability.FigureNet],
            reconcileReasons[SalesReconcileMetrics.All.ToList().IndexOf(SalesReconcileMetrics.Net)]);
        Assert.Equal(SalesMetricAvailability.ResyncRequired, reconcileReasons[4]);
        Assert.Null(reconcileReasons[0]);

        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "SalesReconciliation.cs"));
        Assert.Contains("SalesMetricAvailability.Evaluate", text, StringComparison.Ordinal);
        Assert.DoesNotContain("SavedSignatures", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Sim", copy.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_reconciliation_reads_the_saved_copy_state_through_the_reader()
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "SalesReconciliation.cs"));
        Assert.Contains("SalesCopyStateReader.ReadAsync", text, StringComparison.Ordinal);
        Assert.DoesNotContain("StoredDataSql", text, StringComparison.Ordinal);
    }

    // ---- spec 011 T052/T053: filter key dependency and signature lifecycle ----

    private static IReadOnlyList<MetricComparison> CompareWithReasons(
        IReadOnlyList<string?> reasons, IReadOnlyList<string>? metrics = null)
    {
        var names = metrics ?? SalesReconcileMetrics.All;
        return names.Select((metric, i) => ReconciliationComparator.Compare(
                metric, 0m, 1_000m, reasons[i]))
            .ToList();
    }

    private static void AssertNotPassNoMismatchExitOne(IReadOnlyList<MetricComparison> results)
    {
        Assert.DoesNotContain(results, r => r.Outcome == ReconcileOutcome.Mismatch);
        var report = new ReconciliationReport(
            "1404-01", "pharmacy", "P1", "lineAndDocument", "production", results, StrictUnavailable: true);
        Assert.NotEqual(ReconcileOutcome.Pass, report.Outcome);
        Assert.True(report.SignOffBlocked);
        Assert.Equal(1, report.ExitCode);
    }

    [Theory]
    [InlineData("pharmacy", "salesInvoice", "pharmacyKey")]
    [InlineData("pharmacy", "salesReturn", "pharmacyKey")]
    [InlineData("product", "salesLine", "productKey")]
    [InlineData("product", "salesReturnLine", "productKey")]
    public void A_filtered_reconciliation_candidate_key_is_unavailable_with_map_reason_and_no_mismatch(
        string filterKind, string entity, string field)
    {
        var map = MergedExampleMap(
            root => root["entities"]![entity]![field]!["status"] = "candidate",
            confirmed: true);
        var saved = SalesCopySignatures.Build(new SalesMapping(map, isProduction: true));
        var copy = new SalesCopyState(CopyCurrent: true, SavedSignatures: saved);

        var reasons = SalesReconciliation.MetricReasons(
            map, isProduction: true, "lineAndDocument", copyCurrent: true, filterKind, copy);

        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(SalesMetricAvailability.SourceItemUnverified, reasons[i]);
        }

        Assert.Equal(
            filterKind == "product"
                ? SalesMetricAvailability.SourceItemUnmapped
                : SalesMetricAvailability.SourceItemUnverified,
            reasons[4]);
        AssertNotPassNoMismatchExitOne(CompareWithReasons(reasons));
    }

    [Theory]
    [InlineData("pharmacy", "salesInvoice", "pharmacyKey")]
    [InlineData("pharmacy", "salesReturn", "pharmacyKey")]
    [InlineData("product", "salesLine", "productKey")]
    [InlineData("product", "salesReturnLine", "productKey")]
    public void A_filter_key_confirmed_after_a_sync_that_omitted_it_is_resync_required_and_no_mismatch(
        string filterKind, string entity, string field)
    {
        var before = MergedExampleMap(
            root => root["entities"]![entity]![field]!["status"] = "candidate",
            confirmed: true);
        var saved = SalesCopySignatures.Build(new SalesMapping(before, isProduction: true));
        var map = MergedExampleMap(confirmed: true);
        var copy = new SalesCopyState(CopyCurrent: true, SavedSignatures: saved);

        var reasons = SalesReconciliation.MetricReasons(
            map, isProduction: true, "lineAndDocument", copyCurrent: true, filterKind, copy);

        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(SalesMetricAvailability.ResyncRequired, reasons[i]);
        }

        Assert.Equal(
            filterKind == "product"
                ? SalesMetricAvailability.SourceItemUnmapped
                : SalesMetricAvailability.ResyncRequired,
            reasons[4]);
        AssertNotPassNoMismatchExitOne(CompareWithReasons(reasons));

        // After the forced full sync writes the signatures, pharmacy has all five available and
        // product has four available with VAT still unavailable under a product filter.
        var afterSyncSaved = SalesCopySignatures.UpdateAfterFullReads(
            saved, new SalesMapping(map, isProduction: true), SalesCopySignatures.Tables);
        var afterSync = new SalesCopyState(CopyCurrent: true, SavedSignatures: afterSyncSaved);
        var afterReasons = SalesReconciliation.MetricReasons(
            map, isProduction: true, "lineAndDocument", copyCurrent: true, filterKind, afterSync);

        if (filterKind == "pharmacy")
        {
            Assert.All(afterReasons, Assert.Null);
        }
        else
        {
            for (var i = 0; i < 4; i++)
            {
                Assert.Null(afterReasons[i]);
            }

            Assert.Equal(SalesMetricAvailability.SourceItemUnmapped, afterReasons[4]);
        }
    }

    [Fact]
    public void An_unfiltered_reconciliation_ignores_the_filter_key_item_state()
    {
        // Candidate (unusable in production) header/line key items do not affect an unfiltered run.
        var candidate = MergedExampleMap(
            root =>
            {
                root["entities"]!["salesInvoice"]!["pharmacyKey"]!["status"] = "candidate";
                root["entities"]!["salesLine"]!["productKey"]!["status"] = "candidate";
            },
            confirmed: true);
        var candidateCopy = new SalesCopyState(
            CopyCurrent: true,
            SavedSignatures: SalesCopySignatures.Build(new SalesMapping(candidate, isProduction: true)));
        Assert.All(
            SalesReconciliation.MetricReasons(
                candidate, isProduction: true, "lineAndDocument", copyCurrent: true, "none", candidateCopy),
            Assert.Null);

        // A key confirmed after a sync that omitted it leaves the unfiltered metrics available.
        var before = MergedExampleMap(
            root =>
            {
                root["entities"]!["salesInvoice"]!["pharmacyKey"]!["status"] = "candidate";
                root["entities"]!["salesLine"]!["productKey"]!["status"] = "candidate";
            },
            confirmed: true);
        var saved = SalesCopySignatures.Build(new SalesMapping(before, isProduction: true));
        var map = MergedExampleMap(confirmed: true);
        var copy = new SalesCopyState(CopyCurrent: true, SavedSignatures: saved);
        Assert.All(
            SalesReconciliation.MetricReasons(
                map, isProduction: true, "lineAndDocument", copyCurrent: true, "none", copy),
            Assert.Null);
    }

    // ---- spec 011 T059: each filter ignores the other filter's unusable key ----

    private static IReadOnlyList<MetricComparison> CompareAvailableOrUnavailable(IReadOnlyList<string?> reasons) =>
        SalesReconcileMetrics.All.Select((metric, i) => ReconciliationComparator.Compare(
                metric, reasons[i] is null ? 1m : null, reasons[i] is null ? 1m : null, reasons[i]))
            .ToList();

    [Theory]
    [InlineData("salesInvoice")]
    [InlineData("salesReturn")]
    public void A_product_filter_ignores_an_unusable_header_pharmacy_key(string entity)
    {
        var map = MergedExampleMap(
            root => root["entities"]![entity]!["pharmacyKey"]!["status"] = "candidate",
            confirmed: true);
        var copy = new SalesCopyState(
            CopyCurrent: true,
            SavedSignatures: SalesCopySignatures.Build(new SalesMapping(map, isProduction: true)));

        var reasons = SalesReconciliation.MetricReasons(
            map, isProduction: true, "lineAndDocument", copyCurrent: true, filterKind: "product", copy);

        for (var i = 0; i < 4; i++)
        {
            Assert.Null(reasons[i]);
        }

        Assert.Equal(SalesMetricAvailability.SourceItemUnmapped, reasons[4]);
        AssertNotPassNoMismatchExitOne(CompareAvailableOrUnavailable(reasons));
    }

    [Theory]
    [InlineData("salesInvoice")]
    [InlineData("salesReturn")]
    public void A_product_filter_ignores_a_newly_confirmed_header_pharmacy_key_signature(string entity)
    {
        var before = MergedExampleMap(
            root => root["entities"]![entity]!["pharmacyKey"]!["status"] = "candidate",
            confirmed: true);
        var saved = SalesCopySignatures.Build(new SalesMapping(before, isProduction: true));
        var map = MergedExampleMap(confirmed: true);
        var copy = new SalesCopyState(CopyCurrent: true, SavedSignatures: saved);

        var reasons = SalesReconciliation.MetricReasons(
            map, isProduction: true, "lineAndDocument", copyCurrent: true, filterKind: "product", copy);

        for (var i = 0; i < 4; i++)
        {
            Assert.Null(reasons[i]);
        }

        Assert.Equal(SalesMetricAvailability.SourceItemUnmapped, reasons[4]);
        AssertNotPassNoMismatchExitOne(CompareAvailableOrUnavailable(reasons));
    }

    [Theory]
    [InlineData("salesInvoice")]
    [InlineData("salesReturn")]
    public void A_product_filter_ignores_a_changed_header_pharmacy_key_signature(string entity)
    {
        var before = MergedExampleMap(confirmed: true);
        var saved = SalesCopySignatures.Build(new SalesMapping(before, isProduction: true));
        var map = MergedExampleMap(
            root => root["entities"]![entity]!["pharmacyKey"]!["column"] = "SimPharmacyId2",
            confirmed: true);
        var copy = new SalesCopyState(CopyCurrent: true, SavedSignatures: saved);

        var reasons = SalesReconciliation.MetricReasons(
            map, isProduction: true, "lineAndDocument", copyCurrent: true, filterKind: "product", copy);

        for (var i = 0; i < 4; i++)
        {
            Assert.Null(reasons[i]);
        }

        Assert.Equal(SalesMetricAvailability.SourceItemUnmapped, reasons[4]);
        AssertNotPassNoMismatchExitOne(CompareAvailableOrUnavailable(reasons));
    }

    [Theory]
    [InlineData("salesLine")]
    [InlineData("salesReturnLine")]
    public void A_pharmacy_filter_ignores_an_unusable_line_product_key(string entity)
    {
        var map = MergedExampleMap(
            root => root["entities"]![entity]!["productKey"]!["status"] = "candidate",
            confirmed: true);
        var copy = new SalesCopyState(
            CopyCurrent: true,
            SavedSignatures: SalesCopySignatures.Build(new SalesMapping(map, isProduction: true)));

        var reasons = SalesReconciliation.MetricReasons(
            map, isProduction: true, "lineAndDocument", copyCurrent: true, filterKind: "pharmacy", copy);

        Assert.All(reasons, Assert.Null);
        var report = new ReconciliationReport(
            "1404-01", "pharmacy", "P1", "lineAndDocument", "production",
            CompareAvailableOrUnavailable(reasons), StrictUnavailable: true);
        Assert.Equal(ReconcileOutcome.Pass, report.Outcome);
        Assert.False(report.SignOffBlocked);
        Assert.Equal(0, report.ExitCode);
    }

    [Theory]
    [InlineData("salesLine")]
    [InlineData("salesReturnLine")]
    public void A_pharmacy_filter_ignores_a_newly_confirmed_line_product_key_signature(string entity)
    {
        var before = MergedExampleMap(
            root => root["entities"]![entity]!["productKey"]!["status"] = "candidate",
            confirmed: true);
        var saved = SalesCopySignatures.Build(new SalesMapping(before, isProduction: true));
        var map = MergedExampleMap(confirmed: true);
        var copy = new SalesCopyState(CopyCurrent: true, SavedSignatures: saved);

        var reasons = SalesReconciliation.MetricReasons(
            map, isProduction: true, "lineAndDocument", copyCurrent: true, filterKind: "pharmacy", copy);

        Assert.All(reasons, Assert.Null);
        var report = new ReconciliationReport(
            "1404-01", "pharmacy", "P1", "lineAndDocument", "production",
            CompareAvailableOrUnavailable(reasons), StrictUnavailable: true);
        Assert.Equal(ReconcileOutcome.Pass, report.Outcome);
        Assert.Equal(0, report.ExitCode);
    }

    [Theory]
    [InlineData("salesLine")]
    [InlineData("salesReturnLine")]
    public void A_pharmacy_filter_ignores_a_changed_line_product_key_signature(string entity)
    {
        var before = MergedExampleMap(confirmed: true);
        var saved = SalesCopySignatures.Build(new SalesMapping(before, isProduction: true));
        var map = MergedExampleMap(
            root => root["entities"]![entity]!["productKey"]!["column"] = "SimProductId2",
            confirmed: true);
        var copy = new SalesCopyState(CopyCurrent: true, SavedSignatures: saved);

        var reasons = SalesReconciliation.MetricReasons(
            map, isProduction: true, "lineAndDocument", copyCurrent: true, filterKind: "pharmacy", copy);

        Assert.All(reasons, Assert.Null);
        var report = new ReconciliationReport(
            "1404-01", "pharmacy", "P1", "lineAndDocument", "production",
            CompareAvailableOrUnavailable(reasons), StrictUnavailable: true);
        Assert.Equal(ReconcileOutcome.Pass, report.Outcome);
        Assert.Equal(0, report.ExitCode);
    }
}
