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
        $sectionBody = "Maintenance and stability updates for MatrixCalmonical $tagName."
    }
}

# 2. Resolve SHA-256 checksums from AssetsDir/*.sha256 or explicit parameters
if (-not [string]::IsNullOrWhiteSpace($AssetsDir) -and (Test-Path $AssetsDir)) {
    $x64File = Join-Path $AssetsDir "MatrixCalmonical-win-x64.scr.sha256"
    $arm64File = Join-Path $AssetsDir "MatrixCalmonical-win-arm64.scr.sha256"
    if ([string]::IsNullOrWhiteSpace($X64Sha256) -and (Test-Path $x64File)) {
        $X64Sha256 = ((Get-Content $x64File -Raw).Trim() -split '\s+')[0].ToUpperInvariant()
    }
    if ([string]::IsNullOrWhiteSpace($Arm64Sha256) -and (Test-Path $arm64File)) {
        $Arm64Sha256 = ((Get-Content $arm64File -Raw).Trim() -split '\s+')[0].ToUpperInvariant()
    }
}

$X64Sha256 = $X64Sha256.Trim().ToUpperInvariant()
$Arm64Sha256 = $Arm64Sha256.Trim().ToUpperInvariant()

# 3. Assemble complete release notes markdown
$lines = [System.Collections.Generic.List[string]]::new()
$lines.Add("## MatrixCalmonical $tagName")
$lines.Add("")
$lines.Add("Standalone, zero-daemon, 100% offline Windows 11 GPU Matrix screensaver (``.scr``) powered by Jeremy Sachs' [``Rezmason/matrix``](https://github.com/Rezmason/matrix) shader engine.")
$lines.Add("")
$lines.Add($sectionBody)
$lines.Add("")
$lines.Add("---")
$lines.Add("")
$lines.Add("### Release Binaries & Verification")
$lines.Add("")

if ($X64Sha256 -or $Arm64Sha256) {
    $lines.Add("| Binary | Architecture | SHA-256 |")
    $lines.Add("| :--- | :--- | :--- |")
    if ($X64Sha256) {
        $lines.Add("| ``MatrixCalmonical-win-x64.scr`` | Windows x64 (self-contained ``.NET 10``) | ``$X64Sha256`` |")
    }
    if ($Arm64Sha256) {
        $lines.Add("| ``MatrixCalmonical-win-arm64.scr`` | Windows ARM64 (self-contained ``.NET 10``) | ``$Arm64Sha256`` |")
    }
    $lines.Add("")
}

$fence = '```'
$lines.Add("${fence}powershell")
$lines.Add('# Verify SHA-256 checksum')
$lines.Add('Get-FileHash .\MatrixCalmonical-win-x64.scr -Algorithm SHA256')
if ($verObj -ge [version]"1.1.1") {
    $lines.Add("")
    $lines.Add('# Verify cryptographic GitHub Actions SLSA build provenance')
    $lines.Add("gh attestation verify .\MatrixCalmonical-win-x64.scr --repo $RepoSlug")
}
if ($verObj -ge [version]"1.1.2") {
    $lines.Add("")
    $lines.Add('# Optional: register as current-user Windows screensaver (zero UAC required)')
    $lines.Add('.\MatrixCalmonical-win-x64.scr --install')
}
$lines.Add($fence)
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
