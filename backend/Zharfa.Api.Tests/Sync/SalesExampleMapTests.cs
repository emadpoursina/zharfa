namespace Zharfa.Api.Tests.Sync;

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Zharfa.Api.Mabna;
using Zharfa.Api.Mabna.Sync;
using Zharfa.Api.Purchasing;

/// <summary>
/// The committed sales example (US1 AC3, SC-008): deploy/mabna-sim/example/sales-source-map.example.json
/// and sales-allowlist.example.txt carry made-up Sim* names only, every item is candidate/unknown
/// (unusable in production), and the committed logical record lists the same statuses. Nothing real
/// may appear in any of them.
/// </summary>
public class SalesExampleMapTests
{
    private static readonly string SalesExampleMapPath =
        Path.Combine(AppContext.BaseDirectory, "example", "sales-source-map.example.json");

    private static readonly string SalesExampleAllowlistPath =
        Path.Combine(AppContext.BaseDirectory, "example", "sales-allowlist.example.txt");

    private static readonly string SourceVerificationPath =
        Path.Combine(AppContext.BaseDirectory, "example", "sales-source-verification.md");

    private static readonly string[] SalesEntities =
        ["pharmacy", "salesRepresentative", "salesInvoice", "salesReturn", "salesLine", "salesReturnLine", "receivableDocument", "receivableCheque"];

    private static JsonObject SalesJson() => JsonNode.Parse(File.ReadAllText(SalesExampleMapPath))!.AsObject();

    private static IEnumerable<(string Name, JsonNode Node)> FieldItems(JsonObject entity)
    {
        foreach (var (name, node) in entity)
        {
            if (node is JsonObject field && name is not ("object" or "kind" or "hostFiltered" or "status" or "change" or "filter" or "cancelled"))
            {
                yield return (name, field);
            }
        }
    }

    [Fact]
    public void The_example_map_is_version_1_and_carries_all_eight_entities()
    {
        var root = SalesJson();

        Assert.Equal(1, (int)root["version"]!);
        foreach (var name in SalesEntities)
        {
            Assert.True(root["entities"]!.AsObject().ContainsKey(name), $"entity {name} is missing");
        }
        Assert.Equal(8, root["entities"]!.AsObject().Count);
    }

