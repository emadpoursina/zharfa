using System.Text.RegularExpressions;

namespace Zharfa.Api.Tests.Deploy;

/// <summary>
/// Spec 011 T047: the root README must state the confirmed pre-discount rule (computed
/// server-side, invoice-only) and must not repeat the superseded "gross + discounts"
/// identity.
/// </summary>
public class ReadmeSalesDefinitionTests
{
    private static readonly string Readme = File.ReadAllText(
        Path.Combine(AppContext.BaseDirectory, "readme", "root-README.md"));

    private static readonly string Normalized = Regex.Replace(Readme, @"\s+", " ");

    private static readonly string Changelog = Regex.Replace(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "docs", "changelog.md")), @"\s+", " ");

    private static readonly string SimulatorReadme = Regex.Replace(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "docs", "mabna-sim-README.md")), @"\s+", " ");

    private const string EverySyncSignatureMap =
        "Every successful sync writes the resulting per-table signature map in the same transaction: " +
        "it removes signatures for tables not in the current mapping, keeps incremental signatures " +
        "and replaces fully-read ones; this includes when no table was fully read and for a map with " +
        "no sales entity (empty map, no failure), and sets format 2 only when at least one sales " +
        "entity is mapped and every mapped sales entity has a recorded full load; failure rolls back " +
        "data, signatures and marker.";

    [Fact]
    public void Readme_does_not_state_the_superseded_gross_plus_discounts_identity()
    {
        Assert.False(
            Regex.IsMatch(Normalized, @"(?i)derived\s*\(gross\s*\+\s*discounts\)"),
            "README still states the superseded 'derived (gross + discounts)' identity");
    }

    [Fact]
    public void Readme_states_the_invoice_only_server_computed_pre_discount_rule()
    {
        Assert.Contains("computed server-side", Normalized);
        Assert.Contains("invoice-only", Normalized);
        Assert.Contains("return discounts never enter it", Normalized);
        Assert.Contains("never derived as `gross + discounts`", Normalized);
    }

    [Fact]
    public void Readme_states_the_every_sync_signature_map_and_every_entity_loaded_marker()
    {
        Assert.Contains("Every successful sync writes the resulting per-table signature map", Normalized);
        Assert.Contains("including when no table was fully read", Normalized);
        Assert.Contains("for a map with no sales entity", Normalized);
        Assert.Contains("empty map, no failure", Normalized);
        Assert.Contains("every mapped sales entity has a recorded full load", Normalized);
        Assert.Contains("rolls back data, signatures and marker", Normalized);
        Assert.DoesNotContain("writes signatures only for tables fully read", Normalized);
    }

    [Fact]
    public void Changelog_and_simulator_readme_state_every_sync_writes_the_signature_map()
    {
        foreach (var (name, doc) in new[]
        {
            ("CHANGELOG.md", Changelog),
            ("deploy/mabna-sim/README.md", SimulatorReadme),
        })
        {
            Assert.True(doc.Contains(EverySyncSignatureMap, StringComparison.Ordinal),
                $"{name} does not state the every-sync signature map, unmapped-signature removal and format-2 condition");
            Assert.DoesNotContain("writes signatures only for tables fully read", doc);
            Assert.DoesNotContain("written only for tables fully read", doc);
        }
    }
}
