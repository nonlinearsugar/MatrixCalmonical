param(
    [Parameter(Mandatory = $true)]
    [string]$VendorDir,

    [Parameter(Mandatory = $true)]
    [string]$NoticesPath,

    [Parameter(Mandatory = $true)]
    [string]$OutputZip
)

$ErrorActionPreference = "Stop"

$PatchRevision = "PATCH_REV=14"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$mcAudioJsFull = [System.IO.Path]::Combine($repoRoot, "src", "MatrixCalmonical", "Assets", "mcAudio.js")
$cc0AudioDirFull = [System.IO.Path]::Combine($repoRoot, "src", "MatrixCalmonical", "Assets", "Cc0Audio")
if (-not (Test-Path $mcAudioJsFull)) {
    throw "Missing mcAudio.js at: $mcAudioJsFull"
}
if (-not (Test-Path $cc0AudioDirFull)) {
    throw "Missing Cc0Audio directory at: $cc0AudioDirFull"
}
$cc0Files = Get-ChildItem -Path $cc0AudioDirFull -Filter "*.ogg" -File | Sort-Object Name
if ($cc0Files.Count -lt 5) {
    throw "Expected 5 CC0 .ogg stems in $cc0AudioDirFull, found $($cc0Files.Count)."
}

$vendorFull = (Resolve-Path $VendorDir).Path
$noticesFull = (Resolve-Path $NoticesPath).Path
$OutputZip = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputZip)
$outputDir = Split-Path -Parent $OutputZip
if (-not (Test-Path $outputDir)) {
    New-Item -ItemType Directory -Force -Path $outputDir | Out-Null
}

if (-not (Test-Path (Join-Path $vendorFull "index.html"))) {
    throw "Vendor directory does not contain index.html: $vendorFull"
}

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Apply-ExactPatch {
    param(
        [string]$Content,
        [string]$FileRel,
        [string]$Old,
        [string]$New
    )
    $normContent = $Content -replace "`r`n", "`n"
    $normOld = $Old -replace "`r`n", "`n"
    $normNew = $New -replace "`r`n", "`n"
    if (-not $normContent.Contains($normOld)) {
        throw "Engine patch failed for '$FileRel': target snippet not found.`nSnippet:`n$normOld"
    }
    return $normContent.Replace($normOld, $normNew)
}

