namespace Zharfa.Api.Tests.Purchasing;

using System.Text.Json;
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
}
