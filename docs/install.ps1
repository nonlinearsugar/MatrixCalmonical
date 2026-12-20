<#
.SYNOPSIS
    MatrixCalmonical — One-Line Per-User Windows 11 Bootstrapper (x64 & ARM64).
.DESCRIPTION
    Downloads the latest official GitHub Release (.msi zero-%TEMP% per-user installer by default,
    or portable .scr with -PortableScr), verifies its SHA-256 digest (hard abort on mismatch),
    optionally verifies GitHub SLSA provenance if `gh` CLI is signed in, and installs per-user
    with zero UAC / Administrator elevation required.

    Quick Install (PowerShell):
      irm https://nonlinearsugar.github.io/MatrixCalmonical/install.ps1 | iex
#>
param(
    [string]$Version = '',
    [switch]$PortableScr,
    [switch]$NoLaunchConfig
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$repo = 'nonlinearsugar/MatrixCalmonical'

try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12 -bor [Net.SecurityProtocolType]::Tls13
} catch { }

$osArch = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture
$archSuffix = switch ($osArch) {
    ([System.Runtime.InteropServices.Architecture]::Arm64) { 'win-arm64' }
    default { 'win-x64' }
}

$headers = @{
    'User-Agent' = 'MatrixCalmonical-Bootstrapper/1.0'
    'Accept'     = 'application/vnd.github+json'
}

if ([string]::IsNullOrWhiteSpace($Version)) {
    Write-Host "Checking latest MatrixCalmonical release on GitHub ($archSuffix)..." -ForegroundColor Cyan
    $rel = Invoke-RestMethod -Uri "https://api.github.com/repos/$repo/releases/latest" -Headers $headers -TimeoutSec 30
    $tag = [string]$rel.tag_name
} else {
    $tag = $Version.Trim()
    if (-not $tag.StartsWith('v', [System.StringComparison]::OrdinalIgnoreCase)) {
        $tag = "v$tag"
    }
}

if ([string]::IsNullOrWhiteSpace($tag)) {
    throw 'Could not determine latest MatrixCalmonical release tag from GitHub.'
}

$ext = if ($PortableScr) { 'scr' } else { 'msi' }
$artifactName = "MatrixCalmonical-$archSuffix.$ext"
$baseUrl = "https://github.com/$repo/releases/download/$tag"

$stageDir = Join-Path ([System.IO.Path]::GetTempPath()) ("MatrixCalmonical-Install-" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force -Path $stageDir | Out-Null

try {
    $binPath = Join-Path $stageDir $artifactName
    $shaPath = Join-Path $stageDir "$artifactName.sha256"

    Write-Host "Downloading $artifactName ($tag)..." -ForegroundColor Cyan
    Invoke-WebRequest -Uri "$baseUrl/$artifactName" -OutFile $binPath -Headers $headers -UseBasicParsing -TimeoutSec 180
    Invoke-WebRequest -Uri "$baseUrl/$artifactName.sha256" -OutFile $shaPath -Headers $headers -UseBasicParsing -TimeoutSec 30

    Write-Host 'Verifying SHA-256 digest...' -ForegroundColor Cyan
    $expectedHash = (((Get-Content -LiteralPath $shaPath -Raw).Trim() -split '\s+')[0]).ToLowerInvariant()
    $actualHash = (Get-FileHash -LiteralPath $binPath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($expectedHash -notmatch '^[0-9a-f]{64}$' -or $actualHash -ne $expectedHash) {
        throw "SHA-256 integrity check FAILED for $artifactName (expected=$expectedHash, actual=$actualHash). Aborting install."
    }
    Write-Host "  OK  SHA-256 verified: $actualHash" -ForegroundColor Green

    $gh = Get-Command gh -ErrorAction Ignore
    if ($gh) {
        & $gh.Source auth status 2>$null | Out-Null
        if ($LASTEXITCODE -eq 0) {
            Write-Host 'Verifying GitHub SLSA build provenance attestation...' -ForegroundColor Cyan
            & $gh.Source attestation verify $binPath --repo $repo
            if ($LASTEXITCODE -ne 0) {
                throw "SLSA provenance attestation verification failed for $artifactName."
            }
        }
    }

    if ($PortableScr) {
        Write-Host 'Installing portable single-file screensaver per-user (zero UAC)...' -ForegroundColor Cyan
        $p = Start-Process -FilePath $binPath -ArgumentList '--install' -Wait -PassThru -NoNewWindow
        if ($p.ExitCode -ne 0) {
            throw "MatrixCalmonical --install exited with code $($p.ExitCode)."
        }
        $installedScr = Join-Path $env:LOCALAPPDATA 'MatrixCalmonical\MatrixCalmonical.scr'
    } else {
        Write-Host 'Installing per-user zero-%TEMP% MSI package (zero UAC)...' -ForegroundColor Cyan
        $msiLog = Join-Path $stageDir 'msi-install.log'
        $p = Start-Process -FilePath 'msiexec.exe' -ArgumentList @('/i', "`"$binPath`"", '/qn', '/norestart', '/l*v', "`"$msiLog`"") -Wait -PassThru -NoNewWindow
        if ($p.ExitCode -ne 0 -and $p.ExitCode -ne 3010) {
            throw "msiexec failed with exit code $($p.ExitCode). See log: $msiLog"
        }
        $installedScr = Join-Path $env:LOCALAPPDATA 'Programs\MatrixCalmonical\MatrixCalmonical.scr'
    }

    Write-Host "`nMatrixCalmonical $tag installed successfully!" -ForegroundColor Green
    Write-Host "  Installed binary: $installedScr"
    Write-Host '  Run settings:     Start Menu -> MatrixCalmonical Settings (or run with /c)'
    Write-Host '  Check updates:    MatrixCalmonical.scr --update'
}
finally {
    if (Test-Path -LiteralPath $stageDir) {
        Remove-Item -LiteralPath $stageDir -Recurse -Force -ErrorAction Ignore
    }
}
