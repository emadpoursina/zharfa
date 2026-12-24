namespace Zharfa.Api.Tests.Purchasing;

using System.Reflection;
using System.Text.Json;
using Zharfa.Api.Mabna.Sync;
using Zharfa.Api.Purchasing;

/// <summary>
/// T042 (spec 010, US5): the additive <c>sales</c> payload of <c>GET /api/overview/purchasing</c>
/// (contracts/api.md §1) — its exact property shape, null figures with matching unavailable entries,
/// no displayed pre-discount amount (no separate field, and none derived client-side), no profit/margin
/// or cash fields, and the unchanged purchasing payload beside it. Pure: reflection and
/// serialization only, no server, no database.
/// </summary>
public class SalesOverviewContractTests
{
    private static IReadOnlyList<string> PropertiesOf(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => ToCamel(property.Name))
            .ToList();

    private static string ToCamel(string name) =>
        name.Length > 0 ? char.ToLowerInvariant(name[0]) + name[1..] : name;

    private static SalesOverviewResult UnavailableResult(params (string Figure, string Reason)[] unavailable) =>
        new(
            DiscountBasis: "lineAndDocument",
            Totals: new SalesOverviewTotals(null, null, null, null, null, null, null),
            Comparison: null,
            Trend: [],
            ActivePharmacies: null,
            TopPharmacies: null,
            TopProducts: null,
            Unavailable: unavailable.Select(entry => new SalesOverviewUnavailable(entry.Figure, entry.Reason)).ToList());

    // ---- the shape ----

    [Fact]
    public void The_sales_object_carries_exactly_the_contract_fields()
    {
        Assert.Equal(
            ["discountBasis", "totals", "comparison", "trend", "activePharmacies", "topPharmacies", "topProducts", "unavailable"],
            PropertiesOf(typeof(SalesOverviewResult)));
    }

