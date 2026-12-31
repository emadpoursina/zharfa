namespace Zharfa.Api.Tests.Sync;

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Zharfa.Api.Mabna.Sync;
using Zharfa.Api.Purchasing;

/// <summary>
/// Spec 011 US5 (T027): a NULL-price sales-invoice line is stored with its quantity, a zero gross
/// amount and <c>price_was_null</c>; a later non-null price resets the flag, the retired line VAT
/// stays NULL, the zero line contributes zero to the totals and the fingerprint/upsert agree so a
/// full and an incremental read converge to the same copy. Pure tests over the row mapper,
/// upsert/fingerprint SQL and the independent totals calculator (no database).
/// </summary>
public class SalesNullPriceSyncTests
{
    private static readonly string Runner =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "SyncRunner.cs"));

    private static readonly string Migration =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "migrations", "0015_sales_returns_and_tax.sql"));

    private static string Normalize(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private static string SqlConstBody(string name)
    {
        var declaration = $"private const string {name} = \"\"\"";
        var start = Runner.IndexOf(declaration, StringComparison.Ordinal);
        Assert.True(start >= 0, $"{name} is not declared in SyncRunner.cs");
        var bodyStart = start + declaration.Length;
        var end = Runner.IndexOf("\"\"\";", bodyStart, StringComparison.Ordinal);
        Assert.True(end >= 0, $"{name} body is not closed");
        return Runner[bodyStart..end];
    }

    private static SalesMapping ExampleMapping(Action<JsonObject>? edit = null)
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

        foreach (var top in new[] { "salesDiscountBasis", "productMaster", "customerTypes" })
        {
            purchase[top] = sales[top]!.DeepClone();
        }

        edit?.Invoke(purchase);
        var result = SourceMap.Parse(purchase.ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        return new SalesMapping(result.Map!, isProduction: false);
    }

    private static SourceRow LineRow(object? amount) => SourceRow.Create(
        ["SimDocYear", "SimDocNo", "SimDocSerial", "SimItemId", "SimProductId", "SimQty", "SimLineAmount", "SimDisc"],
        [(short)1405, 501, 1, 312, 501, 4m, amount, 0m]);

    [Fact]
    public void A_null_price_line_maps_to_quantity_zero_amount_and_the_flag_and_a_price_resets_it()
    {
        var mapper = new SalesRowMapper(ExampleMapping());

        var nullPrice = mapper.MapLine(LineRow(null));
        Assert.Null(nullPrice.RejectReason);
        Assert.Equal(4m, nullPrice.Record!.Quantity);
        Assert.Equal(0m, nullPrice.Record.GrossAmount);
        Assert.True(nullPrice.Record.PriceWasNull);

        var priced = mapper.MapLine(LineRow(750000m));
        Assert.Null(priced.RejectReason);
        Assert.Equal(750000m, priced.Record!.GrossAmount);
        Assert.False(priced.Record.PriceWasNull);
    }

    [Fact]
    public void The_sales_line_upsert_writes_price_was_null_on_insert_and_resets_it_on_a_later_price()
    {
        var upsert = Normalize(SqlConstBody("UpsertSalesLineSql"));

        Assert.Contains("(document_id, source_key, product_source_key, quantity, gross_amount, line_discount, vat_amount, price_was_null)", upsert);
        Assert.Contains("SELECT d::bigint, k, pk, q::numeric, g::numeric, ld::numeric, NULL::numeric, pwn::boolean", upsert);
        Assert.Contains("@priceWasNulls::text[]", upsert);
        Assert.Contains("AS x(d, k, pk, q, g, ld, pwn)", upsert);
        Assert.Contains("gross_amount = EXCLUDED.gross_amount", upsert);
        Assert.Contains("price_was_null = EXCLUDED.price_was_null", upsert);
        Assert.Contains("mabna.sales_line.vat_amount, mabna.sales_line.price_was_null)", upsert);
        Assert.Contains("EXCLUDED.line_discount, NULL::numeric, EXCLUDED.price_was_null)", upsert);

        var method = Runner[
            Runner.IndexOf("private static async Task<(int Inserted, int Updated)> UpsertSalesLinesAsync(", StringComparison.Ordinal)
            ..Runner.IndexOf("private static async Task<int> DeleteRejectedSalesLinesAsync(", StringComparison.Ordinal)];
        Assert.Contains("cmd.Parameters.AddWithValue(\"priceWasNulls\", rows.Select(r => r.PriceWasNull ? \"true\" : \"false\").ToArray());", method);
        Assert.DoesNotContain("\"vats\"", method, StringComparison.Ordinal);
    }

    [Fact]
    public void A_null_price_line_contributes_zero_to_the_recomputed_totals_and_discount_allocation()
    {
        var documents = new List<SalesDocumentRecord>
        {
            new("I1", "invoice", "1001", "P1", null, new DateOnly(2025, 7, 1), 1404, 1, 1, false, 100m, 0m),
        };
        var lines = new List<SalesLineRecord>
        {
            new("I1", "L1", "P1", 2m, 1000m, 0m, null, false),
            new("I1", "L2", "P1", 4m, 0m, 0m, null, PriceWasNull: true),
        };

        var totals = SalesSourceTotalsCalculator.Compute(
            documents, lines, 1404, 1, null, null, SalesDiscountBasis.LineAndDocument, vatMapped: true);

        Assert.Equal(1000m, totals.Gross + totals.Discounts); // the zero line adds nothing before discounts
        Assert.Equal(100m, totals.Discounts);                  // all of the document discount stays on L1
        Assert.Equal(900m, totals.Gross);
        Assert.Equal(900m, totals.Net);
        Assert.Equal(900m, totals.WithTax);
    }

    [Fact]
    public void The_fingerprint_hashes_price_was_null_and_drops_the_retired_line_vat()
    {
        Assert.Contains("l.price_was_null::text", Migration, StringComparison.Ordinal);
        var salesLineBranch = Branch("sales_line");
        Assert.Contains("l.price_was_null::text", salesLineBranch, StringComparison.Ordinal);
        Assert.DoesNotContain("vat_amount", salesLineBranch, StringComparison.OrdinalIgnoreCase);
        // The upsert stores the same flagged row the fingerprint hashes, so full and incremental
        // copies agree once every changed line is read (the flag change is part of the update predicate).
        var upsert = Normalize(SqlConstBody("UpsertSalesLineSql"));
        Assert.Contains("mabna.sales_line.price_was_null", upsert);
    }

    private static string Branch(string table)
    {
        var fingerprintStart = Migration.IndexOf("CREATE OR REPLACE FUNCTION mabna.fn_sync_fingerprint(", StringComparison.Ordinal);
        Assert.True(fingerprintStart >= 0);
        var fingerprint = Migration[fingerprintStart..];
        var marker = $"'{table}'::text";
        var start = fingerprint.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"fingerprint branch {table} is missing");
        var next = fingerprint.IndexOf("UNION ALL", start, StringComparison.Ordinal);
        return Normalize(next > start ? fingerprint[start..next] : fingerprint[start..]);
    }
}
