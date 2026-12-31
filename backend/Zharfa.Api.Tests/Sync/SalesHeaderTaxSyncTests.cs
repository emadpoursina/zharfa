namespace Zharfa.Api.Tests.Sync;

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Zharfa.Api.Mabna.Sync;

/// <summary>
/// Spec 011 US2 (T016): header tax is stored on both sales document types from the mapped tax
/// column (mapped-null zero, unusable null, non-numeric/negative already reject), the retired
/// sales line VAT column is written NULL, and returns store no representative even under an old
/// map's representativeKey. Pure tests over the SyncRunner SQL/source and the row mapper.
/// </summary>
public class SalesHeaderTaxSyncTests
{
    private static readonly string Runner =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "SyncRunner.cs"));

    private static string Normalize(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private static string Slice(string source, string start, string end)
    {
        var from = source.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, $"missing source marker: {start}");
        var to = source.IndexOf(end, from + start.Length, StringComparison.Ordinal);
        Assert.True(to > from, $"missing source end marker: {end}");
        return source[from..to];
    }

    private static string SqlConstBody(string source, string name)
    {
        var declaration = $"private const string {name} = \"\"\"";
        var start = source.IndexOf(declaration, StringComparison.Ordinal);
        Assert.True(start >= 0, $"{name} is not declared in SyncRunner.cs");
        var bodyStart = start + declaration.Length;
        var end = source.IndexOf("\"\"\";", bodyStart, StringComparison.Ordinal);
        Assert.True(end >= 0, $"{name} body is not closed");
        return source[bodyStart..end];
    }

    private static SalesMapping ExampleMapping(Action<JsonObject>? edit = null, bool isProduction = false)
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

        purchase["salesDiscountBasis"] = sales["salesDiscountBasis"]!.DeepClone();
        purchase["productMaster"] = sales["productMaster"]!.DeepClone();
        purchase["customerTypes"] = sales["customerTypes"]!.DeepClone();
        edit?.Invoke(purchase);
        var result = SourceMap.Parse(purchase.ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        return new SalesMapping(result.Map!, isProduction);
    }

    private static SourceRow InvoiceRow(object? tax) => SourceRow.Create(
        ["SimDocYear", "SimDocNo", "SimDocSerial", "SimPharmacyId", "SimRepId", "SimDocDate", "SimDocDisc", "SimTax"],
        [(short)1405, 501, 1, "7", "3", 14050715, 2500, tax]);

    [Fact]
    public void The_document_upsert_stores_tax_amount_and_counts_a_tax_change_as_an_update()
    {
        var upsert = Normalize(SqlConstBody(Runner, "UpsertSalesDocumentSql"));

        Assert.Contains("(source_key, doc_type, doc_number, pharmacy_source_key, representative_source_key,", upsert);
        Assert.Contains("doc_date, jalali_year, jalali_month, jalali_day, cancelled, doc_discount, tax_amount, synced_at)", upsert);
        Assert.Contains("dd::numeric, tx::numeric", upsert);
        Assert.Contains("@taxes::text[]", upsert);
        Assert.Contains("AS x(k, t, n, ph, r, d, jy, jm, jd, c, dd, tx)", upsert);
        Assert.Contains("tax_amount = EXCLUDED.tax_amount", upsert);
        Assert.Contains("mabna.sales_document.doc_discount, mabna.sales_document.tax_amount)", upsert);
        Assert.Contains("EXCLUDED.doc_discount, EXCLUDED.tax_amount)", upsert);

        var method = Slice(Runner, "private static async Task<(int Inserted, int Updated)> UpsertSalesDocumentsAsync(", "/// <summary>\n    /// Deletes local sales documents of one type");
        Assert.Contains("cmd.Parameters.AddWithValue(\"taxes\", records.Select(r => r.Tax?.ToString(CultureInfo.InvariantCulture)).ToArray());", method);
    }

    [Fact]
    public void The_purchase_header_upsert_is_untouched_by_header_tax()
    {
        var purchaseUpsert = Normalize(SqlConstBody(Runner, "UpsertDocumentSql"));
        Assert.DoesNotContain("tax_amount", purchaseUpsert, StringComparison.Ordinal);
    }

    [Fact]
    public void The_retired_sales_line_vat_column_is_written_null_on_insert_and_update()
    {
        var upsert = Normalize(SqlConstBody(Runner, "UpsertSalesLineSql"));

        Assert.Contains("INSERT INTO mabna.sales_line", upsert);
        Assert.Contains("SELECT d::bigint, k, pk, q::numeric, g::numeric, ld::numeric, NULL::numeric", upsert);
        Assert.Contains("vat_amount = NULL", upsert);
        Assert.DoesNotContain("@vats", upsert, StringComparison.Ordinal);
        Assert.Contains("EXCLUDED.line_discount, NULL::numeric, EXCLUDED.price_was_null)", upsert);

        var method = Slice(Runner, "private static async Task<(int Inserted, int Updated)> UpsertSalesLinesAsync(", "private static async Task<int> DeleteRejectedSalesLinesAsync(");
        Assert.DoesNotContain("\"vats\"", method, StringComparison.Ordinal);
    }

    [Fact]
    public void Mapped_header_tax_is_stored_and_a_mapped_null_tax_becomes_zero()
    {
        var mapper = new SalesRowMapper(ExampleMapping());

        var mapped = mapper.MapInvoice(InvoiceRow(90000));
        Assert.Null(mapped.RejectReason);
        Assert.Equal(90000m, mapped.Record!.Tax);

        var zero = mapper.MapInvoice(InvoiceRow(null));
        Assert.Null(zero.RejectReason);
        Assert.Equal(0m, zero.Record!.Tax);
    }

    [Fact]
    public void An_unusable_tax_field_stores_null_and_never_reads_the_column()
    {
        var mapping = ExampleMapping(root => root["entities"]!["salesInvoice"]!["tax"]!["status"] = "unknown");
        Assert.Null(mapping.SalesInvoice!.Tax);
        Assert.False(mapping.IsInvoiceTaxUsable);

        var mapper = new SalesRowMapper(mapping);
        var mapped = mapper.MapInvoice(InvoiceRow(90000));

        Assert.Null(mapped.RejectReason);
        Assert.Null(mapped.Record!.Tax);
    }

    [Fact]
    public void Non_numeric_and_negative_header_tax_reject_the_row()
    {
        var mapper = new SalesRowMapper(ExampleMapping());

        Assert.Equal(SalesRowMapper.AmountInvalid, mapper.MapInvoice(InvoiceRow("not-a-number")).RejectReason);
        Assert.Equal(SalesRowMapper.AmountNegative, mapper.MapInvoice(InvoiceRow(-1)).RejectReason);
        Assert.Equal(SalesRowMapper.AmountInvalid, mapper.MapReturn(SourceRow.Create(
            ["SimDocYear", "SimDocNo", "SimDocSerial", "SimDocNumber", "SimPharmacyId", "SimDocDate", "SimTax"],
            [(short)1404, 1002, 1, "R-1", "7", "1404/02/10", "bad"])).RejectReason);
        Assert.Equal(SalesRowMapper.AmountNegative, mapper.MapReturn(SourceRow.Create(
            ["SimDocYear", "SimDocNo", "SimDocSerial", "SimDocNumber", "SimPharmacyId", "SimDocDate", "SimTax"],
            [(short)1404, 1002, 1, "R-1", "7", "1404/02/10", -5])).RejectReason);
    }

    [Fact]
    public void Returns_store_no_representative_even_with_an_old_maps_representative_key()
    {
        var mapping = ExampleMapping(root =>
        {
            root["entities"]!["salesReturn"]!["representativeKey"] = new JsonObject
            {
                ["column"] = "SimRepId", ["status"] = "candidate",
            };
        });
        Assert.Null(mapping.SalesReturn!.RepresentativeKey);

        var mapper = new SalesRowMapper(mapping);
        var mapped = mapper.MapReturn(SourceRow.Create(
            ["SimDocYear", "SimDocNo", "SimDocSerial", "SimDocNumber", "SimPharmacyId", "SimRepId", "SimDocDate", "SimDocDisc", "SimTax"],
            [(short)1404, 1002, 1, "R-1004", "7", "3", "1404/02/10", 200000, 36000]));

        Assert.Null(mapped.RejectReason);
        Assert.Null(mapped.Record!.RepresentativeSourceKey);
        Assert.Equal(36000m, mapped.Record.Tax);
    }
}
