namespace Zharfa.Api.Tests.Purchasing;

using Zharfa.Api.Mabna.Sync;
using Zharfa.Api.Purchasing;

/// <summary>
/// T035 (spec 010): <c>Sales__DiscountBasis</c> and the map's sales-specific
/// <c>salesDiscountBasis</c> — parsing, the default chain (never the purchasing basis), the
/// production mismatch refusal, the invalid-value refusal, and the missing/candidate map item that
/// is accepted at load but leaves the figures unavailable. Pure.
/// </summary>
public class SalesDiscountBasisTests
{
    // ---- parsing ----

    [Theory]
    [InlineData("line", SalesDiscountBasis.Line)]
    [InlineData("lineAndDocument", SalesDiscountBasis.LineAndDocument)]
    [InlineData("LINEANDDOCUMENT", SalesDiscountBasis.LineAndDocument)]
    [InlineData(" Line ", SalesDiscountBasis.Line)]
    public void Known_values_are_canonicalized(string raw, string expected)
    {
        Assert.Equal(expected, SalesDiscountBasis.Canonical(raw));
    }

    [Theory]
    [InlineData("documentOnly")]
    [InlineData("")]
    [InlineData(null)]
    public void Unknown_values_are_not_known(string? raw)
    {
        Assert.False(SalesDiscountBasis.IsKnown(raw));
        Assert.Null(SalesDiscountBasis.Canonical(raw));
    }

    // ---- the effective basis and the default chain ----

    [Fact]
    public void An_unset_configuration_follows_the_map_sales_basis_never_the_purchasing_basis()
    {
        // The map declares lineAndDocument; the purchasing basis is line. The sales basis follows
        // the map item, not Purchasing__DiscountBasis.
        var map = SourceMap.Parse("""
            {"version":1,
             "discountBasis":{"value":"line","status":"confirmed"},
             "salesDiscountBasis":{"value":"lineAndDocument","status":"confirmed"},
             "entities":{
               "purchaseInvoice":{"object":"dbo.A","kind":"table","hostFiltered":false,"status":"confirmed",
                 "key":{"column":"K","status":"confirmed"},
                 "date":{"column":"D","format":"jalaliText","status":"confirmed"},
                 "cancelled":{"rule":"none","status":"confirmed"},
                 "change":{"strategy":"full"}},
               "purchaseReturn":{"object":"dbo.B","kind":"table","hostFiltered":false,"status":"confirmed",
                 "key":{"column":"K","status":"confirmed"},
                 "date":{"column":"D","format":"jalaliText","status":"confirmed"},
                 "cancelled":{"rule":"none","status":"confirmed"},
                 "change":{"strategy":"full"}},
               "purchaseLine":{"object":"dbo.C","kind":"table","hostFiltered":false,"status":"confirmed",
                 "key":{"column":"K","status":"confirmed"},
                 "documentKey":{"column":"DK","status":"confirmed"},
                 "grossAmount":{"column":"G","amountSign":"abs","status":"confirmed"},
                 "change":{"strategy":"full"}}}}
            """);

        Assert.True(map.IsValid, string.Join("; ", map.Problems.Select(p => p.Code)));
        Assert.Equal("line", map.Map!.DiscountBasisValue);
        Assert.Equal("lineAndDocument", map.Map.SalesDiscountBasis!.Value);

        var demo = new SalesMapping(map.Map, isProduction: false);
        Assert.Equal(SalesDiscountBasis.LineAndDocument, demo.EffectiveSalesBasis(null));
        Assert.Equal(SalesDiscountBasis.LineAndDocument, demo.EffectiveSalesBasis(configuredBasis: null));
    }

    [Fact]
    public void A_configured_sales_basis_wins_over_the_map_value()
    {
        var map = SourceMap.Parse("""
            {"version":1,
             "salesDiscountBasis":{"value":"lineAndDocument","status":"confirmed"},
             "entities":{
               "purchaseInvoice":{"object":"dbo.A","kind":"table","hostFiltered":false,"status":"confirmed",
                 "key":{"column":"K","status":"confirmed"},
                 "date":{"column":"D","format":"jalaliText","status":"confirmed"},
                 "cancelled":{"rule":"none","status":"confirmed"},
                 "change":{"strategy":"full"}},
               "purchaseReturn":{"object":"dbo.B","kind":"table","hostFiltered":false,"status":"confirmed",
                 "key":{"column":"K","status":"confirmed"},
                 "date":{"column":"D","format":"jalaliText","status":"confirmed"},
                 "cancelled":{"rule":"none","status":"confirmed"},
                 "change":{"strategy":"full"}},
               "purchaseLine":{"object":"dbo.C","kind":"table","hostFiltered":false,"status":"confirmed",
                 "key":{"column":"K","status":"confirmed"},
                 "documentKey":{"column":"DK","status":"confirmed"},
                 "grossAmount":{"column":"G","amountSign":"abs","status":"confirmed"},
                 "change":{"strategy":"full"}}}}
            """);

        var mapping = new SalesMapping(map.Map!, isProduction: false);
        Assert.Equal(SalesDiscountBasis.Line, mapping.EffectiveSalesBasis("line"));
    }

