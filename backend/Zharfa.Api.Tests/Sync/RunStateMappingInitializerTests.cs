namespace Zharfa.Api.Tests.Sync;

using System.Text.RegularExpressions;

/// <summary>
/// T085 regression (tester flow3, FR-008/US2 AC1/SC-002): the primary-constructor property
/// <c>RunState.Mapping</c> lost its <c>= mapping</c> initializer, so the unconditional
/// <c>run.Mapping.Line</c> dereference of <c>SyncLinesAsync</c> threw NullReferenceException and
/// every sync run — including a purchase-only Release 1 example map — failed and rolled back
/// right after <c>purchase_return</c>, in every data mode. The whole 1564-test unit suite stayed
/// green because no test drove the runner through the purchase-line step. These tests pin the
/// runner source itself (the same runner-level pattern as
/// <c>SalesSyncPharmacyOptionalTests.The_runner_assigns_the_sales_mapper_before_the_pharmacy_branch</c>,
/// since a real <c>RunAsync</c> needs a live PostgreSQL connection) and audit <c>RunState</c> so no
/// other constructor-backed <c>{ get; }</c> property can lose its initializer the same way.
/// </summary>
public class RunStateMappingInitializerTests
{
    private static string RunnerSource() =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "SyncRunner.cs"));

    [Fact]
    public void RunState_mapping_is_initialized_from_the_constructor_parameter()
    {
        // The one-line fix: without `= mapping`, run.Mapping is null and the first purchase-line
        // page throws, failing the whole run. The consumer below is unconditional, so the
        // initializer is the only thing keeping the purchase-line step alive.
        var text = RunnerSource();

        Assert.Contains("public PurchaseMapping Mapping { get; } = mapping;", text);

        // The dereference that made the lost initializer fatal. If a null guard ever replaces it,
        // this assertion flags the block so the initializer pin above is re-checked deliberately.
        Assert.Contains("var source = run.Mapping.Line;", text);
    }

    [Fact]
    public void The_purchase_line_step_runs_unconditionally_in_every_sync()
    {
        // RunAsync has no `if (mapping.Line is { })` guard around the line table: every run
        // (purchase-only or merged, any data mode) dereferences run.Mapping, which is why the
        // initializer — not a nullable branch — is the required fix.
        var text = RunnerSource();

        Assert.Contains("completed.Add(await SyncLinesAsync(run, cancellationToken));", text);
    }

    [Fact]
    public void Every_runstate_get_property_backed_by_a_constructor_parameter_is_initialized()
    {
        // The audit the tester asked for: any RunState property declared from a primary-constructor
        // parameter without an initializer stays null and silently null-crashes the first
        // dereference, exactly as Mapping did. Every `{ get; }` property named after a constructor
        // parameter (case-insensitive) must carry `= <parameter>;`.
        var text = RunnerSource();
        var classStart = text.IndexOf("private sealed class RunState(", StringComparison.Ordinal);
        Assert.True(classStart >= 0, "the RunState class is missing from SyncRunner.cs");

        var parameters = PrimaryConstructorParameterNames(text, classStart);
        Assert.Contains(("mapping", "PurchaseMapping"), parameters);

        var body = ClassBody(text, classStart);
        var declarations = body.Split('\n')
            .Select(line => GetPropertyDeclaration(line.Trim()))
            .OfType<(string Name, string Tail)>()
            .ToList();

        Assert.Contains(declarations, d => d.Name.Equals("Mapping", StringComparison.OrdinalIgnoreCase));

        foreach (var (name, _) in parameters)
        {
            var declaration = declarations.FirstOrDefault(d =>
                d.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (declaration.Name is null)
            {
                // The parameter is captured directly (e.g. states in StateOf) — nothing to audit.
                continue;
            }

            Assert.True(
                declaration.Tail.Contains($"= {name};", StringComparison.Ordinal),
                $"RunState property {declaration.Name} lost its `= {name}` initializer — every sync that reaches its dereference will NullReferenceException and roll back (the flow3 regression)");
        }
    }

    /// <summary>Matches one `public <type> <name> { get; } …rest` property declaration line.</summary>
    private static (string Name, string Tail)? GetPropertyDeclaration(string line)
    {
        var match = Regex.Match(
            line,
            @"^public\s+(?<type>[\w.<>,\s\[\]?]+?)\s+(?<name>\w+)\s*\{\s*get;\s*\}(?<tail>.*)$");
        return match.Success
            ? (match.Groups["name"].Value, match.Groups["tail"].Value)
            : null;
    }

    private static List<(string Name, string Type)> PrimaryConstructorParameterNames(string text, int classStart)
    {
        // Identifiers that end a primary-constructor parameter (directly before a `,` or the
        // closing `)`). Generic type arguments can add stray identifiers (e.g. the dictionary's
        // value type); those never match a `{ get; }` property below and are ignored.
        var headerStart = text.IndexOf('(', classStart);
        var headerEnd = text.IndexOf(')', headerStart);
        var header = text.Substring(headerStart + 1, headerEnd - headerStart - 1);

        var parameters = new List<(string Name, string Type)>();
        foreach (Match match in Regex.Matches(header, @"(?<type>[\w<>]+)\s+(?<name>\w+)\s*(?:,|$)"))
        {
            var type = match.Groups["type"].Value;
            var name = match.Groups["name"].Value;
            if (name.Length > 0)
            {
                parameters.Add((name, type));
            }
        }

        return parameters;
    }

    private static string ClassBody(string text, int classStart)
    {
        // The RunState class body, from its opening brace to the matching close of the file section
        // (brace counting; string literals never appear inside this data class).
        var open = text.IndexOf('{', text.IndexOf(')', classStart));
        var depth = 0;
        for (var i = open; i < text.Length; i++)
        {
            if (text[i] == '{')
            {
                depth++;
            }
            else if (text[i] == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return text.Substring(open, i - open + 1);
                }
            }
        }

        return text.Substring(open);
    }
}
