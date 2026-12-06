param(
    [switch]$BumpRezmason = $true,
    [string]$PrBodyPath = "",
    [string]$StepSummaryPath = "",
    [string]$GitHubOutputPath = ""
)

$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
Set-Location $repoRoot

$csprojPath = Join-Path $repoRoot "src\MatrixCalmonical\MatrixCalmonical.csproj"
$manifestPath = Join-Path $repoRoot "src\MatrixCalmonical\app.manifest"
$pinPath = Join-Path $repoRoot "VENDOR_PIN.json"
$readmePath = Join-Path $repoRoot "README.md"
$noticesPath = Join-Path $repoRoot "THIRD_PARTY_NOTICES.md"

$pin = Get-Content $pinPath -Raw | ConvertFrom-Json
$csprojText = [System.IO.File]::ReadAllText($csprojPath, [System.Text.Encoding]::UTF8)
$manifestText = [System.IO.File]::ReadAllText($manifestPath, [System.Text.Encoding]::UTF8)

function Get-GitHubHeaders {
    $headers = @{
        "Accept" = "application/vnd.github+json"
        "User-Agent" = "MatrixCalmonical-Semiannual-Maintenance"
    }
    if (-not [string]::IsNullOrWhiteSpace($env:GITHUB_TOKEN)) {
        $headers["Authorization"] = "Bearer $($env:GITHUB_TOKEN)"
    }
    return $headers
}

# 1. Check latest stable Microsoft.Web.WebView2 NuGet version
$nugetIndex = Invoke-RestMethod -Uri "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/index.json"
$stableVersions = @($nugetIndex.versions | Where-Object { $_ -notmatch '-' })
$latestWv2 = $stableVersions | Sort-Object { [version]$_ } | Select-Object -Last 1

$wv2Match = [regex]::Match($csprojText, 'Include="Microsoft\.Web\.WebView2"\s+Version="([^"]+)"')
if (-not $wv2Match.Success) {
    throw "Could not find Microsoft.Web.WebView2 PackageReference in MatrixCalmonical.csproj"
}
$oldWv2 = $wv2Match.Groups[1].Value
$wv2Updated = ([version]$latestWv2 -gt [version]$oldWv2)
if ($wv2Updated) {
    $csprojText = $csprojText -replace 'Include="Microsoft\.Web\.WebView2"\s+Version="[^"]+"', "Include=`"Microsoft.Web.WebView2`" Version=`"$latestWv2`""
}

# 2. Check upstream Rezmason/matrix HEAD
$ghHeaders = Get-GitHubHeaders
$oldPin = $pin.rezmasonMatrixCommit
$oldPinDate = $pin.rezmasonMatrixDate
$upstream = Invoke-RestMethod -Uri "https://api.github.com/repos/$($pin.rezmasonMatrixRepo)/commits/master" -Headers $ghHeaders
$latestUpstreamSha = $upstream.sha
$latestUpstreamDate = ([datetime]$upstream.commit.committer.date).ToUniversalTime().ToString("yyyy-MM-dd")
$latestUpstreamMsg = ($upstream.commit.message -split "`r?`n")[0]
$upstreamHasUpdates = ($latestUpstreamSha -ne $oldPin)
$rezmasonUpdated = $false

if ($upstreamHasUpdates -and $BumpRezmason) {
    $pin.rezmasonMatrixCommit = $latestUpstreamSha
    $pin.rezmasonMatrixDate = $latestUpstreamDate
    $rezmasonUpdated = $true

    $readmeText = [System.IO.File]::ReadAllText($readmePath, [System.Text.Encoding]::UTF8)
    $readmeText = [regex]::Replace($readmeText, 'git -C vendor/rezmason-matrix checkout [0-9a-f]{40}', "git -C vendor/rezmason-matrix checkout $latestUpstreamSha")
    [System.IO.File]::WriteAllText($readmePath, $readmeText, [System.Text.UTF8Encoding]::new($false))

    $noticesText = [System.IO.File]::ReadAllText($noticesPath, [System.Text.Encoding]::UTF8)
    $noticesText = [regex]::Replace(
        $noticesText,
        '- \*\*Pinned Upstream Commit:\*\* `[0-9a-f]{40}` \([^\)]+\)',
        "- **Pinned Upstream Commit:** ``$latestUpstreamSha`` ($latestUpstreamDate)"
    )
    [System.IO.File]::WriteAllText($noticesPath, $noticesText, [System.Text.UTF8Encoding]::new($false))
}

# 3. Record active .NET SDK and bump patch version (X.Y.Z -> X.Y.(Z+1))
$currentSdk = (& dotnet --version).Trim()
$oldSdk = $pin.lastDotnetSdk
$todayUtc = (Get-Date).ToUniversalTime().ToString("yyyy-MM-dd")

