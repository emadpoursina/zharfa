namespace Zharfa.Api.Tests.Sync;

using System.Text.RegularExpressions;
using Zharfa.Api.DataQuality;

/// <summary>
/// T094 regression (pr-review C1, FR-008/FR-025): migration 0012 adds
/// mabna.sales_line.product_id → mabna.product with no ON DELETE action, but the Release 1
/// product delete path detached only purchase_line — so a product with at least one synced
/// sales line that drops out of the product source failed the product DELETE with
/// sales_line_product_id_fkey, rolled back the single sync transaction and wedged every later
/// "Sync now" for both releases. The fix mirrors the purchase_line detach; these tests pin it
/// the same way the T076 pharmacy-optional fix is pinned (the suite runs with no database, so
/// the runner's own source — the same file the API compiles — is the evidence, together with
/// migration 0012's FK inventory and 0013's unknown-product bucket).
/// </summary>
public class SalesLineProductDetachTests
{
    private static readonly string Runner =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "SyncRunner.cs"));

    private static readonly string Migration0012 =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "migrations", "0012_real_sales_sync.sql"));

    private static readonly string Migration0013 =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "migrations", "0013_sales_kpis.sql"));

    private static string Normalize(string text) =>
        Regex.Replace(text, @"\s+", " ").Trim();

    /// <summary>Extracts the raw SQL body of a private const string … = """ … """ member.</summary>
    private static string SqlConstBody(string source, string name)
    {
        var declaration = $"private const string {name} = \"\"\"";
        var start = source.IndexOf(declaration, StringComparison.Ordinal);
        Assert.True(start >= 0, $"{name} is not declared in SyncRunner.cs");

        var bodyStart = start + declaration.Length;
        var end = source.IndexOf("\"\"\";", bodyStart, StringComparison.Ordinal);
        Assert.True(end >= 0, $"{name} body is not a closed raw string");

        return source[bodyStart..end];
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

    /// <summary>One foreign-key column of a 0012 CREATE TABLE: (table, column, master, cascade).</summary>
    private static List<(string Table, string Column, string Master, bool Cascade)> ForeignKeys(string migration)
    {
        var keys = new List<(string Table, string Column, string Master, bool Cascade)>();
        string? table = null;
        foreach (var line in migration.Split('\n'))
        {
            var create = Regex.Match(line, @"CREATE TABLE IF NOT EXISTS mabna\.(\w+)\s*\(");
            if (create.Success)
            {
                table = create.Groups[1].Value;
                continue;
            }

            var fk = Regex.Match(line,
                @"^\s*(\w+)\s+bigint\s+(?:NULL|NOT NULL)\s+REFERENCES\s+mabna\.(\w+)\(\w+\)( ON DELETE CASCADE)?\s*,?\s*$");
            if (fk.Success && table is not null)
            {
                keys.Add((table, fk.Groups[1].Value, fk.Groups[2].Value, fk.Groups[3].Success));
            }
        }

        return keys;
    }

    [Fact]
    public void The_product_delete_path_detaches_sales_lines_before_deleting_the_product()
    {
        // The exact regression: the product master delete path must run a sales_line detach between
        // the existing purchase_line detach and the product DELETE, so a product referenced by at
        // least one synced sales line is deleted (its lines detached to the unknown product first)
        // instead of failing the whole run.
        var purchaseDetach = Runner.IndexOf("Cmd(run.Connection, run.Tx, DetachProductSql)", StringComparison.Ordinal);
        var salesDetach = Runner.IndexOf("Cmd(run.Connection, run.Tx, DetachSalesLineProductSql)", StringComparison.Ordinal);
        var productDelete = Runner.IndexOf("Cmd(run.Connection, run.Tx, DeleteProductSql)", StringComparison.Ordinal);

        Assert.True(purchaseDetach >= 0, "the purchase_line detach is missing from the product delete path");
        Assert.True(salesDetach >= 0, "the sales_line detach is missing from the product delete path");
        Assert.True(productDelete >= 0, "the product delete is missing");

        Assert.True(purchaseDetach < salesDetach, "the sales_line detach must run with the product detach, before the delete");
        Assert.True(salesDetach < productDelete, "the sales_line detach must run before the product delete");

        // Exactly one execution each: a second copy (or none) reintroduces the wedge.
        Assert.Equal(1, CountOccurrences(Runner, "Cmd(run.Connection, run.Tx, DetachSalesLineProductSql)"));
        Assert.Equal(1, CountOccurrences(Runner, "private const string DetachSalesLineProductSql"));
    }

    [Fact]
    public void The_sales_line_detach_is_the_purchase_line_detach_twin_and_covers_the_delete_set()
    {
        // The detach must null sales_line.product_id for exactly the products the delete removes:
        // the bodies are identical apart from purchase_line → sales_line, so the absent-from-
        // stage_product product set cannot drift from DeleteProductSql's set.
        var purchaseBody = Normalize(SqlConstBody(Runner, "DetachProductSql"));
        var salesBody = Normalize(SqlConstBody(Runner, "DetachSalesLineProductSql"));
        var deleteBody = Normalize(SqlConstBody(Runner, "DeleteProductSql"));

        Assert.Equal(purchaseBody.Replace("purchase_line", "sales_line"), salesBody);
        Assert.StartsWith("UPDATE mabna.sales_line SET product_id = NULL", salesBody);
        Assert.Contains("NOT EXISTS (SELECT 1 FROM stage_product", salesBody);

        // The delete removes the same absent-from-stage_product products the detach just cleared.
        Assert.Contains("DELETE FROM mabna.product", deleteBody);
        Assert.Contains("NOT EXISTS (SELECT 1 FROM stage_product", deleteBody);
    }

    [Fact]
    public void Every_0012_foreign_key_without_cascade_has_a_detach_and_delete_path_in_the_runner()
    {
        // C1's sweep, committed as a guard: every FK 0012 adds from a Release 2 table to a master
        // (product, pharmacy, sales_representative) has no ON DELETE action and so needs a detach
        // step; the one FK with ON DELETE CASCADE (sales_line.document_id) deletes with its header.
        var keys = ForeignKeys(Migration0012);

        Assert.Equal(6, keys.Count);
        var cascades = keys.Where(k => k.Cascade).ToList();
        Assert.Single(cascades);
        Assert.Equal(("sales_line", "document_id", "sales_document"), (cascades[0].Table, cascades[0].Column, cascades[0].Master));

        foreach (var (table, column, master, _) in keys.Where(k => !k.Cascade))
        {
            Assert.Contains($"UPDATE mabna.{table} SET {column} = NULL", Runner);
            Assert.Contains($"DELETE FROM mabna.{master}", Runner);
        }
    }

    [Fact]
    public void The_product_delete_path_detaches_and_relink_restores_sales_return_lines_too()
    {
        var invoiceDetach = Runner.IndexOf("Cmd(run.Connection, run.Tx, DetachSalesLineProductSql)", StringComparison.Ordinal);
        var returnDetach = Runner.IndexOf("Cmd(run.Connection, run.Tx, DetachSalesReturnLineProductSql)", StringComparison.Ordinal);
        var productDelete = Runner.IndexOf("Cmd(run.Connection, run.Tx, DeleteProductSql)", StringComparison.Ordinal);

        Assert.True(invoiceDetach >= 0 && returnDetach > invoiceDetach && productDelete > returnDetach,
            "the sales_return_line detach must run beside the sales_line detach before the product delete");
        Assert.Equal(1, CountOccurrences(Runner, "Cmd(run.Connection, run.Tx, DetachSalesReturnLineProductSql)"));
        Assert.Equal(1, CountOccurrences(Runner, "private const string DetachSalesReturnLineProductSql"));

        var invoiceBody = Normalize(SqlConstBody(Runner, "DetachSalesLineProductSql"));
        var returnBody = Normalize(SqlConstBody(Runner, "DetachSalesReturnLineProductSql"));
        Assert.Equal(invoiceBody.Replace("sales_line", "sales_return_line"), returnBody);
        Assert.StartsWith("UPDATE mabna.sales_return_line SET product_id = NULL", returnBody);

        // Relink restores the product id for both line tables from product_source_key.
        Assert.Contains("\"UPDATE mabna.sales_return_line l \" +", Runner);
        Assert.Contains("\"UPDATE mabna.sales_line l \" +", Runner);
        Assert.Equal(2, CountOccurrences(Runner,
            "\"SET product_id = (SELECT pr.product_id FROM mabna.product pr WHERE pr.source_key = l.product_source_key) \" +"));
        Assert.Equal(2, CountOccurrences(Runner,
            "\"WHERE l.product_id IS DISTINCT FROM (SELECT pr.product_id FROM mabna.product pr WHERE pr.source_key = l.product_source_key)\","));


        // 0015 adds the sales_return_line.product_id FK without cascade, so the detach is required.
        var migration = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "migrations", "0015_sales_returns_and_tax.sql"));
        Assert.Contains("product_id bigint NULL REFERENCES mabna.product(product_id)", migration);
    }

    [Fact]
    public void ADetached_sales_line_counts_under_the_unknown_product_bucket_and_rule()
    {
        // A detached line (product_id NULL) is a data-quality row and the «نامشخص» bucket, never a
        // sync failure: the rule exists in the catalog, 0013's top-products branch renders the NULL
        // product as «نامشخص», and the line keeps product_source_key so RelinkAsync restores the
        // link when the product returns to the source.
        Assert.NotNull(DataQualityCatalog.Find(DataQualityCatalog.SalesLineUnknownProduct));
        Assert.True(DataQualityCatalog.IsIssueType(DataQualityCatalog.SalesLineUnknownProduct));

        Assert.Contains("coalesce(p.name_fa, 'نامشخص')", Migration0013);
        Assert.Contains("g.product_id IS NULL", Migration0013);

        Assert.Contains(
            "SET product_id = (SELECT pr.product_id FROM mabna.product pr WHERE pr.source_key = l.product_source_key)",
            Runner);
    }
}
