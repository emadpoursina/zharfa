namespace Zharfa.Api.Tests.Backups;

using Zharfa.Api.Backups;

/// <summary>
/// PRD F18 AC5: the API asks the backup service for a dump through the shared folder. A fake agent
/// stands in for deploy/backup/backup-agent.sh. Temp folder only: no database, no network.
/// </summary>
public sealed class FolderRequestBackupTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "zharfa-backup-test-" + Guid.NewGuid().ToString("N"));

    public FolderRequestBackupTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private FolderRequestBackup Backup(int timeoutSeconds = 10) =>
        new(new BackupOptions { Directory = _dir, TimeoutSeconds = timeoutSeconds }, TimeProvider.System);

    /// <summary>Answers the first request like the agent: writes the dump and the .done marker (or .failed).</summary>
    private Task FakeAgent(bool fail = false) => Task.Run(async () =>
    {
        var requests = Path.Combine(_dir, FolderRequestBackup.RequestFolder);
        for (var i = 0; i < 100; i++)
        {
            var request = Directory.Exists(requests) ? Directory.GetFiles(requests, "*.req").FirstOrDefault() : null;
            if (request is not null)
            {
                var id = Path.GetFileNameWithoutExtension(request);
                var reason = await File.ReadAllTextAsync(request);
                if (fail)
                {
                    await File.WriteAllTextAsync(Path.Combine(requests, id + ".failed"), "failed");
                }
                else
                {
                    var name = $"zharfa-20261207-120000-{reason}.dump";
                    await File.WriteAllTextAsync(Path.Combine(_dir, name), "PGDMP");
                    await File.WriteAllTextAsync(Path.Combine(requests, id + ".done"), name + "\n");
                }

                File.Delete(request);
                return;
            }

            await Task.Delay(50);
        }
    });

    [Fact]
    public async Task A_request_returns_the_dump_the_agent_wrote()
    {
        var agent = FakeAgent();

        var file = await Backup().CreateAsync("manual", CancellationToken.None);
        await agent;

        Assert.Equal("zharfa-20261207-120000-manual.dump", file.Name);
        Assert.Equal(5, file.SizeBytes);
        Assert.Single(Backup().List());
        Assert.Empty(Directory.GetFiles(Path.Combine(_dir, FolderRequestBackup.RequestFolder)));
    }

    [Fact]
    public async Task An_agent_failure_becomes_a_backup_failure()
    {
        var agent = FakeAgent(fail: true);

        await Assert.ThrowsAsync<BackupFailedException>(() => Backup().CreateAsync("pre-sync", CancellationToken.None));
        await agent;
    }

    [Fact]
    public async Task No_agent_answer_times_out_with_a_clear_message()
    {
        var ex = await Assert.ThrowsAsync<BackupFailedException>(() => Backup(timeoutSeconds: 1).CreateAsync("manual", CancellationToken.None));

        Assert.Contains("did not answer", ex.Message);
    }

    [Fact]
    public async Task Unconfigured_backups_refuse_with_a_message_and_list_nothing()
    {
        var backup = new FolderRequestBackup(new BackupOptions(), TimeProvider.System);

        Assert.False(backup.IsEnabled);
        Assert.Empty(backup.List());
        await Assert.ThrowsAsync<BackupFailedException>(() => backup.CreateAsync("manual", CancellationToken.None));
    }

    [Fact]
    public async Task A_reason_with_other_characters_is_refused()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Backup().CreateAsync("../x", CancellationToken.None));
    }
}
