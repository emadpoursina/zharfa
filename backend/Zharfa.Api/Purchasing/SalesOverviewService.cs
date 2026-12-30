namespace Zharfa.Api.Purchasing;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using Npgsql;
using Zharfa.Api.Mabna;
using Zharfa.Api.Mabna.Sync;
using Zharfa.Api.Platform;

/// <summary>Sales month totals in Rial, as decimal strings with 4 decimals; null when unavailable.</summary>
public sealed record SalesOverviewTotals(
    string? Net,
    string? Gross,
    string? Returns,
    string? Discounts,
    string? Vat,
    string? VatInvoice,
    string? VatReturn,
    string? WithTax);

/// <summary>Net sales vs the immediately preceding Jalali month; percent null when the base is zero.</summary>
public sealed record SalesOverviewComparison(string PreviousMonth, string? PreviousNet, string? Delta, string? Percent);

/// <summary>One month of the 12-month sales trend; a month before the first synced month is unavailable.</summary>
public sealed record SalesOverviewTrendPoint(string Month, string? Net, bool Available);

/// <summary>One entry of a top list; the unknown bucket is key «~unknown» / name «نامشخص».</summary>
public sealed record SalesOverviewRankedItem(string Key, string Name, string Net, bool Unknown);

/// <summary>One unavailable sales figure with its reason code (contracts/api.md §1).</summary>
public sealed record SalesOverviewUnavailable(string Figure, string Reason);

/// <summary>
/// The additive <c>sales</c> object of <c>GET /api/overview/purchasing</c> (contracts/api.md §1).
/// Amounts are decimal strings with 4 decimals in Rial; every unavailable figure is null with a
/// matching <see cref="SalesOverviewUnavailable"/> entry and its query is skipped. The totals carry
/// no separate pre-discount field and none is displayed: every KPI is computed server-side, and a
/// pre-discount figure, were one ever needed, is invoice-only (invoice gross before discounts plus
/// invoice line and document discounts — return discounts never enter it), never `gross + discounts`.
/// </summary>
public sealed record SalesOverviewResult(
    string? DiscountBasis,
    SalesOverviewTotals Totals,
    string? NonPharmacyNet,
    SalesOverviewComparison? Comparison,
    IReadOnlyList<SalesOverviewTrendPoint> Trend,
    int? ActivePharmacies,
    IReadOnlyList<SalesOverviewRankedItem>? TopPharmacies,
    IReadOnlyList<SalesOverviewRankedItem>? TopProducts,
    IReadOnlyList<SalesOverviewUnavailable> Unavailable);

