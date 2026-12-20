# Start, stop and inspect the Zharfa Demo 1 stack (Windows PowerShell / PowerShell 7).
#
#   .\deploy\zharfa.ps1 up        build (if needed) and start in the background
#   .\deploy\zharfa.ps1 down      stop; database data is kept
#   .\deploy\zharfa.ps1 restart   rebuild and restart everything
#   .\deploy\zharfa.ps1 status    show container status
#   .\deploy\zharfa.ps1 logs      follow API logs (Ctrl+C to stop)
#   .\deploy\zharfa.ps1 reset     stop AND delete the database (asks first)
#   .\deploy\zharfa.ps1 backup    back up the database now (file in ZHARFA_BACKUP_DIR)
#   .\deploy\zharfa.ps1 backups   list backup files, newest first
#   .\deploy\zharfa.ps1 restore <file>  restore a backup (asks first; backs up the current data before)
#
# In demo mode, up/restart also start the Mabna simulator (when present) and
# include docker-compose.purchasing-dev.yml so purchasing KPIs have a source map.
#
# If PowerShell blocks the script, run it once with:
#   powershell -ExecutionPolicy Bypass -File .\deploy\zharfa.ps1 up

param(
    [ValidateSet('up', 'down', 'restart', 'status', 'logs', 'reset', 'backup', 'backups', 'restore')]
    [string]$Command = 'up',
    [string]$File = ''
)

$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')

function Get-EnvDataMode {
    if (-not (Test-Path 'deploy/.env')) {
        return ''
    }
    $line = Get-Content 'deploy/.env' |
        Where-Object { $_ -match '^ZHARFA_DATA_MODE=' } |
        Select-Object -Last 1
    if (-not $line) {
        return ''
    }
    return ($line -replace '^ZHARFA_DATA_MODE=', '').Trim()
}

function Get-ComposeFiles {
    param([string]$Mode)

    $files = @('-f', 'deploy/docker-compose.yml')
    if (Test-Path 'deploy/docker-compose.9router.yml') {
        $files += @('-f', 'deploy/docker-compose.9router.yml')
    }
    if ($Mode -eq 'demo' -and (Test-Path 'deploy/docker-compose.purchasing-dev.yml')) {
        # Precheck the MERGED simulator map the dev override mounts (Phase 8: one file — the
        # purchase example plus the sales example). Build steps: mabna-sim README §3.
        $map = 'deploy/mabna-sim/generated/source-map.json'
        $allow = 'deploy/mabna-sim/generated/allowlist.txt'
        if (-not (Test-Path $map) -or -not (Test-Path $allow)) {
            Write-Error @"
demo mode needs the Mabna simulator's MERGED map and allowlist (one file each):
  $map   (purchase example + sales example, deep-merged)
  $allow
Build them from the committed Sim* examples — see deploy/mabna-sim/README.md, §3
'Gitignored outputs for the sync and the flows'. Upgrading a Release 1 checkout? The old
generated/purchase-source-map.json (pre-Phase-8 name) is the purchase half: merge it with
the sales example into generated/source-map.json (or rename it, then add the sales entities).
"@
        }
        $files += @('-f', 'deploy/docker-compose.purchasing-dev.yml')
    }
    return $files
}

function Invoke-Compose {
    param(
        [string[]]$ComposeFiles,
        [Parameter(ValueFromRemainingArguments = $true)]
        [string[]]$ComposeArgs
    )
    & docker compose @ComposeFiles @ComposeArgs
    if ($LASTEXITCODE -ne 0) {
        throw "docker compose exited with code $LASTEXITCODE"
    }
}

function Assert-EnvFile {
    if (-not (Test-Path 'deploy/.env')) {
        Write-Error "deploy/.env is missing. Copy deploy/.env.example to deploy/.env and set POSTGRES_PASSWORD."
    }
}

function Start-MabnaSimIfDemo {
    param([string]$Mode)
    if ($Mode -ne 'demo' -or -not (Test-Path 'deploy/docker-compose.mabna-sim.yml')) {
        return
    }
    Write-Host 'Starting Mabna simulator (demo)…'
    & docker compose -f deploy/docker-compose.mabna-sim.yml up -d
    if ($LASTEXITCODE -ne 0) {
        throw "docker compose (mabna-sim) exited with code $LASTEXITCODE"
    }
}

