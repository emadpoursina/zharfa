namespace Zharfa.Api.Tests.Sync;

using System.Buffers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Zharfa.Api.Mabna;
using Zharfa.Api.Mabna.Sync;

public class SourceMapValidationTests
{
    private static readonly string ExampleMapPath =
        Path.Combine(AppContext.BaseDirectory, "example", "purchase-source-map.example.json");

    private static readonly string ExampleAllowlistPath =
        Path.Combine(AppContext.BaseDirectory, "example", "purchase-allowlist.example.txt");

    private static MabnaObjectPolicy ExamplePolicy() =>
        new(MabnaObjectPolicy.LoadEntries(new MabnaSourceOptions { AllowlistFile = ExampleAllowlistPath }));

    private static SourceMap LoadExample()
    {
        var result = SourceMap.LoadFromFile(ExampleMapPath);
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        return result.Map!;
    }

    /// <summary>Loads the example map JSON, mutates it in memory, reparses.</summary>
    private static SourceMapLoadResult Mutate(Func<JsonElement, JsonElement> mutate)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(ExampleMapPath));
        var mutated = mutate(doc.RootElement);
        return SourceMap.Parse(mutated.GetRawText());
    }

    private static JsonElement Prop(JsonElement parent, string name) => parent.GetProperty(name);

    // ---- rule 1: version / malformed / missing entities ----

    [Fact]
    public void Rule1_unknown_version_is_rejected()
    {
        var result = Mutate(root =>
        {
            var buffer = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteNumber("version", 99);
                writer.WritePropertyName("entities");
                root.GetProperty("entities").WriteTo(writer);
                writer.WriteEndObject();
            }

            return JsonDocument.Parse(buffer.WrittenMemory).RootElement;
        });
        Assert.False(result.IsValid);
        Assert.Contains(result.Problems, p => p.Code == "version-unknown");
    }

    [Fact]
    public void Rule1_malformed_json_is_rejected_without_throwing()
    {
        var result = SourceMap.Parse("{ not json");
        Assert.False(result.IsValid);
        Assert.Contains(result.Problems, p => p.Code == "map-malformed");
    }

    [Fact]
    public void Rule1_missing_purchaseInvoice_is_rejected()
    {
        var result = Mutate(root =>
        {
            var buffer = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteNumber("version", 1);
                writer.WritePropertyName("entities");
                writer.WriteStartObject();
                writer.WritePropertyName("purchaseLine");
                root.GetProperty("entities").GetProperty("purchaseLine").WriteTo(writer);
                writer.WriteEndObject();
                writer.WriteEndObject();
            }

            return JsonDocument.Parse(buffer.WrittenMemory).RootElement;
        });
        Assert.False(result.IsValid);
        Assert.Contains(result.Problems, p => p.Code == "entity-missing");
    }

    [Fact]
    public void Rule1_missing_purchaseLine_is_rejected()
    {
        var result = Mutate(root =>
        {
            var buffer = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteNumber("version", 1);
                writer.WritePropertyName("entities");
                writer.WriteStartObject();
                writer.WritePropertyName("purchaseInvoice");
                root.GetProperty("entities").GetProperty("purchaseInvoice").WriteTo(writer);
                writer.WriteEndObject();
                writer.WriteEndObject();
            }

            return JsonDocument.Parse(buffer.WrittenMemory).RootElement;
        });
        Assert.False(result.IsValid);
        Assert.Contains(result.Problems, p => p.Code == "entity-missing");
    }

    // ---- rule 2: identifiers, exclusions, allowlist ----

    [Fact]
    public void Rule2_valid_example_map_passes_validation()
    {
        var result = SourceMapValidator.Validate(LoadExample(), ExamplePolicy());
        Assert.Empty(result);
    }

    [Fact]
    public void Rule2_mapped_object_missing_from_allowlist_is_rejected()
    {
        var map = LoadExample();
        map.PurchaseInvoice!.Object = "dbo.NotAllowlisted";
        var problems = SourceMapValidator.Validate(map, ExamplePolicy());
        Assert.Contains(problems, p => p.Code == "object-not-allowlisted");
    }

    [Fact]
    public void Rule2_hard_excluded_mapped_object_is_rejected()
    {
        var map = LoadExample();
        map.Vendor!.Object = "dbo.scuUser";
        var problems = SourceMapValidator.Validate(map, ExamplePolicy());
        Assert.Contains(problems, p => p.Code == "object-excluded");
    }

    [Fact]
    public void Rule2_invalid_column_identifier_is_rejected()
    {
        var map = LoadExample();
        map.PurchaseInvoice!.Key!.Column = "Doc ID; DROP";
        var problems = SourceMapValidator.Validate(map, ExamplePolicy());
        Assert.Contains(problems, p => p.Code == "column-invalid");
    }

    [Fact]
    public void Rule2_invalid_change_column_identifier_is_rejected()
    {
        var map = LoadExample();
        map.PurchaseInvoice!.Change!.Column = "Doc ID; DROP";
        var problems = SourceMapValidator.Validate(map, ExamplePolicy());
        Assert.Contains(problems, p => p.Code == "column-invalid");
    }

    [Fact]
    public void Rule2_valid_change_column_identifier_passes()
    {
        var map = LoadExample();
        map.PurchaseInvoice!.Change!.Column = "DocID";
        Assert.Empty(SourceMapValidator.Validate(map, ExamplePolicy()));
    }

    // ---- rule 3: hostFiltered ----

    [Fact]
    public void Rule3_view_with_hostFiltered_true_is_rejected()
    {
        var map = LoadExample();
        map.PurchaseInvoice!.Kind = "view";
        map.PurchaseInvoice.HostFiltered = true;
        var problems = SourceMapValidator.Validate(map, ExamplePolicy());
        Assert.Contains(problems, p => p.Code == "host-filtered");
    }

    [Fact]
    public void Rule3_view_with_missing_hostFiltered_is_rejected()
    {
        var map = LoadExample();
        map.PurchaseInvoice!.Kind = "view";
        map.PurchaseInvoice.HostFiltered = null;
        var problems = SourceMapValidator.Validate(map, ExamplePolicy());
        Assert.Contains(problems, p => p.Code == "host-filtered-missing");
    }

    // ---- rule 4: filters ----

    [Fact]
    public void Rule4_unknown_filter_op_is_rejected()
    {
        var map = LoadExample();
        map.PurchaseInvoice!.Filter[0].Op = "NotAnOp";
        var problems = SourceMapValidator.Validate(map, ExamplePolicy());
        Assert.Contains(problems, p => p.Code == "filter-op-invalid");
    }

    [Fact]
    public void Rule4_non_scalar_filter_value_is_rejected()
    {
        var map = LoadExample();
        map.PurchaseInvoice!.Filter[0].Value = null;
        var problems = SourceMapValidator.Validate(map, ExamplePolicy());
        Assert.Contains(problems, p => p.Code == "filter-value-invalid");
    }

    // ---- rule 5: enums ----

    [Fact]
    public void Rule5_unknown_date_format_is_rejected()
    {
        var map = LoadExample();
        map.PurchaseInvoice!.Date!.Format = "julian";
        var problems = SourceMapValidator.Validate(map, ExamplePolicy());
        Assert.Contains(problems, p => p.Code == "date-format-invalid");
    }

    [Fact]
    public void Rule5_unknown_change_strategy_is_rejected()
    {
        var map = LoadExample();
        map.PurchaseInvoice!.Change!.Strategy = "cdc";
        var problems = SourceMapValidator.Validate(map, ExamplePolicy());
        Assert.Contains(problems, p => p.Code == "change-strategy-invalid");
    }

    [Fact]
    public void Rule5_unknown_amount_sign_is_rejected()
    {
        var map = LoadExample();
        map.PurchaseLine!.GrossAmount!.AmountSign = "flip";
        var problems = SourceMapValidator.Validate(map, ExamplePolicy());
        Assert.Contains(problems, p => p.Code == "amount-sign-invalid");
    }

    [Fact]
    public void Rule5_blank_amount_sign_is_rejected()
    {
        var map = LoadExample();
        map.PurchaseLine!.GrossAmount!.AmountSign = "";
        var problems = SourceMapValidator.Validate(map, ExamplePolicy());
        Assert.Contains(problems, p => p.Code == "amount-sign-invalid");
    }

    [Fact]
    public void Rule5_missing_amount_sign_is_rejected()
    {
        var map = LoadExample();
        map.PurchaseLine!.GrossAmount!.AmountSign = null;
        var problems = SourceMapValidator.Validate(map, ExamplePolicy());
        Assert.Contains(problems, p => p.Code == "amount-sign-invalid");
    }

    [Theory]
    [InlineData("asIs")]
    [InlineData("negate")]
    [InlineData("abs")]
    public void Rule5_each_allowed_amount_sign_passes(string sign)
    {
        var map = LoadExample();
        map.PurchaseLine!.GrossAmount!.AmountSign = sign;
        Assert.Empty(SourceMapValidator.Validate(map, ExamplePolicy()));
    }

    // ---- rule 6: line linkage ----

    [Fact]
    public void Rule6_missing_documentKey_is_rejected()
    {
        var map = LoadExample();
        map.PurchaseLine!.DocumentKey = null;
        var problems = SourceMapValidator.Validate(map, ExamplePolicy());
        Assert.Contains(problems, p => p.Code == "document-key-missing");
    }

    [Fact]
    public void Rule6_same_object_without_filters_is_ambiguous()
    {
        var map = LoadExample();
        map.PurchaseReturn!.Object = map.PurchaseInvoice!.Object;
        map.PurchaseInvoice.Filter.Clear();
        map.PurchaseReturn.Filter.Clear();
        var problems = SourceMapValidator.Validate(map, ExamplePolicy());
        Assert.Contains(problems, p => p.Code == "line-linkage-ambiguous");
    }

    [Fact]
    public void Rule6_same_object_with_identical_filters_is_ambiguous()
    {
        var map = LoadExample();
        map.PurchaseReturn!.Object = map.PurchaseInvoice!.Object;
        map.PurchaseReturn.Filter.Clear();
        foreach (var filter in map.PurchaseInvoice.Filter)
        {
            map.PurchaseReturn.Filter.Add(new SourceMapFilterField
            {
                Column = filter.Column,
                Op = filter.Op,
                Value = filter.Value,
                Status = filter.Status,
            });
        }

        var problems = SourceMapValidator.Validate(map, ExamplePolicy());
        Assert.Contains(problems, p => p.Code == "line-linkage-ambiguous");
    }

    [Fact]
    public void Rule6_same_object_with_identical_filters_in_another_order_is_ambiguous()
    {
        var map = LoadExample();
        map.PurchaseReturn!.Object = map.PurchaseInvoice!.Object;
        map.PurchaseInvoice.Filter.Clear();
        map.PurchaseInvoice.Filter.Add(new SourceMapFilterField { Column = "SimOpCode", Op = "Eq", Value = 11m, Status = "candidate" });
        map.PurchaseInvoice.Filter.Add(new SourceMapFilterField { Column = "Ver", Op = "Eq", Value = 1m, Status = "candidate" });
        map.PurchaseReturn.Filter.Clear();
        map.PurchaseReturn.Filter.Add(new SourceMapFilterField { Column = "Ver", Op = "Eq", Value = 1m, Status = "candidate" });
        map.PurchaseReturn.Filter.Add(new SourceMapFilterField { Column = "SimOpCode", Op = "Eq", Value = 11m, Status = "candidate" });

        var problems = SourceMapValidator.Validate(map, ExamplePolicy());
        Assert.Contains(problems, p => p.Code == "line-linkage-ambiguous");
    }

    [Fact]
    public void Rule6_same_object_with_distinct_filter_values_is_allowed()
    {
        var map = LoadExample();
        map.PurchaseReturn!.Object = map.PurchaseInvoice!.Object;
        map.PurchaseReturn.Filter[0].Value = 12m; // invoice SimOpCode = 11, return SimOpCode = 12

        var problems = SourceMapValidator.Validate(map, ExamplePolicy());
        Assert.DoesNotContain(problems, p => p.Code == "line-linkage-ambiguous");
    }

    // ---- statuses and usability ----

    [Fact]
    public void Candidate_is_usable_in_demo_but_not_in_production()
    {
        Assert.True(SourceMap.IsStatusUsable("candidate", isProduction: false));
        Assert.False(SourceMap.IsStatusUsable("candidate", isProduction: true));
    }

    [Theory]
    [InlineData("confirmed")]
    [InlineData("corrected")]
    public void Confirmed_and_corrected_are_usable_in_both_modes(string status)
    {
        Assert.True(SourceMap.IsStatusUsable(status, isProduction: false));
        Assert.True(SourceMap.IsStatusUsable(status, isProduction: true));
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("bogus")]
    public void Unknown_or_missing_status_is_unusable_not_an_error(string? status)
    {
        Assert.False(SourceMap.IsStatusUsable(status, isProduction: false));
        Assert.False(SourceMap.IsStatusUsable(status, isProduction: true));
    }

    [Fact]
    public void Null_column_is_unusable_not_an_error()
    {
        var map = LoadExample();
        Assert.Null(map.PurchaseInvoice!.DocDiscount!.Column);
        Assert.False(SourceMap.IsUsable(map.PurchaseInvoice.DocDiscount, isProduction: false));
        // ... and validation still passes (no problem raised for it)
        Assert.Empty(SourceMapValidator.Validate(map, ExamplePolicy()));
    }

    [Fact]
    public void Loading_an_unset_path_reports_not_configured()
    {
        var result = SourceMap.LoadFromFile(null);
        Assert.False(result.Configured);
        Assert.False(result.IsValid);
        Assert.Empty(result.Problems);
    }

    [Fact]
    public void Loading_a_missing_file_reports_a_problem()
    {
        var result = SourceMap.LoadFromFile(Path.Combine(AppContext.BaseDirectory, "nope.json"));
        Assert.True(result.Configured);
        Assert.Contains(result.Problems, p => p.Code == "map-missing");
    }

    [Fact]
    public void Validator_on_null_map_returns_missing_problem_not_exception()
    {
        var problems = SourceMapValidator.Validate(null, ExamplePolicy());
        Assert.Contains(problems, p => p.Code == "map-missing");
    }

    // ---- retired lookbackDays (spec 003 Phase 13, research R5) ----

    [Fact]
    public void Retired_lookbackDays_key_still_loads_and_validates_unchanged()
    {
        // A map written before Phase 13 may still carry the key; it is ignored, never a problem.
        var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(ExampleMapPath))!.AsObject();
        var invoiceChange = node["entities"]!["purchaseInvoice"]!["change"]!.AsObject();
        invoiceChange["lookbackDays"] = 60;
        var returnChange = node["entities"]!["purchaseReturn"]!["change"]!.AsObject();
        returnChange["lookbackDays"] = 60;

        var result = SourceMap.Parse(node.ToJsonString());

        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        Assert.Empty(SourceMapValidator.Validate(result.Map, ExamplePolicy()));
        Assert.Equal("idWatermark", result.Map!.PurchaseInvoice!.Change!.Strategy);
        Assert.Equal("DocID", result.Map.PurchaseInvoice.Change.Column);
    }

    // ---- spec 004 (Phase 2): vendor code, product category key, productCategory master (T009) ----

    // SourceMap's entity properties have private setters, so these tests edit the example
    // JSON in memory and reparse it (the same route as the retired-lookbackDays test below).

    /// <summary>Loads the example map after applying an in-memory edit to its JSON; never throws on a valid map.</summary>
    private static SourceMap LoadExampleWith(Action<JsonObject> edit)
    {
        var root = JsonNode.Parse(File.ReadAllText(ExampleMapPath))!.AsObject();
        edit(root);
        var result = SourceMap.Parse(root.ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        return result.Map!;
    }

    /// <summary>Sets (or, with null, removes) the optional productCategory entity in the example JSON.</summary>
    private static void SetProductCategory(JsonObject root, JsonObject? entity)
    {
        var entities = root["entities"]!.AsObject();
        entities.Remove("productCategory");
        if (entity is not null)
        {
            entities["productCategory"] = entity;
        }
    }

    private static JsonObject DrugGroupEntity(string obj = "dbo.SimDrugGroup") => new()
    {
        ["object"] = obj,
        ["kind"] = "table",
        ["hostFiltered"] = false,
        ["status"] = "candidate",
        ["key"] = new JsonObject { ["column"] = "DrugGroupID", ["status"] = "candidate" },
        ["name"] = new JsonObject { ["column"] = "DrugGroupName", ["status"] = "candidate" },
        ["change"] = new JsonObject { ["strategy"] = "full" },
    };

    [Fact]
    public void Phase1_map_without_the_phase2_items_still_loads_and_validates()
    {
        var map = LoadExampleWith(root => SetProductCategory(root, null));
        map.Vendor!.Code = null;
        map.Product!.CategoryKey = null;

        Assert.Empty(SourceMapValidator.Validate(map, ExamplePolicy()));
    }

    [Fact]
    public void Product_categoryKey_without_productCategory_is_not_an_error()
    {
        var map = LoadExampleWith(root => SetProductCategory(root, null));
        map.Product!.CategoryKey = new SourceMapField { Column = "SimDrugGroupID", Status = "candidate" };

        Assert.Empty(SourceMapValidator.Validate(map, ExamplePolicy()));
    }

    [Fact]
    public void Product_category_entity_must_be_on_the_allowlist()
    {
        var entity = DrugGroupEntity("dbo.SimNotListed");
        var map = LoadExampleWith(root => SetProductCategory(root, entity));

        var problems = SourceMapValidator.Validate(map, ExamplePolicy());

        Assert.Contains(problems, p => p.Code == "object-not-allowlisted");
    }

    [Fact]
    public void Product_category_entity_with_host_filtered_true_is_rejected()
    {
        var entity = DrugGroupEntity();
        entity["hostFiltered"] = true;
        var map = LoadExampleWith(root => SetProductCategory(root, entity));

        var problems = SourceMapValidator.Validate(map, ExamplePolicy());

        Assert.Contains(problems, p => p.Code == "host-filtered");
    }

    [Fact]
    public void Product_category_key_with_an_invalid_identifier_is_rejected()
    {
        var entity = DrugGroupEntity();
        entity["key"]!["column"] = "Drug Group; DROP";
        var map = LoadExampleWith(root => SetProductCategory(root, entity));

        var problems = SourceMapValidator.Validate(map, ExamplePolicy());

        Assert.Contains(problems, p => p.Code == "column-invalid");
    }

    [Fact]
    public void Product_category_with_an_unknown_change_strategy_is_rejected()
    {
        var entity = DrugGroupEntity();
        entity["change"]!["strategy"] = "lookbackDays";
        var map = LoadExampleWith(root => SetProductCategory(root, entity));

        var problems = SourceMapValidator.Validate(map, ExamplePolicy());

        Assert.Contains(problems, p => p.Code == "change-strategy-invalid");
    }

    [Fact]
    public void Vendor_code_with_an_invalid_identifier_is_rejected()
    {
        var map = LoadExample();
        map.Vendor!.Code = new SourceMapField { Column = "Code; DROP", Status = "candidate" };

        var problems = SourceMapValidator.Validate(map, ExamplePolicy());

        Assert.Contains(problems, p => p.Code == "column-invalid");
    }

    [Fact]
    public void Product_category_key_column_with_a_valid_identifier_passes()
    {
        var entity = DrugGroupEntity();
        var map = LoadExampleWith(root => SetProductCategory(root, entity));
        map.Product!.CategoryKey = new SourceMapField { Column = "SimDrugGroupID", Status = "candidate" };

        Assert.Empty(SourceMapValidator.Validate(map, ExamplePolicy()));
    }

    // ---- Phase 6 (spec 008, T007): optional financial entities, balanceFormula, cheque type/state ----
    // The example map gains the Phase 6 keys in US1 (T026); these tests insert the entities themselves when
    // they are absent, so they hold before and after that change.

    private static readonly string[] FinancialEntityNames =
        ["payableDocument", "payableCheque", "vendorPayment", "paymentAllocation"];

    private static JsonObject FinancialEntity(string name) => name switch
    {
        "payableDocument" => new JsonObject
        {
            ["object"] = "dbo.SimPayAccDoc",
            ["kind"] = "table",
            ["hostFiltered"] = false,
            ["status"] = "candidate",
            ["key"] = new JsonObject { ["column"] = "PayDocID", ["status"] = "candidate" },
            ["vendorKey"] = new JsonObject { ["column"] = "VendorID", ["status"] = "candidate" },
            ["date"] = new JsonObject { ["column"] = "SimDocDate", ["format"] = "jalaliText", ["status"] = "candidate" },
            ["remainingAmount"] = new JsonObject { ["column"] = "RemainAmt", ["amountSign"] = "asIs", ["status"] = "candidate" },
            ["number"] = new JsonObject { ["column"] = "SimDocNumber", ["status"] = "candidate" },
            ["cancelled"] = new JsonObject { ["rule"] = "column", ["column"] = "IsCanceled", ["value"] = 1, ["status"] = "candidate" },
            ["change"] = new JsonObject { ["strategy"] = "full" },
        },
        "payableCheque" => new JsonObject
        {
            ["object"] = "dbo.SimPayChq",
            ["kind"] = "table",
            ["hostFiltered"] = false,
            ["status"] = "candidate",
            ["key"] = new JsonObject { ["column"] = "ChqID", ["status"] = "candidate" },
            ["vendorKey"] = new JsonObject { ["column"] = "VendorID", ["status"] = "candidate" },
            ["date"] = new JsonObject { ["column"] = "SimIssueDate", ["format"] = "jalaliText", ["status"] = "candidate" },
            ["amount"] = new JsonObject { ["column"] = "ChqAmt", ["amountSign"] = "asIs", ["status"] = "candidate" },
            ["remainingAmount"] = new JsonObject { ["column"] = "RemainAmt", ["amountSign"] = "asIs", ["status"] = "candidate" },
            ["instrumentType"] = new JsonObject { ["column"] = "ChqTp", ["status"] = "candidate" },
            ["state"] = new JsonObject { ["column"] = "ChqState", ["status"] = "candidate" },
            ["clearedAt"] = new JsonObject { ["column"] = "SimClearDate", ["format"] = "jalaliText", ["status"] = "candidate" },
            ["number"] = new JsonObject { ["column"] = "SimChqNumber", ["status"] = "candidate" },
            ["cancelled"] = new JsonObject { ["rule"] = "column", ["column"] = "IsCanceled", ["value"] = 1, ["status"] = "candidate" },
            ["change"] = new JsonObject { ["strategy"] = "full" },
        },
        "vendorPayment" => new JsonObject
        {
            ["object"] = "dbo.SimVendorPay",
            ["kind"] = "table",
            ["hostFiltered"] = false,
            ["status"] = "candidate",
            ["key"] = new JsonObject { ["column"] = "PayID", ["status"] = "candidate" },
            ["vendorKey"] = new JsonObject { ["column"] = "VendorID", ["status"] = "candidate" },
            ["date"] = new JsonObject { ["column"] = "SimPayDate", ["format"] = "jalaliText", ["status"] = "candidate" },
            ["amount"] = new JsonObject { ["column"] = "PayAmt", ["amountSign"] = "asIs", ["status"] = "candidate" },
            ["instrumentType"] = new JsonObject { ["column"] = "PayTp", ["status"] = "candidate" },
            ["number"] = new JsonObject { ["column"] = "SimPayNumber", ["status"] = "candidate" },
            ["instrumentKey"] = new JsonObject { ["column"] = "SimChqID", ["status"] = "candidate" },
            ["cancelled"] = new JsonObject { ["rule"] = "column", ["column"] = "IsCanceled", ["value"] = 1, ["status"] = "candidate" },
            ["change"] = new JsonObject { ["strategy"] = "full" },
        },
        _ => new JsonObject
        {
            ["object"] = "dbo.SimPayAlloc",
            ["kind"] = "table",
            ["hostFiltered"] = false,
            ["status"] = "candidate",
            ["key"] = new JsonObject { ["column"] = "AllocID", ["status"] = "candidate" },
            ["instrumentKey"] = new JsonObject { ["column"] = "SimChqID", ["status"] = "candidate" },
            ["vendorKey"] = new JsonObject { ["column"] = "VendorID", ["status"] = "candidate" },
            ["amount"] = new JsonObject { ["column"] = "AllocAmt", ["amountSign"] = "asIs", ["status"] = "candidate" },
            ["change"] = new JsonObject { ["strategy"] = "full" },
        },
    };

    /// <summary>Adds the four optional financial entities and the candidate formula when the map lacks them.</summary>
    private static void EnsureFinancial(JsonObject root)
    {
        var entities = root["entities"]!.AsObject();
        foreach (var name in FinancialEntityNames)
        {
            if (!entities.ContainsKey(name))
            {
                entities[name] = FinancialEntity(name);
            }
        }

        if (!root.ContainsKey("balanceFormula"))
        {
            root["balanceFormula"] = new JsonObject
            {
                ["status"] = "candidate",
                ["mix"] = "openPayablesPlusUnpaidCheques",
            };
        }
    }

    private static void RemoveFinancial(JsonObject root)
    {
        var entities = root["entities"]!.AsObject();
        foreach (var name in FinancialEntityNames)
        {
            entities.Remove(name);
        }

        root.Remove("balanceFormula");
        root.Remove("partialPayment");
    }

    [Fact]
    public void Phase6_supported_version_stays_1()
    {
        Assert.Equal(1, SourceMap.SupportedVersion);

        var map = LoadExample();
        Assert.Equal(1, map.Version);
    }

    [Fact]
    public void Optional_financial_entities_may_be_absent_and_the_map_stays_valid()
    {
        var map = LoadExampleWith(RemoveFinancial);

        Assert.Empty(SourceMapValidator.Validate(map, ExamplePolicy()));
        Assert.Null(map.BalanceFormula);
        Assert.Null(map.PayableDocument);
        Assert.Null(map.PayableCheque);
        Assert.Null(map.VendorPayment);
        Assert.Null(map.PaymentAllocation);
    }

    [Fact]
    public void A_complete_phase6_map_validates()
    {
        var map = LoadExampleWith(EnsureFinancial);

        Assert.Empty(SourceMapValidator.Validate(map, ExamplePolicy()));
        Assert.Equal("openPayablesPlusUnpaidCheques", map.BalanceFormula!.Mix);
        Assert.Equal("candidate", map.BalanceFormula.Status);
    }

    [Fact]
    public void Financial_entity_with_host_filtered_true_is_rejected()
    {
        var map = LoadExampleWith(root =>
        {
            EnsureFinancial(root);
            root["entities"]!["payableDocument"]!["hostFiltered"] = true;
        });

        var problems = SourceMapValidator.Validate(map, ExamplePolicy());

        Assert.Contains(problems, p => p.Code == "host-filtered");
    }

    [Fact]
    public void Financial_entity_object_must_be_on_the_allowlist()
    {
        var map = LoadExampleWith(root =>
        {
            EnsureFinancial(root);
            root["entities"]!["vendorPayment"]!["object"] = "dbo.SimNotOnTheList";
        });

        var problems = SourceMapValidator.Validate(map, ExamplePolicy());

        Assert.Contains(problems, p => p.Code == "object-not-allowlisted");
    }

    [Fact]
    public void Unknown_balance_mix_is_rejected_as_balance_mix_unknown()
    {
        var map = LoadExampleWith(root =>
        {
            EnsureFinancial(root);
            root["balanceFormula"]!["mix"] = "inventedMix";
        });

        var problems = SourceMapValidator.Validate(map, ExamplePolicy());

        Assert.Contains(problems, p => p.Code == "balance-mix-unknown");
    }

    [Fact]
    public void Known_balance_mix_passes_validation()
    {
        var map = LoadExampleWith(EnsureFinancial);

        Assert.DoesNotContain(SourceMapValidator.Validate(map, ExamplePolicy()), p => p.Code == "balance-mix-unknown");
    }

    [Fact]
    public void Absent_balance_formula_is_valid_and_only_makes_the_balance_unavailable()
    {
        var map = LoadExampleWith(root =>
        {
            EnsureFinancial(root);
            root.Remove("balanceFormula");
        });

        Assert.DoesNotContain(SourceMapValidator.Validate(map, ExamplePolicy()), p => p.Code == "balance-mix-unknown");
        Assert.Null(map.BalanceFormula);
    }

    [Fact]
    public void Payable_cheque_without_instrument_type_or_state_is_rejected()
    {
        var map = LoadExampleWith(root =>
        {
            EnsureFinancial(root);
            var cheque = root["entities"]!["payableCheque"]!.AsObject();
            cheque.Remove("instrumentType");
            cheque.Remove("state");
        });

        var problems = SourceMapValidator.Validate(map, ExamplePolicy());

        Assert.Contains(problems, p => p.Code == "payable-cheque-type-state-missing");
    }

    [Fact]
    public void Payable_cheque_with_explicit_unknown_type_and_state_is_valid()
    {
        var map = LoadExampleWith(root =>
        {
            EnsureFinancial(root);
            root["entities"]!["payableCheque"]!["instrumentType"] = new JsonObject
            {
                ["column"] = null,
                ["status"] = "unknown",
            };
            root["entities"]!["payableCheque"]!["state"] = new JsonObject
            {
                ["column"] = null,
                ["status"] = "unknown",
            };
        });

        Assert.DoesNotContain(
            SourceMapValidator.Validate(map, ExamplePolicy()),
            p => p.Code == "payable-cheque-type-state-missing");
    }

    [Fact]
    public void Financial_amount_sign_is_validated()
    {
        var map = LoadExampleWith(root =>
        {
            EnsureFinancial(root);
            root["entities"]!["payableDocument"]!["remainingAmount"]!["amountSign"] = "flip";
        });

        var problems = SourceMapValidator.Validate(map, ExamplePolicy());

        Assert.Contains(problems, p => p.Code == "amount-sign-invalid");
    }

    [Fact]
    public void Financial_columns_are_identifier_checked()
    {
        var map = LoadExampleWith(root =>
        {
            EnsureFinancial(root);
            root["entities"]!["vendorPayment"]!["amount"]!["column"] = "Pay Amt; DROP";
        });

        var problems = SourceMapValidator.Validate(map, ExamplePolicy());

        Assert.Contains(problems, p => p.Code == "column-invalid");
    }

    // ---- Phase 8 (spec 010, T011): optional sales entities, salesDiscountBasis, productMaster ----
    // The committed sales example (deploy/mabna-sim/example/sales-source-map.example.json) carries the
    // seven Release 2 entities with made-up Sim* names and its own example allowlist; the tests merge
    // it into the purchase example in memory, because a map without purchaseInvoice/purchaseLine is
    // not a loadable map (the sales entities are the optional ones).

    private static readonly string SalesExampleMapPath =
        Path.Combine(AppContext.BaseDirectory, "example", "sales-source-map.example.json");

    private static readonly string SalesExampleAllowlistPath =
        Path.Combine(AppContext.BaseDirectory, "example", "sales-allowlist.example.txt");

    /// <summary>The purchase and sales example allowlists combined (the simulator merges them too).</summary>
    private static MabnaObjectPolicy MergedPolicy()
    {
        var entries = new List<string>();
        entries.AddRange(MabnaObjectPolicy.LoadEntries(
            new MabnaSourceOptions { AllowlistFile = ExampleAllowlistPath }));
        entries.AddRange(MabnaObjectPolicy.LoadEntries(
            new MabnaSourceOptions { AllowlistFile = SalesExampleAllowlistPath }));
        return new MabnaObjectPolicy(entries);
    }

    /// <summary>The purchase example merged with the committed sales example (entities + top-level items).</summary>
    private static SourceMap LoadSalesExampleMerged()
    {
        var purchase = JsonNode.Parse(File.ReadAllText(ExampleMapPath))!.AsObject();
        var sales = JsonNode.Parse(File.ReadAllText(SalesExampleMapPath))!.AsObject();
        var entities = purchase["entities"]!.AsObject();
        foreach (var (name, entity) in sales["entities"]!.AsObject())
        {
            entities[name] = entity!.DeepClone();
        }

        if (sales["salesDiscountBasis"] is { } basis)
        {
            purchase["salesDiscountBasis"] = basis.DeepClone();
        }

        if (sales["productMaster"] is { } master)
        {
            purchase["productMaster"] = master.DeepClone();
        }

        var result = SourceMap.Parse(purchase.ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        return result.Map!;
    }

    [Fact]
    public void Release2_missing_sales_entities_keep_a_release1_map_valid()
    {
        var map = LoadExample();

        Assert.Null(map.Pharmacy);
        Assert.Null(map.SalesRepresentative);
        Assert.Null(map.SalesInvoice);
        Assert.Null(map.SalesReturn);
        Assert.Null(map.SalesLine);
        Assert.Null(map.ReceivableDocument);
        Assert.Null(map.ReceivableCheque);
        Assert.Null(map.SalesDiscountBasis);
        Assert.Null(map.ProductMaster);
        Assert.Empty(SourceMapValidator.Validate(map, ExamplePolicy()));
    }

    [Fact]
    public void Release2_merged_sales_example_validates()
    {
        var map = LoadSalesExampleMerged();

        Assert.Equal("lineAndDocument", map.SalesDiscountBasis!.Value);
        Assert.Equal("candidate", map.SalesDiscountBasis.Status);
        Assert.True(map.ProductMaster!.Shared);
        Assert.Equal("candidate", map.ProductMaster.Status);
        Assert.Empty(SourceMapValidator.Validate(map, MergedPolicy()));
    }

    // ---- validation addition 1: identifiers, hard exclusions, allowlist membership ----

    [Fact]
    public void Release2_sales_object_missing_from_allowlist_is_rejected()
    {
        var map = LoadSalesExampleMerged();
        map.SalesInvoice!.Object = "dbo.SimNotOnAnyList";

        var problems = SourceMapValidator.Validate(map, MergedPolicy());

        Assert.Contains(problems, p => p.Code == "object-not-allowlisted");
    }

    [Fact]
    public void Release2_hard_excluded_sales_object_is_rejected()
    {
        var map = LoadSalesExampleMerged();
        map.ReceivableCheque!.Object = "dbo.scuSalesSecret";

        var problems = SourceMapValidator.Validate(map, MergedPolicy());

        Assert.Contains(problems, p => p.Code == "object-excluded");
    }

    [Fact]
    public void Release2_invalid_sales_column_identifier_is_rejected()
    {
        var map = LoadSalesExampleMerged();
        map.Pharmacy!.Key!.Column = "Phar macy; DROP";

        var problems = SourceMapValidator.Validate(map, MergedPolicy());

        Assert.Contains(problems, p => p.Code == "column-invalid");
    }

    [Fact]
    public void Release2_sales_object_is_not_required_to_be_on_the_purchase_allowlist()
    {
        // The sales objects are on the sales example allowlist only; the purchase-only policy must
        // refuse them (a purchasing-only install never reads sales objects).
        var map = LoadSalesExampleMerged();

        var problems = SourceMapValidator.Validate(map, ExamplePolicy());

        Assert.Contains(problems, p => p.Code == "object-not-allowlisted");
    }

    // ---- validation addition 2: hostFiltered on a sales view ----

    [Fact]
    public void Release2_sales_view_with_hostFiltered_true_is_rejected()
    {
        var map = LoadSalesExampleMerged();
        map.SalesInvoice!.Kind = "view";
        map.SalesInvoice.HostFiltered = true;

        var problems = SourceMapValidator.Validate(map, MergedPolicy());

        Assert.Contains(problems, p => p.Code == "host-filtered");
    }

    [Fact]
    public void Release2_sales_view_with_missing_hostFiltered_is_rejected()
    {
        var map = LoadSalesExampleMerged();
        map.ReceivableDocument!.Kind = "view";
        map.ReceivableDocument.HostFiltered = null;

        var problems = SourceMapValidator.Validate(map, MergedPolicy());

        Assert.Contains(problems, p => p.Code == "host-filtered-missing");
    }

    [Fact]
    public void Release2_sales_view_with_explicit_hostFiltered_false_is_allowed()
    {
        var map = LoadSalesExampleMerged();
        map.SalesReturn!.Kind = "view";
        map.SalesReturn.HostFiltered = false;

        Assert.DoesNotContain(SourceMapValidator.Validate(map, MergedPolicy()),
            p => p.Code is "host-filtered" or "host-filtered-missing");
    }

    // ---- validation addition 3: allowed sets ----

    [Fact]
    public void Release2_unknown_sales_filter_op_is_rejected()
    {
        var map = LoadSalesExampleMerged();
        map.SalesInvoice!.Filter[0].Op = "Like";

        var problems = SourceMapValidator.Validate(map, MergedPolicy());

        Assert.Contains(problems, p => p.Code == "filter-op-invalid");
    }

    [Fact]
    public void Release2_non_scalar_sales_filter_value_is_rejected()
    {
        var map = LoadSalesExampleMerged();
        map.SalesReturn!.Filter[0].Value = null;

        var problems = SourceMapValidator.Validate(map, MergedPolicy());

        Assert.Contains(problems, p => p.Code == "filter-value-invalid");
    }

    [Fact]
    public void Release2_unknown_sales_date_format_is_rejected()
    {
        var map = LoadSalesExampleMerged();
        map.SalesInvoice!.Date!.Format = "jalaliSolar";

        var problems = SourceMapValidator.Validate(map, MergedPolicy());

        Assert.Contains(problems, p => p.Code == "date-format-invalid");
    }

    [Fact]
    public void Release2_unknown_due_date_format_is_rejected()
    {
        var map = LoadSalesExampleMerged();
        map.ReceivableCheque!.DueDate = new SourceMapDateField { Column = "SimDueDate", Format = "shamsi", Status = "candidate" };

        var problems = SourceMapValidator.Validate(map, MergedPolicy());

        Assert.Contains(problems, p => p.Code == "date-format-invalid");
    }

    [Fact]
    public void Release2_unknown_sales_amount_sign_is_rejected()
    {
        var map = LoadSalesExampleMerged();
        map.SalesLine!.GrossAmount!.AmountSign = "flip";

        var problems = SourceMapValidator.Validate(map, MergedPolicy());

        Assert.Contains(problems, p => p.Code == "amount-sign-invalid");
    }

    [Fact]
    public void Release2_unknown_sales_change_strategy_is_rejected()
    {
        var map = LoadSalesExampleMerged();
        map.SalesInvoice!.Change!.Strategy = "cdc";

        var problems = SourceMapValidator.Validate(map, MergedPolicy());

        Assert.Contains(problems, p => p.Code == "change-strategy-invalid");
    }

    // ---- validation addition 4: sales line linkage ----

    [Fact]
    public void Release2_salesLine_without_documentKey_is_rejected()
    {
        var map = LoadSalesExampleMerged();
        map.SalesLine!.DocumentKey = null;

        var problems = SourceMapValidator.Validate(map, MergedPolicy());

        Assert.Contains(problems, p => p.Code == "document-key-missing");
    }

    [Fact]
    public void Release2_salesLine_documentKey_arity_must_match_the_headers()
    {
        var map = LoadSalesExampleMerged();
        map.SalesInvoice!.Key = new SourceMapField
        {
            Columns = ["SimDocYear", "SimDocId"],
            Status = "candidate",
        };
        map.SalesInvoice.PageColumn = new SourceMapField { Column = "SimRowGuid", Status = "candidate" };

        var problems = SourceMapValidator.Validate(map, MergedPolicy());

        Assert.Contains(problems, p => p.Code == "document-key-mismatch");
    }

    [Fact]
    public void Release2_salesLine_documentKey_with_matching_composite_arity_passes()
    {
        var map = LoadSalesExampleMerged();
        foreach (var header in new[] { map.SalesInvoice!, map.SalesReturn! })
        {
            header.Key = new SourceMapField { Columns = ["SimDocYear", "SimDocId"], Status = "candidate" };
            header.PageColumn = new SourceMapField { Column = "SimRowGuid", Status = "candidate" };
        }

        map.SalesLine!.DocumentKey = new SourceMapField
        {
            Columns = ["SimDocYear", "SimDocId"],
            Status = "candidate",
        };
        map.SalesReturnLine!.DocumentKey = new SourceMapField
        {
            Columns = ["SimDocYear", "SimDocId"],
            Status = "candidate",
        };

        var problems = SourceMapValidator.Validate(map, MergedPolicy());

        Assert.DoesNotContain(problems, p => p.Code == "document-key-mismatch");
    }

    [Fact]
    public void Release2_sales_headers_on_the_same_object_without_filters_are_ambiguous()
    {
        var map = LoadSalesExampleMerged();
        map.SalesReturn!.Object = map.SalesInvoice!.Object;
        map.SalesInvoice.Filter.Clear();
        map.SalesReturn.Filter.Clear();

        var problems = SourceMapValidator.Validate(map, MergedPolicy());

        Assert.Contains(problems, p => p.Code == "line-linkage-ambiguous");
    }

    // ---- validation addition 5: multiply on salesLine.grossAmount ----

    [Fact]
    public void Release2_multiply_is_allowed_on_salesLine_grossAmount_only()
    {
        var map = LoadSalesExampleMerged();
        map.SalesLine!.GrossAmount!.Multiply = ["SimQty", "SimPrice"];
        map.SalesLine.GrossAmount.Column = null;

        Assert.DoesNotContain(SourceMapValidator.Validate(map, MergedPolicy()), p => p.Code == "multiply-not-allowed");

        map.ReceivableDocument!.Amount = new SourceMapAmountField
        {
            Multiply = ["SimNet", "SimRate"],
            AmountSign = "asIs",
            Status = "candidate",
        };

        Assert.Contains(SourceMapValidator.Validate(map, MergedPolicy()), p => p.Code == "multiply-not-allowed");
    }

    [Fact]
    public void Release2_multiply_with_one_factor_is_invalid()
    {
        var map = LoadSalesExampleMerged();
        map.SalesLine!.GrossAmount!.Multiply = ["SimQty"];
        map.SalesLine.GrossAmount.Column = null;

        var problems = SourceMapValidator.Validate(map, MergedPolicy());

        Assert.Contains(problems, p => p.Code == "multiply-invalid");
    }

    // ---- validation addition 6: composite keys and idWatermark headers ----

    [Fact]
    public void Release2_composite_sales_key_without_pageColumn_is_rejected()
    {
        var map = LoadSalesExampleMerged();
        map.SalesInvoice!.Key = new SourceMapField
        {
            Columns = ["SimDocYear", "SimDocKind", "SimDocId"],
            Status = "candidate",
        };
        map.SalesInvoice.PageColumn = null;

        var problems = SourceMapValidator.Validate(map, MergedPolicy());

        Assert.Contains(problems, p => p.Code == "page-column-missing");
    }

    [Fact]
    public void Release2_idWatermark_header_with_composite_key_needs_change_column()
    {
        var map = LoadSalesExampleMerged();
        map.SalesInvoice!.Key = new SourceMapField
        {
            Columns = ["SimDocYear", "SimDocId"],
            Status = "candidate",
        };
        map.SalesInvoice.PageColumn = new SourceMapField { Column = "SimRowGuid", Status = "candidate" };
        map.SalesInvoice.DocumentKey = null; // arity of the line link checked separately
        map.SalesInvoice.Change!.Strategy = "idWatermark";
        map.SalesInvoice.Change.Column = null;

        var problems = SourceMapValidator.Validate(map, MergedPolicy());

        Assert.Contains(problems, p => p.Code == "change-column-missing");
    }

    [Fact]
    public void Release2_pageColumn_with_a_column_list_is_rejected()
    {
        var map = LoadSalesExampleMerged();
        map.Pharmacy!.PageColumn = new SourceMapField
        {
            Columns = ["SimRowGuid", "SimExtra"],
            Status = "candidate",
        };

        var problems = SourceMapValidator.Validate(map, MergedPolicy());

        Assert.Contains(problems, p => p.Code == "columns-not-allowed");
    }

    // ---- validation addition 7: productMaster.shared ----

    [Fact]
    public void Release2_productMaster_shared_missing_with_verified_status_is_rejected()
    {
        var map = LoadSalesExampleMerged();
        map.ProductMaster!.Status = "confirmed";
        map.ProductMaster.Shared = null;

        var problems = SourceMapValidator.Validate(map, MergedPolicy());

        Assert.Contains(problems, p => p.Code == "product-master-shared-missing");
    }

    [Fact]
    public void Release2_productMaster_unknown_status_without_shared_is_accepted()
    {
        var map = LoadSalesExampleMerged();
        map.ProductMaster!.Status = "unknown";
        map.ProductMaster.Shared = null;

        Assert.DoesNotContain(SourceMapValidator.Validate(map, MergedPolicy()),
            p => p.Code == "product-master-shared-missing");
    }

    [Fact]
    public void Release2_productMaster_shared_false_with_verified_status_is_accepted()
    {
        var map = LoadSalesExampleMerged();
        map.ProductMaster!.Status = "corrected";
        map.ProductMaster.Shared = false;

        Assert.DoesNotContain(SourceMapValidator.Validate(map, MergedPolicy()),
            p => p.Code == "product-master-shared-missing");
    }

    [Fact]
    public void Release2_missing_productMaster_is_accepted()
    {
        var map = LoadSalesExampleMerged();
        map.ProductMaster!.Status = null;
        map.ProductMaster.Shared = null;

        // The item object exists (the example declares it) but carries no status: accepted, unusable.
        Assert.DoesNotContain(SourceMapValidator.Validate(map, MergedPolicy()),
            p => p.Code == "product-master-shared-missing");
    }

    // ---- validation addition 8: salesDiscountBasis ----

    [Fact]
    public void Release2_salesDiscountBasis_with_invalid_value_is_rejected()
    {
        var map = LoadSalesExampleMerged();
        map.SalesDiscountBasis!.Value = "documentOnly";

        var problems = SourceMapValidator.Validate(map, MergedPolicy());

        Assert.Contains(problems, p => p.Code == "sales-discount-basis-invalid");
    }

    [Fact]
    public void Release2_salesDiscountBasis_with_invalid_status_is_rejected()
    {
        var map = LoadSalesExampleMerged();
        map.SalesDiscountBasis!.Status = "verified";

        var problems = SourceMapValidator.Validate(map, MergedPolicy());

        Assert.Contains(problems, p => p.Code == "sales-discount-basis-invalid");
    }

    [Fact]
    public void Release2_salesDiscountBasis_with_line_value_is_valid()
    {
        var map = LoadSalesExampleMerged();
        map.SalesDiscountBasis!.Value = "line";

        Assert.DoesNotContain(SourceMapValidator.Validate(map, MergedPolicy()),
            p => p.Code == "sales-discount-basis-invalid");
    }

    [Fact]
    public void Release2_missing_salesDiscountBasis_is_accepted_for_loading()
    {
        var map = LoadExample(); // the purchase example carries no salesDiscountBasis

        Assert.Null(map.SalesDiscountBasis);
        Assert.Empty(SourceMapValidator.Validate(map, ExamplePolicy()));
    }

    [Fact]
    public void Release2_candidate_salesDiscountBasis_is_valid_but_unusable_in_production()
    {
        var map = LoadSalesExampleMerged();

        Assert.Empty(SourceMapValidator.Validate(map, MergedPolicy()));
        Assert.True(SourceMap.IsStatusUsable(map.SalesDiscountBasis!.Status, isProduction: false));
        Assert.False(SourceMap.IsStatusUsable(map.SalesDiscountBasis.Status, isProduction: true));
    }

    // ---- unknown/null fields are accepted, never errors ----

    [Fact]
    public void Release2_unknown_and_null_sales_fields_are_accepted()
    {
        var map = LoadSalesExampleMerged();

        // The committed example carries a mapped candidate docDiscount on both headers (T071: the
        // map's own lineAndDocument basis needs it, so the simulator flows can pass in demo), and
        // still carries null-column unknown items plus a mapped column with an explicit unknown
        // status (unusable, still accepted).
        Assert.Equal("SimDocDisc", map.SalesInvoice!.DocDiscount!.Column);
        Assert.Equal("candidate", map.SalesInvoice.DocDiscount.Status);
        Assert.Equal("SimDocDisc", map.SalesReturn!.DocDiscount!.Column);
        Assert.Equal("candidate", map.SalesReturn.DocDiscount.Status);
        Assert.True(SourceMap.IsUsable(map.SalesInvoice.DocDiscount, isProduction: false));
        Assert.False(SourceMap.IsUsable(map.SalesInvoice.DocDiscount, isProduction: true));
        Assert.Equal("SimDueDate", map.ReceivableCheque!.DueDate!.Column);
        Assert.Equal("unknown", map.ReceivableCheque.DueDate.Status);
        Assert.False(SourceMap.IsUsable(map.ReceivableCheque.DueDate, isProduction: false));
        Assert.Null(map.Pharmacy!.Active!.Column);

        Assert.Empty(SourceMapValidator.Validate(map, MergedPolicy()));
    }

    [Fact]
    public void Release2_candidate_entities_map_in_demo_but_not_in_production()
    {
        var map = LoadSalesExampleMerged();

        var demo = new SalesMapping(map, isProduction: false);
        Assert.NotNull(demo.Pharmacy);
        Assert.NotNull(demo.SalesRepresentative);
        Assert.NotNull(demo.SalesInvoice);
        Assert.NotNull(demo.SalesReturn);
        Assert.NotNull(demo.SalesLine);
        Assert.NotNull(demo.ReceivableDocument);
        Assert.NotNull(demo.ReceivableCheque);
        Assert.True(demo.IsSalesDiscountBasisUsable);

        var production = new SalesMapping(map, isProduction: true);
        Assert.Null(production.Pharmacy);
        Assert.Null(production.SalesRepresentative);
        Assert.Null(production.SalesInvoice);
        Assert.Null(production.SalesReturn);
        Assert.Null(production.SalesLine);
        Assert.Null(production.ReceivableDocument);
        Assert.Null(production.ReceivableCheque);
        Assert.False(production.IsSalesDiscountBasisUsable);
    }

    // ---- spec 011 (T007): shared return-line object, linkage arity, multiply, customerTypes ----

    private static SourceMapEntity ReturnLineEntity()
    {
        return new SourceMapEntity
        {
            Object = "dbo.SimInvDocItem",
            Kind = "table",
            HostFiltered = false,
            Status = "candidate",
            Key = new SourceMapField { Column = "SimLineId", Status = "candidate" },
            DocumentKey = new SourceMapField
            {
                Columns = ["SimDocYear", "SimDocNo", "SimDocSerial"],
                Status = "candidate",
            },
            ProductKey = new SourceMapField { Column = "SimProductId", Status = "candidate" },
            Quantity = new SourceMapField { Column = "SimQuantity", Status = "candidate" },
            GrossAmount = new SourceMapAmountField
            {
                Multiply = ["SimQuantity", "SimPrice"],
                AmountSign = "abs",
                Status = "candidate",
            },
            LineDiscount = new SourceMapField { Column = "SimLineDiscount", Status = "candidate" },
            Change = new SourceMapChange { Strategy = "full" },
        };
    }

    [Fact]
    public void Addition_salesReturnLine_may_share_the_purchaseLine_object_and_needs_no_line_filter()
    {
        var map = LoadSalesExampleMerged();
        map.SalesReturnLine = ReturnLineEntity();

        Assert.Empty(SourceMapValidator.Validate(map, MergedPolicy()));
        Assert.Equal(map.PurchaseLine!.Object, map.SalesReturnLine.Object, StringComparer.OrdinalIgnoreCase);
        Assert.Empty(map.SalesReturnLine.Filter);
    }

    [Fact]
    public void Addition_salesReturnLine_documentKey_is_required_and_matches_only_salesReturn_key_arity()
    {
        var missing = LoadSalesExampleMerged();
        missing.SalesReturnLine = ReturnLineEntity();
        missing.SalesReturnLine.DocumentKey = null;
        Assert.Contains(SourceMapValidator.Validate(missing, MergedPolicy()), p => p.Code == "document-key-missing");

        var mismatch = LoadSalesExampleMerged();
        mismatch.SalesReturnLine = ReturnLineEntity();
        mismatch.SalesReturn!.Key = new SourceMapField { Columns = ["SimDocYear", "SimDocNo"], Status = "candidate" };
        mismatch.SalesReturn.PageColumn = new SourceMapField { Column = "SimRowGuid", Status = "candidate" };
        Assert.Contains(SourceMapValidator.Validate(mismatch, MergedPolicy()), p => p.Code == "document-key-mismatch");
    }

    [Fact]
    public void Addition_salesLine_documentKey_arity_matches_only_salesInvoice_key()
    {
        var map = LoadSalesExampleMerged();
        // salesLine and salesInvoice keep the 3-column key; salesReturn (with its return line)
        // changes to 2 columns and must not affect the salesLine linkage check.
        map.SalesReturn!.Key = new SourceMapField { Columns = ["SimDocYear", "SimDocNo"], Status = "candidate" };
        map.SalesReturn.PageColumn = new SourceMapField { Column = "SimRowGuid", Status = "candidate" };
        map.SalesReturnLine!.DocumentKey = new SourceMapField { Columns = ["SimDocYear", "SimDocNo"], Status = "candidate" };

        Assert.DoesNotContain(SourceMapValidator.Validate(map, MergedPolicy()), p => p.Code == "document-key-mismatch");
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(3, true)]
    public void Addition_salesReturnLine_requires_exactly_two_multiply_columns(int? count, bool expectProblem)
    {
        var map = LoadSalesExampleMerged();
        map.SalesReturnLine = ReturnLineEntity();
        if (count is null)
        {
            map.SalesReturnLine.GrossAmount = new SourceMapAmountField
            {
                Column = "SimLineAmount",
                AmountSign = "abs",
                Status = "candidate",
            };
        }
        else
        {
            map.SalesReturnLine.GrossAmount!.Multiply = Enumerable.Range(0, count.Value).Select(i => "SimCol" + i).ToList();
        }

        var problems = SourceMapValidator.Validate(map, MergedPolicy());
        Assert.Equal(expectProblem, problems.Any(p => p.Code == "multiply-invalid"));
    }

    [Fact]
    public void Addition_multiply_is_allowed_only_on_line_grossAmounts()
    {
        var map = LoadSalesExampleMerged();
        map.SalesReturnLine = ReturnLineEntity();
        Assert.DoesNotContain(SourceMapValidator.Validate(map, MergedPolicy()), p => p.Code == "multiply-not-allowed");

        map.SalesInvoice!.Tax = new SourceMapAmountField
        {
            Multiply = ["SimA", "SimB"],
            AmountSign = "asIs",
            Status = "candidate",
        };
        Assert.Contains(SourceMapValidator.Validate(map, MergedPolicy()), p => p.Code == "multiply-not-allowed");
    }

    [Fact]
    public void Addition_customerTypes_shape_status_and_values_are_validated()
    {
        var badShape = LoadExample();
        badShape.CustomerTypes = new SourceMapCustomerTypes { Status = "candidate", ShapeInvalid = true };
        Assert.Contains(SourceMapValidator.Validate(badShape, ExamplePolicy()), p => p.Code == "customer-types-invalid");

        var badStatus = LoadExample();
        badStatus.CustomerTypes = new SourceMapCustomerTypes { Status = "verified", ShapeInvalid = false };
        badStatus.CustomerTypes.PharmacyValues.Add("SimKindPharmacy");
        Assert.Contains(SourceMapValidator.Validate(badStatus, ExamplePolicy()), p => p.Code == "customer-types-invalid");

        var confirmedEmpty = LoadExample();
        confirmedEmpty.CustomerTypes = new SourceMapCustomerTypes { Status = "confirmed", ShapeInvalid = false };
        Assert.Contains(SourceMapValidator.Validate(confirmedEmpty, ExamplePolicy()), p => p.Code == "customer-types-invalid");

        var candidateEmpty = LoadExample();
        candidateEmpty.CustomerTypes = new SourceMapCustomerTypes { Status = "candidate", ShapeInvalid = false };
        Assert.Empty(SourceMapValidator.Validate(candidateEmpty, ExamplePolicy()));

        var valid = LoadExample();
        valid.CustomerTypes = new SourceMapCustomerTypes { Status = "confirmed", ShapeInvalid = false };
        valid.CustomerTypes.PharmacyValues.Add("SimKindPharmacy");
        Assert.Empty(SourceMapValidator.Validate(valid, ExamplePolicy()));
    }

    [Fact]
    public void Addition_customerTypes_invalid_json_shape_is_rejected_by_the_loader_and_validator()
    {
        var root = JsonNode.Parse(File.ReadAllText(ExampleMapPath))!.AsObject();
        root["customerTypes"] = new JsonObject
        {
            ["pharmacyValues"] = "SimKindPharmacy",
            ["status"] = "candidate",
        };
        var result = SourceMap.Parse(root.ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        Assert.Contains(SourceMapValidator.Validate(result.Map, ExamplePolicy()), p => p.Code == "customer-types-invalid");
    }

    [Fact]
    public void Addition_production_warnings_name_salesReturnLine_logically()
    {
        var map = LoadSalesExampleMerged();
        map.SalesReturnLine = ReturnLineEntity();

        var warnings = SourceMapProductionGate.Warnings(map, isProduction: true);

        Assert.Contains(warnings, w => w.Contains("salesReturnLine", StringComparison.Ordinal));
        Assert.DoesNotContain(warnings, w => w.Contains("Sim", StringComparison.Ordinal));
    }

    [Fact]
    public void Addition_old_maps_load_and_validate_without_the_new_items()
    {
        var purchase = LoadExample();
        Assert.Null(purchase.SalesReturnLine);
        Assert.Null(purchase.CustomerTypes);
        Assert.Empty(SourceMapValidator.Validate(purchase, ExamplePolicy()));

        // The committed example now carries the 011 items; strip them to check the old shape.
        var purchaseJson = JsonNode.Parse(File.ReadAllText(ExampleMapPath))!.AsObject();
        var sales = JsonNode.Parse(File.ReadAllText(SalesExampleMapPath))!.AsObject();
        var salesEntities = sales["entities"]!.AsObject();
        salesEntities.Remove("salesReturnLine");
        foreach (var header in new[] { "salesInvoice", "salesReturn" })
        {
            salesEntities[header]!.AsObject().Remove("tax");
        }

        salesEntities["pharmacy"]!.AsObject().Remove("type");
        salesEntities["pharmacy"]!.AsObject().Remove("pageColumn");
        salesEntities["salesRepresentative"]!.AsObject().Remove("pageColumn");
        sales.Remove("customerTypes");

        var entities = purchaseJson["entities"]!.AsObject();
        foreach (var (name, entity) in salesEntities)
        {
            entities[name] = entity!.DeepClone();
        }

        foreach (var top in new[] { "salesDiscountBasis", "productMaster" })
        {
            purchaseJson[top] = sales[top]!.DeepClone();
        }

        var merged = SourceMap.Parse(purchaseJson.ToJsonString()).Map!;
        Assert.Null(merged.SalesReturnLine);
        Assert.Null(merged.CustomerTypes);
        Assert.Empty(SourceMapValidator.Validate(merged, MergedPolicy()));
    }


    // ---- spec 011 T054: map scalar types (whole numbers stay long, decimals stay decimal) ----

    [Fact]
    public void Map_scalars_keep_whole_numbers_as_long_decimals_as_decimal_and_text_as_string()
    {
        var root = JsonNode.Parse(File.ReadAllText(ExampleMapPath))!.AsObject();
        var filter = root["entities"]!["purchaseInvoice"]!["filter"]![0]!;

        filter["value"] = JsonNode.Parse("0");
        var zero = SourceMap.Parse(root.ToJsonString());
        Assert.True(zero.IsValid, string.Join("; ", zero.Problems.Select(p => p.Code)));
        Assert.IsType<long>(zero.Map!.PurchaseInvoice!.Filter[0].Value);
        Assert.Equal(0L, zero.Map.PurchaseInvoice.Filter[0].Value);

        filter["value"] = JsonNode.Parse("1.5");
        var fraction = SourceMap.Parse(root.ToJsonString());
        Assert.True(fraction.IsValid, string.Join("; ", fraction.Problems.Select(p => p.Code)));
        Assert.IsType<decimal>(fraction.Map!.PurchaseInvoice!.Filter[0].Value);
        Assert.Equal(1.5m, fraction.Map.PurchaseInvoice.Filter[0].Value);

        filter["value"] = JsonValue.Create("SimTextValue");
        var text = SourceMap.Parse(root.ToJsonString());
        Assert.True(text.IsValid, string.Join("; ", text.Problems.Select(p => p.Code)));
        Assert.IsType<string>(text.Map!.PurchaseInvoice!.Filter[0].Value);
        Assert.Equal("SimTextValue", text.Map.PurchaseInvoice.Filter[0].Value);

        root["entities"]!["purchaseInvoice"]!["cancelled"]!["value"] = JsonNode.Parse("0");
        var cancelled = SourceMap.Parse(root.ToJsonString());
        Assert.True(cancelled.IsValid, string.Join("; ", cancelled.Problems.Select(p => p.Code)));
        Assert.IsType<long>(cancelled.Map!.PurchaseInvoice!.Cancelled!.Value);
        Assert.Equal(0L, cancelled.Map.PurchaseInvoice.Cancelled.Value);
    }

    [Fact]
    public void A_whole_number_map_filter_reaches_the_built_select_parameter_as_a_long()
    {
        var map = LoadSalesExampleMerged();
        var source = new SalesMapping(map, isProduction: false).SalesReturn!;
        var filter = source.Filters.Single(f => f.Op == MabnaFilterOp.Ne);
        Assert.IsType<long>(filter.Value);
        Assert.Equal(0L, filter.Value);

        var command = MabnaSqlBuilder.Build(
            new MabnaObjectName("dbo", "SimInvDoc"),
            new MabnaQuery(source.Object, source.Columns, source.Filters),
            maxRows: 1000);

        Assert.Contains(command.Parameters, p => p.Value is long value && value == 0L);
        Assert.DoesNotContain(command.Parameters, p => p.Value is decimal);
    }
}
