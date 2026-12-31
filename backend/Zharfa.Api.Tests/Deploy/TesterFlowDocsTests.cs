using System.Text.RegularExpressions;

namespace Zharfa.Api.Tests.Deploy;

/// <summary>
/// Spec 011 T057: the tester flows and API contract carry the corrected commands and fields —
/// allowlist restart and started-job polling, cast fn_* calls, the issue type field, the Sim
/// capture group, the separate fingerprint/financial snapshots and split Flow 7 assertions.
/// </summary>
public class TesterFlowDocsTests
{
    private static readonly string Quickstart =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "specs", "quickstart.md"));

    private static readonly string Api =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "docs", "contracts-api.md"));

    private static string Normalize(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private static string Flow(string quickstart, string name)
    {
        var start = quickstart.IndexOf("## Flow " + name, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Flow {name} is missing");
        var next = quickstart.IndexOf("\n## Flow ", start + 1, StringComparison.Ordinal);
        return next < 0 ? quickstart[start..] : quickstart[start..next];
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

    [Fact]
    public void Flow2_restarts_the_api_after_each_allowlist_change_and_polls_the_started_job()
    {
        var flow2 = Flow(Quickstart, "2");

        Assert.DoesNotContain(".jobs[0].status", Quickstart, StringComparison.Ordinal);
        Assert.DoesNotContain("curl -s -X POST $A localhost:8080/api/admin/sync/run >/dev/null", Quickstart, StringComparison.Ordinal);
        Assert.Contains("job=$(curl -s -X POST $A localhost:8080/api/admin/sync/run | jq -r '.job.id')", Quickstart, StringComparison.Ordinal);
        Assert.Contains("localhost:8080/api/admin/sync/jobs/$job", Quickstart, StringComparison.Ordinal);

        Assert.Equal(2, Count(flow2, "the allowlist is read at startup only"));
        Assert.Equal(2, Count(flow2, "up -d --build api"));
    }

    [Fact]
    public void Flow2_fingerprint_snapshot_excludes_the_four_tables_and_compares_them_separately()
    {
        var flow2 = Flow(Quickstart, "2");

        var fingerprintLines = flow2.Split('\n')
            .Where(line => line.Contains("fn_sync_fingerprint()", StringComparison.Ordinal))
            .ToList();
        Assert.Equal(2, fingerprintLines.Count);
        foreach (var line in fingerprintLines)
        {
            Assert.DoesNotContain("payable_document", line, StringComparison.Ordinal);
            Assert.DoesNotContain("payable_cheque", line, StringComparison.Ordinal);
            Assert.DoesNotContain("vendor_payment", line, StringComparison.Ordinal);
            Assert.DoesNotContain("payment_allocation", line, StringComparison.Ordinal);
            Assert.Contains("'vendor','product','product_category','purchase_invoice','purchase_return','purchase_line'", line, StringComparison.Ordinal);
        }

        foreach (var table in new[] { "payable_document", "payable_cheque", "vendor_payment", "payment_allocation" })
        {
            Assert.Contains($"from mabna.{table}", flow2, StringComparison.Ordinal);
        }

        Assert.Contains("/tmp/r1_fin_before", flow2, StringComparison.Ordinal);
        Assert.Contains("/tmp/r1_fin_after", flow2, StringComparison.Ordinal);
        Assert.Contains("diff /tmp/r1_fin_before /tmp/r1_fin_after", flow2, StringComparison.Ordinal);
    }

    [Fact]
    public void Flows_4_and_6_cast_every_fn_call_to_its_sql_signature()
    {
        Assert.Contains("mabna.fn_sales_totals(1404::smallint,1::smallint,null,null,'lineAndDocument')", Quickstart, StringComparison.Ordinal);
        Assert.Contains("mabna.fn_active_pharmacies(1404::smallint,1::smallint,array['SimKindPharmacy']::text[])", Quickstart, StringComparison.Ordinal);
        Assert.Contains("mabna.fn_top_sales_pharmacies(1404::smallint,1::smallint,5,'lineAndDocument',array['SimKindPharmacy']::text[])", Quickstart, StringComparison.Ordinal);
        Assert.Contains("mabna.fn_non_pharmacy_net_sales(1404::smallint,1::smallint,'lineAndDocument',array['SimKindPharmacy']::text[])", Quickstart, StringComparison.Ordinal);
        Assert.Contains("mabna.fn_sales_lines(14040101::int,14040131::int,'lineAndDocument')", Quickstart, StringComparison.Ordinal);

        Assert.DoesNotContain("mabna.fn_sales_totals(1404,1,", Quickstart, StringComparison.Ordinal);
        Assert.DoesNotContain("mabna.fn_active_pharmacies(1404,1,", Quickstart, StringComparison.Ordinal);
        Assert.DoesNotContain("mabna.fn_top_sales_pharmacies(1404,1,", Quickstart, StringComparison.Ordinal);
        Assert.DoesNotContain("mabna.fn_non_pharmacy_net_sales(1404,1,", Quickstart, StringComparison.Ordinal);
        Assert.DoesNotContain("mabna.fn_sales_lines(14040101,14040131,", Quickstart, StringComparison.Ordinal);
    }

    [Fact]
    public void Flow5_and_the_api_contract_select_the_issue_by_type_not_id()
    {
        Assert.Contains(".type==\"sales-line-null-price\"", Quickstart, StringComparison.Ordinal);
        Assert.DoesNotContain(".id==\"sales-line-null-price\"", Quickstart, StringComparison.Ordinal);
        Assert.Contains("type `sales-line-null-price`", Api, StringComparison.Ordinal);
        Assert.DoesNotContain("id `sales-line-null-price`", Api, StringComparison.Ordinal);
    }

    [Fact]
    public void Flow1_sim_check_captures_the_sim_identifier_group()
    {
        Assert.Contains("re.findall(r'(?:dbo\\.)?(Sim[A-Za-z0-9_]+)', text)", Quickstart, StringComparison.Ordinal);
        Assert.DoesNotContain("re.findall(r'(?:dbo\\.)?Sim[A-Za-z0-9_]+', text)", Quickstart, StringComparison.Ordinal);
    }

    [Fact]
    public void Flow3_has_the_forced_sync_failure_retention_step()
    {
        var flow3 = Flow(Quickstart, "3");
        var text = Normalize(flow3);

        Assert.Contains("Forced sync failure keeps the previous sales data", text, StringComparison.Ordinal);
        Assert.Contains(
            "Sync__FaultInjection__FailAfterTables=3 docker compose -f deploy/docker-compose.yml -f deploy/docker-compose.purchasing-dev.yml up -d api",
            text,
            StringComparison.Ordinal);
        Assert.Contains("sync_now", text, StringComparison.Ordinal);
        Assert.Contains("`sync_now` prints `sync: failed`", text, StringComparison.Ordinal);
        Assert.Contains("`sync_job` status is `failed`", text, StringComparison.Ordinal);
        Assert.Contains("/tmp/sales_tables_before", text, StringComparison.Ordinal);
        Assert.Contains("/tmp/sales_tables_after", text, StringComparison.Ordinal);
        Assert.Contains("diff /tmp/sales_tables_before /tmp/sales_tables_after", text, StringComparison.Ordinal);
        Assert.Contains("/tmp/sales_signatures_before", text, StringComparison.Ordinal);
        Assert.Contains("/tmp/sales_dq_before", text, StringComparison.Ordinal);
        Assert.Contains("/tmp/sales_overview_before", text, StringComparison.Ordinal);
        Assert.Contains("sales_copy_format", text, StringComparison.Ordinal);
        Assert.Contains("all previous sales data (including `sales_line` and `sales_return_line` counts/content)", text, StringComparison.Ordinal);
        Assert.Contains("Data-quality issues and the sales Overview payload stay unchanged with no partial changes", text, StringComparison.Ordinal);
        Assert.Contains("restart without the dev fault knob", text, StringComparison.Ordinal);
        Assert.Contains("restart without `Sync__FaultInjection__FailAfterTables` the API health check is ok", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Flow5_has_the_null_price_return_line_rejection_step_and_no_unit_only_claim()
    {
        var flow5 = Flow(Quickstart, "5");
        var text = Normalize(flow5);
        var all = Normalize(Quickstart);

        Assert.Contains("NULL-price return line is rejected and not imported as zero", text, StringComparison.Ordinal);
        Assert.Contains("sim_q \"SELECT SimLineId, SimPrice FROM dbo.SimInvDocItem WHERE SimLineId = 801\"", text, StringComparison.Ordinal);
        Assert.Contains("saved SimPrice=$orig", text, StringComparison.Ordinal);
        Assert.Contains("UPDATE dbo.SimInvDocItem SET SimPrice = NULL WHERE SimLineId = 801; SELECT @@ROWCOUNT", text, StringComparison.Ordinal);
        Assert.Contains("[ \"$null_changed\" = \"1\" ]", text, StringComparison.Ordinal);
        Assert.Contains("UPDATE dbo.SimInvDocItem SET SimPrice = $orig WHERE SimLineId = 801; SELECT @@ROWCOUNT", text, StringComparison.Ordinal);
        Assert.Contains("[ \"$restore_changed\" = \"1\" ]", text, StringComparison.Ordinal);
        Assert.Contains("changed exactly 1 row", text, StringComparison.Ordinal);
        Assert.Contains("source_key='801'", text, StringComparison.Ordinal);
        Assert.DoesNotContain("SimLineId = 201", flow5, StringComparison.Ordinal);
        Assert.DoesNotContain("source_key='201'", flow5, StringComparison.Ordinal);
        Assert.Contains("default Sync__MaxRejectedRows=0", text, StringComparison.Ordinal);
        Assert.Contains("the run fails and keeps the previous copy", text, StringComparison.Ordinal);
        Assert.Contains("Sync__MaxRejectedRows=1 docker compose -f deploy/docker-compose.yml -f deploy/docker-compose.purchasing-dev.yml up -d api", text, StringComparison.Ordinal);
        Assert.Contains("`rejected:amount-invalid=1`", text, StringComparison.Ordinal);
        Assert.Contains("is absent from `mabna.sales_return_line`", text, StringComparison.Ordinal);
        Assert.Contains("no zero-amount return line is imported for it", text, StringComparison.Ordinal);
        Assert.Contains("seeded totals return to baseline", text, StringComparison.Ordinal);
        Assert.Contains("/tmp/fp_seed_baseline", text, StringComparison.Ordinal);
        Assert.Contains("diff /tmp/fp_seed_baseline /tmp/fp_seed_restored", text, StringComparison.Ordinal);

        // The old unit-only claim about a NULL-amount return line is replaced by the simulator step.
        Assert.DoesNotContain(
            "Unit suites prove: NULL quantity with valid price keeps today's behavior (stored quantity NULL), NULL product still `sales-line-unknown-product`, and a NULL-amount return line rejects `amount-invalid`.",
            all,
            StringComparison.Ordinal);
        Assert.DoesNotContain("and a NULL-amount return line rejects `amount-invalid`", all, StringComparison.Ordinal);
    }

    [Fact]
    public void Flow5_fingerprint_snapshots_include_both_header_tables()
    {
        var flow5 = Flow(Quickstart, "5");
        var fingerprintLines = flow5.Split('\n')
            .Where(line => line.Contains("fn_sync_fingerprint()", StringComparison.Ordinal))
            .ToList();
        Assert.Equal(2, fingerprintLines.Count);
        foreach (var line in fingerprintLines)
        {
            Assert.Contains("'sales_invoice','sales_return','sales_line','sales_return_line'", line, StringComparison.Ordinal);
            Assert.DoesNotContain("'sales_document'", line, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Helpers_read_SIM_DB_from_deploy_env_without_printing_it_and_sqlcmd_calls_target_it()
    {
        var simDbLines = Quickstart.Split('\n')
            .Where(line => line.Contains("SIM_DB=$(", StringComparison.Ordinal))
            .ToList();
        Assert.Single(simDbLines);
        Assert.Contains("deploy/.env", simDbLines[0], StringComparison.Ordinal);
        Assert.Contains("ConnectionStrings__Mabna", simDbLines[0], StringComparison.Ordinal);
        Assert.Contains("Database=", simDbLines[0], StringComparison.Ordinal);
        Assert.DoesNotContain("echo", simDbLines[0], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("cat ", simDbLines[0], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("-d master", Quickstart, StringComparison.Ordinal);

        var simQStart = Quickstart.IndexOf("sim_q() {", StringComparison.Ordinal);
        Assert.True(simQStart >= 0, "sim_q helper is missing");
        var simQEnd = Quickstart.IndexOf("}", simQStart, StringComparison.Ordinal);
        var simQ = Quickstart[simQStart..simQEnd];
        Assert.Contains("-d \"$SIM_DB\"", simQ, StringComparison.Ordinal);

        var lines = Quickstart.Split('\n');
        var sqlcmdBlocks = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            if (!lines[i].Contains("sqlcmd", StringComparison.Ordinal)) continue;
            sqlcmdBlocks++;
            var block = string.Join(" ", lines.Skip(i).Take(3));
            Assert.Contains("-d \"$SIM_DB\"", block, StringComparison.Ordinal);
        }

        Assert.Equal(4, sqlcmdBlocks);
        Assert.Equal(4, Count(Quickstart, "-d \"$SIM_DB\""));
    }

    [Fact]
    public void Flow10_compares_the_branch_against_origin_master()
    {
        var flow10 = Flow(Quickstart, "10");
        var text = Normalize(flow10);

        Assert.Contains("git diff origin/master...HEAD -- zharfa-prd.phases.md", text, StringComparison.Ordinal);
        Assert.Contains(
            "git diff --stat origin/master...HEAD -- specs/010-real-sales-data/spec.md specs/010-real-sales-data/plan.md specs/010-real-sales-data/tasks.md",
            text,
            StringComparison.Ordinal);

        var gitDiffLines = flow10.Split('\n')
            .Where(line => line.Contains("git diff", StringComparison.Ordinal))
            .ToList();
        Assert.Equal(2, gitDiffLines.Count);
        Assert.All(gitDiffLines, line => Assert.Contains("origin/master...HEAD", line, StringComparison.Ordinal));
        Assert.DoesNotContain("git diff -- zharfa-prd.phases.md", Quickstart, StringComparison.Ordinal);
        Assert.DoesNotContain("git diff --stat -- specs/010-real-sales-data", Quickstart, StringComparison.Ordinal);
    }

    [Fact]
    public void Flow9_assertion_points_at_the_explicit_simulator_proofs()
    {
        var flow9 = Flow(Quickstart, "9");
        var assertionStart = flow9.IndexOf("**Assertion**:", StringComparison.Ordinal);
        Assert.True(assertionStart >= 0, "Flow 9 assertion is missing");
        var assertion = Normalize(flow9[assertionStart..]);

        Assert.Contains("Flow 3 forced-failure step", assertion, StringComparison.Ordinal);
        Assert.Contains("Flow 5 simulator step", assertion, StringComparison.Ordinal);
        Assert.Contains("amount-invalid", assertion, StringComparison.Ordinal);
        Assert.Contains("not imported as zero", assertion, StringComparison.Ordinal);
        Assert.DoesNotContain("failed-sync behavior unchanged", assertion, StringComparison.Ordinal);
    }

    [Fact]
    public void Flow7_separates_the_before_sync_and_after_sync_assertions()
    {
        var flow7 = Flow(Quickstart, "7");
        var assertionStart = flow7.IndexOf("**Assertion**:", StringComparison.Ordinal);
        Assert.True(assertionStart >= 0, "Flow 7 assertion is missing");
        var assertion = Normalize(flow7[assertionStart..]);
        var afterIndex = assertion.IndexOf("After Sync now", StringComparison.Ordinal);
        Assert.True(afterIndex > 0, "Flow 7 must state the after-sync assertions separately");

        var before = assertion[..afterIndex];
        var after = assertion[afterIndex..];
        Assert.Contains("before the sync (stale copy)", before, StringComparison.Ordinal);
        Assert.Contains("`reconcile sales` exits 1", before, StringComparison.Ordinal);
        Assert.DoesNotContain("format = 2", before, StringComparison.Ordinal);
        Assert.Contains("`format = 2`", after, StringComparison.Ordinal);
        Assert.Contains("`reconcile sales` exits 0", after, StringComparison.Ordinal);
        Assert.DoesNotContain("after the sync the signatures match and nothing is forced", assertion, StringComparison.Ordinal);
    }
}
