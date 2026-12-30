namespace Zharfa.Api.Tests.Sync;

using System.Text.Json.Nodes;
using Zharfa.Api.Mabna;
using Zharfa.Api.Mabna.Sync;

/// <summary>
/// T076 regression (critic C1, FR-008): a source map usable for the sales tables but without a
/// usable pharmacy (absent, or candidate in production) must not break the sales sync — pharmacy
/// unmapped only skips the pharmacy table and makes pharmacy-dependent figures unavailable; the
/// remaining sales tables still sync. The runner previously set its sales mapping/mapper only
/// inside the pharmacy branch, so this map null-crashed the first non-pharmacy sales block and
/// rolled back the whole run, Release 1 tables included. The first two tests recreate the exact
/// map shape under which the runner must still enter the sales blocks; the third pins the runner
/// fix itself (the mapper is assigned before the pharmacy branch, unconditionally).
/// </summary>
public class SalesSyncPharmacyOptionalTests
{
    private static readonly string[] SalesEntitiesWithoutPharmacy =
        ["salesRepresentative", "salesInvoice", "salesReturn", "salesLine", "salesReturnLine", "receivableDocument", "receivableCheque"];

    /// <summary>The merged example map (purchase + sales, Sim* names only), optionally without pharmacy.</summary>
    private static JsonObject MergedMap(bool withPharmacy)
    {
        var purchase = JsonNode.Parse(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "example", "purchase-source-map.example.json")))!.AsObject();
        var sales = JsonNode.Parse(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "example", "sales-source-map.example.json")))!.AsObject();
        var entities = purchase["entities"]!.AsObject();
        foreach (var (name, entity) in sales["entities"]!.AsObject())
        {
            if (!withPharmacy && name == "pharmacy")
            {
                continue;
            }

            entities[name] = entity!.DeepClone();
        }

        purchase["salesDiscountBasis"] = sales["salesDiscountBasis"]!.DeepClone();
        purchase["productMaster"] = sales["productMaster"]!.DeepClone();
        purchase["customerTypes"] = sales["customerTypes"]!.DeepClone();
        return purchase;
    }

    /// <summary>Sets every candidate status to confirmed, except inside the pharmacy entity.</summary>
    private static void PromoteCandidatesOutsidePharmacy(JsonObject root)
    {
        var toPromote = new List<JsonObject>();
        Collect(root, skip: false);
        foreach (var holder in toPromote)
        {
            holder["status"] = "confirmed";
        }

        void Collect(JsonNode? node, bool skip)
        {
            switch (node)
            {
                case JsonObject obj:
                    foreach (var (name, child) in obj)
                    {
                        if (name == "status" && !skip &&
                            child is JsonValue value && value.TryGetValue<string>(out var status) &&
                            status == "candidate")
                        {
                            toPromote.Add(obj);
                        }
                        else
                        {
                            Collect(child, skip || name == "pharmacy");
                        }
                    }

                    break;
                case JsonArray array:
                    foreach (var item in array)
                    {
                        Collect(item, skip);
                    }

                    break;
            }
        }
    }

    [Fact]
    public void A_map_without_pharmacy_still_yields_every_other_sales_source()
    {
        // Demo mode: the merged example map minus the pharmacy entity. This is the exact map shape
        // under which the runner previously crashed — the pharmacy branch is skipped, so the
        // mapper was never set, but the other sales blocks still ran and dereferenced it.
        var result = SourceMap.Parse(MergedMap(withPharmacy: false).ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));

        var mapping = new SalesMapping(result.Map!, isProduction: false);

        Assert.Null(mapping.Pharmacy);
        foreach (var name in SalesEntitiesWithoutPharmacy)
        {
            Assert.True(
                typeof(SalesMapping).GetProperty(name switch
                {
                    "salesRepresentative" => nameof(SalesMapping.SalesRepresentative),
                    "salesInvoice" => nameof(SalesMapping.SalesInvoice),
                    "salesReturn" => nameof(SalesMapping.SalesReturn),
                    "salesLine" => nameof(SalesMapping.SalesLine),
                    "salesReturnLine" => nameof(SalesMapping.SalesReturnLine),
                    "receivableDocument" => nameof(SalesMapping.ReceivableDocument),
                    _ => nameof(SalesMapping.ReceivableCheque),
                })!.GetValue(mapping) is not null,
                $"{name} must remain mapped when pharmacy is absent");
        }
    }

    [Fact]
    public void A_mapper_without_pharmacy_maps_sales_documents_receivables_and_representatives()
    {
        // The same map shape, exercised through the row mapper the runner blocks use: with pharmacy
        // unmapped the invoice, receivable-document and representative blocks must still map rows
        // (the mapper needs no pharmacy source). The Sim* column names come from the example map.
        var result = SourceMap.Parse(MergedMap(withPharmacy: false).ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));

        var mapper = new SalesRowMapper(new SalesMapping(result.Map!, isProduction: false));

        var invoice = mapper.MapInvoice(SourceRow.Create(
            ["SimDocYear", "SimDocNo", "SimDocSerial", "SimPharmacyId", "SimRepId", "SimDocDate", "SimDocDisc", "SimTax", "SimRowVer"],
            [(short)1405, 501, 1, "7", "3", 14050715, 2500, 90000, 1]));
        Assert.Null(invoice.RejectReason);
        Assert.NotNull(invoice.Record);
        Assert.Equal(SalesMapping.InvoiceDocType, invoice.Record!.DocType);
        Assert.Equal("1405|501|1", invoice.Record.SourceKey);
        Assert.Equal(2500m, invoice.Record.DocDiscount);
        Assert.Equal(90000m, invoice.Record.Tax);
        Assert.Equal(1405, invoice.Record.JalaliYear);

        var receivable = mapper.MapReceivableDocument(SourceRow.Create(
            ["SimRecDocId", "SimRecDocNo", "SimPharmacyId", "SimRecDate", "SimRecAmount", "SimIsCancelled"],
            [900, "R-9", "7", "1405/07/15", 1_500_000, 0]));
        Assert.Null(receivable.RejectReason);
        Assert.NotNull(receivable.Record);

        var representative = mapper.MapRepresentative(SourceRow.Create(
            ["SimRepId", "SimRepName"], [3, "نماینده آزمایشی"]));
        Assert.Null(representative.RejectReason);
        Assert.NotNull(representative.Record);
    }

    [Fact]
    public void A_production_map_with_candidate_pharmacy_and_confirmed_sales_entities_is_usable()
    {
        // The critic scenario verbatim: in production a candidate pharmacy is unusable while the
        // other sales entities are confirmed — the sync must enter their blocks, not abort.
        var map = MergedMap(withPharmacy: true);
        PromoteCandidatesOutsidePharmacy(map);

        var result = SourceMap.Parse(map.ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));

        var mapping = new SalesMapping(result.Map!, isProduction: true);

        Assert.Null(mapping.Pharmacy); // candidate is unusable in production
        Assert.NotNull(mapping.SalesRepresentative);
        Assert.NotNull(mapping.SalesInvoice);
        Assert.NotNull(mapping.SalesReturn);
        Assert.NotNull(mapping.SalesLine);
        Assert.NotNull(mapping.ReceivableDocument);
        Assert.NotNull(mapping.ReceivableCheque);
    }

    [Fact]
    public void A_mapper_without_pharmacy_maps_return_lines_and_returns_without_representative()
    {
        var result = SourceMap.Parse(MergedMap(withPharmacy: false).ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        var mapper = new SalesRowMapper(new SalesMapping(result.Map!, isProduction: false));

        var header = mapper.MapReturn(SourceRow.Create(
            ["SimDocYear", "SimDocNo", "SimDocSerial", "SimDocNumber", "SimPharmacyId", "SimRepId", "SimDocDate", "SimDocDisc", "SimTax"],
            [(short)1404, 1002, 1, "R-1004", "7", "3", "1404/02/10", 200000, 36000]));
        Assert.Null(header.RejectReason);
        Assert.Equal("1404|1002|1", header.Record!.SourceKey);
        Assert.Null(header.Record.RepresentativeSourceKey);
        Assert.Equal(36000m, header.Record.Tax);

        var line = mapper.MapReturnLine(SourceRow.Create(
            ["SimLineId", "SimDocYear", "SimDocNo", "SimDocSerial", "SimProductId", "SimQuantity", "SimPrice", "SimPlaceholderPrice", "SimLineDiscount"],
            [801, (short)1404, 1002, 1, 501, 3m, 1200000m, 999999m, 60000m]));
        Assert.Null(line.RejectReason);
        Assert.Equal("801", line.Record!.SourceKey);
        Assert.Equal("1404|1002|1", line.Record.DocumentSourceKey);
        Assert.Equal(3600000m, line.Record.GrossAmount);
        Assert.Equal(60000m, line.Record.LineDiscount);
    }

    [Fact]
    public void The_runner_assigns_the_sales_mapper_before_the_pharmacy_branch()
    {
        // The fix itself: run.SalesMapping/run.SalesMapper are set once, unconditionally, before
        // the first sales block — not inside the pharmacy branch (which is skipped exactly when
        // pharmacy is absent or unusable).
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "SyncRunner.cs"));

        var assignment = text.IndexOf("run.SalesMapping = salesMapping;", StringComparison.Ordinal);
        var mapperAssignment = text.IndexOf("run.SalesMapper = salesMapper;", StringComparison.Ordinal);
        var pharmacyBranch = text.IndexOf("if (salesMapping.Pharmacy is { } pharmacySource)", StringComparison.Ordinal);

        Assert.True(assignment >= 0, "run.SalesMapping is never assigned");
        Assert.True(mapperAssignment >= 0, "run.SalesMapper is never assigned");
        Assert.True(pharmacyBranch >= 0, "the pharmacy sync branch is missing");

        Assert.True(assignment < pharmacyBranch, "run.SalesMapping must be set before the pharmacy branch");
        Assert.True(mapperAssignment < pharmacyBranch, "run.SalesMapper must be set before the pharmacy branch");

        // Exactly one assignment each: a second copy inside the pharmacy branch would reintroduce
        // the regression for every other sales block.
        Assert.Equal(1, CountOccurrences(text, "run.SalesMapping = salesMapping;"));
        Assert.Equal(1, CountOccurrences(text, "run.SalesMapper = salesMapper;"));
    }

    private static int CountOccurrences(string text, string needle)
    {
        var count = 0;
        for (var i = text.IndexOf(needle, StringComparison.Ordinal);
             i >= 0;
             i = text.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
    [Fact]
    public void Header_tax_is_mapped_without_pharmacy_and_the_sync_stores_it_while_retiring_line_vat()
    {
        var result = SourceMap.Parse(MergedMap(withPharmacy: false).ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        var mapper = new SalesRowMapper(new SalesMapping(result.Map!, isProduction: false));

        var taxed = mapper.MapInvoice(SourceRow.Create(
            ["SimDocYear", "SimDocNo", "SimDocSerial", "SimPharmacyId", "SimRepId", "SimDocDate", "SimDocDisc", "SimTax"],
            [(short)1405, 501, 1, "7", "3", 14050715, 2500, 45000]));
        Assert.Null(taxed.RejectReason);
        Assert.Equal(45000m, taxed.Record!.Tax);

        var nullTax = mapper.MapInvoice(SourceRow.Create(
            ["SimDocYear", "SimDocNo", "SimDocSerial", "SimPharmacyId", "SimRepId", "SimDocDate", "SimDocDisc", "SimTax"],
            [(short)1405, 501, 1, "7", "3", 14050715, 2500, null]));
        Assert.Equal(0m, nullTax.Record!.Tax);

        var unusable = MergedMap(withPharmacy: false);
        unusable["entities"]!["salesInvoice"]!["tax"]!["status"] = "unknown";
        var unusableMapping = new SalesMapping(SourceMap.Parse(unusable.ToJsonString()).Map!, isProduction: false);
        var mappedUnusable = new SalesRowMapper(unusableMapping).MapInvoice(SourceRow.Create(
            ["SimDocYear", "SimDocNo", "SimDocSerial", "SimPharmacyId", "SimRepId", "SimDocDate", "SimDocDisc", "SimTax"],
            [(short)1405, 501, 1, "7", "3", 14050715, 2500, 45000]));
        Assert.Null(mappedUnusable.Record!.Tax);

        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "SyncRunner.cs"));
        Assert.Contains("doc_discount, tax_amount, synced_at", text, StringComparison.Ordinal);
        Assert.Contains("tax_amount = EXCLUDED.tax_amount", text, StringComparison.Ordinal);
        Assert.Contains("NULL::numeric", text, StringComparison.Ordinal);
        Assert.Contains("vat_amount = NULL", text, StringComparison.Ordinal);
    }


    // ---- spec 011 US4 (T022): pharmacy type storage and single-key page-column fallback ----

    private static string RunnerSource =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "SyncRunner.cs"));

    private static string NormalizeSql(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();

    private static string SqlConstBody(string name)
    {
        var declaration = $"private const string {name} = \"\"\"";
        var start = RunnerSource.IndexOf(declaration, StringComparison.Ordinal);
        Assert.True(start >= 0, $"{name} is not declared in SyncRunner.cs");
        var bodyStart = start + declaration.Length;
        var end = RunnerSource.IndexOf("\"\"\";", bodyStart, StringComparison.Ordinal);
        Assert.True(end >= 0, $"{name} body is not closed");
        return RunnerSource[bodyStart..end];
    }

    [Fact]
    public void The_pharmacy_upsert_stores_type_value_and_treats_a_changed_type_as_an_update()
    {
        var upsert = NormalizeSql(SqlConstBody("UpsertPharmacySql"));

        Assert.Contains("INSERT INTO mabna.pharmacy (source_key, name_fa, code, is_active_source, type_value, synced_at)", upsert);
        Assert.Contains("SELECT k, n, NULLIF(c, ''), NULLIF(a, '')::boolean, NULLIF(t, ''), @synced_at", upsert);
        Assert.Contains("@types::text[]", upsert);
        Assert.Contains("AS x(k, n, c, a, t)", upsert);
        Assert.Contains("type_value = EXCLUDED.type_value", upsert);
        Assert.Contains("mabna.pharmacy.is_active_source,", upsert);
        Assert.Contains("mabna.pharmacy.type_value)", upsert);
        Assert.Contains("EXCLUDED.name_fa, EXCLUDED.code, EXCLUDED.is_active_source, EXCLUDED.type_value", upsert);

        var methodStart = RunnerSource.IndexOf(
            "private static async Task<(int Inserted, int Updated)> UpsertSalesMastersAsync(", StringComparison.Ordinal);
        var methodEnd = RunnerSource.IndexOf("private static async Task<int> DeleteUnseenSalesMastersAsync(", methodStart, StringComparison.Ordinal);
        var method = RunnerSource[methodStart..methodEnd];
        Assert.Contains("cmd.Parameters.AddWithValue(\"types\", records.Select(r => r.Type).ToArray());", method);
    }

    [Fact]
    public void Pharmacy_master_maps_the_raw_trimmed_type_with_blank_as_null_and_changed_type_stays_raw()
    {
        var result = SourceMap.Parse(MergedMap(withPharmacy: true).ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        var mapper = new SalesRowMapper(new SalesMapping(result.Map!, isProduction: false));

        var pharmacy = mapper.MapPharmacy(SourceRow.Create(
            ["SimPharmacyId", "SimPharmacyPage", "SimPharmacyName", "SimPharmacyCode", "SimPharmacyType"],
            [1, 1001, "داروخانه نمونه", "P-1", "  SimKindPharmacy  "]));
        Assert.Equal("SimKindPharmacy", pharmacy.Record!.Type);

        var changed = mapper.MapPharmacy(SourceRow.Create(
            ["SimPharmacyId", "SimPharmacyPage", "SimPharmacyName", "SimPharmacyCode", "SimPharmacyType"],
            [1, 1001, "داروخانه نمونه", "P-1", "SimKindOther"]));
        Assert.Equal("SimKindOther", changed.Record!.Type);

        var blank = mapper.MapPharmacy(SourceRow.Create(
            ["SimPharmacyId", "SimPharmacyPage", "SimPharmacyName", "SimPharmacyCode", "SimPharmacyType"],
            [1, 1001, "داروخانه نمونه", "P-1", "   "]));
        Assert.Null(blank.Record!.Type);

        var absentType = MergedMap(withPharmacy: true);
        absentType["entities"]!["pharmacy"]!.AsObject().Remove("type");
        var absentMapper = new SalesRowMapper(new SalesMapping(SourceMap.Parse(absentType.ToJsonString()).Map!, isProduction: false));
        var muted = absentMapper.MapPharmacy(SourceRow.Create(
            ["SimPharmacyId", "SimPharmacyName", "SimPharmacyType"],
            [1, "داروخانه نمونه", "SimKindPharmacy"]));
        Assert.Null(muted.Record!.Type);
        Assert.DoesNotContain("SimPharmacyType",
            new SalesMapping(SourceMap.Parse(absentType.ToJsonString()).Map!, isProduction: false).Pharmacy!.Columns,
            StringComparer.OrdinalIgnoreCase);
    }

}