    // ---- the missing/candidate map item: accepted at load, figures unavailable ----

    [Fact]
    public void A_missing_map_sales_basis_leaves_the_figures_unavailable()
    {
        var map = SourceMap.Parse("""
            {"version":1,
             "entities":{
               "purchaseInvoice":{"object":"dbo.A","kind":"table","hostFiltered":false,"status":"confirmed",
                 "key":{"column":"K","status":"confirmed"},
                 "date":{"column":"D","format":"jalaliText","status":"confirmed"},
                 "cancelled":{"rule":"none","status":"confirmed"},
                 "change":{"strategy":"full"}},
               "purchaseReturn":{"object":"dbo.B","kind":"table","hostFiltered":false,"status":"confirmed",
                 "key":{"column":"K","status":"confirmed"},
                 "date":{"column":"D","format":"jalaliText","status":"confirmed"},
                 "cancelled":{"rule":"none","status":"confirmed"},
                 "change":{"strategy":"full"}},
               "purchaseLine":{"object":"dbo.C","kind":"table","hostFiltered":false,"status":"confirmed",
                 "key":{"column":"K","status":"confirmed"},
                 "documentKey":{"column":"DK","status":"confirmed"},
                 "grossAmount":{"column":"G","amountSign":"abs","status":"confirmed"},
                 "change":{"strategy":"full"}}}}
            """);

        // Loading is valid (a Release 1 map); the sales figures are unavailable, not an error.
        Assert.True(map.IsValid);
        Assert.Null(map.Map!.SalesDiscountBasis);
        Assert.False(SalesDiscountBasis.IsMapBasisUsable(null, null, isProduction: false));

        var reasons = SalesMetricAvailability.Evaluate(map.Map, isProduction: false, hasSucceededSync: true, salesBasis: null);
        Assert.Equal(SalesMetricAvailability.SourceItemUnmapped, reasons[SalesMetricAvailability.FigureNet]);
        Assert.Equal(SalesMetricAvailability.SourceItemUnmapped, reasons[SalesMetricAvailability.FigureGross]);
        Assert.Equal(SalesMetricAvailability.SourceItemUnmapped, reasons[SalesMetricAvailability.FigureReturns]);
        Assert.Equal(SalesMetricAvailability.SourceItemUnmapped, reasons[SalesMetricAvailability.FigureDiscounts]);
    }

    [Fact]
    public void A_candidate_map_sales_basis_is_usable_only_in_demo()
    {
        Assert.True(SalesDiscountBasis.IsMapBasisUsable("lineAndDocument", "candidate", isProduction: false));
        Assert.False(SalesDiscountBasis.IsMapBasisUsable("lineAndDocument", "candidate", isProduction: true));
        Assert.True(SalesDiscountBasis.IsMapBasisUsable("line", "confirmed", isProduction: true));
    }

    // ---- the startup refusals ----

    [Fact]
    public void An_invalid_configured_value_is_refused_in_every_mode()
    {
        var error = SalesDiscountBasis.Validate("documentOnly", isProduction: false, "line", "confirmed");

        Assert.NotNull(error);
        Assert.Contains(SalesOptions.ConfigurationKey, error);
    }

    [Fact]
    public void A_production_configured_value_must_equal_the_verified_map_value()
    {
        var match = SalesDiscountBasis.Validate("lineAndDocument", isProduction: true, "lineAndDocument", "confirmed");
        Assert.Null(match);

        var mismatch = SalesDiscountBasis.Validate("line", isProduction: true, "lineAndDocument", "confirmed");
        Assert.NotNull(mismatch);
        Assert.Contains(SalesOptions.ConfigurationKey, mismatch);
        Assert.Contains("production", mismatch);
    }

    [Fact]
    public void A_production_configured_value_against_a_candidate_map_item_is_accepted_at_load()
    {
        // A candidate map item is not a verified basis to contradict: no refusal; the figures stay
        // unavailable (T035, T031). Demo is never compared.
        Assert.Null(SalesDiscountBasis.Validate("line", isProduction: true, "lineAndDocument", "candidate"));
        Assert.Null(SalesDiscountBasis.Validate("line", isProduction: false, "lineAndDocument", "confirmed"));
        Assert.Null(SalesDiscountBasis.Validate(null, isProduction: true, "lineAndDocument", "candidate"));
    }

    [Fact]
    public void The_committed_example_map_declares_the_confirmed_sales_rules()
    {
        // Confirmed rules (spec 011): lineAndDocument basis, cancelled rule none on both headers and
        // the shared product master; the committed example keeps every status candidate.
        var sales = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "example", "sales-source-map.example.json")))!.AsObject();

        Assert.Equal("lineAndDocument", sales["salesDiscountBasis"]!["value"]!.ToString());
        Assert.True((bool)sales["productMaster"]!["shared"]!);
        foreach (var name in new[] { "salesInvoice", "salesReturn" })
        {
            var cancelled = sales["entities"]![name]!["cancelled"]!.AsObject();
            Assert.Equal("none", cancelled["rule"]!.ToString());
            Assert.Equal("candidate", cancelled["status"]!.ToString());
        }
    }
}
