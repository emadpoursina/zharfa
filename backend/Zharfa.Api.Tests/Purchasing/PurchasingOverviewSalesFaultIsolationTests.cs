namespace Zharfa.Api.Tests.Purchasing;

using Microsoft.Extensions.Logging.Abstractions;
using Zharfa.Api.Purchasing;

/// <summary>
/// T081 regression (critic round 2, FR-023/FR-025): the Phase 8 sales section must be
/// fault-isolated inside the Release 1 purchasing Overview. A thrown sales-side fault (for
/// example a database error in a sales query) must never fail GET /api/overview/purchasing:
/// the purchasing figures are computed before the sales call, the fault is caught and logged,
/// and the WHOLE sales section degrades to «داده در دسترس نیست» with the sales-section-fault
/// reason — while a cancellation of the request itself still propagates. The Overview service
/// must call the guarded wrapper, not a raw sales await (the exact regression: an unguarded
/// await let a sales fault fail the whole purchasing response).
/// </summary>
public class PurchasingOverviewSalesFaultIsolationTests
{
    private static readonly JalaliMonth Month = new(1405, 8);

    [Fact]
    public async Task A_sales_side_fault_degrades_the_whole_section_to_unavailable()
    {
        var result = await PurchasingOverviewService.GetSalesSectionAsync(
            () => throw new InvalidOperationException("sales query failed"),
            Month, NullLogger.Instance, CancellationToken.None);

        // The fault did not propagate: every figure is null with its own fault reason.
        Assert.All(SalesMetricAvailability.AllFigures, figure =>
            Assert.Contains(result.Unavailable,
                u => u.Figure == figure && u.Reason == SalesMetricAvailability.SectionFault));
        Assert.Equal(SalesMetricAvailability.AllFigures.Length, result.Unavailable.Count);

        Assert.Null(result.DiscountBasis);
        Assert.Null(result.Totals.Net);
        Assert.Null(result.Totals.Gross);
        Assert.Null(result.Totals.Returns);
        Assert.Null(result.Totals.Discounts);
        Assert.Null(result.Totals.Vat);
        Assert.Null(result.Totals.VatInvoice);
        Assert.Null(result.Totals.VatReturn);
        Assert.Null(result.Totals.WithTax);
        Assert.Null(result.NonPharmacyNet);
        Assert.Null(result.Comparison);
        Assert.Null(result.ActivePharmacies);
        Assert.Null(result.TopPharmacies);
        Assert.Null(result.TopProducts);
        Assert.Contains(result.Unavailable,
            u => u.Figure == SalesMetricAvailability.FigureNonPharmacyNet &&
                 u.Reason == SalesMetricAvailability.SectionFault);

        // The trend window is present but fully unavailable (12 months, no net).
        Assert.Equal(SalesOverviewService.TrendMonths, result.Trend.Count);
        Assert.All(result.Trend, point =>
        {
            Assert.Null(point.Net);
            Assert.False(point.Available);
        });
    }

    [Fact]
    public async Task A_successful_sales_section_passes_through_unchanged()
    {
        var section = new SalesOverviewResult(
            DiscountBasis: "line",
            Totals: new SalesOverviewTotals("1000.0000", "1200.0000", "200.0000", "50.0000", "90.0000", "100.0000", "10.0000", "1090.0000"),
            NonPharmacyNet: "150.0000",
            Comparison: null,
            Trend: [],
            ActivePharmacies: 7,
            TopPharmacies: [],
            TopProducts: null,
            Unavailable: []);

        var result = await PurchasingOverviewService.GetSalesSectionAsync(
            () => Task.FromResult(section), Month, NullLogger.Instance, CancellationToken.None);

        Assert.Equal(section, result);
    }

    [Fact]
    public async Task A_request_cancellation_still_propagates()
    {
        var token = new CancellationToken(canceled: true);
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            PurchasingOverviewService.GetSalesSectionAsync(
                () => Task.FromException<SalesOverviewResult>(new OperationCanceledException(token)),
                Month, NullLogger.Instance, token));
    }

    [Fact]
    public async Task A_spurious_cancellation_without_a_cancelled_request_degrades_instead()
    {
        // OperationCanceledException thrown while the request token is still live is treated as
        // a sales-side fault (degraded section), not as a client disconnect: only a cancelled
        // request propagates.
        var result = await PurchasingOverviewService.GetSalesSectionAsync(
            () => Task.FromException<SalesOverviewResult>(new OperationCanceledException()),
            Month, NullLogger.Instance, CancellationToken.None);

        Assert.All(result.Unavailable,
            u => Assert.Equal(SalesMetricAvailability.SectionFault, u.Reason));
    }

    [Fact]
    public void The_overview_service_uses_the_guarded_sales_section_call()
    {
        var text = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "sources", "PurchasingOverviewService.cs"));

        // The guarded call site; a raw `await sales.GetAsync(...)` at the call site is the
        // regression this task fixes (the wrapper lambda still names sales.GetAsync).
        Assert.Contains("GetSalesSectionAsync(", text);
        Assert.Contains("catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)", text);
    }

    [Fact]
    public void Release1PurchasingPath_sales_fault_isolation_keeps_purchasing_unchanged()
    {
        // The guarded wrapper is still the only sales call site; a sales fault degrades sales only.
        var text = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "sources", "PurchasingOverviewService.cs"));
        Assert.Contains("GetSalesSectionAsync(", text);
        Assert.Contains("FaultedSalesSection(month)", text);
        Assert.Contains("catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)", text);
        Assert.DoesNotContain("mabna.fn_sales_totals", text);
        Assert.Contains("mabna.fn_purchase_totals(", text);
    }
}
