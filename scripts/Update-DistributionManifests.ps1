param(
    [Parameter(Mandatory = $true)]
    [string]$Version,

    [string]$ReleaseDate = "",
    [string]$RootDir = "",
    [string]$ArtifactsDir = "",
    [string]$WinX64Sha256 = "",
    [string]$WinArm64Sha256 = "",
    [string]$MacArm64Sha256 = "",
    [string]$MacX64Sha256 = "",
    [string]$IosArm64Sha256 = "",
    [long]$IosArm64SizeBytes = 0,
    [string]$IosReleaseNotes = "",
    [string]$RepoSlug = "nonlinearsugar/MatrixCalmonical"
)

$ErrorActionPreference = "Stop"

$cleanVer = $Version.Trim()
if ($cleanVer.StartsWith("v", [System.StringComparison]::OrdinalIgnoreCase)) {
    $cleanVer = $cleanVer.Substring(1)
}
$verObj = [version]$cleanVer
if ($verObj.Build -lt 0) {
    throw "Version '$Version' must be a 3-part SemVer string (e.g. 1.8.0)."
}
$buildCode = "$($verObj.Major * 100 + $verObj.Minor * 10 + $verObj.Build)"

if ([string]::IsNullOrWhiteSpace($ReleaseDate)) {
    $ReleaseDate = (Get-Date).ToString("yyyy-MM-dd")
}
if ($ReleaseDate -notmatch '^\d{4}-\d{2}-\d{2}$') {
    throw "ReleaseDate '$ReleaseDate' must match yyyy-MM-dd."
}

if ([string]::IsNullOrWhiteSpace($RootDir)) {
    $RootDir = Split-Path -Parent $PSScriptRoot
}
$RootDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($RootDir)
if (-not [string]::IsNullOrWhiteSpace($ArtifactsDir)) {
    $ArtifactsDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ArtifactsDir)
}

function Resolve-ArtifactSha256 {
    param([string]$FileName, [string]$ExplicitHash)

    $candidate = $ExplicitHash.Trim()
    if ([string]::IsNullOrWhiteSpace($candidate) -and -not [string]::IsNullOrWhiteSpace($ArtifactsDir)) {
        $sidecar = Join-Path $ArtifactsDir "$FileName.sha256"
        $binPath = Join-Path $ArtifactsDir $FileName
        if (Test-Path $sidecar) {
            $candidate = (((Get-Content $sidecar -Raw).Trim() -split '\s+')[0])
        }
        elseif (Test-Path $binPath) {
            $candidate = (Get-FileHash $binPath -Algorithm SHA256).Hash
        }
    }

    if ($candidate -notmatch '^[0-9a-fA-F]{64}$') {
        throw "Missing or invalid 64-hex SHA-256 digest for '$FileName' (got '$candidate')."
    }
    return $candidate.ToLowerInvariant()
}

$winX64Lower   = Resolve-ArtifactSha256 "MatrixCalmonical-win-x64.scr"        $WinX64Sha256
$winArm64Lower = Resolve-ArtifactSha256 "MatrixCalmonical-win-arm64.scr"      $WinArm64Sha256
$macArm64Lower = Resolve-ArtifactSha256 "MatrixCalmonical-macos-arm64.tar.gz" $MacArm64Sha256
$macX64Lower   = Resolve-ArtifactSha256 "MatrixCalmonical-macos-x64.tar.gz"   $MacX64Sha256
$iosArm64Lower = Resolve-ArtifactSha256 "MatrixCalmonical-ios-arm64.ipa"      $IosArm64Sha256

if ($IosArm64SizeBytes -le 0 -and -not [string]::IsNullOrWhiteSpace($ArtifactsDir)) {
    $ipaFile = Join-Path $ArtifactsDir "MatrixCalmonical-ios-arm64.ipa"
    if (Test-Path $ipaFile) {
        $IosArm64SizeBytes = (Get-Item $ipaFile).Length
    }
}
if ($IosArm64SizeBytes -le 0) {
    throw "Missing or non-positive iOS .ipa byte size (-IosArm64SizeBytes or MatrixCalmonical-ios-arm64.ipa in -ArtifactsDir)."
}

$utf8NoBom = [System.Text.UTF8Encoding]::new($false)
function Write-LfFile {
    param([string]$Path, [string]$Content)
    $dir = Split-Path -Parent $Path
    if (-not [string]::IsNullOrEmpty($dir)) {
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
    }
    $lf = ($Content -replace "`r`n", "`n").TrimEnd() + "`n"
    [System.IO.File]::WriteAllText($Path, $lf, $utf8NoBom)
}

# 1. WinGet version manifest (in-repo packaging/winget ONLY — never touches external winget-pkgs PRs)
$wingetDir = Join-Path $RootDir "packaging/winget"
$wingetVersionPath = Join-Path $wingetDir "nonlinearsugar.MatrixCalmonical.yaml"
$wingetInstallerPath = Join-Path $wingetDir "nonlinearsugar.MatrixCalmonical.installer.yaml"
$wingetLocalePath = Join-Path $wingetDir "nonlinearsugar.MatrixCalmonical.locale.en-US.yaml"

