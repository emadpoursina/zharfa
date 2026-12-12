# Zharfa install helper for a release-bundle install (the manager's laptop).
# Windows PowerShell 5.1 or PowerShell 7. Keep this file ASCII-only: 5.1 misreads
# UTF-8 without a BOM.
#
# The install folder (default: the folder this script is in, e.g. C:\Zharfa) holds:
#   zharfa.ps1                 this script (replaced by the newer copy after each successful update)
#   config\.env                the install's settings and secrets (never part of a bundle)
#   config\mabna-config\       purchasing source map + allowlist (default ZHARFA_MABNA_CONFIG_DIR)
#   backups\                   database dumps (default ZHARFA_BACKUP_DIR)
#   bundles\                   drop new zharfa-<version>.zip files here (used by update-latest)
#   releases\<version>\        unpacked bundles; only the current and the previous one are kept
#   state\current-version.txt  the running release; state\previous-version.txt the one before
#   state\update-status.json   progress of the last update (read by the shortcut and, later, the app)
#   state\update.log           update log
#
# Commands:
#   zharfa.ps1 up | down | restart | status | logs | version
#   zharfa.ps1 backup | backups
#   zharfa.ps1 restore <file>           replace the database with a backup (asks first)
#   zharfa.ps1 update <bundle.zip|folder> [-AllowDowngrade]
#                                       non-interactive update; rolls back by itself on failure
#   zharfa.ps1 update-latest            newest zharfa-*.zip in bundles\, Desktop, or Downloads
#   zharfa.ps1 update-url <https-url>   download a zip (Google Drive or direct) and update
#   zharfa.ps1 protocol <zharfa:...>    used by Settings -> Update (custom protocol)
#   zharfa.ps1 install-shortcut         desktop shortcut + zharfa: protocol (Windows)
#
# update writes state\update-status.json as it goes:
#   updating -> backing-up -> loading -> starting -> done
#   and on a failure after the new version started: rolling-back -> failed (rolledBack true/false).
# Exit codes: 0 done or nothing to do, 1 failed, 2 usage or setup error, 3 another update is running.
#
# If PowerShell blocks the script:  powershell -ExecutionPolicy Bypass -File C:\Zharfa\zharfa.ps1 status

param(
    [Parameter(Position = 0)]
    [ValidateSet('up', 'down', 'restart', 'status', 'logs', 'version', 'backup', 'backups', 'restore',
        'update', 'update-latest', 'update-url', 'protocol', 'install-shortcut')]
    [string]$Command = 'status',
    [Parameter(Position = 1)]
    [string]$Path = '',
    [string]$Bundle = '',
    [string]$Root = '',
    [switch]$AllowDowngrade,
    [int]$HealthTimeoutSeconds = 300
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

if (-not $Root) { $Root = $PSScriptRoot }
$Root = (Resolve-Path -LiteralPath $Root).Path

# Compose project name: the clone install used "zharfa", so the database volume
# (zharfa_zharfa-postgres) and container names carry over. ZHARFA_PROJECT exists for tests only.
$Project = if ($env:ZHARFA_PROJECT) { $env:ZHARFA_PROJECT } else { 'zharfa' }

$ConfigDir = Join-Path $Root 'config'
$EnvFile = Join-Path $ConfigDir '.env'
$ReleasesDir = Join-Path $Root 'releases'
$BundlesDir = Join-Path $Root 'bundles'
$StateDir = Join-Path $Root 'state'
$CurrentFile = Join-Path $StateDir 'current-version.txt'
$PreviousFile = Join-Path $StateDir 'previous-version.txt'
$StatusFile = Join-Path $StateDir 'update-status.json'
$LogFile = Join-Path $StateDir 'update.log'
$LockFile = Join-Path $StateDir 'update.lock'
$Utf8 = New-Object System.Text.UTF8Encoding($false)
$VersionPattern = '^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.]+)?$'

# ---------------------------------------------------------------- helpers

function Write-Log {
    param([string]$Message, [switch]$NoHost)
    if (-not (Test-Path -LiteralPath $StateDir)) { New-Item -ItemType Directory -Path $StateDir | Out-Null }
    if ((Test-Path -LiteralPath $LogFile) -and ((Get-Item -LiteralPath $LogFile).Length -gt 2MB)) {
        Move-Item -LiteralPath $LogFile -Destination "$LogFile.1" -Force
    }
    $line = '{0}  {1}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Message
    [System.IO.File]::AppendAllText($LogFile, $line + [Environment]::NewLine, $Utf8)
    if (-not $NoHost) { Write-Host $Message }
}

# Runs a native command without letting its stderr (docker writes progress there)
# become a terminating error; every line goes to the log. Returns ExitCode + Output.
function Invoke-Native {
    param([string]$Exe, [string[]]$Arguments, [switch]$Quiet)
    $lines = New-Object System.Collections.Generic.List[string]
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & $Exe @Arguments 2>&1 | ForEach-Object {
            $text = if ($_ -is [System.Management.Automation.ErrorRecord]) { $_.Exception.Message } else { [string]$_ }
            $lines.Add($text)
            Write-Log $text -NoHost:$Quiet
        }
        $code = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $old
    }
    return [pscustomobject]@{ ExitCode = $code; Output = $lines.ToArray() }
}

