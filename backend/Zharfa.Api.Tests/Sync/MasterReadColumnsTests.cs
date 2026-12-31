namespace Zharfa.Api.Tests.Sync;

using System.Text.Json.Nodes;
using Zharfa.Api.Mabna.Sync;

/// <summary>
/// Phase 2 optional master columns (vendor code, product drug group key): the master read asks for
/// them when the source map has them usable, and a missing optional column never breaks the read.
/// </summary>
public class MasterReadColumnsTests
{
    private static readonly string ExampleMapPath =
        Path.Combine(AppContext.BaseDirectory, "example", "purchase-source-map.example.json");

    private static SourceMap ExampleMap()
    {
        var result = SourceMap.LoadFromFile(ExampleMapPath);
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        return result.Map!;
    }

    private static SourceRow Row(params (string Column, object? Value)[] values) =>
        SourceRow.Create(values.Select(v => v.Column).ToList(), values.Select(v => v.Value).ToList());

    [Fact]
    public void Master_read_asks_for_vendor_code_and_product_category_key_when_usable()
    {
        // Demo mode: the example map's candidate vendor.code and product.categoryKey are usable.
        var mapping = new PurchaseMapping(ExampleMap(), isProduction: false);

        Assert.Equal("SimVendorCode", mapping.VendorCode);
        Assert.Equal("SimDrugGroupID", mapping.ProductCategoryKey);
        Assert.Contains("SimVendorCode", mapping.Vendor.Columns, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("SimDrugGroupID", mapping.Product.Columns, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void Master_read_does_not_ask_for_candidate_optional_columns_in_production()
    {
        // Production: the required master entities are verified (confirmed), but the optional
        // columns (vendor code, product drug group key) are still candidate, so they are left out
        // of the master read. The constructor must not throw: only a required entity can refuse it.
        var mapping = new PurchaseMapping(ProductionExampleMap(), isProduction: true);

        Assert.Null(mapping.VendorCode);
        Assert.Null(mapping.ProductCategoryKey);
        Assert.DoesNotContain("SimVendorCode", mapping.Vendor.Columns, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("SimDrugGroupID", mapping.Product.Columns, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("VendorID", mapping.Vendor.Columns, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("ProductID", mapping.Product.Columns, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The example map with every candidate status confirmed (a production-verified map), except the
    /// optional vendor.code and product.categoryKey columns, which stay candidate, and the optional
    /// productCategory entity, which is left as is. Edits the in-memory JSON only; the example file is untouched.
    /// </summary>
    private static SourceMap ProductionExampleMap()
    {
        var root = JsonNode.Parse(File.ReadAllText(ExampleMapPath))!.AsObject();
        var entities = root["entities"]!.AsObject();
        foreach (var name in entities.Select(p => p.Key).ToList())
        {
            if (name != "productCategory")
            {
                ConfirmCandidates(entities[name]);
            }
        }

        entities["vendor"]!["code"]!["status"] = "candidate";
        entities["product"]!["categoryKey"]!["status"] = "candidate";

        var result = SourceMap.Parse(root.ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        return result.Map!;
    }

    private static void ConfirmCandidates(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(p => p.Key).ToList())
                {
                    if (key == "status" && obj[key] is JsonValue value &&
                        value.TryGetValue<string>(out var status) && status == "candidate")
                    {
                        obj[key] = "confirmed";
                    }
                    else
                    {
                        ConfirmCandidates(obj[key]);
                    }
                }

                break;
            case JsonArray array:
                foreach (var item in array)
                {
                    ConfirmCandidates(item);
                }

                break;
        }
    }

    [Fact]
    public void Missing_optional_vendor_code_does_not_break_the_master_read()
    {
        var map = ExampleMap();
        map.Vendor!.Code = null;

        var mapping = new PurchaseMapping(map, isProduction: false);
        var mapper = new PurchaseRowMapper(mapping);

        Assert.Null(mapping.VendorCode);
        Assert.DoesNotContain("SimVendorCode", mapping.Vendor.Columns, StringComparer.OrdinalIgnoreCase);

        var mapped = mapper.MapVendor(Row(("VendorID", "V-1"), ("VendorName", "شرکت علی")));
        Assert.Null(mapped.RejectReason);
        Assert.Equal("V-1", mapped.Record!.SourceKey);
        Assert.Null(mapped.Record.Code);
    }

    [Fact]
    public void Missing_optional_product_category_key_does_not_break_the_master_read()
    {
        var map = ExampleMap();
        map.Product!.CategoryKey = null;

        var mapping = new PurchaseMapping(map, isProduction: false);
        var mapper = new PurchaseRowMapper(mapping);

        Assert.Null(mapping.ProductCategoryKey);
        Assert.DoesNotContain("SimDrugGroupID", mapping.Product.Columns, StringComparer.OrdinalIgnoreCase);

        var mapped = mapper.MapProduct(Row(("ProductID", "P-1"), ("ProductName", "قرص")));
        Assert.Null(mapped.RejectReason);
        Assert.Equal("P-1", mapped.Record!.SourceKey);
        Assert.Null(mapped.Record.CategoryKey);
    }

    [Fact]
    public void Vendor_code_and_product_category_key_are_mapped_from_the_read_row()
    {
        var mapper = new PurchaseRowMapper(new PurchaseMapping(ExampleMap(), isProduction: false));

        var vendor = mapper.MapVendor(Row(("VendorID", "V-1"), ("VendorName", "شرکت"), ("SimVendorCode", " 0042 ")));
        Assert.Equal("0042", vendor.Record!.Code);

        var product = mapper.MapProduct(Row(("ProductID", "P-1"), ("ProductName", "قرص"), ("SimDrugGroupID", 7L)));
        Assert.Equal("7", product.Record!.CategoryKey);
    }

    // ---- spec 011: new sales master/header/line fields, page-column fallback, old maps ----

    private static JsonObject NewSalesMap(string status = "candidate")
    {
        var entities = new JsonObject
        {
            ["purchaseInvoice"] = new JsonObject
            {
                ["object"] = "dbo.SimInvDoc", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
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
                ["pageColumn"] = new JsonObject { ["column"] = "SimPharmacyPage", ["status"] = "unknown" },
                ["name"] = new JsonObject { ["column"] = "SimPharmacyName", ["status"] = status },
                ["type"] = new JsonObject { ["column"] = "SimPharmacyType", ["status"] = status },
                ["change"] = new JsonObject { ["strategy"] = "full" },
            },
            ["salesInvoice"] = new JsonObject
            {
                ["object"] = "dbo.SimSalesDoc", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
                ["key"] = new JsonObject { ["column"] = "SimDocId", ["status"] = status },
                ["date"] = new JsonObject { ["column"] = "SimDocDate", ["format"] = "jalaliInt", ["status"] = status },
                ["tax"] = new JsonObject { ["column"] = "SimTax", ["status"] = status },
                ["cancelled"] = new JsonObject { ["rule"] = "none", ["status"] = status },
                ["change"] = new JsonObject { ["strategy"] = "full" },
            },
            ["salesReturn"] = new JsonObject
            {
                ["object"] = "dbo.SimInvDoc", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
                ["filter"] = new JsonArray(new JsonObject { ["column"] = "SimOpCode", ["op"] = "Eq", ["value"] = 23, ["status"] = status }),
                ["key"] = new JsonObject { ["column"] = "DocID", ["status"] = status },
                ["date"] = new JsonObject { ["column"] = "SimDocDate", ["format"] = "jalaliText", ["status"] = status },
                ["tax"] = new JsonObject { ["column"] = "SimTax", ["status"] = status },
                ["cancelled"] = new JsonObject { ["rule"] = "none", ["status"] = status },
                ["change"] = new JsonObject { ["strategy"] = "full" },
            },
            ["salesLine"] = new JsonObject
            {
                ["object"] = "dbo.SimSalesItem", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
                ["key"] = new JsonObject { ["column"] = "SimItemId", ["status"] = status },
                ["documentKey"] = new JsonObject { ["column"] = "SimDocId", ["status"] = status },
                ["grossAmount"] = new JsonObject { ["column"] = "SimLineAmount", ["amountSign"] = "abs", ["status"] = status },
                ["change"] = new JsonObject { ["strategy"] = "full" },
            },
            ["salesReturnLine"] = new JsonObject
            {
                ["object"] = "dbo.SimInvDocItem", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
                ["key"] = new JsonObject { ["column"] = "SimLineId", ["status"] = status },
                ["documentKey"] = new JsonObject { ["column"] = "DocID", ["status"] = status },
                ["productKey"] = new JsonObject { ["column"] = "SimProductId", ["status"] = status },
                ["quantity"] = new JsonObject { ["column"] = "SimQuantity", ["status"] = status },
                ["grossAmount"] = new JsonObject { ["multiply"] = new JsonArray("SimQuantity", "SimPrice"), ["amountSign"] = "abs", ["status"] = status },
                ["lineDiscount"] = new JsonObject { ["column"] = "SimLineDiscount", ["status"] = status },
                ["change"] = new JsonObject { ["strategy"] = "full" },
            },
        };
        return new JsonObject
        {
            ["version"] = 1,
            ["customerTypes"] = new JsonObject
            {
                ["pharmacyValues"] = new JsonArray("SimKindPharmacy"),
                ["status"] = status,
            },
            ["salesDiscountBasis"] = new JsonObject { ["value"] = "lineAndDocument", ["status"] = status },
            ["productMaster"] = new JsonObject { ["shared"] = true, ["status"] = status },
            ["entities"] = entities,
        };
    }

    [Fact]
    public void Master_and_line_reads_ask_for_type_tax_and_return_line_columns_when_usable()
    {
        var map = SourceMap.Parse(NewSalesMap("candidate").ToJsonString()).Map!;
        var mapping = new SalesMapping(map, isProduction: false);

        Assert.Contains("SimPharmacyType", mapping.Pharmacy!.Columns, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("SimPharmacyType", mapping.Pharmacy.Type);
        Assert.Contains("SimTax", mapping.SalesInvoice!.Columns, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("SimTax", mapping.SalesInvoice.Tax);
        Assert.Equal("SimTax", mapping.SalesReturn!.Tax);
        Assert.NotNull(mapping.SalesReturnLine);
        foreach (var column in new[] { "SimLineId", "DocID", "SimProductId", "SimQuantity", "SimPrice", "SimLineDiscount" })
        {
            Assert.Contains(column, mapping.SalesReturnLine!.Columns, StringComparer.OrdinalIgnoreCase);
        }
        Assert.DoesNotContain("SimPlaceholderPrice", mapping.SalesReturnLine!.Columns, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(["SimQuantity", "SimPrice"], mapping.SalesReturnLine.Gross);
        // Single-column key with an unusable pageColumn still pages by the key itself (no skip).
        Assert.Equal("SimPharmacyId", mapping.Pharmacy.Key);
    }

    [Fact]
    public void Candidate_new_fields_are_omitted_from_a_production_read()
    {
        var map = SourceMap.Parse(NewSalesMap("candidate").ToJsonString()).Map!;
        var production = new SalesMapping(map, isProduction: true);
        Assert.Null(production.Pharmacy);
        Assert.Null(production.SalesInvoice);
        Assert.Null(production.SalesReturnLine);
        Assert.False(production.IsCustomerTypesUsable);
    }

    [Fact]
    public void Old_010_style_maps_load_without_the_new_fields()
    {
        var result = SourceMap.Parse(File.ReadAllText(ExampleMapPath));
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        var mapping = new SalesMapping(result.Map!, isProduction: false);
        Assert.Null(mapping.SalesReturnLine);
        Assert.Null(mapping.CustomerTypesStatus);
        Assert.False(mapping.IsCustomerTypesUsable);
        Assert.Null(mapping.SalesInvoice);
    }


    // ---- spec 011 US4 (T022): single-column pageColumn optional/fallback and composite skip ----

    private static JsonObject WithRepresentative(JsonObject root)
    {
        root["entities"]!.AsObject()["salesRepresentative"] = new JsonObject
        {
            ["object"] = "dbo.SimRepresentative", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = "confirmed",
            ["key"] = new JsonObject { ["column"] = "SimRepId", ["status"] = "confirmed" },
            ["pageColumn"] = new JsonObject { ["column"] = "SimRepPage", ["status"] = "confirmed" },
            ["name"] = new JsonObject { ["column"] = "SimRepName", ["status"] = "confirmed" },
            ["change"] = new JsonObject { ["strategy"] = "full" },
        };
        return root;
    }

    [Fact]
    public void Single_column_masters_page_by_a_usable_page_column_and_fall_back_to_the_key_otherwise()
    {
        var root = WithRepresentative(NewSalesMap("confirmed"));
        root["entities"]!["pharmacy"]!["pageColumn"]!["status"] = "candidate";

        // Demo: the candidate pageColumn is usable and pages the pharmacy master.
        var demo = new SalesMapping(SourceMap.Parse(root.ToJsonString()).Map!, isProduction: false);
        Assert.Equal("SimPharmacyPage", demo.Pharmacy!.Key);
        Assert.Equal(["SimPharmacyId"], demo.Pharmacy.KeyColumns);
        Assert.Equal("SimRepPage", demo.SalesRepresentative!.Key);
        Assert.Equal(["SimRepId"], demo.SalesRepresentative.KeyColumns);

        // Production: the candidate pageColumn is unusable, but the single key pages by itself (no skip).
        var production = new SalesMapping(SourceMap.Parse(root.ToJsonString()).Map!, isProduction: true);
        Assert.NotNull(production.Pharmacy);
        Assert.Equal("SimPharmacyId", production.Pharmacy!.Key);
        Assert.Empty(SourceMapProductionGate.Warnings(SourceMap.Parse(root.ToJsonString()).Map!, isProduction: true));

        // No pageColumn mapped at all: still pages by the single key, no skip and no warning.
        root["entities"]!["pharmacy"]!["pageColumn"] = new JsonObject { ["column"] = null, ["status"] = "unknown" };
        var noPage = SourceMap.Parse(root.ToJsonString()).Map!;
        var fallback = new SalesMapping(noPage, isProduction: true);
        Assert.Equal("SimPharmacyId", fallback.Pharmacy!.Key);
        Assert.Empty(SourceMapProductionGate.Warnings(noPage, isProduction: true));
        Assert.DoesNotContain("SimPharmacyPage", fallback.Pharmacy.Columns, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_composite_master_key_without_a_usable_page_column_is_skipped_with_a_logical_warning()
    {
        var root = NewSalesMap("confirmed");
        var pharmacy = root["entities"]!["pharmacy"]!.AsObject();
        pharmacy["key"] = new JsonObject
        {
            ["columns"] = new JsonArray("SimCntr", "SimPharmacyId"),
            ["status"] = "confirmed",
        };
        pharmacy["pageColumn"] = new JsonObject { ["column"] = "SimPharmacyPage", ["status"] = "candidate" };

        var map = SourceMap.Parse(root.ToJsonString()).Map!;
        var production = new SalesMapping(map, isProduction: true);
        Assert.Null(production.Pharmacy);

        var warning = Assert.Single(SourceMapProductionGate.Warnings(map, isProduction: true));
        Assert.Contains("pharmacy.pageColumn", warning, StringComparison.Ordinal);
        Assert.Contains("داده در دسترس نیست", warning, StringComparison.Ordinal);
        Assert.DoesNotContain("Sim", warning, StringComparison.Ordinal);

        // Demo can use the candidate pageColumn, so the composite master is readable there.
        var demo = new SalesMapping(map, isProduction: false);
        Assert.NotNull(demo.Pharmacy);
        Assert.Equal("SimPharmacyPage", demo.Pharmacy!.Key);
        Assert.Equal(["SimCntr", "SimPharmacyId"], demo.Pharmacy.KeyColumns);
    }

}
