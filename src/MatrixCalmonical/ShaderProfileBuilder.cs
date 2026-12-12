using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace MatrixCalmonical;

public enum ProtectionMode
{
    LcdCanonical,
    Oled2dLissajousOrbit,
    Oled3dVolumetricDrift
}

public enum EffectivePowerProfile
{
    HighPerf,
    LowPower
}

public sealed record RenderProfile(
    DisplayDescriptor Display,
    EffectivePowerProfile PowerProfile,
    ProtectionMode ProtectionMode,
    string Renderer,
    bool Volumetric,
    double SymbolSizeDip,
    int EffectiveColumns,
    double AnimationSpeed,
    double TargetFps,
    double ResolutionScale,
    double DitherMagnitude,
    double BloomSize,
    double BloomStrength,
    double BrightnessGain,
    double MasterOpacity,
    int OrbitXPx,
    int OrbitYPx,
    int OrbitPeriodSec,
    double DriftPercent,
    int DriftPeriodSec,
    string EngineUrl,
    string QueryString,
    string StructuralKey,
    string PipelineKey,
    string ColorKey,
    string LiveUniformsJson,
    string LiveProtectionJson);

public static class ShaderProfileBuilder
{
    public const string VirtualHostName = "matrix.app.example";

    public static EffectivePowerProfile ResolvePowerProfile(SaverConfig config) =>
        ResolvePowerProfile(config, null);

    internal static EffectivePowerProfile ResolvePowerProfile(SaverConfig config, bool? onBatteryOverride = null)
    {
        return config.PowerMode switch
        {
            PowerProfileMode.Performance => EffectivePowerProfile.HighPerf,
            PowerProfileMode.Efficiency => EffectivePowerProfile.LowPower,
            _ => (onBatteryOverride ?? DetectIsOnBattery())
                ? EffectivePowerProfile.LowPower
                : EffectivePowerProfile.HighPerf
        };
    }

    internal static bool DetectIsOnBattery()
    {
#if WINDOWS
        try
        {
            return System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus ==
                   System.Windows.Forms.PowerLineStatus.Offline;
        }
        catch
        {
            return false;
        }
#else
        try
        {
            if (OperatingSystem.IsLinux() && Directory.Exists("/sys/class/power_supply"))
            {
                bool sawBatteryDischarging = false;
                foreach (string dir in Directory.EnumerateDirectories("/sys/class/power_supply"))
                {
                    string typeFile = Path.Combine(dir, "type");
                    if (!File.Exists(typeFile)) continue;
                    string kind = File.ReadAllText(typeFile).Trim();
                    if (kind.Equals("Mains", StringComparison.OrdinalIgnoreCase))
                    {
                        string onlineFile = Path.Combine(dir, "online");
                        if (File.Exists(onlineFile) && File.ReadAllText(onlineFile).Trim() == "1")
                        {
                            return false;
                        }
                    }
                    else if (kind.Equals("Battery", StringComparison.OrdinalIgnoreCase))
                    {
                        string statusFile = Path.Combine(dir, "status");
                        if (File.Exists(statusFile) &&
                            File.ReadAllText(statusFile).Trim().Equals("Discharging", StringComparison.OrdinalIgnoreCase))
                        {
                            sawBatteryDischarging = true;
                        }
                    }
                }
                return sawBatteryDischarging;
            }

            if (OperatingSystem.IsMacOS())
            {
                var psi = new ProcessStartInfo("pmset", "-g batt")
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var p = Process.Start(psi);
                if (p is not null)
                {
                    string output = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(500);
                    return output.Contains("Battery Power", StringComparison.OrdinalIgnoreCase);
                }
            }
        }
        catch { }
        return false;
#endif
    }

