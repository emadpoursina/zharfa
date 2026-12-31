namespace Zharfa.Api.Tests.Purchasing;

using System.Text.Json.Nodes;
using Zharfa.Api.Mabna;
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
            ["customerTypes"] = new JsonObject
            {
                ["pharmacyValues"] = new JsonArray("SimKindPharmacy"),
                ["status"] = status,
            },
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
                    ["type"] = new JsonObject { ["column"] = "SimPharmacyType", ["status"] = status },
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
                    ["representativeKey"] = new JsonObject { ["column"] = "SimRepId", ["status"] = status },
                    ["docDiscount"] = new JsonObject { ["column"] = "SimDocDisc", ["status"] = status },
                    ["tax"] = new JsonObject { ["column"] = "SimTax", ["status"] = status },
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
                    ["tax"] = new JsonObject { ["column"] = "SimTax", ["status"] = status },
                    ["cancelled"] = new JsonObject { ["rule"] = "none", ["status"] = status },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["salesLine"] = new JsonObject
                {
                    ["object"] = "dbo.SimSalesItem", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
                    ["key"] = new JsonObject { ["column"] = "SimItemId", ["status"] = status },
                    ["documentKey"] = new JsonObject { ["column"] = "SimDocId", ["status"] = status },
                    ["productKey"] = new JsonObject { ["column"] = "SimProductId", ["status"] = status },
                    ["quantity"] = new JsonObject { ["column"] = "SimQty", ["status"] = status },
                    ["grossAmount"] = new JsonObject { ["column"] = "SimLineAmount", ["amountSign"] = "abs", ["status"] = status },
                    ["lineDiscount"] = new JsonObject { ["column"] = "SimDisc", ["status"] = status },
                    ["vat"] = new JsonObject { ["column"] = "SimVat", ["status"] = status },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["salesReturnLine"] = new JsonObject
                {
                    ["object"] = "dbo.SimInvDocItem", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
                    ["key"] = new JsonObject { ["column"] = "SimLineId", ["status"] = status },
                    ["documentKey"] = new JsonObject { ["column"] = "SimDocId", ["status"] = status },
                    ["productKey"] = new JsonObject { ["column"] = "SimProductId", ["status"] = status },
                    ["quantity"] = new JsonObject { ["column"] = "SimQuantity", ["status"] = status },
                    ["grossAmount"] = new JsonObject
                    {
                        ["multiply"] = new JsonArray("SimQuantity", "SimPrice"),
                        ["amountSign"] = "abs",
                        ["status"] = status,
                    },
                    ["lineDiscount"] = new JsonObject { ["column"] = "SimLineDiscount", ["status"] = status },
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
            SalesMetricAvailability.FigureActivePharmacies, SalesMetricAvailability.FigureTopPharmacies,
            SalesMetricAvailability.FigureNonPharmacyNet);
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
            SalesMetricAvailability.FigureWithTax, SalesMetricAvailability.FigureComparison,
            SalesMetricAvailability.FigureTrend, SalesMetricAvailability.FigureTopPharmacies,
            SalesMetricAvailability.FigureTopProducts);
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
            SalesMetricAvailability.FigureWithTax, SalesMetricAvailability.FigureComparison,
            SalesMetricAvailability.FigureTrend, SalesMetricAvailability.FigureTopPharmacies,
            SalesMetricAvailability.FigureTopProducts);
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
    public void Vat_needs_both_header_tax_items_and_not_the_discount_basis_or_line_vat()
    {
        var invoiceTax = Evaluate(Map("confirmed", root => Entity(root, "salesInvoice")["tax"]!["status"] = "candidate"),
            isProduction: true, basis: null);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, invoiceTax[SalesMetricAvailability.FigureVat]);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, invoiceTax[SalesMetricAvailability.FigureWithTax]);
        Available(invoiceTax, SalesMetricAvailability.FigureNet, SalesMetricAvailability.FigureActivePharmacies);

        var returnTax = Evaluate(Map("confirmed", root => Entity(root, "salesReturn")["tax"]!["status"] = "candidate"),
            isProduction: true, basis: null);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, returnTax[SalesMetricAvailability.FigureVat]);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, returnTax[SalesMetricAvailability.FigureWithTax]);
        Available(returnTax, SalesMetricAvailability.FigureNet, SalesMetricAvailability.FigureActivePharmacies);

        // Retired line VAT never drives VAT.
        var lineVat = Evaluate(Map("confirmed", root => Entity(root, "salesLine")["vat"]!["status"] = "candidate"),
            isProduction: true, basis: null);
        Available(lineVat, SalesMetricAvailability.FigureVat, SalesMetricAvailability.FigureWithTax,
            SalesMetricAvailability.FigureNet);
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
    public void An_unverified_document_pharmacy_key_blanks_active_and_top_pharmacies_and_non_pharmacy_net()
    {
        var map = Map("confirmed", root =>
        {
            Entity(root, "salesInvoice")["pharmacyKey"]!["status"] = "candidate";
            Entity(root, "salesReturn")["pharmacyKey"]!["status"] = "candidate";
        });

        var reasons = Evaluate(map, isProduction: true);

        Unavailable(reasons, SalesMetricAvailability.SourceItemUnverified,
            SalesMetricAvailability.FigureActivePharmacies, SalesMetricAvailability.FigureTopPharmacies,
            SalesMetricAvailability.FigureNonPharmacyNet);
        Available(reasons,
            SalesMetricAvailability.FigureNet, SalesMetricAvailability.FigureGross,
            SalesMetricAvailability.FigureVat, SalesMetricAvailability.FigureTrend,
            SalesMetricAvailability.FigureComparison, SalesMetricAvailability.FigureTopProducts);
    }

    [Fact]
    public void Unusable_pharmacy_type_or_customer_types_blanks_only_pharmacy_figures_and_non_pharmacy_net()
    {
        var typeGap = Evaluate(Map("confirmed", root => Entity(root, "pharmacy")["type"]!["status"] = "candidate"),
            isProduction: true);
        Unavailable(typeGap, SalesMetricAvailability.SourceItemUnverified,
            SalesMetricAvailability.FigureActivePharmacies, SalesMetricAvailability.FigureTopPharmacies,
            SalesMetricAvailability.FigureNonPharmacyNet);
        Available(typeGap,
            SalesMetricAvailability.FigureNet, SalesMetricAvailability.FigureGross,
            SalesMetricAvailability.FigureReturns, SalesMetricAvailability.FigureDiscounts,
            SalesMetricAvailability.FigureVat, SalesMetricAvailability.FigureWithTax,
            SalesMetricAvailability.FigureComparison, SalesMetricAvailability.FigureTrend,
            SalesMetricAvailability.FigureTopProducts);

        var customerTypesGap = Evaluate(Map("confirmed", root => root["customerTypes"]!["status"] = "candidate"),
            isProduction: true);
        Unavailable(customerTypesGap, SalesMetricAvailability.SourceItemUnverified,
            SalesMetricAvailability.FigureActivePharmacies, SalesMetricAvailability.FigureTopPharmacies,
            SalesMetricAvailability.FigureNonPharmacyNet);
        Available(customerTypesGap, SalesMetricAvailability.FigureNet, SalesMetricAvailability.FigureVat,
            SalesMetricAvailability.FigureTopProducts);

        var noTypes = Evaluate(Map("confirmed", root => root.Remove("customerTypes")), isProduction: true);
        Unavailable(noTypes, SalesMetricAvailability.SourceItemUnmapped,
            SalesMetricAvailability.FigureActivePharmacies, SalesMetricAvailability.FigureTopPharmacies,
            SalesMetricAvailability.FigureNonPharmacyNet);
        Available(noTypes, SalesMetricAvailability.FigureNet, SalesMetricAvailability.FigureVat,
            SalesMetricAvailability.FigureTopProducts);

        var noValues = Evaluate(Map("confirmed", root => root["customerTypes"]!["pharmacyValues"] = new JsonArray()),
            isProduction: true);
        Unavailable(noValues, SalesMetricAvailability.SourceItemUnmapped,
            SalesMetricAvailability.FigureActivePharmacies, SalesMetricAvailability.FigureTopPharmacies,
            SalesMetricAvailability.FigureNonPharmacyNet);
        Available(noValues, SalesMetricAvailability.FigureNet, SalesMetricAvailability.FigureVat);
    }

    [Fact]
    public void Top_products_needs_the_product_link_on_both_line_entities()
    {
        var returnProductGap = Evaluate(Map("confirmed", root =>
            Entity(root, "salesReturnLine")["productKey"]!["status"] = "candidate"), isProduction: true);

        Unavailable(returnProductGap, SalesMetricAvailability.SourceItemUnverified,
            SalesMetricAvailability.FigureTopProducts);
        Available(returnProductGap,
            SalesMetricAvailability.FigureNet, SalesMetricAvailability.FigureGross,
            SalesMetricAvailability.FigureReturns, SalesMetricAvailability.FigureDiscounts,
            SalesMetricAvailability.FigureVat, SalesMetricAvailability.FigureActivePharmacies,
            SalesMetricAvailability.FigureTopPharmacies, SalesMetricAvailability.FigureNonPharmacyNet);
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

    [Fact]
    public void A_return_line_or_its_line_discount_blanks_net_family_but_not_vat()
    {
        var missing = Evaluate(Map("confirmed", root =>
        {
            MakeKeysComposite(root);
            Entity(root, "salesReturnLine")["status"] = "candidate";
        }), isProduction: true);
        Unavailable(missing, SalesMetricAvailability.SourceItemUnverified,
            SalesMetricAvailability.FigureNet, SalesMetricAvailability.FigureGross,
            SalesMetricAvailability.FigureReturns, SalesMetricAvailability.FigureDiscounts,
            SalesMetricAvailability.FigureWithTax, SalesMetricAvailability.FigureComparison,
            SalesMetricAvailability.FigureTrend, SalesMetricAvailability.FigureTopPharmacies,
            SalesMetricAvailability.FigureTopProducts, SalesMetricAvailability.FigureActivePharmacies);
        Available(missing, SalesMetricAvailability.FigureVat);

        var discount = Evaluate(Map("confirmed", root =>
            Entity(root, "salesReturnLine")["lineDiscount"]!["status"] = "candidate"), isProduction: true);
        Unavailable(discount, SalesMetricAvailability.SourceItemUnverified,
            SalesMetricAvailability.FigureNet, SalesMetricAvailability.FigureGross,
            SalesMetricAvailability.FigureReturns, SalesMetricAvailability.FigureDiscounts,
            SalesMetricAvailability.FigureWithTax);
        Available(discount, SalesMetricAvailability.FigureVat, SalesMetricAvailability.FigureActivePharmacies);
    }

    [Fact]
    public void With_tax_depends_on_net_and_vat_and_takes_the_first_reason()
    {
        // Net unavailable (line discount unverified), VAT available: withTax follows net.
        var netGap = Evaluate(Map("confirmed", root => Entity(root, "salesLine")["lineDiscount"]!["status"] = "candidate"),
            isProduction: true);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, netGap[SalesMetricAvailability.FigureNet]);
        Assert.Null(netGap[SalesMetricAvailability.FigureVat]);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, netGap[SalesMetricAvailability.FigureWithTax]);

        // VAT unavailable (header tax), net available: withTax follows VAT.
        var vatGap = Evaluate(Map("confirmed", root => Entity(root, "salesReturn")["tax"]!["status"] = "candidate"),
            isProduction: true);
        Assert.Null(vatGap[SalesMetricAvailability.FigureNet]);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, vatGap[SalesMetricAvailability.FigureVat]);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, vatGap[SalesMetricAvailability.FigureWithTax]);

        // Both unavailable: withTax reports the net reason first (the basis is unmapped).
        var both = Evaluate(Map("confirmed", root =>
        {
            root.Remove("salesDiscountBasis");
            Entity(root, "salesInvoice")["tax"]!["status"] = "candidate";
        }), isProduction: true, basis: null);
        Assert.Equal(SalesMetricAvailability.SourceItemUnmapped, both[SalesMetricAvailability.FigureNet]);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, both[SalesMetricAvailability.FigureVat]);
        Assert.Equal(SalesMetricAvailability.SourceItemUnmapped, both[SalesMetricAvailability.FigureWithTax]);
    }

    [Fact]
    public void With_tax_follows_stale_copy_and_no_successful_sync_precedence()
    {
        var stale = SalesMetricAvailability.Evaluate(Map("confirmed"), isProduction: true,
            hasSucceededSync: true, salesBasis: SalesDiscountBasis.LineAndDocument, copyCurrent: false);
        Assert.Equal(SalesMetricAvailability.ResyncRequired, stale[SalesMetricAvailability.FigureWithTax]);
        Assert.Equal(SalesMetricAvailability.ResyncRequired, stale[SalesMetricAvailability.FigureVat]);
        Assert.Equal(SalesMetricAvailability.ResyncRequired, stale[SalesMetricAvailability.FigureNet]);

        var noSync = SalesMetricAvailability.Evaluate(Map("confirmed"), isProduction: true,
            hasSucceededSync: false, salesBasis: SalesDiscountBasis.LineAndDocument, copyCurrent: false);
        Assert.Equal(SalesMetricAvailability.NoSuccessfulSync, noSync[SalesMetricAvailability.FigureWithTax]);
    }

    [Fact]
    public void A_stale_copy_keeps_map_reasons_first_and_marks_only_usable_item_figures_resync_required()
    {
        // Pharmacy name is unverified in production: top pharmacies keeps its map reason, while figures
        // whose own items are usable have never-read signatures -> resync-required.
        var map = Map("confirmed", root => Entity(root, "pharmacy")["name"]!["status"] = "candidate");

        var stale = SalesMetricAvailability.Evaluate(map, isProduction: true, hasSucceededSync: true,
            salesBasis: SalesDiscountBasis.LineAndDocument, copyCurrent: false);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, stale[SalesMetricAvailability.FigureTopPharmacies]);
        Assert.Equal(SalesMetricAvailability.ResyncRequired, stale[SalesMetricAvailability.FigureNet]);
        Assert.Equal(SalesMetricAvailability.ResyncRequired, stale[SalesMetricAvailability.FigureVat]);
        Assert.Equal(SalesMetricAvailability.ResyncRequired, stale[SalesMetricAvailability.FigureActivePharmacies]);

        // no-successful-sync still takes precedence over resync-required and map reasons.
        var noSync = SalesMetricAvailability.Evaluate(map, isProduction: true, hasSucceededSync: false,
            salesBasis: SalesDiscountBasis.LineAndDocument, copyCurrent: false);
        Assert.All(noSync, kv => Assert.Equal(SalesMetricAvailability.NoSuccessfulSync, kv.Value));

        // The current copy with no signature check keeps the map reason only.
        var current = SalesMetricAvailability.Evaluate(map, isProduction: true, hasSucceededSync: true,
            salesBasis: SalesDiscountBasis.LineAndDocument);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, current[SalesMetricAvailability.FigureTopPharmacies]);
        Assert.Null(current[SalesMetricAvailability.FigureNet]);
    }

    private static readonly string[] NetFamily =
    [
        SalesMetricAvailability.FigureNet, SalesMetricAvailability.FigureGross,
        SalesMetricAvailability.FigureReturns, SalesMetricAvailability.FigureDiscounts,
        SalesMetricAvailability.FigureWithTax, SalesMetricAvailability.FigureComparison,
        SalesMetricAvailability.FigureTrend, SalesMetricAvailability.FigureTopPharmacies,
        SalesMetricAvailability.FigureTopProducts,
    ];

    private static readonly string[] SalesEntityNames =
    [
        "pharmacy", "salesRepresentative", "salesInvoice", "salesReturn", "salesLine", "salesReturnLine",
        "receivableDocument", "receivableCheque",
    ];

    /// <summary>The figures that read an entity's table; every other figure must stay available.</summary>
    private static string[] DependentFigures(string entity) => entity switch
    {
        "salesInvoice" or "salesReturn" => SalesMetricAvailability.AllFigures,
        "salesLine" or "salesReturnLine" => [.. NetFamily, SalesMetricAvailability.FigureActivePharmacies,
            SalesMetricAvailability.FigureNonPharmacyNet],
        "pharmacy" => [SalesMetricAvailability.FigureActivePharmacies, SalesMetricAvailability.FigureTopPharmacies,
            SalesMetricAvailability.FigureNonPharmacyNet],
        _ => [],
    };

    private static object? Source(SalesMapping mapping, string entity) => entity switch
    {
        "pharmacy" => mapping.Pharmacy,
        "salesRepresentative" => mapping.SalesRepresentative,
        "salesInvoice" => mapping.SalesInvoice,
        "salesReturn" => mapping.SalesReturn,
        "salesLine" => mapping.SalesLine,
        "salesReturnLine" => mapping.SalesReturnLine,
        "receivableDocument" => mapping.ReceivableDocument,
        "receivableCheque" => mapping.ReceivableCheque,
        _ => throw new ArgumentOutOfRangeException(nameof(entity)),
    };

    private static JsonArray ConfirmedFilter() =>
        new(new JsonObject { ["column"] = "SimFilterCol", ["op"] = "Eq", ["value"] = 1, ["status"] = "confirmed" });

    /// <summary>Gives every sales entity a composite key, a confirmed page column and matching line links.</summary>
    private static void MakeKeysComposite(JsonObject root)
    {
        foreach (var name in SalesEntityNames)
        {
            Entity(root, name)["key"] = new JsonObject { ["columns"] = new JsonArray("SimKeyA", "SimKeyB"), ["status"] = "confirmed" };
            Entity(root, name)["pageColumn"] = new JsonObject { ["column"] = "SimPageCol", ["status"] = "confirmed" };
        }

        Entity(root, "salesLine")["documentKey"] =
            new JsonObject { ["columns"] = new JsonArray("SimKeyA", "SimKeyB"), ["status"] = "confirmed" };
        Entity(root, "salesReturnLine")["documentKey"] =
            new JsonObject { ["columns"] = new JsonArray("SimKeyA", "SimKeyB"), ["status"] = "confirmed" };
    }

    /// <summary>The map passes validation, so nothing but availability and the warning can catch the skip.</summary>
    private static void AssertValidatorAccepts(SourceMap map)
    {
        var policy = new MabnaObjectPolicy(
            ["dbo.SimVendor", "dbo.SimProduct", "dbo.SimInvDoc", "dbo.SimRetDoc", "dbo.SimInvDocItem", "dbo.SimPharmacy",
             "dbo.SimRepresentative", "dbo.SimSalesDoc", "dbo.SimSalesItem", "dbo.SimReceivableDoc", "dbo.SimReceivableCheque"]);
        Assert.Empty(SourceMapValidator.Validate(map, policy));
    }

    [Fact]
    public void A_confirmed_composite_key_map_is_available_with_every_source_and_no_warning()
    {
        var map = Map("confirmed", MakeKeysComposite);

        AssertValidatorAccepts(map);
        var mapping = new SalesMapping(map, isProduction: true);
        Assert.All(SalesEntityNames, name => Assert.NotNull(Source(mapping, name)));
        Assert.All(Evaluate(map, isProduction: true), kv => Assert.Null(kv.Value));
        Assert.Empty(SourceMapProductionGate.Warnings(map, isProduction: true));
    }

    [Fact]
    public void A_confirmed_single_key_map_has_no_warning()
    {
        Assert.Empty(SourceMapProductionGate.Warnings(Map("confirmed"), isProduction: true));
    }

    /// <summary>
    /// Every essential item of every sales entity: when its status is not usable the source is null (the
    /// table is never synced), the dependent figures are unavailable and one warning names the entity.
    /// </summary>
    [Theory]
    [InlineData("salesReturn", "pageColumn", "candidate")]
    [InlineData("salesReturn", "pageColumn", "unknown")]
    [InlineData("salesReturn", "key", "candidate")]
    [InlineData("salesReturn", "date", "candidate")]
    [InlineData("salesReturn", "filter", "candidate")]
    [InlineData("salesInvoice", "pageColumn", "candidate")]
    [InlineData("salesInvoice", "key", "candidate")]
    [InlineData("salesInvoice", "date", "candidate")]
    [InlineData("salesInvoice", "filter", "candidate")]
    [InlineData("salesLine", "pageColumn", "candidate")]
    [InlineData("salesLine", "key", "candidate")]
    [InlineData("salesLine", "documentKey", "candidate")]
    [InlineData("salesLine", "grossAmount", "candidate")]
    [InlineData("salesReturnLine", "pageColumn", "candidate")]
    [InlineData("salesReturnLine", "key", "candidate")]
    [InlineData("salesReturnLine", "documentKey", "candidate")]
    [InlineData("salesReturnLine", "grossAmount", "candidate")]
    [InlineData("pharmacy", "pageColumn", "candidate")]
    [InlineData("pharmacy", "key", "candidate")]
    [InlineData("pharmacy", "filter", "candidate")]
    [InlineData("salesRepresentative", "pageColumn", "candidate")]
    [InlineData("salesRepresentative", "key", "candidate")]
    [InlineData("salesRepresentative", "filter", "candidate")]
    [InlineData("receivableDocument", "pageColumn", "candidate")]
    [InlineData("receivableDocument", "key", "candidate")]
    [InlineData("receivableDocument", "date", "candidate")]
    [InlineData("receivableDocument", "filter", "candidate")]
    [InlineData("receivableCheque", "pageColumn", "candidate")]
    [InlineData("receivableCheque", "key", "candidate")]
    [InlineData("receivableCheque", "filter", "candidate")]
    public void An_unusable_essential_item_blanks_the_dependent_figures_and_warns(string entity, string item, string status)
    {
        var map = Map("confirmed", root =>
        {
            MakeKeysComposite(root);
            var node = Entity(root, entity);
            if (item == "filter")
            {
                node["filter"] ??= ConfirmedFilter();
                node["filter"]![0]!["status"] = status;
            }
            else
            {
                node[item]!["status"] = status;
            }
        });

        AssertValidatorAccepts(map);
        Assert.Null(Source(new SalesMapping(map, isProduction: true), entity));

        var reasons = Evaluate(map, isProduction: true);
        var dependent = DependentFigures(entity);
        Unavailable(reasons, SalesMetricAvailability.SourceItemUnverified, dependent);
        Available(reasons, SalesMetricAvailability.AllFigures.Except(dependent).ToArray());

        var warning = Assert.Single(SourceMapProductionGate.Warnings(map, isProduction: true));
        Assert.Contains($"{entity}.{item}", warning, StringComparison.Ordinal);
        Assert.Contains("داده در دسترس نیست", warning, StringComparison.Ordinal);
        Assert.Contains("data unavailable", warning, StringComparison.Ordinal);
        Assert.DoesNotContain("Sim", warning, StringComparison.Ordinal); // no object or column name
    }

    [Fact]
    public void A_missing_essential_item_reads_unmapped_and_warns()
    {
        var map = Map("confirmed", root => Entity(root, "salesLine").Remove("key"));

        Assert.Null(new SalesMapping(map, isProduction: true).SalesLine);
        var reasons = Evaluate(map, isProduction: true);
        Unavailable(reasons, SalesMetricAvailability.SourceItemUnmapped, DependentFigures("salesLine"));
        Assert.Contains("salesLine.key", Assert.Single(SourceMapProductionGate.Warnings(map, isProduction: true)));
    }

    [Fact]
    public void An_unusable_page_column_next_to_a_single_key_blocks_nothing()
    {
        // The single key column pages the read, so the entity is still synced.
        var map = Map("confirmed", root =>
        {
            foreach (var name in SalesEntityNames)
            {
                Entity(root, name)["pageColumn"] = new JsonObject { ["column"] = "SimPageCol", ["status"] = "candidate" };
            }
        });

        var mapping = new SalesMapping(map, isProduction: true);
        Assert.All(SalesEntityNames, name => Assert.NotNull(Source(mapping, name)));
        Assert.All(Evaluate(map, isProduction: true), kv => Assert.Null(kv.Value));
        Assert.Empty(SourceMapProductionGate.Warnings(map, isProduction: true));
    }

    [Fact]
    public void An_unverified_entity_gets_one_warning_and_demo_gets_none()
    {
        var map = Map("confirmed", root =>
        {
            MakeKeysComposite(root);
            Entity(root, "salesReturn")["status"] = "candidate";
            Entity(root, "salesReturn")["pageColumn"]!["status"] = "candidate";
        });

        Assert.Single(SourceMapProductionGate.Warnings(map, isProduction: true));
        Assert.Empty(SourceMapProductionGate.Warnings(map, isProduction: false));
        Assert.All(Evaluate(map, isProduction: false), kv => Assert.Null(kv.Value));
    }

    // ---- cancelled rule: only a rule the sync applies keeps the figures available ----

    [Theory]
    [InlineData("salesInvoice", "zeroHeader", true)]
    [InlineData("salesInvoice", "zeroHeader", false)]
    [InlineData("salesReturn", "zeroHeader", true)]
    [InlineData("salesReturn", "ZeroHeader", true)]
    [InlineData("salesInvoice", "flagInAnotherTable", true)]
    [InlineData("salesInvoice", "column", true)] // no column or value
    public void A_cancelled_rule_the_sync_cannot_apply_blanks_the_document_figures_and_warns(
        string entity, string rule, bool isProduction)
    {
        var map = Map("confirmed", root =>
            Entity(root, entity)["cancelled"] = new JsonObject { ["rule"] = rule, ["status"] = "confirmed" });

        AssertValidatorAccepts(map);
        Unavailable(Evaluate(map, isProduction), SalesMetricAvailability.SourceItemUnmapped, SalesMetricAvailability.AllFigures);

        var warnings = SourceMapProductionGate.Warnings(map, isProduction);
        if (isProduction)
        {
            var warning = Assert.Single(warnings);
            Assert.Contains($"{entity}.cancelled", warning);
            Assert.DoesNotContain("Sim", warning);
        }
        else
        {
            Assert.Empty(warnings);
        }
    }

    [Theory]
    [InlineData("column")]
    [InlineData("Column")]
    [InlineData(" column ")]
    public void A_column_cancelled_rule_is_read_by_the_sync_whenever_the_figures_are_available(string rule)
    {
        var map = Map("confirmed", root =>
            Entity(root, "salesInvoice")["cancelled"] = new JsonObject
            {
                ["rule"] = rule, ["column"] = "SimIsCancelled", ["value"] = 1, ["status"] = "confirmed",
            });

        Available(Evaluate(map, isProduction: true), SalesMetricAvailability.AllFigures);
        Assert.Empty(SourceMapProductionGate.Warnings(map, isProduction: true));
        Assert.Equal("SimIsCancelled", new SalesMapping(map, isProduction: true).SalesInvoice!.CancelledColumn);
    }

    [Fact]
    public void A_none_cancelled_rule_stays_available_without_a_warning()
    {
        var map = Map("confirmed", root =>
        {
            Entity(root, "salesInvoice")["cancelled"] = new JsonObject { ["rule"] = "none", ["status"] = "confirmed" };
            Entity(root, "salesReturn")["cancelled"] = new JsonObject { ["rule"] = "none", ["status"] = "confirmed" };
        });

        Available(Evaluate(map, isProduction: true), SalesMetricAvailability.AllFigures);
        Assert.Empty(SourceMapProductionGate.Warnings(map, isProduction: true));
    }

    // ---- spec 011 T048–T050: per-table fully-read signatures, per-figure resync, map reasons win ----

    private static readonly string[] AllSalesTables =
    [
        LogicalTables.Pharmacy, LogicalTables.SalesRepresentative,
        LogicalTables.SalesInvoice, LogicalTables.SalesReturn,
        LogicalTables.SalesLine, LogicalTables.SalesReturnLine,
    ];

    private static readonly string[] NetAndDependents =
    [
        SalesMetricAvailability.FigureNet, SalesMetricAvailability.FigureGross,
        SalesMetricAvailability.FigureReturns, SalesMetricAvailability.FigureDiscounts,
        SalesMetricAvailability.FigureWithTax, SalesMetricAvailability.FigureComparison,
        SalesMetricAvailability.FigureTrend, SalesMetricAvailability.FigureTopPharmacies,
        SalesMetricAvailability.FigureNonPharmacyNet, SalesMetricAvailability.FigureTopProducts,
    ];

    private static readonly string[] PharmacyKindFigures =
    [
        SalesMetricAvailability.FigureActivePharmacies,
        SalesMetricAvailability.FigureTopPharmacies,
        SalesMetricAvailability.FigureNonPharmacyNet,
    ];

    private static readonly string[] VatFigures =
    [
        SalesMetricAvailability.FigureVat,
        SalesMetricAvailability.FigureWithTax,
    ];

    private static IReadOnlyDictionary<string, string> SignatureSnapshot(SourceMap map, bool isProduction = true) =>
        SalesCopySignatures.Build(new SalesMapping(map, isProduction));

    private static IReadOnlyDictionary<string, string> CompleteAfterFullSync(
        SourceMap map, IReadOnlyDictionary<string, string>? saved = null, bool isProduction = true) =>
        SalesCopySignatures.UpdateAfterFullReads(saved, new SalesMapping(map, isProduction), AllSalesTables);

    private static SourceMap Release1OnlyMap() => Map("confirmed", root =>
    {
        var entities = root["entities"]!.AsObject();
        foreach (var name in new[]
                 {
                     "pharmacy", "salesRepresentative", "salesInvoice", "salesReturn", "salesLine", "salesReturnLine",
                 })
        {
            entities.Remove(name);
        }
    });

    [Fact]
    public void A_release1_only_map_keeps_its_map_reason_not_resync_required_even_with_missing_signatures()
    {
        var map = Release1OnlyMap();
        foreach (var copy in new[]
                 {
                     new SalesCopyState(CopyCurrent: false, SavedSignatures: new Dictionary<string, string>()),
                     new SalesCopyState(CopyCurrent: true, SavedSignatures: new Dictionary<string, string>()),
                 })
        {
            var reasons = SalesMetricAvailability.Evaluate(
                map, isProduction: true, hasSucceededSync: true,
                salesBasis: SalesDiscountBasis.LineAndDocument,
                copyCurrent: copy.CopyCurrent, copy: copy);

            Assert.All(reasons, pair => Assert.Equal(SalesMetricAvailability.SourceItemUnmapped, pair.Value));
            Assert.DoesNotContain(reasons, pair => pair.Value == SalesMetricAvailability.ResyncRequired);
        }

        Assert.False(SyncRunner.RequiresFullSalesRead(
            2, new SalesMapping(map, isProduction: true), new SalesCopyState(CopyCurrent: true, SavedSignatures: new Dictionary<string, string>())));
    }

    [Fact]
    public void A_missing_saved_signature_counts_as_never_read_for_dependent_figures_only()
    {
        var map = Map("confirmed");
        var reason = SalesMetricAvailability.ResyncRequired;

        // Sales return line never read: net family + active/non-pharmacy/top figures; VAT stays available.
        var missingReturnLine = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in SignatureSnapshot(map).Where(pair => pair.Key != LogicalTables.SalesReturnLine))
        {
            missingReturnLine[pair.Key] = pair.Value;
        }

        var afterReturnLine = SalesMetricAvailability.Evaluate(
            map, isProduction: true, hasSucceededSync: true,
            salesBasis: SalesDiscountBasis.LineAndDocument,
            copy: new SalesCopyState(CopyCurrent: true, SavedSignatures: missingReturnLine));
        Unavailable(afterReturnLine, reason,
            SalesMetricAvailability.FigureNet, SalesMetricAvailability.FigureGross,
            SalesMetricAvailability.FigureReturns, SalesMetricAvailability.FigureDiscounts,
            SalesMetricAvailability.FigureWithTax, SalesMetricAvailability.FigureComparison,
            SalesMetricAvailability.FigureTrend, SalesMetricAvailability.FigureTopPharmacies,
            SalesMetricAvailability.FigureNonPharmacyNet, SalesMetricAvailability.FigureTopProducts,
            SalesMetricAvailability.FigureActivePharmacies);
        Available(afterReturnLine, SalesMetricAvailability.FigureVat);

        // A missing salesInvoice table makes every figure resync (all depend on headers).
        var missingInvoice = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in SignatureSnapshot(map).Where(pair => pair.Key != LogicalTables.SalesInvoice))
        {
            missingInvoice[pair.Key] = pair.Value;
        }

        var afterInvoice = SalesMetricAvailability.Evaluate(
            map, isProduction: true, hasSucceededSync: true,
            salesBasis: SalesDiscountBasis.LineAndDocument,
            copy: new SalesCopyState(CopyCurrent: true, SavedSignatures: missingInvoice));
        Unavailable(afterInvoice, reason, SalesMetricAvailability.AllFigures);
    }

    private static void AssertConfirmedTransition(
        SourceMap before,
        SourceMap after,
        params string[] expectedResync)
    {
        var beforeMapping = new SalesMapping(before, isProduction: true);
        var afterMapping = new SalesMapping(after, isProduction: true);
        var saved = SignatureSnapshot(before);
        var copyBefore = new SalesCopyState(CopyCurrent: true, SavedSignatures: saved);

        Assert.True(SyncRunner.RequiresFullSalesRead(2, afterMapping, copyBefore));

        var reasons = SalesMetricAvailability.Evaluate(
            after, isProduction: true, hasSucceededSync: true,
            salesBasis: SalesDiscountBasis.LineAndDocument, copy: copyBefore);
        foreach (var figure in SalesMetricAvailability.AllFigures)
        {
            if (expectedResync.Contains(figure))
            {
                Assert.Equal(SalesMetricAvailability.ResyncRequired, reasons[figure]);
            }
            else
            {
                Assert.Null(reasons[figure]);
            }
        }

        // The forced full sync writes all fully-read table signatures; nothing is forced and every
        // figure is available afterwards.
        var copyAfter = new SalesCopyState(
            CopyCurrent: true,
            SavedSignatures: CompleteAfterFullSync(after, saved));
        Assert.False(SyncRunner.RequiresFullSalesRead(2, afterMapping, copyAfter));
        var afterReasons = SalesMetricAvailability.Evaluate(
            after, isProduction: true, hasSucceededSync: true,
            salesBasis: SalesDiscountBasis.LineAndDocument, copy: copyAfter);
        Assert.All(afterReasons, pair => Assert.Null(pair.Value));
    }

    [Fact]
    public void Candidate_sync_confirmed_transitions_force_full_and_resync_only_dependent_figures()
    {
        var cases = new (string Name, Action<JsonObject> Candidate, string[] Expected)[]
        {
            ("salesInvoice.docDiscount",
                root => Entity(root, "salesInvoice")["docDiscount"]!["status"] = "candidate", NetAndDependents),
            ("salesReturn.docDiscount",
                root => Entity(root, "salesReturn")["docDiscount"]!["status"] = "candidate", NetAndDependents),
            ("salesLine.lineDiscount",
                root => Entity(root, "salesLine")["lineDiscount"]!["status"] = "candidate", NetAndDependents),
            ("salesReturnLine.lineDiscount",
                root => Entity(root, "salesReturnLine")["lineDiscount"]!["status"] = "candidate", NetAndDependents),
            ("salesInvoice.pharmacyKey",
                root => Entity(root, "salesInvoice")["pharmacyKey"]!["status"] = "candidate", PharmacyKindFigures),
            ("salesReturn.pharmacyKey",
                root => Entity(root, "salesReturn")["pharmacyKey"]!["status"] = "candidate", PharmacyKindFigures),
            ("salesLine.productKey",
                root => Entity(root, "salesLine")["productKey"]!["status"] = "candidate", [SalesMetricAvailability.FigureTopProducts]),
            ("salesReturnLine.productKey",
                root => Entity(root, "salesReturnLine")["productKey"]!["status"] = "candidate", [SalesMetricAvailability.FigureTopProducts]),
            ("salesInvoice.tax",
                root => Entity(root, "salesInvoice")["tax"]!["status"] = "candidate", VatFigures),
            ("salesReturn.tax",
                root => Entity(root, "salesReturn")["tax"]!["status"] = "candidate", VatFigures),
            ("pharmacy.type",
                root => Entity(root, "pharmacy")["type"]!["status"] = "candidate", PharmacyKindFigures),
        };

        foreach (var (name, candidateEdit, expected) in cases)
        {
            var candidateMap = Map("confirmed", candidateEdit);
            var confirmedMap = Map("confirmed");
            Assert.False(name is null);
            AssertConfirmedTransition(candidateMap, confirmedMap, expected);
        }
    }

    [Fact]
    public void Confirming_a_representative_or_optional_unused_item_does_not_hide_net_or_vat()
    {
        // Invoice representativeKey and salesLine.quantity are stored/read but no figure depends on them.
        foreach (var candidateEdit in new Action<JsonObject>[]
                 {
                     root => Entity(root, "salesInvoice")["representativeKey"]!["status"] = "candidate",
                     root => Entity(root, "salesLine")["quantity"]!["status"] = "candidate",
                 })
        {
            var before = Map("confirmed", candidateEdit);
            var after = Map("confirmed");
            var saved = SignatureSnapshot(before);
            var afterMapping = new SalesMapping(after, isProduction: true);
            var copyBefore = new SalesCopyState(CopyCurrent: true, SavedSignatures: saved);
            Assert.True(SyncRunner.RequiresFullSalesRead(2, afterMapping, copyBefore));

            var reasons = SalesMetricAvailability.Evaluate(
                after, isProduction: true, hasSucceededSync: true,
                salesBasis: SalesDiscountBasis.LineAndDocument, copy: copyBefore);
            Available(reasons, SalesMetricAvailability.FigureNet, SalesMetricAvailability.FigureVat,
                SalesMetricAvailability.FigureWithTax, SalesMetricAvailability.FigureActivePharmacies);
        }

        // The representative entity itself: confirming it forces a full read but hides no figure.
        var repBefore = Map("confirmed", root => root["entities"]!["salesRepresentative"]!["status"] = "candidate");
        var repAfter = Map("confirmed");
        var repSaved = SignatureSnapshot(repBefore);
        var repMapping = new SalesMapping(repAfter, isProduction: true);
        var repCopy = new SalesCopyState(CopyCurrent: true, SavedSignatures: repSaved);
        Assert.True(SyncRunner.RequiresFullSalesRead(2, repMapping, repCopy));
        var repReasons = SalesMetricAvailability.Evaluate(
            repAfter, isProduction: true, hasSucceededSync: true,
            salesBasis: SalesDiscountBasis.LineAndDocument, copy: repCopy);
        Available(repReasons, SalesMetricAvailability.AllFigures);
    }

    [Fact]
    public void A_filter_or_column_change_resyncs_exactly_the_dependent_figures_and_forces_full()
    {
        // Filter value change on the return header: every figure depends on return headers.
        var beforeFilter = Map("confirmed");
        var afterFilter = Map("confirmed", root => Entity(root, "salesReturn")["filter"]![0]!["value"] = 24);
        AssertConfirmedTransition(beforeFilter, afterFilter, SalesMetricAvailability.AllFigures);

        // Filter added to pharmacy: only customer-type figures depend on it.
        var beforePharmacyFilter = Map("confirmed");
        var afterPharmacyFilter = Map("confirmed", root => Entity(root, "pharmacy")["filter"] =
            new JsonArray(new JsonObject
            {
                ["column"] = "SimFilterCol", ["op"] = "Eq", ["value"] = 1, ["status"] = "confirmed",
            }));
        AssertConfirmedTransition(beforePharmacyFilter, afterPharmacyFilter, PharmacyKindFigures);

        // Replaced column on header tax: only VAT and withTax depend on it.
        var beforeTaxColumn = Map("confirmed");
        var afterTaxColumn = Map("confirmed", root => Entity(root, "salesInvoice")["tax"]!["column"] = "SimTaxReplacement");
        AssertConfirmedTransition(beforeTaxColumn, afterTaxColumn, VatFigures);

        // Replaced column on document discount: only the net-sales family and its dependents.
        var beforeDiscountColumn = Map("confirmed");
        var afterDiscountColumn = Map("confirmed", root =>
            Entity(root, "salesReturn")["docDiscount"]!["column"] = "SimDocDiscReplacement");
        AssertConfirmedTransition(beforeDiscountColumn, afterDiscountColumn, NetAndDependents);
    }

    [Fact]
    public void No_forced_read_for_no_returns_empty_table_no_pharmacy_blank_types_candidate_or_values_only()
    {
        var map = Map("confirmed");
        var mapping = new SalesMapping(map, isProduction: true);
        var saved = SignatureSnapshot(map);
        var matchingCopy = new SalesCopyState(CopyCurrent: true, SavedSignatures: saved);
        Assert.False(SyncRunner.RequiresFullSalesRead(2, mapping, matchingCopy));

        // No returns at all / empty table: signatures are map-based, so an unchanged map records no
        // difference regardless of row counts.
        Assert.All(SalesMetricAvailability.Evaluate(
            map, true, true, SalesDiscountBasis.LineAndDocument, true, matchingCopy),
            pair => Assert.Null(pair.Value));

        // No pharmacy entity: it is not mapped, so it is never compared and cannot force a read.
        var noPharmacy = Map("confirmed", root => root["entities"]!.AsObject().Remove("pharmacy"));
        var noPharmacyMapping = new SalesMapping(noPharmacy, isProduction: true);
        Assert.False(SyncRunner.RequiresFullSalesRead(2, noPharmacyMapping, matchingCopy));
        var noPharmacyReasons = SalesMetricAvailability.Evaluate(
            noPharmacy, true, true, SalesDiscountBasis.LineAndDocument, true, matchingCopy);
        Unavailable(noPharmacyReasons, SalesMetricAvailability.SourceItemUnmapped, PharmacyKindFigures);
        Available(noPharmacyReasons, SalesMetricAvailability.FigureNet, SalesMetricAvailability.FigureVat);

        // Blank customer types everywhere are data, not a signature change: no resync and every figure
        // stays available (the SQL returns 0 / empty list / 0 for blank types).
        Assert.All(SalesMetricAvailability.Evaluate(
            map, true, true, SalesDiscountBasis.LineAndDocument, true, matchingCopy),
            pair => Assert.Null(pair.Value));
        Assert.DoesNotContain("PharmacyTypeStored", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "SyncRunner.cs")));

        // An entity set back to candidate is not read: it keeps its map reason, never resync-required.
        var candidateReturnLine = Map("confirmed", root => root["entities"]!["salesReturnLine"]!["status"] = "candidate");
        var candidateMapping = new SalesMapping(candidateReturnLine, isProduction: true);
        Assert.False(SyncRunner.RequiresFullSalesRead(2, candidateMapping, matchingCopy));
        var candidateReasons = SalesMetricAvailability.Evaluate(
            candidateReturnLine, true, true, SalesDiscountBasis.LineAndDocument, true, matchingCopy);
        Assert.DoesNotContain(candidateReasons, pair => pair.Value == SalesMetricAvailability.ResyncRequired);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, candidateReasons[SalesMetricAvailability.FigureNet]);
        Assert.Null(candidateReasons[SalesMetricAvailability.FigureVat]);

        // Changing only customerTypes.pharmacyValues is applied at query time: signature unchanged,
        // no resync, all figures available.
        var valuesOnly = Map("confirmed", root =>
            root["customerTypes"]!["pharmacyValues"] = new JsonArray("SimKindPharmacy", "SimKindOther"));
        var valuesMapping = new SalesMapping(valuesOnly, isProduction: true);
        Assert.True(SalesCopySignatures.Equal(
            saved[LogicalTables.SalesInvoice],
            SignatureSnapshot(valuesOnly)[LogicalTables.SalesInvoice]));
        Assert.False(SyncRunner.RequiresFullSalesRead(2, valuesMapping, matchingCopy));
        Assert.All(SalesMetricAvailability.Evaluate(
            valuesOnly, true, true, SalesDiscountBasis.LineAndDocument, true, matchingCopy),
            pair => Assert.Null(pair.Value));
    }

    [Fact]
    public void Saved_signatures_never_leak_in_state_text_or_availability_output()
    {
        var map = Map("confirmed");
        var copy = new SalesCopyState(CopyCurrent: true, SavedSignatures: SignatureSnapshot(map));
        var text = copy.ToString();
        Assert.DoesNotContain("Sim", text, StringComparison.Ordinal);
        Assert.DoesNotContain("items", text, StringComparison.Ordinal);
        Assert.DoesNotContain("column", text, StringComparison.OrdinalIgnoreCase);

        var reasons = SalesMetricAvailability.Evaluate(
            map, true, true, SalesDiscountBasis.LineAndDocument, true, copy);
        Assert.All(reasons.Values, reason => Assert.True(reason is null));
    }
}
