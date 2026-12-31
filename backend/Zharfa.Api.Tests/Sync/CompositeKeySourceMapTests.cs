namespace Zharfa.Api.Tests.Sync;

using System.Text.Json.Nodes;
using Zharfa.Api.Mabna;
using Zharfa.Api.Mabna.Sync;

/// <summary>
/// Composite keys (<c>key.columns</c>, <c>documentKey.columns</c>), the keyset <c>pageColumn</c> and the
/// computed line amount (<c>grossAmount.multiply</c>). Real Mabna headers are keyed by three columns and
/// lines carry no amount column; these tests use made-up names on top of the committed example map.
/// </summary>
public class CompositeKeySourceMapTests
{
    private static readonly string ExampleMapPath =
        Path.Combine(AppContext.BaseDirectory, "example", "purchase-source-map.example.json");

    private static readonly string ExampleAllowlistPath =
        Path.Combine(AppContext.BaseDirectory, "example", "purchase-allowlist.example.txt");

    private static MabnaObjectPolicy ExamplePolicy() =>
        new(MabnaObjectPolicy.LoadEntries(new MabnaSourceOptions { AllowlistFile = ExampleAllowlistPath }));

    private static JsonObject ExampleJson() => JsonNode.Parse(File.ReadAllText(ExampleMapPath))!.AsObject();

    private static JsonObject Entity(JsonObject root, string name) => root["entities"]![name]!.AsObject();

    private static JsonObject Columns(params string[] columns) => new()
    {
        ["columns"] = new JsonArray(columns.Select(c => (JsonNode)JsonValue.Create(c)!).ToArray()),
        ["status"] = "candidate",
    };

    private static JsonObject Column(string column) => new() { ["column"] = column, ["status"] = "candidate" };

    /// <summary>The example map with composite header and line keys, rowguid paging and Qty × Price gross.</summary>
    private static JsonObject CompositeJson()
    {
        var root = ExampleJson();
        foreach (var header in new[] { "purchaseInvoice", "purchaseReturn" })
        {
            var entity = Entity(root, header);
            entity["key"] = Columns("SimYear", "SimStore", "SimSerial");
            entity["pageColumn"] = Column("rowguid");
            entity["change"] = new JsonObject { ["strategy"] = "full" };
        }

        var line = Entity(root, "purchaseLine");
        line["key"] = Columns("SimYear", "SimStore", "SimSerial", "PrdID", "SimBatch");
        line["documentKey"] = Columns("SimYear", "SimStore", "SimSerial");
        line["pageColumn"] = Column("rowguid");
        line["grossAmount"] = new JsonObject
        {
            ["multiply"] = new JsonArray("SimQuantity", "SimPrice"),
            ["amountSign"] = "asIs",
            ["status"] = "candidate",
        };
        return root;
    }