$verMatch = [regex]::Match($csprojText, '<Version>(\d+\.\d+\.\d+)</Version>')
if (-not $verMatch.Success) {
    throw "Could not find <Version>X.Y.Z</Version> in MatrixCalmonical.csproj"
}
$oldVersion = $verMatch.Groups[1].Value
$parts = $oldVersion.Split('.')
$nextVersion = "$($parts[0]).$($parts[1]).$([int]$parts[2] + 1)"

$csprojText = $csprojText -replace "<Version>\d+\.\d+\.\d+</Version>", "<Version>$nextVersion</Version>"
$manifestText = $manifestText -replace '<assemblyIdentity version="\d+\.\d+\.\d+\.\d+" name="MatrixCalmonical\.app" />', "<assemblyIdentity version=`"$nextVersion.0`" name=`"MatrixCalmonical.app`" />"

$pin.lastDotnetSdk = $currentSdk
$pin.lastMaintenanceDate = $todayUtc

[System.IO.File]::WriteAllText($csprojPath, $csprojText, [System.Text.UTF8Encoding]::new($false))
[System.IO.File]::WriteAllText($manifestPath, $manifestText, [System.Text.UTF8Encoding]::new($false))
[System.IO.File]::WriteAllText($pinPath, (($pin | ConvertTo-Json -Depth 4) + "`n"), [System.Text.UTF8Encoding]::new($false))

$changelogPath = Join-Path $repoRoot "CHANGELOG.md"
if (Test-Path $changelogPath) {
    $clText = [System.IO.File]::ReadAllText($changelogPath, [System.Text.Encoding]::UTF8) -replace "`r`n", "`n"
    if ($clText -notmatch ("(?m)^## \[" + [regex]::Escape($nextVersion) + "\]")) {
        $clBullets = [System.Collections.Generic.List[string]]::new()
        $clBullets.Add("## [$nextVersion] - $todayUtc")
        $clBullets.Add("")
        $clBullets.Add("### Changed")
        $clBullets.Add("- **Semiannual Dependency & SDK Refresh:** Verified single-file ``win-x64`` and ``win-arm64`` builds on ``.NET SDK $currentSdk``.")
        if ($wv2Updated) {
            $clBullets.Add("- **Microsoft.Web.WebView2:** Updated from ``$oldWv2`` to ``$latestWv2``.")
        } else {
            $clBullets.Add("- **Microsoft.Web.WebView2:** Confirmed latest stable ``$latestWv2``.")
        }
        if ($rezmasonUpdated) {
            $clBullets.Add("- **Rezmason/matrix Upstream Sync:** Updated pinned commit from ``$($oldPin.Substring(0,7))`` to ``$($latestUpstreamSha.Substring(0,7))`` ($latestUpstreamDate).")
        }
        $clBullets.Add("")
        $clBullets.Add("---")
        $clBullets.Add("")
        $newSection = ($clBullets -join "`n")
        $firstHeadingIdx = $clText.IndexOf("`n## [")
        if ($firstHeadingIdx -ge 0) {
            $clText = $clText.Substring(0, $firstHeadingIdx + 1) + $newSection + $clText.Substring($firstHeadingIdx + 1)
        }
        $compareLink = "[$nextVersion]: https://github.com/nonlinearsugar/MatrixCalmonical/compare/v$oldVersion...v$nextVersion`n"
        $firstLinkMatch = [regex]::Match($clText, "(?m)^\[\d+\.\d+\.\d+\]:\s*https://")
        if ($firstLinkMatch.Success) {
            $clText = $clText.Substring(0, $firstLinkMatch.Index) + $compareLink + $clText.Substring($firstLinkMatch.Index)
        }
        [System.IO.File]::WriteAllText($changelogPath, $clText, [System.Text.UTF8Encoding]::new($false))
    }
}

# 4. Check GitHub Actions major version drift across workflows
$actionRefs = @{}
foreach ($wf in (Get-ChildItem -Path (Join-Path $repoRoot ".github\workflows") -Filter "*.yml" -File)) {
    $wfText = Get-Content $wf.FullName -Raw
    foreach ($m in [regex]::Matches($wfText, 'uses:\s*([A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+)@(?:(v\d+)|[0-9a-f]{40}\s*#\s*(v\d+))')) {
        $actionName = $m.Groups[1].Value
        $usedTag = if ($m.Groups[2].Success) { $m.Groups[2].Value } else { $m.Groups[3].Value }
        $actionRefs[$actionName] = $usedTag
    }
}

