param(
    [Parameter(Mandatory = $true)]
    [string]$Tag,

    [string]$ChangelogPath = "CHANGELOG.md",
    [string]$AssetsDir = "",
    [string]$X64Sha256 = "",
    [string]$Arm64Sha256 = "",
    [string]$RepoSlug = "nonlinearsugar/MatrixCalmonical",
    [string]$OutputPath = ""
)

$ErrorActionPreference = "Stop"

$cleanVer = $Tag.Trim()
if ($cleanVer.StartsWith("v", [System.StringComparison]::OrdinalIgnoreCase)) {
    $cleanVer = $cleanVer.Substring(1)
}
$tagName = "v$cleanVer"
$verObj = [version]$cleanVer

# 1. Extract matching ## [X.Y.Z] section from CHANGELOG.md (with git-log fallback if missing)
$sectionBody = ""
$prevTag = ""

if (Test-Path $ChangelogPath) {
    $rawChangelog = [System.IO.File]::ReadAllText((Resolve-Path $ChangelogPath).Path, [System.Text.Encoding]::UTF8) -replace "`r`n", "`n"
    $escapedVer = [regex]::Escape($cleanVer)
    $pattern = "(?ms)^## \[$escapedVer\][^\n]*\n(.*?)(?=^## \[|^\[$escapedVer\]:|\z)"
    $m = [regex]::Match($rawChangelog, $pattern)
    if ($m.Success) {
        $sectionBody = ($m.Groups[1].Value -replace "(?m)^---\s*$", "").Trim()
    }

    $linkMatch = [regex]::Match($rawChangelog, "(?m)^\[$escapedVer\]:\s*\S+/compare/(v[\d\.]+)\.\.\.v$escapedVer\s*$")
    if ($linkMatch.Success) {
        $prevTag = $linkMatch.Groups[1].Value
    }
}

if ([string]::IsNullOrWhiteSpace($prevTag)) {
    try {
        $allTags = @(git tag --list "v*" --sort=version:refname 2>$null)
        $idx = [Array]::IndexOf($allTags, $tagName)
        if ($idx -gt 0) {
            $prevTag = $allTags[$idx - 1]
        }
        elseif ($allTags.Count -gt 0 -and $allTags[-1] -ne $tagName) {
            $prevTag = $allTags[-1]
        }
    }
    catch {}
}

if ([string]::IsNullOrWhiteSpace($sectionBody)) {
    $range = if ($prevTag) { "$prevTag..$tagName" } else { $tagName }
    $commits = @(git log $range --no-merges '--pretty=format:- %s (`%h`)' 2>$null)
    if ($commits.Count -gt 0) {
        $sectionBody = "### Changes`n" + ($commits -join "`n")
    }
    else {
        $sectionBody = "Maintenance and cross-platform updates for MatrixCalmonical $tagName."
    }
}

function Read-AssetSha256 {
    param([string]$FileName, [string]$Fallback = "")
    if (-not [string]::IsNullOrWhiteSpace($Fallback)) {
        return $Fallback.Trim().ToUpperInvariant()
    }
    if (-not [string]::IsNullOrWhiteSpace($AssetsDir) -and (Test-Path $AssetsDir)) {
        $shaFile = Join-Path $AssetsDir "$FileName.sha256"
        if (Test-Path $shaFile) {
            return (((Get-Content $shaFile -Raw).Trim() -split '\s+')[0]).ToUpperInvariant()
        }
    }
    return ""
}

$assetCatalog = @(
    @{ File = "MatrixCalmonical-win-x64.msi";        Label = "Windows 11 x64 Per-User Installer (``.msi``, zero-``%TEMP%``)"; Sha = (Read-AssetSha256 "MatrixCalmonical-win-x64.msi") },
    @{ File = "MatrixCalmonical-win-arm64.msi";      Label = "Windows 11 ARM64 Per-User Installer (``.msi``, zero-``%TEMP%``)"; Sha = (Read-AssetSha256 "MatrixCalmonical-win-arm64.msi") },
    @{ File = "MatrixCalmonical-win-x64.scr";        Label = "Windows 11 x64 Portable (``.scr``)";                            Sha = (Read-AssetSha256 "MatrixCalmonical-win-x64.scr" $X64Sha256) },
    @{ File = "MatrixCalmonical-win-arm64.scr";      Label = "Windows 11 ARM64 Portable (``.scr``)";                          Sha = (Read-AssetSha256 "MatrixCalmonical-win-arm64.scr" $Arm64Sha256) },
    @{ File = "MatrixCalmonical-macos-arm64.tar.gz"; Label = "macOS Apple Silicon M1–M4 (``.app`` + CLI)";                    Sha = (Read-AssetSha256 "MatrixCalmonical-macos-arm64.tar.gz") },
    @{ File = "MatrixCalmonical-macos-x64.tar.gz";   Label = "macOS Intel x64 (``.app`` + CLI)";                              Sha = (Read-AssetSha256 "MatrixCalmonical-macos-x64.tar.gz") },
    @{ File = "MatrixCalmonical-linux-x64.tar.gz";   Label = "Linux x64 (self-contained binary)";                             Sha = (Read-AssetSha256 "MatrixCalmonical-linux-x64.tar.gz") },
    @{ File = "MatrixCalmonical-linux-arm64.tar.gz"; Label = "Linux ARM64 (self-contained binary)";                           Sha = (Read-AssetSha256 "MatrixCalmonical-linux-arm64.tar.gz") },
    @{ File = "MatrixCalmonical-android.apk";        Label = "Android 8.0+ Universal ``arm64``/``x64`` (App + DreamService)"; Sha = (Read-AssetSha256 "MatrixCalmonical-android.apk") },
    @{ File = "MatrixCalmonical-ios-arm64.ipa";      Label = "iOS / iPadOS 15.0+ ``arm64`` (Sideloadable ``.ipa``)";          Sha = (Read-AssetSha256 "MatrixCalmonical-ios-arm64.ipa") }
)

