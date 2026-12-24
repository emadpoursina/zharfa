using System.Text.RegularExpressions;

namespace Zharfa.Api.Tests.Deploy;

/// <summary>
/// T080 regression (critic C5, FR-004/FR-014): Phase 8 left three different generated
/// source-map file names in play, so the demo/simulator stack failed both ways — an
/// existing Release 1 checkout passed the old zharfa.sh precheck (purchase-source-map.json)
/// and compose then refused to start on the missing bind source; a fresh setup per
/// quickstart §0 failed the precheck demanding the wrong file. ONE merged map name must
/// stay everywhere that gives a live instruction: the compose mount, the zharfa.sh
/// precheck and its build message, the dq tool usage and the committed READMEs.
/// </summary>
public class SourceMapPathConsistencyTests
{
    private const string MergedMap = "mabna-sim/generated/source-map.json";
    private const string MergedAllowlist = "mabna-sim/generated/allowlist.txt";

    // Retired Phase 8 names. The tracked Sim* example files (purchase-source-map.example.json,
    // sales-source-map.example.json) never match these needles, and the intentional upgrade
    // notes ("your old generated/purchase-source-map.json is the purchase half") live only in
    // zharfa.sh/zharfa.ps1, which this sweep deliberately does not read.
    private const string RetiredPurchaseMap = "purchase-source-map.json";
    private const string RetiredSalesMap = "sales-source-map.json";

    private static string Read(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "deploy", name));

    /// <summary>Repo-root-relative bind sources of the dev override (lines like `source: ./x`).</summary>
    private static List<string> ComposeBindSources(string compose) =>
        Regex.Matches(compose, @"source:\s*(\S+)")
            .Select(m => m.Groups[1].Value)
            .ToList();

    /// <summary>Repo-root-relative paths the zharfa.sh demo precheck requires (`[ ! -f path ]`).</summary>
    private static List<string> PrecheckPaths(string script) =>
        Regex.Matches(script, @"\[\s*!\s*-f\s+(\S+?)\s*\]")
            .Select(m => m.Groups[1].Value)
            .ToList();

    /// <summary>Normalises a repo-root-relative or ./-relative path to the form compose mounts use.</summary>
    private static string Normalize(string path) =>
        path.Trim().TrimStart('/')
            .Replace("deploy/", "", StringComparison.Ordinal)
            .TrimStart('.', '/');

    [Fact]
    public void Zharfa_sh_prechecks_exactly_the_map_and_allowlist_the_dev_override_mounts()
    {
        var compose = Read("docker-compose.purchasing-dev.yml");
        var script = Read("zharfa.sh");

        var bindSources = ComposeBindSources(compose);
        Assert.Contains(bindSources, s => s.EndsWith(MergedMap, StringComparison.Ordinal));
        Assert.Contains(bindSources, s => s.EndsWith(MergedAllowlist, StringComparison.Ordinal));

        // The exact C5 failure: the precheck passing while compose fails on a missing bind source
        // (or the reverse). Every simulator-artifact precheck must be a file compose actually mounts
        // (the other zharfa.sh prechecks, e.g. deploy/.env, are outside this override by design).
        var prechecks = PrecheckPaths(script)
            .Where(p => p.Contains("mabna-sim/generated/", StringComparison.Ordinal))
            .ToList();
        Assert.Equal(2, prechecks.Count);

        var mountedMap = bindSources.Single(s => s.EndsWith(MergedMap, StringComparison.Ordinal));
        var mountedAllowlist = bindSources.Single(s => s.EndsWith(MergedAllowlist, StringComparison.Ordinal));

        Assert.Contains(prechecks, p => Normalize(p) == Normalize(mountedMap));
        Assert.Contains(prechecks, p => Normalize(p) == Normalize(mountedAllowlist));
    }

    [Theory]
    [InlineData("dq_bad_records.py")]
    [InlineData("deploy-README.md")]
    [InlineData("backend-README.md")]
    [InlineData("docker-compose.purchasing-dev.yml")]
    public void No_live_instruction_names_a_retired_map_file(string fileName)
    {
        var text = Read(fileName);

        Assert.DoesNotContain(RetiredPurchaseMap, text);
        Assert.DoesNotContain(RetiredSalesMap, text);
    }

    [Theory]
    [InlineData("dq_bad_records.py")]
    [InlineData("deploy-README.md")]
    [InlineData("docker-compose.purchasing-dev.yml")]
    public void Live_instructions_name_the_one_merged_map(string fileName)
    {
        Assert.Contains(MergedMap, Read(fileName));
    }
}