function Read-EnvValue {
    param([string]$Name)
    if (-not (Test-Path -LiteralPath $EnvFile)) { return '' }
    $value = ''
    foreach ($line in [System.IO.File]::ReadAllLines($EnvFile)) {
        if ($line -match ('^\s*' + [regex]::Escape($Name) + '=(.*)$')) {
            $value = $Matches[1].Trim().Trim('"').Trim("'")
        }
    }
    return $value
}

function Test-AbsolutePath {
    param([string]$Value)
    return ($Value -match '^[A-Za-z]:[\\/]') -or ($Value -match '^[\\/]')
}

# Compose resolves relative paths against the release folder, which changes with
# every update, so the data folders must be absolute: either from config\.env or
# the install's own defaults.
function Set-ComposeEnvironment {
    if (-not (Test-Path -LiteralPath $EnvFile)) {
        throw "Settings file missing: $EnvFile (copy .env.example from the bundle and fill it in)."
    }
    $defaults = @{
        'ZHARFA_BACKUP_DIR'       = (Join-Path $Root 'backups')
        'ZHARFA_MABNA_CONFIG_DIR' = (Join-Path $ConfigDir 'mabna-config')
    }
    foreach ($name in $defaults.Keys) {
        $value = Read-EnvValue $name
        if ($value) {
            if (-not (Test-AbsolutePath $value)) {
                throw "$name in $EnvFile must be an absolute path (got '$value')."
            }
            Set-Item -Path "env:$name" -Value $value
        } else {
            Set-Item -Path "env:$name" -Value $defaults[$name]
        }
        if (-not (Test-Path -LiteralPath (Get-Item "env:$name").Value)) {
            New-Item -ItemType Directory -Path (Get-Item "env:$name").Value | Out-Null
        }
    }
}

function Get-InstalledVersion {
    param([string]$File)
    if (-not (Test-Path -LiteralPath $File)) { return '' }
    return ([System.IO.File]::ReadAllText($File)).Trim()
}

function Set-InstalledVersion {
    param([string]$File, [string]$Version)
    [System.IO.File]::WriteAllText($File, $Version + [Environment]::NewLine, $Utf8)
}

function Get-ReleaseDir {
    param([string]$Version)
    return (Join-Path $ReleasesDir $Version)
}

function Invoke-Compose {
    param([string]$Version, [string[]]$Arguments, [switch]$Quiet)
    $file = Join-Path (Get-ReleaseDir $Version) 'docker-compose.yml'
    if (-not (Test-Path -LiteralPath $file)) { throw "Release $Version is not installed ($file missing)." }
    $all = @('compose', '-p', $Project, '-f', $file, '--env-file', $EnvFile) + $Arguments
    return (Invoke-Native -Exe 'docker' -Arguments $all -Quiet:$Quiet)
}

function Assert-Compose {
    param([string]$Version, [string[]]$Arguments)
    $r = Invoke-Compose -Version $Version -Arguments $Arguments
    if ($r.ExitCode -ne 0) { throw "docker compose $($Arguments -join ' ') failed (exit $($r.ExitCode))." }
}

function Get-CurrentOrFail {
    $current = Get-InstalledVersion $CurrentFile
    if (-not $current) { throw "No release is installed yet. Run: zharfa.ps1 update <zharfa-x.y.z.zip>" }
    return $current
}

function ConvertTo-VersionKey {
    # Returns @([version]core, isRelease, prerelease) for comparison.
    param([string]$Version)
    $parts = $Version.Split('-', 2)
    $pre = if ($parts.Length -gt 1) { $parts[1] } else { '' }
    return @([version]$parts[0], ($pre -eq ''), $pre)
}

function Compare-Version {
    param([string]$A, [string]$B)
    $ka = ConvertTo-VersionKey $A
    $kb = ConvertTo-VersionKey $B
    $c = $ka[0].CompareTo($kb[0])
    if ($c -ne 0) { return $c }
    if ($ka[1] -ne $kb[1]) { if ($ka[1]) { return 1 } else { return -1 } }
    return [string]::CompareOrdinal($ka[2], $kb[2])
}

function Get-Port {
    $port = Read-EnvValue 'ZHARFA_PORT'
    if (-not $port) { $port = '8080' }
    return $port
}

function Get-Health {
    try {
        return Invoke-RestMethod -UseBasicParsing -TimeoutSec 5 -Uri ("http://127.0.0.1:{0}/api/health" -f (Get-Port))
    } catch {
        return $null
    }
}