$driftRows = [System.Collections.Generic.List[string]]::new()
foreach ($actionName in ($actionRefs.Keys | Sort-Object)) {
    $usedMajor = $actionRefs[$actionName]
    $latestTag = "unknown"
    $status = "Check"
    try {
        $rel = Invoke-RestMethod -Uri "https://api.github.com/repos/$actionName/releases/latest" -Headers $ghHeaders
        $latestTag = $rel.tag_name
        $latestMajor = ($latestTag -split '\.')[0]
        $status = if ($latestMajor -eq $usedMajor) { "Up to date" } else { "Update available ($usedMajor -> $latestMajor)" }
    } catch {
        $status = "Lookup skipped ($($_.Exception.Message))"
    }
    $driftRows.Add("| ``$actionName`` | ``$usedMajor`` | ``$latestTag`` | $status |")
}

# 5. Fetch Rezmason/matrix at pinned commit, pack assets, publish both RIDs, and run self-tests
$vendorDir = Join-Path $repoRoot "vendor\rezmason-matrix"
if (Test-Path $vendorDir) {
    Remove-Item $vendorDir -Recurse -Force
}
git init $vendorDir | Out-Null
git -C $vendorDir remote add origin "https://github.com/$($pin.rezmasonMatrixRepo).git"
git -C $vendorDir fetch --depth 1 origin $pin.rezmasonMatrixCommit
git -C $vendorDir checkout --detach FETCH_HEAD
if (Test-Path (Join-Path $vendorDir ".git")) {
    Remove-Item (Join-Path $vendorDir ".git") -Recurse -Force
}

& (Join-Path $repoRoot "scripts\Pack-EngineBundle.ps1") `
    -VendorDir $vendorDir `
    -NoticesPath $noticesPath `
    -OutputZip (Join-Path $repoRoot "src\MatrixCalmonical\Assets\EngineBundle.zip")

$testProj = Join-Path $repoRoot "tests\MatrixCalmonical.Tests\MatrixCalmonical.Tests.csproj"
if (Test-Path $testProj) {
    dotnet test $testProj -c Release -p:TreatWarningsAsErrors=true
    if ($LASTEXITCODE -ne 0) {
        throw "Unit tests failed with exit code $LASTEXITCODE"
    }
}

New-Item -ItemType Directory -Force -Path (Join-Path $repoRoot "dist") | Out-Null

$rids = @(
    @{ Rid = "win-x64"; Artifact = "MatrixCalmonical-win-x64.scr" },
    @{ Rid = "win-arm64"; Artifact = "MatrixCalmonical-win-arm64.scr" }
)

foreach ($entry in $rids) {
    $pubDir = Join-Path $repoRoot "publish-$($entry.Rid)"
    dotnet publish $csprojPath `
        -c Release `
        -r $entry.Rid `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true `
        -p:DebugType=none `
        -p:DebugSymbols=false `
        -p:TreatWarningsAsErrors=true `
        -o $pubDir
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed for $($entry.Rid) with exit code $LASTEXITCODE"
    }
    Copy-Item (Join-Path $pubDir "MatrixCalmonical.exe") (Join-Path $repoRoot "dist\$($entry.Artifact)") -Force
}

$x64Scr = (Resolve-Path (Join-Path $repoRoot "dist\MatrixCalmonical-win-x64.scr")).Path
$selfTestSummaries = [System.Collections.Generic.List[string]]::new()
foreach ($arg in @("--self-test", "--self-test --simulate-oled")) {
    $psi = [System.Diagnostics.ProcessStartInfo]::new($x64Scr, $arg)
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $proc = [System.Diagnostics.Process]::Start($psi)
    try {
        $outTask = $proc.StandardOutput.ReadToEndAsync()
        $errTask = $proc.StandardError.ReadToEndAsync()
        $proc.WaitForExit()
        $stdout = $outTask.GetAwaiter().GetResult()
        $stderr = $errTask.GetAwaiter().GetResult()
        $exitCode = $proc.ExitCode
    } finally {
        $proc.Dispose()
    }
    if ($exitCode -ne 0) {
        throw "Self-test '$arg' failed with exit code $exitCode.`nSTDOUT:`n$stdout`nSTDERR:`n$stderr"
    }
    $parsed = $stdout | ConvertFrom-Json
    $presetCount = if ($parsed.webViewCheck -and $parsed.webViewCheck.PresetChecks) { $parsed.webViewCheck.PresetChecks.Count } else { 0 }
    $coldMs = if ($parsed.webViewCheck) { $parsed.webViewCheck.ColdReadyMs } else { 0 }
    $selfTestSummaries.Add("- ``$arg``: ExitCode ``0``, Ok=``$($parsed.ok)``, PresetsRendered=``$presetCount``, ColdReadyMs=``$coldMs``, ConfigUiOk=``$($parsed.configUiCheck.Ok)``")
}

