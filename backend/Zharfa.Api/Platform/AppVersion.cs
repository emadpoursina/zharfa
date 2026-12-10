namespace Zharfa.Api.Platform;

using System.Reflection;

/// <summary>
/// The release version of this build, as stamped by the release build
/// (<c>dotnet publish -p:Version=x.y.z</c>, deploy/release/build-release.sh) and
/// reported by <c>/api/health</c>. The updater (deploy/release/zharfa.ps1) compares
/// it with the bundle version after an update; a mismatch triggers a rollback.
/// </summary>
public static class AppVersion
{
    public static string Current { get; } = Normalize(
        typeof(AppVersion).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion);

    /// <summary>Trims the value and drops any "+build" metadata; empty becomes "dev".</summary>
    public static string Normalize(string? informationalVersion)
    {
        var value = (informationalVersion ?? string.Empty).Trim();
        var plus = value.IndexOf('+');
        if (plus >= 0)
        {
            value = value[..plus];
        }

        return value.Length == 0 ? "dev" : value;
    }
}
