namespace Zharfa.Api.Tests.Sync;

using System.Text.Json.Nodes;
using Zharfa.Api.Mabna;
using Zharfa.Api.Mabna.Sync;
using Zharfa.Api.Purchasing;

/// <summary>
/// Spec 011 T048–T050: the per-table fully-read sales signatures and copy-format gate. Signatures
/// are canonical (unchanged map never looks changed), cover object/filters/cancelled rule/date
/// format/amount sign/combination and every usable logical item's resolved columns, update only
/// for tables fully read in the sync transaction, and gate resync-required per figure. Saved
/// source column names are never exposed.
/// </summary>
public class SalesCopyFormatTests
{
    private static readonly string Runner =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "SyncRunner.cs"));

    private static string Slice(string source, string start, string end)
    {
        var from = source.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, $"missing source marker: {start}");
        var to = source.IndexOf(end, from + start.Length, StringComparison.Ordinal);
        Assert.True(to > from, $"missing source end marker: {end}");
        return source[from..to];
    }

    private static int Count(string text, string needle)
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

    private static JsonObject MergedExampleJson()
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

        return purchase;
    }

    private static SalesMapping MappingFrom(JsonObject root, bool isProduction)
    {
        var result = SourceMap.Parse(root.ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        return new SalesMapping(result.Map!, isProduction);
    }

    private static IReadOnlyDictionary<string, string> Signatures(SalesMapping mapping) =>
        SalesCopySignatures.Build(mapping);

    private static void AssertTableSignatureChanges(Action<JsonObject> edit, string changedTable)
    {
        var before = Signatures(MappingFrom(MergedExampleJson(), isProduction: false));
        var root = MergedExampleJson();
        edit(root);
        var after = Signatures(MappingFrom(root, isProduction: false));

        Assert.False(SalesCopySignatures.Equal(before[changedTable], after[changedTable]),
            $"{changedTable} signature must change");
        foreach (var table in before.Keys.Where(table => table != changedTable))
        {
            Assert.True(SalesCopySignatures.Equal(before[table], after[table]),
                $"{table} signature must not change");
        }
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    public void A_missing_or_stale_copy_marker_forces_a_full_sales_read(int? storedFormat, bool expected)
    {
        Assert.Equal(expected, SyncRunner.RequiresFullSalesRead(storedFormat));
        Assert.Equal(2, SyncRunner.CurrentSalesCopyFormat);
    }

    [Fact]
    public void Any_mapped_sales_entity_allows_the_marker_write_and_only_those_six_count()
    {
        var full = MappingFrom(MergedExampleJson(), isProduction: false);
        Assert.True(SyncRunner.HasMappedSalesEntities(full));

        var production = MappingFrom(MergedExampleJson(), isProduction: true);
        Assert.False(SyncRunner.HasMappedSalesEntities(production));

        var salesEntities = new[]
        {
            "pharmacy", "salesRepresentative", "salesInvoice", "salesReturn", "salesLine", "salesReturnLine",
        };
        foreach (var only in salesEntities)
        {
            var root = MergedExampleJson();
            var entities = root["entities"]!.AsObject();
            foreach (var name in salesEntities.Where(n => n != only))
            {
                entities.Remove(name);
            }

            Assert.True(SyncRunner.HasMappedSalesEntities(MappingFrom(root, isProduction: false)),
                $"{only} alone must count as a mapped sales entity");
        }

        var receivablesOnly = MergedExampleJson();
        foreach (var name in salesEntities)
        {
            receivablesOnly["entities"]!.AsObject().Remove(name);
        }

        Assert.False(SyncRunner.HasMappedSalesEntities(MappingFrom(receivablesOnly, isProduction: false)));
    }

    [Fact]
    public void The_runner_reads_the_marker_before_the_sales_blocks_and_forces_every_sales_plan_full()
    {
        var run = Slice(Runner, "public async Task<SyncRunResult> RunAsync(", "private static void AfterTable(");
        var read = run.IndexOf("ReadSalesCopyFormatAsync(connection, tx, cancellationToken)", StringComparison.Ordinal);
        var force = run.IndexOf("run.ForceFullSales = RequiresFullSalesRead(storedCopyFormat, salesMapping, copyState)", StringComparison.Ordinal);
        var pharmacy = run.IndexOf("if (salesMapping.Pharmacy is { } pharmacySource)", StringComparison.Ordinal);
        Assert.True(read >= 0 && force > read && pharmacy > force,
            "the marker must be read inside the run transaction before the first sales block");

        // Masters, documents, invoice lines and return lines all pass the forced-full flag.
        Assert.Equal(4, Count(Runner, "PlanTable(source.Key, source.Change, state, run.IsFullRun || run.ForceFullSales"));
        // Change tracking ignores the stored watermark when the copy is stale.
        Assert.Equal(3, Count(Runner, "new ChangeTracker(source.Change, source.KeyColumns[0], run.ForceFullSales ? null : state.Watermark)"));
    }

    [Fact]
    public void The_marker_is_written_in_the_same_transaction_and_commits_only_with_a_mapped_sales_entity()
    {
        var run = Slice(Runner, "public async Task<SyncRunResult> RunAsync(", "private static void AfterTable(");
        var guard = run.IndexOf("if (CanMarkSalesCopyCurrent(salesMapping, run.StateOf))", StringComparison.Ordinal);
        var mark = run.IndexOf("MarkSalesCopyFormatCurrentAsync(connection, tx, cancellationToken)", StringComparison.Ordinal);
        var relink = run.IndexOf("await RelinkAsync(connection, tx, cancellationToken)", StringComparison.Ordinal);
        var commit = run.IndexOf("await tx.CommitAsync(cancellationToken)", StringComparison.Ordinal);
        Assert.True(guard >= 0 && mark > guard && relink > mark && commit > relink,
            "format=2 must be written after the sales tables and before relink/commit in the same transaction");

        // The failure path rolls the whole transaction back, marker included.
        var rollback = run.IndexOf("await tx.RollbackAsync(CancellationToken.None)", commit, StringComparison.Ordinal);
        Assert.True(rollback > commit, "the run transaction must still roll back on failure");

        var body = Slice(Runner, "private static async Task MarkSalesCopyFormatCurrentAsync(", "\n    // ----------------------------------------------------------------");
        Assert.Contains("Cmd(connection, tx, MarkSalesCopyFormatSql)", body);
        Assert.Contains("CurrentSalesCopyFormat", body);

        var readBody = Slice(Runner, "private static async Task<int?> ReadSalesCopyFormatAsync(", "private static async Task MarkSalesCopyFormatCurrentAsync(");
        Assert.Contains("Cmd(connection, tx, ReadSalesCopyFormatSql)", readBody);
        Assert.Contains("ReadSalesCopyFormatSql =", Runner);
        Assert.Contains("SELECT format FROM mabna.sales_copy_format WHERE id = 1", Runner);
        Assert.Contains("INSERT INTO mabna.sales_copy_format (id, format) VALUES (1, @format::smallint)", Runner);
        Assert.Contains("ON CONFLICT (id) DO UPDATE SET format = EXCLUDED.format", Runner);

        // Signatures are read inside the transaction and written only before format/relink/commit.
        var signaturesWrite = run.IndexOf("await WriteSalesSignaturesAsync(connection, tx, updatedSignatures, cancellationToken)", StringComparison.Ordinal);
        Assert.True(signaturesWrite > 0 && signaturesWrite < mark,
            "signatures must be written in the same transaction before the marker is marked current");
        Assert.Contains("ReadSalesSignaturesAsync(connection, tx, cancellationToken)", run);
        Assert.Contains("signatures::text FROM mabna.sales_copy_format WHERE id = 1", Runner);
        Assert.DoesNotContain("ReadSalesStoredDataAsync", Runner);
        Assert.DoesNotContain("StoredDataSql", Runner);
    }

    [Fact]
    public void Signatures_are_deterministic_and_an_unchanged_map_never_looks_changed()
    {
        var map = MappingFrom(MergedExampleJson(), isProduction: false);
        var first = Signatures(map);
        var second = Signatures(MappingFrom(MergedExampleJson(), isProduction: false));

        foreach (var table in first.Keys)
        {
            Assert.Equal(first[table], second[table]);
            Assert.True(SalesCopySignatures.Equal(first[table], second[table]));
        }

        // JSONB may return object keys in another order; parsing + canonical comparison still matches.
        var serialized = SalesCopySignatures.SerializeForStorage(first);
        var parsed = SalesCopySignatures.ParseSaved(serialized);
        foreach (var table in first.Keys)
        {
            Assert.True(SalesCopySignatures.Equal(first[table], parsed[table]));
        }

        // The canonical writer sorts object keys so serializing the same signatures is byte-identical.
        var reordered = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in first.Reverse())
        {
            reordered[pair.Key] = pair.Value;
        }

        Assert.Equal(serialized, SalesCopySignatures.SerializeForStorage(reordered));
        Assert.Equal(serialized, SalesCopySignatures.SerializeForStorage(SalesCopySignatures.ParseSaved(serialized)));
    }

    [Fact]
    public void Every_item_filter_rule_and_column_shape_change_is_detected()
    {
        // Pharmacy master items and filters.
        AssertTableSignatureChanges(root => root["entities"]!["pharmacy"]!["key"]!["column"] = "SimPharmacyKey2", "pharmacy");
        AssertTableSignatureChanges(root => root["entities"]!["pharmacy"]!["pageColumn"]!["column"] = "SimPharmacyPage2", "pharmacy");
        AssertTableSignatureChanges(root => root["entities"]!["pharmacy"]!["name"]!["column"] = "SimPharmacyName2", "pharmacy");
        AssertTableSignatureChanges(root => root["entities"]!["pharmacy"]!["code"]!["column"] = "SimPharmacyCode2", "pharmacy");
        AssertTableSignatureChanges(root => root["entities"]!["pharmacy"]!["type"]!["column"] = "SimPharmacyType2", "pharmacy");
        AssertTableSignatureChanges(root => root["entities"]!["pharmacy"]!["filter"] = new JsonArray(new JsonObject
        {
            ["column"] = "SimFilterCol", ["op"] = "Eq", ["value"] = 1, ["status"] = "candidate",
        }), "pharmacy");

        // Representative master.
        AssertTableSignatureChanges(root => root["entities"]!["salesRepresentative"]!["key"]!["column"] = "SimRepId2", "sales_representative");
        AssertTableSignatureChanges(root => root["entities"]!["salesRepresentative"]!["pageColumn"]!["column"] = "SimRepPage2", "sales_representative");
        AssertTableSignatureChanges(root => root["entities"]!["salesRepresentative"]!["name"]!["column"] = "SimRepName2", "sales_representative");

        // Invoice/return documents: object, filters, key/page, number, links, date, discount, tax, cancelled rule, date format.
        AssertTableSignatureChanges(root => root["entities"]!["salesInvoice"]!["object"] = "dbo.SimSalesDoc2", "sales_invoice");
        AssertTableSignatureChanges(root => root["entities"]!["salesInvoice"]!["filter"]![0]!["value"] = 22, "sales_invoice");
        AssertTableSignatureChanges(root => root["entities"]!["salesInvoice"]!["filter"]![0]!["op"] = "Ne", "sales_invoice");
        AssertTableSignatureChanges(root => root["entities"]!["salesInvoice"]!["filter"]![0]!["column"] = "SimDocKind2", "sales_invoice");
        AssertTableSignatureChanges(root => root["entities"]!["salesInvoice"]!["key"]!["columns"]![0] = "SimDocYear2", "sales_invoice");
        AssertTableSignatureChanges(root => root["entities"]!["salesInvoice"]!["pageColumn"]!["column"] = "SimDocId2", "sales_invoice");
        AssertTableSignatureChanges(root => root["entities"]!["salesInvoice"]!["number"]!["column"] = "SimDocNo2", "sales_invoice");
        AssertTableSignatureChanges(root => root["entities"]!["salesInvoice"]!["pharmacyKey"]!["column"] = "SimPharmacyId2", "sales_invoice");
        AssertTableSignatureChanges(root => root["entities"]!["salesInvoice"]!["representativeKey"]!["column"] = "SimRepId2", "sales_invoice");
        AssertTableSignatureChanges(root => root["entities"]!["salesInvoice"]!["date"]!["column"] = "SimDocDate2", "sales_invoice");
        AssertTableSignatureChanges(root => root["entities"]!["salesInvoice"]!["date"]!["format"] = "gregorian", "sales_invoice");
        AssertTableSignatureChanges(root => root["entities"]!["salesInvoice"]!["docDiscount"]!["column"] = "SimDocDisc2", "sales_invoice");
        AssertTableSignatureChanges(root => root["entities"]!["salesInvoice"]!["tax"]!["column"] = "SimTax2", "sales_invoice");
        AssertTableSignatureChanges(root => root["entities"]!["salesInvoice"]!["cancelled"] = new JsonObject
        {
            ["rule"] = "column", ["column"] = "SimIsCancelled", ["value"] = 1, ["status"] = "candidate",
        }, "sales_invoice");

        AssertTableSignatureChanges(root => root["entities"]!["salesReturn"]!["filter"]![1]!["value"] = 1, "sales_return");
        AssertTableSignatureChanges(root => root["entities"]!["salesReturn"]!["object"] = "dbo.SimInvDoc2", "sales_return");
        AssertTableSignatureChanges(root => root["entities"]!["salesReturn"]!["cancelled"] = new JsonObject
        {
            ["rule"] = "column", ["column"] = "SimIsCancelled", ["value"] = 1, ["status"] = "candidate",
        }, "sales_return");
        AssertTableSignatureChanges(root => root["entities"]!["salesReturn"]!["date"]!["format"] = "gregorian", "sales_return");
        AssertTableSignatureChanges(root => root["entities"]!["salesReturn"]!["tax"]!["column"] = "SimTax2", "sales_return");

        // Invoice lines: single amount column, keys, document/product/quantity/discount, amount sign.
        AssertTableSignatureChanges(root => root["entities"]!["salesLine"]!["object"] = "dbo.SimSalesItem2", "sales_line");
        AssertTableSignatureChanges(root => root["entities"]!["salesLine"]!["key"]!["column"] = "SimItemId2", "sales_line");
        AssertTableSignatureChanges(root => root["entities"]!["salesLine"]!["documentKey"]!["columns"]![1] = "SimDocNo2", "sales_line");
        AssertTableSignatureChanges(root => root["entities"]!["salesLine"]!["productKey"]!["column"] = "SimProductId2", "sales_line");
        AssertTableSignatureChanges(root => root["entities"]!["salesLine"]!["quantity"]!["column"] = "SimQty2", "sales_line");
        AssertTableSignatureChanges(root => root["entities"]!["salesLine"]!["grossAmount"]!["column"] = "SimLineAmount2", "sales_line");
        AssertTableSignatureChanges(root => root["entities"]!["salesLine"]!["grossAmount"]!["amountSign"] = "negate", "sales_line");
        AssertTableSignatureChanges(root => root["entities"]!["salesLine"]!["lineDiscount"]!["column"] = "SimDisc2", "sales_line");

        // Return lines: multiply combination factors, keys, page, product/quantity/discount, amount sign.
        AssertTableSignatureChanges(root => root["entities"]!["salesReturnLine"]!["object"] = "dbo.SimInvDocItem2", "sales_return_line");
        AssertTableSignatureChanges(root => root["entities"]!["salesReturnLine"]!["key"]!["column"] = "SimLineId2", "sales_return_line");
        AssertTableSignatureChanges(root => root["entities"]!["salesReturnLine"]!["pageColumn"]!["column"] = "SimLinePage2", "sales_return_line");
        AssertTableSignatureChanges(root => root["entities"]!["salesReturnLine"]!["documentKey"]!["columns"]![2] = "SimDocSerial2", "sales_return_line");
        AssertTableSignatureChanges(root => root["entities"]!["salesReturnLine"]!["productKey"]!["column"] = "SimProductId2", "sales_return_line");
        AssertTableSignatureChanges(root => root["entities"]!["salesReturnLine"]!["quantity"]!["column"] = "SimQuantity2", "sales_return_line");
        AssertTableSignatureChanges(root => root["entities"]!["salesReturnLine"]!["grossAmount"]!["multiply"]![1] = "SimPrice2", "sales_return_line");
        AssertTableSignatureChanges(root =>
        {
            root["entities"]!["salesReturnLine"]!["grossAmount"]!.AsObject().Remove("multiply");
            root["entities"]!["salesReturnLine"]!["grossAmount"]!["column"] = "SimLineAmount";
        }, "sales_return_line");
        AssertTableSignatureChanges(root => root["entities"]!["salesReturnLine"]!["grossAmount"]!["amountSign"] = "asIs", "sales_return_line");
        AssertTableSignatureChanges(root => root["entities"]!["salesReturnLine"]!["lineDiscount"]!["column"] = "SimLineDiscount2", "sales_return_line");
    }

    private static JsonObject ConfirmedExampleJson()
    {
        var root = MergedExampleJson();
        ConfirmAllStatuses(root);
        return root;
    }

    private static void ConfirmAllStatuses(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                if (obj["status"] is JsonValue value && value.TryGetValue<string>(out var status) &&
                    status == "candidate")
                {
                    obj["status"] = "confirmed";
                }

                foreach (var property in obj.ToList())
                {
                    ConfirmAllStatuses(property.Value);
                }

                break;
            case JsonArray array:
                foreach (var item in array)
                {
                    ConfirmAllStatuses(item);
                }

                break;
        }
    }

    [Theory]
    [InlineData("salesInvoice")]
    [InlineData("salesReturn")]
    [InlineData("salesLine")]
    [InlineData("salesReturnLine")]
    [InlineData("pharmacy")]
    public void Confirmed_to_candidate_sync_then_confirmed_counts_as_never_read_until_one_full_read(string entityName)
    {
        var confirmedRoot = ConfirmedExampleJson();
        var confirmedMapping = MappingFrom(confirmedRoot, isProduction: true);
        var saved = SalesCopySignatures.Build(confirmedMapping);

        // The entity goes back to candidate in production: it is not mapped/read, so a successful
        // sync removes its old saved signature and does not force a read for it while unmapped.
        var candidateRoot = ConfirmedExampleJson();
        candidateRoot["entities"]![entityName]!["status"] = "candidate";
        var candidateMapping = MappingFrom(candidateRoot, isProduction: true);
        var afterCandidateSync = SalesCopySignatures.UpdateAfterFullReads(
            saved, candidateMapping, SalesCopySignatures.Tables);
        Assert.False(afterCandidateSync.ContainsKey(TableOf(entityName)));
        Assert.False(SyncRunner.RequiresFullSalesRead(
            2, candidateMapping, new SalesCopyState(CopyCurrent: true, SavedSignatures: afterCandidateSync)));

        // Confirm it again unchanged: the removed signature makes it count as never read; only its
        // dependent figures become resync-required and one full read is forced.
        var reconfirmedRoot = ConfirmedExampleJson();
        var reconfirmedMapping = MappingFrom(reconfirmedRoot, isProduction: true);
        var copy = new SalesCopyState(CopyCurrent: true, SavedSignatures: afterCandidateSync);
        Assert.True(SyncRunner.RequiresFullSalesRead(2, reconfirmedMapping, copy));

        var map = SourceMap.Parse(reconfirmedRoot.ToJsonString()).Map!;
        var reasons = SalesMetricAvailability.Evaluate(
            map, isProduction: true, hasSucceededSync: true,
            salesBasis: SalesDiscountBasis.LineAndDocument, copy: copy);
        foreach (var figure in ExpectedResyncFigures(TableOf(entityName)))
        {
            Assert.Equal(SalesMetricAvailability.ResyncRequired, reasons[figure]);
        }

        foreach (var figure in SalesMetricAvailability.AllFigures.Except(ExpectedResyncFigures(TableOf(entityName))))
        {
            Assert.Null(reasons[figure]);
        }

        // After the forced full read writes the signature, nothing is forced and all figures return.
        var afterFullSync = SalesCopySignatures.UpdateAfterFullReads(
            afterCandidateSync, reconfirmedMapping, SalesCopySignatures.Tables);
        var current = new SalesCopyState(CopyCurrent: true, SavedSignatures: afterFullSync);
        Assert.False(SyncRunner.RequiresFullSalesRead(2, reconfirmedMapping, current));
        var available = SalesMetricAvailability.Evaluate(
            map, isProduction: true, hasSucceededSync: true,
            salesBasis: SalesDiscountBasis.LineAndDocument, copy: current);
        Assert.All(available, pair => Assert.Null(pair.Value));
    }

    private static string TableOf(string entityName) => entityName switch
    {
        "salesInvoice" => LogicalTables.SalesInvoice,
        "salesReturn" => LogicalTables.SalesReturn,
        "salesLine" => LogicalTables.SalesLine,
        "salesReturnLine" => LogicalTables.SalesReturnLine,
        "pharmacy" => LogicalTables.Pharmacy,
        _ => throw new ArgumentOutOfRangeException(nameof(entityName)),
    };

    private static string[] ExpectedResyncFigures(string table) => table switch
    {
        LogicalTables.SalesInvoice or LogicalTables.SalesReturn =>
        [
            SalesMetricAvailability.FigureNet, SalesMetricAvailability.FigureGross,
            SalesMetricAvailability.FigureReturns, SalesMetricAvailability.FigureDiscounts,
            SalesMetricAvailability.FigureVat, SalesMetricAvailability.FigureWithTax,
            SalesMetricAvailability.FigureComparison, SalesMetricAvailability.FigureTrend,
            SalesMetricAvailability.FigureActivePharmacies, SalesMetricAvailability.FigureTopPharmacies,
            SalesMetricAvailability.FigureNonPharmacyNet, SalesMetricAvailability.FigureTopProducts,
        ],
        LogicalTables.SalesLine or LogicalTables.SalesReturnLine =>
            SalesMetricAvailability.AllFigures.Where(f => f != SalesMetricAvailability.FigureVat).ToArray(),
        LogicalTables.Pharmacy =>
        [
            SalesMetricAvailability.FigureActivePharmacies, SalesMetricAvailability.FigureTopPharmacies,
            SalesMetricAvailability.FigureNonPharmacyNet,
        ],
        _ => Array.Empty<string>(),
    };

    [Fact]
    public void Update_keeps_mapped_incremental_replaces_full_and_writes_even_with_no_full_read()
    {
        var confirmedRoot = ConfirmedExampleJson();
        var confirmedMapping = MappingFrom(confirmedRoot, isProduction: true);
        var saved = SalesCopySignatures.Build(confirmedMapping);

        // No table fully read: mapped tables keep their saved signatures (write runs anyway).
        var unchanged = SalesCopySignatures.UpdateAfterFullReads(saved, confirmedMapping, Array.Empty<string>());
        Assert.Equal(
            SalesCopySignatures.SerializeForStorage(saved),
            SalesCopySignatures.SerializeForStorage(unchanged));

        // Mapped and full: replaced with the current signature.
        var editedRoot = ConfirmedExampleJson();
        editedRoot["entities"]!["salesInvoice"]!["tax"]!["column"] = "SimTaxNew";
        var editedMapping = MappingFrom(editedRoot, isProduction: true);
        var afterFull = SalesCopySignatures.UpdateAfterFullReads(
            saved, editedMapping, [LogicalTables.SalesInvoice]);
        Assert.True(SalesCopySignatures.Equal(
            SalesCopySignatures.Build(editedMapping)[LogicalTables.SalesInvoice],
            afterFull[LogicalTables.SalesInvoice]));
        Assert.True(SalesCopySignatures.Equal(
            saved[LogicalTables.SalesReturn], afterFull[LogicalTables.SalesReturn]));

        // Unmapped removed even when no table was fully read.
        var candidateRoot = ConfirmedExampleJson();
        candidateRoot["entities"]!["salesReturnLine"]!["status"] = "candidate";
        var candidateMapping = MappingFrom(candidateRoot, isProduction: true);
        var afterRemove = SalesCopySignatures.UpdateAfterFullReads(saved, candidateMapping, Array.Empty<string>());
        Assert.False(afterRemove.ContainsKey(LogicalTables.SalesReturnLine));
        Assert.True(SalesCopySignatures.Equal(
            saved[LogicalTables.SalesInvoice], afterRemove[LogicalTables.SalesInvoice]));

        // A map with no sales entity removes every sales signature and writes an empty object.
        var release1Root = ConfirmedExampleJson();
        foreach (var name in new[]
                 {
                     "pharmacy", "salesRepresentative", "salesInvoice", "salesReturn", "salesLine", "salesReturnLine",
                 })
        {
            release1Root["entities"]!.AsObject().Remove(name);
        }

        var release1Mapping = MappingFrom(release1Root, isProduction: true);
        var cleared = SalesCopySignatures.UpdateAfterFullReads(saved, release1Mapping, Array.Empty<string>());
        Assert.Empty(cleared);
        Assert.Equal("{}", SalesCopySignatures.SerializeForStorage(cleared));
    }

    [Fact]
    public void The_runner_writes_signatures_unconditionally_in_the_sync_transaction()
    {
        var run = Slice(Runner, "public async Task<SyncRunResult> RunAsync(", "private static void AfterTable(");
        Assert.DoesNotContain("if (run.FullSalesReadTables.Count > 0)", run, StringComparison.Ordinal);
        var update = run.IndexOf("SalesCopySignatures.UpdateAfterFullReads(", StringComparison.Ordinal);
        var write = run.IndexOf("await WriteSalesSignaturesAsync(connection, tx, updatedSignatures, cancellationToken)", StringComparison.Ordinal);
        var mark = run.IndexOf("MarkSalesCopyFormatCurrentAsync(connection, tx, cancellationToken)", StringComparison.Ordinal);
        var commit = run.IndexOf("await tx.CommitAsync(cancellationToken)", StringComparison.Ordinal);
        Assert.True(update >= 0 && write > update && mark > write && commit > mark);
    }

    [Fact]
    public void Saved_signatures_hold_source_columns_but_never_leak_in_state_or_parse_errors()
    {
        var signatures = Signatures(MappingFrom(MergedExampleJson(), isProduction: false));
        var invoice = signatures[LogicalTables.SalesInvoice];
        Assert.Contains("SimTax", invoice);
        Assert.Contains("SimDocDisc", invoice);

        // Internal state text never prints the saved signatures/columns.
        var copy = new SalesCopyState(CopyCurrent: true, SavedSignatures: signatures);
        Assert.DoesNotContain("Sim", copy.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("SimTax", copy.ToString(), StringComparison.Ordinal);

        // Invalid saved JSON reads as no signatures, never as an exception carrying the text.
        var parsed = SalesCopySignatures.ParseSaved("{not-json SimTax");
        Assert.Empty(parsed);

        var reader = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "SyncRunner.cs"));
        Assert.DoesNotContain("signatures.ToString", reader, StringComparison.Ordinal);
        Assert.DoesNotContain("Console.Write", reader, StringComparison.Ordinal);
    }

    [Fact]
    public void A_partial_map_then_sync_then_a_newly_usable_entity_forces_full_then_is_available()
    {
        var partialRoot = MergedExampleJson();
        partialRoot["entities"]!.AsObject().Remove("salesReturnLine");
        var partialMapping = MappingFrom(partialRoot, isProduction: false);
        var partialSaved = Signatures(partialMapping);
        var partialCopy = new SalesCopyState(CopyCurrent: true, SavedSignatures: partialSaved);
        Assert.False(SyncRunner.RequiresFullSalesRead(2, partialMapping, partialCopy));

        // The map later makes salesReturnLine usable; its saved signature is missing (never read).
        var fullMapping = MappingFrom(MergedExampleJson(), isProduction: false);
        Assert.True(SyncRunner.RequiresFullSalesRead(2, fullMapping, partialCopy));

        var fullMap = SourceMap.Parse(MergedExampleJson().ToJsonString()).Map!;
        var beforeResync = SalesMetricAvailability.Evaluate(
            fullMap, isProduction: false, hasSucceededSync: true,
            salesBasis: SalesDiscountBasis.LineAndDocument, copy: partialCopy);
        Assert.Equal(SalesMetricAvailability.ResyncRequired, beforeResync[SalesMetricAvailability.FigureNet]);
        Assert.Equal(SalesMetricAvailability.ResyncRequired, beforeResync[SalesMetricAvailability.FigureReturns]);
        Assert.Null(beforeResync[SalesMetricAvailability.FigureVat]);

        // The forced full read writes every mapped table's signature; nothing is forced and all is available.
        var syncedSaved = SalesCopySignatures.UpdateAfterFullReads(
            partialSaved, fullMapping, SalesCopySignatures.Tables);
        var syncedCopy = new SalesCopyState(CopyCurrent: true, SavedSignatures: syncedSaved);
        Assert.False(SyncRunner.RequiresFullSalesRead(2, fullMapping, syncedCopy));
        var afterSync = SalesMetricAvailability.Evaluate(
            fullMap, isProduction: false, hasSucceededSync: true,
            salesBasis: SalesDiscountBasis.LineAndDocument, copy: syncedCopy);
        Assert.All(afterSync, pair => Assert.Null(pair.Value));
    }

    [Fact]
    public void Tax_and_type_confirmation_after_sync_force_full_only_while_the_item_is_usable()
    {
        // Demo mode: candidate is usable, unknown is not. A map whose saved signature came from a
        // map without tax/type forces a full read once the item becomes usable.
        var taxConfirmedRoot = MergedExampleJson();
        taxConfirmedRoot["entities"]!["salesInvoice"]!["tax"]!["status"] = "confirmed";
        var taxUsable = MappingFrom(taxConfirmedRoot, isProduction: false);
        var withoutTaxRoot = MergedExampleJson();
        withoutTaxRoot["entities"]!["salesInvoice"]!["tax"]!["status"] = "unknown";
        var taxUnusable = MappingFrom(withoutTaxRoot, isProduction: false);
        var withoutTaxSaved = Signatures(taxUnusable);
        Assert.True(SyncRunner.RequiresFullSalesRead(2, taxUsable,
            new SalesCopyState(CopyCurrent: true, SavedSignatures: withoutTaxSaved)));

        // An unchanged unusable map does not force a read.
        Assert.False(SyncRunner.RequiresFullSalesRead(2, taxUnusable,
            new SalesCopyState(CopyCurrent: true, SavedSignatures: withoutTaxSaved)));

        // Same for pharmacy.type.
        var typeUsableRoot = MergedExampleJson();
        typeUsableRoot["entities"]!["pharmacy"]!["type"]!["status"] = "confirmed";
        var typeWithoutRoot = MergedExampleJson();
        typeWithoutRoot["entities"]!["pharmacy"]!["type"]!["status"] = "unknown";
        var typeWithoutSaved = Signatures(MappingFrom(typeWithoutRoot, isProduction: false));
        Assert.True(SyncRunner.RequiresFullSalesRead(2,
            MappingFrom(typeUsableRoot, isProduction: false),
            new SalesCopyState(CopyCurrent: true, SavedSignatures: typeWithoutSaved)));
        Assert.False(SyncRunner.RequiresFullSalesRead(2,
            MappingFrom(typeWithoutRoot, isProduction: false),
            new SalesCopyState(CopyCurrent: true, SavedSignatures: typeWithoutSaved)));
    }

    [Fact]
    public void The_marker_requires_every_mapped_sales_entity_to_be_loaded_not_just_one()
    {
        var map = MappingFrom(MergedExampleJson(), isProduction: false);

        var allLoaded = new Dictionary<string, TableSyncState>(StringComparer.Ordinal)
        {
            [LogicalTables.Pharmacy] = new("1", DateTimeOffset.UtcNow),
            [LogicalTables.SalesRepresentative] = new("1", DateTimeOffset.UtcNow),
            [LogicalTables.SalesInvoice] = new("1", DateTimeOffset.UtcNow),
            [LogicalTables.SalesReturn] = new("1", DateTimeOffset.UtcNow),
            [LogicalTables.SalesLine] = new("1", DateTimeOffset.UtcNow),
            [LogicalTables.SalesReturnLine] = new("1", DateTimeOffset.UtcNow),
        };
        Assert.True(SyncRunner.CanMarkSalesCopyCurrent(map,
            table => allLoaded.TryGetValue(table, out var state) ? state : TableSyncState.Unloaded));

        foreach (var table in allLoaded.Keys.ToList())
        {
            var oneMissing = new Dictionary<string, TableSyncState>(allLoaded, StringComparer.Ordinal)
            {
                [table] = TableSyncState.Unloaded,
            };
            Assert.False(SyncRunner.CanMarkSalesCopyCurrent(map, name => oneMissing[name]),
                $"{table} missing full load must not advance the marker");
        }

        // A Release-1-only map never advances the marker.
        var release1 = MergedExampleJson();
        foreach (var name in new[] { "pharmacy", "salesRepresentative", "salesInvoice", "salesReturn", "salesLine", "salesReturnLine" })
        {
            release1["entities"]!.AsObject().Remove(name);
        }

        Assert.False(SyncRunner.CanMarkSalesCopyCurrent(MappingFrom(release1, isProduction: false),
            _ => new TableSyncState("1", DateTimeOffset.UtcNow)));
    }

    [Fact]
    public void Filter_value_zero_and_zero_point_zero_produce_the_same_canonical_signature()
    {
        var zeroRoot = MergedExampleJson();
        zeroRoot["entities"]!["salesReturn"]!["filter"]![1]!["value"] = 0;
        var zeroText = zeroRoot.ToJsonString();
        var zeroPointZeroText = zeroText.Replace("\"value\":0", "\"value\":0.0", StringComparison.Ordinal);
        Assert.NotEqual(zeroText, zeroPointZeroText);

        var zeroMap = MappingFrom(JsonNode.Parse(zeroText)!.AsObject(), isProduction: false);
        var zeroPointZeroMap = MappingFrom(JsonNode.Parse(zeroPointZeroText)!.AsObject(), isProduction: false);
        var zeroSignature = Signatures(zeroMap)[LogicalTables.SalesReturn];
        var zeroPointZeroSignature = Signatures(zeroPointZeroMap)[LogicalTables.SalesReturn];

        Assert.Equal(zeroSignature, zeroPointZeroSignature);
        Assert.True(SalesCopySignatures.Equal(zeroSignature, zeroPointZeroSignature));
        Assert.Contains("\"value\":0", zeroSignature, StringComparison.Ordinal);
        Assert.DoesNotContain("0.0", zeroSignature, StringComparison.Ordinal);

        var copy = new SalesCopyState(CopyCurrent: true, SavedSignatures: Signatures(zeroMap));
        Assert.False(SyncRunner.RequiresFullSalesRead(2, zeroPointZeroMap, copy));
    }
}
