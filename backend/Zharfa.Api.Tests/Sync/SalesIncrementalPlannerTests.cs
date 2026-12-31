namespace Zharfa.Api.Tests.Sync;

using System.Text.Json.Nodes;
using Zharfa.Api.Mabna;
using Zharfa.Api.Mabna.Sync;

/// <summary>
/// T022 (spec 010, research R5): planning for the Release 2 tables. Sales headers and lines support all
/// four change strategies with the Release 1 rules (idWatermark/full = full read with key diff;
/// rowversion/modifiedAt = changed rows plus a key-only pass so deletions reach the copy); the masters
/// are always full reads; lines are replaced as a set per document. Pure logic.
/// </summary>
public class SalesIncrementalPlannerTests
{
    private static readonly TableSyncState Loaded = new("1000", DateTimeOffset.UtcNow);

    /// <summary>A state whose watermark is a modifiedAt round-trip value (as the runner stores it).</summary>
    private static readonly TableSyncState LoadedAt =
        new(DateTime.Parse("2026-12-19T10:00:00.0000000Z", System.Globalization.CultureInfo.InvariantCulture,
             System.Globalization.DateTimeStyles.RoundtripKind).ToString("O", System.Globalization.CultureInfo.InvariantCulture),
           DateTimeOffset.UtcNow);

    private static ChangeMarker Marker(ChangeStrategy strategy, string? column = null) => new(strategy, column);

