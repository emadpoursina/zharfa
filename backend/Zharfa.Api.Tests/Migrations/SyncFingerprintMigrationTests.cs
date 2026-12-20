namespace Zharfa.Api.Tests.Migrations;

/// <summary>
/// T078 regression (critic C3, FR-025): 0013_sales_kpis.sql rebuilds mabna.fn_sync_fingerprint()
/// and must carry the Release 1 body verbatim from the latest Release 1 definition
/// (0007_purchasing_reports.sql — vendor.code, product.drug_group_key and the product_category
/// branch), then the seven Release 2 branches. Rebuilding from the older 0006 body silently
/// dropped columns from the sync fingerprint hashes, so a resync after upgrade stopped
/// detecting those changes.
/// </summary>
public class SyncFingerprintMigrationTests
{
    private static readonly string Migration0007 =
        Path.Combine(AppContext.BaseDirectory, "migrations", "0007_purchasing_reports.sql");

    private static readonly string Migration0013 =
        Path.Combine(AppContext.BaseDirectory, "migrations", "0013_sales_kpis.sql");

    private static readonly string[] SalesBranches =
        ["pharmacy", "sales_representative", "sales_invoice", "sales_return", "sales_line", "receivable_document", "receivable_cheque"];

    /// <summary>Extracts the SQL body of the fn_sync_fingerprint definition in a migration file.</summary>
    private static string FingerprintBody(string path)
    {
        var text = File.ReadAllText(path);
        var marker = "CREATE OR REPLACE FUNCTION mabna.fn_sync_fingerprint()";
        var start = text.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"fn_sync_fingerprint not found in {Path.GetFileName(path)}");

        var bodyStart = text.IndexOf("AS $$", start, StringComparison.Ordinal);
        Assert.True(bodyStart >= 0, $"fn_sync_fingerprint body start not found in {Path.GetFileName(path)}");
        bodyStart += "AS $$".Length;

        var terminator = text.IndexOf("\n$$;", bodyStart, StringComparison.Ordinal);
        Assert.True(terminator >= 0, $"fn_sync_fingerprint body end not found in {Path.GetFileName(path)}");

        return text[bodyStart..terminator].Trim();
    }

    private static List<string> Branches(string path) =>
        FingerprintBody(path).Split("UNION ALL", StringSplitOptions.RemoveEmptyEntries)
            .Select(b => b.Trim())
            .ToList();

    [Fact]
    public void Every_Release_1_branch_of_0007_is_preserved_verbatim_in_0013()
    {
        var branches13 = Branches(Migration0013);

        foreach (var branch in Branches(Migration0007))
        {
            Assert.Contains(branch, branches13);
        }
    }

    [Fact]
    public void Release_1_branches_come_first_and_in_the_0007_order()
    {
        var branches7 = Branches(Migration0007);
        var branches13 = Branches(Migration0013);

        // 0007 is the latest pre-0013 body: its branches must be a prefix of the 0013 body,
        // in the same order, so no Release 1 branch is reordered or interleaved.
        Assert.True(branches13.Count >= branches7.Count, "0013 dropped Release 1 branches");
        for (var i = 0; i < branches7.Count; i++)
        {
            Assert.Equal(branches7[i], branches13[i]);
        }
    }

    [Fact]
    public void The_Release_1_fingerprint_columns_are_not_lost()
    {
        // The exact regression: the 0006 body lacks these columns, so their presence is what
        // distinguishes a correct rebuild from the dropped-column regression.
        var body13 = FingerprintBody(Migration0013);

        Assert.Contains("is_active_source::text, code)", body13);           // vendor.code (0007)
        Assert.Contains("source_key, name_fa, drug_group_key", body13);      // product.drug_group_key (0007)
        Assert.Contains("SELECT 'product_category'::text", body13);          // product_category branch (0007)
    }

    [Fact]
    public void All_seven_Release_2_branches_are_appended()
    {
        var branches13 = Branches(Migration0013);

        Assert.Equal(Branches(Migration0007).Count + SalesBranches.Length, branches13.Count);

        var names13 = branches13.Select(b => FirstStringLiteral(b)).ToList();
        foreach (var name in SalesBranches)
        {
            Assert.Contains(name, names13);
        }

        // The sales branches follow the Release 1 prefix, keeping the Release 1 branch
        // positions stable for any consumer keyed on branch order.
        var releaseOneCount = Branches(Migration0007).Count;
        Assert.Equal(names13[..releaseOneCount], Branches(Migration0007).Select(FirstStringLiteral));
    }

    [Fact]
    public void The_sales_header_branches_hash_the_synced_representative_in_key_order()
    {
        // T082 regression (critic round 2, US7/AC2, plan: 0013 fn_sync_fingerprint): the sync
        // copies the sales representative onto every mabna.sales_document row (0012) and the
        // Release 1 pattern hashes the header party, so both sales header branches must hash
        // representative_source_key too — else a full load and an incremental load that differ
        // only in the representative compare fingerprint-equal and the full-vs-incremental
        // equality gate of the benchmark (quickstart Flow 10, T057/T059) can falsely pass.
        var branches13 = Branches(Migration0013);

        var salesHeaders = branches13.Where(b => FirstStringLiteral(b) is "sales_invoice" or "sales_return").ToList();
        Assert.Equal(2, salesHeaders.Count);
        foreach (var branch in salesHeaders)
        {
            var flattened = System.Text.RegularExpressions.Regex.Replace(branch, @"\s+", " ");
            Assert.Contains("pharmacy_source_key, representative_source_key, doc_date::text", flattened);
        }

        // The Release 1 header branches stay verbatim: the purchase pattern hashes its own
        // header party (vendor_source_key) and never a representative column.
        var purchaseHeaders = branches13.Where(b => FirstStringLiteral(b) is "purchase_invoice" or "purchase_return").ToList();
        Assert.Equal(2, purchaseHeaders.Count);
        Assert.All(purchaseHeaders, b => Assert.DoesNotContain("representative_source_key", b));
    }

    private static string FirstStringLiteral(string branch)
    {
        var start = branch.IndexOf('\'');
        Assert.True(start >= 0, "branch has no table name literal");
        var end = branch.IndexOf('\'', start + 1);
        Assert.True(end > start, "branch table name literal is unterminated");
        return branch[(start + 1)..end];
    }
}
