namespace Zharfa.Api.Backups;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Zharfa.Api.Platform;

/// <summary>
/// Backup settings (<c>Backup__*</c>, PRD F18 AC5). <see cref="Directory"/> is the container path of the
/// backup folder shared with the <c>backup</c> service of deploy/docker-compose.yml; blank disables backups
/// (development without Docker). The host folder is <c>ZHARFA_BACKUP_DIR</c>, outside the repository.
/// </summary>
public sealed class BackupOptions
{
    public const int DefaultTimeoutSeconds = 900;

    public string? Directory { get; init; }

    public int TimeoutSeconds { get; init; } = DefaultTimeoutSeconds;

    public bool IsEnabled => !string.IsNullOrWhiteSpace(Directory);

    public static BackupOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var timeout = ConfigurationKeys.GetInt(configuration, "Backup__TimeoutSeconds") ?? DefaultTimeoutSeconds;
        if (timeout < 10)
        {
            throw new InvalidOperationException(
                "مقدار Backup__TimeoutSeconds باید دست‌کم ۱۰ باشد. Backup__TimeoutSeconds must be at least 10.");
        }

        return new BackupOptions
        {
            Directory = ConfigurationKeys.Get(configuration, "Backup__Directory")?.Trim(),
            TimeoutSeconds = timeout,
        };
    }
}

/// <summary>One backup file: name only (never a host path), size and creation time.</summary>
public sealed record BackupFile(string Name, long SizeBytes, DateTimeOffset CreatedAt);

/// <summary>A backup could not be made; the message is Admin-visible and names no path or password.</summary>
public sealed class BackupFailedException(string message) : Exception(message);

public interface IDatabaseBackup
{
    bool IsEnabled { get; }

    /// <summary>Makes a full backup of the Zharfa database and returns the file. Throws <see cref="BackupFailedException"/>.</summary>
    /// <param name="reason"><c>pre-sync</c> or <c>manual</c> (part of the file name).</param>
    Task<BackupFile> CreateAsync(string reason, CancellationToken cancellationToken);

    /// <summary>Backup files, newest first.</summary>
    IReadOnlyList<BackupFile> List();
}

/// <summary>
/// Asks the <c>backup</c> service (deploy/backup/backup-agent.sh, same PostgreSQL image as the database,
/// so <c>pg_dump</c> matches the server) for a backup through the shared folder: the API writes
/// <c>.requests/&lt;id&gt;.req</c>, the agent writes the dump and then <c>&lt;id&gt;.done</c> (the file
/// name) or <c>&lt;id&gt;.failed</c>. The API image needs no PostgreSQL client and no Docker access.
/// </summary>
public sealed partial class FolderRequestBackup(BackupOptions options, TimeProvider clock) : IDatabaseBackup
{
    public const string RequestFolder = ".requests";
    public const string FilePrefix = "zharfa-";
    public const string FileExtension = ".dump";
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);

    public bool IsEnabled => options.IsEnabled;

    public async Task<BackupFile> CreateAsync(string reason, CancellationToken cancellationToken)
    {
        if (!IsEnabled)
        {
            throw new BackupFailedException("پشتیبان‌گیری پیکربندی نشده است (Backup__Directory). Backups are not configured.");
        }

        if (!ReasonPattern().IsMatch(reason))
        {
            throw new ArgumentException("reason must be lower-case letters and dashes", nameof(reason));
        }

        var requests = Path.Combine(options.Directory!, RequestFolder);
        var id = Guid.NewGuid().ToString("N");
        var request = Path.Combine(requests, id + ".req");
        var done = Path.Combine(requests, id + ".done");
        var failed = Path.Combine(requests, id + ".failed");

        try
        {
            System.IO.Directory.CreateDirectory(requests);
            // Write then rename, so the agent never reads a half-written request.
            var temp = request + ".tmp";
            await File.WriteAllTextAsync(temp, reason, cancellationToken);
            File.Move(temp, request, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new BackupFailedException(
                "پوشه پشتیبان در دسترس نیست. The backup folder is not writable.");
        }

        var deadline = clock.GetUtcNow() + TimeSpan.FromSeconds(options.TimeoutSeconds);
        while (clock.GetUtcNow() < deadline)
        {
            if (File.Exists(done))
            {
                var name = (await File.ReadAllTextAsync(done, cancellationToken)).Trim();
                TryDelete(done);
                var file = List().FirstOrDefault(f => f.Name == name);
                return file ?? throw new BackupFailedException(
                    "فایل پشتیبان ساخته نشد. The backup file is missing after the backup service finished.");
            }

            if (File.Exists(failed))
            {
                TryDelete(failed);
                throw new BackupFailedException(
                    "سرویس پشتیبان نتوانست از پایگاه داده پشتیبان بگیرد. The backup service could not dump the database.");
            }

            await Task.Delay(PollInterval, clock, cancellationToken);
        }

        TryDelete(request);
        throw new BackupFailedException(
            "سرویس پشتیبان پاسخ نداد (backup service). The backup service did not answer in time.");
    }

    public IReadOnlyList<BackupFile> List()
    {
        if (!IsEnabled || !System.IO.Directory.Exists(options.Directory))
        {
            return [];
        }

        return new DirectoryInfo(options.Directory!)
            .EnumerateFiles(FilePrefix + "*" + FileExtension)
            .Select(f => new BackupFile(f.Name, f.Length, new DateTimeOffset(f.LastWriteTimeUtc, TimeSpan.Zero)))
            .OrderByDescending(f => f.CreatedAt)
            .ThenByDescending(f => f.Name, StringComparer.Ordinal)
            .ToList();
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The agent cleans stale request files; nothing else to do.
        }
    }

    [GeneratedRegex("^[a-z][a-z-]{0,30}$", RegexOptions.CultureInvariant)]
    private static partial Regex ReasonPattern();
}