# 6. Clean temporary build directories so only tracked source changes remain in git workspace
foreach ($cleanupPath in @(
    (Join-Path $repoRoot "vendor"),
    (Join-Path $repoRoot "publish-win-x64"),
    (Join-Path $repoRoot "publish-win-arm64"),
    (Join-Path $repoRoot "dist"),
    (Join-Path $repoRoot "src\MatrixCalmonical\bin"),
    (Join-Path $repoRoot "src\MatrixCalmonical\obj"),
    (Join-Path $repoRoot "tests\MatrixCalmonical.Tests\bin"),
    (Join-Path $repoRoot "tests\MatrixCalmonical.Tests\obj"),
    (Join-Path $repoRoot "src\MatrixCalmonical\Assets\EngineBundle.zip"),
    (Join-Path $repoRoot "src\MatrixCalmonical\Assets\EngineBundle.zip.stamp"),
    (Join-Path $repoRoot "src\MatrixCalmonical\Assets\EngineBundle.sha256")
)) {
    if (Test-Path $cleanupPath) {
        Remove-Item $cleanupPath -Recurse -Force
    }
}

# 7. Emit PR body, GitHub Step Summary, and workflow outputs
$bodyLines = @(
    "## Semiannual Maintenance Update (`v$oldVersion` -> `v$nextVersion`)",
    "",
    "### Dependency & Runtime Summary",
    "- **Target Version:** ``v$nextVersion`` (updated from ``v$oldVersion``)",
    "- **Microsoft.Web.WebView2:** ``$oldWv2`` -> ``$latestWv2`` ($(if ($wv2Updated) { 'Updated' } else { 'Already latest' }))",
    "- **.NET 10 LTS SDK Used:** ``$currentSdk`` (previous: ``$oldSdk``)",
    "- **Rezmason/matrix Commit:** ``$($pin.rezmasonMatrixCommit)`` ($(if ($rezmasonUpdated) { "Updated from $oldPin ($oldPinDate)" } elseif ($upstreamHasUpdates) { "New upstream commit $latestUpstreamSha ($latestUpstreamDate) available; kept pinned" } else { 'Already at upstream HEAD' }))",
    "  - Latest upstream commit message: ``$latestUpstreamMsg``",
    "",
    "### CI Verification Results",
    "- Single-file ``PublishSingleFile`` builds verified for ``win-x64`` and ``win-arm64``.",
    $selfTestSummaries[0],
    $selfTestSummaries[1],
    "",
    "### GitHub Actions Major Version Drift Check",
    "> Note: Workflows are not modified automatically by ``GITHUB_TOKEN``. Apply any major Action bumps manually if needed.",
    "",
    "| Action | Current | Latest Release | Status |",
    "| :--- | :--- | :--- | :--- |"
) + $driftRows + @(
    "",
    "### Post-Merge Release & WinGet Checklist",
    "1. Review the diff and merge this PR into ``main``.",
    "2. Tag and push ``v$nextVersion`` to trigger the GitHub Release build:",
    "   ``````bash",
    "   git checkout main && git pull",
    "   git tag v$nextVersion && git push origin v$nextVersion",
    "   ``````",
    "3. Update ``packaging/winget/`` with the new ``v$nextVersion`` asset SHA-256 hashes and submit the manifest update to ``microsoft/winget-pkgs``."
)

$bodyMarkdown = ($bodyLines -join "`n") + "`n"

if (-not [string]::IsNullOrWhiteSpace($PrBodyPath)) {
    $prDir = Split-Path -Parent $PrBodyPath
    if ($prDir -and -not (Test-Path $prDir)) {
        New-Item -ItemType Directory -Force -Path $prDir | Out-Null
    }
    [System.IO.File]::WriteAllText($PrBodyPath, $bodyMarkdown, [System.Text.UTF8Encoding]::new($false))
}

if (-not [string]::IsNullOrWhiteSpace($StepSummaryPath)) {
    Add-Content -Path $StepSummaryPath -Value $bodyMarkdown -Encoding utf8
}

if (-not [string]::IsNullOrWhiteSpace($GitHubOutputPath)) {
    Add-Content -Path $GitHubOutputPath -Value "next_version=$nextVersion" -Encoding utf8
    Add-Content -Path $GitHubOutputPath -Value "old_version=$oldVersion" -Encoding utf8
}

Write-Output "Prepared semiannual update v$oldVersion -> v$nextVersion (WebView2=$latestWv2, SDK=$currentSdk)."