function Get-PatchedBytes {
    param(
        [string]$FullPath,
        [string]$RelPath
    )
    if ($RelPath -notin @(
        "index.html",
        "js/main.js",
        "js/config.js",
        "js/regl/utils.js",
        "js/regl/main.js",
        "js/regl/rainPass.js",
        "js/regl/bloomPass.js",
        "js/regl/palettePass.js",
        "js/webgpu/main.js",
        "js/webgpu/bloomPass.js",
        "shaders/glsl/rainPass.raindrop.frag.glsl",
        "shaders/glsl/rainPass.symbol.frag.glsl",
        "shaders/glsl/rainPass.effect.frag.glsl",
        "shaders/glsl/rainPass.vert.glsl",
        "shaders/glsl/rainPass.frag.glsl",
        "shaders/glsl/palettePass.frag.glsl",
        "shaders/wgsl/rainPass.wgsl"
    )) {
        return $null
    }

    $text = [System.IO.File]::ReadAllText($FullPath, [System.Text.Encoding]::UTF8)

    switch ($RelPath) {
        "js/config.js" {
            $text = Apply-ExactPatch $text $RelPath `
                "`tskipIntro: true,`n`ttestFix: null," `
                "`tskipIntro: true,`n`tpreload: false,`n`tpaused: false,`n`ttestFix: null,"

            $text = Apply-ExactPatch $text $RelPath `
                "`tskipIntro: { key: `"skipIntro`", parser: isTrue }," `
                "`tskipIntro: { key: `"skipIntro`", parser: isTrue },`n`tpreload: { key: `"preload`", parser: (s) => [`"true`", `"1`"].includes(s.toLowerCase()) },`n`tpaused: { key: `"paused`", parser: (s) => [`"true`", `"1`"].includes(s.toLowerCase()) },"
            $text = Apply-ExactPatch $text $RelPath `
                "`trippleSpeed: 0.2, // The rate at which the ripple effect progresses`n`tnumColumns: 80, // The maximum dimension of the glyph grid`n`tdensity: 1, // In volumetric mode, the number of actual columns compared to the grid" `
                "`trippleSpeed: 0.2, // The rate at which the ripple effect progresses`n`trippleIntensity: 0.28, // Peak additive intensity of organic ripple waves`n`tcanonicalRipple: 0.0, // 1.0 restores upstream hard-edged step ripple envelope`n`tnumColumns: 80, // The maximum dimension of the glyph grid`n`tdensity: 1, // In volumetric mode, the number of actual columns compared to the grid`n`trainDensity: 1.0, // 2D raindrop sparsity / duty cycle"

            $text = Apply-ExactPatch $text $RelPath `
                "`t[`"3d`"]: {`n`t`tvolumetric: true,`n`t`tfallSpeed: 0.5,`n`t`tcycleSpeed: 0.03,`n`t`tbaseBrightness: -0.9,`n`t`tbaseContrast: 1.5,`n`t`traindropLength: 0.3,`n`t}," `
                "`t[`"3d`"]: {`n`t`tvolumetric: true,`n`t`tfallSpeed: 0.5,`n`t`tcycleSpeed: 0.03,`n`t`tbaseBrightness: -0.9,`n`t`tbaseContrast: 1.5,`n`t`traindropLength: 0.3,`n`t},`n`tsecond_renaissance: {`n`t`tfont: `"coptic`",`n`t`tbaseTexture: `"metal`",`n`t`tisolateCursor: true,`n`t`tcursorColor: hsl(0.11, 1.0, 0.82),`n`t`tcursorIntensity: 2.2,`n`t`tbloomStrength: 0.75,`n`t`tbloomSize: 0.45,`n`t`thighPassThreshold: 0.05,`n`t`tcycleSpeed: 0.008,`n`t`tbaseBrightness: -0.65,`n`t`tbaseContrast: 1.55,`n`t`tbrightnessDecay: 0.25,`n`t`tfallSpeed: 0.08,`n`t`tisPolar: true,`n`t`trippleTypeName: `"circle`",`n`t`trippleScale: 24,`n`t`trippleSpeed: 0.12,`n`t`tnumColumns: 56,`n`t`tpalette: [`n`t`t`t{ color: hsl(0.05, 0.85, 0.0), at: 0.0 },`n`t`t`t{ color: hsl(0.06, 0.90, 0.24), at: 0.28 },`n`t`t`t{ color: hsl(0.09, 0.95, 0.54), at: 0.62 },`n`t`t`t{ color: hsl(0.12, 1.0, 0.86), at: 0.94 },`n`t`t],`n`t`traindropLength: 0.65,`n`t},`n`tbeyond: {`n`t`tfont: `"huberfishD`",`n`t`tisolateCursor: true,`n`t`tcursorColor: hsl(0.53, 1.0, 0.88),`n`t`tcursorIntensity: 2.0,`n`t`tbloomStrength: 0.65,`n`t`tbloomSize: 0.50,`n`t`thighPassThreshold: 0.05,`n`t`tcycleSpeed: 0.012,`n`t`tbaseBrightness: -0.45,`n`t`tbaseContrast: 1.25,`n`t`tbrightnessDecay: 0.35,`n`t`tfallSpeed: 0.09,`n`t`trippleTypeName: `"circle`",`n`t`trippleScale: 22,`n`t`trippleSpeed: 0.14,`n`t`tnumColumns: 58,`n`t`tpalette: [`n`t`t`t{ color: hsl(0.72, 0.75, 0.0), at: 0.0 },`n`t`t`t{ color: hsl(0.76, 0.82, 0.28), at: 0.30 },`n`t`t`t{ color: hsl(0.55, 0.90, 0.64), at: 0.72 },`n`t`t`t{ color: hsl(0.14, 0.95, 0.90), at: 0.96 },`n`t`t],`n`t`traindropLength: 0.85,`n`t},`n`tdetective_noir: {`n`t`tfont: `"matrixcode`",`n`t`tbaseTexture: `"pixels`",`n`t`tisolateCursor: true,`n`t`tcursorColor: hsl(0.0, 0.0, 0.96),`n`t`tcursorIntensity: 2.6,`n`t`tbloomStrength: 0.45,`n`t`tbloomSize: 0.35,`n`t`thighPassThreshold: 0.15,`n`t`tcycleSpeed: 0.025,`n`t`tbaseBrightness: -0.40,`n`t`tbaseContrast: 1.45,`n`t`tbrightnessDecay: 0.90,`n`t`tfallSpeed: 0.38,`n`t`tglyphFlip: true,`n`t`tnumColumns: 84,`n`t`tslant: (12.0 * Math.PI) / 180,`n`t`tpalette: [`n`t`t`t{ color: hsl(0.58, 0.10, 0.0), at: 0.0 },`n`t`t`t{ color: hsl(0.58, 0.12, 0.22), at: 0.28 },`n`t`t`t{ color: hsl(0.56, 0.14, 0.64), at: 0.74 },`n`t`t`t{ color: hsl(0.0, 0.0, 0.95), at: 0.96 },`n`t`t],`n`t`traindropLength: 0.95,`n`t},"

            $text = Apply-ExactPatch $text $RelPath `
                "`tditherMagnitude: {`n`t`tkey: `"ditherMagnitude`",`n`t`tparser: (s) => nullNaN(range(parseFloat(s), 0, 1)),`n`t}," `
                "`tditherMagnitude: {`n`t`tkey: `"ditherMagnitude`",`n`t`tparser: (s) => nullNaN(range(parseFloat(s), 0, 1)),`n`t},`n`trainDensity: {`n`t`tkey: `"rainDensity`",`n`t`tparser: (s) => nullNaN(range(parseFloat(s), 0.1, 2.5)),`n`t},`n`trippleSpeed: {`n`t`tkey: `"rippleSpeed`",`n`t`tparser: (s) => nullNaN(range(parseFloat(s), 0.0, 2.0)),`n`t},`n`trippleIntensity: {`n`t`tkey: `"rippleIntensity`",`n`t`tparser: (s) => nullNaN(range(parseFloat(s), 0.0, 1.0)),`n`t},`n`trippleThickness: {`n`t`tkey: `"rippleThickness`",`n`t`tparser: (s) => nullNaN(range(parseFloat(s), 0.05, 1.5)),`n`t},`n`tcanonicalRipple: {`n`t`tkey: `"canonicalRipple`",`n`t`tparser: (s) => nullNaN(range(parseFloat(s), 0.0, 1.0)),`n`t},"
        }
        "js/regl/rainPass.js" {
            $text = Apply-ExactPatch $text $RelPath `
                "...extractEntries(config, [`"brightnessDecay`", `"fallSpeed`", `"raindropLength`", `"loops`", `"skipIntro`"])," `
                "...extractEntries(config, [`"brightnessDecay`", `"fallSpeed`", `"raindropLength`", `"rainDensity`", `"loops`", `"skipIntro`"]),"

            $text = Apply-ExactPatch $text $RelPath `
                "...extractEntries(config, [`"hasThunder`", `"rippleScale`", `"rippleSpeed`", `"rippleThickness`", `"loops`"])," `
                "...extractEntries(config, [`"hasThunder`", `"rippleScale`", `"rippleSpeed`", `"rippleThickness`", `"rippleIntensity`", `"canonicalRipple`", `"loops`"]),"
        }
        "shaders/glsl/rainPass.raindrop.frag.glsl" {
            $text = Apply-ExactPatch $text $RelPath `
                "uniform float raindropLength;" `
                "uniform float raindropLength;`nuniform float rainDensity;"

            $text = Apply-ExactPatch $text $RelPath `
                "`treturn 1.0 - fract(rainTime);" `
                "`tfloat d = max(rainDensity, 0.1);`n`tif (d < 0.999) {`n`t`tfloat cycle = fract(rainTime * d);`n`t`tif (cycle > d) {`n`t`t`treturn 0.0;`n`t`t}`n`t`treturn 1.0 - (cycle / d);`n`t}`n`treturn 1.0 - fract(rainTime * d);"
        }
        "shaders/glsl/rainPass.symbol.frag.glsl" {
            $text = Apply-ExactPatch $text $RelPath `
                "`t`t`tsymbol = floor(glyphSequenceLength * randomFloat(screenPos + simTime));" `
                "`t`t`tsymbol = floor(glyphSequenceLength * randomFloat(screenPos + fract(simTime * 0.07341)));"
        }
        "shaders/glsl/rainPass.effect.frag.glsl" {
            $text = Apply-ExactPatch $text $RelPath `
                "uniform float rippleScale, rippleSpeed, rippleThickness;" `
                "uniform float rippleScale, rippleSpeed, rippleThickness, rippleIntensity, canonicalRipple;"

            $text = Apply-ExactPatch $text $RelPath `
                "`tif (rippleValue > 0. && rippleValue < rippleThickness) {`n`t`treturn 0.75;`n`t}" `
                "`tif (rippleValue > 0. && rippleValue < rippleThickness) {`n`t`tif (canonicalRipple > 0.5) {`n`t`t`treturn rippleIntensity;`n`t`t}`n`t`tfloat phase = rippleValue / max(rippleThickness, 0.001);`n`t`tfloat envelope = sin(phase * 3.14159265359);`n`t`tenvelope = envelope * envelope;`n`t`tfloat distFade = 1.0 / (1.0 + rippleDistance * 0.45);`n`t`treturn rippleIntensity * envelope * distFade;`n`t}"
        }
        "shaders/glsl/rainPass.vert.glsl" {
            $text = Apply-ExactPatch $text $RelPath `
                "precision lowp float;" `
                "precision highp float;"
        }
        "shaders/glsl/rainPass.frag.glsl" {
            $text = Apply-ExactPatch $text $RelPath `
                "precision lowp float;" `
                "precision highp float;"

            $text = Apply-ExactPatch $text $RelPath `
                "`t`tfloat radius = length(uv);`n`t`tfloat angle = atan(uv.y, uv.x) / (2. * PI) + 0.5;" `
                "`t`tfloat radius = max(length(uv), 1e-4);`n`t`tfloat angle = atan(uv.y, abs(uv.x) < 1e-6 ? 1e-6 : uv.x) / (2. * PI) + 0.5;"

            $text = Apply-ExactPatch $text $RelPath `
                "`t`tvec2 screenTexSize = vec2(1.0) / fwidth(uv);" `
                "`t`tvec2 screenTexSize = vec2(1.0) / max(fwidth(uv), vec2(1e-4));"
        }
        "shaders/glsl/palettePass.frag.glsl" {
            $text = Apply-ExactPatch $text $RelPath `
                "precision mediump float;" `
                "precision highp float;"

            $text = Apply-ExactPatch $text $RelPath `
                "`treturn fract(sin(sn) * c + t);" `
                "`treturn fract(sin(sn) * c + fract(t));"
        }
        "shaders/wgsl/rainPass.wgsl" {
            $text = Apply-ExactPatch $text $RelPath `
                "`traindropLength : f32,`n`trippleScale : f32,`n`trippleSpeed : f32,`n`trippleThickness : f32,`n`trippleType : i32," `
                "`traindropLength : f32,`n`trainDensity : f32,`n`trippleScale : f32,`n`trippleSpeed : f32,`n`trippleThickness : f32,`n`trippleIntensity : f32,`n`tcanonicalRipple : f32,`n`trippleType : i32,"

            $text = Apply-ExactPatch $text $RelPath `
                "`treturn 1.0 - fract(rainTime);" `
                "`tvar d = max(config.rainDensity, 0.1);`n`tif (d < 0.999) {`n`t`tvar cycle = fract(rainTime * d);`n`t`tif (cycle > d) {`n`t`t`treturn 0.0;`n`t`t}`n`t`treturn 1.0 - (cycle / d);`n`t}`n`treturn 1.0 - fract(rainTime * d);"

            $text = Apply-ExactPatch $text $RelPath `
                "`tif (rippleValue > 0.0 && rippleValue < config.rippleThickness) {`n`t`treturn 0.75;`n`t}" `
                "`tif (rippleValue > 0.0 && rippleValue < config.rippleThickness) {`n`t`tif (config.canonicalRipple > 0.5) {`n`t`t`treturn config.rippleIntensity;`n`t`t}`n`t`tvar phase = rippleValue / max(config.rippleThickness, 0.001);`n`t`tvar envelope = sin(phase * PI);`n`t`tenvelope = envelope * envelope;`n`t`tvar distFade = 1.0 / (1.0 + rippleDistance * 0.45);`n`t`treturn config.rippleIntensity * envelope * distFade;`n`t}"

            $text = Apply-ExactPatch $text $RelPath `
                "`t`tvar radius = length(uv);`n`t`tvar angle = atan2(uv.y, uv.x) / (2.0 * PI) + 0.5;" `
                "`t`tvar radius = max(length(uv), 1e-4);`n`t`tvar safeX = select(uv.x, 1e-6, abs(uv.x) < 1e-6);`n`t`tvar angle = atan2(uv.y, safeX) / (2.0 * PI) + 0.5;"

            $text = Apply-ExactPatch $text $RelPath `
                "`t`t`tsymbol = floor(config.glyphSequenceLength * randomFloat(screenPos + simTime));" `
                "`t`t`tsymbol = floor(config.glyphSequenceLength * randomFloat(screenPos + fract(simTime * 0.07341)));"

            $text = Apply-ExactPatch $text $RelPath `
                "`t// Retrieve cell`n`tvar gridCoord : vec2<i32> = vec2<i32>(uv * config.gridSize);`n`tvar gridIndex = gridCoord.y * i32(config.gridSize.x) + gridCoord.x;`n`tvar cell = cells_RO.cells[gridIndex];" `
                "`t// Retrieve cell`n`tvar maxCoord = max(vec2<i32>(config.gridSize) - vec2<i32>(1, 1), vec2<i32>(0, 0));`n`tvar gridCoord : vec2<i32> = clamp(vec2<i32>(uv * config.gridSize), vec2<i32>(0, 0), maxCoord);`n`tvar gridIndex = gridCoord.y * max(i32(config.gridSize.x), 1) + gridCoord.x;`n`tvar cell = cells_RO.cells[gridIndex];"
        }
        "index.html" {
            $text = Apply-ExactPatch $text $RelPath `
                "`t`t -->`n`t`t<script type=`"module`" src=`"js/main.js`"></script>`n`t</body>" `
                "`t`t -->`n`t`t<script defer src=`"lib/regl.min.js`"></script>`n`t`t<script defer src=`"lib/gl-matrix.js`"></script>`n`t`t<script defer src=`"js/mcAudio.js`"></script>`n`t`t<script type=`"module`" src=`"js/main.js`"></script>`n`t</body>"
        }
        "js/main.js" {
            $text = Apply-ExactPatch $text $RelPath `
                "const isRunningSwiftShader = () => {`n`tconst gl = document.createElement(`"canvas`").getContext(`"webgl`");`n`tconst debugInfo = gl.getExtension(`"WEBGL_debug_renderer_info`");`n`tconst renderer = gl.getParameter(debugInfo.UNMASKED_RENDERER_WEBGL);`n`treturn renderer.toLowerCase().includes(`"swiftshader`");`n};" `
                "const isRunningSwiftShader = () => {`n`ttry {`n`t`tconst c = document.createElement(`"canvas`");`n`t`tconst gl = c.getContext(`"webgl`") || c.getContext(`"experimental-webgl`");`n`t`tif (!gl) return false;`n`t`tconst debugInfo = gl.getExtension(`"WEBGL_debug_renderer_info`");`n`t`tif (!debugInfo) return false;`n`t`tconst renderer = gl.getParameter(debugInfo.UNMASKED_RENDERER_WEBGL);`n`t`treturn typeof renderer === `"string`" && renderer.toLowerCase().includes(`"swiftshader`");`n`t} catch {`n`t`treturn false;`n`t}`n};"

            $text = Apply-ExactPatch $text $RelPath `
                "document.body.onload = async () => {`n`tconst urlParams = new URLSearchParams(window.location.search);`n`tconst config = makeConfig(Object.fromEntries(urlParams.entries()));`n`tconst useWebGPU = (await supportsWebGPU()) && [`"webgpu`"].includes(config.renderer?.toLowerCase());`n`tconst solution = import(``./`${useWebGPU ? `"webgpu`" : `"regl`"}/main.js``);`n`n`tif (isRunningSwiftShader() && !config.suppressWarnings) {" `
                "Object.defineProperty(document.body, `"__mcBoot`", { set(fn) { if (document.readyState === `"loading`") { document.addEventListener(`"DOMContentLoaded`", fn, { once: true }); } else { fn(); } } });`ndocument.body.__mcBoot = async () => {`n`tconst urlParams = new URLSearchParams(window.location.search);`n`twindow.__mcMakeConfig = makeConfig;`n`tconst config = makeConfig(Object.fromEntries(urlParams.entries()));`n`twindow.__mcConfig = config;`n`tconst useWebGPU = [`"webgpu`"].includes(config.renderer?.toLowerCase()) && (await supportsWebGPU());`n`twindow.__mcActiveRenderer = useWebGPU ? `"webgpu`" : `"regl`";`n`tconst solution = import(``./`${useWebGPU ? `"webgpu`" : `"regl`"}/main.js``);`n`n`tif (!config.suppressWarnings && isRunningSwiftShader()) {"
        }
        "js/regl/utils.js" {
            $text = Apply-ExactPatch $text $RelPath `
                "`treturn {`n`t`tfront: ({ tick }) => state[tick % 2],`n`t`tback: ({ tick }) => state[(tick + 1) % 2],`n`t};`n};`n`nconst isPowerOfTwo = (x) => Math.log2(x) % 1 == 0;`n`nconst loadImage = (regl, url, mipmap) => {`n`tlet texture = regl.texture([[0]]);`n`tlet loaded = false;`n`treturn {`n`t`ttexture: () => {`n`t`t`tif (!loaded && url != null) {`n`t`t`t`tconsole.warn(``texture still loading: `${url}``);`n`t`t`t}`n`t`t`treturn texture;`n`t`t},`n`t`twidth: () => {`n`t`t`tif (!loaded && url != null) {`n`t`t`t`tconsole.warn(``texture still loading: `${url}``);`n`t`t`t}`n`t`t`treturn loaded ? texture.width : 1;`n`t`t},`n`t`theight: () => {`n`t`t`tif (!loaded && url != null) {`n`t`t`t`tconsole.warn(``texture still loading: `${url}``);`n`t`t`t}`n`t`t`treturn loaded ? texture.height : 1;`n`t`t},`n`t`tloaded: (async () => {`n`t`t`tif (url != null) {`n`t`t`t`tconst data = new Image();`n`t`t`t`tdata.crossOrigin = `"anonymous`";`n`t`t`t`tdata.src = url;`n`t`t`t`tawait data.decode();`n`t`t`t`tloaded = true;`n`t`t`t`tif (mipmap) {`n`t`t`t`t`tif (!isPowerOfTwo(data.width) || !isPowerOfTwo(data.height)) {`n`t`t`t`t`t`tconsole.warn(``Can't mipmap a non-power-of-two image: `${url}``);`n`t`t`t`t`t}`n`t`t`t`t`tmipmap = false;`n`t`t`t`t}`n`t`t`t`ttexture = regl.texture({`n`t`t`t`t`tdata,`n`t`t`t`t`tmag: `"linear`",`n`t`t`t`t`tmin: mipmap ? `"mipmap`" : `"linear`",`n`t`t`t`t`tflipY: true,`n`t`t`t`t});`n`t`t`t}`n`t`t})(),`n`t};`n};`n`nconst loadText = (url) => {`n`tlet text = `"`";`n`tlet loaded = false;`n`treturn {`n`t`ttext: () => {`n`t`t`tif (!loaded) {`n`t`t`t`tconsole.warn(``text still loading: `${url}``);`n`t`t`t}`n`t`t`treturn text;`n`t`t},`n`t`tloaded: (async () => {`n`t`t`tif (url != null) {`n`t`t`t`ttext = await (await fetch(url)).text();`n`t`t`t`tloaded = true;`n`t`t`t}`n`t`t})(),`n`t};`n};" `
                "`tstate.forEach((fbo) => regl.clear({ color: [0, 0, 0, 0], framebuffer: fbo }));`n`treturn {`n`t`tfront: ({ tick }) => state[tick % 2],`n`t`tback: ({ tick }) => state[(tick + 1) % 2],`n`t`tdestroy: () => state.forEach((fbo) => { try { fbo.destroy(); } catch {} }),`n`t};`n};`n`nconst isPowerOfTwo = (x) => Math.log2(x) % 1 == 0;`nconst textCache = (window.__mcTextCache = window.__mcTextCache || new Map());`nconst textPromiseCache = (window.__mcTextPromiseCache = window.__mcTextPromiseCache || new Map());`n`nconst loadImage = (regl, url, mipmap) => {`n`tconst texCache = (regl.__mcTexCache = regl.__mcTexCache || new Map());`n`tconst cacheKey = url != null ? url + `"|`" + (mipmap ? `"1`" : `"0`") : null;`n`tif (cacheKey && texCache.has(cacheKey)) {`n`t`tconst cached = texCache.get(cacheKey);`n`t`treturn {`n`t`t`ttexture: () => cached.texture,`n`t`t`twidth: () => (cached.loaded ? cached.texture.width : 1),`n`t`t`theight: () => (cached.loaded ? cached.texture.height : 1),`n`t`t`tloaded: cached.promise,`n`t`t};`n`t}`n`n`tconst emptyTex = (regl.__mcEmptyTex = regl.__mcEmptyTex || regl.texture([[0]]));`n`tconst entry = { texture: emptyTex, loaded: false, promise: null };`n`tif (cacheKey) {`n`t`ttexCache.set(cacheKey, entry);`n`t}`n`tentry.promise = (async () => {`n`t`tif (url != null) {`n`t`t`ttry {`n`t`t`tconst data = new Image();`n`t`t`tdata.crossOrigin = `"anonymous`";`n`t`t`tdata.src = url;`n`t`t`tawait data.decode();`n`t`t`tentry.loaded = true;`n`t`t`tlet useMip = mipmap;`n`t`t`tif (useMip) {`n`t`t`t`tif (!isPowerOfTwo(data.width) || !isPowerOfTwo(data.height)) {`n`t`t`t`t`tconsole.warn(`"Can't mipmap a non-power-of-two image: `" + url);`n`t`t`t`t}`n`t`t`t`tuseMip = false;`n`t`t`t}`n`t`t`tentry.texture = regl.texture({`n`t`t`t`tdata,`n`t`t`t`tmag: `"linear`",`n`t`t`t`tmin: useMip ? `"mipmap`" : `"linear`",`n`t`t`t`tflipY: true,`n`t`t`t});`n`t`t`t} catch (err) {`n`t`t`t`tif (cacheKey) texCache.delete(cacheKey);`n`t`t`t`tthrow err;`n`t`t`t}`n`t`t}`n`t})();`n`treturn {`n`t`ttexture: () => entry.texture,`n`t`twidth: () => (entry.loaded ? entry.texture.width : 1),`n`t`theight: () => (entry.loaded ? entry.texture.height : 1),`n`t`tloaded: entry.promise,`n`t};`n};`n`nconst loadText = (url) => {`n`tif (url != null && textCache.has(url)) {`n`t`tconst cachedText = textCache.get(url);`n`t`treturn {`n`t`t`ttext: () => cachedText,`n`t`t`tloaded: Promise.resolve(),`n`t`t};`n`t}`n`tlet text = `"`";`n`tlet loaded = false;`n`tconst promise = (async () => {`n`t`tif (url != null) {`n`t`t`tif (textCache.has(url)) {`n`t`t`t`ttext = textCache.get(url);`n`t`t`t`tloaded = true;`n`t`t`t`treturn;`n`t`t`t}`n`t`t`tlet pending = textPromiseCache.get(url);`n`t`t`tif (!pending) {`n`t`t`t`tpending = fetch(url).then((r) => { if (!r.ok) throw new Error(`"HTTP `" + r.status); return r.text(); }).catch((err) => { textPromiseCache.delete(url); throw err; });`n`t`t`t`ttextPromiseCache.set(url, pending);`n`t`t`t}`n`t`t`ttext = await pending;`n`t`t`ttextCache.set(url, text);`n`t`t`tloaded = true;`n`t`t}`n`t})();`n`treturn {`n`t`ttext: () => (textCache.has(url) ? textCache.get(url) : text),`n`t`tloaded: promise,`n`t};`n};"

            $text = Apply-ExactPatch $text $RelPath `
                "`t`tuniforms: {`n`t`t`t...uniforms,`n`t`t`ttime: regl.context(`"time`"),`n`t`t`ttick: regl.context(`"tick`"),`n`t`t}," `
                "`t`tuniforms: {`n`t`t`t...uniforms,`n`t`t`ttime: () => (window.__mcShaderTimeSec ?? 0),`n`t`t`ttick: () => (window.__mcPipelineTick ?? 0),`n`t`t},"

            $text = Apply-ExactPatch $text $RelPath `
                "const makePass = (outputs, ready, setSize, execute) => ({`n`toutputs: outputs ?? {},`n`tready: ready ?? Promise.resolve(),`n`tsetSize: setSize ?? (() => {}),`n`texecute: execute ?? (() => {}),`n});`n`nconst makePipeline = (context, steps) =>`n`tsteps.filter((f) => f != null).reduce((pipeline, f, i) => [...pipeline, f(context, i == 0 ? null : pipeline[i - 1].outputs)], []);`n`nexport { makePassTexture, makePassFBO, makeDoubleBuffer, loadImage, loadText, makeFullScreenQuad, make1DTexture, makePass, makePipeline };" `
                "const makePass = (outputs, ready, setSize, execute, destroy) => ({`n`toutputs: outputs ?? {},`n`tready: ready ?? Promise.resolve(),`n`tsetSize: setSize ?? (() => {}),`n`texecute: execute ?? (() => {}),`n`tdestroy: destroy ?? (() => {}),`n});`n`nconst makePipeline = (context, steps) =>`n`tsteps.filter((f) => f != null).reduce((pipeline, f, i) => [...pipeline, f(context, i == 0 ? null : pipeline[i - 1].outputs)], []);`n`nconst preloadAssets = async (regl) => {`n`tconst glslUrls = [`n`t`t`"shaders/glsl/rainPass.intro.frag.glsl`",`n`t`t`"shaders/glsl/rainPass.raindrop.frag.glsl`",`n`t`t`"shaders/glsl/rainPass.symbol.frag.glsl`",`n`t`t`"shaders/glsl/rainPass.effect.frag.glsl`",`n`t`t`"shaders/glsl/rainPass.vert.glsl`",`n`t`t`"shaders/glsl/rainPass.frag.glsl`",`n`t`t`"shaders/glsl/bloomPass.highPass.frag.glsl`",`n`t`t`"shaders/glsl/bloomPass.blur.frag.glsl`",`n`t`t`"shaders/glsl/bloomPass.combine.frag.glsl`",`n`t`t`"shaders/glsl/palettePass.frag.glsl`",`n`t];`n`tconst fontUrls = [`n`t`t`"assets/matrixcode_msdf.png`",`n`t`t`"assets/megacity_msdf.png`",`n`t`t`"assets/resurrections_msdf.png`",`n`t`t`"assets/resurrections_glint_msdf.png`",`n`t`t`"assets/gothic_msdf.png`",`n`t`t`"assets/coptic_msdf.png`",`n`t`t`"assets/neomatrixology_msdf.png`",`n`t`t`"assets/huberfish_a_msdf.png`",`n`t`t`"assets/huberfish_d_msdf.png`",`n`t];`n`tconst surfaceTexUrls = [`n`t`t`"assets/sand.png`",`n`t`t`"assets/pixel_grid.png`",`n`t`t`"assets/mesh.png`",`n`t`t`"assets/metal.png`",`n`t];`n`tconst webgpuUrls = [`n`t`t`"js/webgpu/main.js`",`n`t`t`"shaders/wgsl/rainPass.wgsl`",`n`t`t`"shaders/wgsl/bloomBlur.wgsl`",`n`t`t`"shaders/wgsl/bloomCombine.wgsl`",`n`t`t`"shaders/wgsl/palettePass.wgsl`",`n`t`t`"shaders/wgsl/endPass.wgsl`",`n`t`t`"shaders/wgsl/mirrorPass.wgsl`",`n`t];`n`tawait Promise.allSettled([`n`t`t...glslUrls.map((u) => loadText(u).loaded),`n`t`t...fontUrls.map((u) => loadImage(regl, u, false).loaded),`n`t`t...surfaceTexUrls.map((u) => loadImage(regl, u, true).loaded),`n`t`t...webgpuUrls.map((u) => fetch(u, { cache: `"force-cache`" }).catch(() => {})),`n`t]);`n};`nwindow.__mcPreloadAssets = preloadAssets;`n`nexport { makePassTexture, makePassFBO, makeDoubleBuffer, loadImage, loadText, makeFullScreenQuad, make1DTexture, makePass, makePipeline, preloadAssets };"
        }
        "js/regl/main.js" {
            $text = Apply-ExactPatch $text $RelPath `
                "import { makeFullScreenQuad, makePipeline } from `"./utils.js`";" `
                "import { makeFullScreenQuad, makePipeline, preloadAssets } from `"./utils.js`";"

            $text = Apply-ExactPatch $text $RelPath `
                "export default async (canvas, config) => {`n`tawait Promise.all([loadJS(`"lib/regl.min.js`"), loadJS(`"lib/gl-matrix.js`")]);`n`n`tconst resize = () => {`n`t`tconst devicePixelRatio = window.devicePixelRatio ?? 1;`n`t`tcanvas.width = Math.ceil(canvas.clientWidth * devicePixelRatio * config.resolution);`n`t`tcanvas.height = Math.ceil(canvas.clientHeight * devicePixelRatio * config.resolution);`n`t};" `
                "export default async (canvas, config) => {`n`tawait Promise.all([`n`t`twindow.createREGL ? Promise.resolve() : loadJS(`"lib/regl.min.js`"),`n`t`twindow.glMatrix ? Promise.resolve() : loadJS(`"lib/gl-matrix.js`"),`n`t]);`n`n`tlet activeConfig = config;`n`tconst resize = () => {`n`t`tconst devicePixelRatio = window.devicePixelRatio || 1;`n`t`tconst res = Number.isFinite(activeConfig.resolution) ? activeConfig.resolution : 1;`n`t`tcanvas.width = Math.max(1, Math.ceil((canvas.clientWidth || 0) * devicePixelRatio * res));`n`t`tcanvas.height = Math.max(1, Math.ceil((canvas.clientHeight || 0) * devicePixelRatio * res));`n`t};"

            $text = Apply-ExactPatch $text $RelPath `
                "`tconst regl = createREGL({ canvas, pixelRatio: 1, extensions, optionalExtensions });" `
                "`tlet contextLost = false;`n`tlet stopFrameLoop = () => {};`n`tcanvas.addEventListener(`"webglcontextlost`", (e) => {`n`t`te.preventDefault();`n`t`tcontextLost = true;`n`t`tstopFrameLoop();`n`t`ttry { window.chrome?.webview?.postMessage({ type: `"contextLost`", renderer: `"regl`" }); } catch {}`n`t});`n`tcanvas.addEventListener(`"webglcontextrestored`", () => {`n`t`tcontextLost = false;`n`t`tif (!window.chrome?.webview) {`n`t`t`twindow.location.reload();`n`t`t}`n`t});`n`n`tlet regl;`n`ttry {`n`t`tregl = createREGL({ canvas, pixelRatio: 1, extensions, optionalExtensions });`n`t} catch (err) {`n`t`tconst msg = err && err.message ? String(err.message) : String(err || `"createREGL failed`");`n`t`ttry { window.chrome?.webview?.postMessage({ type: `"jsError`", message: msg }); } catch {}`n`t`tthrow err;`n`t}"

            $text = Apply-ExactPatch $text $RelPath `
                "`t// All this takes place in a full screen quad.`n`tconst fullScreenQuad = makeFullScreenQuad(regl);`n`tconst effectName = config.effect in effects ? config.effect : `"palette`";`n`tconst context = { regl, config, lkg, cameraTex, cameraAspectRatio };`n`tconst pipeline = makePipeline(context, [makeRain, makeBloomPass, effects[effectName], makeQuiltPass]);`n`tconst screenUniforms = { tex: pipeline[pipeline.length - 1].outputs.primary };`n`tconst drawToScreen = regl({ uniforms: screenUniforms });`n`tawait Promise.all(pipeline.map((step) => step.ready));`n`n`tconst targetFrameTimeMilliseconds = 1000 / config.fps;`n`tlet last = NaN;`n`n`tconst tick = regl.frame(({ viewportWidth, viewportHeight }) => {`n`t`tif (config.once) {`n`t`t`ttick.cancel();`n`t`t}`n`n`t`tconst now = regl.now() * 1000;`n`n`t`tif (isNaN(last)) {`n`t`t`tlast = now;`n`t`t}`n`n`t`tconst shouldRender = config.fps >= 60 || now - last >= targetFrameTimeMilliseconds || config.once == true;`n`n`t`tif (shouldRender) {`n`t`t`twhile (now - targetFrameTimeMilliseconds > last) {`n`t`t`t`tlast += targetFrameTimeMilliseconds;`n`t`t`t}`n`t`t}`n`n`t`tif (config.useCamera) {`n`t`t`tcameraTex(cameraCanvas);`n`t`t}`n`t`tif (dimensions.width !== viewportWidth || dimensions.height !== viewportHeight) {`n`t`t`tdimensions.width = viewportWidth;`n`t`t`tdimensions.height = viewportHeight;`n`t`t`tfor (const step of pipeline) {`n`t`t`t`tstep.setSize(viewportWidth, viewportHeight);`n`t`t`t}`n`t`t}`n`t`tfullScreenQuad(() => {`n`t`t`tfor (const step of pipeline) {`n`t`t`t`tstep.execute(shouldRender);`n`t`t`t}`n`t`t`tdrawToScreen();`n`t`t});`n`t});" `
                "`t// All this takes place in a full screen quad.`n`tconst MC_TIME_WRAP_SEC = 8192.0;`n`tconst MC_TICK_WRAP = 720720;`n`tconst fullScreenQuad = makeFullScreenQuad(regl);`n`tlet activePipeline = null;`n`tconst drawToScreen = regl({ uniforms: { tex: () => activePipeline[activePipeline.length - 1].outputs.primary } });`n`tlet activeTick = null;`n`tlet isPaused = !!activeConfig.paused;`n`tlet last = NaN;`n`tlet clockLastMs = NaN;`n`tlet swapSeq = 0;`n`tlet pendingSample = false;`n`tlet pendingPng = false;`n`twindow.__mcShaderTimeSec = 0;`n`twindow.__mcPipelineTick = 0;`n`twindow.__mcTotalFrames = 0;`n`twindow.__mcLastFrameSample = null;`n`twindow.__mcLastPng = null;`n`twindow.__mcRequestFrameSample = () => { window.__mcLastFrameSample = null; pendingSample = true; };`n`twindow.__mcRequestPng = () => { window.__mcLastPng = null; pendingPng = true; };`n`twindow.__mcAdvanceShaderClockForTest = (deltaSec, deltaTicks = 0) => {`n`t`tconst d = Number(deltaSec) || 0;`n`t`twindow.__mcShaderTimeSec = (((window.__mcShaderTimeSec ?? 0) + d) % MC_TIME_WRAP_SEC + MC_TIME_WRAP_SEC) % MC_TIME_WRAP_SEC;`n`t`tconst dt = Math.max(0, Math.floor(Number(deltaTicks) || 0));`n`t`tif (dt > 0) {`n`t`t`tconst p = Math.max(2, window.__mcPipelineTick ?? 2);`n`t`t`twindow.__mcPipelineTick = 2 + ((p - 2 + dt) % MC_TICK_WRAP);`n`t`t}`n`t`treturn { shaderTimeSec: window.__mcShaderTimeSec, pipelineTick: window.__mcPipelineTick };`n`t};`n`n`tstopFrameLoop = () => {`n`t`tif (activeTick) {`n`t`t`ttry { activeTick.cancel(); } catch {}`n`t`t`tactiveTick = null;`n`t`t}`n`t};`n`n`tconst startFrameLoop = () => {`n`t`tif (activeTick || isPaused || contextLost || !activePipeline || !drawToScreen) {`n`t`t`treturn;`n`t`t}`n`t`tlast = NaN;`n`t`tclockLastMs = NaN;`n`t`tconst tickRef = regl.frame(({ viewportWidth, viewportHeight }) => {`n`t`t`tif (isPaused || contextLost) {`n`t`t`t`treturn;`n`t`t`t}`n`t`t`tif (activeConfig.once) {`n`t`t`t`ttickRef.cancel();`n`t`t`t`tactiveTick = null;`n`t`t`t}`n`t`t`tconst targetFrameTimeMilliseconds = 1000 / Math.max(1, activeConfig.fps);`n`t`t`tconst now = regl.now() * 1000;`n`t`t`tconst dtSec = (isNaN(clockLastMs) || now < clockLastMs) ? 0 : Math.min(0.25, (now - clockLastMs) / 1000);`n`t`t`tclockLastMs = now;`n`t`t`twindow.__mcShaderTimeSec = ((window.__mcShaderTimeSec ?? 0) + dtSec) % MC_TIME_WRAP_SEC;`n`t`t`tif (isNaN(last) || now < last) {`n`t`t`t`tlast = now;`n`t`t`t}`n`t`t`tconst shouldRender = activeConfig.fps >= 60 || now - last >= targetFrameTimeMilliseconds || activeConfig.once == true;`n`t`t`tif (shouldRender && now - last >= targetFrameTimeMilliseconds) {`n`t`t`t`tlast = now - ((now - last) % targetFrameTimeMilliseconds);`n`t`t`t}`n`t`t`tif (activeConfig.useCamera) {`n`t`t`t`tcameraTex(cameraCanvas);`n`t`t`t}`n`t`t`tconst vw = Math.max(1, viewportWidth);`n`t`t`tconst vh = Math.max(1, viewportHeight);`n`t`t`tif (dimensions.width !== vw || dimensions.height !== vh) {`n`t`t`t`tdimensions.width = vw;`n`t`t`t`tdimensions.height = vh;`n`t`t`t`tfor (const step of activePipeline) {`n`t`t`t`t`tstep.setSize(vw, vh);`n`t`t`t`t}`n`t`t`t}`n`t`t`tfullScreenQuad(() => {`n`t`t`t`tfor (const step of activePipeline) {`n`t`t`t`t`tstep.execute(shouldRender);`n`t`t`t`t}`n`t`t`t`tdrawToScreen();`n`t`t`t});`n`t`t`twindow.__mcTotalFrames = (window.__mcTotalFrames ?? 0) + 1;`n`t`t`tconst prevTick = window.__mcPipelineTick ?? 0;`n`t`t`twindow.__mcPipelineTick = prevTick < 2 ? prevTick + 1 : 2 + ((prevTick - 1) % MC_TICK_WRAP);`n`t`t`tif (pendingSample && window.__mcTotalFrames >= 3) {`n`t`t`t`tpendingSample = false;`n`t`t`t`tconst rw = Math.min(384, vw | 0);`n`t`t`t`tconst rh = Math.min(384, vh | 0);`n`t`t`t`tif (rw > 0 && rh > 0) {`n`t`t`t`t`tconst rx = Math.max(0, Math.floor((vw - rw) / 2));`n`t`t`t`t`tconst ry = Math.max(0, Math.floor((vh - rh) / 2));`n`t`t`t`t`tconst px = regl.read({ x: rx, y: ry, width: rw, height: rh });`n`t`t`t`t`tlet nonBlackPixels = 0;`n`t`t`t`t`tlet maxChannel = 0;`n`t`t`t`t`tconst buckets = new Set();`n`t`t`t`t`tfor (let pi = 0; pi < px.length; pi += 8) {`n`t`t`t`t`t`tconst m = Math.max(px[pi], px[pi + 1], px[pi + 2]);`n`t`t`t`t`t`tif (m > 10) nonBlackPixels++;`n`t`t`t`t`t`tif (m > maxChannel) maxChannel = m;`n`t`t`t`t`t`tbuckets.add(m >> 4);`n`t`t`t`t`t}`n`t`t`t`t`twindow.__mcLastFrameSample = { width: rw, height: rh, nonBlackPixels, distinctLumBuckets: buckets.size, maxChannel, pipelineTick: window.__mcPipelineTick };`n`t`t`t`t}`n`t`t`t}`n`t`t`tif (pendingPng && window.__mcTotalFrames >= 28) {`n`t`t`t`tpendingPng = false;`n`t`t`t`twindow.__mcLastPng = canvas.toDataURL(`"image/png`");`n`t`t`t}`n`t`t});`n`t`tactiveTick = tickRef;`n`t};`n`n`tconst mountPipeline = async (nextConfig) => {`n`t`tconst mySeq = ++swapSeq;`n`t`tstopFrameLoop();`n`t`tif (activePipeline) {`n`t`t`tfor (const step of activePipeline) {`n`t`t`t`ttry { step.destroy(); } catch {}`n`t`t`t}`n`t`t`tactivePipeline = null;`n`t`t}`n`t`twindow.__mcPipelineTick = 0;`n`t`twindow.__mcTotalFrames = 0;`n`t`twindow.__mcLastFrameSample = null;`n`t`twindow.__mcLastPng = null;`n`t`tactiveConfig = nextConfig;`n`t`twindow.__mcConfig = nextConfig;`n`t`tresize();`n`t`tdimensions.width = 0;`n`t`tdimensions.height = 0;`n`n`t`tconst effectName = activeConfig.effect in effects ? activeConfig.effect : `"palette`";`n`t`tconst context = { regl, config: activeConfig, lkg, cameraTex, cameraAspectRatio };`n`t`tconst pipeline = makePipeline(context, [makeRain, makeBloomPass, effects[effectName], makeQuiltPass]);`n`t`tawait Promise.all(pipeline.map((step) => step.ready));`n`t`tif (mySeq !== swapSeq) {`n`t`t`tfor (const step of pipeline) {`n`t`t`t`ttry { step.destroy(); } catch {}`n`t`t`t}`n`t`t`treturn;`n`t`t}`n`t`tactivePipeline = pipeline;`n`t`tif (!isPaused) {`n`t`t`tstartFrameLoop();`n`t`t}`n`t};`n`n`twindow.__mcUpdateLive = (patch) => {`n`t`tif (patch && typeof patch === `"object`") {`n`t`t`tObject.assign(activeConfig, patch);`n`t`t}`n`t};`n`twindow.__mcUpdatePaletteFromQuery = (qs) => {`n`t`tif (!window.__mcMakeConfig || !window.__mcUpdatePalette) {`n`t`t`treturn false;`n`t`t}`n`t`tconst next = window.__mcMakeConfig(Object.fromEntries(new URLSearchParams(qs).entries()));`n`t`twindow.__mcUpdatePalette(next);`n`t`treturn true;`n`t};`n`twindow.__mcSetPaused = (p) => {`n`t`tisPaused = !!p;`n`t`tif (window.__mcNotifyPaused) window.__mcNotifyPaused(isPaused);`n`t`tif (window.__mcSetAudioPaused) window.__mcSetAudioPaused(isPaused);`n`t`tif (isPaused) {`n`t`t`tstopFrameLoop();`n`t`t} else {`n`t`t`tresize();`n`t`t`tdimensions.width = 0;`n`t`t`tdimensions.height = 0;`n`t`t`tstartFrameLoop();`n`t`t}`n`t};`n`twindow.__mcHotSwapDoneId = 0;`n`tlet hotSwapId = 0;`n`twindow.__mcHotSwap = async (qs) => {`n`t`tif (!window.__mcMakeConfig) {`n`t`t`treturn false;`n`t`t}`n`t`tconst myId = ++hotSwapId;`n`t`tconst params = Object.fromEntries(new URLSearchParams(qs).entries());`n`t`tconst next = window.__mcMakeConfig(params);`n`t`tif (!(`"paused`" in params)) {`n`t`t`tnext.paused = isPaused;`n`t`t} else {`n`t`t`tisPaused = !!next.paused;`n`t`t`tif (window.__mcNotifyPaused) window.__mcNotifyPaused(isPaused);`n`t`t}`n`t`tawait mountPipeline(next);`n`t`tif (myId === hotSwapId) {`n`t`t`twindow.__mcHotSwapDoneId = myId;`n`t`t}`n`t`treturn true;`n`t};`n`twindow.__mcBeginHotSwap = (qs) => {`n`t`tif (!window.__mcMakeConfig) {`n`t`t`treturn 0;`n`t`t}`n`t`tconst expectedId = hotSwapId + 1;`n`t`twindow.__mcHotSwap(qs);`n`t`treturn expectedId;`n`t};`n`n`tawait mountPipeline(activeConfig);`n`n`tif (activeConfig.preload) {`n`t`tsetTimeout(async () => {`n`t`t`tawait preloadAssets(regl);`n`t`t`twindow.__mcPreloadDone = true;`n`t`t`ttry { window.chrome?.webview?.postMessage({ type: `"preloadComplete`" }); } catch {}`n`t`t}, 150);`n`t}"
        }
        "js/regl/rainPass.js" {
            $text = Apply-ExactPatch $text $RelPath `
                "`tconst slantVec = [Math.cos(config.slant), Math.sin(config.slant)];`n`tconst slantScale = 1 / (Math.abs(Math.sin(2 * config.slant)) * (Math.sqrt(2) - 1) + 1);`n`tconst showDebugView = config.effect === `"none`";`n`n`tconst glyphTransform = mat2.fromScaling(mat2.create(), vec2.fromValues(config.glyphFlip ? -1 : 1, 1));`n`tmat2.rotate(glyphTransform, glyphTransform, (config.glyphRotation * Math.PI) / 180);`n`n`tconst commonUniforms = {`n`t`t...extractEntries(config, [`"animationSpeed`", `"glyphHeightToWidth`", `"glyphSequenceLength`", `"glyphTextureGridSize`"]),`n`t`tnumColumns,`n`t`tnumRows,`n`t`tshowDebugView,`n`t};" `
                "`tconst slantVec = () => [Math.cos(config.slant), Math.sin(config.slant)];`n`tconst slantScale = () => 1 / (Math.abs(Math.sin(2 * config.slant)) * (Math.sqrt(2) - 1) + 1);`n`tconst showDebugView = config.effect === `"none`";`n`n`tconst glyphTransformBuf = mat2.create();`n`tconst glyphTransform = () => {`n`t`tmat2.fromScaling(glyphTransformBuf, vec2.fromValues(config.glyphFlip ? -1 : 1, 1));`n`t`tmat2.rotate(glyphTransformBuf, glyphTransformBuf, (config.glyphRotation * Math.PI) / 180);`n`t`treturn glyphTransformBuf;`n`t};`n`n`tconst commonUniforms = {`n`t`t...extractEntries(config, [`"glyphHeightToWidth`", `"glyphSequenceLength`", `"glyphTextureGridSize`"]),`n`t`tanimationSpeed: () => config.animationSpeed,`n`t`tnumColumns,`n`t`tnumRows,`n`t`tshowDebugView,`n`t};"

            $text = Apply-ExactPatch $text $RelPath `
                "`tconst introUniforms = {`n`t`t...commonUniforms,`n`t`t...extractEntries(config, [`"fallSpeed`", `"skipIntro`"]),`n`t};" `
                "`tconst introUniforms = {`n`t`t...commonUniforms,`n`t`tfallSpeed: () => config.fallSpeed,`n`t`tskipIntro: config.skipIntro,`n`t};"

            $text = Apply-ExactPatch $text $RelPath `
                "`tconst raindropUniforms = {`n`t`t...commonUniforms,`n`t`t...extractEntries(config, [`"brightnessDecay`", `"fallSpeed`", `"raindropLength`", `"rainDensity`", `"loops`", `"skipIntro`"]),`n`t};" `
                "`tconst raindropUniforms = {`n`t`t...commonUniforms,`n`t`tbrightnessDecay: () => config.brightnessDecay,`n`t`tfallSpeed: () => config.fallSpeed,`n`t`traindropLength: () => config.raindropLength,`n`t`trainDensity: () => config.rainDensity,`n`t`tloops: config.loops,`n`t`tskipIntro: config.skipIntro,`n`t};"

            $text = Apply-ExactPatch $text $RelPath `
                "`tconst symbolUniforms = {`n`t`t...commonUniforms,`n`t`t...extractEntries(config, [`"cycleSpeed`", `"cycleFrameSkip`", `"loops`"]),`n`t};" `
                "`tconst symbolUniforms = {`n`t`t...commonUniforms,`n`t`tcycleSpeed: () => config.cycleSpeed * (window.__mcAudioMod?.active ? window.__mcAudioMod.cycleMul : 1.0),`n`t`tcycleFrameSkip: () => config.cycleFrameSkip,`n`t`tloops: config.loops,`n`t};"

            $text = Apply-ExactPatch $text $RelPath `
                "`tconst effectUniforms = {`n`t`t...commonUniforms,`n`t`t...extractEntries(config, [`"hasThunder`", `"rippleScale`", `"rippleSpeed`", `"rippleThickness`", `"rippleIntensity`", `"canonicalRipple`", `"loops`"]),`n`t`trippleType,`n`t};" `
                "`tconst effectUniforms = {`n`t`t...commonUniforms,`n`t`thasThunder: () => config.hasThunder,`n`t`trippleScale: () => config.rippleScale,`n`t`trippleSpeed: () => config.rippleSpeed,`n`t`trippleThickness: () => config.rippleThickness,`n`t`trippleIntensity: () => Math.min(1.0, config.rippleIntensity + (window.__mcAudioMod?.active ? window.__mcAudioMod.rippleAdd : 0.0)),`n`t`tcanonicalRipple: () => config.canonicalRipple,`n`t`tloops: config.loops,`n`t`trippleType,`n`t};"

            $text = Apply-ExactPatch $text $RelPath `
                "`t`t...extractEntries(config, [`n`t`t`t// vertex`n`t`t`t`"forwardSpeed`"," `
                "`t`tforwardSpeed: () => config.forwardSpeed,`n`t`t...extractEntries(config, [`n`t`t`t// vertex"

            $text = Apply-ExactPatch $text $RelPath `
                "const makeComputeDoubleBuffer = (regl, height, width) =>`n`tmakeDoubleBuffer(regl, {`n`t`twidth,`n`t`theight,`n`t`twrapT: `"clamp`",`n`t`ttype: `"half float`",`n`t`tdata: Array(width * height * 4).fill(0)`n`t});" `
                "const makeComputeDoubleBuffer = (regl, height, width) =>`n`tmakeDoubleBuffer(regl, {`n`t`twidth,`n`t`theight,`n`t`twrapT: `"clamp`",`n`t`ttype: `"half float`"`n`t});"

            $text = Apply-ExactPatch $text $RelPath `
                "`tconst quadPositions = Array(numQuadRows)`n`t`t.fill()`n`t`t.map((_, y) =>`n`t`t`tArray(numQuadColumns)`n`t`t`t`t.fill()`n`t`t`t`t.map((_, x) => Array(numVerticesPerQuad).fill([x, y]))`n`t`t);" `
                "`tconst quadPosArray = new Float32Array(numQuads * numVerticesPerQuad * 2);`n`tconst quadCornerArray = new Float32Array(numQuads * numVerticesPerQuad * 2);`n`tlet qOff = 0;`n`tfor (let y = 0; y < numQuadRows; y++) {`n`t`tfor (let x = 0; x < numQuadColumns; x++) {`n`t`t`tfor (let k = 0; k < numVerticesPerQuad; k++) {`n`t`t`t`tquadPosArray[qOff] = x;`n`t`t`t`tquadPosArray[qOff + 1] = y;`n`t`t`t`tquadCornerArray[qOff] = quadVertices[k][0];`n`t`t`t`tquadCornerArray[qOff + 1] = quadVertices[k][1];`n`t`t`t`tqOff += 2;`n`t`t`t}`n`t`t}`n`t}`n`tconst quadPosBuf = regl.buffer(quadPosArray);`n`tconst quadCornerBuf = regl.buffer(quadCornerArray);"

            $text = Apply-ExactPatch $text $RelPath `
                "`t`tattributes: {`n`t`t`taPosition: quadPositions,`n`t`t`taCorner: Array(numQuads).fill(quadVertices),`n`t`t}," `
                "`t`tattributes: {`n`t`t`taPosition: { buffer: quadPosBuf, size: 2 },`n`t`t`taCorner: { buffer: quadCornerBuf, size: 2 },`n`t`t},"

            $text = Apply-ExactPatch $text $RelPath `
                "`t`tPromise.all([`n`t`t`tglyphMSDF.loaded,`n`t`t`tglintMSDF.loaded,`n`t`t`tbaseTexture.loaded,`n`t`t`tglintTexture.loaded,`n`t`t`trainPassIntro.loaded,`n`t`t`trainPassRaindrop.loaded,`n`t`t`trainPassSymbol.loaded,`n`t`t`trainPassVert.loaded,`n`t`t`trainPassFrag.loaded,`n`t`t])," `
                "`t`tPromise.all([`n`t`t`tglyphMSDF.loaded,`n`t`t`tglintMSDF.loaded,`n`t`t`tbaseTexture.loaded,`n`t`t`tglintTexture.loaded,`n`t`t`trainPassIntro.loaded,`n`t`t`trainPassRaindrop.loaded,`n`t`t`trainPassSymbol.loaded,`n`t`t`trainPassEffect.loaded,`n`t`t`trainPassVert.loaded,`n`t`t`trainPassFrag.loaded,`n`t`t]),"

            $text = Apply-ExactPatch $text $RelPath `
                "`t`t`t`tfor (const vantagePoint of vantagePoints) {`n`t`t`t`t`trender({ ...vantagePoint, transform, screenSize, vert: rainPassVert.text(), frag: rainPassFrag.text() });`n`t`t`t`t}`n`t`t`t}`n`t`t}`n`t);" `
                "`t`t`t`tfor (const vantagePoint of vantagePoints) {`n`t`t`t`t`trender({ ...vantagePoint, transform, screenSize, vert: rainPassVert.text(), frag: rainPassFrag.text() });`n`t`t`t`t}`n`t`t`t}`n`t`t},`n`t`t() => {`n`t`t`tintroDoubleBuffer.destroy();`n`t`t`traindropDoubleBuffer.destroy();`n`t`t`tsymbolDoubleBuffer.destroy();`n`t`t`teffectDoubleBuffer.destroy();`n`t`t`ttry { output.destroy(); } catch {}`n`t`t`ttry { quadPosBuf.destroy(); } catch {}`n`t`t`ttry { quadCornerBuf.destroy(); } catch {}`n`t`t}`n`t);"
        }
        "js/regl/bloomPass.js" {
            $text = Apply-ExactPatch $text $RelPath `
                "const resizePyramid = (pyramid, vw, vh, scale) =>`n`tpyramid.forEach((fbo, index) => fbo.resize(Math.floor((vw * scale) / 2 ** index), Math.floor((vh * scale) / 2 ** index)));" `
                "const resizePyramid = (pyramid, vw, vh, scale) =>`n`tpyramid.forEach((fbo, index) =>`n`t`tfbo.resize(`n`t`t`tMath.max(1, Math.floor((vw * scale) / 2 ** index)),`n`t`t`tMath.max(1, Math.floor((vh * scale) / 2 ** index))`n`t`t)`n`t);"

            $text = Apply-ExactPatch $text $RelPath `
                "`tif (!enabled) {`n`t`treturn makePass({`n`t`t`tprimary: inputs.primary,`n`t`t`tbloom: makePassFBO(regl),`n`t`t});`n`t}" `
                "`tif (!enabled) {`n`t`tconst emptyBloom = makePassFBO(regl);`n`t`treturn makePass({`n`t`t`tprimary: inputs.primary,`n`t`t`tbloom: emptyBloom,`n`t`t}, undefined, undefined, undefined, () => { try { emptyBloom.destroy(); } catch {} });`n`t}"

            $text = Apply-ExactPatch $text $RelPath `
                "`t`tuniforms: {`n`t`t`tbloomStrength,`n`t`t`t...Object.fromEntries" `
                "`t`tuniforms: {`n`t`t`tbloomStrength: () => { const m = window.__mcAudioMod; return (m && m.active) ? Math.min(m.maxBloom, config.bloomStrength * m.bloomMul + m.bloomAdd) : config.bloomStrength; },`n`t`t`t...Object.fromEntries"

            $text = Apply-ExactPatch $text $RelPath `
                "`t`tPromise.all([highPassFrag.loaded, blurFrag.loaded])," `
                "`t`tPromise.all([highPassFrag.loaded, blurFrag.loaded, combineFrag.loaded]),"

            $text = Apply-ExactPatch $text $RelPath `
                "`t`t`toutput.resize(w, h);" `
                "`t`t`toutput.resize(Math.max(1, w), Math.max(1, h));"

            $text = Apply-ExactPatch $text $RelPath `
                "`t`t`tcombine({ frag: combineFrag.text() });`n`t`t}`n`t);" `
                "`t`t`tcombine({ frag: combineFrag.text() });`n`t`t},`n`t`t() => {`n`t`t`tfor (const pyr of [highPassPyramid, hBlurPyramid, vBlurPyramid]) {`n`t`t`t`tfor (const fbo of pyr) { try { fbo.destroy(); } catch {} }`n`t`t`t}`n`t`t`ttry { output.destroy(); } catch {}`n`t`t}`n`t);"
        }
        "js/regl/palettePass.js" {
            $text = Apply-ExactPatch $text $RelPath `
                "`tconst output = makePassFBO(regl, config.useHalfFloat);`n`tconst paletteTex = makePalette(regl, config.palette);`n`tconst { backgroundColor, cursorColor, glintColor, cursorIntensity, glintIntensity, ditherMagnitude } = config;`n`n`tconst palettePassFrag = loadText(`"shaders/glsl/palettePass.frag.glsl`");`n`n`tconst render = regl({`n`t`tfrag: regl.prop(`"frag`"),`n`n`t`tuniforms: {`n`t`t`tbackgroundColor: colorToRGB(backgroundColor),`n`t`t`tcursorColor: colorToRGB(cursorColor),`n`t`t`tglintColor: colorToRGB(glintColor),`n`t`t`tcursorIntensity,`n`t`t`tglintIntensity,`n`t`t`tditherMagnitude,`n`t`t`ttex: inputs.primary,`n`t`t`tbloomTex: inputs.bloom,`n`t`t`tpaletteTex,`n`t`t},`n`t`tframebuffer: output,`n`t});`n`n`treturn makePass(`n`t`t{`n`t`t`tprimary: output,`n`t`t},`n`t`tpalettePassFrag.loaded,`n`t`t(w, h) => output.resize(w, h),`n`t`t(shouldRender) => {`n`t`t`tif (shouldRender) {`n`t`t`t`trender({ frag: palettePassFrag.text() });`n`t`t`t}`n`t`t}`n`t);" `
                "`tconst output = makePassFBO(regl, config.useHalfFloat);`n`tlet activePaletteTex = makePalette(regl, config.palette);`n`tlet activeBg = colorToRGB(config.backgroundColor);`n`tlet activeCursor = colorToRGB(config.cursorColor);`n`tlet activeGlint = colorToRGB(config.glintColor);`n`n`twindow.__mcUpdatePalette = (nextCfg) => {`n`t`tif (!nextCfg) return;`n`t`tconst nextTex = makePalette(regl, nextCfg.palette);`n`t`tconst oldTex = activePaletteTex;`n`t`tactivePaletteTex = nextTex;`n`t`ttry { oldTex.destroy(); } catch {}`n`t`tactiveBg = colorToRGB(nextCfg.backgroundColor);`n`t`tactiveCursor = colorToRGB(nextCfg.cursorColor);`n`t`tactiveGlint = colorToRGB(nextCfg.glintColor);`n`t};`n`n`tconst palettePassFrag = loadText(`"shaders/glsl/palettePass.frag.glsl`");`n`n`tconst render = regl({`n`t`tfrag: regl.prop(`"frag`"),`n`n`t`tuniforms: {`n`t`t`tbackgroundColor: () => activeBg,`n`t`t`tcursorColor: () => activeCursor,`n`t`t`tglintColor: () => activeGlint,`n`t`t`tcursorIntensity: () => config.cursorIntensity,`n`t`t`tglintIntensity: () => config.glintIntensity,`n`t`t`tditherMagnitude: () => config.ditherMagnitude,`n`t`t`ttex: inputs.primary,`n`t`t`tbloomTex: inputs.bloom,`n`t`t`tpaletteTex: () => activePaletteTex,`n`t`t},`n`t`tframebuffer: output,`n`t});`n`n`treturn makePass(`n`t`t{`n`t`t`tprimary: output,`n`t`t},`n`t`tpalettePassFrag.loaded,`n`t`t(w, h) => output.resize(w, h),`n`t`t(shouldRender) => {`n`t`t`tif (shouldRender) {`n`t`t`t`trender({ frag: palettePassFrag.text() });`n`t`t`t}`n`t`t},`n`t`t() => {`n`t`t`ttry { output.destroy(); } catch {}`n`t`t`ttry { activePaletteTex.destroy(); } catch {}`n`t`t}`n`t);"
        }
        "js/webgpu/main.js" {
            $text = Apply-ExactPatch $text $RelPath `
                "`tawait loadJS(`"lib/gl-matrix.js`");" `
                "`tawait (window.glMatrix ? Promise.resolve() : loadJS(`"lib/gl-matrix.js`"));"

            $text = Apply-ExactPatch $text $RelPath `
                "`tconst canvasFormat = navigator.gpu.getPreferredCanvasFormat();`n`tconst adapter = await navigator.gpu.requestAdapter();`n`tconst device = await adapter.requestDevice();`n`tconst canvasContext = canvas.getContext(`"webgpu`");" `
                "`tif (!navigator.gpu) {`n`t`tconst err = new Error(`"WebGPU is not supported by this WebView2 runtime.`");`n`t`ttry { window.chrome?.webview?.postMessage({ type: `"jsError`", message: err.message }); } catch {}`n`t`tthrow err;`n`t}`n`tconst canvasFormat = navigator.gpu.getPreferredCanvasFormat();`n`tconst adapter = await navigator.gpu.requestAdapter();`n`tif (!adapter) {`n`t`tconst err = new Error(`"WebGPU adapter unavailable on this GPU/driver.`");`n`t`ttry { window.chrome?.webview?.postMessage({ type: `"jsError`", message: err.message }); } catch {}`n`t`tthrow err;`n`t}`n`tconst device = await adapter.requestDevice();`n`tif (!device) {`n`t`tconst err = new Error(`"WebGPU device creation failed.`");`n`t`ttry { window.chrome?.webview?.postMessage({ type: `"jsError`", message: err.message }); } catch {}`n`t`tthrow err;`n`t}`n`tconst canvasContext = canvas.getContext(`"webgpu`");`n`tif (!canvasContext) {`n`t`tconst err = new Error(`"WebGPU canvas context unavailable.`");`n`t`ttry { window.chrome?.webview?.postMessage({ type: `"jsError`", message: err.message }); } catch {}`n`t`tthrow err;`n`t}`n`tlet deviceLost = false;`n`tlet cancelLoop = () => {};`n`tdevice.lost.then((info) => {`n`t`tdeviceLost = true;`n`t`tcancelLoop();`n`t`tconst msg = info?.message ? ``WebGPU device lost: `${info.message}`` : `"WebGPU device lost.`";`n`t`ttry { window.chrome?.webview?.postMessage({ type: `"jsError`", message: msg }); } catch {}`n`t});"

            $text = Apply-ExactPatch $text $RelPath `
                "`tconst targetFrameTimeMilliseconds = 1000 / config.fps;`n`tlet frames = 0;`n`tlet start = NaN;`n`tlet last = NaN;`n`tlet outputs;`n`n`tconst renderLoop = (now) => {`n`t`tif (isNaN(start)) {`n`t`t`tstart = now;`n`t`t}`n`n`t`tif (isNaN(last)) {`n`t`t`tlast = start;`n`t`t}`n`n`t`tconst shouldRender = config.fps >= 60 || now - last >= targetFrameTimeMilliseconds || config.once;`n`t`tif (shouldRender) {`n`t`t`twhile (now - targetFrameTimeMilliseconds > last) {`n`t`t`t`tlast += targetFrameTimeMilliseconds;`n`t`t`t}`n`t`t}`n`n`t`tconst devicePixelRatio = window.devicePixelRatio ?? 1;`n`t`tconst canvasWidth = Math.ceil(canvas.clientWidth * devicePixelRatio * config.resolution);`n`t`tconst canvasHeight = Math.ceil(canvas.clientHeight * devicePixelRatio * config.resolution);`n`t`tconst canvasSize = [canvasWidth, canvasHeight];" `
                "`tconst MC_TIME_WRAP_SEC = 8192.0;`n`tconst MC_TICK_WRAP = 720720;`n`tconst targetFrameTimeMilliseconds = 1000 / Math.max(1, config.fps);`n`tlet frames = 0;`n`tlet shaderTimeSec = 0;`n`tlet clockLastMs = NaN;`n`tlet start = NaN;`n`tlet last = NaN;`n`tlet outputs;`n`n`tlet isPaused = !!config.paused;`n`tlet rafHandle = 0;`n`tcancelLoop = () => {`n`t`tif (rafHandle) {`n`t`t`tcancelAnimationFrame(rafHandle);`n`t`t`trafHandle = 0;`n`t`t}`n`t};`n`tconst scheduleLoop = () => {`n`t`tif (isPaused || deviceLost || rafHandle) return;`n`t`trafHandle = requestAnimationFrame((t) => {`n`t`t`trafHandle = 0;`n`t`t`trenderLoop(t);`n`t`t});`n`t};`n`twindow.__mcSetPaused = (p) => {`n`t`tconst next = !!p;`n`t`tif (next === isPaused) return;`n`t`tisPaused = next;`n`t`tif (window.__mcNotifyPaused) window.__mcNotifyPaused(isPaused);`n`t`tif (isPaused) {`n`t`t`tcancelLoop();`n`t`t} else {`n`t`t`tclockLastMs = NaN;`n`t`t`tscheduleLoop();`n`t`t}`n`t};`n`n`tconst renderLoop = (now) => {`n`t`tif (isPaused || deviceLost) {`n`t`t`treturn;`n`t`t}`n`t`tif (isNaN(start)) {`n`t`t`tstart = now;`n`t`t}`n`t`tconst dtSec = (isNaN(clockLastMs) || now < clockLastMs) ? 0 : Math.min(0.25, (now - clockLastMs) / 1000);`n`t`tclockLastMs = now;`n`t`tshaderTimeSec = (shaderTimeSec + dtSec) % MC_TIME_WRAP_SEC;`n`n`t`tif (isNaN(last)) {`n`t`t`tlast = start;`n`t`t}`n`t`tif (now < last) {`n`t`t`tlast = now;`n`t`t}`n`n`t`tconst shouldRender = config.fps >= 60 || now - last >= targetFrameTimeMilliseconds || config.once;`n`t`tif (shouldRender && now - last >= targetFrameTimeMilliseconds) {`n`t`t`tlast = now - ((now - last) % targetFrameTimeMilliseconds);`n`t`t}`n`n`t`tconst devicePixelRatio = window.devicePixelRatio || 1;`n`t`tconst res = Number.isFinite(config.resolution) ? config.resolution : 1;`n`t`tconst canvasWidth = Math.max(1, Math.ceil((canvas.clientWidth || 0) * devicePixelRatio * res));`n`t`tconst canvasHeight = Math.max(1, Math.ceil((canvas.clientHeight || 0) * devicePixelRatio * res));`n`t`tconst canvasSize = [canvasWidth, canvasHeight];"

            $text = Apply-ExactPatch $text $RelPath `
                "`t`tdevice.queue.writeBuffer(timeBuffer, 0, timeUniforms.toBuffer({ seconds: (now - start) / 1000, frames }));`n`t`tframes++;" `
                "`t`tdevice.queue.writeBuffer(timeBuffer, 0, timeUniforms.toBuffer({ seconds: shaderTimeSec, frames }));`n`t`tframes = frames < 2 ? frames + 1 : 2 + ((frames - 1) % MC_TICK_WRAP);"

            $text = Apply-ExactPatch $text $RelPath `
                "`trequestAnimationFrame(renderLoop);" `
                "`tscheduleLoop();"
        }
        "js/webgpu/bloomPass.js" {
            $text = Apply-ExactPatch $text $RelPath `
                "const makePyramid = (device, size, pyramidHeight) =>`n`tArray(pyramidHeight)`n`t`t.fill()`n`t`t.map((_, index) =>`n`t`t`tmakeComputeTarget(`n`t`t`t`tdevice,`n`t`t`t`tsize.map((x) => Math.floor(x * 2 ** -index))`n`t`t`t)`n`t`t);" `
                "const makePyramid = (device, size, pyramidHeight) =>`n`tArray(pyramidHeight)`n`t`t.fill()`n`t`t.map((_, index) =>`n`t`t`tmakeComputeTarget(`n`t`t`t`tdevice,`n`t`t`t`tsize.map((x) => Math.max(1, Math.floor(x * 2 ** -index)))`n`t`t`t)`n`t`t);"

            $text = Apply-ExactPatch $text $RelPath `
                "`t`tscaledScreenSize = screenSize.map((x) => Math.floor(x * bloomSize));" `
                "`t`tscaledScreenSize = screenSize.map((x) => Math.max(1, Math.floor(x * bloomSize)));"

            $text = Apply-ExactPatch $text $RelPath `
                "`t`tfor (let i = 0; i < pyramidHeight; i++) {`n`t`t`tconst dispatchSize = [Math.ceil(Math.floor(scaledScreenSize[0] * 2 ** -i) / 32), Math.floor(Math.floor(scaledScreenSize[1] * 2 ** -i)), 1];`n`t`t`tcomputePass.setBindGroup(0, hBlurBindGroups[i]);`n`t`t`tcomputePass.dispatchWorkgroups(...dispatchSize);`n`t`t`tcomputePass.setBindGroup(0, vBlurBindGroups[i]);`n`t`t`tcomputePass.dispatchWorkgroups(...dispatchSize);`n`t`t}`n`n`t`tcomputePass.setPipeline(combinePipeline);`n`t`tcomputePass.setBindGroup(0, combineBindGroup);`n`t`tcomputePass.dispatchWorkgroups(Math.ceil(scaledScreenSize[0] / 32), scaledScreenSize[1], 1);" `
                "`t`tfor (let i = 0; i < pyramidHeight; i++) {`n`t`t`tconst mipW = Math.max(1, Math.floor(scaledScreenSize[0] * 2 ** -i));`n`t`t`tconst mipH = Math.max(1, Math.floor(scaledScreenSize[1] * 2 ** -i));`n`t`t`tconst dispatchSize = [Math.max(1, Math.ceil(mipW / 32)), mipH, 1];`n`t`t`tcomputePass.setBindGroup(0, hBlurBindGroups[i]);`n`t`t`tcomputePass.dispatchWorkgroups(...dispatchSize);`n`t`t`tcomputePass.setBindGroup(0, vBlurBindGroups[i]);`n`t`t`tcomputePass.dispatchWorkgroups(...dispatchSize);`n`t`t}`n`n`t`tcomputePass.setPipeline(combinePipeline);`n`t`tcomputePass.setBindGroup(0, combineBindGroup);`n`t`tcomputePass.dispatchWorkgroups(Math.max(1, Math.ceil(scaledScreenSize[0] / 32)), Math.max(1, scaledScreenSize[1]), 1);"
        }
    }

    return [System.Text.Encoding]::UTF8.GetBytes($text)
}

$files = Get-ChildItem -Path $vendorFull -Recurse -File -Force | Where-Object {
    $rel = $_.FullName.Substring($vendorFull.Length).TrimStart('\', '/')
    -not ($rel -match '(^|[\\/])\.git([\\/]|$)')
} | Sort-Object FullName

$sha = [System.Security.Cryptography.SHA256]::Create()
$manifestBuilder = [System.Text.StringBuilder]::new()
[void]$manifestBuilder.AppendLine($PatchRevision)
# Fold this script's own content into the stamp so editing any patch invalidates a cached bundle even if
# PATCH_REV is not bumped.
$scriptSelfHash = [System.BitConverter]::ToString($sha.ComputeHash([System.IO.File]::ReadAllBytes($PSCommandPath))).Replace("-", "").ToLowerInvariant()
[void]$manifestBuilder.AppendLine("PACKER_SHA256=$scriptSelfHash")
foreach ($f in $files) {
    $rel = $f.FullName.Substring($vendorFull.Length).TrimStart('\', '/').Replace('\', '/')
    [void]$manifestBuilder.AppendLine("$rel|$($f.Length)|$($f.LastWriteTimeUtc.Ticks)")
}
$noticesItem = Get-Item $noticesFull
[void]$manifestBuilder.AppendLine("THIRD_PARTY_NOTICES.md|$($noticesItem.Length)|$($noticesItem.LastWriteTimeUtc.Ticks)")
$mcAudioItem = Get-Item $mcAudioJsFull
[void]$manifestBuilder.AppendLine("js/mcAudio.js|$($mcAudioItem.Length)|$($mcAudioItem.LastWriteTimeUtc.Ticks)")
foreach ($af in $cc0Files) {
    [void]$manifestBuilder.AppendLine("audio/$($af.Name)|$($af.Length)|$($af.LastWriteTimeUtc.Ticks)")
}
$manifestBytes = [System.Text.Encoding]::UTF8.GetBytes($manifestBuilder.ToString())
$manifestHash = [System.BitConverter]::ToString($sha.ComputeHash($manifestBytes)).Replace("-", "").ToLowerInvariant()
function Get-FileSha256 {
    param([string]$Path)
    $hasher = [System.Security.Cryptography.SHA256]::Create()
    try {
        $fs = [System.IO.File]::OpenRead($Path)
        try {
            return [System.BitConverter]::ToString($hasher.ComputeHash($fs)).Replace("-", "").ToLowerInvariant()
        }
        finally {
            $fs.Dispose()
        }
    }
    finally {
        $hasher.Dispose()
    }
}

$stampFile = "$OutputZip.stamp"
$bundleHashFile = Join-Path (Split-Path -Parent $OutputZip) "EngineBundle.sha256"

if ((Test-Path $OutputZip) -and (Test-Path $stampFile)) {
    $existingStamp = (Get-Content $stampFile -Raw -ErrorAction Ignore).Trim()
    if ($existingStamp -eq $manifestHash) {
        if (-not (Test-Path $bundleHashFile)) {
            Set-Content -Path $bundleHashFile -Value (Get-FileSha256 $OutputZip) -NoNewline -Encoding ascii
        }
        Write-Host "EngineBundle.zip is up-to-date ($($files.Count + 2 + $cc0Files.Count) entries, $PatchRevision)."
        exit 0
    }
}

$tempZip = "$OutputZip.tmp"
if (Test-Path $tempZip) { Remove-Item $tempZip -Force }

$zip = [System.IO.Compression.ZipFile]::Open($tempZip, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($f in $files) {
        $rel = $f.FullName.Substring($vendorFull.Length).TrimStart('\', '/').Replace('\', '/')
        $patchedBytes = Get-PatchedBytes -FullPath $f.FullName -RelPath $rel
        if ($null -ne $patchedBytes) {
            $entry = $zip.CreateEntry($rel, [System.IO.Compression.CompressionLevel]::Optimal)
            $stream = $entry.Open()
            try {
                $stream.Write($patchedBytes, 0, $patchedBytes.Length)
            }
            finally {
                $stream.Dispose()
            }
        }
        else {
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $zip,
                $f.FullName,
                $rel,
                [System.IO.Compression.CompressionLevel]::Optimal
            ) | Out-Null
        }
    }

    [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
        $zip,
        $noticesFull,
        "THIRD_PARTY_NOTICES.md",
        [System.IO.Compression.CompressionLevel]::Optimal
    ) | Out-Null

    [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
        $zip,
        $mcAudioJsFull,
        "js/mcAudio.js",
        [System.IO.Compression.CompressionLevel]::Optimal
    ) | Out-Null

    foreach ($af in $cc0Files) {
        # Ogg Vorbis files are already entropy-coded; NoCompression avoids wasted deflate passes
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
            $zip,
            $af.FullName,
            "audio/$($af.Name)",
            [System.IO.Compression.CompressionLevel]::NoCompression
        ) | Out-Null
    }
}
finally {
    $zip.Dispose()
    $sha.Dispose()
}

if (Test-Path $OutputZip) { Remove-Item $OutputZip -Force }
Move-Item -Path $tempZip -Destination $OutputZip -Force
Set-Content -Path $stampFile -Value $manifestHash -NoNewline -Encoding ascii
Set-Content -Path $bundleHashFile -Value (Get-FileSha256 $OutputZip) -NoNewline -Encoding ascii
Write-Host "Packed EngineBundle.zip ($($files.Count + 2 + $cc0Files.Count) entries, $PatchRevision) -> $OutputZip"