function Get-HealthVersion {
    param($Health)
    if ($null -eq $Health) { return '' }
    if ($Health.PSObject.Properties.Name -contains 'version') { return [string]$Health.version }
    return ''
}

function Get-ContainerName {
    param([string]$Service)
    return "$Project-$Service-1"
}

function Test-ContainerRunning {
    param([string]$Service)
    $r = Invoke-Native -Exe 'docker' -Arguments @('inspect', '-f', '{{.State.Running}}', (Get-ContainerName $Service)) -Quiet
    return ($r.ExitCode -eq 0 -and ($r.Output -join '').Trim() -eq 'true')
}

# Waits until /api/health reports the expected version. Gives up early when the
# API container keeps restarting (e.g. a migration failed at startup).
function Wait-Healthy {
    param([string]$Expected, [int]$TimeoutSeconds)
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $last = 'no answer'
    while ((Get-Date) -lt $deadline) {
        $h = Get-Health
        if ($null -ne $h) {
            $got = Get-HealthVersion $h
            if ([string]$h.status -eq 'ok' -and $got -eq $Expected) {
                Write-Log "health ok, version $got"
                return $true
            }
            $last = "status '$($h.status)', version '$got'"
        }
        $r = Invoke-Native -Exe 'docker' -Arguments @('inspect', '-f', '{{.RestartCount}}', (Get-ContainerName 'api')) -Quiet
        if ($r.ExitCode -eq 0) {
            $restarts = 0
            [void][int]::TryParse(($r.Output -join '').Trim(), [ref]$restarts)
            if ($restarts -ge 3) {
                Write-Log "the API restarted $restarts times; giving up on it"
                return $false
            }
        }
        Start-Sleep -Seconds 3
    }
    Write-Log "health check timed out after $TimeoutSeconds s ($last)"
    return $false
}

function Write-ApiLogTail {
    $r = Invoke-Native -Exe 'docker' -Arguments @('logs', '--tail', '150', (Get-ContainerName 'api')) -Quiet
    Write-Log '--- last API log lines (also in update.log) ---' -NoHost
    if ($r.ExitCode -ne 0) { Write-Log '(no API container logs)' -NoHost }
}

# Status file: written whole to a temp file, then moved over the old one.
$script:Status = [ordered]@{}
function Set-Status {
    param([string]$State, [string]$Message = '')
    $script:Status['state'] = $State
    $script:Status['message'] = $Message
    $script:Status['updatedAt'] = (Get-Date).ToString('o')
    $json = ($script:Status | ConvertTo-Json -Depth 4)
    $tmp = "$StatusFile.tmp"
    [System.IO.File]::WriteAllText($tmp, $json, $Utf8)
    Move-Item -LiteralPath $tmp -Destination $StatusFile -Force
    if ($Message) { Write-Log "[$State] $Message" } else { Write-Log "[$State]" }
}

function Enter-UpdateLock {
    if (Test-Path -LiteralPath $LockFile) {
        $text = ([System.IO.File]::ReadAllText($LockFile)).Trim()
        $lockPid = 0
        if ([int]::TryParse($text, [ref]$lockPid) -and $lockPid -ne $PID -and (Get-Process -Id $lockPid -ErrorAction SilentlyContinue)) {
            return $false
        }
    }
    [System.IO.File]::WriteAllText($LockFile, [string]$PID, $Utf8)
    return $true
}

function Exit-UpdateLock {
    if (Test-Path -LiteralPath $LockFile) { Remove-Item -LiteralPath $LockFile -Force }
}

# Unpacks a bundle zip (or copies a bundle folder) into a staging folder under
# releases\ and returns the folder that holds manifest.json.
function Expand-Bundle {
    param([string]$Source)
    if (-not (Test-Path -LiteralPath $Source)) { throw "Bundle not found: $Source" }
    $staging = Join-Path $ReleasesDir ('.incoming-' + (Get-Date -Format 'yyyyMMddHHmmss'))
    New-Item -ItemType Directory -Path $staging | Out-Null
    if ((Get-Item -LiteralPath $Source).PSIsContainer) {
        Copy-Item -LiteralPath $Source -Destination $staging -Recurse
    } else {
        Expand-Archive -LiteralPath $Source -DestinationPath $staging
    }
    $manifest = Get-ChildItem -LiteralPath $staging -Recurse -Filter 'manifest.json' | Select-Object -First 1
    if (-not $manifest) { throw "Not a Zharfa bundle (no manifest.json): $Source" }
    return [pscustomobject]@{ Staging = $staging; Dir = $manifest.DirectoryName }
}

function Get-ComposeImages {
    param([string]$ReleaseDir)
    $images = @()
    foreach ($line in [System.IO.File]::ReadAllLines((Join-Path $ReleaseDir 'docker-compose.yml'))) {
        if ($line -match '^\s+image:\s*(\S+)\s*$') { $images += $Matches[1] }
    }
    return $images
}