    public static RenderProfile Build(
        SaverConfig config,
        DisplayDescriptor display,
        EffectivePowerProfile? forcedPower = null,
        string? rendererOverride = null,
        System.Drawing.Size? previewDipSize = null,
        bool preload = false,
        bool paused = false,
        string? engineBaseUrl = null)
    {
        config.Sanitize();
        var power = forcedPower ?? ResolvePowerProfile(config);
        string preset = config.Preset;
        var presetMeta = SaverConfig.GetPresetDefaults(preset, config.BehaviorMode);
        bool isOperator = string.Equals(preset, "operator", StringComparison.OrdinalIgnoreCase);
        bool isVolumetricPreset = presetMeta.Volumetric;
        bool isCanonicalMode = config.BehaviorMode == SaverBehaviorMode.Canonical;

        string renderer = !string.IsNullOrWhiteSpace(rendererOverride)
            ? rendererOverride
            : config.Renderer;

        double nativeHz = double.IsFinite(display.RefreshRateHz) && display.RefreshRateHz > 0.0
            ? Math.Clamp(display.RefreshRateHz, 30.0, 1000.0)
            : 60.0;
        double targetFps = power == EffectivePowerProfile.LowPower
            ? Math.Min(45.0, nativeHz)
            : nativeHz;

        double resolution = power == EffectivePowerProfile.LowPower ? 0.60 : 1.0;

        double bloomSize = config.BloomSize;
        double bloomStrength = config.BloomStrength;
        if (power == EffectivePowerProfile.LowPower)
        {
            bloomSize = Math.Min(bloomSize, 0.25);
            bloomStrength = Math.Min(bloomStrength, 0.35);
        }

        double dither = config.DitherMagnitude;
        bool volumetric = isVolumetricPreset;
        ProtectionMode protectionMode;
        double brightnessGain;
        int orbitX = 0;
        int orbitY = 0;
        int orbitPeriod = 180;
        double driftPct = 0.0;
        int driftPeriod = 240;

        if (display.PanelTech == PanelTech.LCD)
        {
            protectionMode = ProtectionMode.LcdCanonical;
            dither = isCanonicalMode ? Math.Max(dither, 0.05) : Math.Max(dither, 0.08);
            brightnessGain = 1.0;
        }
        else if (!isVolumetricPreset)
        {
            // OLED + all 2D presets: preserve canonical 2D geometry across mixed OLED/LCD setups and eliminate static
            // column wear via irrational 2D Lissajous pixel-orbit + bloom/luminance caps.
            protectionMode = ProtectionMode.Oled2dLissajousOrbit;
            volumetric = false;
            bloomStrength = Math.Min(bloomStrength, isOperator ? 0.22 : 0.30);
            brightnessGain = isOperator
                ? (display.HdrActive ? ComputeHdrBrightnessGain(75.0, display.SdrWhiteNits) : 0.52)
                : (display.HdrActive ? ComputeHdrBrightnessGain(100.0, display.SdrWhiteNits) : 0.68);
            orbitX = config.OledOrbitXPx;
            orbitY = config.OledOrbitYPx;
            orbitPeriod = config.OledOrbitPeriodSec;
        }
        else
        {
            // OLED + 3D volumetric presets (3d, trinity, morpheus, bugs): 3D volumetric drift + 100-nit HDR / 0.68 sRGB cap
            protectionMode = ProtectionMode.Oled3dVolumetricDrift;
            volumetric = true;
            bloomStrength = Math.Min(bloomStrength, 0.30);
            brightnessGain = display.HdrActive
                ? ComputeHdrBrightnessGain(100.0, display.SdrWhiteNits)
                : 0.68;
            driftPct = 2.4;
            driftPeriod = 240;
        }

        // Upstream js/config.js zeros bloomStrength when bloomSize <= 0
        if (bloomSize <= 0.0)
        {
            bloomStrength = 0.0;
        }

        var (effectiveColumns, effectiveDensity) = ComputeCalibratedGrid(
            config,
            display,
            volumetric,
            previewDipSize);

        string effectiveFont = ResolveEffectiveFont(config, preset);

        string url = BuildEngineUrl(
            config,
            preset,
            effectiveFont,
            renderer,
            volumetric,
            effectiveColumns,
            effectiveDensity,
            targetFps,
            resolution,
            dither,
            bloomSize,
            bloomStrength,
            preload,
            paused,
            engineBaseUrl);

        int qIdx = url.IndexOf('?');
        string queryString = qIdx >= 0 ? url[(qIdx + 1)..] : "";

        string pipelineKey = string.Join(
            "|",
            preset,
            effectiveFont,
            volumetric ? "1" : "0",
            effectiveColumns.ToString(CultureInfo.InvariantCulture),
            volumetric ? Fmt(effectiveDensity) : "1",
            Fmt(bloomSize),
            bloomSize > 0.0 ? "1" : "0",
            Fmt(resolution),
            Fmt(targetFps));

        string colorKey = string.Join(
            "|",
            config.UseCustomColor ? "1" : "0",
            Fmt(config.CustomHueDegrees),
            Fmt(config.CustomSaturation));

        string structuralKey = string.Join(
            "|",
            renderer,
            pipelineKey,
            colorKey,
            protectionMode.ToString());

        double rippleThickness = isCanonicalMode ? 0.20 : 0.38;
        double canonicalRipple = isCanonicalMode ? 1.0 : 0.0;

        string liveUniformsJson = JsonSerializer.Serialize(new
        {
            animationSpeed = config.AnimationSpeed,
            fallSpeed = config.FallSpeed,
            cycleSpeed = config.CycleSpeed,
            raindropLength = config.RaindropLength,
            rainDensity = volumetric ? 1.0 : config.Density,
            rippleSpeed = config.RippleSpeed,
            rippleIntensity = config.RippleIntensity,
            rippleThickness,
            canonicalRipple,
            slant = config.SlantDegrees * (Math.PI / 180.0),
            glyphFlip = config.GlyphFlip,
            forwardSpeed = config.ForwardSpeed,
            bloomStrength,
            ditherMagnitude = dither
        });

        string liveProtectionJson = JsonSerializer.Serialize(new
        {
            mode = protectionMode.ToString(),
            brightnessGain,
            opacity = config.MasterOpacity,
            orbitXPx = orbitX,
            orbitYPx = orbitY,
            orbitPeriodSec = orbitPeriod,
            driftPercent = driftPct,
            driftPeriodSec = driftPeriod
        });

        return new RenderProfile(
            display,
            power,
            protectionMode,
            renderer,
            volumetric,
            config.SymbolSizeDip,
            effectiveColumns,
            config.AnimationSpeed,
            targetFps,
            resolution,
            dither,
            bloomSize,
            bloomStrength,
            brightnessGain,
            config.MasterOpacity,
            orbitX,
            orbitY,
            orbitPeriod,
            driftPct,
            driftPeriod,
            url,
            queryString,
            structuralKey,
            pipelineKey,
            colorKey,
            liveUniformsJson,
            liveProtectionJson);
    }

