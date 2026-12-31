namespace Zharfa.Api.Tests.Deploy;

/// <summary>
/// Spec 011 T045: the backend unit-test command must not force invariant globalization
/// (Microsoft.Data.SqlClient does not support it, so MabnaConnectivityTests cannot pass under
/// that variable), while both build commands keep it for this host without libicu.
/// </summary>
public class ProjectManifestTests
{
    private static readonly string Manifest =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "manifest", "project.yaml"));

    private static readonly string Quickstart =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "specs", "quickstart.md"));

    private static List<string> QuickstartDotnetCommands()
    {
        var joined = Quickstart.Replace("\\\r\n", " ", StringComparison.Ordinal)
            .Replace("\\\n", " ", StringComparison.Ordinal);
        return joined.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.StartsWith("PATH=", StringComparison.Ordinal)
                && l.Contains(" dotnet ", StringComparison.Ordinal))
            .ToList();
    }

    private static string CommandContaining(string needle)
    {
        var line = Manifest
            .Split('\n')
            .Select(l => l.Trim())
            .FirstOrDefault(l => l.StartsWith("- ", StringComparison.Ordinal) && l.Contains(needle, StringComparison.Ordinal));
        Assert.False(line is null, $"validation command containing '{needle}' is missing");
        return line!;
    }

    [Fact]
    public void The_dotnet_test_command_omits_invariant_globalization()
    {
        var command = CommandContaining("dotnet test backend/Zharfa.Api.Tests/Zharfa.Api.Tests.csproj");

        Assert.DoesNotContain("DOTNET_SYSTEM_GLOBALIZATION_INVARIANT", command, StringComparison.Ordinal);
    }

    [Fact]
    public void Both_dotnet_build_commands_keep_invariant_globalization()
    {
        var api = CommandContaining("dotnet build backend/Zharfa.Api/Zharfa.Api.csproj");
        var desktop = CommandContaining("dotnet build desktop/Zharfa.Desktop/Zharfa.Desktop.csproj");

        Assert.Contains("DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1", api, StringComparison.Ordinal);
        Assert.Contains("DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1", desktop, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_quickstart_dotnet_test_command_omits_invariant_globalization()
    {
        var tests = QuickstartDotnetCommands()
            .Where(c => c.Contains("dotnet test", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(tests);
        Assert.All(tests, c => Assert.DoesNotContain("DOTNET_SYSTEM_GLOBALIZATION_INVARIANT", c, StringComparison.Ordinal));
    }

    [Fact]
    public void Both_quickstart_build_commands_keep_invariant_globalization()
    {
        var builds = QuickstartDotnetCommands()
            .Where(c => c.Contains("dotnet build", StringComparison.Ordinal))
            .ToList();

        Assert.Equal(2, builds.Count);
        Assert.Contains(builds, c => c.Contains("backend/Zharfa.Api/Zharfa.Api.csproj", StringComparison.Ordinal));
        Assert.Contains(builds, c => c.Contains("desktop/Zharfa.Desktop/Zharfa.Desktop.csproj", StringComparison.Ordinal));
        Assert.All(builds, c => Assert.Contains("DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1", c, StringComparison.Ordinal));
    }

    [Fact]
    public void The_manifest_comment_explains_why_the_test_command_omits_it()
    {
        var comment = string.Join("\n", Manifest
            .Split('\n')
            .Where(l => l.TrimStart().StartsWith('#')));

        Assert.Contains("Microsoft.Data.SqlClient", comment, StringComparison.Ordinal);
        Assert.Contains("invariant globalization", comment, StringComparison.OrdinalIgnoreCase);
    }
}