    [Fact]
    public void The_totals_carry_exactly_the_seven_figures_with_no_pre_discount_field()
    {
        // No pre-discount amount is displayed; a pre-discount figure, were one ever needed, is
        // computed server-side and invoice-only (invoice gross before discounts + invoice line and
        // document discounts; return discounts never enter it). Nothing is labelled "preDiscount".
        var properties = PropertiesOf(typeof(SalesOverviewTotals));
        Assert.Equal(["net", "gross", "returns", "discounts", "vat", "vatInvoice", "vatReturn"], properties);
        Assert.DoesNotContain(properties, name => name.Contains("pre", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void The_overview_page_derives_no_sales_figure_client_side()
    {
        // T079 regression (critic C4, FR-015): the Overview must not compute a KPI client-side (the
        // removed «مبلغ پیش از تخفیف» note was derived in the browser as gross + discounts — wrong
        // twice: server-side KPI rule, and return discounts added to an invoice-only gross).
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "OverviewPurchasing.tsx"));

        Assert.DoesNotContain("preDiscount", text, StringComparison.Ordinal);
        Assert.DoesNotContain("پیش از تخفیف", text, StringComparison.Ordinal);

        // No arithmetic over the sales totals in the browser: the figures are displayed as delivered.
        Assert.DoesNotContain("Number(sales.totals.", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_comparison_and_trend_points_carry_the_contract_fields()
    {
        Assert.Equal(["previousMonth", "previousNet", "delta", "percent"], PropertiesOf(typeof(SalesOverviewComparison)));
        Assert.Equal(["month", "net", "available"], PropertiesOf(typeof(SalesOverviewTrendPoint)));
        Assert.Equal(["key", "name", "net", "unknown"], PropertiesOf(typeof(SalesOverviewRankedItem)));
        Assert.Equal(["figure", "reason"], PropertiesOf(typeof(SalesOverviewUnavailable)));
    }

    [Fact]
    public void No_figure_is_a_profit_margin_or_cash_field()
    {
        // FR-018: net sales, cash received and receivables balance are separate formulas; a price
        // difference is never profit or margin. The sales object holds none of them.
        foreach (var type in new[] { typeof(SalesOverviewResult), typeof(SalesOverviewTotals), typeof(SalesOverviewComparison) })
        {
            var names = string.Join(",", PropertiesOf(type));
            Assert.DoesNotContain("profit", names, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("margin", names, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("cash", names, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("receivable", names, StringComparison.OrdinalIgnoreCase);
        }
    }

    // ---- availability pairing ----

    [Fact]
    public void An_unverified_sales_item_blanks_its_figures_with_matching_unavailable_entries()
    {
        var result = UnavailableResult(
            ("net", SalesMetricAvailability.SourceItemUnverified),
            ("gross", SalesMetricAvailability.SourceItemUnverified),
            ("returns", SalesMetricAvailability.SourceItemUnverified),
            ("discounts", SalesMetricAvailability.SourceItemUnverified),
            ("comparison", SalesMetricAvailability.SourceItemUnverified),
            ("trend", SalesMetricAvailability.SourceItemUnverified),
            ("topPharmacies", SalesMetricAvailability.SourceItemUnverified),
            ("topProducts", SalesMetricAvailability.SourceItemUnverified));

        // Every unavailable figure is null; VAT and active pharmacies stay shown (independent items).
        Assert.Null(result.Totals.Net);
        Assert.Null(result.Totals.Gross);
        Assert.Null(result.Totals.Returns);
        Assert.Null(result.Totals.Discounts);
        Assert.Null(result.Comparison);
        Assert.All(result.Trend, point => Assert.False(point.Available));
        Assert.Null(result.TopPharmacies);
        Assert.Null(result.TopProducts);

        Assert.Contains(result.Unavailable, entry => entry.Figure == "net" && entry.Reason == SalesMetricAvailability.SourceItemUnverified);
        Assert.DoesNotContain(result.Unavailable, entry => entry.Figure == "vat");
        Assert.DoesNotContain(result.Unavailable, entry => entry.Figure == "activePharmacies");
    }

    [Fact]
    public void An_unverified_product_master_blanks_only_top_products()
    {
        var result = UnavailableResult(("topProducts", SalesMetricAvailability.SourceItemUnverified));

        Assert.Null(result.TopProducts);
        Assert.Null(result.Totals.Net);
        Assert.Null(result.Totals.Vat);
        Assert.Null(result.ActivePharmacies);
        Assert.Null(result.TopPharmacies);
        Assert.Empty(result.Unavailable.Where(entry => entry.Figure != "topProducts"));
    }

    // ---- serialization ----

    [Fact]
    public void The_json_shape_matches_the_contract_example()
    {
        var result = new SalesOverviewResult(
            DiscountBasis: "lineAndDocument",
            Totals: new SalesOverviewTotals(
                "123456.0000", "150000.0000", "26544.0000", "3000.0000", "9000.0000", "10500.0000", "1500.0000"),
            Comparison: new SalesOverviewComparison("1405-07", "120000.0000", "3456.0000", "2.88"),
            Trend: [new SalesOverviewTrendPoint("1404-09", null, false), new SalesOverviewTrendPoint("1405-08", "123456.0000", true)],
            ActivePharmacies: 42,
            TopPharmacies: [new SalesOverviewRankedItem("~unknown", "نامشخص", "5000.0000", true)],
            TopProducts: [new SalesOverviewRankedItem("501", "آملوخین", "9000.0000", false)],
            Unavailable: []);

        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var json = JsonDocument.Parse(JsonSerializer.Serialize(result, options));

        var sales = json.RootElement;
        Assert.Equal("lineAndDocument", sales.GetProperty("discountBasis").GetString());
        Assert.Equal("123456.0000", sales.GetProperty("totals").GetProperty("net").GetString());
        Assert.Equal("2.88", sales.GetProperty("comparison").GetProperty("percent").GetString());
        Assert.Equal(42, sales.GetProperty("activePharmacies").GetInt32());
        Assert.Equal("~unknown", sales.GetProperty("topPharmacies")[0].GetProperty("key").GetString());
        Assert.Equal("نامشخص", sales.GetProperty("topPharmacies")[0].GetProperty("name").GetString());
        Assert.False(sales.GetProperty("trend")[0].GetProperty("available").GetBoolean());
        Assert.True(sales.GetProperty("trend")[1].GetProperty("available").GetBoolean());
        Assert.Equal("1405-08", sales.GetProperty("trend")[1].GetProperty("month").GetString());
    }

    // ---- the purchasing payload beside it ----

    [Fact]
    public void The_purchasing_payload_keeps_its_fields_and_gains_only_the_sales_object()
    {
        var properties = PropertiesOf(typeof(PurchasingOverviewResult));

        // Every Release 1 field is still there, byte-compatible in meaning...
        foreach (var expected in new[]
                 {
                     "month", "monthLabel", "dataLabel", "lastSuccessfulSync", "currency", "currencyLabel",
                     "discountBasis", "totals", "comparison", "trend", "activeVendors", "topVendors",
                     "topProducts", "unavailable", "dataQuality",
                 })
        {
            Assert.Contains(expected, properties);
        }

        // ...and the only addition is the sales object.
        Assert.Equal("sales", properties[^1]);
        Assert.Equal(properties.Count, 16);
    }

    [Fact]
    public void The_sales_service_reads_the_sales_basis_never_the_purchasing_basis()
    {
        // The section's discountBasis comes from the map's salesDiscountBasis (value + status),
        // resolved through SalesMapping.EffectiveSalesBasis — not Purchasing__DiscountBasis.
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

        var mapping = new SalesMapping(map.Map!, isProduction: false);
        Assert.Equal(SalesDiscountBasis.LineAndDocument, mapping.EffectiveSalesBasis(null));
        Assert.NotEqual(map.Map!.DiscountBasisValue, mapping.EffectiveSalesBasis(null));
    }
}
