param(
    [Parameter(Mandatory = $true)]
    [string]$ArtifactsDir,

    [string]$RootDir = "",
    [string]$RepoSlug = "nonlinearsugar/MatrixCalmonical",
    [switch]$VerifyManifests,
    [switch]$VerifyAttestations
)

$ErrorActionPreference = "Stop"
$ArtifactsDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ArtifactsDir)
if ([string]::IsNullOrWhiteSpace($RootDir)) {
    $RootDir = Split-Path -Parent $PSScriptRoot
}
$RootDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($RootDir)

$expected = @(
    @{ Name = "MatrixCalmonical-win-x64.scr";        MinBytes = 20000000L; MagicHex = "4D5A" },
    @{ Name = "MatrixCalmonical-win-arm64.scr";      MinBytes = 20000000L; MagicHex = "4D5A" },
    @{ Name = "MatrixCalmonical-macos-arm64.tar.gz"; MinBytes = 10000000L; MagicHex = "1F8B" },
    @{ Name = "MatrixCalmonical-macos-x64.tar.gz";   MinBytes = 10000000L; MagicHex = "1F8B" },
    @{ Name = "MatrixCalmonical-linux-x64.tar.gz";   MinBytes = 10000000L; MagicHex = "1F8B" },
    @{ Name = "MatrixCalmonical-linux-arm64.tar.gz"; MinBytes = 10000000L; MagicHex = "1F8B" },
    @{ Name = "MatrixCalmonical-android.apk";        MinBytes = 10000000L; MagicHex = "504B0304" },
    @{ Name = "MatrixCalmonical-ios-arm64.ipa";      MinBytes = 10000000L; MagicHex = "504B0304" }
)

$optionalMsi = @(
    @{ Name = "MatrixCalmonical-win-x64.msi";   MinBytes = 20000000L; MagicHex = "D0CF11E0" },
    @{ Name = "MatrixCalmonical-win-arm64.msi"; MinBytes = 20000000L; MagicHex = "D0CF11E0" }
)
foreach ($msiSpec in $optionalMsi) {
    if (Test-Path (Join-Path $ArtifactsDir $msiSpec.Name)) {
        $expected += $msiSpec
    }
}

$digests = @{}
$sizes = @{}

foreach ($spec in $expected) {
    $name = $spec.Name
    $binPath = Join-Path $ArtifactsDir $name
    $shaPath = Join-Path $ArtifactsDir "$name.sha256"

    if (-not (Test-Path $binPath)) {
        throw "Missing release binary: $binPath"
    }
    if (-not (Test-Path $shaPath)) {
        throw "Missing SHA-256 sidecar: $shaPath"
    }

    $len = (Get-Item $binPath).Length
    if ($len -lt $spec.MinBytes) {
        throw "Artifact '$name' size ($len bytes) is below minimum threshold ($($spec.MinBytes) bytes)."
    }

    $fs = [System.IO.File]::OpenRead($binPath)
    try {
        $hdrLen = $spec.MagicHex.Length / 2
        $hdrBytes = New-Object byte[] $hdrLen
        $read = $fs.Read($hdrBytes, 0, $hdrLen)
        $actualHex = [System.Convert]::ToHexString($hdrBytes, 0, $read)
        if ($actualHex -ne $spec.MagicHex) {
            throw "Artifact '$name' header mismatch: expected $($spec.MagicHex), got $actualHex."
        }
    }
    finally {
        $fs.Dispose()
    }

    $computed = (Get-FileHash $binPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $sidecarHash = (((Get-Content $shaPath -Raw).Trim() -split '\s+')[0]).ToLowerInvariant()
    if ($computed -ne $sidecarHash) {
        throw "SHA-256 mismatch for '$name': binary=$computed vs sidecar=$sidecarHash"
    }

    $digests[$name] = $computed
    $sizes[$name] = $len
    Write-Host ("OK  {0,-36} {1,10:N0} B  sha256:{2}" -f $name, $len, $computed)
}

if ($VerifyManifests) {
    $wingetInst = Get-Content (Join-Path $RootDir "packaging/winget/nonlinearsugar.MatrixCalmonical.installer.yaml") -Raw
    if ($wingetInst -notmatch [regex]::Escape($digests["MatrixCalmonical-win-x64.scr"].ToUpperInvariant())) {
        throw "WinGet installer.yaml does not match MatrixCalmonical-win-x64.scr SHA-256."
    }
    if ($wingetInst -notmatch [regex]::Escape($digests["MatrixCalmonical-win-arm64.scr"].ToUpperInvariant())) {
        throw "WinGet installer.yaml does not match MatrixCalmonical-win-arm64.scr SHA-256."
    }

    $cask = Get-Content (Join-Path $RootDir "packaging/homebrew/Casks/matrixcalmonical.rb") -Raw
    if ($cask -notmatch [regex]::Escape($digests["MatrixCalmonical-macos-arm64.tar.gz"])) {
        throw "Homebrew Cask does not match MatrixCalmonical-macos-arm64.tar.gz SHA-256."
    }
    if ($cask -notmatch [regex]::Escape($digests["MatrixCalmonical-macos-x64.tar.gz"])) {
        throw "Homebrew Cask does not match MatrixCalmonical-macos-x64.tar.gz SHA-256."
    }

    $alt = Get-Content (Join-Path $RootDir "docs/altstore.json") -Raw | ConvertFrom-Json
    $latestIos = $alt.apps[0].versions[0]
    if ($latestIos.sha256.ToLowerInvariant() -ne $digests["MatrixCalmonical-ios-arm64.ipa"]) {
        throw "docs/altstore.json sha256 ($($latestIos.sha256)) does not match MatrixCalmonical-ios-arm64.ipa."
    }
    if ([long]$latestIos.size -ne $sizes["MatrixCalmonical-ios-arm64.ipa"]) {
        throw "docs/altstore.json size ($($latestIos.size)) does not match MatrixCalmonical-ios-arm64.ipa ($($sizes['MatrixCalmonical-ios-arm64.ipa']))."
    }
    Write-Host "OK  In-repo WinGet, Homebrew Cask, and AltStore manifests match all artifact SHA-256 digests and sizes."
}

if ($VerifyAttestations) {
    $ghExe = if (Test-Path "$env:LOCALAPPDATA\Programs\gh\bin\gh.exe") { "$env:LOCALAPPDATA\Programs\gh\bin\gh.exe" } else { "gh" }
    foreach ($spec in $expected) {
        $binPath = Join-Path $ArtifactsDir $spec.Name
        Write-Host "Verifying SLSA attestation for $($spec.Name)..."
        & $ghExe attestation verify $binPath --repo $RepoSlug
        if ($LASTEXITCODE -ne 0) {
            throw "gh attestation verify failed for '$($spec.Name)' (exit $LASTEXITCODE)."
        }
    }
    Write-Host "OK  All $($expected.Count) release binaries passed GitHub SLSA provenance attestation verification."
}