    private static (int EffectiveColumns, double EffectiveDensity) ComputeCalibratedGrid(
        SaverConfig config,
        DisplayDescriptor display,
        bool volumetric,
        System.Drawing.Size? previewDipSize)
    {
        double dipW;
        double dipH;
        if (previewDipSize.HasValue)
        {
            dipW = Math.Max(160.0, previewDipSize.Value.Width);
            dipH = Math.Max(120.0, previewDipSize.Value.Height);
        }
        else
        {
            double scale = double.IsFinite(display.DpiScale) && display.DpiScale > 0.0
                ? Math.Clamp(display.DpiScale, 0.5, 8.0)
                : 1.0;
            double physW = display.PhysicalBounds.Width > 0 ? display.PhysicalBounds.Width : 1920.0;
            double physH = display.PhysicalBounds.Height > 0 ? display.PhysicalBounds.Height : 1080.0;
            dipW = Math.Max(160.0, physW / scale);
            dipH = Math.Max(120.0, physH / scale);
        }

        double symbolDip = double.IsFinite(config.SymbolSizeDip) ? Math.Clamp(config.SymbolSizeDip, 5.0, 64.0) : 9.0;
        double baseDensity = double.IsFinite(config.Density) ? Math.Clamp(config.Density, 0.25, 2.50) : 0.50;
        if (!volumetric)
        {
            // In 2D mode, Rezmason/matrix scales the square grid by max(viewportW, viewportH),
            // so physical glyph size is uniform when numColumns tracks max(dipW, dipH) / symbolDip.
            int cols2d = Math.Clamp((int)Math.Round(Math.Max(dipW, dipH) / symbolDip), 16, 768);
            return (cols2d, baseDensity);
        }

        // In 3D volumetric mode, perspective fovY=90° sizes glyphs by viewport height,
        // and rainPass allocates numColumns * floor(numColumns * density) quads (O(N^2)).
        int cols3d = Math.Clamp((int)Math.Round((dipH / symbolDip) * 1.15), 24, 260);
        double maxSafeDensity = 32000.0 / Math.Max(1.0, (double)cols3d * cols3d);
        double safeDensity = Math.Max(0.25, Math.Min(baseDensity, maxSafeDensity));
        return (cols3d, safeDensity);
    }

