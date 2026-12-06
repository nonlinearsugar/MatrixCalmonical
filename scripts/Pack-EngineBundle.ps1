param(
    [Parameter(Mandatory = $true)]
    [string]$VendorDir,

    [Parameter(Mandatory = $true)]
    [string]$NoticesPath,

    [Parameter(Mandatory = $true)]
    [string]$OutputZip
)

$ErrorActionPreference = "Stop"

$PatchRevision = "PATCH_REV=8"

$vendorFull = (Resolve-Path $VendorDir).Path
$noticesFull = (Resolve-Path $NoticesPath).Path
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
        "shaders/glsl/rainPass.raindrop.frag.glsl",
        "shaders/glsl/rainPass.effect.frag.glsl",
        "shaders/glsl/rainPass.frag.glsl",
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
                "`trippleSpeed: 0.2, // The rate at which the ripple effect progresses`n`trippleIntensity: 0.28, // Peak additive intensity of organic ripple waves`n`tnumColumns: 80, // The maximum dimension of the glyph grid`n`tdensity: 1, // In volumetric mode, the number of actual columns compared to the grid`n`trainDensity: 1.0, // 2D raindrop sparsity / duty cycle"

            $text = Apply-ExactPatch $text $RelPath `
                "`tditherMagnitude: {`n`t`tkey: `"ditherMagnitude`",`n`t`tparser: (s) => nullNaN(range(parseFloat(s), 0, 1)),`n`t}," `
                "`tditherMagnitude: {`n`t`tkey: `"ditherMagnitude`",`n`t`tparser: (s) => nullNaN(range(parseFloat(s), 0, 1)),`n`t},`n`trainDensity: {`n`t`tkey: `"rainDensity`",`n`t`tparser: (s) => nullNaN(range(parseFloat(s), 0.1, 2.5)),`n`t},`n`trippleSpeed: {`n`t`tkey: `"rippleSpeed`",`n`t`tparser: (s) => nullNaN(range(parseFloat(s), 0.0, 2.0)),`n`t},`n`trippleIntensity: {`n`t`tkey: `"rippleIntensity`",`n`t`tparser: (s) => nullNaN(range(parseFloat(s), 0.0, 1.0)),`n`t},`n`trippleThickness: {`n`t`tkey: `"rippleThickness`",`n`t`tparser: (s) => nullNaN(range(parseFloat(s), 0.05, 1.5)),`n`t},"
        }
        "js/regl/rainPass.js" {
            $text = Apply-ExactPatch $text $RelPath `
                "...extractEntries(config, [`"brightnessDecay`", `"fallSpeed`", `"raindropLength`", `"loops`", `"skipIntro`"])," `
                "...extractEntries(config, [`"brightnessDecay`", `"fallSpeed`", `"raindropLength`", `"rainDensity`", `"loops`", `"skipIntro`"]),"

            $text = Apply-ExactPatch $text $RelPath `
                "...extractEntries(config, [`"hasThunder`", `"rippleScale`", `"rippleSpeed`", `"rippleThickness`", `"loops`"])," `
                "...extractEntries(config, [`"hasThunder`", `"rippleScale`", `"rippleSpeed`", `"rippleThickness`", `"rippleIntensity`", `"loops`"]),"
        }
        "shaders/glsl/rainPass.raindrop.frag.glsl" {
            $text = Apply-ExactPatch $text $RelPath `
                "uniform float raindropLength;" `
                "uniform float raindropLength;`nuniform float rainDensity;"

            $text = Apply-ExactPatch $text $RelPath `
                "`treturn 1.0 - fract(rainTime);" `
                "`tfloat d = max(rainDensity, 0.1);`n`tif (d < 0.999) {`n`t`tfloat cycle = fract(rainTime * d);`n`t`tif (cycle > d) {`n`t`t`treturn 0.0;`n`t`t}`n`t`treturn 1.0 - (cycle / d);`n`t}`n`treturn 1.0 - fract(rainTime * d);"
        }
        "shaders/glsl/rainPass.effect.frag.glsl" {
            $text = Apply-ExactPatch $text $RelPath `
                "uniform float rippleScale, rippleSpeed, rippleThickness;" `
                "uniform float rippleScale, rippleSpeed, rippleThickness, rippleIntensity;"

            $text = Apply-ExactPatch $text $RelPath `
                "`tif (rippleValue > 0. && rippleValue < rippleThickness) {`n`t`treturn 0.75;`n`t}" `
                "`tif (rippleValue > 0. && rippleValue < rippleThickness) {`n`t`tfloat phase = rippleValue / max(rippleThickness, 0.001);`n`t`tfloat envelope = sin(phase * 3.14159265359);`n`t`tenvelope = envelope * envelope;`n`t`tfloat distFade = 1.0 / (1.0 + rippleDistance * 0.45);`n`t`treturn rippleIntensity * envelope * distFade;`n`t}"
        }
        "shaders/glsl/rainPass.frag.glsl" {
            $text = Apply-ExactPatch $text $RelPath `
                "`t`tfloat radius = length(uv);`n`t`tfloat angle = atan(uv.y, uv.x) / (2. * PI) + 0.5;" `
                "`t`tfloat radius = max(length(uv), 1e-4);`n`t`tfloat angle = atan(uv.y, abs(uv.x) < 1e-6 ? 1e-6 : uv.x) / (2. * PI) + 0.5;"

            $text = Apply-ExactPatch $text $RelPath `
                "`t`tvec2 screenTexSize = vec2(1.0) / fwidth(uv);" `
                "`t`tvec2 screenTexSize = vec2(1.0) / max(fwidth(uv), vec2(1e-4));"
        }
        "shaders/wgsl/rainPass.wgsl" {
            $text = Apply-ExactPatch $text $RelPath `
                "`traindropLength : f32,`n`trippleScale : f32,`n`trippleSpeed : f32,`n`trippleThickness : f32,`n`trippleType : i32," `
                "`traindropLength : f32,`n`trainDensity : f32,`n`trippleScale : f32,`n`trippleSpeed : f32,`n`trippleThickness : f32,`n`trippleIntensity : f32,`n`trippleType : i32,"

            $text = Apply-ExactPatch $text $RelPath `
                "`treturn 1.0 - fract(rainTime);" `
                "`tvar d = max(config.rainDensity, 0.1);`n`tif (d < 0.999) {`n`t`tvar cycle = fract(rainTime * d);`n`t`tif (cycle > d) {`n`t`t`treturn 0.0;`n`t`t}`n`t`treturn 1.0 - (cycle / d);`n`t}`n`treturn 1.0 - fract(rainTime * d);"

            $text = Apply-ExactPatch $text $RelPath `
                "`tif (rippleValue > 0.0 && rippleValue < config.rippleThickness) {`n`t`treturn 0.75;`n`t}" `
                "`tif (rippleValue > 0.0 && rippleValue < config.rippleThickness) {`n`t`tvar phase = rippleValue / max(config.rippleThickness, 0.001);`n`t`tvar envelope = sin(phase * PI);`n`t`tenvelope = envelope * envelope;`n`t`tvar distFade = 1.0 / (1.0 + rippleDistance * 0.45);`n`t`treturn config.rippleIntensity * envelope * distFade;`n`t}"

            $text = Apply-ExactPatch $text $RelPath `
                "`t`tvar radius = length(uv);`n`t`tvar angle = atan2(uv.y, uv.x) / (2.0 * PI) + 0.5;" `
                "`t`tvar radius = max(length(uv), 1e-4);`n`t`tvar safeX = select(uv.x, 1e-6, abs(uv.x) < 1e-6);`n`t`tvar angle = atan2(uv.y, safeX) / (2.0 * PI) + 0.5;"

            $text = Apply-ExactPatch $text $RelPath `
                "`t`tvar screenTexSize = vec2<f32>(1.0) / fwidth(uv);" `
                "`t`tvar screenTexSize = vec2<f32>(1.0) / max(fwidth(uv), vec2<f32>(1e-4));"
        }
        "index.html" {
            $text = Apply-ExactPatch $text $RelPath `
                "`t`t -->`n`t`t<script type=`"module`" src=`"js/main.js`"></script>`n`t</body>" `
                "`t`t -->`n`t`t<script defer src=`"lib/regl.min.js`"></script>`n`t`t<script defer src=`"lib/gl-matrix.js`"></script>`n`t`t<script type=`"module`" src=`"js/main.js`"></script>`n`t</body>"
        }
        "js/main.js" {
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
                "`t`tuniforms: {`n`t`t`t...uniforms,`n`t`t`ttime: regl.context(`"time`"),`n`t`t`ttick: () => (window.__mcPipelineTick ?? 0),`n`t`t},"

            $text = Apply-ExactPatch $text $RelPath `
                "const makePass = (outputs, ready, setSize, execute) => ({`n`toutputs: outputs ?? {},`n`tready: ready ?? Promise.resolve(),`n`tsetSize: setSize ?? (() => {}),`n`texecute: execute ?? (() => {}),`n});`n`nconst makePipeline = (context, steps) =>`n`tsteps.filter((f) => f != null).reduce((pipeline, f, i) => [...pipeline, f(context, i == 0 ? null : pipeline[i - 1].outputs)], []);`n`nexport { makePassTexture, makePassFBO, makeDoubleBuffer, loadImage, loadText, makeFullScreenQuad, make1DTexture, makePass, makePipeline };" `
                "const makePass = (outputs, ready, setSize, execute, destroy) => ({`n`toutputs: outputs ?? {},`n`tready: ready ?? Promise.resolve(),`n`tsetSize: setSize ?? (() => {}),`n`texecute: execute ?? (() => {}),`n`tdestroy: destroy ?? (() => {}),`n});`n`nconst makePipeline = (context, steps) =>`n`tsteps.filter((f) => f != null).reduce((pipeline, f, i) => [...pipeline, f(context, i == 0 ? null : pipeline[i - 1].outputs)], []);`n`nconst preloadAssets = async (regl) => {`n`tconst glslUrls = [`n`t`t`"shaders/glsl/rainPass.intro.frag.glsl`",`n`t`t`"shaders/glsl/rainPass.raindrop.frag.glsl`",`n`t`t`"shaders/glsl/rainPass.symbol.frag.glsl`",`n`t`t`"shaders/glsl/rainPass.effect.frag.glsl`",`n`t`t`"shaders/glsl/rainPass.vert.glsl`",`n`t`t`"shaders/glsl/rainPass.frag.glsl`",`n`t`t`"shaders/glsl/bloomPass.highPass.frag.glsl`",`n`t`t`"shaders/glsl/bloomPass.blur.frag.glsl`",`n`t`t`"shaders/glsl/bloomPass.combine.frag.glsl`",`n`t`t`"shaders/glsl/palettePass.frag.glsl`",`n`t];`n`tconst fontUrls = [`n`t`t`"assets/matrixcode_msdf.png`",`n`t`t`"assets/megacity_msdf.png`",`n`t`t`"assets/resurrections_msdf.png`",`n`t`t`"assets/resurrections_glint_msdf.png`",`n`t`t`"assets/gothic_msdf.png`",`n`t`t`"assets/coptic_msdf.png`",`n`t`t`"assets/neomatrixology_msdf.png`",`n`t`t`"assets/huberfish_a_msdf.png`",`n`t`t`"assets/huberfish_d_msdf.png`",`n`t];`n`tconst webgpuUrls = [`n`t`t`"js/webgpu/main.js`",`n`t`t`"shaders/wgsl/rainPass.wgsl`",`n`t`t`"shaders/wgsl/bloomPass.wgsl`",`n`t`t`"shaders/wgsl/palettePass.wgsl`",`n`t`t`"shaders/wgsl/endPass.wgsl`",`n`t`t`"shaders/wgsl/mirrorPass.wgsl`",`n`t];`n`tawait Promise.allSettled([`n`t`t...glslUrls.map((u) => loadText(u).loaded),`n`t`t...fontUrls.map((u) => loadImage(regl, u, false).loaded),`n`t`t...webgpuUrls.map((u) => fetch(u, { cache: `"force-cache`" }).catch(() => {})),`n`t]);`n};`nwindow.__mcPreloadAssets = preloadAssets;`n`nexport { makePassTexture, makePassFBO, makeDoubleBuffer, loadImage, loadText, makeFullScreenQuad, make1DTexture, makePass, makePipeline, preloadAssets };"
        }
        "js/regl/main.js" {
            $text = Apply-ExactPatch $text $RelPath `
                "import { makeFullScreenQuad, makePipeline } from `"./utils.js`";" `
                "import { makeFullScreenQuad, makePipeline, preloadAssets } from `"./utils.js`";"

            $text = Apply-ExactPatch $text $RelPath `
                "export default async (canvas, config) => {`n`tawait Promise.all([loadJS(`"lib/regl.min.js`"), loadJS(`"lib/gl-matrix.js`")]);`n`n`tconst resize = () => {`n`t`tconst devicePixelRatio = window.devicePixelRatio ?? 1;`n`t`tcanvas.width = Math.ceil(canvas.clientWidth * devicePixelRatio * config.resolution);`n`t`tcanvas.height = Math.ceil(canvas.clientHeight * devicePixelRatio * config.resolution);`n`t};" `
                "export default async (canvas, config) => {`n`tawait Promise.all([`n`t`twindow.createREGL ? Promise.resolve() : loadJS(`"lib/regl.min.js`"),`n`t`twindow.glMatrix ? Promise.resolve() : loadJS(`"lib/gl-matrix.js`"),`n`t]);`n`n`tlet activeConfig = config;`n`tconst resize = () => {`n`t`tconst devicePixelRatio = window.devicePixelRatio ?? 1;`n`t`tcanvas.width = Math.ceil(canvas.clientWidth * devicePixelRatio * activeConfig.resolution);`n`t`tcanvas.height = Math.ceil(canvas.clientHeight * devicePixelRatio * activeConfig.resolution);`n`t};"

            $text = Apply-ExactPatch $text $RelPath `
                "`t// All this takes place in a full screen quad.`n`tconst fullScreenQuad = makeFullScreenQuad(regl);`n`tconst effectName = config.effect in effects ? config.effect : `"palette`";`n`tconst context = { regl, config, lkg, cameraTex, cameraAspectRatio };`n`tconst pipeline = makePipeline(context, [makeRain, makeBloomPass, effects[effectName], makeQuiltPass]);`n`tconst screenUniforms = { tex: pipeline[pipeline.length - 1].outputs.primary };`n`tconst drawToScreen = regl({ uniforms: screenUniforms });`n`tawait Promise.all(pipeline.map((step) => step.ready));`n`n`tconst targetFrameTimeMilliseconds = 1000 / config.fps;`n`tlet last = NaN;`n`n`tconst tick = regl.frame(({ viewportWidth, viewportHeight }) => {`n`t`tif (config.once) {`n`t`t`ttick.cancel();`n`t`t}`n`n`t`tconst now = regl.now() * 1000;`n`n`t`tif (isNaN(last)) {`n`t`t`tlast = now;`n`t`t}`n`n`t`tconst shouldRender = config.fps >= 60 || now - last >= targetFrameTimeMilliseconds || config.once == true;`n`n`t`tif (shouldRender) {`n`t`t`twhile (now - targetFrameTimeMilliseconds > last) {`n`t`t`t`tlast += targetFrameTimeMilliseconds;`n`t`t`t}`n`t`t}`n`n`t`tif (config.useCamera) {`n`t`t`tcameraTex(cameraCanvas);`n`t`t}`n`t`tif (dimensions.width !== viewportWidth || dimensions.height !== viewportHeight) {`n`t`t`tdimensions.width = viewportWidth;`n`t`t`tdimensions.height = viewportHeight;`n`t`t`tfor (const step of pipeline) {`n`t`t`t`tstep.setSize(viewportWidth, viewportHeight);`n`t`t`t}`n`t`t}`n`t`tfullScreenQuad(() => {`n`t`t`tfor (const step of pipeline) {`n`t`t`t`tstep.execute(shouldRender);`n`t`t`t}`n`t`t`tdrawToScreen();`n`t`t});`n`t});" `
                "`t// All this takes place in a full screen quad.`n`tconst fullScreenQuad = makeFullScreenQuad(regl);`n`tlet activePipeline = null;`n`tconst drawToScreen = regl({ uniforms: { tex: () => activePipeline[activePipeline.length - 1].outputs.primary } });`n`tlet activeTick = null;`n`tlet isPaused = !!activeConfig.paused;`n`tlet last = NaN;`n`tlet swapSeq = 0;`n`tlet pendingSample = false;`n`tlet pendingPng = false;`n`twindow.__mcPipelineTick = 0;`n`twindow.__mcLastFrameSample = null;`n`twindow.__mcLastPng = null;`n`twindow.__mcRequestFrameSample = () => { window.__mcLastFrameSample = null; pendingSample = true; };`n`twindow.__mcRequestPng = () => { window.__mcLastPng = null; pendingPng = true; };`n`n`tconst stopFrameLoop = () => {`n`t`tif (activeTick) {`n`t`t`ttry { activeTick.cancel(); } catch {}`n`t`t`tactiveTick = null;`n`t`t}`n`t};`n`n`tconst startFrameLoop = () => {`n`t`tif (activeTick || isPaused || !activePipeline || !drawToScreen) {`n`t`t`treturn;`n`t`t}`n`t`tlast = NaN;`n`t`tconst tickRef = regl.frame(({ viewportWidth, viewportHeight }) => {`n`t`t`tif (isPaused) {`n`t`t`t`treturn;`n`t`t`t}`n`t`t`tif (activeConfig.once) {`n`t`t`t`ttickRef.cancel();`n`t`t`t`tactiveTick = null;`n`t`t`t}`n`t`t`tconst targetFrameTimeMilliseconds = 1000 / Math.max(1, activeConfig.fps);`n`t`t`tconst now = regl.now() * 1000;`n`t`t`tif (isNaN(last)) {`n`t`t`t`tlast = now;`n`t`t`t}`n`t`t`tconst shouldRender = activeConfig.fps >= 60 || now - last >= targetFrameTimeMilliseconds || activeConfig.once == true;`n`t`t`tif (shouldRender) {`n`t`t`t`twhile (now - targetFrameTimeMilliseconds > last) {`n`t`t`t`t`tlast += targetFrameTimeMilliseconds;`n`t`t`t`t}`n`t`t`t}`n`t`t`tif (activeConfig.useCamera) {`n`t`t`t`tcameraTex(cameraCanvas);`n`t`t`t}`n`t`t`tif (dimensions.width !== viewportWidth || dimensions.height !== viewportHeight) {`n`t`t`t`tdimensions.width = viewportWidth;`n`t`t`t`tdimensions.height = viewportHeight;`n`t`t`t`tfor (const step of activePipeline) {`n`t`t`t`t`tstep.setSize(viewportWidth, viewportHeight);`n`t`t`t`t}`n`t`t`t}`n`t`t`tfullScreenQuad(() => {`n`t`t`t`tfor (const step of activePipeline) {`n`t`t`t`t`tstep.execute(shouldRender);`n`t`t`t`t}`n`t`t`t`tdrawToScreen();`n`t`t`t});`n`t`t`twindow.__mcPipelineTick = (window.__mcPipelineTick ?? 0) + 1;`n`t`t`tif (pendingSample && window.__mcPipelineTick >= 3) {`n`t`t`t`tpendingSample = false;`n`t`t`t`tconst rw = Math.min(384, viewportWidth | 0);`n`t`t`t`tconst rh = Math.min(384, viewportHeight | 0);`n`t`t`t`tif (rw > 0 && rh > 0) {`n`t`t`t`t`tconst rx = Math.max(0, Math.floor((viewportWidth - rw) / 2));`n`t`t`t`t`tconst ry = Math.max(0, Math.floor((viewportHeight - rh) / 2));`n`t`t`t`t`tconst px = regl.read({ x: rx, y: ry, width: rw, height: rh });`n`t`t`t`t`tlet nonBlackPixels = 0;`n`t`t`t`t`tlet maxChannel = 0;`n`t`t`t`t`tconst buckets = new Set();`n`t`t`t`t`tfor (let pi = 0; pi < px.length; pi += 8) {`n`t`t`t`t`t`tconst m = Math.max(px[pi], px[pi + 1], px[pi + 2]);`n`t`t`t`t`t`tif (m > 10) nonBlackPixels++;`n`t`t`t`t`t`tif (m > maxChannel) maxChannel = m;`n`t`t`t`t`t`tbuckets.add(m >> 4);`n`t`t`t`t`t}`n`t`t`t`t`twindow.__mcLastFrameSample = { width: rw, height: rh, nonBlackPixels, distinctLumBuckets: buckets.size, maxChannel, pipelineTick: window.__mcPipelineTick };`n`t`t`t`t}`n`t`t`t}`n`t`t`tif (pendingPng && window.__mcPipelineTick >= 28) {`n`t`t`t`tpendingPng = false;`n`t`t`t`twindow.__mcLastPng = canvas.toDataURL(`"image/png`");`n`t`t`t}`n`t`t});`n`t`tactiveTick = tickRef;`n`t};`n`n`tconst mountPipeline = async (nextConfig) => {`n`t`tconst mySeq = ++swapSeq;`n`t`tstopFrameLoop();`n`t`tif (activePipeline) {`n`t`t`tfor (const step of activePipeline) {`n`t`t`t`ttry { step.destroy(); } catch {}`n`t`t`t}`n`t`t`tactivePipeline = null;`n`t`t}`n`t`twindow.__mcPipelineTick = 0;`n`t`twindow.__mcLastFrameSample = null;`n`t`twindow.__mcLastPng = null;`n`t`tactiveConfig = nextConfig;`n`t`twindow.__mcConfig = nextConfig;`n`t`tresize();`n`t`tdimensions.width = 0;`n`t`tdimensions.height = 0;`n`n`t`tconst effectName = activeConfig.effect in effects ? activeConfig.effect : `"palette`";`n`t`tconst context = { regl, config: activeConfig, lkg, cameraTex, cameraAspectRatio };`n`t`tconst pipeline = makePipeline(context, [makeRain, makeBloomPass, effects[effectName], makeQuiltPass]);`n`t`tawait Promise.all(pipeline.map((step) => step.ready));`n`t`tif (mySeq !== swapSeq) {`n`t`t`tfor (const step of pipeline) {`n`t`t`t`ttry { step.destroy(); } catch {}`n`t`t`t}`n`t`t`treturn;`n`t`t}`n`t`tactivePipeline = pipeline;`n`t`tif (!isPaused) {`n`t`t`tstartFrameLoop();`n`t`t}`n`t};`n`n`twindow.__mcUpdateLive = (patch) => {`n`t`tif (patch && typeof patch === `"object`") {`n`t`t`tObject.assign(activeConfig, patch);`n`t`t}`n`t};`n`twindow.__mcUpdatePaletteFromQuery = (qs) => {`n`t`tif (!window.__mcMakeConfig || !window.__mcUpdatePalette) {`n`t`t`treturn false;`n`t`t}`n`t`tconst next = window.__mcMakeConfig(Object.fromEntries(new URLSearchParams(qs).entries()));`n`t`twindow.__mcUpdatePalette(next);`n`t`treturn true;`n`t};`n`twindow.__mcSetPaused = (p) => {`n`t`tisPaused = !!p;`n`t`tif (window.__mcNotifyPaused) window.__mcNotifyPaused(isPaused);`n`t`tif (isPaused) {`n`t`t`tstopFrameLoop();`n`t`t} else {`n`t`t`tresize();`n`t`t`tdimensions.width = 0;`n`t`t`tdimensions.height = 0;`n`t`t`tstartFrameLoop();`n`t`t}`n`t};`n`twindow.__mcHotSwapDoneId = 0;`n`tlet hotSwapId = 0;`n`twindow.__mcHotSwap = async (qs) => {`n`t`tif (!window.__mcMakeConfig) {`n`t`t`treturn false;`n`t`t}`n`t`tconst myId = ++hotSwapId;`n`t`tconst params = Object.fromEntries(new URLSearchParams(qs).entries());`n`t`tconst next = window.__mcMakeConfig(params);`n`t`tif (!(`"paused`" in params)) {`n`t`t`tnext.paused = isPaused;`n`t`t} else {`n`t`t`tisPaused = !!next.paused;`n`t`t`tif (window.__mcNotifyPaused) window.__mcNotifyPaused(isPaused);`n`t`t}`n`t`tawait mountPipeline(next);`n`t`tif (myId === hotSwapId) {`n`t`t`twindow.__mcHotSwapDoneId = myId;`n`t`t}`n`t`treturn true;`n`t};`n`twindow.__mcBeginHotSwap = (qs) => {`n`t`tif (!window.__mcMakeConfig) {`n`t`t`treturn 0;`n`t`t}`n`t`tconst expectedId = hotSwapId + 1;`n`t`twindow.__mcHotSwap(qs);`n`t`treturn expectedId;`n`t};`n`n`tawait mountPipeline(activeConfig);`n`n`tif (activeConfig.preload) {`n`t`tsetTimeout(async () => {`n`t`t`tawait preloadAssets(regl);`n`t`t`twindow.__mcPreloadDone = true;`n`t`t`ttry { window.chrome?.webview?.postMessage({ type: `"preloadComplete`" }); } catch {}`n`t`t}, 150);`n`t}"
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
                "`tconst symbolUniforms = {`n`t`t...commonUniforms,`n`t`tcycleSpeed: () => config.cycleSpeed,`n`t`tcycleFrameSkip: () => config.cycleFrameSkip,`n`t`tloops: config.loops,`n`t};"

            $text = Apply-ExactPatch $text $RelPath `
                "`tconst effectUniforms = {`n`t`t...commonUniforms,`n`t`t...extractEntries(config, [`"hasThunder`", `"rippleScale`", `"rippleSpeed`", `"rippleThickness`", `"rippleIntensity`", `"loops`"]),`n`t`trippleType,`n`t};" `
                "`tconst effectUniforms = {`n`t`t...commonUniforms,`n`t`thasThunder: () => config.hasThunder,`n`t`trippleScale: () => config.rippleScale,`n`t`trippleSpeed: () => config.rippleSpeed,`n`t`trippleThickness: () => config.rippleThickness,`n`t`trippleIntensity: () => config.rippleIntensity,`n`t`tloops: config.loops,`n`t`trippleType,`n`t};"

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
                "`tif (!enabled) {`n`t`treturn makePass({`n`t`t`tprimary: inputs.primary,`n`t`t`tbloom: makePassFBO(regl),`n`t`t});`n`t}" `
                "`tif (!enabled) {`n`t`tconst emptyBloom = makePassFBO(regl);`n`t`treturn makePass({`n`t`t`tprimary: inputs.primary,`n`t`t`tbloom: emptyBloom,`n`t`t}, undefined, undefined, undefined, () => { try { emptyBloom.destroy(); } catch {} });`n`t}"

            $text = Apply-ExactPatch $text $RelPath `
                "`t`tuniforms: {`n`t`t`tbloomStrength,`n`t`t`t...Object.fromEntries" `
                "`t`tuniforms: {`n`t`t`tbloomStrength: () => config.bloomStrength,`n`t`t`t...Object.fromEntries"

            $text = Apply-ExactPatch $text $RelPath `
                "`t`tPromise.all([highPassFrag.loaded, blurFrag.loaded])," `
                "`t`tPromise.all([highPassFrag.loaded, blurFrag.loaded, combineFrag.loaded]),"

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
                "`tconst renderLoop = (now) => {`n`t`tif (isNaN(start)) {" `
                "`tlet isPaused = !!config.paused;`n`tlet rafHandle = 0;`n`tconst scheduleLoop = () => {`n`t`tif (isPaused || rafHandle) return;`n`t`trafHandle = requestAnimationFrame((t) => {`n`t`t`trafHandle = 0;`n`t`t`trenderLoop(t);`n`t`t});`n`t};`n`twindow.__mcSetPaused = (p) => {`n`t`tconst next = !!p;`n`t`tif (next === isPaused) return;`n`t`tisPaused = next;`n`t`tif (window.__mcNotifyPaused) window.__mcNotifyPaused(isPaused);`n`t`tif (isPaused) {`n`t`t`tif (rafHandle) {`n`t`t`t`tcancelAnimationFrame(rafHandle);`n`t`t`t`trafHandle = 0;`n`t`t`t}`n`t`t} else {`n`t`t`tscheduleLoop();`n`t`t}`n`t};`n`n`tconst renderLoop = (now) => {`n`t`tif (isPaused) {`n`t`t`treturn;`n`t`t}`n`t`tif (isNaN(start)) {"

            $text = Apply-ExactPatch $text $RelPath `
                "`trequestAnimationFrame(renderLoop);" `
                "`tscheduleLoop();"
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
        Write-Host "EngineBundle.zip is up-to-date ($($files.Count + 1) entries, $PatchRevision)."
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
}
finally {
    $zip.Dispose()
    $sha.Dispose()
}

if (Test-Path $OutputZip) { Remove-Item $OutputZip -Force }
Move-Item -Path $tempZip -Destination $OutputZip -Force
Set-Content -Path $stampFile -Value $manifestHash -NoNewline -Encoding ascii
Set-Content -Path $bundleHashFile -Value (Get-FileSha256 $OutputZip) -NoNewline -Encoding ascii
Write-Host "Packed EngineBundle.zip ($($files.Count + 1) entries, $PatchRevision) -> $OutputZip"
