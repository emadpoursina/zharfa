namespace Zharfa.Api.Ai;

using System;
using System.IO;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Zharfa.Api.Platform;

/// <summary>
/// Server-side store for the cloud AI key the Admin saves in Settings → AI (PRD v3.3, F12 AC5–6).
/// The key is encrypted with ASP.NET Data Protection and written to a file under
/// <c>AiSecrets__Directory</c>, a server-only volume: never the database (so never a backup),
/// never a response, log or audit entry. Unset directory = saving keys from the UI is off and the
/// install's environment key is the only source.
/// </summary>
public class AiSecretStore
{
    public const string DirectoryKey = "AiSecrets__Directory";
    private const string CloudKeyFileName = "ai-cloud-key";
    private const string ProtectorPurpose = "Zharfa.Ai.CloudKey.v1";

    private readonly string? _directory;
    private readonly IDataProtector _protector;
    private readonly ILogger<AiSecretStore> _logger;

    public AiSecretStore(
        IConfiguration configuration,
        IHostEnvironment environment,
        IDataProtectionProvider dataProtection,
        ILogger<AiSecretStore> logger)
    {
        _directory = ResolveDirectory(configuration, environment.ContentRootPath);
        _protector = dataProtection.CreateProtector(ProtectorPurpose);
        _logger = logger;
    }

    /// <summary>
    /// The secrets directory as an absolute path, or null when unset. A relative value is
    /// resolved against the content root (development: <c>../../scratch/ai-secrets</c>).
    /// </summary>
    public static string? ResolveDirectory(IConfiguration configuration, string contentRoot)
    {
        var raw = ConfigurationKeys.Get(configuration, DirectoryKey)?.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return null;
        }

        return Path.GetFullPath(Path.IsPathRooted(raw) ? raw : Path.Combine(contentRoot, raw));
    }

    /// <summary>The Data Protection key ring folder inside the secrets directory.</summary>
    public static string KeyRingDirectory(string secretsDirectory) =>
        Path.Combine(secretsDirectory, "dp-keys");

    public bool IsAvailable => _directory is not null;

    private string CloudKeyPath => Path.Combine(_directory!, CloudKeyFileName);

    public bool HasCloudKey => IsAvailable && File.Exists(CloudKeyPath);

    /// <summary>
    /// The saved cloud key, or null when none is saved or the file cannot be decrypted
    /// (for example after the key ring was lost); the latter is logged without the value.
    /// </summary>
    public string? ReadCloudKey()
    {
        if (!HasCloudKey)
        {
            return null;
        }

        try
        {
            var value = _protector.Unprotect(File.ReadAllText(CloudKeyPath).Trim());
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or FormatException)
        {
            _logger.LogWarning("The saved cloud AI key could not be read [{ExceptionType}]; save it again in Settings → AI.",
                ex.GetType().Name);
            return null;
        }
    }

    public void WriteCloudKey(string apiKey)
    {
        if (!IsAvailable)
        {
            throw new InvalidOperationException("AI key storage is not configured (AiSecrets__Directory).");
        }

        Directory.CreateDirectory(_directory!);
        var protectedValue = _protector.Protect(apiKey);
        var tempPath = CloudKeyPath + ".tmp";
        File.WriteAllText(tempPath, protectedValue);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(tempPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        File.Move(tempPath, CloudKeyPath, overwrite: true);
    }

    /// <summary>Deletes the saved cloud key; true when one existed.</summary>
    public bool DeleteCloudKey()
    {
        if (!HasCloudKey)
        {
            return false;
        }

        File.Delete(CloudKeyPath);
        return true;
    }
}