    public static double ComputeMaxAllowedBloom(DisplayDescriptor display, string preset)
    {
        if (display.PanelTech == PanelTech.LCD)
        {
            return 1.0;
        }
        bool isOperator = string.Equals(preset, "operator", StringComparison.OrdinalIgnoreCase);
        return isOperator ? 0.22 : 0.30;
    }

    public static double ComputeHdrBrightnessGain(double targetPeakNits, double sdrWhiteNits)
    {
        double safeTarget = double.IsFinite(targetPeakNits) && targetPeakNits > 0.0 ? targetPeakNits : 100.0;
        double safeWhite = double.IsFinite(sdrWhiteNits) ? Math.Max(80.0, sdrWhiteNits) : 80.0;
        double clampedRatio = Math.Clamp(safeTarget / safeWhite, 0.08, 1.0);
        return Math.Pow(clampedRatio, 1.0 / 2.2);
    }

    private static string ResolveEffectiveFont(SaverConfig config, string preset) =>
        !string.IsNullOrWhiteSpace(config.FontOverride)
            ? config.FontOverride
            : (string.Equals(preset, "resurrections", StringComparison.OrdinalIgnoreCase) ? "resurrections" : "");

    private static string BuildEngineUrl(
        SaverConfig config,
        string preset,
        string effectiveFont,
        string renderer,
        bool volumetric,
        int effectiveColumns,
        double effectiveDensity,
        double targetFps,
        double resolution,
        double dither,
        double bloomSize,
        double bloomStrength,
        bool preload,
        bool paused,
        string? engineBaseUrl)
    {
        bool isCanonicalMode = config.BehaviorMode == SaverBehaviorMode.Canonical;
        var query = new List<(string Key, string Value)>
        {
            ("version", preset),
            ("renderer", renderer),
            ("volumetric", volumetric ? "true" : "false"),
            ("numColumns", effectiveColumns.ToString(CultureInfo.InvariantCulture)),
            ("animationSpeed", Fmt(config.AnimationSpeed)),
            ("fallSpeed", Fmt(config.FallSpeed)),
            ("cycleSpeed", Fmt(config.CycleSpeed)),
            ("raindropLength", Fmt(config.RaindropLength)),
            ("rainDensity", volumetric ? "1" : Fmt(config.Density)),
            ("rippleSpeed", Fmt(config.RippleSpeed)),
            ("rippleIntensity", Fmt(config.RippleIntensity)),
            ("rippleThickness", isCanonicalMode ? "0.2" : "0.38"),
            ("canonicalRipple", isCanonicalMode ? "1" : "0"),
            ("bloomSize", Fmt(bloomSize)),
            ("bloomStrength", Fmt(bloomStrength)),
            ("ditherMagnitude", Fmt(dither)),
            ("slant", Fmt(config.SlantDegrees)),
            ("glyphFlip", config.GlyphFlip ? "true" : "false"),
            ("fps", Fmt(targetFps)),
            ("resolution", Fmt(resolution)),
            ("skipIntro", "true"),
            ("suppressWarnings", "true")
        };

        if (!string.IsNullOrWhiteSpace(effectiveFont))
        {
            query.Add(("font", effectiveFont));
        }

        if (volumetric)
        {
            query.Add(("density", Fmt(effectiveDensity)));
            query.Add(("forwardSpeed", Fmt(config.ForwardSpeed)));
        }

        if (config.UseCustomColor)
        {
            string h = Fmt(config.CustomHueDegrees / 360.0);
            string s = Fmt(config.CustomSaturation);
            string palette = $"{h},{s},0.0,0.0,{h},{s},0.2,0.2,{h},{s},0.7,0.7,{h},{s},0.85,0.95";
            string cursor = $"{h},{s},0.82";
            query.Add(("paletteHSL", palette));
            query.Add(("cursorHSL", cursor));
        }

        if (preload)
        {
            query.Add(("preload", "true"));
        }

        if (paused)
        {
            query.Add(("paused", "true"));
        }

        string baseEndpoint = string.IsNullOrWhiteSpace(engineBaseUrl)
            ? $"https://{VirtualHostName}/index.html"
            : engineBaseUrl.TrimEnd('?');
        var sb = new StringBuilder(baseEndpoint.Contains('?') ? $"{baseEndpoint}&" : $"{baseEndpoint}?");
        for (int i = 0; i < query.Count; i++)
        {
            if (i > 0)
            {
                sb.Append('&');
            }
            sb.Append(Uri.EscapeDataString(query[i].Key));
            sb.Append('=');
            sb.Append(Uri.EscapeDataString(query[i].Value));
        }
        return sb.ToString();
    }

