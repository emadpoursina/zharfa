using System.Text.RegularExpressions;

namespace Zharfa.Api.Tests.Deploy;

/// <summary>
/// Spec 011 T051: the docs state the final per-table fully-read signature + per-figure
/// availability behavior and no longer repeat the superseded marker-only gate or
/// resync-before-map-reasons precedence.
/// </summary>
public class SalesAvailabilityDocsTests
{
    private static string Read(string relative) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "docs", relative));

    private static string Normalize(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private static readonly string SalesMd = Normalize(Read("metrics-sales.md"));
    private static readonly string DataModel = Normalize(Read("data-model.md"));
    private static readonly string Research = Normalize(Read("research.md"));
    private static readonly string Api = Normalize(Read("contracts-api.md"));
    private static readonly string Cli = Normalize(Read("contracts-cli-and-config.md"));
    private static readonly string Plan = Normalize(Read("plan.md"));
    private static readonly string Spec = Normalize(Read("spec.md"));
    private static readonly string Tasks = Normalize(Read("tasks.md"));
    private static readonly string DeployReadme = Normalize(Read("../deploy/deploy-README.md"));
    private static readonly string BackendReadme = Normalize(Read("../deploy/backend-README.md"));
    private static readonly string SourceMap = Normalize(Read("contracts-source-map.md"));
    private static readonly string Quickstart = Normalize(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "specs", "quickstart.md")));
    private static readonly string Changelog = Normalize(Read("changelog.md"));

    private const string EverySyncSignatureMap =
        "Every successful sync writes the resulting per-table signature map in the same transaction: " +
        "it removes signatures for tables not in the current mapping, keeps incremental signatures " +
        "and replaces fully-read ones; this includes when no table was fully read and for a map with " +
        "no sales entity (empty map, no failure), and sets format 2 only when at least one sales " +
        "entity is mapped and every mapped sales entity has a recorded full load; failure rolls back " +
        "data, signatures and marker.";

    [Fact]
    public void Sales_metrics_doc_states_per_table_signatures_and_per_figure_resync()
    {
        Assert.Contains("jsonb", SalesMd);
        Assert.Contains("fully-read signature", SalesMd);
        Assert.Contains("per sales table", SalesMd);
        Assert.Contains("Map reasons always win", SalesMd);
        Assert.Contains("never returned", SalesMd);
        Assert.Contains("only when that table was fully read", SalesMd);
        Assert.Contains("ONLY for the figures that depend on that item", SalesMd);
        Assert.Contains("blank customer types on every row", SalesMd);
        Assert.Contains("applied at query time", SalesMd);
        Assert.Contains("same evaluation", SalesMd);
        Assert.Contains("source column names are never logged", SalesMd);

        Assert.DoesNotContain("resync-required takes precedence right after", SalesMd);
        Assert.DoesNotContain("every sales figure unavailable", SalesMd);
        Assert.DoesNotContain("every metric is unavailable with", SalesMd);
        Assert.DoesNotContain("derived (gross + discounts)", SalesMd);
    }

    [Fact]
    public void Company_totals_list_keeps_every_customer_kind_and_excludes_the_non_pharmacy_line()
    {
        Assert.Contains(
            "**Company totals** (net, gross, returns, discounts, VAT, with-tax total, comparison, trend and top products) include every customer kind, including unknown blank/NULL types and missing-master keys.",
            SalesMd,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "top products and the non-pharmacy line) include every customer kind",
            SalesMd,
            StringComparison.Ordinal);
        Assert.Contains(
            "Blank/NULL type values and keys missing from the master are unknown and excluded from this card",
            SalesMd,
            StringComparison.Ordinal);
        Assert.DoesNotContain("excluded from this line", SalesMd, StringComparison.Ordinal);
    }

    [Fact]
    public void Overview_docs_call_the_non_pharmacy_figure_a_card_not_a_line()
    {
        // Owner UAT round 2 U2: the non-pharmacy presentation is a card; the old "line" wording
        // is gone from the Overview descriptions.
        Assert.Contains("the one short non-pharmacy card", Api, StringComparison.Ordinal);
        Assert.DoesNotContain("the one short non-pharmacy line", Api, StringComparison.Ordinal);

        Assert.Contains("active/top pharmacies and the non-pharmacy card only", SourceMap, StringComparison.Ordinal);
        Assert.DoesNotContain("active/top pharmacies and the non-pharmacy line only", SourceMap, StringComparison.Ordinal);

        Assert.Contains("the Overview shows the server-computed `nonPharmacyNet` card", DeployReadme, StringComparison.Ordinal);
        Assert.DoesNotContain("`nonPharmacyNet` line", DeployReadme, StringComparison.Ordinal);

        Assert.Contains("non-pharmacy net-sales card (`nonPharmacyNet`)", Changelog, StringComparison.Ordinal);
        Assert.Contains("the with-tax card, non-pharmacy card", Changelog, StringComparison.Ordinal);
        Assert.DoesNotContain("non-pharmacy net-sales line", Changelog, StringComparison.Ordinal);
        Assert.DoesNotContain("with-tax card, non-pharmacy line", Changelog, StringComparison.Ordinal);

        Assert.Contains("with-tax total and the non-pharmacy card", SalesMd, StringComparison.Ordinal);
        Assert.DoesNotContain("with-tax total and the non-pharmacy line", SalesMd, StringComparison.Ordinal);
        Assert.Contains("excluded from this card", SalesMd, StringComparison.Ordinal);
        Assert.DoesNotContain("excluded from this line", SalesMd, StringComparison.Ordinal);

        Assert.Contains("one short non-pharmacy share card with an amount or reason", Quickstart, StringComparison.Ordinal);
        Assert.DoesNotContain("non-pharmacy share line", Quickstart, StringComparison.Ordinal);
    }

    [Fact]
    public void Data_model_states_signatures_column_and_per_figure_map_first_availability()
    {
        Assert.Contains("signatures", DataModel);
        Assert.Contains("jsonb NOT NULL DEFAULT '{}'::jsonb", DataModel);
        Assert.Contains("no 0016", DataModel);
        Assert.Contains("Map reasons always win", DataModel);
        Assert.Contains("per figure", DataModel);
        Assert.Contains("never returned by any API, log or error message", DataModel);
        Assert.Contains("query time", DataModel);
        Assert.Contains("blank customer types on every row", DataModel);
        Assert.Contains("Every successful sync writes the resulting per-table signature map", DataModel);
        Assert.Contains("including when no table was fully read", DataModel);
        Assert.Contains("for a map with no sales entity", DataModel);
        Assert.Contains("empty map, no failure", DataModel);
        Assert.Contains("every mapped sales entity has a recorded full load", DataModel);
        Assert.Contains("rolls back data, signatures and marker", DataModel);

        Assert.DoesNotContain("resync-required takes precedence when", DataModel);
        Assert.DoesNotContain("every sales figure is unavailable", DataModel);
        Assert.DoesNotContain("signatures are written only for tables fully read", DataModel);
        Assert.DoesNotContain("at least one mapped sales entity", DataModel);
    }

    [Fact]
    public void Research_R5_and_R10_state_the_final_signature_model_not_the_global_marker()
    {
        Assert.Contains("per-table fully-read signature", Research);
        Assert.Contains("signatures jsonb NOT NULL DEFAULT '{}'::jsonb", Research);
        Assert.Contains("never returned through any API response, log or error message", Research);
        Assert.Contains("map reasons first", Research);
        Assert.Contains("ONLY for the figures that depend on", Research);
        Assert.Contains("blank customer types on every row", Research);
        Assert.Contains("changing only the values list needs no resync", Research);
        Assert.Contains("No stored-data checks", Research);

        Assert.DoesNotContain("returns the new reason `resync-required` for every figure when the marker is not current", Research);
        Assert.DoesNotContain("precedes all others when the copy format is stale", Research);
        Assert.DoesNotContain("for every figure when the marker is not current", Research);
    }

    [Fact]
    public void Api_contract_puts_map_reasons_first_and_scopes_resync_per_figure()
    {
        Assert.Contains("per-table fully-read signature", Api);
        Assert.Contains("Map reasons", Api);
        Assert.Contains("always win", Api);
        Assert.Contains("only to figures depending on the differing item", Api);
        Assert.Contains("never returned by any API", Api);
        Assert.Contains("customerTypes.pharmacyValues", Api);
        Assert.Contains("Blank customer types on every row", Api);

        Assert.DoesNotContain("every sales figure is null with this reason", Api);
        Assert.DoesNotContain("resync-required` before other reasons", Api);
        Assert.DoesNotContain("Precedence: `resync-required`", Api);
    }

    [Fact]
    public void Cli_contract_uses_the_shared_evaluation_and_never_exposes_signatures()
    {
        Assert.Contains("per-table fully-read signatures", Cli);
        Assert.Contains("never read", Cli);
        Assert.Contains("only the metrics that depend on it", Cli);
        Assert.Contains("same evaluation as the Overview", Cli);
        Assert.Contains("map reasons win", Cli);
        Assert.Contains("never logged or returned", Cli);

        Assert.DoesNotContain("every metric is `unavailable` with reason `resync-required`", Cli);
        Assert.DoesNotContain("every metric is unavailable with `resync-required`", Cli);
    }

    [Fact]
    public void Sync_bookkeeping_docs_state_every_sync_writes_the_signature_map_and_the_format_2_condition()
    {
        foreach (var (name, doc) in new[]
        {
            ("contracts/api.md", Api),
            ("backend/Zharfa.Api/README.md", BackendReadme),
            ("deploy/README.md", DeployReadme),
        })
        {
            Assert.True(doc.Contains(EverySyncSignatureMap, StringComparison.Ordinal),
                $"{name} does not state the every-sync signature map, unmapped-signature removal and format-2 condition");
            Assert.DoesNotContain("writes signatures only for tables fully read", doc);
            Assert.DoesNotContain("written only for tables fully read", doc);
        }
    }

    [Fact]
    public void The_three_feature_headers_name_prd_v4_1_and_no_stale_v4_0_token()
    {
        // T064: the governing PRD is zharfa-prd.md v4.1 on spec.md:11, plan.md:6 and tasks.md:9;
        // the Phase 8 **Spec:** line and F34/F35/F19 references stay unchanged.
        Assert.Contains(
            "**Scope authority**: `zharfa-prd.md` v4.1, F34, F35 (AC1, AC4, AC5), F19 AC1",
            Spec,
            StringComparison.Ordinal);
        Assert.Contains(
            "PRD v4.1 F34, F35 (AC1, AC4, AC5), F19 AC1",
            Plan,
            StringComparison.Ordinal);
        Assert.Contains(
            "Governing PRD `zharfa-prd.md` v4.1 (F34, F35 AC1/AC4/AC5, F19 AC1)",
            Tasks,
            StringComparison.Ordinal);
        Assert.Contains("**Spec:** specs/010-real-sales-data", Plan, StringComparison.Ordinal);

        Assert.DoesNotContain("`zharfa-prd.md` v4.0", Spec, StringComparison.Ordinal);
        Assert.DoesNotContain("PRD v4.0", Plan, StringComparison.Ordinal);
        Assert.DoesNotContain("Governing PRD `zharfa-prd.md` v4.0", Tasks, StringComparison.Ordinal);
    }

    [Fact]
    public void Plan_describes_fully_read_signatures_and_no_leak()
    {
        Assert.Contains("signatures", Plan);
        Assert.Contains("per-table fully-read signature", Plan);
        Assert.Contains("Map reasons always win", Plan);
        Assert.Contains("every successful sync writes the resulting per-table signature map", Plan);
        Assert.Contains("including when no table was fully read", Plan);
        Assert.Contains("for a map with no sales entity", Plan);
        Assert.Contains("empty map, no failure", Plan);
        Assert.Contains("every mapped sales entity has a recorded full load", Plan);
        Assert.Contains("rolls back data, signatures and marker", Plan);
        Assert.Contains("never exposed through any API, log or error message", Plan);
        Assert.Contains("No stored-data checks", Plan);

        Assert.DoesNotContain("writes signatures only for tables fully read", Plan);
        Assert.DoesNotContain("writes signatures only for tables fully read in the run", Plan);
        Assert.DoesNotContain("every sales figure is unavailable with the new `resync-required` reason", Plan);
        Assert.DoesNotContain("every metric is unavailable with", Plan);
    }
}