function Remove-OldReleases {
    param([string[]]$Keep)
    if (-not (Test-Path -LiteralPath $ReleasesDir)) { return }
    foreach ($dir in Get-ChildItem -LiteralPath $ReleasesDir -Directory) {
        if ($Keep -contains $dir.Name) { continue }
        if ($dir.Name -match $VersionPattern) {
            Write-Log "removing old release $($dir.Name)"
            [void](Invoke-Native -Exe 'docker' -Arguments @('image', 'rm', "zharfa-api:$($dir.Name)", "zharfa-web:$($dir.Name)") -Quiet)
        }
        Remove-Item -LiteralPath $dir.FullName -Recurse -Force
    }
}

function Backup-Database {
    param([string]$Reason)
    $r = Invoke-Native -Exe 'docker' -Arguments @('exec', (Get-ContainerName 'backup'), 'sh', '/tmp/backup-agent.sh', 'once', $Reason)
    $file = $r.Output | Where-Object { $_ -match '^zharfa-.*\.dump$' } | Select-Object -Last 1
    if ($r.ExitCode -ne 0 -or -not $file) { return '' }
    return [string]$file
}

# ---------------------------------------------------------------- update

function Invoke-Rollback {
    param([string]$From, [string]$BackupFile, [string]$Reason)
    Write-ApiLogTail
    if (-not $BackupFile) {
        # New install: nothing to go back to. Stop the app; the data volume is left for diagnosis.
        Set-Status 'rolling-back' "$Reason Stopping the new install."
        if (Test-ContainerRunning 'api') { [void](Invoke-Native -Exe 'docker' -Arguments @('stop', (Get-ContainerName 'api'))) }
        if (Test-ContainerRunning 'web') { [void](Invoke-Native -Exe 'docker' -Arguments @('stop', (Get-ContainerName 'web'))) }
        $script:Status['rolledBack'] = $false
        Set-Status 'failed' "$Reason This was a new install, so there is nothing to go back to; the app is stopped. See state\update.log."
        return
    }
    Set-Status 'rolling-back' "$Reason Restoring the database from $BackupFile and going back to $(if ($From) { $From } else { 'the previous install' })."
    if (Test-ContainerRunning 'api') { [void](Invoke-Native -Exe 'docker' -Arguments @('stop', (Get-ContainerName 'api'))) }
    if (Test-ContainerRunning 'web') { [void](Invoke-Native -Exe 'docker' -Arguments @('stop', (Get-ContainerName 'web'))) }
    if (-not (Test-ContainerRunning 'backup')) {
        throw "The backup service is not running, so the database could not be restored. The app is stopped. Restore $BackupFile by hand (README, 'Restore')."
    }
    $r = Invoke-Native -Exe 'docker' -Arguments @('exec', (Get-ContainerName 'backup'), 'sh', '/tmp/backup-agent.sh', 'restore-replace', $BackupFile)
    if ($r.ExitCode -ne 0) {
        $script:Status['rolledBack'] = $false
        Set-Status 'failed' "$Reason The database restore from $BackupFile also failed; the app is stopped. See state\update.log."
        return
    }
    if (-not $From) {
        $script:Status['rolledBack'] = $false
        Set-Status 'failed' "$Reason The database was restored from $BackupFile. There is no earlier release here to start; start the previous install the way it was started before."
        return
    }
    $up = Invoke-Compose -Version $From -Arguments @('up', '-d', '--remove-orphans')
    if ($up.ExitCode -eq 0 -and (Wait-Healthy -Expected $From -TimeoutSeconds $HealthTimeoutSeconds)) {
        $script:Status['rolledBack'] = $true
        Set-Status 'failed' "$Reason Rolled back: version $From is running again with the data from before the update."
    } else {
        $script:Status['rolledBack'] = $false
        Set-Status 'failed' "$Reason The database was restored, but version $From did not come back up. See state\update.log."
    }
}