    private static SourceMap Load(JsonObject root)
    {
        var result = SourceMap.Parse(root.ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        return result.Map!;
    }

    private static IReadOnlyList<SourceMapProblem> Validate(JsonObject root) =>
        SourceMapValidator.Validate(Load(root), ExamplePolicy());

    private static SourceRow Row(params (string Column, object? Value)[] values) =>
        SourceRow.Create(values.Select(v => v.Column).ToList(), values.Select(v => v.Value).ToList());

    private static SourceRow LineRow(object? year, object? quantity, object? price, object? batch = null) =>
        Row(
            ("SimYear", year),
            ("SimStore", (short)31),
            ("SimSerial", 1250),
            ("PrdID", 77),
            ("SimBatch", batch ?? "B-1        "),
            ("rowguid", Guid.NewGuid()),
            ("SimQuantity", quantity),
            ("SimPrice", price),
            ("Disc", 0m),
            ("Vat", 0m));

    [Fact]
    public void Composite_key_columns_and_multiply_are_parsed()
    {
        var map = Load(CompositeJson());

        Assert.Equal(new[] { "SimYear", "SimStore", "SimSerial" }, map.PurchaseInvoice!.Key!.ColumnList);
        Assert.Equal("rowguid", map.PurchaseInvoice.PageColumn!.Column);
        Assert.Equal(new[] { "SimQuantity", "SimPrice" }, map.PurchaseLine!.GrossAmount!.ColumnList);
        Assert.True(SourceMap.IsUsable(map.PurchaseLine.GrossAmount, isProduction: false));
    }

    [Fact]
    public void A_valid_composite_map_has_no_problems()
    {
        Assert.Empty(Validate(CompositeJson()));
        Assert.Empty(SourceMapRequirements.Problems(Load(CompositeJson()), isProduction: false));
    }

    [Fact]
    public void Mapping_pages_by_the_page_column_and_reads_every_key_and_factor_column()
    {
        var mapping = new PurchaseMapping(Load(CompositeJson()), isProduction: false);

        Assert.Equal("rowguid", mapping.Invoice.Key);
        Assert.Equal(new[] { "SimYear", "SimStore", "SimSerial" }, mapping.Invoice.KeyColumns);
        Assert.Equal("rowguid", mapping.Line.Key);
        Assert.Equal(new[] { "SimYear", "SimStore", "SimSerial" }, mapping.Line.DocumentKey);
        foreach (var column in new[] { "SimYear", "SimStore", "SimSerial", "PrdID", "SimBatch", "rowguid", "SimQuantity", "SimPrice" })
        {
            Assert.Contains(column, mapping.Line.Columns);
        }
    }

    [Fact]
    public void Single_column_key_still_pages_by_the_key()
    {
        var mapping = new PurchaseMapping(Load(ExampleJson()), isProduction: false);

        Assert.Equal("DocID", mapping.Invoice.Key);
        Assert.Equal(new[] { "DocID" }, mapping.Invoice.KeyColumns);
        Assert.Equal(new[] { "SimLineAmount" }, mapping.Line.Gross);
    }

    [Fact]
    public void Composite_key_text_joins_the_parts_and_the_line_document_key_matches_the_header_key()
    {
        var mapper = new PurchaseRowMapper(new PurchaseMapping(Load(CompositeJson()), isProduction: false));
        var invoice = mapper.MapInvoice(Row(
            ("SimYear", (short)1404), ("SimStore", (short)31), ("SimSerial", 1250), ("rowguid", Guid.NewGuid()),
            ("SimDocNumber", "F-1"), ("VendorID", "V-1"), ("SimDocDate", "1404/05/10"), ("IsCanceled", 0)));
        var line = mapper.MapLine(LineRow((short)1404, 3m, 1500));

        Assert.Equal("1404|31|1250", invoice.Record!.SourceKey);
        Assert.Equal("1404|31|1250", line.Record!.DocumentSourceKey);
        Assert.Equal("1404|31|1250|77|B-1", line.Record.SourceKey);
    }

    [Fact]
    public void Same_serial_in_another_year_is_a_different_document()
    {
        var mapper = new PurchaseRowMapper(new PurchaseMapping(Load(CompositeJson()), isProduction: false));

        var a = mapper.MapLine(LineRow((short)1403, 1m, 10)).Record!;
        var b = mapper.MapLine(LineRow((short)1404, 1m, 10)).Record!;

        Assert.NotEqual(a.DocumentSourceKey, b.DocumentSourceKey);
    }

    [Fact]
    public void Gross_is_quantity_times_price()
    {
        var mapper = new PurchaseRowMapper(new PurchaseMapping(Load(CompositeJson()), isProduction: false));

        var line = mapper.MapLine(LineRow((short)1404, 2.5m, 1200)).Record!;

        Assert.Equal(3000m, line.GrossAmount);
        Assert.Equal(2.5m, line.Quantity);
    }

    [Fact]
    public void A_missing_factor_rejects_the_line_as_amount_invalid()
    {
        var mapper = new PurchaseRowMapper(new PurchaseMapping(Load(CompositeJson()), isProduction: false));

        var mapped = mapper.MapLine(LineRow((short)1404, 2m, null));

        Assert.Null(mapped.Record);
        Assert.Equal(PurchaseRowMapper.AmountInvalid, mapped.RejectReason);
    }

    [Fact]
    public void A_partial_composite_key_rejects_the_line()
    {
        var mapper = new PurchaseRowMapper(new PurchaseMapping(Load(CompositeJson()), isProduction: false));

        var mapped = mapper.MapLine(LineRow(null, 2m, 10));

        Assert.Null(mapped.Record);
        Assert.Equal(PurchaseRowMapper.KeyMissing, mapped.RejectReason);
    }

    [Fact]
    public void A_blank_composite_key_part_joins_as_empty_text()
    {
        var mapper = new PurchaseRowMapper(new PurchaseMapping(Load(CompositeJson()), isProduction: false));

        var mapped = mapper.MapLine(LineRow((short)1404, 2m, 10, batch: "          "));

        Assert.Null(mapped.RejectReason);
        Assert.Equal("1404|31|1250|77|", mapped.Record!.SourceKey);
    }

    [Fact]
    public void A_composite_key_blank_throughout_is_missing()
    {
        var row = Row(("A", "  "), ("B", ""));

        Assert.Null(PurchaseRowMapper.KeyOf(row, ["A", "B"]));
    }

    [Fact]
    public void Composite_key_without_page_column_is_refused()
    {
        var root = CompositeJson();
        Entity(root, "purchaseInvoice").Remove("pageColumn");

        Assert.Contains(Validate(root), p => p.Code == "page-column-missing");
    }

    [Fact]
    public void Columns_on_a_non_key_field_are_refused()
    {
        var root = CompositeJson();
        Entity(root, "purchaseInvoice")["vendorKey"] = Columns("VendorID", "SimStore");

        Assert.Contains(Validate(root), p => p.Code == "columns-not-allowed");
    }

    [Fact]
    public void Multiply_outside_the_line_gross_amount_is_refused()
    {
        var root = CompositeJson();
        Entity(root, "purchaseInvoice")["grossAmount"] = new JsonObject
        {
            ["multiply"] = new JsonArray("SimQuantity", "SimPrice"),
            ["amountSign"] = "asIs",
            ["status"] = "candidate",
        };

        Assert.Contains(Validate(root), p => p.Code == "multiply-not-allowed");
    }

    [Fact]
    public void Multiply_with_one_factor_is_refused()
    {
        var root = CompositeJson();
        Entity(root, "purchaseLine")["grossAmount"]!["multiply"] = new JsonArray("SimQuantity");

        Assert.Contains(Validate(root), p => p.Code == "multiply-invalid");
    }

    [Fact]
    public void Invalid_identifier_in_a_column_list_is_refused()
    {
        var root = CompositeJson();
        Entity(root, "purchaseLine")["grossAmount"]!["multiply"] = new JsonArray("SimQuantity", "Price; DROP");

        Assert.Contains(Validate(root), p => p.Code == "column-invalid");
    }

    [Fact]
    public void Document_key_with_a_different_number_of_columns_than_the_header_key_is_refused()
    {
        var root = CompositeJson();
        Entity(root, "purchaseLine")["documentKey"] = Columns("SimYear", "SimSerial");

        Assert.Contains(Validate(root), p => p.Code == "document-key-mismatch");
    }

    [Fact]
    public void IdWatermark_with_a_composite_key_needs_a_change_column()
    {
        var root = CompositeJson();
        Entity(root, "purchaseInvoice")["change"] = new JsonObject { ["strategy"] = "idWatermark" };

        Assert.Contains(Validate(root), p => p.Code == "change-column-missing");
    }

    private static JsonObject NoneCancelledJson(JsonObject? extra = null)
    {
        var root = CompositeJson();
        foreach (var header in new[] { "purchaseInvoice", "purchaseReturn" })
        {
            var rule = new JsonObject { ["rule"] = "none", ["status"] = "confirmed" };
            foreach (var (k, v) in extra ?? new JsonObject())
            {
                rule[k] = v?.DeepClone();
            }

            Entity(root, header)["cancelled"] = rule;
        }

        return root;
    }

    [Fact]
    public void Verified_none_cancelled_rule_is_accepted_and_reads_no_cancel_column()
    {
        var map = Load(NoneCancelledJson());

        Assert.True(map.PurchaseInvoice!.Cancelled!.IsNone);
        Assert.Empty(Validate(NoneCancelledJson()));
        Assert.Empty(SourceMapRequirements.Problems(map, isProduction: false));

        var mapping = new PurchaseMapping(map, isProduction: false);
        Assert.Null(mapping.Invoice.CancelledColumn);
        Assert.DoesNotContain("IsCanceled", mapping.Invoice.Columns);
    }

    [Fact]
    public void None_cancelled_rule_stores_every_document_as_not_cancelled()
    {
        var mapper = new PurchaseRowMapper(new PurchaseMapping(Load(NoneCancelledJson()), isProduction: false));
        var invoice = mapper.MapInvoice(Row(
            ("SimYear", (short)1405), ("SimStore", (short)31), ("SimSerial", 7), ("rowguid", Guid.NewGuid()),
            ("SimDocNumber", "F-7"), ("VendorID", "V-1"), ("SimDocDate", "1405/08/10")));

        Assert.False(invoice.Record!.Cancelled);
    }

    [Fact]
    public void None_cancelled_rule_with_a_column_is_a_problem()
    {
        var map = Load(NoneCancelledJson(new JsonObject { ["column"] = "IsCanceled", ["value"] = 1 }));

        Assert.Contains(SourceMapRequirements.Problems(map, isProduction: false), p => p.Contains("rule=none"));
    }

    [Fact]
    public void Verified_zero_header_rule_is_still_refused_by_the_sync()
    {
        var root = CompositeJson();
        Entity(root, "purchaseInvoice")["cancelled"] = new JsonObject { ["rule"] = "zeroHeader", ["status"] = "confirmed" };

        Assert.Contains(SourceMapRequirements.Problems(Load(root), isProduction: false), p => p.Contains("purchaseInvoice.cancelled"));
    }

    [Fact]
    public void Candidate_composite_items_are_unusable_in_production()
    {
        var map = Load(CompositeJson());

        Assert.False(SourceMap.IsUsable(map.PurchaseInvoice!.Key, isProduction: true));
        Assert.NotEmpty(SourceMapRequirements.Problems(map, isProduction: true));
    }

    // ---- Phase 8 (spec 010, T013): composite sales keys, documentKey linkage, idWatermark headers ----

    private static readonly string SalesExampleMapPath =
        Path.Combine(AppContext.BaseDirectory, "example", "sales-source-map.example.json");

    private static readonly string SalesExampleAllowlistPath =
        Path.Combine(AppContext.BaseDirectory, "example", "sales-allowlist.example.txt");

    private static MabnaObjectPolicy MergedPolicy()
    {
        var entries = new List<string>();
        entries.AddRange(MabnaObjectPolicy.LoadEntries(new MabnaSourceOptions { AllowlistFile = ExampleAllowlistPath }));
        entries.AddRange(MabnaObjectPolicy.LoadEntries(new MabnaSourceOptions { AllowlistFile = SalesExampleAllowlistPath }));
        return new MabnaObjectPolicy(entries);
    }

    /// <summary>The purchase example merged with the committed sales example (a full Phase 8 map).</summary>
    private static JsonObject MergedSalesJson()
    {
        var purchase = ExampleJson();
        var sales = JsonNode.Parse(File.ReadAllText(SalesExampleMapPath))!.AsObject();
        var entities = purchase["entities"]!.AsObject();
        foreach (var (name, entity) in sales["entities"]!.AsObject())
        {
            entities[name] = entity!.DeepClone();
        }

        purchase["salesDiscountBasis"] = sales["salesDiscountBasis"]!.DeepClone();
        purchase["productMaster"] = sales["productMaster"]!.DeepClone();
        return purchase;
    }

    /// <summary>The merged map with composite sales header and line keys (SimRowGuid paging, multiply gross).</summary>
    private static JsonObject CompositeSalesJson()
    {
        var root = MergedSalesJson();
        foreach (var header in new[] { "salesInvoice", "salesReturn" })
        {
            var entity = Entity(root, header);
            entity["key"] = Columns("SimDocYear", "SimDocCenter", "SimDocId");
            entity["pageColumn"] = Column("SimRowGuid");
            entity["change"] = new JsonObject { ["strategy"] = "full" };
        }

        var line = Entity(root, "salesLine");
        line["key"] = Columns("SimDocYear", "SimDocCenter", "SimDocId", "SimItemId");
        line["documentKey"] = Columns("SimDocYear", "SimDocCenter", "SimDocId");
        line["pageColumn"] = Column("SimRowGuid");
        line["grossAmount"] = new JsonObject
        {
            ["multiply"] = new JsonArray("SimQty", "SimPrice"),
            ["amountSign"] = "abs",
            ["status"] = "candidate",
        };
        return root;
    }

    private static SourceMap LoadMerged(JsonObject root)
    {
        var result = SourceMap.Parse(root.ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        return result.Map!;
    }

    private static IReadOnlyList<SourceMapProblem> ValidateMerged(JsonObject root) =>
        SourceMapValidator.Validate(LoadMerged(root), MergedPolicy());

    [Fact]
    public void The_committed_sales_example_map_merges_without_problems()
    {
        Assert.Empty(ValidateMerged(MergedSalesJson()));
    }

    [Fact]
    public void Composite_sales_header_and_line_keys_with_matching_arity_validate()
    {
        Assert.Empty(ValidateMerged(CompositeSalesJson()));
    }

    [Fact]
    public void Composite_sales_keys_are_parsed_and_mapped_with_page_column_paging()
    {
        var map = LoadMerged(CompositeSalesJson());
        var mapping = new SalesMapping(map, isProduction: false);

        Assert.Equal(new[] { "SimDocYear", "SimDocCenter", "SimDocId" }, map.SalesInvoice!.Key!.ColumnList);
        Assert.Equal(new[] { "SimQty", "SimPrice" }, map.SalesLine!.GrossAmount!.ColumnList);
        Assert.Equal("SimRowGuid", mapping.SalesInvoice!.Key);
        Assert.Equal(new[] { "SimDocYear", "SimDocCenter", "SimDocId" }, mapping.SalesInvoice.KeyColumns);
        Assert.Equal(new[] { "SimDocYear", "SimDocCenter", "SimDocId" }, mapping.SalesLine!.DocumentKey);
        Assert.Equal(new[] { "SimQty", "SimPrice" }, mapping.SalesLine.Gross);
    }

    [Fact]
    public void Composite_sales_line_document_key_text_matches_the_header_key_text()
    {
        var mapping = new SalesMapping(LoadMerged(CompositeSalesJson()), isProduction: false);
        var row = SourceRow.Create(
            new List<string> { "SimDocYear", "SimDocCenter", "SimDocId", "SimItemId", "SimRowGuid", "SimQty", "SimPrice" },
            [(short)1404, (short)31, 1250, 88, Guid.NewGuid(), 3m, 1500]);

        Assert.Equal("1404|31|1250", PurchaseRowMapper.KeyOf(row, mapping.SalesLine!.DocumentKey));
        Assert.Equal("1404|31|1250|88", PurchaseRowMapper.KeyOf(row, mapping.SalesLine.KeyColumns));
    }

    [Fact]
    public void Sales_document_key_with_a_different_number_of_columns_than_the_headers_is_refused()
    {
        var root = CompositeSalesJson();
        Entity(root, "salesLine")["documentKey"] = Columns("SimDocYear", "SimDocId");

        Assert.Contains(ValidateMerged(root), p => p.Code == "document-key-mismatch");
    }

    [Fact]
    public void Sales_document_key_of_one_header_only_is_still_checked_against_that_header()
    {
        var root = MergedSalesJson();
        root["entities"]!.AsObject().Remove("salesReturn"); // single-header map: only salesInvoice is compared
        Entity(root, "salesInvoice")["key"] = Columns("SimDocYear", "SimDocId");
        Entity(root, "salesInvoice")["pageColumn"] = Column("SimRowGuid");

        Assert.Contains(ValidateMerged(root), p => p.Code == "document-key-mismatch");
    }

    [Fact]
    public void Composite_sales_key_without_page_column_is_refused()
    {
        var root = CompositeSalesJson();
        Entity(root, "salesInvoice").Remove("pageColumn");

        Assert.Contains(ValidateMerged(root), p => p.Code == "page-column-missing");
    }

    [Fact]
    public void IdWatermark_sales_header_with_a_composite_key_needs_a_change_column()
    {
        var root = CompositeSalesJson();
        Entity(root, "salesInvoice")["change"] = new JsonObject { ["strategy"] = "idWatermark" };

        Assert.Contains(ValidateMerged(root), p => p.Code == "change-column-missing");

        Entity(root, "salesInvoice")["change"] = new JsonObject { ["strategy"] = "idWatermark", ["column"] = "SimDocId" };
        Assert.DoesNotContain(ValidateMerged(root), p => p.Code == "change-column-missing");
    }

    [Fact]
    public void Sales_page_column_must_be_a_single_column()
    {
        var root = CompositeSalesJson();
        Entity(root, "salesLine")["pageColumn"] = Columns("SimRowGuid", "SimExtra");

        Assert.Contains(ValidateMerged(root), p => p.Code == "columns-not-allowed");
    }

    [Fact]
    public void Sales_multiply_is_valid_on_the_line_gross_amount_only()
    {
        var root = MergedSalesJson();
        Entity(root, "salesLine")["grossAmount"] = new JsonObject
        {
            ["multiply"] = new JsonArray("SimQty", "SimPrice"),
            ["amountSign"] = "abs",
            ["status"] = "candidate",
        };
        Assert.DoesNotContain(ValidateMerged(root), p => p.Code == "multiply-not-allowed");

        Entity(root, "receivableDocument")["amount"] = new JsonObject
        {
            ["multiply"] = new JsonArray("SimNet", "SimRate"),
            ["amountSign"] = "asIs",
            ["status"] = "candidate",
        };
        Assert.Contains(ValidateMerged(root), p => p.Code == "multiply-not-allowed");
    }

    // ---- spec 011: shared return-line object, independent linkage arity, pageColumn fallback ----

    [Fact]
    public void Sales_return_line_can_use_the_shared_inventory_line_object_with_its_own_composite_document_key()
    {
        var root = MergedSalesJson();
        var returnLine = new JsonObject
        {
            ["object"] = "dbo.SimInvDocItem",
            ["kind"] = "table",
            ["hostFiltered"] = false,
            ["status"] = "candidate",
            ["key"] = Column("SimLineId"),
            ["documentKey"] = Columns("SimDocYear", "SimDocNo", "SimDocSerial"),
            ["productKey"] = Column("SimProductId"),
            ["quantity"] = Column("SimQuantity"),
            ["grossAmount"] = new JsonObject
            {
                ["multiply"] = new JsonArray("SimQuantity", "SimPrice"),
                ["amountSign"] = "abs",
                ["status"] = "candidate",
            },
            ["lineDiscount"] = Column("SimLineDiscount"),
            ["change"] = new JsonObject { ["strategy"] = "full" },
        };
        root["entities"]!["salesReturnLine"] = returnLine;

        Assert.Empty(ValidateMerged(root));
        var map = LoadMerged(root);
        var mapping = new SalesMapping(map, isProduction: false);
        Assert.NotNull(map.PurchaseLine);
        Assert.NotNull(mapping.SalesReturnLine);
        Assert.Equal(map.PurchaseLine!.Object, mapping.SalesReturnLine!.Object, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(["SimQuantity", "SimPrice"], mapping.SalesReturnLine.Gross);
    }

    [Fact]
    public void Sales_return_line_document_key_must_match_salesReturn_key_not_salesInvoice_key()
    {
        var root = CompositeSalesJson();
        root["entities"]!["salesReturnLine"] = new JsonObject
        {
            ["object"] = "dbo.SimInvDocItem",
            ["kind"] = "table",
            ["hostFiltered"] = false,
            ["status"] = "candidate",
            ["key"] = Column("SimLineId"),
            ["documentKey"] = Columns("SimDocYear", "SimDocCenter", "SimDocId"),
            ["grossAmount"] = new JsonObject
            {
                ["multiply"] = new JsonArray("SimQuantity", "SimPrice"),
                ["amountSign"] = "abs",
                ["status"] = "candidate",
            },
            ["change"] = new JsonObject { ["strategy"] = "full" },
        };
        Assert.Empty(ValidateMerged(root));

        Entity(root, "salesReturnLine")["documentKey"] = Columns("SimDocYear", "SimDocId");
        Assert.Contains(ValidateMerged(root), p => p.Code == "document-key-mismatch");
    }

    [Fact]
    public void Single_column_key_page_column_is_optional_and_falls_back_to_the_key()
    {
        var root = PromoteAll(MergedSalesJson());
        Entity(root, "pharmacy")["pageColumn"] = new JsonObject
        {
            ["column"] = "SimPharmacyPage",
            ["status"] = "unknown",
        };
        // In production the unknown pageColumn is unusable, but a single-column key still pages by itself.
        var map = LoadMerged(root);
        var production = new SalesMapping(map, isProduction: true);
        Assert.NotNull(production.Pharmacy);
        Assert.Equal("SimPharmacyId", production.Pharmacy!.Key);
        Assert.Equal(["SimPharmacyId"], production.Pharmacy.KeyColumns);

        // A composite key with an unusable pageColumn is skipped instead.
        var composite = CompositeSalesJson();
        var promoted = PromoteAll(composite);
        Entity(promoted, "salesInvoice")["pageColumn"]!["status"] = "unknown";
        var compositeMap = LoadMerged(promoted);
        Assert.Null(new SalesMapping(compositeMap, isProduction: true).SalesInvoice);
    }

    private static JsonObject PromoteAll(JsonObject root)
    {
        void Walk(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject obj:
                    foreach (var (name, child) in obj)
                    {
                        if (name == "status" && child is JsonValue value &&
                            value.TryGetValue<string>(out var status) && status == "candidate")
                        {
                            obj[name] = "confirmed";
                        }
                        else
                        {
                            Walk(child);
                        }
                    }
                    break;
                case JsonArray array:
                    foreach (var item in array)
                    {
                        Walk(item);
                    }
                    break;
            }
        }

        Walk(root);
        return root;
    }


    // ---- spec 011 US4 (T022): master keys, optional pageColumn fallback, composite skip ----

    [Fact]
    public void Single_column_pharmacy_and_representative_keys_page_by_the_key_when_page_column_is_absent()
    {
        var root = PromoteAll(MergedSalesJson());
        Entity(root, "pharmacy").Remove("pageColumn");
        Entity(root, "salesRepresentative").Remove("pageColumn");

        var map = LoadMerged(root);
        var production = new SalesMapping(map, isProduction: true);

        Assert.NotNull(production.Pharmacy);
        Assert.Equal("SimPharmacyId", production.Pharmacy!.Key);
        Assert.Equal(["SimPharmacyId"], production.Pharmacy.KeyColumns);
        Assert.NotNull(production.SalesRepresentative);
        Assert.Equal("SimRepId", production.SalesRepresentative!.Key);
        Assert.Equal(["SimRepId"], production.SalesRepresentative.KeyColumns);
        Assert.Empty(SourceMapProductionGate.Warnings(map, isProduction: true));
    }

    [Fact]
    public void Composite_master_key_with_an_unusable_page_column_skips_the_entity_and_warns()
    {
        var root = PromoteAll(MergedSalesJson());
        var pharmacy = Entity(root, "pharmacy");
        pharmacy["key"] = Columns("SimPharmacyId", "SimCntr");
        pharmacy["pageColumn"]!["status"] = "candidate"; // unusable in production

        Assert.Empty(ValidateMerged(root)); // validator accepts a mapped pageColumn; only production skips
        var map = LoadMerged(root);
        Assert.Null(new SalesMapping(map, isProduction: true).Pharmacy);

        var warning = Assert.Single(SourceMapProductionGate.Warnings(map, isProduction: true));
        Assert.Contains("pharmacy.pageColumn", warning, StringComparison.Ordinal);
        Assert.DoesNotContain("Sim", warning, StringComparison.Ordinal);

        var demo = new SalesMapping(map, isProduction: false);
        Assert.NotNull(demo.Pharmacy);
        Assert.Equal("SimPharmacyPage", demo.Pharmacy!.Key);
    }

}
