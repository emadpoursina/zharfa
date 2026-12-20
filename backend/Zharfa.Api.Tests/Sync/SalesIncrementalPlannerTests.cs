namespace Zharfa.Api.Tests.Sync;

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
}