function Invoke-Update {
    param([string]$Source)

    $current = Get-InstalledVersion $CurrentFile
    $script:Status = [ordered]@{
        state       = 'updating'
        fromVersion = $current
        toVersion   = ''
        bundle      = $Source
        backup      = ''
        rolledBack  = $false
        startedAt   = (Get-Date).ToString('o')
        updatedAt   = ''
        message     = ''
        log         = $LogFile
    }
    Set-Status 'updating' "Checking $Source"

    $stage = 'preflight'
    $apiStopped = $false
    $backupFile = ''
    $newVersion = ''
    $expanded = $null
    try {
        # --- preflight: nothing on the running install changes here
        Set-ComposeEnvironment
        Assert-DockerRunning

        $expanded = Expand-Bundle $Source
        $manifest = Get-Content -LiteralPath (Join-Path $expanded.Dir 'manifest.json') -Raw | ConvertFrom-Json
        $newVersion = [string]$manifest.version
        if ($newVersion -notmatch $VersionPattern) { throw "The bundle has an invalid version '$newVersion'." }
        $script:Status['toVersion'] = $newVersion

        if ($current -and $current -eq $newVersion) {
            Set-Status 'done' "Version $newVersion is already installed; nothing to do."
            return 0
        }
        if ($current -and (Compare-Version $newVersion $current) -lt 0 -and -not $AllowDowngrade) {
            throw "The bundle ($newVersion) is older than the installed version ($current). Database changes only go forward, so this is refused."
        }

        $imagesFile = Join-Path $expanded.Dir ([string]$manifest.imagesFile)
        if (-not (Test-Path -LiteralPath $imagesFile)) { throw "The bundle has no $($manifest.imagesFile)." }
        $sha = (Get-FileHash -LiteralPath $imagesFile -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($sha -ne ([string]$manifest.imagesSha256).ToLowerInvariant()) {
            throw 'The bundle is damaged (image checksum mismatch). Copy it again.'
        }

        $releaseDir = Get-ReleaseDir $newVersion
        if (Test-Path -LiteralPath $releaseDir) { Remove-Item -LiteralPath $releaseDir -Recurse -Force }
        Move-Item -LiteralPath $expanded.Dir -Destination $releaseDir
        Remove-Item -LiteralPath $expanded.Staging -Recurse -Force -ErrorAction SilentlyContinue
        $expanded = $null
        $imagesFile = Join-Path $releaseDir ([string]$manifest.imagesFile)

        # --- backing-up: stop the API so nothing changes after the backup
        $stage = 'backing-up'
        $volume = Invoke-Native -Exe 'docker' -Arguments @('volume', 'inspect', "$($Project)_zharfa-postgres") -Quiet
        $newInstall = (-not $current) -and ($volume.ExitCode -ne 0) -and -not (Test-ContainerRunning 'backup')
        if ($newInstall) {
            Set-Status 'backing-up' 'New install: there is no database to back up yet'
        } else {
            Set-Status 'backing-up' 'Backing up the database'
            if (-not (Test-ContainerRunning 'backup')) {
                if (-not $current) { throw "The backup service ($(Get-ContainerName 'backup')) is not running. Start the current install first." }
                Assert-Compose -Version $current -Arguments @('up', '-d', 'db', 'backup')
                Start-Sleep -Seconds 5
            }
            if (Test-ContainerRunning 'api') {
                [void](Invoke-Native -Exe 'docker' -Arguments @('stop', (Get-ContainerName 'api')))
                $apiStopped = $true
            }
            $backupFile = Backup-Database 'pre-update'
            if (-not $backupFile) { throw 'The database backup failed.' }
            # A rollback restores through the new release's backup service, which mounts
            # ZHARFA_BACKUP_DIR; the running one must have written to that same folder.
            if (-not (Test-Path -LiteralPath (Join-Path $env:ZHARFA_BACKUP_DIR $backupFile))) {
                throw "The running install wrote its backup ($backupFile) outside $env:ZHARFA_BACKUP_DIR. Set ZHARFA_BACKUP_DIR in config\.env to the folder it uses."
            }
            $script:Status['backup'] = $backupFile
            Write-Log "backup: $backupFile"
        }

        # --- loading
        $stage = 'loading'
        Set-Status 'loading' "Loading the images of version $newVersion"
        $load = Invoke-Native -Exe 'docker' -Arguments @('load', '-i', $imagesFile)
        if ($load.ExitCode -ne 0) { throw 'Loading the images failed.' }
        foreach ($image in Get-ComposeImages $releaseDir) {
            $r = Invoke-Native -Exe 'docker' -Arguments @('image', 'inspect', '--format', '{{.Id}}', $image) -Quiet
            if ($r.ExitCode -ne 0) { throw "Image $image is missing after loading the bundle." }
        }
        Remove-Item -LiteralPath $imagesFile -Force

        # --- starting: from here a failure rolls back
        $stage = 'starting'
        Set-Status 'starting' "Starting version $newVersion"
        $up = Invoke-Compose -Version $newVersion -Arguments @('up', '-d', '--remove-orphans')
        if ($up.ExitCode -ne 0) { throw "Starting version $newVersion failed." }
        if (-not (Wait-Healthy -Expected $newVersion -TimeoutSeconds $HealthTimeoutSeconds)) {
            throw "Version $newVersion did not become healthy."
        }

        # --- done
        if ($current) { Set-InstalledVersion $PreviousFile $current }
        Set-InstalledVersion $CurrentFile $newVersion
        $newScript = Join-Path $releaseDir 'zharfa.ps1'
        $rootScript = Join-Path $Root 'zharfa.ps1'
        if ((Test-Path -LiteralPath $newScript) -and ($newScript -ne $rootScript)) {
            Copy-Item -LiteralPath $newScript -Destination $rootScript -Force
        }
        $keep = @($newVersion)
        if ($current) { $keep += $current }
        Remove-OldReleases -Keep $keep
        Set-Status 'done' "Version $newVersion is running."
        return 0
    } catch {
        $reason = $_.Exception.Message
        if ($expanded) { Remove-Item -LiteralPath $expanded.Staging -Recurse -Force -ErrorAction SilentlyContinue }
        if ($stage -eq 'starting') {
            try {
                Invoke-Rollback -From $current -BackupFile $backupFile -Reason $reason
                # After a clean rollback the failed release is not kept (its images are large);
                # when the rollback itself failed it stays for diagnosis.
                if ($script:Status['rolledBack'] -eq $true -and $newVersion) {
                    $keep = @($current)
                    $previous = Get-InstalledVersion $PreviousFile
                    if ($previous) { $keep += $previous }
                    Remove-OldReleases -Keep $keep
                }
            } catch {
                $script:Status['rolledBack'] = $false
                Set-Status 'failed' "$reason Rollback failed: $($_.Exception.Message)"
            }
            return 1
        }
        # Before the new version started: the running install is untouched apart from a stopped API.
        if ($apiStopped) { [void](Invoke-Native -Exe 'docker' -Arguments @('start', (Get-ContainerName 'api'))) }
        if ($stage -eq 'preflight') {
            Set-Status 'failed' "$reason Nothing was changed."
        } else {
            Set-Status 'failed' "$reason Nothing was changed; version $current keeps running."
        }
        return 1
    }
}

function Get-BundleSearchDirs {
    $dirs = New-Object System.Collections.Generic.List[string]
    $dirs.Add($BundlesDir)
    try { $dirs.Add([Environment]::GetFolderPath('Desktop')) } catch { }
    try { $dirs.Add((Join-Path ([Environment]::GetFolderPath('UserProfile')) 'Downloads')) } catch { }
    $out = New-Object System.Collections.Generic.List[string]
    foreach ($d in $dirs) {
        if ($d -and (Test-Path -LiteralPath $d) -and -not $out.Contains($d)) { $out.Add($d) }
    }
    return $out
}

function Get-LatestBundle {
    $best = $null
    $bestVersion = ''
    foreach ($dir in Get-BundleSearchDirs) {
        foreach ($f in Get-ChildItem -LiteralPath $dir -Filter 'zharfa-*.zip' -File -ErrorAction SilentlyContinue) {
            $v = $f.BaseName.Substring('zharfa-'.Length)
            if ($v -notmatch $VersionPattern) { continue }
            if (-not $best -or (Compare-Version $v $bestVersion) -gt 0) {
                $best = $f
                $bestVersion = $v
            }
        }
    }
    if (-not $best) { return $null }
    return [pscustomobject]@{ File = $best.FullName; Version = $bestVersion }
}

function Test-DockerEngine {
    $info = Invoke-Native -Exe 'docker' -Arguments @('info', '--format', '{{.ServerVersion}}') -Quiet
    return ($info.ExitCode -eq 0)
}

function Assert-DockerRunning {
    if (Test-DockerEngine) { return }
    $exe = 'C:\Program Files\Docker\Docker\Docker Desktop.exe'
    if ($env:OS -eq 'Windows_NT' -and (Test-Path -LiteralPath $exe)) {
        Write-Host 'Starting Docker Desktop...'
        Write-Log 'Starting Docker Desktop'
        Start-Process -FilePath $exe | Out-Null
        $deadline = (Get-Date).AddSeconds(120)
        while ((Get-Date) -lt $deadline) {
            Start-Sleep -Seconds 3
            if (Test-DockerEngine) { return }
        }
    }
    throw 'Docker is not running. Start Docker Desktop and try again.'
}

function Get-DriveFileId {
    param([string]$Url)
    if ($Url -match 'drive\.google\.com/file/d/([A-Za-z0-9_-]+)') { return $Matches[1] }
    if ($Url -match 'drive\.google\.com/open\?id=([A-Za-z0-9_-]+)') { return $Matches[1] }
    if ($Url -match 'drive\.google\.com/.*[?&]id=([A-Za-z0-9_-]+)') { return $Matches[1] }
    return $null
}

function ConvertFrom-UpdateProtocol {
    param([string]$Raw)
    if (-not $Raw) { return $null }
    $text = $Raw.Trim().Trim('"')
    if ($text -match '^zharfa:/{0,2}update-latest/?$') {
        return [pscustomobject]@{ Kind = 'latest'; Url = '' }
    }
    if ($text -match '^zharfa:/{0,2}update\?(.*)$') {
        foreach ($part in $Matches[1].Split('&')) {
            $kv = $part.Split('=', 2)
            if ($kv.Count -eq 2 -and $kv[0] -eq 'url') {
                return [pscustomobject]@{ Kind = 'url'; Url = [Uri]::UnescapeDataString($kv[1]) }
            }
        }
    }
    if ($text -match '^https://') {
        return [pscustomobject]@{ Kind = 'url'; Url = $text }
    }
    return $null
}

function Test-ZipMagic {
    param([string]$File)
    $fs = [System.IO.File]::OpenRead($File)
    try {
        $b0 = $fs.ReadByte(); $b1 = $fs.ReadByte()
        return ($b0 -eq 0x50 -and $b1 -eq 0x4B)
    } finally { $fs.Dispose() }
}

function Save-BundleFromUrl {
    param([string]$Url)
    if ($Url -notmatch '^https://') { throw 'The link must start with https://' }
    if (-not (Test-Path -LiteralPath $BundlesDir)) { New-Item -ItemType Directory -Path $BundlesDir | Out-Null }
    $tmp = Join-Path $BundlesDir ('.download-' + [guid]::NewGuid().ToString('n') + '.zip')
    $fetch = $Url
    $id = Get-DriveFileId $Url
    if ($id) { $fetch = "https://drive.usercontent.google.com/download?id=$id&export=download&confirm=t" }
    Write-Host "Downloading update..."
    Write-Log "download: $fetch"
    try {
        Invoke-WebRequest -Uri $fetch -OutFile $tmp -UseBasicParsing -TimeoutSec 1800
        if (-not (Test-ZipMagic $tmp)) {
            throw 'The download was not a Zharfa zip. On Google Drive, share the file as "Anyone with the link".'
        }
        $dest = Join-Path $BundlesDir 'zharfa-download.zip'
        if (Test-Path -LiteralPath $dest) { Remove-Item -LiteralPath $dest -Force }
        Move-Item -LiteralPath $tmp -Destination $dest
        return $dest
    } catch {
        if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue }
        throw
    }
}