$presentAssets = @($assetCatalog | Where-Object { -not [string]::IsNullOrWhiteSpace($_.Sha) })

$lines = [System.Collections.Generic.List[string]]::new()
$lines.Add("## MatrixCalmonical $tagName")
$lines.Add("")
$lines.Add("Standalone, zero-daemon, 100% offline GPU *Matrix* & *Animatrix* digital-rain screensaver for **Windows 11** (``.scr``), **macOS** (``.app`` + CLI), **Linux** (Wayland/X11), **Android** (``.apk`` + OS ``DreamService`` Screensaver), and **iOS / iPadOS** (``.ipa``), powered by Jeremy Sachs' [``Rezmason/matrix``](https://github.com/Rezmason/matrix) shader engine.")
$lines.Add("")
$lines.Add($sectionBody)
$lines.Add("")
$lines.Add("---")
$lines.Add("")
$lines.Add("### Release Binaries & SHA-256 Checksums")
$lines.Add("")

if ($presentAssets.Count -gt 0) {
    $lines.Add("| Binary | Platform & Architecture | SHA-256 |")
    $lines.Add("| :--- | :--- | :--- |")
    foreach ($a in $presentAssets) {
        $lines.Add("| ``$($a.File)`` | $($a.Label) | ``$($a.Sha)`` |")
    }
    $lines.Add("")
}

$fence = '```'
$lines.Add("#### Windows 11 (PowerShell)")
$lines.Add("${fence}powershell")
$lines.Add('Get-FileHash .\MatrixCalmonical-win-x64.scr -Algorithm SHA256')
$lines.Add("gh attestation verify .\MatrixCalmonical-win-x64.scr --repo $RepoSlug")
$lines.Add('.\MatrixCalmonical-win-x64.scr --install')
$lines.Add($fence)
$lines.Add("")

$lines.Add("#### macOS (Apple Silicon ``arm64`` / Intel ``x64``)")
$lines.Add("${fence}bash")
$lines.Add("gh attestation verify MatrixCalmonical-macos-arm64.tar.gz --repo $RepoSlug")
$lines.Add("tar -xzf MatrixCalmonical-macos-arm64.tar.gz")
$lines.Add("xattr -dr com.apple.quarantine MatrixCalmonical.app 2>/dev/null || true")
$lines.Add("./matrixcalmonical --install   # Installs ~/Applications/MatrixCalmonical.app + ~/.local/bin/matrixcalmonical")
$lines.Add("./matrixcalmonical -s          # Launch 120Hz+ ProMotion / QD-OLED fullscreen screensaver")
$lines.Add($fence)
$lines.Add("")

$lines.Add("#### Linux (``x64`` / ``arm64``, Wayland & X11)")
$lines.Add("${fence}bash")
$lines.Add("gh attestation verify MatrixCalmonical-linux-x64.tar.gz --repo $RepoSlug")
$lines.Add("tar -xzf MatrixCalmonical-linux-x64.tar.gz")
$lines.Add("./matrixcalmonical --install   # Installs ~/.local/bin/matrixcalmonical + Freedesktop .desktop entries")
$lines.Add("./matrixcalmonical -s          # Launch multi-monitor GPU screensaver")
$lines.Add($fence)
$lines.Add("")

$lines.Add("#### Android (Phones, Tablets, Foldables & Android TV) & iOS / iPadOS")
$lines.Add("- **Android (``MatrixCalmonical-android.apk``):** Verify with ``gh attestation verify MatrixCalmonical-android.apk --repo $RepoSlug``, then install directly on device or via ``adb install MatrixCalmonical-android.apk``. Select **MatrixCalmonical** in **Android Settings → Display → Screen saver** (or launch the app directly for 120Hz+ fullscreen rain + touch Studio & 7-Step Wizard).")
$lines.Add("- **iOS / iPadOS (``MatrixCalmonical-ios-arm64.ipa``):** Verify with ``gh attestation verify MatrixCalmonical-ios-arm64.ipa --repo $RepoSlug``, then sideload onto iPhone or iPad (iOS 15.0+) using **AltStore**, **SideStore**, **Sideloadly**, **Feather**, or **Xcode**.")
$lines.Add("")

if ($prevTag) {
    $lines.Add("**Full Changelog:** https://github.com/$RepoSlug/compare/$prevTag...$tagName · [CHANGELOG.md](https://github.com/$RepoSlug/blob/main/CHANGELOG.md)")
}
else {
    $lines.Add("**Full Changelog:** [CHANGELOG.md](https://github.com/$RepoSlug/blob/main/CHANGELOG.md)")
}

$finalMarkdown = ($lines -join "`n").TrimEnd() + "`n"

if (-not [string]::IsNullOrWhiteSpace($OutputPath)) {
    $outDir = Split-Path -Parent $OutputPath
    if ($outDir -and -not (Test-Path $outDir)) {
        New-Item -ItemType Directory -Force -Path $outDir | Out-Null
    }
    [System.IO.File]::WriteAllText($OutputPath, $finalMarkdown, [System.Text.UTF8Encoding]::new($false))
}
else {
    Write-Output $finalMarkdown
}