    public static string BuildProtectionScript(RenderProfile profile, bool hideCursor)
    {
        string mode = profile.ProtectionMode.ToString();
        string gain = Fmt(profile.BrightnessGain);
        string opacity = Fmt(profile.MasterOpacity);
        string orbitX = profile.OrbitXPx.ToString(CultureInfo.InvariantCulture);
        string orbitY = profile.OrbitYPx.ToString(CultureInfo.InvariantCulture);
        string orbitPeriod = profile.OrbitPeriodSec.ToString(CultureInfo.InvariantCulture);
        string driftPct = Fmt(profile.DriftPercent);
        string driftPeriod = profile.DriftPeriodSec.ToString(CultureInfo.InvariantCulture);
        string cursorCss = hideCursor ? "cursor: none !important;" : "";
        string inputTrapJs = hideCursor ? """
  let startWall = performance.now();
  let anchorPos = null;
  const MEDIA_KEYS = new Set(['AudioVolumeUp','AudioVolumeDown','AudioVolumeMute','MediaTrackNext','MediaTrackPrevious','MediaPlayPause','MediaStop']);
  window.__mcResetInputGrace = () => { startWall = performance.now(); anchorPos = null; };
  window.addEventListener('keydown', (ev) => {
    if (window.__mcAllowMediaKeys && MEDIA_KEYS.has(ev.key)) return;
    if (ev.key === 'Escape' || (performance.now() - startWall) >= 1500) {
      post({ type: 'userInput' });
    }
  }, { capture: true, passive: true });
  window.addEventListener('mousedown', () => {
    if ((performance.now() - startWall) >= 1500) {
      post({ type: 'userInput' });
    }
  }, { capture: true, passive: true });
  window.addEventListener('wheel', () => {
    if ((performance.now() - startWall) >= 1500) {
      post({ type: 'userInput' });
    }
  }, { capture: true, passive: true });
  window.addEventListener('mousemove', (ev) => {
    if ((performance.now() - startWall) < 1500) return;
    if (!anchorPos) {
      anchorPos = { x: ev.screenX, y: ev.screenY };
      return;
    }
    const dx = ev.screenX - anchorPos.x;
    const dy = ev.screenY - anchorPos.y;
    if (Math.hypot(dx, dy) > 18.0) {
      post({ type: 'userInput' });
    }
  }, { capture: true, passive: true });
""" : "";

        return $$"""
(() => {
  if (window.__mcInstalled) return;
  window.__mcInstalled = true;
  window.__mcErrors = [];

  const post = (payload) => {
    try {
      if (window.chrome && window.chrome.webview) {
        window.chrome.webview.postMessage(payload);
      } else if (window.webkit && window.webkit.messageHandlers && window.webkit.messageHandlers.mc) {
        window.webkit.messageHandlers.mc.postMessage(JSON.stringify(payload));
      } else if (window.parent && window.parent !== window) {
        window.parent.postMessage({ __mcBridge: true, ...payload }, '*');
      }
      if (typeof window.__mcLoopbackEventUrl === 'string' && window.__mcLoopbackEventUrl.length > 0) {
        fetch(window.__mcLoopbackEventUrl, {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify(payload),
          keepalive: true,
        }).catch(() => {});
      }
    } catch {}
  };

{{inputTrapJs}}

  window.addEventListener('error', (ev) => {
    const msg = ev && ev.message ? String(ev.message) : 'window.error';
    window.__mcErrors.push(msg);
    post({ type: 'jsError', message: msg });
  });

  window.addEventListener('unhandledrejection', (ev) => {
    const msg = ev && ev.reason ? String(ev.reason) : 'unhandledrejection';
    window.__mcErrors.push(msg);
    post({ type: 'jsError', message: msg });
  });

  const state = {
    mode: '{{mode}}',
    gain: {{gain}},
    opacity: {{opacity}},
    orbitX: {{orbitX}},
    orbitY: {{orbitY}},
    orbitPeriod: {{orbitPeriod}},
    driftPct: {{driftPct}},
    driftPeriod: {{driftPeriod}},
  };

  const syncStyle = () => {
    if (!document.head) return;
    const styleId = '__mc_protection_style';
    let style = document.getElementById(styleId);
    if (!style) {
      style = document.createElement('style');
      style.id = styleId;
      document.head.appendChild(style);
    }
    const gainNum = Number(state.gain);
    const safeGain = Number.isFinite(gainNum) ? gainNum : 1.0;
    const g = safeGain.toFixed(4);
    const filterCss = Math.abs(safeGain - 1.0) < 0.0005 ? 'none' : `brightness(${g})`;
    const opacityNum = Number(state.opacity);
    const o = (Number.isFinite(opacityNum) ? opacityNum : 1.0).toFixed(4);
    style.textContent = `
      html, body {
        background: #000000 !important;
        margin: 0 !important;
        padding: 0 !important;
        overflow: hidden !important;
        width: 100vw !important;
        height: 100vh !important;
        user-select: none !important;
        {{cursorCss}}
      }
      canvas {
        display: block !important;
        width: 100vw !important;
        height: 100vh !important;
        transform-origin: center center !important;
        will-change: transform !important;
        filter: ${filterCss} !important;
        opacity: ${o} !important;
      }
      #__mc_now_playing {
        position: fixed !important;
        left: 28px !important;
        bottom: 24px !important;
        z-index: 9999 !important;
        pointer-events: none !important;
        font-family: Consolas, "Cascadia Mono", monospace !important;
        font-size: 12.5px !important;
        letter-spacing: 0.06em !important;
        color: #7CEAA8 !important;
        background: rgba(6, 14, 10, 0.72) !important;
        border: 1px solid rgba(0, 230, 118, 0.28) !important;
        border-radius: 4px !important;
        padding: 5px 10px !important;
        text-shadow: 0 0 8px rgba(0, 230, 118, 0.35) !important;
        filter: ${filterCss} !important;
        transition: opacity 0.45s ease !important;
        opacity: 0;
      }
    `;
  };

  let orbitRaf = 0;
  let orbitPaused = new URLSearchParams(window.location.search).get('paused') === 'true';
  let orbitElapsedSec = 0.0;
  let orbitLastMs = NaN;
  const stopOrbit = () => {
    orbitLastMs = NaN;
    if (orbitRaf) {
      cancelAnimationFrame(orbitRaf);
      orbitRaf = 0;
    }
  };
  const tickOrbit = (now) => {
    orbitRaf = 0;
    if (orbitPaused || state.mode === 'LcdCanonical') {
      orbitLastMs = NaN;
      return;
    }
    const dtSec = (isNaN(orbitLastMs) || now < orbitLastMs) ? 0.0 : Math.min(0.25, (now - orbitLastMs) / 1000.0);
    orbitLastMs = now;
    orbitElapsedSec = (orbitElapsedSec + dtSec) % 86400.0;
    const canvas = document.querySelector('canvas');
    const hud = document.getElementById('__mc_now_playing');
    if (canvas) {
      if (state.mode === 'LcdCanonical') {
        if (canvas.style.transform) canvas.style.transform = '';
        if (hud && hud.style.transform) hud.style.transform = '';
      } else {
        const vw = Math.max(window.innerWidth, 1);
        const vh = Math.max(window.innerHeight, 1);
        if (state.mode === 'Oled2dLissajousOrbit') {
          const ox = Math.max(0, Number(state.orbitX) || 0);
          const oy = Math.max(0, Number(state.orbitY) || 0);
          const opX = Math.max(1, Number(state.orbitPeriod) || 180);
          const opY = Math.max(1, opX * 0.61803398875);
          const overscan = (ox === 0 && oy === 0) ? 1.0 : Math.max(1.0 + (ox * 2.2) / vw, 1.0 + (oy * 2.2) / vh, 1.04);
          const phaseX = ((orbitElapsedSec % opX) / opX) * 2.0 * Math.PI;
          const phaseY = ((orbitElapsedSec % opY) / opY) * 2.0 * Math.PI;
          const tx = Math.sin(phaseX) * ox;
          const ty = Math.sin(phaseY) * oy;
          canvas.style.transform = `translate3d(${tx.toFixed(2)}px, ${ty.toFixed(2)}px, 0) scale(${overscan.toFixed(4)})`;
          if (hud) hud.style.transform = `translate3d(${tx.toFixed(2)}px, ${ty.toFixed(2)}px, 0)`;
        } else if (state.mode === 'Oled3dVolumetricDrift') {
          const dp = Number(state.driftPct) || 0;
          const dPerX = Math.max(1, Number(state.driftPeriod) || 240);
          const dPerY = Math.max(1, dPerX * 0.61803398875);
          const overscan = 1.0 + (dp * 2.3) / 100.0;
          const phaseX = ((orbitElapsedSec % dPerX) / dPerX) * 2.0 * Math.PI;
          const phaseY = ((orbitElapsedSec % dPerY) / dPerY) * 2.0 * Math.PI;
          const dx = Math.sin(phaseX) * dp;
          const dy = Math.sin(phaseY) * (dp * 0.72);
          canvas.style.transform = `translate3d(${dx.toFixed(3)}vw, ${dy.toFixed(3)}vh, 0) scale(${overscan.toFixed(4)})`;
          if (hud) hud.style.transform = `translate3d(${dx.toFixed(3)}vw, ${dy.toFixed(3)}vh, 0)`;
        }
      }
    }
    if (!orbitPaused && !orbitRaf) {
      orbitRaf = requestAnimationFrame(tickOrbit);
    }
  };

  // Exactly one rAF chain may exist: pause/unpause and repeated ensureOrbit() calls must never fork a second loop.
  const ensureOrbit = () => {
    if (state.mode === 'LcdCanonical') {
      const canvas = document.querySelector('canvas');
      if (canvas && canvas.style.transform) canvas.style.transform = '';
      stopOrbit();
      return;
    }
    if (orbitPaused) {
      stopOrbit();
      return;
    }
    if (!orbitRaf) {
      orbitRaf = requestAnimationFrame(tickOrbit);
    }
  };

  window.__mcNotifyPaused = (p) => {
    orbitPaused = !!p;
    if (orbitPaused) {
      stopOrbit();
    } else {
      ensureOrbit();
    }
  };

  window.__mcUpdateNowPlaying = (info) => {
    if (!document.body) return;
    let hud = document.getElementById('__mc_now_playing');
    if (!info || !info.visible || !info.text) {
      if (hud) hud.style.opacity = '0';
      return;
    }
    if (!hud) {
      hud = document.createElement('div');
      hud.id = '__mc_now_playing';
      document.body.appendChild(hud);
    }
    hud.textContent = String(info.text);
    hud.style.opacity = '0.86';
  };

  window.__mcUpdateProtection = (patch) => {
    if (!patch || typeof patch !== 'object') return;
    if (patch.mode !== undefined) state.mode = String(patch.mode);
    if (patch.brightnessGain !== undefined) state.gain = Number(patch.brightnessGain);
    if (patch.opacity !== undefined) state.opacity = Number(patch.opacity);
    if (patch.orbitXPx !== undefined) state.orbitX = Number(patch.orbitXPx);
    if (patch.orbitYPx !== undefined) state.orbitY = Number(patch.orbitYPx);
    if (patch.orbitPeriodSec !== undefined) state.orbitPeriod = Number(patch.orbitPeriodSec);
    if (patch.driftPercent !== undefined) state.driftPct = Number(patch.driftPercent);
    if (patch.driftPeriodSec !== undefined) state.driftPeriod = Number(patch.driftPeriodSec);
    syncStyle();
    ensureOrbit();
  };

  const applyProtection = () => {
    syncStyle();
    ensureOrbit();

    let announced = false;
    const waitFrames = (remaining) => {
      const c = document.querySelector('canvas');
      if (c && c.width > 0 && c.height > 0 && remaining <= 0) {
        ensureOrbit();
        if (!announced) {
          announced = true;
          post({ type: 'firstFrame', width: c.width, height: c.height });
        }
        return;
      }
      requestAnimationFrame(() => waitFrames(Math.max(0, remaining - 1)));
    };
    requestAnimationFrame(() => waitFrames(1));
  };

  if (document.readyState !== 'loading') {
    applyProtection();
  } else {
    document.addEventListener('DOMContentLoaded', applyProtection, { once: true });
    window.addEventListener('load', applyProtection, { once: true });
  }
})();
""";
    }

    private static string Fmt(double value) =>
        value.ToString("0.####", CultureInfo.InvariantCulture);
}