function Register-UpdateProtocol {
    if ($env:OS -ne 'Windows_NT') { return }
    $ps = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $script = Join-Path $Root 'zharfa.ps1'
    $cmd = '"{0}" -NoProfile -ExecutionPolicy Bypass -NoExit -File "{1}" protocol "%1"' -f $ps, $script
    $key = 'HKCU:\Software\Classes\zharfa'
    New-Item -Path $key -Force | Out-Null
    Set-ItemProperty -Path $key -Name '(default)' -Value 'URL:Zharfa Update'
    New-ItemProperty -Path $key -Name 'URL Protocol' -Value '' -PropertyType String -Force | Out-Null
    New-Item -Path "$key\shell\open\command" -Force | Out-Null
    Set-ItemProperty -Path "$key\shell\open\command" -Name '(default)' -Value $cmd
}

function Invoke-UpdateFromUrl {
    param([string]$Url)
    $file = Save-BundleFromUrl -Url $Url
    return Invoke-Locked { Invoke-Update -Source $file }
}

function Invoke-UpdateLatest {
    $latest = Get-LatestBundle
    $current = Get-InstalledVersion $CurrentFile
    if (-not $latest) {
        Write-Host "No zharfa-<version>.zip in bundles, Desktop, or Downloads."
        return 2
    }
    if ($current -and (Compare-Version $latest.Version $current) -le 0) {
        Write-Host "Version $current is installed; the newest bundle ($($latest.Version)) is not newer. Nothing to do."
        return 0
    }
    Write-Host "Updating to $($latest.Version) from $($latest.File)"
    return Invoke-Locked { Invoke-Update -Source $latest.File }
}

