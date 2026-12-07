namespace Zharfa.Api.Controllers;

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Zharfa.Api.Audit;
using Zharfa.Api.Backups;
using Zharfa.Api.Data;
using Zharfa.Api.Mabna.Sync;
using Zharfa.Api.Security;

/// <summary>
/// On-demand database backups for the Admin (PRD F18 AC5). The files live in the backup folder on the
/// install (<c>ZHARFA_BACKUP_DIR</c>, outside the repository); only names, sizes and times are returned,
/// never a host path. Restore is an offline step with the helper scripts (deploy/README.md).
/// </summary>
[ApiController]
[Route("api/admin/backups")]
[Authorize(Policy = Permissions.Admin)]
public sealed class BackupsAdminController(
    IDatabaseBackup backup,
    SyncRuntimeSettings runtime,
    IAuditLogger auditLogger) : ControllerBase
{
    /// <summary>GET /api/admin/backups: whether backups are configured and the files, newest first.</summary>
    [HttpGet]
    public IActionResult List() => Ok(new
    {
        configured = backup.IsEnabled,
        files = backup.List().Select(View).ToList(),
    });

    /// <summary>POST /api/admin/backups: makes a backup now; 201 with the file, 503 when it cannot be made.</summary>
    [HttpPost]
    public async Task<IActionResult> Create(CancellationToken cancellationToken)
    {
        try
        {
            var file = await backup.CreateAsync("manual", cancellationToken);
            await auditLogger.RecordAsync(AuditActions.BackupCreated, $"file={file.Name}", cancellationToken);
            return StatusCode(StatusCodes.Status201Created, new { file = View(file) });
        }
        catch (BackupFailedException ex)
        {
            await auditLogger.RecordAsync(AuditActions.BackupFailed, "reason=backup-failed", cancellationToken);
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = ex.Message });
        }
    }

    private object View(BackupFile file) => new
    {
        name = file.Name,
        sizeBytes = file.SizeBytes,
        createdAt = SyncTimeText.Iso(file.CreatedAt, runtime.Zone),
        createdAtJalali = SyncTimeText.Jalali(file.CreatedAt, runtime.Zone),
    };
}
