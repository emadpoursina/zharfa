namespace Zharfa.Api.Tests.Purchasing;

using System.Text.Json.Nodes;
using Zharfa.Api.Mabna;
using Zharfa.Api.Mabna.Sync;
using Zharfa.Api.Purchasing;

/// <summary>
/// T077 regression (critic C2, FR-023, US5 AC, SC-003): the Overview totals query is gated per
/// figure, not on all five at once. VAT has its own source dependency (salesLine.vat), so a
/// VAT-only gap must leave net/gross/returns/discounts shown with their values, and a gap in the
/// line-amount family (net) must still show VAT — each unavailable figure is null with its own
/// unavailable entry. The first two tests build the exact maps that produce each gap and follow
/// the service's own path: availability evaluation, the totals-query gate, then the per-figure
/// assembly. Pure: no I/O beyond the committed example map (Sim* names only).
/// </summary>
public class SalesOverviewTotalsAvailabilityTests
{
    /// <summary>The merged example map (purchase + sales, Sim* names only), loaded and valid.</summary>
    private static JsonObject MergedExampleMap()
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
        return purchase;
    }

    /// <summary>
    /// Promotes every candidate status to confirmed — a usable production map — except inside the
    /// subtree at <paramref name="skipPath"/>, which stays candidate (unverified in production).
    /// </summary>
    private static JsonObject PromotedMap(params string[] skipPath)
    {
        var root = MergedExampleMap();
        var toPromote = new List<JsonObject>();
        Collect(root, []);

        foreach (var holder in toPromote)
        {
            holder["status"] = "confirmed";
        }

        var result = SourceMap.Parse(root.ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        return root;

        void Collect(JsonNode? node, List<string> path)
        {
            switch (node)
            {
                case JsonObject obj:
                    foreach (var (name, child) in obj)
                    {
                        var childPath = new List<string>(path) { name };
                        if (name == "status" && child is JsonValue value &&
                            value.TryGetValue<string>(out var status) && status == "candidate" &&
                            !IsSkipped(path))
                        {
                            toPromote.Add(obj);
                        }
                        else
                        {
                            Collect(child, childPath);
                        }
                    }

                    break;
                case JsonArray array:
                    foreach (var item in array)
                    {
                        Collect(item, path);
                    }

                    break;
            }
        }

        bool IsSkipped(List<string> path)
        {
            if (skipPath.Length == 0)
            {
                return false; // nothing is held back: the whole map is promoted
            }

            if (path.Count < skipPath.Length)
            {
                return false;
            }

            for (var i = 0; i < skipPath.Length; i++)
            {
                if (path[i] != skipPath[i])
                {
                    return false;
                }
            }

            return true;
        }
    }

    private static IReadOnlyDictionary<string, string?> ReasonsFor(JsonObject map, string? basis) =>
        SalesMetricAvailability.Evaluate(
            SourceMap.Parse(map.ToJsonString()).Map, isProduction: true, hasSucceededSync: true, salesBasis: basis);

    // ---- the VAT-only gap: net/gross/returns/discounts stay shown ----

    [Fact]
    public void A_vat_only_gap_still_shows_the_other_four_figures_with_their_values()
    {
        // A production map whose only unverified item is the sales line's VAT column.
        var map = PromotedMap("entities", "salesLine", "vat");
        var reasons = ReasonsFor(map, basis: SalesDiscountBasis.LineAndDocument);

        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, reasons[SalesMetricAvailability.FigureVat]);
        Assert.Null(reasons[SalesMetricAvailability.FigureNet]);
        Assert.Null(reasons[SalesMetricAvailability.FigureGross]);
        Assert.Null(reasons[SalesMetricAvailability.FigureReturns]);
        Assert.Null(reasons[SalesMetricAvailability.FigureDiscounts]);
        Assert.Null(reasons[SalesMetricAvailability.FigureComparison]); // the delta still shows

        // The totals query is worth running: four of the five figures are available.
        Assert.True(SalesOverviewService.ShouldRunTotalsQuery(reasons));

        var (totals, unavailable) = SalesOverviewService.AssembleTotals(reasons, Row());

        Assert.Equal("765000.0000", totals.Net);
        Assert.Equal("800000.0000", totals.Gross);
        Assert.Equal("35000.0000", totals.Returns);
        Assert.Equal("32000.0000", totals.Discounts);
        Assert.Null(totals.Vat);
        Assert.Null(totals.VatInvoice);
        Assert.Null(totals.VatReturn);

        // Exactly one unavailable entry, for VAT alone — no blanked figures without a reason.
        var entry = Assert.Single(unavailable);
        Assert.Equal(SalesMetricAvailability.FigureVat, entry.Figure);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, entry.Reason);
    }

    // ---- the reverse case: the line-amount family is unverified but VAT still shows ----

    [Fact]
    public void A_net_family_gap_still_shows_vat_with_its_value()
    {
        // A production map whose unverified item is the sales basis: net/gross/returns/discounts
        // (and comparison/trend) are unverified, while VAT — independent of the basis — is available.
        var map = PromotedMap("salesDiscountBasis");
        var reasons = ReasonsFor(map, basis: null);

        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, reasons[SalesMetricAvailability.FigureNet]);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, reasons[SalesMetricAvailability.FigureGross]);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, reasons[SalesMetricAvailability.FigureReturns]);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, reasons[SalesMetricAvailability.FigureDiscounts]);
        Assert.Null(reasons[SalesMetricAvailability.FigureVat]);

        // VAT is available, so the totals query still runs.
        Assert.True(SalesOverviewService.ShouldRunTotalsQuery(reasons));

        var (totals, unavailable) = SalesOverviewService.AssembleTotals(reasons, Row());

        Assert.Null(totals.Net);
        Assert.Null(totals.Gross);
        Assert.Null(totals.Returns);
        Assert.Null(totals.Discounts);
        Assert.Equal("10500.0000", totals.Vat);
        Assert.Equal("12000.0000", totals.VatInvoice);
        Assert.Equal("1500.0000", totals.VatReturn);

        // One unavailable entry per blanked figure; VAT has none.
        Assert.Equal(4, unavailable.Count);
        Assert.Contains(unavailable, entry => entry.Figure == SalesMetricAvailability.FigureNet);
        Assert.Contains(unavailable, entry => entry.Figure == SalesMetricAvailability.FigureGross);
        Assert.Contains(unavailable, entry => entry.Figure == SalesMetricAvailability.FigureReturns);
        Assert.Contains(unavailable, entry => entry.Figure == SalesMetricAvailability.FigureDiscounts);
        Assert.DoesNotContain(unavailable, entry => entry.Figure == SalesMetricAvailability.FigureVat);
        Assert.All(unavailable, entry => Assert.Equal(SalesMetricAvailability.SourceItemUnverified, entry.Reason));
    }

    // ---- the all-unavailable case keeps skipping the one totals query ----

    [Fact]
    public void All_five_figures_unavailable_skips_the_totals_query()
    {
        var reasons = new Dictionary<string, string?>
        {
            [SalesMetricAvailability.FigureNet] = SalesMetricAvailability.SourceItemUnverified,
            [SalesMetricAvailability.FigureGross] = SalesMetricAvailability.SourceItemUnverified,
            [SalesMetricAvailability.FigureReturns] = SalesMetricAvailability.SourceItemUnverified,
            [SalesMetricAvailability.FigureDiscounts] = SalesMetricAvailability.SourceItemUnverified,
            [SalesMetricAvailability.FigureVat] = SalesMetricAvailability.SourceItemUnverified,
        };

        Assert.False(SalesOverviewService.ShouldRunTotalsQuery(reasons));

        var (totals, unavailable) = SalesOverviewService.AssembleTotals(reasons, null);

        Assert.Null(totals.Net);
        Assert.Null(totals.Gross);
        Assert.Null(totals.Returns);
        Assert.Null(totals.Discounts);
        Assert.Null(totals.Vat);
        Assert.Equal(5, unavailable.Count);
    }

    // ---- a fully available month assembles without any unavailable entry ----

    [Fact]
    public void A_fully_available_month_shows_every_figure()
    {
        var map = PromotedMap();
        var reasons = ReasonsFor(map, basis: SalesDiscountBasis.LineAndDocument);

        Assert.True(SalesOverviewService.ShouldRunTotalsQuery(reasons));

        var (totals, unavailable) = SalesOverviewService.AssembleTotals(reasons, Row());

        Assert.Equal("765000.0000", totals.Net);
        Assert.Equal("10500.0000", totals.Vat);
        Assert.Empty(unavailable);
    }

    /// <summary>A full fn_sales_totals row; amounts chosen so every figure is distinct.</summary>
    private static SalesOverviewService.MonthTotals Row() => new(
        Gross: 800_000m,
        Returns: 35_000m,
        Net: 765_000m,
        Discounts: 32_000m,
        VatInvoice: 12_000m,
        VatReturn: 1_500m,
        Vat: 10_500m);
}