switch ($Command) {
    'up' {
        Assert-EnvFile
        $mode = Get-EnvDataMode
        $files = Get-ComposeFiles -Mode $mode
        Start-MabnaSimIfDemo -Mode $mode
        Invoke-Compose -ComposeFiles $files up --build -d
        $port = '8080'
        $portLine = Get-Content 'deploy/.env' |
            Where-Object { $_ -match '^ZHARFA_PORT=' } |
            Select-Object -Last 1
        if ($portLine) {
            $port = ($portLine -replace '^ZHARFA_PORT=', '').Trim()
        }
        Write-Host ''
        Write-Host "Zharfa is starting. Open http://localhost:$port"
        if ($mode -eq 'demo') {
            Write-Host 'Demo purchasing uses the simulator map. Pick a Jalali month with seed data (e.g. 1405-08),'
            Write-Host 'or run Sync now from تنظیمات ← همگام‌سازی داده after the simulator is healthy.'
        }
    }
    'restart' {
        Assert-EnvFile
        $mode = Get-EnvDataMode
        $files = Get-ComposeFiles -Mode $mode
        Start-MabnaSimIfDemo -Mode $mode
        Invoke-Compose -ComposeFiles $files up --build -d --force-recreate
    }
    'down' {
        $mode = Get-EnvDataMode
        if (-not $mode) { $mode = 'demo' }
        $files = Get-ComposeFiles -Mode $mode
        Invoke-Compose -ComposeFiles $files down
    }
    'status' {
        $mode = Get-EnvDataMode
        if (-not $mode) { $mode = 'demo' }
        $files = Get-ComposeFiles -Mode $mode
        Invoke-Compose -ComposeFiles $files ps
    }
    'logs' {
        $mode = Get-EnvDataMode
        if (-not $mode) { $mode = 'demo' }
        $files = Get-ComposeFiles -Mode $mode
        Invoke-Compose -ComposeFiles $files logs -f api
    }
    'reset' {
        $mode = Get-EnvDataMode
        if (-not $mode) { $mode = 'demo' }
        $files = Get-ComposeFiles -Mode $mode
        $answer = Read-Host "This deletes the Zharfa database volume. Type 'yes' to continue"
        if ($answer -eq 'yes') {
            Invoke-Compose -ComposeFiles $files down -v
            Write-Host "Database removed. Run '.\deploy\zharfa.ps1 up' to start fresh."
        } else {
            Write-Host 'Cancelled.'
        }
    }
    'backup' {
        Assert-EnvFile
        $files = Get-ComposeFiles -Mode (Get-EnvDataMode)
        Invoke-Compose -ComposeFiles $files exec -T backup sh /tmp/backup-agent.sh once manual
    }
    'backups' {
        Assert-EnvFile
        $files = Get-ComposeFiles -Mode (Get-EnvDataMode)
        Invoke-Compose -ComposeFiles $files exec -T backup sh /tmp/backup-agent.sh list
    }
    'restore' {
        Assert-EnvFile
        if (-not $File) {
            Write-Error "Usage: .\deploy\zharfa.ps1 restore <zharfa-....dump>   (see: .\deploy\zharfa.ps1 backups)"
        }
        $files = Get-ComposeFiles -Mode (Get-EnvDataMode)
        $answer = Read-Host "This replaces the Zharfa database with $File. Type 'yes' to continue"
        if ($answer -ne 'yes') {
            Write-Host 'Cancelled.'
            return
        }
        Write-Host 'Backing up the current data first…'
        Invoke-Compose -ComposeFiles $files exec -T backup sh /tmp/backup-agent.sh once pre-restore
        Invoke-Compose -ComposeFiles $files stop api
        try {
            Invoke-Compose -ComposeFiles $files exec -T backup sh /tmp/backup-agent.sh restore $File
            Write-Host "Restored $File."
        } catch {
            Write-Host 'Restore failed; the database was left as it was (single transaction).'
            throw
        } finally {
            Invoke-Compose -ComposeFiles $files start api
        }
    }
}