    [Fact]
    public void Every_object_name_is_a_made_up_Sim_name_on_the_example_allowlist()
    {
        var allowlist = File.ReadAllLines(SalesExampleAllowlistPath)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var objects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, entity) in SalesJson()["entities"]!.AsObject())
        {
            var obj = (string)entity!["object"]!;
            Assert.StartsWith("dbo.Sim", obj, StringComparison.Ordinal);
            Assert.True(allowlist.Contains(obj), $"object {obj} is not on the example allowlist");
            objects.Add(obj);
        }

        // Every allowlisted object is Sim* and every one of them is used by the map.
        foreach (var entry in allowlist)
        {
            Assert.StartsWith("dbo.Sim", entry, StringComparison.Ordinal);
            Assert.True(objects.Contains(entry), $"allowlist entry {entry} is not used by the map");
        }
    }

    [Fact]
    public void Every_mapped_column_name_is_a_made_up_Sim_name()
    {
        // The shared inventory header/line objects carry the unchanged Release 1 example columns
        // (e.g. DocID for keyset paging); every sales-side identifier is made-up Sim*.
        var sharedPurchaseColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "DocID", "ItemID", "VendorID", "PrdID", "Disc", "Vat", "IsCanceled",
        };
        foreach (var (entityName, entity) in SalesJson()["entities"]!.AsObject())
        {
            var sharedObject = entityName is "salesReturn" or "salesReturnLine";
            foreach (var (_, field) in FieldItems(entity!.AsObject()))
            {
                var obj = field.AsObject();
                if (obj["column"] is JsonValue column && column.TryGetValue<string>(out var columnName) && columnName is not null)
                {
                    if (!sharedObject || !sharedPurchaseColumns.Contains(columnName))
                    {
                        Assert.StartsWith("Sim", columnName, StringComparison.Ordinal);
                    }
                }

                if (obj["columns"] is JsonArray columns)
                {
                    foreach (var listed in columns)
                    {
                        Assert.StartsWith("Sim", (string)listed!, StringComparison.Ordinal);
                    }
                }

                if (obj["multiply"] is JsonArray multiply)
                {
                    foreach (var factor in multiply)
                    {
                        Assert.StartsWith("Sim", (string)factor!, StringComparison.Ordinal);
                    }
                }

                if (obj["format"] is JsonValue format && format.TryGetValue<string>(out var formatName) && formatName is not null)
                {
                    Assert.Contains(formatName, new[] { "jalaliText", "jalaliInt", "gregorian" });
                }

                if (obj["amountSign"] is JsonValue sign && sign.TryGetValue<string>(out var signName) && signName is not null)
                {
                    Assert.Contains(signName, new[] { "asIs", "negate", "abs" });
                }
            }

            // No filter or cancelled column may name a real object either.
            foreach (var filter in entity!["filter"]?.AsArray() ?? new JsonArray())
            {
                Assert.StartsWith("Sim", (string)filter!["column"]!, StringComparison.Ordinal);
            }

            if (entity["cancelled"] is JsonObject cancelled && cancelled["column"] is JsonValue c)
            {
                Assert.StartsWith("Sim", (string)c!, StringComparison.Ordinal);
            }
        }

        var customerTypes = SalesJson()["customerTypes"]!.AsObject();
        foreach (var value in customerTypes["pharmacyValues"]!.AsArray())
        {
            Assert.StartsWith("Sim", (string)value!, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Every_item_status_is_candidate_or_unknown()
    {
        var root = SalesJson();

        foreach (var item in new[] { root["salesDiscountBasis"]!.AsObject(), root["productMaster"]!.AsObject(), root["customerTypes"]!.AsObject() })
        {
            Assert.Contains(item["status"]!.ToString(), new[] { "candidate", "unknown" });
        }

        foreach (var (_, entity) in root["entities"]!.AsObject())
        {
            Assert.Contains(entity!["status"]!.ToString(), new[] { "candidate", "unknown" });

            foreach (var (_, field) in FieldItems(entity.AsObject()))
            {
                var status = field.AsObject()["status"]?.ToString();
                if (status is not null)
                {
                    Assert.Contains(status, new[] { "candidate", "unknown" });
                }
            }

            foreach (var filter in entity["filter"]?.AsArray() ?? new JsonArray())
            {
                Assert.Contains(filter!["status"]!.ToString(), new[] { "candidate", "unknown" });
            }

            if (entity["cancelled"] is JsonObject cancelled && cancelled["status"] is { })
            {
                Assert.Contains(cancelled["status"]!.ToString(), new[] { "candidate", "unknown" });
            }
        }
    }

    [Fact]
    public void The_sales_example_entities_load_into_the_map_model()
    {
        // The sales example is a fragment: merged with the purchase example it loads and validates
        // (a map without purchaseInvoice/purchaseLine is not loadable on its own).
        var purchasePath = Path.Combine(AppContext.BaseDirectory, "example", "purchase-source-map.example.json");
        var purchase = JsonNode.Parse(File.ReadAllText(purchasePath))!.AsObject();
        var sales = SalesJson();
        var entities = purchase["entities"]!.AsObject();
        foreach (var (name, entity) in sales["entities"]!.AsObject())
        {
            entities[name] = entity!.DeepClone();
        }

        purchase["salesDiscountBasis"] = sales["salesDiscountBasis"]!.DeepClone();
        purchase["productMaster"] = sales["productMaster"]!.DeepClone();
        purchase["customerTypes"] = sales["customerTypes"]!.DeepClone();

        var result = SourceMap.Parse(purchase.ToJsonString());

        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        Assert.Equal("lineAndDocument", result.Map!.SalesDiscountBasis!.Value);
        Assert.Equal("candidate", result.Map.SalesDiscountBasis.Status);
        Assert.True(result.Map.ProductMaster!.Shared);
        Assert.NotNull(result.Map.Pharmacy);
        Assert.NotNull(result.Map.SalesInvoice);
        Assert.NotNull(result.Map.SalesReturn);
        Assert.NotNull(result.Map.SalesLine);
        Assert.NotNull(result.Map.SalesReturnLine);
        Assert.NotNull(result.Map.ReceivableDocument);
        Assert.NotNull(result.Map.ReceivableCheque);
        Assert.Equal(result.Map.PurchaseLine!.Object, result.Map.SalesReturnLine!.Object, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(["SimKindPharmacy"], result.Map.CustomerTypes!.PharmacyValues);
    }

    [Fact]
    public void The_one_to_two_rial_match_is_the_manual_source_verification_not_a_zharfa_comparison()
    {
        // T063: the 1-2 Rial match describes the manual source verification of 2026-12-28/30, not a
        // comparison of Zharfa's own figures with Mabna's report, which remains pending the owner step.
        var text = Regex.Replace(File.ReadAllText(SourceVerificationPath), @"\s+", " ");

        Assert.Contains(
            "The manual source verification of 2026-12-28/30 found that the source-side sales total with tax matches Mabna's own sales report total within 1–2 Rial rounding",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "that is a manual source-to-report check, not a comparison of Zharfa's own figures with Mabna's report",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "A real-month comparison of Zharfa's own sales figures against Mabna's report is still pending the owner/on-site step",
            text,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Mabna's own sales report total includes tax and matches within 1–2 Rial rounding",
            text,
            StringComparison.Ordinal);
        Assert.DoesNotContain("Zharfa's own sales figure matches", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Zharfa's own figures match Mabna", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_status_cell_of_the_logical_items_table_is_confirmed_corrected_or_unknown()
    {
        // Parse ONLY the Status column of the logical-items table in the committed record; the
        // prose legend and notes mention candidate on purpose (the live map keeps candidate until
        // owner approval), so grepping the whole file would be wrong. The updated record from the
        // 2026-12-28/30 verification marks every sales item confirmed/corrected/unknown (T029).
        var lines = File.ReadAllLines(SourceVerificationPath);
        var inTable = false;
        var statuses = new List<string>();
        foreach (var line in lines)
        {
            if (line.StartsWith("| # | Logical item |"))
            {
                inTable = true;
                continue;
            }

            if (!inTable || !line.StartsWith("|"))
            {
                if (inTable && statuses.Count > 0 && !line.StartsWith("|"))
                {
                    break; // the table ended
                }

                continue;
            }

            if (line.StartsWith("|---"))
            {
                continue;
            }

            var cells = line.Split('|');
            if (cells.Length < 4)
            {
                continue;
            }

            statuses.Add(cells[3].Trim());
        }

        Assert.True(statuses.Count >= 60, $"expected the full logical-items table, found {statuses.Count} rows");
        foreach (var status in statuses)
        {
            Assert.Contains(status, new[] { "confirmed", "corrected", "unknown" });
        }
    }

    [Fact]
    public void In_demo_mode_the_example_map_leaves_every_line_amount_figure_available()
    {
        // T071 regression (FR-019, US4/US5 AC1, SC-003, SC-004, data-model §4): the committed example
        // map declares the candidate lineAndDocument basis and maps docDiscount on both headers, so
        // in demo mode every line-amount figure (and the lists/trend/comparison built on net) must be
        // available — the simulator reconcile and quickstart Flows 6/8 depend on it. The merged map is
        // exactly what the simulator runs; nothing here builds a fragment by hand.
        var purchasePath = Path.Combine(AppContext.BaseDirectory, "example", "purchase-source-map.example.json");
        var purchase = JsonNode.Parse(File.ReadAllText(purchasePath))!.AsObject();
        var sales = SalesJson();
        var entities = purchase["entities"]!.AsObject();
        foreach (var (name, entity) in sales["entities"]!.AsObject())
        {
            entities[name] = entity!.DeepClone();
        }

        purchase["salesDiscountBasis"] = sales["salesDiscountBasis"]!.DeepClone();
        purchase["productMaster"] = sales["productMaster"]!.DeepClone();
        purchase["customerTypes"] = sales["customerTypes"]!.DeepClone();

        var result = SourceMap.Parse(purchase.ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));

        var mapping = new SalesMapping(result.Map!, isProduction: false);
        var basis = mapping.EffectiveSalesBasis(null);
        Assert.Equal("lineAndDocument", basis); // the map's own candidate basis, no configured override
        Assert.NotNull(mapping.SalesReturnLine);
        Assert.NotNull(mapping.SalesInvoice!.Tax);
        Assert.NotNull(mapping.SalesReturn!.Tax);
        Assert.Equal("SimPharmacyType", mapping.Pharmacy!.Type);

        var reasons = SalesMetricAvailability.Evaluate(
            result.Map, isProduction: false, hasSucceededSync: true, basis);

        Assert.Null(reasons[SalesMetricAvailability.FigureNet]);
        Assert.Null(reasons[SalesMetricAvailability.FigureGross]);
        Assert.Null(reasons[SalesMetricAvailability.FigureReturns]);
        Assert.Null(reasons[SalesMetricAvailability.FigureDiscounts]);
        Assert.Null(reasons[SalesMetricAvailability.FigureVat]);
        Assert.Null(reasons[SalesMetricAvailability.FigureComparison]);
        Assert.Null(reasons[SalesMetricAvailability.FigureTrend]);
        Assert.Null(reasons[SalesMetricAvailability.FigureActivePharmacies]);
        Assert.Null(reasons[SalesMetricAvailability.FigureTopPharmacies]);
        Assert.Null(reasons[SalesMetricAvailability.FigureTopProducts]);
    }

    [Fact]
    public void In_production_the_same_example_map_leaves_the_line_amount_figures_unverified()
    {
        // The mirror of the demo regression: candidate statuses are unusable in production, so the
        // same committed map must keep every dependent figure unavailable there (never a pass).
        var purchasePath = Path.Combine(AppContext.BaseDirectory, "example", "purchase-source-map.example.json");
        var purchase = JsonNode.Parse(File.ReadAllText(purchasePath))!.AsObject();
        var sales = SalesJson();
        var entities = purchase["entities"]!.AsObject();
        foreach (var (name, entity) in sales["entities"]!.AsObject())
        {
            entities[name] = entity!.DeepClone();
        }

        purchase["salesDiscountBasis"] = sales["salesDiscountBasis"]!.DeepClone();
        purchase["productMaster"] = sales["productMaster"]!.DeepClone();
        purchase["customerTypes"] = sales["customerTypes"]!.DeepClone();

        var result = SourceMap.Parse(purchase.ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));

        var reasons = SalesMetricAvailability.Evaluate(
            result.Map, isProduction: true, hasSucceededSync: true,
            SalesDiscountBasis.LineAndDocument);

        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, reasons[SalesMetricAvailability.FigureNet]);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, reasons[SalesMetricAvailability.FigureGross]);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, reasons[SalesMetricAvailability.FigureReturns]);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, reasons[SalesMetricAvailability.FigureDiscounts]);
    }

    // ---- spec 011 (T014): the committed example carries the new contract ----

    private static SourceMap LoadMergedSales(JsonObject sales)
    {
        var purchasePath = Path.Combine(AppContext.BaseDirectory, "example", "purchase-source-map.example.json");
        var purchase = JsonNode.Parse(File.ReadAllText(purchasePath))!.AsObject();
        var entities = purchase["entities"]!.AsObject();
        foreach (var (name, entity) in sales["entities"]!.AsObject())
        {
            entities[name] = entity!.DeepClone();
        }

        foreach (var top in new[] { "salesDiscountBasis", "productMaster", "customerTypes" })
        {
            if (sales[top] is { } value)
            {
                purchase[top] = value.DeepClone();
            }
        }

        var result = SourceMap.Parse(purchase.ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        return result.Map!;
    }

    [Fact]
    public void The_committed_example_carries_the_011_contract_shapes()
    {
        var root = SalesJson();
        var entities = root["entities"]!.AsObject();

        var purchase = JsonNode.Parse(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "example", "purchase-source-map.example.json")))!.AsObject();
        Assert.Equal(
            (string)purchase["entities"]!["purchaseLine"]!["object"]!,
            (string)entities["salesReturnLine"]!["object"]!);

        var returnLine = entities["salesReturnLine"]!;
        Assert.Equal("SimLineId", (string)returnLine["key"]!["column"]!);
        Assert.Equal("SimLinePage", (string)returnLine["pageColumn"]!["column"]!);
        Assert.Equal(["SimDocYear", "SimDocNo", "SimDocSerial"],
            returnLine["documentKey"]!["columns"]!.AsArray().Select(c => (string)c!).ToArray());
        Assert.Equal(["SimQuantity", "SimPrice"],
            returnLine["grossAmount"]!["multiply"]!.AsArray().Select(c => (string)c!).ToArray());
        Assert.Equal("SimQuantity", (string)returnLine["quantity"]!["column"]!);
        Assert.Equal("SimLineDiscount", (string)returnLine["lineDiscount"]!["column"]!);
        Assert.Equal("full", (string)returnLine["change"]!["strategy"]!);

        foreach (var header in new[] { "salesInvoice", "salesReturn" })
        {
            Assert.Equal(["SimDocYear", "SimDocNo", "SimDocSerial"],
                entities[header]!["key"]!["columns"]!.AsArray().Select(c => (string)c!).ToArray());
            Assert.Equal("SimTax", (string)entities[header]!["tax"]!["column"]!);
        }

        var salesReturn = entities["salesReturn"]!;
        Assert.Equal("dbo.SimInvDoc", (string)salesReturn["object"]!);
        Assert.Contains(salesReturn["filter"]!.AsArray(),
            f => (string)f!["column"]! == "SimDocNumber" && (string)f["op"]! == "Ne" && (int)f["value"]! == 0);
        Assert.Null(salesReturn["representativeKey"]);

        Assert.Null(entities["salesLine"]!["vat"]);

        Assert.Equal("SimPharmacyType", (string)entities["pharmacy"]!["type"]!["column"]!);
        Assert.Equal("SimPharmacyPage", (string)entities["pharmacy"]!["pageColumn"]!["column"]!);
        Assert.Equal("SimRepPage", (string)entities["salesRepresentative"]!["pageColumn"]!["column"]!);

        Assert.Equal(["SimKindPharmacy"],
            root["customerTypes"]!["pharmacyValues"]!.AsArray().Select(v => (string)v!).ToArray());
        Assert.Equal("candidate", (string)root["customerTypes"]!["status"]!);
    }

    [Fact]
    public void The_example_map_maps_the_eight_logical_entities_in_demo()
    {
        var map = LoadMergedSales(SalesJson());
        var mapping = new SalesMapping(map, isProduction: false);

        Assert.NotNull(mapping.Pharmacy);
        Assert.NotNull(mapping.SalesRepresentative);
        Assert.NotNull(mapping.SalesInvoice);
        Assert.NotNull(mapping.SalesReturn);
        Assert.NotNull(mapping.SalesLine);
        Assert.NotNull(mapping.SalesReturnLine);
        Assert.Equal(["SimLineId"], mapping.SalesReturnLine!.KeyColumns);
        Assert.Equal("SimLinePage", mapping.SalesReturnLine.Key);
        Assert.NotNull(mapping.ReceivableDocument);
        Assert.NotNull(mapping.ReceivableCheque);
        Assert.Null(mapping.SalesLine!.Vat); // line VAT is retired
        Assert.DoesNotContain("SimVat", mapping.SalesLine.Columns, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(["SimQuantity", "SimPrice"], mapping.SalesReturnLine!.Gross);
        Assert.Equal("SimTax", mapping.SalesInvoice.Tax);
        Assert.Equal("SimTax", mapping.SalesReturn!.Tax);
        Assert.Equal("SimPharmacyType", mapping.Pharmacy!.Type);
        Assert.Equal("SimPharmacyPage", mapping.Pharmacy.Key);
        Assert.True(mapping.IsCustomerTypesUsable);
        Assert.Equal(["SimKindPharmacy"], mapping.CustomerTypesValues);
    }

    [Fact]
    public void An_old_010_style_map_still_loads_with_new_items_absent()
    {
        // A 010-style sales map: single-column keys, return headers on SimSalesDoc, line VAT
        // present, and none of the 011 additions. It must keep loading (retired vat is ignored).
        var sales = SalesJson();
        var entities = sales["entities"]!.AsObject();
        entities.Remove("salesReturnLine");
        sales.Remove("customerTypes");
        foreach (var name in new[] { "salesInvoice", "salesReturn", "salesLine", "pharmacy", "salesRepresentative" })
        {
            entities[name]!.AsObject().Remove("pageColumn");
        }

        entities["pharmacy"]!.AsObject().Remove("type");
        entities["salesInvoice"]!.AsObject().Remove("tax");
        entities["salesInvoice"]!["key"] = new JsonObject { ["column"] = "SimDocId", ["status"] = "candidate" };
        entities["salesLine"]!["documentKey"] = new JsonObject { ["column"] = "SimDocId", ["status"] = "candidate" };
        entities["salesLine"]!["vat"] = new JsonObject { ["column"] = "SimVat", ["status"] = "candidate" };

        var salesReturn = entities["salesReturn"]!;
        salesReturn["object"] = "dbo.SimSalesDoc";
        salesReturn["filter"] = new JsonArray(new JsonObject { ["column"] = "SimDocKind", ["op"] = "Eq", ["value"] = 22, ["status"] = "candidate" });
        salesReturn["key"] = new JsonObject { ["column"] = "SimDocId", ["status"] = "candidate" };
        salesReturn["number"] = new JsonObject { ["column"] = "SimDocNo", ["status"] = "candidate" };
        salesReturn["date"] = new JsonObject { ["column"] = "SimDocDate", ["format"] = "jalaliInt", ["status"] = "candidate" };
        salesReturn["representativeKey"] = new JsonObject { ["column"] = "SimRepId", ["status"] = "candidate" };
        salesReturn["change"] = new JsonObject { ["strategy"] = "rowversion", ["column"] = "SimRowVer" };
        salesReturn.AsObject().Remove("tax");

        var map = LoadMergedSales(sales);
        var mapping = new SalesMapping(map, isProduction: false);

        Assert.Null(map.SalesReturnLine);
        Assert.Null(map.CustomerTypes);
        Assert.Null(mapping.SalesReturnLine);
        Assert.False(mapping.IsCustomerTypesUsable);
        Assert.NotNull(mapping.SalesLine);
        Assert.Null(mapping.SalesLine!.Vat); // retired, even though the old map carries salesLine.vat
        Assert.DoesNotContain("SimVat", mapping.SalesLine.Columns, StringComparer.OrdinalIgnoreCase);
    }
}