/// <summary>
/// Builds the sales section of the Overview (FR-021..FR-023) from the server-side functions in
/// <c>db/migrations/0013_sales_kpis.sql</c> (active pharmacies: <c>0014</c>). Every figure follows the single definitions in
/// <c>docs/metrics/sales.md</c>; the same functions feed <c>reconcile sales</c>, so the Overview net
/// equals the reconciled net. A figure whose source items are unavailable
/// (<see cref="SalesMetricAvailability"/>) is returned as null with its reason and its query is not
/// run. Never queries live Mabna per request.
/// </summary>
public sealed class SalesOverviewService(
    NpgsqlDataSource dataSource,
    IOptions<SalesOptions> salesOptions,
    IOptions<MabnaSyncOptions> mabnaSyncOptions,
    MabnaObjectPolicy policy,
    DataModeOptions dataMode)
{
    public const int TrendMonths = 12;
    public const int TopLimit = 5;
    public const string UnknownKey = "~unknown";
    public const string UnknownName = "نامشخص";

    private const string TotalsSql =
        "SELECT gross, returns, net, discounts, vat_invoice, vat_return, vat, with_tax " +
        "FROM mabna.fn_sales_totals(@year::smallint, @month::smallint, NULL::text, NULL::text, @basis::text)";

    private const string TrendSql =
        "SELECT jalali_year, jalali_month, net, has_data " +
        "FROM mabna.fn_sales_trend(@year::smallint, @month::smallint, @months::int, @basis::text)";

    private const string FirstDataMonthSql =
        "SELECT jalali_year, jalali_month FROM mabna.fn_first_sales_data_month()";

    private const string ActivePharmaciesSql =
        "SELECT mabna.fn_active_pharmacies(@year::smallint, @month::smallint, @pharmacyValues::text[])";

    private const string TopPharmaciesSql =
        "SELECT key, name_fa, net, is_unknown " +
        "FROM mabna.fn_top_sales_pharmacies(@year::smallint, @month::smallint, @limit::int, @basis::text, @pharmacyValues::text[])";

    private const string NonPharmacyNetSql =
        "SELECT mabna.fn_non_pharmacy_net_sales(@year::smallint, @month::smallint, @basis::text, @pharmacyValues::text[])";

    private const string TopProductsSql =
        "SELECT key, name_fa, net, is_unknown " +
        "FROM mabna.fn_top_sales_products(@year::smallint, @month::smallint, @limit::int, @basis::text)";

    /// <param name="month">The selected Jalali month.</param>
    /// <param name="hasSucceededSync">True when a succeeded sync job exists (the caller already read it).</param>
    public async Task<SalesOverviewResult> GetAsync(JalaliMonth month, bool hasSucceededSync, CancellationToken cancellationToken)
    {
        // The sales basis: the configured value when set, else the map's sales-specific value; a
        // missing/unverified map item leaves the line-amount figures unavailable, never falling back
        // to the purchasing basis (data-model.md §4).
        var map = hasSucceededSync ? LoadStructurallyValidMap() : null;
        var salesMapping = map is null ? null : new SalesMapping(map, dataMode.IsProduction);
        var basis = salesMapping?.EffectiveSalesBasis(salesOptions.Value.DiscountBasis);
        var pharmacyValues = salesMapping?.CustomerTypesValues ?? Array.Empty<string>();
        var copyState = hasSucceededSync
            ? await SalesCopyStateReader.ReadAsync(dataSource, cancellationToken)
            : new SalesCopyState(CopyCurrent: false);

        var reasons = SalesMetricAvailability.Evaluate(
            map, dataMode.IsProduction, hasSucceededSync, basis, copyState.CopyCurrent, copyState);
        var unavailable = new List<SalesOverviewUnavailable>();

        // Totals: one query when ANY figure is available — VAT depends on the two header tax
        // items, so a VAT-only gap must not null the other four with no reason, and a net-only gap
        // must not hide the still-available figures (FR-023 per-figure availability).
        // Each unavailable figure keeps its own null and its own reason.
        MonthTotals? totalsRow = null;
        if (ShouldRunTotalsQuery(reasons))
        {
            totalsRow = await ReadTotalsAsync(month, basis ?? SalesDiscountBasis.Line, cancellationToken);
        }

        var (totals, totalsUnavailable) = AssembleTotals(reasons, totalsRow);
        unavailable.AddRange(totalsUnavailable);

        // Comparison: net sales of the preceding month; no previous data before the first synced month.
        var comparisonReason = Reason(reasons, SalesMetricAvailability.FigureComparison);
        SalesOverviewComparison? comparison = null;
        if (comparisonReason is null)
        {
            var previous = month.Previous();
            var firstDataMonth = await ReadFirstDataMonthAsync(cancellationToken);
            if (!ComparisonMath.HasPreviousData(previous, firstDataMonth))
            {
                comparisonReason = SalesMetricAvailability.NoPreviousData;
            }
            else
            {
                var previousNet = (await ReadTotalsAsync(previous, basis ?? SalesDiscountBasis.Line, cancellationToken)).Net;
                var currentNet = totalsRow?.Net;
                if (currentNet is null)
                {
                    currentNet = (await ReadTotalsAsync(month, basis ?? SalesDiscountBasis.Line, cancellationToken)).Net;
                }

                var percent = ComparisonMath.Percent(currentNet!.Value, previousNet);
                comparison = new SalesOverviewComparison(
                    PreviousMonth: previous.Key,
                    PreviousNet: ComparisonMath.Amount(previousNet),
                    Delta: ComparisonMath.Amount(ComparisonMath.Delta(currentNet.Value, previousNet)),
                    Percent: percent is { } value ? ComparisonMath.Percent2(value) : null);
            }
        }

        AddUnavailable(unavailable, SalesMetricAvailability.FigureComparison, comparisonReason);

        // Trend: the 12 Jalali months ending at the selected month; months before the first synced
        // month are unavailable, a month with no activity is zero.
        var trendReason = Reason(reasons, SalesMetricAvailability.FigureTrend);
        var window = JalaliMonth.Window(month, TrendMonths);
        var trend = new List<SalesOverviewTrendPoint>(window.Count);
        if (trendReason is null)
        {
            var rows = await ReadTrendAsync(month, basis ?? SalesDiscountBasis.Line, cancellationToken);
            foreach (var point in window)
            {
                trend.Add(rows.TryGetValue(point, out var row) && row.Net is { } net
                    ? new SalesOverviewTrendPoint(point.Key, ComparisonMath.Amount(net), true)
                    : new SalesOverviewTrendPoint(point.Key, null, false));
            }
        }
        else
        {
            trend.AddRange(window.Select(point => new SalesOverviewTrendPoint(point.Key, null, false)));
        }

        AddUnavailable(unavailable, SalesMetricAvailability.FigureTrend, trendReason);

        // Active pharmacies, top pharmacies, non-pharmacy net sales and top products. The
        // customer-type rule filters active/top pharmacies and the non-pharmacy line server-side
        // with the map's pharmacyValues; company totals and top products keep every kind.
        var activePharmacies = Reason(reasons, SalesMetricAvailability.FigureActivePharmacies) is null
            ? await ReadActivePharmaciesAsync(month, pharmacyValues, cancellationToken)
            : (int?)null;
        AddUnavailable(unavailable, SalesMetricAvailability.FigureActivePharmacies,
            Reason(reasons, SalesMetricAvailability.FigureActivePharmacies));

        var topPharmacies = Reason(reasons, SalesMetricAvailability.FigureTopPharmacies) is null
            ? await ReadTopAsync(TopPharmaciesSql, month, basis ?? SalesDiscountBasis.Line, cancellationToken, pharmacyValues)
            : null;
        AddUnavailable(unavailable, SalesMetricAvailability.FigureTopPharmacies,
            Reason(reasons, SalesMetricAvailability.FigureTopPharmacies));

        var nonPharmacyNetReason = Reason(reasons, SalesMetricAvailability.FigureNonPharmacyNet);
        string? nonPharmacyNet = null;
        if (nonPharmacyNetReason is null)
        {
            nonPharmacyNet = ComparisonMath.Amount(await ReadNonPharmacyNetAsync(
                month, basis ?? SalesDiscountBasis.Line, pharmacyValues, cancellationToken));
        }
        AddUnavailable(unavailable, SalesMetricAvailability.FigureNonPharmacyNet, nonPharmacyNetReason);

        var topProducts = Reason(reasons, SalesMetricAvailability.FigureTopProducts) is null
            ? await ReadTopAsync(TopProductsSql, month, basis ?? SalesDiscountBasis.Line, cancellationToken)
            : null;
        AddUnavailable(unavailable, SalesMetricAvailability.FigureTopProducts,
            Reason(reasons, SalesMetricAvailability.FigureTopProducts));

        return new SalesOverviewResult(
            DiscountBasis: basis,
            Totals: totals,
            NonPharmacyNet: nonPharmacyNet,
            Comparison: comparison,
            Trend: trend,
            ActivePharmacies: activePharmacies,
            TopPharmacies: topPharmacies,
            TopProducts: topProducts,
            Unavailable: unavailable);
    }

    /// <summary>
    /// The source map used for availability: it must load and pass the structural validator. A
    /// missing or invalid map leaves every sales figure unmapped («داده در دسترس نیست»).
    /// </summary>
    private SourceMap? LoadStructurallyValidMap()
    {
        var load = SourceMap.LoadFromFile(mabnaSyncOptions.Value.SourceMapFile);
        if (load.Map is null)
        {
            return null;
        }

        return SourceMapValidator.Validate(load.Map, policy).Count == 0 ? load.Map : null;
    }

    private static string? Reason(IReadOnlyDictionary<string, string?> reasons, params string[] figures) =>
        figures.Select(figure => reasons.TryGetValue(figure, out var reason) ? reason : null)
            .FirstOrDefault(reason => reason is not null);

    /// <summary>The six totals figures and their per-figure reasons (internal for the assembly tests).</summary>
    internal static readonly string[] TotalsFigures =
    [
        SalesMetricAvailability.FigureNet,
        SalesMetricAvailability.FigureGross,
        SalesMetricAvailability.FigureReturns,
        SalesMetricAvailability.FigureDiscounts,
        SalesMetricAvailability.FigureVat,
        SalesMetricAvailability.FigureWithTax,
    ];

    /// <summary>
    /// True when at least one totals figure is available, so the one totals query is worth running;
    /// each figure then keeps its own value or null with its own reason. Internal for the tests.
    /// </summary>
    internal static bool ShouldRunTotalsQuery(IReadOnlyDictionary<string, string?> reasons) =>
        TotalsFigures.Any(figure => Reason(reasons, figure) is null);

    /// <summary>
    /// Assembles the totals payload per figure: an available figure shows the queried value, an
    /// unavailable figure is null with its own unavailable entry (never a shared reason). Internal
    /// for the assembly tests (US5 AC, SC-003).
    /// </summary>
    internal static (SalesOverviewTotals Totals, IReadOnlyList<SalesOverviewUnavailable> Unavailable) AssembleTotals(
        IReadOnlyDictionary<string, string?> reasons,
        MonthTotals? row)
    {
        var totals = new SalesOverviewTotals(
            Net: Money(reasons, SalesMetricAvailability.FigureNet, row?.Net),
            Gross: Money(reasons, SalesMetricAvailability.FigureGross, row?.Gross),
            Returns: Money(reasons, SalesMetricAvailability.FigureReturns, row?.Returns),
            Discounts: Money(reasons, SalesMetricAvailability.FigureDiscounts, row?.Discounts),
            Vat: Money(reasons, SalesMetricAvailability.FigureVat, row?.Vat),
            VatInvoice: Money(reasons, SalesMetricAvailability.FigureVat, row?.VatInvoice),
            VatReturn: Money(reasons, SalesMetricAvailability.FigureVat, row?.VatReturn),
            WithTax: Money(reasons, SalesMetricAvailability.FigureWithTax, row?.WithTax));

        var unavailable = new List<SalesOverviewUnavailable>();
        AddUnavailable(unavailable, SalesMetricAvailability.FigureNet, Reason(reasons, SalesMetricAvailability.FigureNet));
        AddUnavailable(unavailable, SalesMetricAvailability.FigureGross, Reason(reasons, SalesMetricAvailability.FigureGross));
        AddUnavailable(unavailable, SalesMetricAvailability.FigureReturns, Reason(reasons, SalesMetricAvailability.FigureReturns));
        AddUnavailable(unavailable, SalesMetricAvailability.FigureDiscounts, Reason(reasons, SalesMetricAvailability.FigureDiscounts));
        AddUnavailable(unavailable, SalesMetricAvailability.FigureVat, Reason(reasons, SalesMetricAvailability.FigureVat));
        AddUnavailable(unavailable, SalesMetricAvailability.FigureWithTax, Reason(reasons, SalesMetricAvailability.FigureWithTax));
        return (totals, unavailable);
    }

    private static string? Money(IReadOnlyDictionary<string, string?> reasons, string figure, decimal? value) =>
        Reason(reasons, figure) is null && value is { } amount ? ComparisonMath.Amount(amount) : null;

    private static void AddUnavailable(List<SalesOverviewUnavailable> list, string figure, string? reason)
    {
        if (reason is not null)
        {
            list.Add(new SalesOverviewUnavailable(figure, reason));
        }
    }

    private async Task<MonthTotals> ReadTotalsAsync(JalaliMonth month, string basis, CancellationToken cancellationToken)
    {
        await using var cmd = dataSource.CreateCommand(TotalsSql);
        cmd.Parameters.AddWithValue("year", month.Year);
        cmd.Parameters.AddWithValue("month", month.Month);
        cmd.Parameters.AddWithValue("basis", basis);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("fn_sales_totals returned no row.");
        }

        return new MonthTotals(
            Gross: reader.GetDecimal(0),
            Returns: reader.GetDecimal(1),
            Net: reader.GetDecimal(2),
            Discounts: reader.GetDecimal(3),
            VatInvoice: ReadNullableDecimal(reader, 4),
            VatReturn: ReadNullableDecimal(reader, 5),
            Vat: ReadNullableDecimal(reader, 6),
            WithTax: ReadNullableDecimal(reader, 7));
    }

    private static decimal? ReadNullableDecimal(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetDecimal(ordinal);

    private async Task<Dictionary<JalaliMonth, TrendRow>> ReadTrendAsync(JalaliMonth month, string basis, CancellationToken cancellationToken)
    {
        await using var cmd = dataSource.CreateCommand(TrendSql);
        cmd.Parameters.AddWithValue("year", month.Year);
        cmd.Parameters.AddWithValue("month", month.Month);
        cmd.Parameters.AddWithValue("months", TrendMonths);
        cmd.Parameters.AddWithValue("basis", basis);

        var rows = new Dictionary<JalaliMonth, TrendRow>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var point = new JalaliMonth(reader.GetInt16(0), reader.GetInt16(1));
            var net = reader.IsDBNull(2) ? (decimal?)null : reader.GetDecimal(2);
            rows[point] = new TrendRow(net, reader.GetBoolean(3));
        }

        return rows;
    }

    private async Task<JalaliMonth?> ReadFirstDataMonthAsync(CancellationToken cancellationToken)
    {
        await using var cmd = dataSource.CreateCommand(FirstDataMonthSql);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new JalaliMonth(reader.GetInt16(0), reader.GetInt16(1));
    }

    private async Task<int> ReadActivePharmaciesAsync(
        JalaliMonth month, IReadOnlyList<string> pharmacyValues, CancellationToken cancellationToken)
    {
        await using var cmd = dataSource.CreateCommand(ActivePharmaciesSql);
        cmd.Parameters.AddWithValue("year", month.Year);
        cmd.Parameters.AddWithValue("month", month.Month);
        cmd.Parameters.AddWithValue("pharmacyValues", pharmacyValues.ToArray());
        var value = await cmd.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private async Task<decimal> ReadNonPharmacyNetAsync(
        JalaliMonth month, string basis, IReadOnlyList<string> pharmacyValues, CancellationToken cancellationToken)
    {
        await using var cmd = dataSource.CreateCommand(NonPharmacyNetSql);
        cmd.Parameters.AddWithValue("year", month.Year);
        cmd.Parameters.AddWithValue("month", month.Month);
        cmd.Parameters.AddWithValue("basis", basis);
        cmd.Parameters.AddWithValue("pharmacyValues", pharmacyValues.ToArray());
        var value = await cmd.ExecuteScalarAsync(cancellationToken);
        return value is null or DBNull
            ? 0m
            : Convert.ToDecimal(value, CultureInfo.InvariantCulture);
    }

    private async Task<IReadOnlyList<SalesOverviewRankedItem>> ReadTopAsync(
        string sql, JalaliMonth month, string basis, CancellationToken cancellationToken,
        IReadOnlyList<string>? pharmacyValues = null)
    {
        await using var cmd = dataSource.CreateCommand(sql);
        cmd.Parameters.AddWithValue("year", month.Year);
        cmd.Parameters.AddWithValue("month", month.Month);
        cmd.Parameters.AddWithValue("limit", TopLimit);
        cmd.Parameters.AddWithValue("basis", basis);
        if (pharmacyValues is not null)
        {
            cmd.Parameters.AddWithValue("pharmacyValues", pharmacyValues.ToArray());
        }

        var items = new List<SalesOverviewRankedItem>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            // The unknown bucket: key «~unknown» (the SQL returns NULL), name «نامشخص».
            var unknown = reader.GetBoolean(3);
            items.Add(new SalesOverviewRankedItem(
                Key: unknown ? UnknownKey : reader.IsDBNull(0) ? UnknownKey : reader.GetString(0),
                Name: reader.GetString(1),
                Net: ComparisonMath.Amount(reader.GetDecimal(2)),
                Unknown: unknown));
        }

        return items;
    }

    /// <summary>
    /// The totals row of <c>mabna.fn_sales_totals</c> for one month (internal for the assembly tests).
    /// </summary>
    internal sealed record MonthTotals(
        decimal Gross,
        decimal Returns,
        decimal Net,
        decimal Discounts,
        decimal? VatInvoice,
        decimal? VatReturn,
        decimal? Vat,
        decimal? WithTax);

    private sealed record TrendRow(decimal? Net, bool HasData);
}
