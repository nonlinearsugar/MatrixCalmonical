param(
    [ValidateSet("win-x64", "win-arm64")]
    [string]$Rid = "win-x64",

    [string]$OutputMsi = "",
    [string]$StageDir = "",
    [string]$Version = "",
    [string]$WixExe = "",
    [switch]$SkipPublish,
    [switch]$WriteSha256
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$csprojPath = Join-Path $repoRoot "src\MatrixCalmonical\MatrixCalmonical.csproj"
$wxsPath = Join-Path $repoRoot "packaging\msi\MatrixCalmonical.wxs"
$icoPath = Join-Path $repoRoot "packaging\msi\MatrixCalmonical.ico"

if (-not (Test-Path $icoPath)) {
    throw "Missing application icon at $icoPath"
}

if ([string]::IsNullOrWhiteSpace($Version)) {
    $xml = [xml](Get-Content $csprojPath -Raw)
    $Version = ($xml.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version.Trim()
}
$cleanVer = $Version.TrimStart('v', 'V').Split('-')[0]

if ([string]::IsNullOrWhiteSpace($OutputMsi)) {
    $OutputMsi = Join-Path $repoRoot "dist\MatrixCalmonical-$Rid.msi"
}
$OutputMsi = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputMsi)
$outDir = Split-Path -Parent $OutputMsi
if (-not [string]::IsNullOrEmpty($outDir)) {
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null
}

$localSdkDotnet = if ($env:LOCALAPPDATA) { Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe" } else { "" }
$dotnetExe = if (-not [string]::IsNullOrEmpty($localSdkDotnet) -and (Test-Path $localSdkDotnet)) { $localSdkDotnet } else { "dotnet" }

$ownsStageDir = $false
if ([string]::IsNullOrWhiteSpace($StageDir)) {
    $StageDir = Join-Path ([System.IO.Path]::GetTempPath()) "mc_msi_stage_${Rid}_$([guid]::NewGuid().ToString('N'))"
    $ownsStageDir = $true
}
else {
    $StageDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($StageDir)
}

try {
    if (-not $SkipPublish) {
        if (Test-Path $StageDir) {
            Remove-Item $StageDir -Recurse -Force
        }
        New-Item -ItemType Directory -Force -Path $StageDir | Out-Null

        # Publish zero-%TEMP% single-file layout (IncludeNativeLibrariesForSelfExtract=false keeps native DLLs in INSTALLFOLDER)
        & $dotnetExe publish $csprojPath `
            -c Release `
            -r $Rid `
            --self-contained true `
            -p:PublishSingleFile=true `
            -p:IncludeNativeLibrariesForSelfExtract=false `
            -p:EnableCompressionInSingleFile=true `
            -p:DebugType=none `
            -p:DebugSymbols=false `
            -p:TreatWarningsAsErrors=true `
            -o $StageDir
        if ($LASTEXITCODE -ne 0) {
            throw "dotnet publish ($Rid, zero-TEMP MSI stage) failed with exit code $LASTEXITCODE"
        }

        $exeFile = Join-Path $StageDir "MatrixCalmonical.exe"
        $scrFile = Join-Path $StageDir "MatrixCalmonical.scr"
        if (Test-Path $exeFile) {
            Move-Item $exeFile $scrFile -Force
        }

        foreach ($doc in @("LICENSE", "THIRD_PARTY_NOTICES.md", "README.md")) {
            $srcDoc = Join-Path $repoRoot $doc
            if (Test-Path $srcDoc) {
                Copy-Item $srcDoc (Join-Path $StageDir $doc) -Force
            }
        }
    }

    foreach ($req in @("MatrixCalmonical.scr", "WebView2Loader.dll", "wpfgfx_cor3.dll")) {
        $reqPath = Join-Path $StageDir $req
        if (-not (Test-Path $reqPath)) {
            throw "Zero-TEMP MSI stage is missing expected file: $reqPath"
        }
    }

    if ([string]::IsNullOrWhiteSpace($WixExe)) {
        $cmdWix = Get-Command wix -ErrorAction Ignore
        if ($cmdWix) {
            $WixExe = $cmdWix.Source
        }
        else {
            $toolDir = Join-Path ([System.IO.Path]::GetTempPath()) "mc_wix_tool"
            $candidate = Join-Path $toolDir "wix.exe"
            if (-not (Test-Path $candidate)) {
                & $dotnetExe tool install wix --version 5.0.2 --tool-path $toolDir | Out-Null
            }
            $WixExe = $candidate
        }
    }

    $wixArch = if ($Rid -eq "win-arm64") { "arm64" } else { "x64" }
    $upgradeCode = if ($Rid -eq "win-arm64") { "7E4B6C3D-95A1-4D83-B908-61C4D5F31802" } else { "7E4B6C3D-95A1-4D83-B908-61C4D5F31801" }

    if (Test-Path $OutputMsi) {
        Remove-Item $OutputMsi -Force
    }

    & $WixExe build $wxsPath `
        -arch $wixArch `
        -d "ProductVersion=$cleanVer" `
        -d "UpgradeCode=$upgradeCode" `
        -d "StageDir=$StageDir" `
        -d "IconPath=$icoPath" `
        -o $OutputMsi
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $OutputMsi)) {
        throw "WiX MSI build failed for $Rid (exit $LASTEXITCODE)"
    }

    $msiName = Split-Path -Leaf $OutputMsi
    $hash = (Get-FileHash $OutputMsi -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($WriteSha256) {
        "$hash  $msiName" | Set-Content -Path "$OutputMsi.sha256" -Encoding ascii -NoNewline
    }
    $mb = [math]::Round((Get-Item $OutputMsi).Length / 1MB, 2)
    Write-Host "Built $OutputMsi ($mb MB, SHA-256: $hash)"
}
finally {
    if ($ownsStageDir -and (Test-Path $StageDir)) {
        Remove-Item $StageDir -Recurse -Force -ErrorAction Ignore
    }
}
