# Parses the same Drive / protocol rules as zharfa.ps1 (ASCII). Fails if a case breaks.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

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

$failed = 0
function Expect($got, $want, $label) {
    if ($got -ne $want) {
        Write-Host "FAIL $label: got '$got' want '$want'"
        $script:failed++
    }
}

Expect (Get-DriveFileId 'https://drive.google.com/file/d/Abc_123-x/view?usp=sharing') 'Abc_123-x' 'file/d'
Expect (Get-DriveFileId 'https://drive.google.com/open?id=Abc_123-x') 'Abc_123-x' 'open?id'
Expect (Get-DriveFileId 'https://drive.google.com/uc?id=Abc_123-x&export=download') 'Abc_123-x' 'uc?id'
Expect (Get-DriveFileId 'https://example.com/zharfa-1.0.0.zip') $null 'not-drive'

$p = ConvertFrom-UpdateProtocol 'zharfa:update?url=https%3A%2F%2Fdrive.google.com%2Ffile%2Fd%2FAbc_123-x%2Fview'
Expect $p.Kind 'url' 'protocol kind'
Expect $p.Url 'https://drive.google.com/file/d/Abc_123-x/view' 'protocol url'
$p2 = ConvertFrom-UpdateProtocol '"zharfa://update-latest"'
Expect $p2.Kind 'latest' 'update-latest'
$p3 = ConvertFrom-UpdateProtocol 'http://evil.example/x'
if ($null -ne $p3) { Write-Host 'FAIL http rejected'; $failed++ }

if ($failed -gt 0) { Write-Host "$failed failed"; exit 1 }
Write-Host 'ok'
exit 0