Write-LfFile $wingetVersionPath @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.version.1.12.0.schema.json

PackageIdentifier: nonlinearsugar.MatrixCalmonical
PackageVersion: $cleanVer
DefaultLocale: en-US
ManifestType: version
ManifestVersion: 1.12.0
"@

Write-LfFile $wingetInstallerPath @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.installer.1.12.0.schema.json

PackageIdentifier: nonlinearsugar.MatrixCalmonical
PackageVersion: $cleanVer
InstallerType: portable
Commands:
- matrixcalmonical
ReleaseDate: $ReleaseDate
Installers:
- Architecture: x64
  InstallerUrl: https://github.com/$RepoSlug/releases/download/v$cleanVer/MatrixCalmonical-win-x64.scr
  InstallerSha256: $($winX64Lower.ToUpperInvariant())
- Architecture: arm64
  InstallerUrl: https://github.com/$RepoSlug/releases/download/v$cleanVer/MatrixCalmonical-win-arm64.scr
  InstallerSha256: $($winArm64Lower.ToUpperInvariant())
ManifestType: installer
ManifestVersion: 1.12.0
"@

if (Test-Path $wingetLocalePath) {
    $localeRaw = [System.IO.File]::ReadAllText($wingetLocalePath, $utf8NoBom) -replace "`r`n", "`n"
    $localeRaw = [regex]::Replace($localeRaw, '(?m)^PackageVersion:\s*\S+$', "PackageVersion: $cleanVer")
    $localeRaw = [regex]::Replace($localeRaw, '(?m)^ReleaseNotesUrl:\s*\S+$', "ReleaseNotesUrl: https://github.com/$RepoSlug/releases/tag/v$cleanVer")
    Write-LfFile $wingetLocalePath $localeRaw
}

# 2. Homebrew Cask (packaging/homebrew/Casks/matrixcalmonical.rb)
$caskPath = Join-Path $RootDir "packaging/homebrew/Casks/matrixcalmonical.rb"
if (Test-Path $caskPath) {
    $caskRaw = [System.IO.File]::ReadAllText($caskPath, $utf8NoBom) -replace "`r`n", "`n"
    $caskRaw = [regex]::Replace($caskRaw, '(?m)^(\s*version\s+)"[^"]+"', "`${1}`"$cleanVer`"")
    $caskRaw = [regex]::Replace($caskRaw, '(?m)^(\s*sha256\s+arm:\s+)"[0-9a-fA-F]{64}",', "`${1}`"$macArm64Lower`",")
    $caskRaw = [regex]::Replace($caskRaw, '(?m)^(\s*intel:\s+)"[0-9a-fA-F]{64}"', "`${1}`"$macX64Lower`"")
    Write-LfFile $caskPath $caskRaw
}

# 3. AltStore / SideStore / Feather iOS Feed (docs/altstore.json)
$altStorePath = Join-Path $RootDir "docs/altstore.json"
if (Test-Path $altStorePath) {
    $altObj = [System.IO.File]::ReadAllText($altStorePath, $utf8NoBom) | ConvertFrom-Json
    $app = $altObj.apps[0]
    if ([string]::IsNullOrWhiteSpace($IosReleaseNotes)) {
        $IosReleaseNotes = "MatrixCalmonical v$cleanVer for iOS & iPadOS: 120Hz ProMotion highp FP32 shaders, native Files.app & UIDocumentPicker local music import, lossless Ogg Vorbis audio support, zero-PII profile export/import, and Super Retina OLED protection."
    }

    $newEntry = [ordered]@{
        version              = $cleanVer
        buildVersion         = $buildCode
        date                 = $ReleaseDate
        localizedDescription = $IosReleaseNotes
        downloadURL          = "https://github.com/$RepoSlug/releases/download/v$cleanVer/MatrixCalmonical-ios-arm64.ipa"
        size                 = $IosArm64SizeBytes
        sha256               = $iosArm64Lower
        minOSVersion         = "15.0"
    }

    $updatedVersions = [System.Collections.Generic.List[object]]::new()
    $updatedVersions.Add([pscustomobject]$newEntry)
    foreach ($existing in @($app.versions)) {
        if ($existing.version -ne $cleanVer) {
            $updatedVersions.Add($existing)
        }
    }
    $app.versions = $updatedVersions.ToArray()

    $altJson = $altObj | ConvertTo-Json -Depth 12
    Write-LfFile $altStorePath $altJson
}

Write-Host "Updated distribution manifests to v$cleanVer ($ReleaseDate):"
Write-Host "  - $wingetVersionPath"
Write-Host "  - $wingetInstallerPath"
Write-Host "  - $wingetLocalePath"
Write-Host "  - $caskPath"
Write-Host "  - $altStorePath"
