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
}