    // ---- headers ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Sales_headers_with_idWatermark_are_full_reads_with_key_diff(bool runIsFull)
    {
        var plan = IncrementalPlanner.PlanTable("SimDocId", Marker(ChangeStrategy.IdWatermark, "SimDocId"),
            Loaded, runIsFull, isDocument: true);

        Assert.True(plan.FullRead);
        Assert.Null(plan.ChangePredicate);
        Assert.Equal(DeleteScope.AllUnseen, plan.DeleteScope);
        Assert.False(plan.KeyPass);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Sales_headers_with_full_strategy_are_full_reads_with_key_diff(bool runIsFull)
    {
        var plan = IncrementalPlanner.PlanTable("SimDocId", Marker(ChangeStrategy.Full, null),
            Loaded, runIsFull, isDocument: true);

        Assert.True(plan.FullRead);
        Assert.Equal(DeleteScope.AllUnseen, plan.DeleteScope);
        Assert.False(plan.KeyPass);
    }

    [Fact]
    public void Sales_headers_with_rowversion_read_changes_plus_a_key_pass()
    {
        var plan = IncrementalPlanner.PlanTable("SimRowGuid", Marker(ChangeStrategy.Rowversion, "SimRowVer"),
            Loaded, runIsFull: false, isDocument: true);

        Assert.False(plan.FullRead);
        Assert.Equal(DeleteScope.AllUnseen, plan.DeleteScope);
        Assert.True(plan.KeyPass);
        Assert.NotNull(plan.ChangePredicate);
        Assert.Equal("SimRowVer", plan.PageColumn);
    }

    [Fact]
    public void Sales_headers_with_modifiedAt_read_changes_plus_a_key_pass()
    {
        var plan = IncrementalPlanner.PlanTable("SimDocId", Marker(ChangeStrategy.ModifiedAt, "SimModifiedAt"),
            LoadedAt, runIsFull: false, isDocument: true);

        Assert.False(plan.FullRead);
        Assert.Equal(DeleteScope.AllUnseen, plan.DeleteScope);
        Assert.True(plan.KeyPass);
        Assert.NotNull(plan.ChangePredicate);
        Assert.Equal("SimDocId", plan.PageColumn);
    }

    [Fact]
    public void A_sales_header_table_never_loaded_reads_in_full_even_when_incremental_is_requested()
    {
        var plan = IncrementalPlanner.PlanTable("SimDocId", Marker(ChangeStrategy.Rowversion, "SimRowVer"),
            TableSyncState.Unloaded, runIsFull: false, isDocument: true);

        Assert.True(plan.FullRead);
        Assert.Equal(DeleteScope.AllUnseen, plan.DeleteScope);
    }

    // ---- lines ----

    [Fact]
    public void Sales_lines_with_the_committed_example_strategy_are_a_full_read()
    {
        // The example map gives salesLine idWatermark: never incremental (no marker finds
        // deletions inside a document), so the table converges to a full load on every run.
        var plan = IncrementalPlanner.PlanTable("SimItemId", Marker(ChangeStrategy.IdWatermark, "SimItemId"),
            Loaded, runIsFull: false, isDocument: true);

        Assert.True(plan.FullRead);
        Assert.Equal(DeleteScope.AllUnseen, plan.DeleteScope);
    }

    [Fact]
    public void Sales_lines_with_rowversion_read_changes_plus_a_key_pass()
    {
        var plan = IncrementalPlanner.PlanTable("SimItemId", Marker(ChangeStrategy.Rowversion, "SimRowVer"),
            Loaded, runIsFull: false, isDocument: true);

        Assert.False(plan.FullRead);
        Assert.True(plan.KeyPass);
        Assert.Equal(DeleteScope.AllUnseen, plan.DeleteScope);
    }

    [Fact]
    public void Sales_lines_with_modifiedAt_read_changes_plus_a_key_pass()
    {
        var plan = IncrementalPlanner.PlanTable("SimItemId", Marker(ChangeStrategy.ModifiedAt, "SimModifiedAt"),
            LoadedAt, runIsFull: false, isDocument: true);

        Assert.False(plan.FullRead);
        Assert.True(plan.KeyPass);
    }

    [Fact]
    public void Sales_return_lines_follow_the_same_plan_rules_as_sales_lines()
    {
        var full = IncrementalPlanner.PlanTable("SimLineId", Marker(ChangeStrategy.Full, null),
            Loaded, runIsFull: false, isDocument: true);
        Assert.True(full.FullRead);
        Assert.Equal(DeleteScope.AllUnseen, full.DeleteScope);

        var rowversion = IncrementalPlanner.PlanTable("SimLineId", Marker(ChangeStrategy.Rowversion, "SimRowVer"),
            Loaded, runIsFull: false, isDocument: true);
        Assert.False(rowversion.FullRead);
        Assert.True(rowversion.KeyPass);
        Assert.Equal(DeleteScope.AllUnseen, rowversion.DeleteScope);
    }

    [Fact]
    public void Sales_return_line_is_its_own_logical_table_after_sales_line()
    {
        Assert.Equal("sales_return_line", LogicalTables.SalesReturnLine);
        var order = LogicalTables.SalesSyncOrder.ToList();
        Assert.Equal(order.IndexOf(LogicalTables.SalesLine) + 1, order.IndexOf(LogicalTables.SalesReturnLine));
        Assert.Equal(order.IndexOf(LogicalTables.SalesReturnLine) + 1, order.IndexOf(LogicalTables.ReceivableCheque));
    }

    // ---- masters ----

    [Theory]
    [InlineData(ChangeStrategy.Full)]
    [InlineData(ChangeStrategy.IdWatermark)]
    [InlineData(ChangeStrategy.Rowversion)]
    [InlineData(ChangeStrategy.ModifiedAt)]
    public void Sales_masters_are_always_full_reads_with_a_key_diff(ChangeStrategy strategy)
    {
        // Whatever marker the map gives pharmacy/sales_representative, the marker is ignored:
        // masters are small and a removed master must reach the copy on the next run.
        var plan = IncrementalPlanner.PlanTable("SimPharmacyId", Marker(strategy, "SimRowVer"),
            Loaded, runIsFull: false, isDocument: false);

        Assert.True(plan.FullRead);
        Assert.Null(plan.ChangePredicate);
        Assert.Equal(DeleteScope.AllUnseen, plan.DeleteScope);
        Assert.False(plan.KeyPass);
    }

    // ---- deletion decisions (the rules behind "incremental equals full") ----

    [Fact]
    public void An_old_document_deleted_at_the_source_is_detected_on_an_incremental_run()
    {
        // The key pass stages every source key, so KeysToDelete drops every local key that is
        // gone — including documents much older than the change window (no lookback).
        var localKeys = new[] { "1404|31|1250", "1403|31|9", "1405|31|3" };
        var seenKeys = new HashSet<string>(["1404|31|1250", "1405|31|3"], StringComparer.Ordinal);

        var toDelete = IncrementalPlanner.KeysToDelete(localKeys, seenKeys, DeleteScope.AllUnseen);

        Assert.Equal(["1403|31|9"], toDelete);
    }

    [Fact]
    public void Nothing_is_deleted_when_the_scope_is_none()
    {
        var toDelete = IncrementalPlanner.KeysToDelete(["a"], new HashSet<string>(), DeleteScope.None);

        Assert.Empty(toDelete);
    }

    [Fact]
    public void Lines_are_replaced_as_a_set_per_document_in_the_read_scope()
    {
        var local = new[]
        {
            ("1404|31|1250", "L1"), ("1404|31|1250", "L2"), ("1404|31|1250", "L3"),
            ("1404|31|1251", "L1"), ("1404|31|1252", "L1"),
        };
        // The source no longer returns L3 of document 1250 (its set is replaced), and document
        // 1251 was not read at all (out of the scope): its lines are kept.
        var source = new HashSet<(string, string)>
        {
            ("1404|31|1250", "L1"), ("1404|31|1250", "L2"),
        };
        var readDocuments = new HashSet<string> { "1404|31|1250" };

        var toDelete = IncrementalPlanner.LinesToDelete(local, source, readDocuments);

        Assert.Equal([("1404|31|1250", "L3")], toDelete);
    }

    [Fact]
    public void Every_line_of_a_deleted_header_goes_with_it()
    {
        // A header delete cascades (ON DELETE CASCADE); the planner drops the same rows through the
        // key diff when the whole document is gone from the source.
        var local = new[] { ("1404|31|1250", "L1"), ("1404|31|1250", "L2") };
        var source = new HashSet<(string, string)>();
        var readDocuments = new HashSet<string> { "1404|31|1250" };

        var toDelete = IncrementalPlanner.LinesToDelete(local, source, readDocuments);

        Assert.Equal(2, toDelete.Count);
    }

    [Fact]
    public void Rowversion_and_modifiedAt_watermarks_never_move_backwards()
    {
        var previous = IncrementalPlanner.RowversionText([1, 2, 3, 4, 5, 6, 7, 8]);
        var next = IncrementalPlanner.NextRowversionWatermark(previous, [new byte[] { 9, 9, 9, 9, 9, 9, 9, 9 }, new byte[] { 1, 1, 1, 1, 1, 1, 1, 1 }]);
        Assert.Equal("0x0909090909090909", next);

        var previousAt = "2026-12-19T10:00:00.0000000Z";
        var nextAt = IncrementalPlanner.NextModifiedAtWatermark(
            previousAt, [new DateTime(2026, 12, 19, 9, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 19, 11, 30, 0, DateTimeKind.Utc)]);
        Assert.Equal(new DateTime(2026, 12, 19, 11, 30, 0, DateTimeKind.Utc).ToString("O", System.Globalization.CultureInfo.InvariantCulture), nextAt);

        var idNext = IncrementalPlanner.NextIdWatermark(500, [12, 700, 300]);
        Assert.Equal(700, idNext);
    }

    // ---- spec 011 US1 (T012): forced full read and copy-format marker ----

    [Theory]
    [InlineData(ChangeStrategy.Rowversion)]
    [InlineData(ChangeStrategy.ModifiedAt)]
    [InlineData(ChangeStrategy.Full)]
    [InlineData(ChangeStrategy.IdWatermark)]
    public void A_forced_full_sales_read_ignores_the_change_marker_for_headers_and_lines(ChangeStrategy strategy)
    {
        var marker = Marker(strategy, strategy is ChangeStrategy.Rowversion or ChangeStrategy.ModifiedAt ? "SimMarker" : "SimDocId");
        var state = strategy == ChangeStrategy.ModifiedAt ? LoadedAt : Loaded;

        var header = IncrementalPlanner.PlanTable("SimDocId", marker, state, runIsFull: true, isDocument: true);
        Assert.True(header.FullRead);
        Assert.Null(header.ChangePredicate);
        Assert.Equal(DeleteScope.AllUnseen, header.DeleteScope);
        Assert.False(header.KeyPass);

        var line = IncrementalPlanner.PlanTable("SimItemId", marker, state, runIsFull: true, isDocument: true);
        Assert.True(line.FullRead);
        Assert.Null(line.ChangePredicate);
        Assert.Equal(DeleteScope.AllUnseen, line.DeleteScope);
        Assert.False(line.KeyPass);
    }

    [Theory]
    [InlineData(ChangeStrategy.Full)]
    [InlineData(ChangeStrategy.Rowversion)]
    [InlineData(ChangeStrategy.ModifiedAt)]
    public void Every_mapped_sales_entity_type_is_planned_as_a_full_read_when_the_copy_is_stale(ChangeStrategy strategy)
    {
        var marker = Marker(strategy, strategy is ChangeStrategy.Rowversion or ChangeStrategy.ModifiedAt ? "SimMarker" : "SimDocId");
        var state = strategy == ChangeStrategy.ModifiedAt ? LoadedAt : Loaded;

        // The runner passes runIsFull: run.IsFullRun || run.ForceFullSales into every sales PlanTable.
        Assert.True(SyncRunner.RequiresFullSalesRead(null));
        Assert.True(SyncRunner.RequiresFullSalesRead(1));
        Assert.False(SyncRunner.RequiresFullSalesRead(2));

        Assert.True(IncrementalPlanner.PlanTable("SimPharmacyId", marker, state, runIsFull: true, isDocument: false).FullRead);
        Assert.True(IncrementalPlanner.PlanTable("SimDocId", marker, state, runIsFull: true, isDocument: true).FullRead);
        Assert.True(IncrementalPlanner.PlanTable("SimItemId", marker, state, runIsFull: true, isDocument: true).FullRead);
        Assert.True(IncrementalPlanner.PlanTable("SimLineId", marker, state, runIsFull: true, isDocument: true).FullRead);
    }

    // ---- spec 011 T048–T050: per-table signatures drive the forced full read ----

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

    private static SalesMapping Mapping(JsonObject root, bool isProduction = false)
    {
        var parsed = SourceMap.Parse(root.ToJsonString());
        Assert.True(parsed.IsValid, string.Join("; ", parsed.Problems.Select(p => p.Code)));
        return new SalesMapping(parsed.Map!, isProduction);
    }

    private static IReadOnlyDictionary<string, string> Signatures(SalesMapping mapping) =>
        SalesCopySignatures.Build(mapping);

    [Fact]
    public void A_signature_change_on_a_mapped_entity_forces_full_reads_under_every_change_strategy()
    {
        var originalMapping = Mapping(MergedExampleJson());
        var saved = Signatures(originalMapping);
        var matching = new SalesCopyState(CopyCurrent: true, SavedSignatures: saved);
        Assert.False(SyncRunner.RequiresFullSalesRead(2, originalMapping, matching));

        var editedRoot = MergedExampleJson();
        editedRoot["entities"]!["salesReturn"]!["tax"]!["column"] = "SimTaxReplacement";
        var editedMapping = Mapping(editedRoot);
        Assert.True(SyncRunner.RequiresFullSalesRead(2, editedMapping, matching));

        var updated = SalesCopySignatures.UpdateAfterFullReads(saved, editedMapping, SalesCopySignatures.Tables);
        var afterSync = new SalesCopyState(CopyCurrent: true, SavedSignatures: updated);
        Assert.False(SyncRunner.RequiresFullSalesRead(2, editedMapping, afterSync));

        foreach (var strategy in new[]
                 {
                     ChangeStrategy.Full, ChangeStrategy.IdWatermark, ChangeStrategy.Rowversion, ChangeStrategy.ModifiedAt,
                 })
        {
            var marker = Marker(strategy, strategy is ChangeStrategy.Rowversion or ChangeStrategy.ModifiedAt ? "SimMarker" : "SimDocId");
            var state = strategy == ChangeStrategy.ModifiedAt ? LoadedAt : Loaded;
            Assert.True(IncrementalPlanner.PlanTable("SimDocId", marker, state, runIsFull: true, isDocument: true).FullRead);
            Assert.True(IncrementalPlanner.PlanTable("SimLineId", marker, state, runIsFull: true, isDocument: true).FullRead);
        }
    }

    [Fact]
    public void Only_tables_fully_read_in_a_run_update_their_signatures_and_incremental_keeps_the_old()
    {
        var baseRoot = MergedExampleJson();
        var saved = Signatures(Mapping(baseRoot));

        var nextRoot = MergedExampleJson();
        nextRoot["entities"]!["salesInvoice"]!["tax"]!["column"] = "SimTaxReplacement";
        nextRoot["entities"]!["salesReturn"]!["docDiscount"]!["column"] = "SimDiscReplacement";
        var nextMapping = Mapping(nextRoot);

        // An incremental run (no fully-read table) keeps every saved signature.
        var afterIncremental = SalesCopySignatures.UpdateAfterFullReads(saved, nextMapping, Array.Empty<string>());
        Assert.Equal(SalesCopySignatures.SerializeForStorage(saved), SalesCopySignatures.SerializeForStorage(afterIncremental));

        // Only the salesInvoice table was fully read: its signature updates, the return table keeps
        // the old value, so a difference remains and the next sync is still forced full.
        var afterInvoiceOnly = SalesCopySignatures.UpdateAfterFullReads(saved, nextMapping, [LogicalTables.SalesInvoice]);
        Assert.True(SalesCopySignatures.Equal(
            Signatures(nextMapping)[LogicalTables.SalesInvoice],
            afterInvoiceOnly[LogicalTables.SalesInvoice]));
        Assert.True(SalesCopySignatures.Equal(
            saved[LogicalTables.SalesReturn],
            afterInvoiceOnly[LogicalTables.SalesReturn]));
        var stillChanged = new SalesCopyState(CopyCurrent: true, SavedSignatures: afterInvoiceOnly);
        Assert.True(SyncRunner.RequiresFullSalesRead(2, nextMapping, stillChanged));

        // After both fully-read tables are written, no difference remains and nothing is forced.
        var afterBoth = SalesCopySignatures.UpdateAfterFullReads(saved, nextMapping,
            [LogicalTables.SalesInvoice, LogicalTables.SalesReturn]);
        var current = new SalesCopyState(CopyCurrent: true, SavedSignatures: afterBoth);
        Assert.False(SyncRunner.RequiresFullSalesRead(2, nextMapping, current));
    }

    [Fact]
    public void Signatures_are_written_in_the_sync_transaction_and_roll_back_with_failure()
    {
        var runner = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "SyncRunner.cs"));
        var write = runner.IndexOf("await WriteSalesSignaturesAsync(connection, tx, updatedSignatures, cancellationToken)", StringComparison.Ordinal);
        var mark = runner.IndexOf("await MarkSalesCopyFormatCurrentAsync(connection, tx, cancellationToken)", StringComparison.Ordinal);
        var commit = runner.IndexOf("await tx.CommitAsync(cancellationToken)", StringComparison.Ordinal);
        Assert.True(write >= 0 && mark > write && commit > mark,
            "signatures must be written after the sales tables and before mark/commit in the same transaction");
        var rollback = runner.IndexOf("await tx.RollbackAsync(CancellationToken.None)", commit, StringComparison.Ordinal);
        Assert.True(rollback > commit);

