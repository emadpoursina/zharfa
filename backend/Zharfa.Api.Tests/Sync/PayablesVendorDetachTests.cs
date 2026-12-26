namespace Zharfa.Api.Tests.Sync;

using System.Text.RegularExpressions;

/// <summary>
/// Migration 0011 adds vendor_id → mabna.vendor with no ON DELETE action to the three payables
/// tables, but the vendor delete path detached only purchase_document — so a vendor with payables
/// that drops out of the vendor source failed the vendor DELETE, rolled back the single sync
/// transaction and blocked every later "Sync now". Same class of bug, and same source-level
/// evidence (the suite runs with no database), as <see cref="SalesLineProductDetachTests"/>.
/// </summary>
public class PayablesVendorDetachTests
{
    private static readonly string Runner =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "SyncRunner.cs"));

    private static readonly string Migration0011 =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "migrations", "0011_vendor_financials.sql"));

    public static TheoryData<string, string> Detaches => new()
    {
        { "payable_document", "DetachVendorPayableDocumentsSql" },
        { "payable_cheque", "DetachVendorPayableChequesSql" },
        { "vendor_payment", "DetachVendorPaymentsSql" },
    };

    private static string Normalize(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    /// <summary>The normalized SQL of a private const string … = """ … """ member of the runner.</summary>
    private static string SqlConst(string name)
    {
        var match = Regex.Match(Runner, $"private const string {name} = \"\"\"(.*?)\"\"\";", RegexOptions.Singleline);
        Assert.True(match.Success, $"{name} is not declared in SyncRunner.cs");
        return Normalize(match.Groups[1].Value);
    }

    /// <summary>The position of the one place the runner executes the named SQL.</summary>
    private static int ExecutedAt(string name)
    {
        var match = Assert.Single(Regex.Matches(
            Runner,
            $@"await using var (\w+) = Cmd\(run\.Connection, run\.Tx, {name}\);\s+(?:return Convert\.ToInt32\()?await \1\.Execute"));
        return match.Index;
    }

    [Theory]
    [MemberData(nameof(Detaches))]
    public void The_vendor_delete_path_detaches_payables_before_deleting_the_vendor(string table, string detach)
    {
        Assert.StartsWith($"UPDATE mabna.{table} SET vendor_id = NULL WHERE", SqlConst(detach));
        Assert.True(ExecutedAt("DetachVendorSql") < ExecutedAt(detach), $"{table} must detach in the vendor delete path");
        Assert.True(ExecutedAt(detach) < ExecutedAt("DeleteVendorSql"), $"{table} must detach before the vendor delete");
    }

    [Theory]
    [MemberData(nameof(Detaches))]
    public void Each_payables_detach_covers_exactly_the_deleted_vendor_set(string table, string detach)
    {
        // Only the table differs from the purchase_document detach, so no vendor the delete removes is
        // missed, a vendor still in the source is untouched, and vendor_source_key is never cleared.
        Assert.Equal(SqlConst("DetachVendorSql").Replace("purchase_document", table), SqlConst(detach));

        const string absentVendors =
            "FROM mabna.vendor v WHERE NOT EXISTS (SELECT 1 FROM stage_vendor s WHERE s.source_key = v.source_key)";
        Assert.Contains(absentVendors, SqlConst(detach));
        Assert.Contains(absentVendors, SqlConst("DeleteVendorSql"));
    }

    [Theory]
    [MemberData(nameof(Detaches))]
    public void A_detached_payables_row_is_relinked_by_its_source_key(string table, string detach)
    {
        Assert.DoesNotContain("vendor_source_key", SqlConst(detach));
        Assert.Matches(
            $@"""UPDATE mabna\.{table} (\w) "" \+\s+""SET vendor_id = \(SELECT v\.vendor_id FROM mabna\.vendor v WHERE v\.source_key = \1\.vendor_source_key\) """,
            Runner);
    }

    [Fact]
    public void Every_0011_foreign_key_has_a_detach_in_the_vendor_delete_path()
    {
        // Inventory guard: a new or changed FK in 0011 must be handled here, not discovered as a wedge.
        var sql = Regex.Replace(Migration0011, "--[^\n]*", string.Empty);
        var keys = Regex.Matches(sql, @"CREATE TABLE IF NOT EXISTS mabna\.(\w+) \((.*?)\n\);", RegexOptions.Singleline)
            .SelectMany(create => Regex
                .Matches(create.Groups[2].Value, @"^\s*(\w+)\s+bigint NULL REFERENCES (mabna\.\w+)\(\w+\),?\s*$", RegexOptions.Multiline)
                .Select(fk => (Table: create.Groups[1].Value, Column: fk.Groups[1].Value, Master: fk.Groups[2].Value)))
            .ToList();

        // Every REFERENCES in the file was parsed, so an FK in another shape cannot slip past the guard.
        Assert.Equal(Regex.Matches(sql, @"\bREFERENCES\b", RegexOptions.IgnoreCase).Count, keys.Count);
        Assert.All(keys, k => Assert.Equal(("vendor_id", "mabna.vendor"), (k.Column, k.Master)));
        Assert.Equal(
            Detaches.Select(row => (string)row[0]).Order(),
            keys.Select(k => k.Table).Order());
    }
}