function Invoke-Locked {
    param([scriptblock]$Body)
    if (-not (Test-Path -LiteralPath $StateDir)) { New-Item -ItemType Directory -Path $StateDir | Out-Null }
    if (-not (Test-Path -LiteralPath $ReleasesDir)) { New-Item -ItemType Directory -Path $ReleasesDir | Out-Null }
    if (-not (Enter-UpdateLock)) {
        Write-Host 'Another update is already running.'
        return 3
    }
    try {
        # Only the body's last output is its exit code.
        return [int](@(& $Body) | Select-Object -Last 1)
    } finally {
        Exit-UpdateLock
    }
}

# ---------------------------------------------------------------- commands

$exitCode = 0
try {
    switch ($Command) {
        'update' {
            $source = if ($Bundle) { $Bundle } else { $Path }
            if (-not $source) { Write-Host 'Usage: zharfa.ps1 update <zharfa-x.y.z.zip | bundle folder>'; $exitCode = 2; break }
            $source = (Resolve-Path -LiteralPath $source).Path
            $exitCode = Invoke-Locked { Invoke-Update -Source $source }
        }
        'update-latest' {
            $exitCode = Invoke-UpdateLatest
        }
        'update-url' {
            $source = if ($Bundle) { $Bundle } else { $Path }
            if (-not $source) { Write-Host 'Usage: zharfa.ps1 update-url <https://...>'; $exitCode = 2; break }
            $exitCode = Invoke-UpdateFromUrl -Url $source
        }
        'protocol' {
            $parsed = ConvertFrom-UpdateProtocol $Path
            if (-not $parsed) {
                Write-Host 'This updater link is not valid.'
                $exitCode = 2
                break
            }
            if ($parsed.Kind -eq 'url') {
                $exitCode = Invoke-UpdateFromUrl -Url $parsed.Url
            } else {
                $exitCode = Invoke-UpdateLatest
            }
        }
        'up' {
            Set-ComposeEnvironment
            Assert-Compose -Version (Get-CurrentOrFail) -Arguments @('up', '-d')
            Write-Host "Zharfa is starting. Open http://localhost:$(Get-Port)"
        }
        'restart' {
            Set-ComposeEnvironment
            Assert-Compose -Version (Get-CurrentOrFail) -Arguments @('up', '-d', '--force-recreate')
        }
        'down' {
            Set-ComposeEnvironment
            Assert-Compose -Version (Get-CurrentOrFail) -Arguments @('down')
        }
        'status' {
            $current = Get-InstalledVersion $CurrentFile
            Write-Host "Installed version: $(if ($current) { $current } else { '(none)' })"
            $previous = Get-InstalledVersion $PreviousFile
            if ($previous) { Write-Host "Previous version:  $previous" }
            $h = Get-Health
            if ($null -ne $h) { Write-Host "Running version:   $(Get-HealthVersion $h) ($($h.status))" } else { Write-Host 'Running version:   (not answering)' }
            if (Test-Path -LiteralPath $StatusFile) {
                $s = Get-Content -LiteralPath $StatusFile -Raw | ConvertFrom-Json
                Write-Host "Last update:       $($s.state) - $($s.message) ($($s.updatedAt))"
            }
            if ($current) {
                Set-ComposeEnvironment
                [void](Invoke-Compose -Version $current -Arguments @('ps'))
            }
        }
        'version' {
            $h = Get-Health
            Write-Host "Installed: $(Get-InstalledVersion $CurrentFile)"
            if ($null -ne $h) { Write-Host "Running:   $(Get-HealthVersion $h)" } else { Write-Host 'Running:   (not answering)' }
        }
        'logs' {
            Set-ComposeEnvironment
            & docker compose -p $Project -f (Join-Path (Get-ReleaseDir (Get-CurrentOrFail)) 'docker-compose.yml') --env-file $EnvFile logs -f api
        }
        'backup' {
            $file = Backup-Database 'manual'
            if (-not $file) { throw 'Backup failed (is Zharfa running?).' }
            Write-Host "Backup written: $file"
        }
        'backups' {
            [void](Invoke-Native -Exe 'docker' -Arguments @('exec', (Get-ContainerName 'backup'), 'sh', '/tmp/backup-agent.sh', 'list'))
        }
        'restore' {
            if (-not $Path) { Write-Host 'Usage: zharfa.ps1 restore <zharfa-....dump>   (see: zharfa.ps1 backups)'; $exitCode = 2; break }
            $answer = Read-Host "This replaces the Zharfa database with $Path. Type 'yes' to continue"
            if ($answer -ne 'yes') { Write-Host 'Cancelled.'; break }
            Write-Host 'Backing up the current data first...'
            if (-not (Backup-Database 'pre-restore')) { throw 'Backup before restore failed; nothing was changed.' }
            [void](Invoke-Native -Exe 'docker' -Arguments @('stop', (Get-ContainerName 'api')))
            $r = Invoke-Native -Exe 'docker' -Arguments @('exec', (Get-ContainerName 'backup'), 'sh', '/tmp/backup-agent.sh', 'restore-replace', $Path)
            [void](Invoke-Native -Exe 'docker' -Arguments @('start', (Get-ContainerName 'api')))
            if ($r.ExitCode -ne 0) { throw 'Restore failed; the database was left as it was.' }
            Write-Host "Restored $Path."
        }
        'install-shortcut' {
            if ($env:OS -ne 'Windows_NT') { throw 'install-shortcut works on Windows only.' }
            $desktop = [Environment]::GetFolderPath('Desktop')
            $shell = New-Object -ComObject WScript.Shell
            $lnk = $shell.CreateShortcut((Join-Path $desktop 'Zharfa update.lnk'))
            $lnk.TargetPath = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
            $lnk.Arguments = '-NoProfile -ExecutionPolicy Bypass -NoExit -File "{0}" update-latest' -f (Join-Path $Root 'zharfa.ps1')
            $lnk.WorkingDirectory = $Root
            $lnk.Description = 'Update Zharfa from a zip on the Desktop, in Downloads, or in bundles'
            $lnk.Save()
            Register-UpdateProtocol
            if (-not (Test-Path -LiteralPath $BundlesDir)) { New-Item -ItemType Directory -Path $BundlesDir | Out-Null }
            Write-Host "Shortcut created on the desktop. Settings -> Update can open this helper; or put zharfa-<version>.zip on the Desktop or in Downloads."
        }
    }
} catch {
    Write-Host "Error: $($_.Exception.Message)"
    $exitCode = 2
}
exit $exitCode
