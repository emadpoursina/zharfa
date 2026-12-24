namespace Zharfa.Api.Tests.Purchasing;

using System.Text.Json.Nodes;
using Zharfa.Api.Mabna.Sync;
using Zharfa.Api.Purchasing;

/// <summary>
/// Per-figure sales availability (data-model.md §4, research R2): every row of the dependency map,
/// production vs demo, reason codes and figure independence. Pure: no I/O beyond the built map.
/// </summary>
public class SalesMetricAvailabilityTests
{
    /// <summary>Builds a sales map whose items carry the given status everywhere.</summary>
    private static SourceMap Map(
        string status = "confirmed",
        Action<JsonObject>? edit = null)
    {
        var root = new JsonObject
        {
            ["version"] = 1,
            ["salesDiscountBasis"] = new JsonObject { ["value"] = "lineAndDocument", ["status"] = status },
            ["productMaster"] = new JsonObject { ["shared"] = true, ["status"] = status },
            ["entities"] = new JsonObject
            {
                ["vendor"] = new JsonObject
                {
                    ["object"] = "dbo.SimVendor", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
                    ["key"] = new JsonObject { ["column"] = "VendorID", ["status"] = status },
                    ["name"] = new JsonObject { ["column"] = "VendorName", ["status"] = status },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["product"] = new JsonObject
                {
                    ["object"] = "dbo.SimProduct", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
                    ["key"] = new JsonObject { ["column"] = "ProductID", ["status"] = status },
                    ["name"] = new JsonObject { ["column"] = "ProductName", ["status"] = status },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["purchaseInvoice"] = new JsonObject
                {
                    ["object"] = "dbo.SimInvDoc", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
                    ["filter"] = new JsonArray(new JsonObject { ["column"] = "SimOpCode", ["op"] = "Eq", ["value"] = 11, ["status"] = status }),
                    ["key"] = new JsonObject { ["column"] = "DocID", ["status"] = status },
                    ["date"] = new JsonObject { ["column"] = "SimDocDate", ["format"] = "jalaliText", ["status"] = status },
                    ["cancelled"] = new JsonObject { ["rule"] = "none", ["status"] = status },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["purchaseReturn"] = new JsonObject
                {
                    ["object"] = "dbo.SimRetDoc", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
                    ["filter"] = new JsonArray(new JsonObject { ["column"] = "SimOpCode", ["op"] = "Eq", ["value"] = 12, ["status"] = status }),
                    ["key"] = new JsonObject { ["column"] = "DocID", ["status"] = status },
                    ["date"] = new JsonObject { ["column"] = "SimDocDate", ["format"] = "jalaliText", ["status"] = status },
                    ["cancelled"] = new JsonObject { ["rule"] = "none", ["status"] = status },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["purchaseLine"] = new JsonObject
                {
                    ["object"] = "dbo.SimInvDocItem", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
                    ["key"] = new JsonObject { ["column"] = "ItemID", ["status"] = status },
                    ["documentKey"] = new JsonObject { ["column"] = "DocID", ["status"] = status },
                    ["grossAmount"] = new JsonObject { ["column"] = "SimLineAmount", ["amountSign"] = "abs", ["status"] = status },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["pharmacy"] = new JsonObject
                {
                    ["object"] = "dbo.SimPharmacy", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
                    ["key"] = new JsonObject { ["column"] = "SimPharmacyId", ["status"] = status },
                    ["name"] = new JsonObject { ["column"] = "SimPharmacyName", ["status"] = status },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["salesRepresentative"] = new JsonObject
                {
                    ["object"] = "dbo.SimRepresentative", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
                    ["key"] = new JsonObject { ["column"] = "SimRepId", ["status"] = status },
                    ["name"] = new JsonObject { ["column"] = "SimRepName", ["status"] = status },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["salesInvoice"] = new JsonObject
                {
                    ["object"] = "dbo.SimSalesDoc", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
                    ["filter"] = new JsonArray(new JsonObject { ["column"] = "SimDocKind", ["op"] = "Eq", ["value"] = 21, ["status"] = status }),
                    ["key"] = new JsonObject { ["column"] = "SimDocId", ["status"] = status },
                    ["date"] = new JsonObject { ["column"] = "SimDocDate", ["format"] = "jalaliInt", ["status"] = status },
                    ["pharmacyKey"] = new JsonObject { ["column"] = "SimPharmacyId", ["status"] = status },
                    ["docDiscount"] = new JsonObject { ["column"] = "SimDocDisc", ["status"] = status },
                    ["cancelled"] = new JsonObject { ["rule"] = "none", ["status"] = status },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["salesReturn"] = new JsonObject
                {
                    ["object"] = "dbo.SimSalesDoc", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
                    ["filter"] = new JsonArray(new JsonObject { ["column"] = "SimDocKind", ["op"] = "Eq", ["value"] = 22, ["status"] = status }),
                    ["key"] = new JsonObject { ["column"] = "SimDocId", ["status"] = status },
                    ["date"] = new JsonObject { ["column"] = "SimDocDate", ["format"] = "jalaliInt", ["status"] = status },
                    ["pharmacyKey"] = new JsonObject { ["column"] = "SimPharmacyId", ["status"] = status },
                    ["docDiscount"] = new JsonObject { ["column"] = "SimDocDisc", ["status"] = status },
                    ["cancelled"] = new JsonObject { ["rule"] = "none", ["status"] = status },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["salesLine"] = new JsonObject
                {
                    ["object"] = "dbo.SimSalesItem", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
                    ["key"] = new JsonObject { ["column"] = "SimItemId", ["status"] = status },
                    ["documentKey"] = new JsonObject { ["column"] = "SimDocId", ["status"] = status },
                    ["productKey"] = new JsonObject { ["column"] = "SimProductId", ["status"] = status },
                    ["grossAmount"] = new JsonObject { ["column"] = "SimLineAmount", ["amountSign"] = "abs", ["status"] = status },
                    ["lineDiscount"] = new JsonObject { ["column"] = "SimDisc", ["status"] = status },
                    ["vat"] = new JsonObject { ["column"] = "SimVat", ["status"] = status },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["receivableDocument"] = new JsonObject
                {
                    ["object"] = "dbo.SimReceivableDoc", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
                    ["key"] = new JsonObject { ["column"] = "SimRecDocId", ["status"] = status },
                    ["date"] = new JsonObject { ["column"] = "SimRecDate", ["format"] = "jalaliText", ["status"] = status },
                    ["pharmacyKey"] = new JsonObject { ["column"] = "SimPharmacyId", ["status"] = status },
                    ["amount"] = new JsonObject { ["column"] = "SimRecAmount", ["amountSign"] = "asIs", ["status"] = status },
                    ["cancelled"] = new JsonObject { ["rule"] = "column", ["column"] = "SimIsCancelled", ["value"] = 1, ["status"] = status },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["receivableCheque"] = new JsonObject
                {
                    ["object"] = "dbo.SimReceivableCheque", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
                    ["key"] = new JsonObject { ["column"] = "SimChequeId", ["status"] = status },
                    ["date"] = new JsonObject { ["column"] = "SimChequeDate", ["format"] = "jalaliText", ["status"] = status },
                    ["pharmacyKey"] = new JsonObject { ["column"] = "SimPharmacyId", ["status"] = status },
                    ["amount"] = new JsonObject { ["column"] = "SimChequeAmount", ["amountSign"] = "abs", ["status"] = status },
                    ["instrumentType"] = new JsonObject { ["column"] = "SimChequeType", ["status"] = status },
                    ["state"] = new JsonObject { ["column"] = "SimChequeState", ["status"] = status },
                    ["cancelled"] = new JsonObject { ["rule"] = "column", ["column"] = "SimIsCancelled", ["value"] = 1, ["status"] = status },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
            },
        };

        edit?.Invoke(root);

        var result = SourceMap.Parse(root.ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        return result.Map!;
    }

    private static JsonObject Entity(JsonObject root, string name) => root["entities"]![name]!.AsObject();

    private static IReadOnlyDictionary<string, string?> Evaluate(
        SourceMap? map, bool isProduction, bool hasSync = true, string? basis = SalesDiscountBasis.LineAndDocument) =>
        SalesMetricAvailability.Evaluate(map, isProduction, hasSync, basis);

    private static void Available(IReadOnlyDictionary<string, string?> reasons, params string[] figures)
    {
        foreach (var figure in figures)
        {
            Assert.True(reasons.TryGetValue(figure, out var reason) && reason is null, $"{figure} should be available");
        }
    }

    private static void Unavailable(IReadOnlyDictionary<string, string?> reasons, string expectedReason, params string[] figures)
    {
        foreach (var figure in figures)
        {
            Assert.True(reasons.TryGetValue(figure, out var reason), $"{figure} should be evaluated");
            Assert.Equal(expectedReason, reason);
        }
    }

    [Fact]
    public void A_confirmed_map_makes_every_figure_available_in_both_modes()
    {
        var map = Map("confirmed");

        var demo = Evaluate(map, isProduction: false);
        Assert.Empty(demo.Where(kv => kv.Value is not null));

        var production = Evaluate(map, isProduction: true);
        Assert.Empty(production.Where(kv => kv.Value is not null));
    }

    [Fact]
    public void A_candidate_map_is_usable_in_demo_but_unverified_in_production()
    {
        var map = Map("candidate");

        var demo = Evaluate(map, isProduction: false);
        Assert.Empty(demo.Where(kv => kv.Value is not null));

        var production = Evaluate(map, isProduction: true);
        Assert.Empty(production.Where(kv => kv.Value is not SalesMetricAvailability.SourceItemUnverified));
    }

    [Fact]
    public void No_successful_sync_makes_every_figure_unavailable()
    {
        var map = Map("confirmed");

        var reasons = Evaluate(map, isProduction: false, hasSync: false);

        Assert.Empty(reasons.Where(kv => kv.Value != SalesMetricAvailability.NoSuccessfulSync));
    }

    [Fact]
    public void A_null_map_makes_every_figure_unmapped()
    {
        var withoutSync = Evaluate(null, isProduction: false, hasSync: false);
        Assert.Empty(withoutSync.Where(kv => kv.Value != SalesMetricAvailability.NoSuccessfulSync));

        // With a sync assumed but no map, every item is unmapped.
        var withSync = SalesMetricAvailability.Evaluate(null, isProduction: false, hasSucceededSync: true, salesBasis: null);
        Assert.Empty(withSync.Where(kv => kv.Value != SalesMetricAvailability.SourceItemUnmapped));
    }

    [Fact]
    public void A_missing_optional_sales_entity_blanks_only_its_own_figures()
    {
        var map = Map("confirmed", root => root["entities"]!.AsObject().Remove("pharmacy"));

        var reasons = Evaluate(map, isProduction: true);

        Unavailable(reasons, SalesMetricAvailability.SourceItemUnmapped,
            SalesMetricAvailability.FigureActivePharmacies, SalesMetricAvailability.FigureTopPharmacies);
        Available(reasons,
            SalesMetricAvailability.FigureNet, SalesMetricAvailability.FigureGross,
            SalesMetricAvailability.FigureReturns, SalesMetricAvailability.FigureDiscounts,
            SalesMetricAvailability.FigureVat, SalesMetricAvailability.FigureTrend,
            SalesMetricAvailability.FigureComparison, SalesMetricAvailability.FigureTopProducts);
    }

    [Fact]
    public void A_missing_salesDiscountBasis_blanks_the_line_amount_family_but_not_vat_or_active_pharmacies()
    {
        var map = Map("confirmed", root => root.Remove("salesDiscountBasis"));

        var reasons = Evaluate(map, isProduction: true, basis: null);

        Unavailable(reasons, SalesMetricAvailability.SourceItemUnmapped,
            SalesMetricAvailability.FigureNet, SalesMetricAvailability.FigureGross,
            SalesMetricAvailability.FigureReturns, SalesMetricAvailability.FigureDiscounts,
            SalesMetricAvailability.FigureComparison, SalesMetricAvailability.FigureTrend,
            SalesMetricAvailability.FigureTopPharmacies, SalesMetricAvailability.FigureTopProducts);
        Available(reasons, SalesMetricAvailability.FigureVat, SalesMetricAvailability.FigureActivePharmacies);
    }

    [Fact]
    public void An_unverified_salesDiscountBasis_blanks_the_line_amount_family_in_production()
    {
        var map = Map("confirmed", root => root["salesDiscountBasis"]!["status"] = "candidate");

        var reasons = Evaluate(map, isProduction: true, basis: null);

        Unavailable(reasons, SalesMetricAvailability.SourceItemUnverified,
            SalesMetricAvailability.FigureNet, SalesMetricAvailability.FigureGross,
            SalesMetricAvailability.FigureReturns, SalesMetricAvailability.FigureDiscounts,
            SalesMetricAvailability.FigureComparison, SalesMetricAvailability.FigureTrend,
            SalesMetricAvailability.FigureTopPharmacies, SalesMetricAvailability.FigureTopProducts);
        Available(reasons, SalesMetricAvailability.FigureVat, SalesMetricAvailability.FigureActivePharmacies);
    }

    [Fact]
    public void LineAndDocument_needs_the_document_discount_on_both_headers()
    {
        SourceMap WithInvoiceDiscount(string status) => Map("confirmed", root =>
            Entity(root, "salesInvoice")["docDiscount"]!["status"] = status);

        var usable = Evaluate(WithInvoiceDiscount("confirmed"), isProduction: true, basis: SalesDiscountBasis.LineAndDocument);
        Assert.Null(usable[SalesMetricAvailability.FigureNet]);

        var unverified = Evaluate(WithInvoiceDiscount("candidate"), isProduction: true, basis: SalesDiscountBasis.LineAndDocument);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, unverified[SalesMetricAvailability.FigureNet]);

        // Under basis line the document discount is not needed: unverified docDiscount blanks nothing.
        var lineBasis = Evaluate(WithInvoiceDiscount("candidate"), isProduction: true, basis: SalesDiscountBasis.Line);
        Assert.Null(lineBasis[SalesMetricAvailability.FigureNet]);
    }

    [Fact]
    public void Vat_needs_the_line_vat_but_not_the_discount_basis()
    {
        var map = Map("confirmed", root => Entity(root, "salesLine")["vat"]!["status"] = "candidate");

        var reasons = Evaluate(map, isProduction: true, basis: null);

        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, reasons[SalesMetricAvailability.FigureVat]);
        Available(reasons, SalesMetricAvailability.FigureActivePharmacies);
    }

    [Fact]
    public void An_unverified_pharmacy_name_blanks_only_top_pharmacies()
    {
        var map = Map("confirmed", root => Entity(root, "pharmacy")["name"]!["status"] = "candidate");

        var reasons = Evaluate(map, isProduction: true);

        Unavailable(reasons, SalesMetricAvailability.SourceItemUnverified, SalesMetricAvailability.FigureTopPharmacies);
        Available(reasons,
            SalesMetricAvailability.FigureActivePharmacies, SalesMetricAvailability.FigureNet,
            SalesMetricAvailability.FigureVat, SalesMetricAvailability.FigureTopProducts);
    }

    [Fact]
    public void An_unverified_document_pharmacy_key_blanks_active_and_top_pharmacies_only()
    {
        var map = Map("confirmed", root =>
        {
            Entity(root, "salesInvoice")["pharmacyKey"]!["status"] = "candidate";
            Entity(root, "salesReturn")["pharmacyKey"]!["status"] = "candidate";
        });

        var reasons = Evaluate(map, isProduction: true);

        Unavailable(reasons, SalesMetricAvailability.SourceItemUnverified,
            SalesMetricAvailability.FigureActivePharmacies, SalesMetricAvailability.FigureTopPharmacies);
        Available(reasons,
            SalesMetricAvailability.FigureNet, SalesMetricAvailability.FigureGross,
            SalesMetricAvailability.FigureVat, SalesMetricAvailability.FigureTrend,
            SalesMetricAvailability.FigureComparison, SalesMetricAvailability.FigureTopProducts);
    }

    [Fact]
    public void An_unverified_productMaster_blanks_only_top_products()
    {
        var map = Map("confirmed", root => root["productMaster"]!["status"] = "candidate");

        var reasons = Evaluate(map, isProduction: true);

        Unavailable(reasons, SalesMetricAvailability.SourceItemUnverified, SalesMetricAvailability.FigureTopProducts);
        Available(reasons,
            SalesMetricAvailability.FigureNet, SalesMetricAvailability.FigureGross,
            SalesMetricAvailability.FigureReturns, SalesMetricAvailability.FigureDiscounts,
            SalesMetricAvailability.FigureVat, SalesMetricAvailability.FigureComparison,
            SalesMetricAvailability.FigureTrend, SalesMetricAvailability.FigureActivePharmacies,
            SalesMetricAvailability.FigureTopPharmacies);
    }

    [Fact]
    public void A_missing_productMaster_blanks_only_top_products()
    {
        var map = Map("confirmed", root => root.Remove("productMaster"));

        var reasons = Evaluate(map, isProduction: true);

        Unavailable(reasons, SalesMetricAvailability.SourceItemUnmapped, SalesMetricAvailability.FigureTopProducts);
        Available(reasons, SalesMetricAvailability.FigureNet, SalesMetricAvailability.FigureTopPharmacies);
    }

    [Fact]
    public void An_unverified_product_master_or_link_blanks_only_top_products()
    {
        var map = Map("confirmed", root => Entity(root, "product")["name"]!["status"] = "candidate");
        var reasons = Evaluate(map, isProduction: true);
        Unavailable(reasons, SalesMetricAvailability.SourceItemUnverified, SalesMetricAvailability.FigureTopProducts);
        Available(reasons, SalesMetricAvailability.FigureNet);

        var linkMap = Map("confirmed", root => Entity(root, "salesLine")["productKey"]!["status"] = "candidate");
        var linkReasons = Evaluate(linkMap, isProduction: true);
        Unavailable(linkReasons, SalesMetricAvailability.SourceItemUnverified, SalesMetricAvailability.FigureTopProducts);
        Available(linkReasons, SalesMetricAvailability.FigureNet);
    }

    [Fact]
    public void An_unverified_sales_line_discount_blanks_the_line_amount_family_but_not_vat()
    {
        var map = Map("confirmed", root => Entity(root, "salesLine")["lineDiscount"]!["status"] = "candidate");

        var reasons = Evaluate(map, isProduction: true);

        Unavailable(reasons, SalesMetricAvailability.SourceItemUnverified, SalesMetricAvailability.FigureNet);
        Available(reasons, SalesMetricAvailability.FigureVat, SalesMetricAvailability.FigureActivePharmacies);
    }

    [Fact]
    public void Receivable_entities_blank_no_figure()
    {
        var map = Map("confirmed", root =>
        {
            var entities = root["entities"]!.AsObject();
            entities.Remove("receivableDocument");
            entities.Remove("receivableCheque");
        });

        var reasons = Evaluate(map, isProduction: true);

        Assert.Empty(reasons.Where(kv => kv.Value is not null));
    }

    [Fact]
    public void An_unverified_sales_representative_blanks_no_figure()
    {
        // The representative entity is stored but no Phase 8 metric depends on it.
        var map = Map("confirmed", root => root["entities"]!.AsObject().Remove("salesRepresentative"));

        var reasons = Evaluate(map, isProduction: true);

        Assert.Empty(reasons.Where(kv => kv.Value is not null));
    }

    [Fact]
    public void The_comparison_and_trend_follow_net_availability()
    {
        // A net-only dependency (the line discount) blanks net, comparison and trend, while VAT
        // (which does not need the line discount) stays available.
        var map = Map("confirmed", root => Entity(root, "salesLine")["lineDiscount"]!["status"] = "candidate");

        var reasons = Evaluate(map, isProduction: true);

        Unavailable(reasons, SalesMetricAvailability.SourceItemUnverified,
            SalesMetricAvailability.FigureNet, SalesMetricAvailability.FigureComparison, SalesMetricAvailability.FigureTrend);
        Available(reasons, SalesMetricAvailability.FigureVat);
    }
}