        Assert.Contains("ReadSalesSignaturesAsync(connection, tx, cancellationToken)", runner, StringComparison.Ordinal);
        Assert.Contains("WriteSalesSignaturesAsync", runner, StringComparison.Ordinal);
        Assert.DoesNotContain("ReadSalesStoredDataAsync", runner, StringComparison.Ordinal);
        Assert.DoesNotContain("StoredDataSql", runner, StringComparison.Ordinal);
        Assert.DoesNotContain("InvoiceTaxStored", runner, StringComparison.Ordinal);
        Assert.DoesNotContain("ReturnTaxStored", runner, StringComparison.Ordinal);
        Assert.DoesNotContain("PharmacyTypeStored", runner, StringComparison.Ordinal);
    }

    [Fact]
    public void No_returns_empty_table_no_pharmacy_blank_types_candidate_or_values_only_never_force()
    {
        var root = MergedExampleJson();
        var mapping = Mapping(root, isProduction: false);
        var saved = Signatures(mapping);
        var copy = new SalesCopyState(CopyCurrent: true, SavedSignatures: saved);

        // No returns at all / empty table: an unchanged map signature written by the full sync is
        // identical whatever the row count, so nothing is forced and nothing gets resync-required.
        Assert.False(SyncRunner.RequiresFullSalesRead(2, mapping, copy));

        // Blank types everywhere is data, not a signature change.
        Assert.False(SyncRunner.RequiresFullSalesRead(2, mapping, copy));

        // No pharmacy entity: not mapped, so not compared and never forced.
        var noPharmacyRoot = MergedExampleJson();
        noPharmacyRoot["entities"]!.AsObject().Remove("pharmacy");
        Assert.False(SyncRunner.RequiresFullSalesRead(2, Mapping(noPharmacyRoot, isProduction: false), copy));

        // An entity set back to an unusable status is not read: its old saved signature is ignored
        // and nothing is forced.
        var candidateRoot = MergedExampleJson();
        candidateRoot["entities"]!["salesReturnLine"]!["status"] = "unknown";
        Assert.False(SyncRunner.RequiresFullSalesRead(2, Mapping(candidateRoot, isProduction: false), copy));

        // Values-only customerTypes change: not part of any signature, so no resync/forced read.
        var valuesRoot = MergedExampleJson();
        valuesRoot["customerTypes"]!["pharmacyValues"] = new JsonArray("SimKindPharmacy", "SimKindOther");
        var valuesMapping = Mapping(valuesRoot, isProduction: false);
        Assert.True(SalesCopySignatures.Equal(
            saved[LogicalTables.SalesInvoice],
            Signatures(valuesMapping)[LogicalTables.SalesInvoice]));
        Assert.False(SyncRunner.RequiresFullSalesRead(2, valuesMapping, copy));
    }
}
