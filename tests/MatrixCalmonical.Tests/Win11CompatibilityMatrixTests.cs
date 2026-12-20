// Copyright (c) 2026 nonlinearsugar (MIT).
using System.Buffers.Binary;
using System.Drawing;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
#if WINDOWS
using Microsoft.Web.WebView2.Core;
#endif
using Xunit;

namespace MatrixCalmonical.Tests;

public sealed class Win11CompatibilityMatrixTests
{
    static Win11CompatibilityMatrixTests()
    {
        // Isolate all unit tests from the host user's real %APPDATA%\MatrixCalmonical\config.json
        string isolatedCfg = Path.Combine(Path.GetTempPath(), $"mc_unit_test_cfg_{Environment.ProcessId}.json");
        SaverConfig.TestConfigFilePathOverride = isolatedCfg;
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { if (File.Exists(isolatedCfg)) File.Delete(isolatedCfg); } catch { }
        };
    }

    private sealed class FakeDisplayEnvironmentProbe : IDisplayEnvironmentProbe
    {
        public IReadOnlyList<RawMonitorInfo> Monitors { get; init; } = [];
        public IReadOnlyDictionary<string, IReadOnlyList<DisplayConfigPathDetail>> ConfigPaths { get; init; } =
            new Dictionary<string, IReadOnlyList<DisplayConfigPathDetail>>(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyList<DxgiOutputInfo> DxgiOutputs { get; init; } = [];
        public Func<string, double, double>? HzResolver { get; init; }
        public Func<IntPtr, double>? DpiResolver { get; init; }
        public IReadOnlyDictionary<string, byte[]?> EdidMap { get; init; } =
            new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyList<RawMonitorInfo> EnumerateMonitors() => Monitors;

        public IReadOnlyDictionary<string, IReadOnlyList<DisplayConfigPathDetail>> QueryActiveDisplayConfigPaths() =>
            ConfigPaths;

        public IReadOnlyList<DxgiOutputInfo> ProbeDxgiOutputs() => DxgiOutputs;

        public double GetMonitorHz(string gdiDeviceName, double displayConfigHz) =>
            HzResolver is not null ? HzResolver(gdiDeviceName, displayConfigHz) : displayConfigHz;

        public double GetMonitorDpiScale(IntPtr hMonitor) =>
            DpiResolver is not null ? DpiResolver(hMonitor) : 1.0;

        public byte[]? ReadEdid(string monitorDevicePath) =>
            EdidMap.TryGetValue(monitorDevicePath, out var edid) ? edid : null;
    }

#if WINDOWS
    private sealed class InMemoryRegistryStore : IScreensaverRegistryStore
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

        public string? GetString(string name) =>
            _values.TryGetValue(name, out string? value) ? value : null;

        public void SetString(string name, string value) =>
            _values[name] = value;

        public void DeleteValue(string name) =>
            _values.Remove(name);
    }
#endif

    private static DisplayDescriptor MakeDisplay(
        string monitorKey = "TEST\\1",
        string deviceName = @"\\.\DISPLAY1",
        string friendlyName = "Test Display",
        PanelTech tech = PanelTech.LCD,
        string classificationSource = "UnitTest",
        bool hdrActive = false,
        double sdrWhiteNits = 80.0,
        int x = 0,
        int y = 0,
        int width = 3840,
        int height = 2160,
        double dpiScale = 1.5,
        bool isPrimary = true,
        double hz = 120.0) =>
        new(
            MonitorHandle: new IntPtr(1001),
            DeviceName: deviceName,
            MonitorKey: monitorKey,
            FriendlyName: friendlyName,
            DevicePath: "",
            PhysicalBounds: new Rectangle(x, y, width, height),
            DpiScale: dpiScale,
            IsPrimary: isPrimary,
            RefreshRateHz: hz,
            HdrActive: hdrActive,
            SdrWhiteNits: sdrWhiteNits,
            BitsPerColor: 10,
            DxgiColorSpace: hdrActive ? DxgiProbe.DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020 : 0,
            MinLuminance: tech == PanelTech.OLED ? 0f : 0.05f,
            MaxLuminance: 1000f,
            MaxFullFrameLuminance: tech == PanelTech.OLED ? 250f : 600f,
            PanelTech: tech,
            ClassificationSource: classificationSource);

    private static byte[] BuildEdidWith0xFcName(byte[] nameBytes)
    {
        byte[] edid = new byte[128];
        edid[54] = 0x00;
        edid[55] = 0x00;
        edid[57] = 0xFC;
        int copyLen = Math.Min(13, nameBytes.Length);
        Array.Copy(nameBytes, 0, edid, 59, copyLen);
        return edid;
    }

    private static byte[] BuildDisplayId2Edid(byte techBits, byte sectionLen = 34, byte blockPayloadLen = 28, int totalLen = 256)
    {
        byte[] edid = new byte[totalLen];
        if (totalLen >= 134)
        {
            int ext = 128;
            edid[ext] = 0x70;
            edid[ext + 1] = 0x20;
            edid[ext + 2] = sectionLen;
            int pos = ext + 5;
            if (pos + 2 < totalLen)
            {
                edid[pos] = 0x21;
                edid[pos + 2] = blockPayloadLen;
            }
            if (pos + 30 < totalLen)
            {
                edid[pos + 30] = (byte)(techBits << 4);
            }
        }
        return edid;
    }

    // -------------------------------------------------------------------------
    // 1. GPU / Graphics Profiles, Power Modes, DXGI Sanitization & Recovery
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(PowerProfileMode.Auto, false, EffectivePowerProfile.HighPerf)]
    [InlineData(PowerProfileMode.Auto, true, EffectivePowerProfile.LowPower)]
    [InlineData(PowerProfileMode.Performance, false, EffectivePowerProfile.HighPerf)]
    [InlineData(PowerProfileMode.Performance, true, EffectivePowerProfile.HighPerf)]
    [InlineData(PowerProfileMode.Efficiency, false, EffectivePowerProfile.LowPower)]
    [InlineData(PowerProfileMode.Efficiency, true, EffectivePowerProfile.LowPower)]
    public void ResolvePowerProfile_HandlesHybridOptimusAcAndBatteryStates(
        PowerProfileMode mode,
        bool onBattery,
        EffectivePowerProfile expected)
    {
        var cfg = new SaverConfig { PowerMode = mode };
        Assert.Equal(expected, ShaderProfileBuilder.ResolvePowerProfile(cfg, onBatteryOverride: onBattery));
    }

    [Theory]
    [InlineData(240.0, EffectivePowerProfile.HighPerf, 240.0, 1.0)]
    [InlineData(240.0, EffectivePowerProfile.LowPower, 45.0, 0.60)]
    [InlineData(144.0, EffectivePowerProfile.HighPerf, 144.0, 1.0)]
    [InlineData(144.0, EffectivePowerProfile.LowPower, 45.0, 0.60)]
    [InlineData(30.0, EffectivePowerProfile.LowPower, 30.0, 0.60)]
    [InlineData(0.0, EffectivePowerProfile.HighPerf, 60.0, 1.0)]
    [InlineData(double.NaN, EffectivePowerProfile.HighPerf, 60.0, 1.0)]
    [InlineData(double.PositiveInfinity, EffectivePowerProfile.HighPerf, 60.0, 1.0)]
    public void Build_AppliesNativeHzAndPowerScalingAcrossGpuProfiles(
        double monitorHz,
        EffectivePowerProfile power,
        double expectedFps,
        double expectedResolution)
    {
        var cfg = new SaverConfig
        {
            BloomSize = 0.45,
            BloomStrength = 0.60
        };
        var display = MakeDisplay(hz: monitorHz);

        var profile = ShaderProfileBuilder.Build(cfg, display, forcedPower: power);

        Assert.Equal(expectedFps, profile.TargetFps, precision: 4);
        Assert.Equal(expectedResolution, profile.ResolutionScale, precision: 4);
        Assert.Contains("suppressWarnings=true", profile.EngineUrl);

        if (power == EffectivePowerProfile.LowPower)
        {
            Assert.True(profile.BloomSize <= 0.25);
            Assert.True(profile.BloomStrength <= 0.35);
        }
    }

    [Fact]
    public void DxgiProbe_SanitizeOutput_NormalizesNaNInfinityNegativeAndHugeLuminance()
    {
        var dirty = new DxgiOutputInfo(
            MonitorHandle: new IntPtr(77),
            DeviceName: @"\\.\DISPLAY1",
            BitsPerColor: 0,
            ColorSpace: 12,
            MinLuminance: float.NaN,
            MaxLuminance: 50_000f,
            MaxFullFrameLuminance: float.PositiveInfinity);

        var clean = DxgiProbe.SanitizeOutput(dirty);

        Assert.Equal(8u, clean.BitsPerColor);
        Assert.Equal(0f, clean.MinLuminance);
        Assert.Equal(0f, clean.MaxLuminance);
        Assert.Equal(0f, clean.MaxFullFrameLuminance);

        var inverted = new DxgiOutputInfo(
            MonitorHandle: new IntPtr(78),
            DeviceName: @"\\.\DISPLAY2",
            BitsPerColor: 10,
            ColorSpace: 12,
            MinLuminance: 900f,
            MaxLuminance: 400f,
            MaxFullFrameLuminance: 750f);

        var clamped = DxgiProbe.SanitizeOutput(inverted);
        Assert.Equal(10u, clamped.BitsPerColor);
        Assert.Equal(400f, clamped.MaxLuminance);
        Assert.Equal(400f, clamped.MaxFullFrameLuminance);
        Assert.Equal(400f, clamped.MinLuminance);

        var negative = DxgiProbe.SanitizeOutput(inverted with
        {
            MinLuminance = -1f,
            MaxLuminance = float.NegativeInfinity,
            MaxFullFrameLuminance = -5f
        });
        Assert.Equal(0f, negative.MinLuminance);
        Assert.Equal(0f, negative.MaxLuminance);
        Assert.Equal(0f, negative.MaxFullFrameLuminance);
    }

    [Fact]
    public void DxgiProbe_NormalizeOutputs_DeduplicatesMultiGpuAdaptersByHighestScore()
    {
        var hMonitor = new IntPtr(0x1234);
        var weakIgpu = new DxgiOutputInfo(hMonitor, @"\\.\DISPLAY1", 8, 0, 0f, 0f, 0f);
        var richDgpu = new DxgiOutputInfo(hMonitor, @"\\.\DISPLAY1", 10, DxgiProbe.DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020, 0.0001f, 995f, 250f);
        var zeroHandleA = new DxgiOutputInfo(IntPtr.Zero, @"\\.\DISPLAY2", 8, 0, 0f, 200f, 0f);
        var zeroHandleB = new DxgiOutputInfo(IntPtr.Zero, @"\\.\DISPLAY2", 10, 0, 0f, 450f, 300f);

        var normalized = DxgiProbe.NormalizeOutputs([weakIgpu, richDgpu, zeroHandleA, zeroHandleB]);

        Assert.Equal(2, normalized.Count);
        Assert.Equal(DxgiProbe.DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020, normalized[0].ColorSpace);
        Assert.Equal(995f, normalized[0].MaxLuminance);
        Assert.Equal(450f, normalized[1].MaxLuminance);
        Assert.Empty(DxgiProbe.NormalizeOutputs(null));
    }

#if WINDOWS
    [Theory]
    [InlineData(CoreWebView2ProcessFailedKind.BrowserProcessExited, ProcessRecoveryAction.RecreateWebView)]
    [InlineData(CoreWebView2ProcessFailedKind.RenderProcessExited, ProcessRecoveryAction.Reload)]
    [InlineData(CoreWebView2ProcessFailedKind.FrameRenderProcessExited, ProcessRecoveryAction.Reload)]
    [InlineData(CoreWebView2ProcessFailedKind.RenderProcessUnresponsive, ProcessRecoveryAction.Reload)]
    [InlineData(CoreWebView2ProcessFailedKind.GpuProcessExited, ProcessRecoveryAction.Reload)]
    [InlineData(CoreWebView2ProcessFailedKind.UtilityProcessExited, ProcessRecoveryAction.Ignore)]
    [InlineData(CoreWebView2ProcessFailedKind.PpapiPluginProcessExited, ProcessRecoveryAction.Ignore)]
    [InlineData(CoreWebView2ProcessFailedKind.SandboxHelperProcessExited, ProcessRecoveryAction.Ignore)]
    public void ClassifyProcessFailure_HandlesAllWebViewProcessFailureKinds(
        CoreWebView2ProcessFailedKind kind,
        ProcessRecoveryAction expected)
    {
        Assert.Equal(expected, SaverForm.ClassifyProcessFailure(kind));
    }

    [Fact]
    public void WebViewEnvironmentHost_GetCandidateUserDataFolders_FallsBackWhenLocalAppDataMissingAndSanitizesScope()
    {
        var folders = WebViewEnvironmentHost.GetCandidateUserDataFolders(
            "Self Test:GPU/0",
            localAppDataOverride: "",
            tempPathOverride: @"C:\TempRoot");

        Assert.Equal(2, folders.Count);
        Assert.All(folders, f => Assert.StartsWith(@"C:\TempRoot\MatrixCalmonical\wv2-self_test_gpu_0", f, StringComparison.OrdinalIgnoreCase));

        var withLocal = WebViewEnvironmentHost.GetCandidateUserDataFolders(
            "HighPerf",
            localAppDataOverride: @"C:\Users\nonlinearsugar\AppData\Local",
            tempPathOverride: @"C:\TempRoot");

        Assert.Equal(3, withLocal.Count);
        Assert.Equal(@"C:\Users\nonlinearsugar\AppData\Local\MatrixCalmonical\wv2-highperf", withLocal[0]);
    }
#endif

    // -------------------------------------------------------------------------
    // 2. Display / Monitor / DPI / HDR / OLED Topologies
    // -------------------------------------------------------------------------

    [Fact]
    public void DetectAll_HandlesMixedDpiNegativeCoordinatesUltrawidePortraitAndFiltersGhostOutputs()
    {
        var probe = new FakeDisplayEnvironmentProbe
        {
            Monitors =
            [
                new RawMonitorInfo(new IntPtr(1), @"\\.\DISPLAY1", new Rectangle(0, 0, 7680, 2160), IsPrimary: true),
                new RawMonitorInfo(new IntPtr(2), @"\\.\DISPLAY2", new Rectangle(-1080, 0, 1080, 1920), IsPrimary: false),
                new RawMonitorInfo(new IntPtr(3), @"\\.\DISPLAY3", new Rectangle(427, -1440, 5120, 1440), IsPrimary: false),
                new RawMonitorInfo(new IntPtr(4), @"\\.\DISPLAY4", new Rectangle(100, 100, 0, 1080), IsPrimary: false),
                new RawMonitorInfo(new IntPtr(5), @"\\.\DISPLAY5", new Rectangle(100, 100, 1920, 0), IsPrimary: false)
            ],
            DpiResolver = h => h.ToInt64() switch
            {
                1 => 1.5,
                2 => 1.0,
                3 => 2.25,
                _ => double.NaN
            },
            HzResolver = (dev, _) => dev.EndsWith("1") ? 120.0 : dev.EndsWith("2") ? 60.0 : 240.0
        };

        var displays = PanelDetector.DetectAll(new SaverConfig(), simulateOled: false, probe);

        Assert.Equal(3, displays.Count);
        Assert.True(displays[0].IsPrimary);
        Assert.Equal(@"\\.\DISPLAY1", displays[0].DeviceName);
        Assert.Equal(1.5, displays[0].DpiScale);

        Assert.Equal(@"\\.\DISPLAY2", displays[1].DeviceName);
        Assert.Equal(new Rectangle(-1080, 0, 1080, 1920), displays[1].PhysicalBounds);
        Assert.Equal(1.0, displays[1].DpiScale);

        Assert.Equal(@"\\.\DISPLAY3", displays[2].DeviceName);
        Assert.Equal(new Rectangle(427, -1440, 5120, 1440), displays[2].PhysicalBounds);
        Assert.Equal(2.25, displays[2].DpiScale);
    }

    [Fact]
    public void DetectAll_DistinguishesWin11AcmSdrFromTrueHdr()
    {
        var acmSdrPath = new DisplayConfigPathDetail(
            SourceGdiName: @"\\.\DISPLAY1",
            FriendlyName: "ACM SDR Panel",
            DevicePath: @"\\?\DISPLAY#DEL1234#1&2#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}",
            TargetHz: 144.0,
            AdvancedColorSupported: true,
            AdvancedColorEnabled: true,
            WideColorEnforced: true,
            SdrWhiteRaw: 1000);

        var trueHdrNoDxgiPath = new DisplayConfigPathDetail(
            SourceGdiName: @"\\.\DISPLAY2",
            FriendlyName: "HDR Panel NoDXGI",
            DevicePath: @"\\?\DISPLAY#DEL5678#1&2#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}",
            TargetHz: 120.0,
            AdvancedColorSupported: true,
            AdvancedColorEnabled: true,
            WideColorEnforced: false,
            SdrWhiteRaw: 2500);

        var trueHdrWithDxgiPath = new DisplayConfigPathDetail(
            SourceGdiName: @"\\.\DISPLAY3",
            FriendlyName: "True HDR Panel",
            DevicePath: @"\\?\DISPLAY#SAM9999#1&2#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}",
            TargetHz: 240.0,
            AdvancedColorSupported: true,
            AdvancedColorEnabled: true,
            WideColorEnforced: true,
            SdrWhiteRaw: 2500);

        var probe = new FakeDisplayEnvironmentProbe
        {
            Monitors =
            [
                new RawMonitorInfo(new IntPtr(10), @"\\.\DISPLAY1", new Rectangle(0, 0, 2560, 1440), true),
                new RawMonitorInfo(new IntPtr(20), @"\\.\DISPLAY2", new Rectangle(2560, 0, 2560, 1440), false),
                new RawMonitorInfo(new IntPtr(30), @"\\.\DISPLAY3", new Rectangle(5120, 0, 3840, 2160), false)
            ],
            ConfigPaths = new Dictionary<string, IReadOnlyList<DisplayConfigPathDetail>>(StringComparer.OrdinalIgnoreCase)
            {
                [@"\\.\DISPLAY1"] = [acmSdrPath],
                [@"\\.\DISPLAY2"] = [trueHdrNoDxgiPath],
                [@"\\.\DISPLAY3"] = [trueHdrWithDxgiPath]
            },
            DxgiOutputs =
            [
                new DxgiOutputInfo(
                    new IntPtr(30),
                    @"\\.\DISPLAY3",
                    10,
                    DxgiProbe.DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020,
                    0.0001f,
                    1000f,
                    250f)
            ]
        };

        var displays = PanelDetector.DetectAll(new SaverConfig(), simulateOled: false, probe);

        Assert.Equal(3, displays.Count);
        Assert.False(displays[0].HdrActive);
        Assert.True(displays[1].HdrActive);
        Assert.Equal(200.0, displays[1].SdrWhiteNits, precision: 3);
        Assert.True(displays[2].HdrActive);
        Assert.Equal(PanelTech.OLED, displays[2].PanelTech);
    }

    [Fact]
    public void DetectAll_ProtectsCloneDuplicateGdiSourceAsOledWhenAnyClonedTargetIsOled()
    {
        var lcdTarget = new DisplayConfigPathDetail(
            SourceGdiName: @"\\.\DISPLAY1",
            FriendlyName: "Office LCD",
            DevicePath: @"\\?\DISPLAY#DEL4000#1&1#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}",
            TargetHz: 60.0,
            AdvancedColorSupported: false,
            AdvancedColorEnabled: false,
            WideColorEnforced: false,
            SdrWhiteRaw: 1000);

        var oledTarget = new DisplayConfigPathDetail(
            SourceGdiName: @"\\.\DISPLAY1",
            FriendlyName: "ROG Swift PG32UCDM",
            DevicePath: @"\\?\DISPLAY#AUS3201#1&2#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}",
            TargetHz: 240.0,
            AdvancedColorSupported: true,
            AdvancedColorEnabled: false,
            WideColorEnforced: false,
            SdrWhiteRaw: 1000);

        var probe = new FakeDisplayEnvironmentProbe
        {
            Monitors =
            [
                new RawMonitorInfo(new IntPtr(1), @"\\.\DISPLAY1", new Rectangle(0, 0, 3840, 2160), IsPrimary: true)
            ],
            ConfigPaths = new Dictionary<string, IReadOnlyList<DisplayConfigPathDetail>>(StringComparer.OrdinalIgnoreCase)
            {
                [@"\\.\DISPLAY1"] = [lcdTarget, oledTarget]
            }
        };

        var displays = PanelDetector.DetectAll(new SaverConfig(), simulateOled: false, probe);

        Assert.Single(displays);
        Assert.Equal(PanelTech.OLED, displays[0].PanelTech);
        Assert.Contains("PG32UCDM", displays[0].ClassificationSource, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EdidAndDisplayId2_HandleMalformedTruncatedAndEmbeddedControlBytesSafely()
    {
        Assert.Null(PanelDetector.ParseEdidMonitorName(null));
        Assert.Null(PanelDetector.ParseEdidMonitorName(new byte[127]));

        byte[] nulTruncated = BuildEdidWith0xFcName("AW3423DW\0\x01\x7FXY"u8.ToArray());
        Assert.Equal("AW3423DW", PanelDetector.ParseEdidMonitorName(nulTruncated));

        byte[] crTruncated = BuildEdidWith0xFcName("PG32UCDM\rJUNK"u8.ToArray());
        Assert.Equal("PG32UCDM", PanelDetector.ParseEdidMonitorName(crTruncated));

        byte[] lfTruncated = BuildEdidWith0xFcName("G95NC\nNOISE"u8.ToArray());
        Assert.Equal("G95NC", PanelDetector.ParseEdidMonitorName(lfTruncated));

        byte[] controlOnly = BuildEdidWith0xFcName([0x01, 0x02, 0x7F, 0x80]);
        Assert.Null(PanelDetector.ParseEdidMonitorName(controlOnly));

        byte[] did1x = BuildDisplayId2Edid(techBits: 0x02);
        did1x[129] = 0x13; // DisplayID 1.3 must not match DisplayID 2.x rule
        Assert.False(PanelDetector.TryClassifyDisplayId2(did1x, out _, out _));

        byte[] truncatedPayload = BuildDisplayId2Edid(techBits: 0x02, sectionLen: 50, blockPayloadLen: 200);
        Assert.False(PanelDetector.TryClassifyDisplayId2(truncatedPayload, out _, out _));

        byte[] validSecondExt = new byte[384];
        validSecondExt[128] = 0x02; // CEA-861
        validSecondExt[256] = 0x70;
        validSecondExt[257] = 0x21;
        validSecondExt[258] = 35;
        validSecondExt[261] = 0x21;
        validSecondExt[263] = 28;
        validSecondExt[291] = 0x20;
        Assert.True(PanelDetector.TryClassifyDisplayId2(validSecondExt, out var tech, out var src));
        Assert.Equal(PanelTech.OLED, tech);
        Assert.Equal("DisplayId2_Tag21_Oled", src);
    }

    [Fact]
    public void Build_AllPresetsAcrossLcdOledSdrHdrAndZeroOrbitEdgeCase()
    {
        var techs = new[] { PanelTech.LCD, PanelTech.OLED };
        var hdrStates = new[] { false, true };

        foreach (var preset in SaverConfig.CanonicalPresets)
        {
            foreach (var tech in techs)
            {
                foreach (bool hdr in hdrStates)
                {
                    var cfg = new SaverConfig { OledOrbitXPx = 0, OledOrbitYPx = 0 };
                    cfg.ApplyPresetDefaults(preset.Preset);

                    var display = MakeDisplay(
                        tech: tech,
                        hdrActive: hdr,
                        sdrWhiteNits: hdr ? 200.0 : 80.0,
                        width: 0,
                        height: 0,
                        dpiScale: 0.0);

                    var profile = ShaderProfileBuilder.Build(cfg, display);
                    Assert.InRange(profile.EffectiveColumns, 16, 768);
                    Assert.False(double.IsNaN(profile.BrightnessGain));
                    Assert.InRange(profile.BrightnessGain, 0.05, 1.0);

                    string js = ShaderProfileBuilder.BuildProtectionScript(profile, hideCursor: true);
                    Assert.Contains("Math.abs(safeGain - 1.0) < 0.0005 ? 'none'", js);
                    Assert.Contains("(ox === 0 && oy === 0) ? 1.0", js);
                }
            }
        }
    }

    // -------------------------------------------------------------------------
    // 3. Config, Extraction, Installer & Lifecycle
    // -------------------------------------------------------------------------

    [Fact]
    public void SaverConfig_Sanitize_HandlesNaNAndInfinityWithFiniteFallbacks()
    {
        var cfg = new SaverConfig
        {
            Preset = "paradise",
            SymbolSizeDip = double.NaN,
            AnimationSpeed = double.PositiveInfinity,
            Density = double.NegativeInfinity,
            FallSpeed = double.NaN,
            CycleSpeed = double.NaN,
            RaindropLength = double.PositiveInfinity,
            BloomSize = double.NaN,
            BloomStrength = double.NegativeInfinity,
            DitherMagnitude = double.NaN,
            SlantDegrees = double.PositiveInfinity,
            ForwardSpeed = double.NaN,
            RippleSpeed = double.NaN,
            RippleIntensity = double.PositiveInfinity,
            MasterOpacity = double.NaN,
            CustomHueDegrees = double.NaN,
            CustomSaturation = double.PositiveInfinity
        };

        cfg.Sanitize();

        Assert.Equal(24.0, cfg.SymbolSizeDip);
        Assert.Equal(1.0, cfg.AnimationSpeed);
        Assert.Equal(0.55, cfg.Density);
        Assert.Equal(0.020, cfg.FallSpeed);
        Assert.Equal(1.0, cfg.MasterOpacity);
        Assert.Equal(120.0, cfg.CustomHueDegrees);
        Assert.Equal(0.90, cfg.CustomSaturation);
    }

    [Fact]
    public async Task SaverConfig_LoadFromPathAndSaveToPath_HandlesCorruptJsonMigrationAndContention()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"mc_cfg_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string corruptPath = Path.Combine(tempDir, "corrupt.json");
            await File.WriteAllTextAsync(corruptPath, "{ this is not valid json !!!");
            var fallback = SaverConfig.LoadFromPath(corruptPath);
            Assert.Equal("operator", fallback.Preset);
            Assert.Equal(4, fallback.ConfigVersion);

            string v2Path = Path.Combine(tempDir, "migrate_v2.json");
            await File.WriteAllTextAsync(v2Path, """{"ConfigVersion":2,"Preset":"nightmare","FallSpeed":0.99}""");
            var migrated = SaverConfig.LoadFromPath(v2Path);
            Assert.Equal(4, migrated.ConfigVersion);
            Assert.Equal("nightmare", migrated.Preset);
            Assert.Equal(0.450, migrated.FallSpeed, precision: 3);

            using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(v2Path));
            Assert.Equal(4, doc.RootElement.GetProperty("ConfigVersion").GetInt32());

            string sharedPath = Path.Combine(tempDir, "concurrent.json");
            var initial = new SaverConfig { Preset = "classic", BloomStrength = 0.42 };
            initial.SaveToPath(sharedPath);

            var tasks = Enumerable.Range(0, 12).Select(i => Task.Run(() =>
            {
                if (i % 2 == 0)
                {
                    var cfg = new SaverConfig
                    {
                        Preset = "paradise",
                        CustomHueDegrees = 100 + i
                    };
                    cfg.SaveToPath(sharedPath);
                }
                else
                {
                    var loaded = SaverConfig.LoadFromPath(sharedPath);
                    Assert.False(string.IsNullOrWhiteSpace(loaded.Preset));
                }
            }));

            await Task.WhenAll(tasks);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void EngineExtractor_EnsureExtractedTo_RepairsMissingSentinelAndCorruptStamp()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"mc_extract_test_{Guid.NewGuid():N}");
        string targetDir = Path.Combine(tempRoot, "engine");
        string mutexName = OperatingSystem.IsWindows()
            ? $@"Local\MC_TestExtract_{Guid.NewGuid():N}"
            : $"MC_TestExtract_{Guid.NewGuid():N}";
        try
        {
            string extracted = EngineExtractor.EnsureExtractedTo(targetDir, mutexName);
            Assert.Equal(Path.GetFullPath(targetDir), extracted);

            string wgslBloom = Path.Combine(targetDir, "js", "webgpu", "bloomPass.js");
            Assert.True(File.Exists(wgslBloom));

            // Delete a core sentinel file while keeping .bundle.sha256 intact -> must self-repair
            File.Delete(wgslBloom);
            Assert.False(File.Exists(wgslBloom));
            EngineExtractor.EnsureExtractedTo(targetDir, mutexName);
            Assert.True(File.Exists(wgslBloom));

            // Corrupt .bundle.sha256 -> must re-extract and restore valid stamp
            string stampPath = Path.Combine(targetDir, ".bundle.sha256");
            File.WriteAllText(stampPath, "0000deadbeef");
            EngineExtractor.EnsureExtractedTo(targetDir, mutexName);
            Assert.NotEqual("0000deadbeef", File.ReadAllText(stampPath).Trim());
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public void EmbeddedEngineBundle_ContainsPatchedWebGlWebGpuWgslAndNotices()
    {
        var asm = typeof(EngineExtractor).Assembly;
        using var stream = asm.GetManifestResourceStream("MatrixCalmonical.Assets.EngineBundle.zip");
        Assert.NotNull(stream);

        using var archive = new ZipArchive(stream!, ZipArchiveMode.Read);

        static string ReadEntry(ZipArchive zip, string name)
        {
            var entry = zip.GetEntry(name);
            Assert.NotNull(entry);
            using var sr = new StreamReader(entry!.Open(), Encoding.UTF8);
            return sr.ReadToEnd();
        }

        string notices = ReadEntry(archive, "THIRD_PARTY_NOTICES.md");
        Assert.Contains("Rezmason/matrix", notices);

        string reglUtils = ReadEntry(archive, "js/regl/utils.js");
        Assert.Contains("shaders/wgsl/bloomBlur.wgsl", reglUtils);
        Assert.Contains("shaders/wgsl/bloomCombine.wgsl", reglUtils);
        Assert.DoesNotContain("shaders/wgsl/bloomPass.wgsl", reglUtils);

        string mainJs = ReadEntry(archive, "js/main.js");
        Assert.Contains("if (!gl) return false;", mainJs);
        Assert.Contains("if (!debugInfo) return false;", mainJs);

        string reglMain = ReadEntry(archive, "js/regl/main.js");
        Assert.Contains("webglcontextlost", reglMain);
        Assert.Contains("webglcontextrestored", reglMain);
        Assert.Contains("Math.max(1, viewportWidth)", reglMain);
        Assert.Contains("% targetFrameTimeMilliseconds", reglMain);

        string reglBloom = ReadEntry(archive, "js/regl/bloomPass.js");
        Assert.Contains("Math.max(1, Math.floor((vw * scale) / 2 ** index))", reglBloom);

        string webgpuMain = ReadEntry(archive, "js/webgpu/main.js");
        Assert.Contains("if (!adapter)", webgpuMain);
        Assert.Contains("device.lost.then", webgpuMain);
        Assert.Contains("Math.max(1, Math.ceil(", webgpuMain);

        string webgpuBloom = ReadEntry(archive, "js/webgpu/bloomPass.js");
        Assert.Contains("Math.max(1, Math.floor(x * bloomSize))", webgpuBloom);
        Assert.Contains("Math.max(1, Math.ceil(mipW / 32))", webgpuBloom);

        string wgslRain = ReadEntry(archive, "shaders/wgsl/rainPass.wgsl");
        Assert.Contains("clamp(vec2<i32>(uv * config.gridSize), vec2<i32>(0, 0), maxCoord)", wgslRain);
    }

#if WINDOWS
    [Fact]
    public void ScreensaverInstaller_MockRegistry_HandlesSpacesQuotesPreservationAndCleanup()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"mc_inst_test_{Guid.NewGuid():N}");
        string spacedDir = Path.Combine(tempRoot, "Space Install Dir");
        Directory.CreateDirectory(spacedDir);
        try
        {
            string sourceExe = Path.Combine(tempRoot, "MatrixCalmonical.exe");
            File.WriteAllText(sourceExe, "stub-binary");

            string targetScr = Path.Combine(spacedDir, "MatrixCalmonical.scr");
            string staleOld = $"{targetScr}.old.99999";
            string staleTmp = $"{targetScr}.99999.tmp";
            File.WriteAllText(staleOld, "old");
            File.WriteAllText(staleTmp, "tmp");

            var store = new InMemoryRegistryStore();
            store.SetString("ScreenSaveTimeOut", "900");

            var res = ScreensaverInstaller.InstallCurrentUser(sourceExe, targetScr, store);
            Assert.True(res.Success);
            Assert.NotNull(res.RegisteredPath);
            Assert.True(File.Exists(targetScr));
            Assert.False(File.Exists(staleOld));
            Assert.False(File.Exists(staleTmp));
            Assert.Equal("1", store.GetString("ScreenSaveActive"));
            Assert.Equal("900", store.GetString("ScreenSaveTimeOut"));
            Assert.True(ScreensaverInstaller.IsInstalledForCurrentUser(store));

            // Quoted SCRNSAVE.EXE with spaces must still be recognized as installed and uninstalled cleanly
            store.SetString("SCRNSAVE.EXE", $"\"{targetScr}\"");
            Assert.True(ScreensaverInstaller.IsInstalledForCurrentUser(store));

            var uninst = ScreensaverInstaller.UninstallCurrentUser(targetScr, store, sourceExe);
            Assert.True(uninst.Success);
            Assert.Null(store.GetString("SCRNSAVE.EXE"));
            Assert.Equal("0", store.GetString("ScreenSaveActive"));
            Assert.False(File.Exists(targetScr));

            // Non-MatrixCalmonical screensaver registration must be preserved
            store.SetString("SCRNSAVE.EXE", @"C:\Windows\System32\Ribbons.scr");
            store.SetString("ScreenSaveActive", "1");
            var preserveRes = ScreensaverInstaller.UninstallCurrentUser(targetScr, store, sourceExe);
            Assert.True(preserveRes.Success);
            Assert.Equal(@"C:\Windows\System32\Ribbons.scr", store.GetString("SCRNSAVE.EXE"));
            Assert.Equal("1", store.GetString("ScreenSaveActive"));
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public void FullscreenTestPool_CanServe_InvalidatesOnPanelTechHdrSdrWhiteClassificationPowerAndRenderer()
    {
        var baseDisplay = MakeDisplay(
            monitorKey: "SAM7476\\1",
            tech: PanelTech.LCD,
            classificationSource: "DefaultLcd",
            hdrActive: false,
            sdrWhiteNits: 80.0);
        var cfg = new SaverConfig { PowerMode = PowerProfileMode.Performance, Renderer = "regl" };
        var profile = ShaderProfileBuilder.Build(cfg, baseDisplay, EffectivePowerProfile.HighPerf);

        using var pool = new FullscreenTestPool();
        using var form = new SaverForm(Path.GetTempPath(), profile);
        form.SetWarmReadyForTest(true);
        pool.SeedFormsForTest([form]);

        Assert.True(pool.CanServe(cfg, [baseDisplay]));

        Assert.False(pool.CanServe(cfg, [baseDisplay with { PanelTech = PanelTech.OLED }]));
        Assert.False(pool.CanServe(cfg, [baseDisplay with { HdrActive = true }]));
        Assert.False(pool.CanServe(cfg, [baseDisplay with { SdrWhiteNits = 200.0 }]));
        Assert.False(pool.CanServe(cfg, [baseDisplay with { ClassificationSource = "UserOverride_ForceLCD" }]));
        Assert.False(pool.CanServe(cfg, [baseDisplay with { MonitorKey = "OTHER\\2" }]));
        Assert.False(pool.CanServe(cfg, [baseDisplay with { PhysicalBounds = new Rectangle(0, 0, 2560, 1440) }]));

        var efficiencyCfg = cfg.Clone();
        efficiencyCfg.PowerMode = PowerProfileMode.Efficiency;
        Assert.False(pool.CanServe(efficiencyCfg, [baseDisplay]));

        var webgpuCfg = cfg.Clone();
        webgpuCfg.Renderer = "webgpu";
        Assert.False(pool.CanServe(webgpuCfg, [baseDisplay]));
    }

    [Fact]
    public void LifecycleGuards_InputGracePeriodAndDpmsDisplaySettingsSuppression()
    {
        Assert.False(SaverForm.ShouldAcceptInputExit(0, isEscape: false));
        Assert.False(SaverForm.ShouldAcceptInputExit(1499, isEscape: false));
        Assert.True(SaverForm.ShouldAcceptInputExit(1500, isEscape: false));
        Assert.True(SaverForm.ShouldAcceptInputExit(0, isEscape: true));

        Assert.True(ScreensaverRunner.ShouldIgnoreDisplaySettingsChanged(isDpmsBlanked: true));
        Assert.False(ScreensaverRunner.ShouldIgnoreDisplaySettingsChanged(isDpmsBlanked: false));
    }

    [Theory]
    [InlineData(new[] { "/p:42" }, nameof(Program.LaunchMode.Preview), 42L)]
    [InlineData(new[] { "-P", "9001" }, nameof(Program.LaunchMode.Preview), 9001L)]
    [InlineData(new[] { "/c" }, nameof(Program.LaunchMode.Config), 0L)]
    [InlineData(new[] { "/C:1337" }, nameof(Program.LaunchMode.Config), 1337L)]
    [InlineData(new[] { "-s" }, nameof(Program.LaunchMode.Screensaver), 0L)]
    public void ParseArguments_HandlesWindowsControlPanelVariants(
        string[] args,
        string expectedModeName,
        long expectedHwnd)
    {
        var parsed = Program.ParseArguments(args);
        Assert.Equal(expectedModeName, parsed.Mode.ToString());
        Assert.Equal(new IntPtr(expectedHwnd), parsed.TargetHwnd);
    }

    [Fact]
    public void ConfigWindow_TryConsumePreviewRecoveryBudget_CapsAtTwoPer60sAndRecoversAfterWindow()
    {
        var timestamps = new Queue<long>();

        Assert.True(ConfigWindow.TryConsumePreviewRecoveryBudget(timestamps, nowMs: 10_000));
        Assert.True(ConfigWindow.TryConsumePreviewRecoveryBudget(timestamps, nowMs: 20_000));

        // 3rd attempt within 60s window must be rejected even with no reset between reloads
        Assert.False(ConfigWindow.TryConsumePreviewRecoveryBudget(timestamps, nowMs: 30_000));
        Assert.False(ConfigWindow.TryConsumePreviewRecoveryBudget(timestamps, nowMs: 69_999));

        // Once 60,000 ms elapses from the 1st timestamp (10_000 -> 70_000), one slot opens
        Assert.True(ConfigWindow.TryConsumePreviewRecoveryBudget(timestamps, nowMs: 70_000));
        Assert.False(ConfigWindow.TryConsumePreviewRecoveryBudget(timestamps, nowMs: 75_000));

        // Once 60,000 ms elapses past all previous entries, full budget recovers
        Assert.True(ConfigWindow.TryConsumePreviewRecoveryBudget(timestamps, nowMs: 130_000));
        Assert.True(ConfigWindow.TryConsumePreviewRecoveryBudget(timestamps, nowMs: 130_500));
        Assert.False(ConfigWindow.TryConsumePreviewRecoveryBudget(timestamps, nowMs: 131_000));
    }

    [Theory]
    [InlineData(true, true, false, false, false, 5L, 5L, true)]
    [InlineData(true, true, false, false, true, 5L, 5L, false)]
    [InlineData(true, true, false, false, false, 5L, 6L, false)]
    [InlineData(true, true, false, true, false, 5L, 5L, false)]
    [InlineData(true, true, true, false, false, 5L, 5L, false)]
    [InlineData(true, false, false, false, false, 5L, 5L, false)]
    [InlineData(false, true, false, false, false, 5L, 5L, false)]
    public void SaverForm_CanRevealAfterWarmActivation_RejectsStandbyAndGenerationMismatch(
        bool swapDone,
        bool postSwapOk,
        bool navigatedFresh,
        bool isDisposed,
        bool isStandbyMode,
        long capturedGeneration,
        long currentGeneration,
        bool expectedReveal)
    {
        bool actual = SaverForm.CanRevealAfterWarmActivation(
            swapDone,
            postSwapOk,
            navigatedFresh,
            isDisposed,
            isStandbyMode,
            capturedGeneration,
            currentGeneration);

        Assert.Equal(expectedReveal, actual);
    }

    [Fact]
    public async Task TryAcquireActiveSaverMutex_IsNonReentrantOnSameThreadAndAcrossAsyncContinuations()
    {
        string scopedMutex = $@"Local\MatrixCalmonical_Test_{Guid.NewGuid():N}";

        using (var first = ScreensaverRunner.TryAcquireActiveSaverMutex(scopedMutex))
        {
            Assert.NotNull(first);

            // Must reject same-thread re-acquisition (Win32 Mutex alone is re-entrant on its owning thread)
            var sameThreadSecond = ScreensaverRunner.TryAcquireActiveSaverMutex(scopedMutex);
            Assert.Null(sameThreadSecond);

            await Task.Yield();
            var asyncSecond = await Task.Run(() => ScreensaverRunner.TryAcquireActiveSaverMutex(scopedMutex));
            Assert.Null(asyncSecond);
        }

        // After cross-thread async Dispose(), a subsequent caller must cleanly re-acquire
        using var reacquired = ScreensaverRunner.TryAcquireActiveSaverMutex(scopedMutex);
        Assert.NotNull(reacquired);
    }
#endif

    [Fact]
    public void BuildInfo_EmbedsAndFormatsVersionBuildDateAndBuildTime()
    {
        var est = TimeZoneInfo.CreateCustomTimeZone("TestEST", TimeSpan.FromHours(-5), "TestEST", "TestEST");
        var formatted = BuildInfo.FormatMetadata(
            "1.1.6+0a93599abcdef",
            new Version(1, 1, 6, 0),
            "2026-12-06T20:30:45Z",
            est);

        Assert.Equal("1.1.6", formatted.Version);
        Assert.Equal("0a93599", formatted.CommitShortSha);
        Assert.Equal("2026-12-06", formatted.BuildDateLocal);
        Assert.Equal("15:30:45", formatted.BuildTimeLocal);
        Assert.Equal("-05:00", formatted.UtcOffsetText);
        Assert.Equal("v1.1.6 (0a93599)", formatted.VersionBadgeText);
        Assert.Equal("Build: 2026-12-06 · 15:30:45 (-05:00)", formatted.BuildStampLine);

        // Verify the compiled MatrixCalmonical assembly actually carries the MSBuild BuildTimestampUtc metadata
        var live = BuildInfo.Current;
        Assert.False(string.IsNullOrWhiteSpace(live.Version));
        Assert.NotEqual("unknown", live.BuildDateLocal);
        Assert.NotEqual("unknown", live.BuildTimeLocal);
        Assert.DoesNotContain("unavailable", live.BuildStampLine, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BehaviorMode_CalmDefaultAndCanonicalUpstreamSwitch_AppliesAll16PresetsAccurately()
    {
        Assert.Equal(16, SaverConfig.CanonicalPresets.Count);
        Assert.Equal(16, SaverConfig.UpstreamCanonicalPresets.Count);

        for (int i = 0; i < SaverConfig.CanonicalPresets.Count; i++)
        {
            Assert.Equal(SaverConfig.CanonicalPresets[i].Preset, SaverConfig.UpstreamCanonicalPresets[i].Preset);
            Assert.Equal(SaverConfig.CanonicalPresets[i].Volumetric, SaverConfig.UpstreamCanonicalPresets[i].Volumetric);
        }

        var cfg = new SaverConfig();
        Assert.Equal(SaverBehaviorMode.Calm, cfg.BehaviorMode);
        Assert.Equal("operator", cfg.Preset);
        Assert.Equal(0.200, cfg.FallSpeed, precision: 3);
        Assert.Equal(0.50, cfg.Density, precision: 2);

        var lcd = MakeDisplay(tech: PanelTech.LCD);
        var oled = MakeDisplay(tech: PanelTech.OLED);

        var calmProf = ShaderProfileBuilder.Build(cfg, lcd);
        Assert.Contains("canonicalRipple=0", calmProf.QueryString);
        Assert.Contains("rippleThickness=0.38", calmProf.QueryString);

        // Switch to 1:1 Canonical mode
        cfg.BehaviorMode = SaverBehaviorMode.Canonical;
        cfg.ApplyPresetDefaults("operator");
        Assert.Equal(0.600, cfg.FallSpeed, precision: 3);
        Assert.Equal(1.00, cfg.Density, precision: 2);
        Assert.Equal(0.60, cfg.BloomSize, precision: 2);
        Assert.Equal(0.75, cfg.BloomStrength, precision: 2);
        Assert.Equal(0.75, cfg.RippleIntensity, precision: 2);

        var canonProf = ShaderProfileBuilder.Build(cfg, lcd);
        Assert.Contains("canonicalRipple=1", canonProf.QueryString);
        Assert.Contains("rippleThickness=0.2", canonProf.QueryString);
        Assert.Equal(0.75, canonProf.BloomStrength, precision: 3);

        // OLED protection still caps bloom & luminance even in Canonical mode
        var canonOledProf = ShaderProfileBuilder.Build(cfg, oled);
        Assert.Equal(ProtectionMode.Oled2dLissajousOrbit, canonOledProf.ProtectionMode);
        Assert.Equal(0.22, canonOledProf.BloomStrength, precision: 3);
        Assert.Equal(0.52, canonOledProf.BrightnessGain, precision: 3);

        // Volumetric Resurrections character presets (trinity, morpheus, bugs) use 3D drift on OLED
        foreach (string volPreset in new[] { "3d", "trinity", "morpheus", "bugs" })
        {
            cfg.ApplyPresetDefaults(volPreset);
            var volOled = ShaderProfileBuilder.Build(cfg, oled);
            Assert.True(volOled.Volumetric);
            Assert.Equal(ProtectionMode.Oled3dVolumetricDrift, volOled.ProtectionMode);
        }

        // Animatrix presets (second_renaissance, beyond, detective_noir) use 2D Lissajous orbit on OLED
        foreach (string animatrixPreset in new[] { "second_renaissance", "beyond", "detective_noir" })
        {
            cfg.BehaviorMode = SaverBehaviorMode.Calm;
            cfg.ApplyPresetDefaults(animatrixPreset);
            var animOled = ShaderProfileBuilder.Build(cfg, oled);
            Assert.False(animOled.Volumetric);
            Assert.Equal(ProtectionMode.Oled2dLissajousOrbit, animOled.ProtectionMode);
        }

        cfg.ApplyPresetDefaults("detective_noir");
        Assert.True(cfg.GlyphFlip);
    }

    [Fact]
    public void EmbeddedEngineBundle_IncludesAnimatrixPresetsAndCanonicalRippleBranch()
    {
        var asm = typeof(EngineExtractor).Assembly;
        using var stream = asm.GetManifestResourceStream("MatrixCalmonical.Assets.EngineBundle.zip");
        Assert.NotNull(stream);

        using var archive = new ZipArchive(stream!, ZipArchiveMode.Read);
        static string ReadEntry(ZipArchive zip, string name)
        {
            var entry = zip.GetEntry(name);
            Assert.NotNull(entry);
            using var sr = new StreamReader(entry!.Open(), Encoding.UTF8);
            return sr.ReadToEnd();
        }

        string configJs = ReadEntry(archive, "js/config.js");
        Assert.Contains("second_renaissance:", configJs);
        Assert.Contains("beyond:", configJs);
        Assert.Contains("detective_noir:", configJs);
        Assert.Contains("canonicalRipple:", configJs);

        string glslRipple = ReadEntry(archive, "shaders/glsl/rainPass.effect.frag.glsl");
        Assert.Contains("canonicalRipple > 0.5", glslRipple);

        string wgslRain = ReadEntry(archive, "shaders/wgsl/rainPass.wgsl");
        Assert.Contains("config.canonicalRipple > 0.5", wgslRain);
    }

    [Fact]
    public void LegacyMatrixCanonicalMigration_MigratesConfigAndUnregistersLegacyScr()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"mc_leg_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string primaryPath = Path.Combine(tempDir, "MatrixCalmonical", "config.json");
            string legacyPath = Path.Combine(tempDir, "MatrixCanonical", "config.json");
            Directory.CreateDirectory(Path.GetDirectoryName(legacyPath)!);

            var legacyCfg = new SaverConfig
            {
                Preset = "second_renaissance",
                BehaviorMode = SaverBehaviorMode.Canonical,
                CustomHueDegrees = 42.0,
                UseCustomColor = true
            };
            legacyCfg.SaveToPath(legacyPath);

            var loaded = SaverConfig.LoadWithLegacyFallback(primaryPath, legacyPath);
            Assert.Equal("second_renaissance", loaded.Preset);
            Assert.Equal(SaverBehaviorMode.Canonical, loaded.BehaviorMode);
            Assert.True(loaded.UseCustomColor);
            Assert.True(File.Exists(primaryPath));

#if WINDOWS
            var store = new InMemoryRegistryStore();
            store.SetString("SCRNSAVE.EXE", @"C:\Users\nonlinearsugar\AppData\Local\MatrixCanonical\MatrixCanonical.scr");
            store.SetString("ScreenSaveActive", "1");

            Assert.True(ScreensaverInstaller.IsLegacyMatrixCanonicalPath(store.GetString("SCRNSAVE.EXE")));
            Assert.False(ScreensaverInstaller.IsInstalledForCurrentUser(store));

            var uninst = ScreensaverInstaller.UninstallCurrentUser(Path.Combine(tempDir, "MatrixCalmonical.scr"), store);
            Assert.True(uninst.Success);
            Assert.Null(store.GetString("SCRNSAVE.EXE"));
            Assert.Equal("0", store.GetString("ScreenSaveActive"));
#endif
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Theory]
    [InlineData(new[] { "--wizard" }, true)]
    [InlineData(new[] { "--demo" }, true)]
    [InlineData(new[] { "--WIZARD" }, true)]
    [InlineData(new[] { "/c" }, false)]
    public void ParseArguments_WizardAndDemoFlags_OpenConfigWindowInWizardMode(string[] args, bool expectedWizard)
    {
        var parsed = Program.ParseArguments(args);
        Assert.Equal(Program.LaunchMode.Config, parsed.Mode);
        Assert.Equal(expectedWizard, parsed.OpenWizard);
    }

    [Fact]
    public void SaverConfig_FirstRunCompleted_DefaultsFalseAndPersistsRoundTrip()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"mc_firstrun_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string cfgPath = Path.Combine(tempDir, "config.json");
            var fresh = new SaverConfig();
            Assert.False(fresh.FirstRunCompleted);

            fresh.FirstRunCompleted = true;
            fresh.SaveToPath(cfgPath);

            var reloaded = SaverConfig.LoadFromPath(cfgPath);
            Assert.True(reloaded.FirstRunCompleted);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void DemoWizardCatalog_PresetsFiltersRotationAndApplyToConfig_WorkDeterministically()
    {
        // Every canonical preset must be represented in the wizard catalog
        var canonicalIds = SaverConfig.CanonicalPresets.Select(p => p.Preset).OrderBy(s => s).ToArray();
        var wizardPresetIds = DemoWizardCatalog.PresetOptions.Select(p => p.Id).OrderBy(s => s).ToArray();
        Assert.Equal(canonicalIds, wizardPresetIds);

        // Category filters cover all 16 presets cleanly
        Assert.Equal(16, DemoWizardCatalog.GetPresetsForFilter("All").Count);
        Assert.Equal(5, DemoWizardCatalog.GetPresetsForFilter("Films").Count);
        Assert.Equal(3, DemoWizardCatalog.GetPresetsForFilter("Animatrix").Count);
        Assert.Equal(4, DemoWizardCatalog.GetPresetsForFilter("3D").Count);
        Assert.Equal(5, DemoWizardCatalog.GetPresetsForFilter("Variants").Count);

        // StepRotation wraps forward and backward deterministically
        var state = new DemoWizardState { CurrentStep = WizardStepId.Pacing, PacingId = "calm_default" };
        Assert.Equal("zen_stillness", DemoWizardCatalog.StepRotation(state, +1)?.Id);
        Assert.Equal("canonical_film", DemoWizardCatalog.StepRotation(state, +1)?.Id);
        Assert.Equal("overclocked_surge", DemoWizardCatalog.StepRotation(state, +1)?.Id);
        Assert.Equal("calm_default", DemoWizardCatalog.StepRotation(state, +1)?.Id);
        Assert.Equal("overclocked_surge", DemoWizardCatalog.StepRotation(state, -1)?.Id);

        // ApplyToConfig: Canonical Film + Operator -> authentic 1:1 upstream speed & density
        var canonicalState = new DemoWizardState
        {
            PacingId = "canonical_film",
            PresetId = "operator",
            ScaleGlowId = "calibrated_default",
            ColorId = "preset_authentic",
            OledPowerId = "auto_smart"
        };
        var cfg = new SaverConfig();
        bool simOled = DemoWizardCatalog.ApplyToConfig(canonicalState, cfg);
        Assert.False(simOled);
        Assert.Equal(SaverBehaviorMode.Canonical, cfg.BehaviorMode);
        Assert.Equal(0.600, cfg.FallSpeed, precision: 3);
        Assert.Equal(1.00, cfg.Density, precision: 2);
        Assert.False(cfg.UseCustomColor);

        // ApplyToConfig: Zen Stillness + Beyond + Fine Terminal + Phosphor Halo + Force OLED All + Sleep 30m
        var displays = new[]
        {
            MakeDisplay(monitorKey: "MON\\A", tech: PanelTech.LCD),
            MakeDisplay(monitorKey: "MON\\B", tech: PanelTech.OLED)
        };
        var customState = new DemoWizardState
        {
            PacingId = "zen_stillness",
            PresetId = "beyond",
            ScaleGlowId = "fine_terminal",
            ColorId = "amber_terminal",
            FontOverride = "coptic",
            MirrorGlyphsOverride = true,
            OledPowerId = "oled_force_all",
            BlankMinutes = 30
        };
        bool simOledAll = DemoWizardCatalog.ApplyToConfig(customState, cfg, displays);
        Assert.True(simOledAll);
        Assert.Equal(SaverBehaviorMode.Calm, cfg.BehaviorMode);
        Assert.Equal("beyond", cfg.Preset);
        Assert.True(cfg.UseCustomColor);
        Assert.Equal(42.0, cfg.CustomHueDegrees);
        Assert.Equal("coptic", cfg.FontOverride);
        Assert.True(cfg.GlyphFlip);
        Assert.Equal(30, cfg.BlankAfterMinutes);
        Assert.Equal(MonitorPanelOverride.ForceOLED, cfg.MonitorOverrides["MON\\A"]);
        Assert.Equal(MonitorPanelOverride.ForceOLED, cfg.MonitorOverrides["MON\\B"]);

        // Summary rows & FromConfig round-trip (7 rows including 100% local Audio & Soundtrack)
        customState.AudioChoiceId = "local_library";
        customState.AudioReactiveRain = true;
        customState.ShowNowPlayingHud = true;
        DemoWizardCatalog.ApplyToConfig(customState, cfg, displays);
        Assert.Equal(AudioSourceMode.LocalMusicLibrary, cfg.AudioMode);
        Assert.True(cfg.AudioReactiveRain);
        Assert.True(cfg.ShowNowPlayingHud);

        var summary = DemoWizardCatalog.BuildSummaryRows(customState, cfg);
        Assert.Equal(7, summary.Count);
        Assert.Contains(summary, r => r.Label == "Visual World" && r.Value.Contains("Beyond", StringComparison.Ordinal));
        Assert.Contains(summary, r => r.Label == "Audio & Soundtrack" && r.Value.Contains("Local Music Collection", StringComparison.Ordinal));
        Assert.Contains(summary, r => r.Label == "Monitor Sleep Timer" && r.Value.Contains("30 min", StringComparison.Ordinal));

        var recovered = DemoWizardState.FromConfig(cfg);
        Assert.Equal("zen_stillness", recovered.PacingId);
        Assert.Equal("beyond", recovered.PresetId);
        Assert.Equal("amber_terminal", recovered.ColorId);
        Assert.Equal(30, recovered.BlankMinutes);
        Assert.Equal("local_library", recovered.AudioChoiceId);
        Assert.True(recovered.AudioReactiveRain);
        Assert.True(recovered.ShowNowPlayingHud);
    }

    // -------------------------------------------------------------------------
    // 4. v1.6.0 Local Music Metadata Indexer, Per-Mode Pairing & Display Sleep
    // -------------------------------------------------------------------------

    [Fact]
    public void OfficialSoundtrackCatalog_All16ModesPairDistinctlyAndSupportPerModeLocalFiltersAndLegacyJsonMigration()
    {
        var cfg = new SaverConfig();
        Assert.Equal(AudioSourceMode.Off, cfg.AudioMode);
        Assert.True(cfg.RespectExistingAudio);
        Assert.False(cfg.AudioReactiveRain);
        Assert.False(cfg.ShowNowPlayingHud);

        // Operator Calm vs Canonical resolves Clubbed to Death vs Spybreak!/1999 OST
        var calmOp = OfficialSoundtrackCatalog.ResolveForMode(cfg, "operator");
        Assert.Equal("matrix_1999_clubbed", calmOp.OfficialEntry.Id);
        Assert.Equal(LocalModeFilterKind.AutoSoundtrackMatch, calmOp.EffectiveFilterKind);
        Assert.False(calmOp.IsOverridden);

        cfg.BehaviorMode = SaverBehaviorMode.Canonical;
        var canonOp = OfficialSoundtrackCatalog.ResolveForMode(cfg, "operator");
        Assert.Equal("matrix_1999_spybreak_ost", canonOp.OfficialEntry.Id);

        // Every one of the 16 canonical presets resolves valid local metadata keywords and bundled CC0 stems
        foreach (var preset in SaverConfig.CanonicalPresets)
        {
            var resolved = OfficialSoundtrackCatalog.ResolveForMode(cfg, preset.Preset);
            Assert.NotEmpty(resolved.OfficialEntry.TitleKeywords);
            Assert.NotEmpty(resolved.OfficialEntry.ArtistComposerKeywords);
            Assert.NotEmpty(resolved.OfficialEntry.FallbackGenreKeywords);
            Assert.StartsWith("audio/cc0_", resolved.EffectiveCc0Stem.RelativeBundleUrl, StringComparison.Ordinal);
        }

        // Per-mode local Album / Artist / Genre / CC0 override applies ONLY to the overridden preset
        cfg.PresetMusicOverrides["detective_noir"] = new PresetMusicOverride
        {
            FilterKind = LocalModeFilterKind.Album,
            FilterValue = "The Animatrix: The Album",
            CatalogEntryId = "reloaded_chateau",
            Cc0StemId = "lobby_breakbeat"
        };
        var noirResolved = OfficialSoundtrackCatalog.ResolveForMode(cfg, "detective_noir");
        Assert.True(noirResolved.IsOverridden);
        Assert.Equal(LocalModeFilterKind.Album, noirResolved.EffectiveFilterKind);
        Assert.Equal("The Animatrix: The Album", noirResolved.EffectiveFilterValue);
        Assert.Equal("reloaded_chateau", noirResolved.OfficialEntry.Id);
        Assert.Equal("lobby_breakbeat", noirResolved.EffectiveCc0Stem.Id);

        var beyondUnchanged = OfficialSoundtrackCatalog.ResolveForMode(cfg, "beyond");
        Assert.False(beyondUnchanged.IsOverridden);
        Assert.Equal("animatrix_beyond", beyondUnchanged.OfficialEntry.Id);

        // Global lock overrides across all 16 modes
        cfg.LockGlobalMusicSelection = true;
        cfg.GlobalMusicOverride = new PresetMusicOverride
        {
            FilterKind = LocalModeFilterKind.Artist,
            FilterValue = "Don Davis",
            CatalogEntryId = "revolutions_neodammerung"
        };
        Assert.Equal("revolutions_neodammerung", OfficialSoundtrackCatalog.ResolveForMode(cfg, "beyond").OfficialEntry.Id);
        Assert.Equal(LocalModeFilterKind.Artist, OfficialSoundtrackCatalog.ResolveForMode(cfg, "detective_noir").EffectiveFilterKind);

        // Backward-compatible v1.5.0 -> v1.6.0 JSON migration:
        // "OfficialCloudSoundtrack" must migrate safely to Off (preserving custom visual sliders);
        // "LocalByoa" must migrate seamlessly to LocalMusicLibrary.
        string tempDir = Path.Combine(Path.GetTempPath(), $"mc_v16_cfg_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string legacyCloudPath = Path.Combine(tempDir, "legacy_cloud.json");
            File.WriteAllText(legacyCloudPath, """
                {
                  "ConfigVersion": 3,
                  "Preset": "beyond",
                  "SymbolSizeDip": 16.5,
                  "AudioMode": "OfficialCloudSoundtrack",
                  "CloudProvider": "YouTubeMusic",
                  "AudioVolume": 1.8,
                  "AudioReactivityStrength": -0.5,
                  "PresetMusicOverrides": {
                    "unknown_fake_preset": { "CatalogEntryId": "reloaded_chateau" }
                  }
                }
                """, Encoding.UTF8);

            var migratedCloud = SaverConfig.LoadFromPath(legacyCloudPath);
            Assert.Equal("beyond", migratedCloud.Preset);
            Assert.Equal(16.5, migratedCloud.SymbolSizeDip);
            Assert.Equal(AudioSourceMode.Off, migratedCloud.AudioMode);
            Assert.Equal(1.0, migratedCloud.AudioVolume);
            Assert.Equal(0.10, migratedCloud.AudioReactivityStrength);
            Assert.False(migratedCloud.PresetMusicOverrides.ContainsKey("unknown_fake_preset"));

            string legacyByoaPath = Path.Combine(tempDir, "legacy_byoa.json");
            File.WriteAllText(legacyByoaPath, """
                {
                  "ConfigVersion": 3,
                  "AudioMode": "LocalByoa"
                }
                """, Encoding.UTF8);
            var migratedByoa = SaverConfig.LoadFromPath(legacyByoaPath);
            Assert.Equal(AudioSourceMode.LocalMusicLibrary, migratedByoa.AudioMode);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void LocalMusicLibraryIndexer_ExtractsHeadersAcrossFlacMp3M4aOggOpusWavWmaAndM3u8WithoutDecodingPayloads()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"mc_idx_fmt_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            // 1. FLAC with STREAMINFO (44.1 kHz, 4,410,000 samples = 100.0s), VORBIS_COMMENT, and a dummy PICTURE block
            string flacPath = Path.Combine(tempDir, "track01.flac");
            WriteSyntheticFlac(
                flacPath,
                sampleRate: 44100,
                totalSamples: 4_410_000,
                comments:
                [
                    "TITLE=Clubbed to Death (Kurayamino Variation)",
                    "ARTIST=Rob Dougan",
                    "ALBUM=The Matrix: Music From The Motion Picture",
                    "COMPOSER=Rob Dougan",
                    "GENRE=Trip-Hop",
                    "DATE=1999",
                    "TRACKNUMBER=04/13",
                    "DISCNUMBER=1/1"
                ]);
            var flac = LocalMusicLibraryIndexer.ExtractTrackMetadata(flacPath);
            Assert.True(flac.HasEmbeddedTags);
            Assert.Equal("Clubbed to Death (Kurayamino Variation)", flac.Title);
            Assert.Equal("Rob Dougan", flac.Artist);
            Assert.Equal("The Matrix: Music From The Motion Picture", flac.Album);
            Assert.Equal("Trip-Hop", flac.Genre);
            Assert.Equal(1999, flac.Year);
            Assert.Equal(4, flac.TrackNumber);
            Assert.Equal(1, flac.DiscNumber);
            Assert.Equal(100.0, flac.DurationSeconds);
            Assert.Equal("> LOCAL // Rob Dougan — Clubbed to Death (Kurayamino Variation) [The Matrix: Music From The Motion Picture]", flac.FormatNowPlayingHud());

            // 2. MP3 with ID3v2.3 UTF-16 BOM text frames, dummy APIC cover-art frame, and numeric "(24)" genre -> "Soundtrack"
            string mp3V23Path = Path.Combine(tempDir, "track02.mp3");
            WriteSyntheticMp3Id3v23(
                mp3V23Path,
                title: "Spybreak! (Short One)",
                artist: "Propellerheads",
                album: "The Matrix: Music From The Motion Picture",
                genre: "(24)",
                year: "1999",
                track: "7/13");
            var mp3V23 = LocalMusicLibraryIndexer.ExtractTrackMetadata(mp3V23Path);
            Assert.True(mp3V23.HasEmbeddedTags);
            Assert.Equal("Spybreak! (Short One)", mp3V23.Title);
            Assert.Equal("Propellerheads", mp3V23.Artist);
            Assert.Equal("Soundtrack", mp3V23.Genre);
            Assert.Equal(1999, mp3V23.Year);
            Assert.Equal(7, mp3V23.TrackNumber);

            // 3. MP3 with ID3v2.4 synchsafe UTF-8 frames + TLEN
            string mp3V24Path = Path.Combine(tempDir, "track03.mp3");
            WriteSyntheticMp3Id3v24(
                mp3V24Path,
                title: "Hands Around My Throat",
                artist: "Death in Vegas",
                album: "The Animatrix: The Album",
                genre: "Trip-Hop",
                tlenMs: "185000");
            var mp3V24 = LocalMusicLibraryIndexer.ExtractTrackMetadata(mp3V24Path);
            Assert.Equal("Hands Around My Throat", mp3V24.Title);
            Assert.Equal("Death in Vegas", mp3V24.Artist);
            Assert.Equal("The Animatrix: The Album", mp3V24.Album);
            Assert.Equal(185.0, mp3V24.DurationSeconds);

            // 4. MP3 with ID3v1.1 128-byte footer only
            string mp3V1Path = Path.Combine(tempDir, "track04.mp3");
            WriteSyntheticMp3Id3v1Only(mp3V1Path, "Prime Audio Soup", "Meat Beat Manifesto", "The Matrix OST", "1999", trackNo: 5, genreByte: 24);
            var mp3V1 = LocalMusicLibraryIndexer.ExtractTrackMetadata(mp3V1Path);
            Assert.True(mp3V1.HasEmbeddedTags);
            Assert.Equal("Prime Audio Soup", mp3V1.Title);
            Assert.Equal("Meat Beat Manifesto", mp3V1.Artist);
            Assert.Equal("The Matrix OST", mp3V1.Album);
            Assert.Equal(1999, mp3V1.Year);
            Assert.Equal(5, mp3V1.TrackNumber);
            Assert.Equal("Soundtrack", mp3V1.Genre);

            // 5. M4A (ISO BMFF moov -> mvhd + udta -> meta -> ilst + skipped covr)
            string m4aPath = Path.Combine(tempDir, "track05.m4a");
            WriteSyntheticM4a(
                m4aPath,
                title: "Masters of the Universe",
                artist: "Juno Reactor",
                album: "The Animatrix: The Album",
                composer: "Ben Watkins",
                genre: "Ambient",
                year: "2003",
                trackNo: 9,
                durationSec: 212);
            var m4a = LocalMusicLibraryIndexer.ExtractTrackMetadata(m4aPath);
            Assert.True(m4a.HasEmbeddedTags);
            Assert.Equal("Masters of the Universe", m4a.Title);
            Assert.Equal("Juno Reactor", m4a.Artist);
            Assert.Equal("The Animatrix: The Album", m4a.Album);
            Assert.Equal("Ben Watkins", m4a.Composer);
            Assert.Equal("Ambient", m4a.Genre);
            Assert.Equal(2003, m4a.Year);
            Assert.Equal(9, m4a.TrackNumber);
            Assert.Equal(212.0, m4a.DurationSeconds);

            // 6. OGG Vorbis & Opus
            string oggPath = Path.Combine(tempDir, "track06.ogg");
            WriteSyntheticOggOrOpus(oggPath, isOpus: false,
            [
                "TITLE=Mona Lisa Overdrive",
                "ARTIST=Juno Reactor",
                "COMPOSER=Don Davis",
                "ALBUM=The Matrix Reloaded: The Album",
                "GENRE=Techno"
            ]);
            var ogg = LocalMusicLibraryIndexer.ExtractTrackMetadata(oggPath);
            Assert.Equal("Mona Lisa Overdrive", ogg.Title);
            Assert.Equal("Don Davis", ogg.Composer);
            Assert.Equal("Techno", ogg.Genre);

            string opusPath = Path.Combine(tempDir, "track07.opus");
            WriteSyntheticOggOrOpus(opusPath, isOpus: true,
            [
                "TITLE=The Dojo",
                "ARTIST=Johnny Klimek & Tom Tykwer",
                "ALBUM=The Matrix Resurrections",
                "GENRE=Electronic"
            ]);
            var opus = LocalMusicLibraryIndexer.ExtractTrackMetadata(opusPath);
            Assert.Equal("The Dojo", opus.Title);
            Assert.Equal("Johnny Klimek & Tom Tykwer", opus.Artist);

            // 7. WAV (RIFF WAVE fmt + data + LIST INFO)
            string wavPath = Path.Combine(tempDir, "track08.wav");
            WriteSyntheticWavInfo(wavPath, "Trinity Infinity", "Don Davis", "The Matrix Score", "Orchestral", "1999", "2", byteRate: 176_400, dataSize: 882_000);
            var wav = LocalMusicLibraryIndexer.ExtractTrackMetadata(wavPath);
            Assert.True(wav.HasEmbeddedTags);
            Assert.Equal("Trinity Infinity", wav.Title);
            Assert.Equal("Don Davis", wav.Artist);
            Assert.Equal("The Matrix Score", wav.Album);
            Assert.Equal("Orchestral", wav.Genre);
            Assert.Equal(1999, wav.Year);
            Assert.Equal(2, wav.TrackNumber);
            Assert.Equal(5.0, wav.DurationSeconds);

            // 8. WMA (ASF Header + File Properties + Content Description + Extended Content Description)
            string wmaPath = Path.Combine(tempDir, "track09.wma");
            WriteSyntheticAsfWma(wmaPath, "Navras", "Juno Reactor vs. Don Davis", "The Matrix Revolutions", "Orchestral", 2003, durationSec: 548);
            var wma = LocalMusicLibraryIndexer.ExtractTrackMetadata(wmaPath);
            Assert.True(wma.HasEmbeddedTags);
            Assert.Equal("Navras", wma.Title);
            Assert.Equal("Juno Reactor vs. Don Davis", wma.Artist);
            Assert.Equal("The Matrix Revolutions", wma.Album);
            Assert.Equal("Orchestral", wma.Genre);
            Assert.Equal(2003, wma.Year);
            Assert.Equal(548.0, wma.DurationSeconds);

            // 9. M3U8 playlist resolution + Incremental Fingerprint Cache + Tag-Based Per-Mode Pairing
            string m3u8Path = Path.Combine(tempDir, "animatrix_picks.m3u8");
            File.WriteAllText(m3u8Path, """
                #EXTM3U
                #EXTINF:185,Death in Vegas - Hands Around My Throat
                track03.mp3
                #EXTINF:212,Juno Reactor - Masters of the Universe
                track05.m4a
                missing_nonexistent.flac
                """, Encoding.UTF8);

            string cacheFile = Path.Combine(tempDir, "index-cache.json");
            var coldSnap = LocalMusicLibraryIndexer.ScanLibrary(tempDir, cacheFile);
            Assert.Equal(9, coldSnap.Tracks.Count);
            Assert.Single(coldSnap.PlaylistFiles);
            Assert.Equal(9, coldSnap.ParsedHeaders);
            Assert.Equal(0, coldSnap.CacheHits);
            Assert.True(coldSnap.Albums.Count >= 5);
            Assert.True(coldSnap.Artists.Count >= 6);
            Assert.True(coldSnap.Genres.Count >= 4);
            Assert.Equal(9, OfficialSoundtrackCatalog.CountMatrixUniverseTracks(coldSnap.Tracks));

            // Second scan hits persistent fingerprint cache (0 binary header re-reads)
            var warmSnap = LocalMusicLibraryIndexer.ScanLibrary(tempDir, cacheFile);
            Assert.Equal(9, warmSnap.Tracks.Count);
            Assert.Equal(0, warmSnap.ParsedHeaders);
            Assert.Equal(9, warmSnap.CacheHits);

            // Touching a single file re-parses ONLY that 1 file while keeping 8 cache hits
            File.SetLastWriteTimeUtc(flacPath, DateTime.UtcNow.AddMinutes(2));
            var deltaSnap = LocalMusicLibraryIndexer.ScanLibrary(tempDir, cacheFile);
            Assert.Equal(1, deltaSnap.ParsedHeaders);
            Assert.Equal(8, deltaSnap.CacheHits);

            // Tag-based mode pairing matches generic filenames ("track01.flac", "track03.mp3", "track05.m4a") by embedded tags!
            var cfg = new SaverConfig
            {
                AudioMode = AudioSourceMode.LocalMusicLibrary,
                LocalAudioPath = tempDir,
                ShuffleLocalAudio = false
            };

            cfg.BehaviorMode = SaverBehaviorMode.Calm;
            var opCalm = OfficialSoundtrackCatalog.ResolveLocalPlaylistForMode(cfg, warmSnap, "operator");
            Assert.Equal("Clubbed to Death (Kurayamino Variation)", opCalm.OrderedTracks[0].Title);
            Assert.True(opCalm.DirectSoundtrackMatches >= 1);

            cfg.BehaviorMode = SaverBehaviorMode.Canonical;
            var opCanon = OfficialSoundtrackCatalog.ResolveLocalPlaylistForMode(cfg, warmSnap, "operator");
            Assert.Equal("Spybreak! (Short One)", opCanon.OrderedTracks[0].Title);

            var noirAuto = OfficialSoundtrackCatalog.ResolveLocalPlaylistForMode(cfg, warmSnap, "detective_noir");
            Assert.Equal("Hands Around My Throat", noirAuto.OrderedTracks[0].Title);

            var beyondAuto = OfficialSoundtrackCatalog.ResolveLocalPlaylistForMode(cfg, warmSnap, "beyond");
            Assert.Equal("Masters of the Universe", beyondAuto.OrderedTracks[0].Title);

            // Per-mode Album, Artist, Genre, and .m3u8 Playlist overrides
            cfg.PresetMusicOverrides["beyond"] = new PresetMusicOverride
            {
                FilterKind = LocalModeFilterKind.PlaylistOrPath,
                FilterValue = m3u8Path
            };
            var beyondM3u = OfficialSoundtrackCatalog.ResolveLocalPlaylistForMode(cfg, warmSnap, "beyond");
            Assert.Equal(2, beyondM3u.OrderedTracks.Count);
            Assert.Equal("Hands Around My Throat", beyondM3u.OrderedTracks[0].Title);
            Assert.Equal("Masters of the Universe", beyondM3u.OrderedTracks[1].Title);

            cfg.PresetMusicOverrides["paradise"] = new PresetMusicOverride
            {
                FilterKind = LocalModeFilterKind.Artist,
                FilterValue = "Don Davis"
            };
            var paradiseArtist = OfficialSoundtrackCatalog.ResolveLocalPlaylistForMode(cfg, warmSnap, "paradise");
            Assert.All(paradiseArtist.OrderedTracks, t =>
                Assert.Contains("Don Davis", $"{t.Artist} {t.Composer}", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

#if WINDOWS
    [Fact]
    public void SaverForm_TryParseDisplayPowerStateMessage_DetectsMonitorSleepWakeSuspendAndIgnoresLaptopDimming()
    {
        IntPtr buf = Marshal.AllocHGlobal(24);
        try
        {
            void WritePowerSetting(Guid guid, int state)
            {
                Marshal.StructureToPtr(guid, buf, fDeleteOld: false);
                Marshal.WriteInt32(buf, 16, 4);
                Marshal.WriteInt32(buf, 20, state);
            }

            // 1. GUID_CONSOLE_DISPLAY_STATE: 0 = Off, 1 = On, 2 = Dimmed (ignored so screensaver doesn't falsely sleep on dim)
            WritePowerSetting(NativeWin32.GUID_CONSOLE_DISPLAY_STATE, 0);
            Assert.True(SaverForm.TryParseDisplayPowerStateMessage(
                NativeWin32.WM_POWERBROADCAST, new IntPtr(NativeWin32.PBT_POWERSETTINGCHANGE), buf, out bool isOff));
            Assert.True(isOff);

            WritePowerSetting(NativeWin32.GUID_CONSOLE_DISPLAY_STATE, 1);
            Assert.True(SaverForm.TryParseDisplayPowerStateMessage(
                NativeWin32.WM_POWERBROADCAST, new IntPtr(NativeWin32.PBT_POWERSETTINGCHANGE), buf, out isOff));
            Assert.False(isOff);

            WritePowerSetting(NativeWin32.GUID_CONSOLE_DISPLAY_STATE, 2);
            Assert.False(SaverForm.TryParseDisplayPowerStateMessage(
                NativeWin32.WM_POWERBROADCAST, new IntPtr(NativeWin32.PBT_POWERSETTINGCHANGE), buf, out _));

            // 2. GUID_SESSION_DISPLAY_STATUS & GUID_MONITOR_POWER_ON
            WritePowerSetting(NativeWin32.GUID_SESSION_DISPLAY_STATUS, 0);
            Assert.True(SaverForm.TryParseDisplayPowerStateMessage(
                NativeWin32.WM_POWERBROADCAST, new IntPtr(NativeWin32.PBT_POWERSETTINGCHANGE), buf, out isOff));
            Assert.True(isOff);

            WritePowerSetting(NativeWin32.GUID_MONITOR_POWER_ON, 1);
            Assert.True(SaverForm.TryParseDisplayPowerStateMessage(
                NativeWin32.WM_POWERBROADCAST, new IntPtr(NativeWin32.PBT_POWERSETTINGCHANGE), buf, out isOff));
            Assert.False(isOff);

            // Unrelated GUID must return false
            WritePowerSetting(Guid.NewGuid(), 0);
            Assert.False(SaverForm.TryParseDisplayPowerStateMessage(
                NativeWin32.WM_POWERBROADCAST, new IntPtr(NativeWin32.PBT_POWERSETTINGCHANGE), buf, out _));

            // 3. System suspend (PBT_APMSUSPEND) immediately triggers display-off silence
            Assert.True(SaverForm.TryParseDisplayPowerStateMessage(
                NativeWin32.WM_POWERBROADCAST, new IntPtr(NativeWin32.PBT_APMSUSPEND), IntPtr.Zero, out isOff));
            Assert.True(isOff);

            // 4. WM_SYSCOMMAND + SC_MONITORPOWER (2 = power off, 1 = low power, -1 = power on)
            Assert.True(SaverForm.TryParseDisplayPowerStateMessage(
                NativeWin32.WM_SYSCOMMAND, new IntPtr(NativeWin32.SC_MONITORPOWER), new IntPtr(2), out isOff));
            Assert.True(isOff);

            Assert.True(SaverForm.TryParseDisplayPowerStateMessage(
                NativeWin32.WM_SYSCOMMAND, new IntPtr(NativeWin32.SC_MONITORPOWER), new IntPtr(-1), out isOff));
            Assert.False(isOff);
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }
#endif

    private static void WriteSyntheticFlac(string path, int sampleRate, long totalSamples, string[] comments)
    {
        using var fs = File.Create(path);
        fs.Write("fLaC"u8);

        // Block 0: STREAMINFO (type 0, length 34)
        byte[] si = new byte[34];
        si[10] = (byte)((sampleRate >> 12) & 0xFF);
        si[11] = (byte)((sampleRate >> 4) & 0xFF);
        si[12] = (byte)(((sampleRate & 0x0F) << 4) | 0x02); // 2ch
        si[13] = (byte)((totalSamples >> 32) & 0x0F);
        si[14] = (byte)((totalSamples >> 24) & 0xFF);
        si[15] = (byte)((totalSamples >> 16) & 0xFF);
        si[16] = (byte)((totalSamples >> 8) & 0xFF);
        si[17] = (byte)(totalSamples & 0xFF);
        fs.Write([0x00, 0x00, 0x00, 34]);
        fs.Write(si);

        // Block 1: Dummy PICTURE block (type 6, 512 bytes) to verify Seek-skipping
        fs.Write([0x06, 0x00, 0x02, 0x00]);
        fs.Write(new byte[512]);

        // Block 2 (last): VORBIS_COMMENT (type 0x80 | 4)
        byte[] vc = BuildVorbisCommentPayload(comments);
        fs.Write([(byte)(0x80 | 4), (byte)((vc.Length >> 16) & 0xFF), (byte)((vc.Length >> 8) & 0xFF), (byte)(vc.Length & 0xFF)]);
        fs.Write(vc);
    }

    private static byte[] BuildVorbisCommentPayload(string[] comments)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        byte[] vendor = "MatrixCalmonicalTest"u8.ToArray();
        bw.Write((uint)vendor.Length);
        bw.Write(vendor);
        bw.Write((uint)comments.Length);
        foreach (string c in comments)
        {
            byte[] b = Encoding.UTF8.GetBytes(c);
            bw.Write((uint)b.Length);
            bw.Write(b);
        }
        bw.Flush();
        return ms.ToArray();
    }

    private static void WriteSyntheticMp3Id3v23(string path, string title, string artist, string album, string genre, string year, string track)
    {
        using var frames = new MemoryStream();
        void AddUtf16Frame(string id, string val)
        {
            byte[] strBytes = Encoding.Unicode.GetBytes(val);
            int payloadLen = 1 + 2 + strBytes.Length; // enc(1) + BOM(2) + UTF-16LE
            frames.Write(Encoding.ASCII.GetBytes(id));
            Span<byte> sz = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(sz, payloadLen);
            frames.Write(sz);
            frames.Write([0x00, 0x00]); // flags
            frames.WriteByte(1); // UTF-16 with BOM
            frames.Write([0xFF, 0xFE]);
            frames.Write(strBytes);
        }

        AddUtf16Frame("TIT2", title);
        AddUtf16Frame("TPE1", artist);
        AddUtf16Frame("TALB", album);
        AddUtf16Frame("TCON", genre);
        AddUtf16Frame("TYER", year);
        AddUtf16Frame("TRCK", track);

        // Dummy APIC cover-art frame (256 bytes) to verify fast Seek skip
        frames.Write("APIC"u8);
        frames.Write([0x00, 0x00, 0x01, 0x00, 0x00, 0x00]);
        frames.Write(new byte[256]);

        byte[] body = frames.ToArray();
        using var fs = File.Create(path);
        fs.Write("ID3"u8);
        fs.Write([0x03, 0x00, 0x00]);
        WriteSynchsafe28(fs, body.Length);
        fs.Write(body);
    }

    private static void WriteSyntheticMp3Id3v24(string path, string title, string artist, string album, string genre, string tlenMs)
    {
        using var frames = new MemoryStream();
        void AddUtf8Frame(string id, string val)
        {
            byte[] strBytes = Encoding.UTF8.GetBytes(val);
            int payloadLen = 1 + strBytes.Length;
            frames.Write(Encoding.ASCII.GetBytes(id));
            WriteSynchsafe28(frames, payloadLen);
            frames.Write([0x00, 0x00]);
            frames.WriteByte(3); // UTF-8
            frames.Write(strBytes);
        }

        AddUtf8Frame("TIT2", title);
        AddUtf8Frame("TPE1", artist);
        AddUtf8Frame("TALB", album);
        AddUtf8Frame("TCON", genre);
        AddUtf8Frame("TLEN", tlenMs);

        byte[] body = frames.ToArray();
        using var fs = File.Create(path);
        fs.Write("ID3"u8);
        fs.Write([0x04, 0x00, 0x00]);
        WriteSynchsafe28(fs, body.Length);
        fs.Write(body);
    }

    private static void WriteSynchsafe28(Stream s, int val)
    {
        s.WriteByte((byte)((val >> 21) & 0x7F));
        s.WriteByte((byte)((val >> 14) & 0x7F));
        s.WriteByte((byte)((val >> 7) & 0x7F));
        s.WriteByte((byte)(val & 0x7F));
    }

    private static void WriteSyntheticMp3Id3v1Only(string path, string title, string artist, string album, string year, byte trackNo, byte genreByte)
    {
        using var fs = File.Create(path);
        fs.Write(new byte[64]); // dummy MPEG frame bytes
        byte[] tag = new byte[128];
        tag[0] = (byte)'T'; tag[1] = (byte)'A'; tag[2] = (byte)'G';
        Encoding.Latin1.GetBytes(title).CopyTo(tag, 3);
        Encoding.Latin1.GetBytes(artist).CopyTo(tag, 33);
        Encoding.Latin1.GetBytes(album).CopyTo(tag, 63);
        Encoding.Latin1.GetBytes(year).CopyTo(tag, 93);
        tag[125] = 0;
        tag[126] = trackNo;
        tag[127] = genreByte;
        fs.Write(tag);
    }

    private static void WriteSyntheticM4a(
        string path, string title, string artist, string album, string composer, string genre, string year, ushort trackNo, uint durationSec)
    {
        static byte[] Box(string fourCc, params byte[][] children)
        {
            int len = 8 + children.Sum(c => c.Length);
            byte[] buf = new byte[len];
            BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(0, 4), (uint)len);
            Encoding.Latin1.GetBytes(fourCc).CopyTo(buf, 4);
            int pos = 8;
            foreach (byte[] c in children)
            {
                c.CopyTo(buf, pos);
                pos += c.Length;
            }
            return buf;
        }

        static byte[] TextIlstItem(string fourCc, string val)
        {
            byte[] str = Encoding.UTF8.GetBytes(val);
            byte[] dataHdr = new byte[8 + str.Length];
            BinaryPrimitives.WriteUInt32BigEndian(dataHdr.AsSpan(0, 4), 1u); // UTF-8 type
            str.CopyTo(dataHdr, 8);
            return Box(fourCc, Box("data", dataHdr));
        }

        byte[] trknPayload = new byte[8 + 8];
        BinaryPrimitives.WriteUInt16BigEndian(trknPayload.AsSpan(8 + 2, 2), trackNo);
        byte[] trknBox = Box("trkn", Box("data", trknPayload));
        byte[] covrBox = Box("covr", new byte[128]); // skipped cover art

        byte[] ilst = Box("ilst",
            TextIlstItem("\u00A9nam", title),
            TextIlstItem("\u00A9ART", artist),
            TextIlstItem("\u00A9alb", album),
            TextIlstItem("\u00A9wrt", composer),
            TextIlstItem("\u00A9gen", genre),
            TextIlstItem("\u00A9day", year),
            trknBox,
            covrBox);

        byte[] meta = Box("meta", new byte[4], ilst);
        byte[] udta = Box("udta", meta);

        byte[] mvhdBody = new byte[24];
        BinaryPrimitives.WriteUInt32BigEndian(mvhdBody.AsSpan(12, 4), 1000u);
        BinaryPrimitives.WriteUInt32BigEndian(mvhdBody.AsSpan(16, 4), durationSec * 1000u);
        byte[] mvhd = Box("mvhd", mvhdBody);

        byte[] moov = Box("moov", mvhd, udta);
        File.WriteAllBytes(path, moov);
    }

    private static void WriteSyntheticOggOrOpus(string path, bool isOpus, string[] comments)
    {
        static void WriteOggPage(Stream s, byte[] packet)
        {
            s.Write("OggS"u8);
            s.Write(new byte[22]); // version..page_segments header fields
            int fullSegs = packet.Length / 255;
            int lastSeg = packet.Length % 255;
            int totalSegs = fullSegs + 1;
            s.WriteByte((byte)totalSegs);
            for (int i = 0; i < fullSegs; i++) s.WriteByte(255);
            s.WriteByte((byte)lastSeg);
            s.Write(packet);
        }

        using var fs = File.Create(path);
        WriteOggPage(fs, isOpus ? "OpusHead\x01\x02"u8.ToArray() : "\x01vorbis\x00\x00\x00\x00"u8.ToArray());

        byte[] vc = BuildVorbisCommentPayload(comments);
        byte[] prefix = isOpus ? "OpusTags"u8.ToArray() : [0x03, (byte)'v', (byte)'o', (byte)'r', (byte)'b', (byte)'i', (byte)'s'];
        byte[] pkt = new byte[prefix.Length + vc.Length];
        prefix.CopyTo(pkt, 0);
        vc.CopyTo(pkt, prefix.Length);
        WriteOggPage(fs, pkt);
    }

    private static void WriteSyntheticWavInfo(
        string path, string title, string artist, string album, string genre, string year, string track, uint byteRate, uint dataSize)
    {
        using var infoBody = new MemoryStream();
        infoBody.Write("INFO"u8);
        void AddSub(string id, string val)
        {
            byte[] b = Encoding.UTF8.GetBytes(val + "\0");
            infoBody.Write(Encoding.ASCII.GetBytes(id));
            Span<byte> sz = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(sz, (uint)b.Length);
            infoBody.Write(sz);
            infoBody.Write(b);
            if ((b.Length & 1) == 1) infoBody.WriteByte(0);
        }
        AddSub("INAM", title);
        AddSub("IART", artist);
        AddSub("IPRD", album);
        AddSub("IGNR", genre);
        AddSub("ICRD", year);
        AddSub("ITRK", track);
        byte[] listPayload = infoBody.ToArray();

        using var chunks = new MemoryStream();
        // fmt chunk (16 bytes)
        chunks.Write("fmt "u8);
        Span<byte> u32 = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(u32, 16u);
        chunks.Write(u32);
        byte[] fmt = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(fmt.AsSpan(8, 4), byteRate);
        chunks.Write(fmt);

        // LIST INFO chunk
        chunks.Write("LIST"u8);
        BinaryPrimitives.WriteUInt32LittleEndian(u32, (uint)listPayload.Length);
        chunks.Write(u32);
        chunks.Write(listPayload);

        // data chunk (small actual file with header declaring dataSize; put data last or write dataSize bytes)
        chunks.Write("data"u8);
        BinaryPrimitives.WriteUInt32LittleEndian(u32, dataSize);
        chunks.Write(u32);
        chunks.Write(new byte[dataSize]);

        byte[] allChunks = chunks.ToArray();
        using var fs = File.Create(path);
        fs.Write("RIFF"u8);
        BinaryPrimitives.WriteUInt32LittleEndian(u32, (uint)(4 + allChunks.Length));
        fs.Write(u32);
        fs.Write("WAVE"u8);
        fs.Write(allChunks);
    }

    private static void WriteSyntheticAsfWma(
        string path, string title, string artist, string album, string genre, int year, int durationSec)
    {
        static byte[] AsfObj(Guid guid, byte[] payload)
        {
            byte[] obj = new byte[24 + payload.Length];
            guid.TryWriteBytes(obj.AsSpan(0, 16));
            BinaryPrimitives.WriteUInt64LittleEndian(obj.AsSpan(16, 8), (ulong)obj.Length);
            payload.CopyTo(obj, 24);
            return obj;
        }

        // 1. File Properties (64-byte payload)
        byte[] fp = new byte[64];
        ulong playDur100Ns = (ulong)(durationSec + 2) * 10_000_000UL;
        BinaryPrimitives.WriteUInt64LittleEndian(fp.AsSpan(40, 8), playDur100Ns);
        BinaryPrimitives.WriteUInt64LittleEndian(fp.AsSpan(56, 8), 2000UL); // 2.0s preroll

        // 2. Content Description
        byte[] tBytes = Encoding.Unicode.GetBytes(title + "\0");
        byte[] aBytes = Encoding.Unicode.GetBytes(artist + "\0");
        byte[] cd = new byte[10 + tBytes.Length + aBytes.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(cd.AsSpan(0, 2), (ushort)tBytes.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(cd.AsSpan(2, 2), (ushort)aBytes.Length);
        tBytes.CopyTo(cd, 10);
        aBytes.CopyTo(cd, 10 + tBytes.Length);

        // 3. Extended Content Description
        using var ext = new MemoryStream();
        Span<byte> u16 = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(u16, 3);
        ext.Write(u16);
        void AddExtStr(string name, string val)
        {
            byte[] nb = Encoding.Unicode.GetBytes(name + "\0");
            byte[] vb = Encoding.Unicode.GetBytes(val + "\0");
            Span<byte> s2 = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(s2, (ushort)nb.Length);
            ext.Write(s2);
            ext.Write(nb);
            BinaryPrimitives.WriteUInt16LittleEndian(s2, 0); // Unicode string
            ext.Write(s2);
            BinaryPrimitives.WriteUInt16LittleEndian(s2, (ushort)vb.Length);
            ext.Write(s2);
            ext.Write(vb);
        }
        AddExtStr("WM/AlbumTitle", album);
        AddExtStr("WM/Genre", genre);
        AddExtStr("WM/Year", year.ToString());

        byte[] o1 = AsfObj(new Guid("8CABDCA1-A947-11CF-8EE4-00C00C205365"), fp);
        byte[] o2 = AsfObj(new Guid("75B22633-668E-11CF-A6D9-00AA0062CE6C"), cd);
        byte[] o3 = AsfObj(new Guid("D2D0A440-E307-11D2-97F0-00A0C95EA850"), ext.ToArray());

        int totalHdr = 30 + o1.Length + o2.Length + o3.Length;
        byte[] root = new byte[totalHdr];
        new Guid("75B22630-668E-11CF-A6D9-00AA0062CE6C").TryWriteBytes(root.AsSpan(0, 16));
        BinaryPrimitives.WriteUInt64LittleEndian(root.AsSpan(16, 8), (ulong)totalHdr);
        BinaryPrimitives.WriteUInt32LittleEndian(root.AsSpan(24, 4), 3u);
        root[28] = 1; root[29] = 2;
        int pos = 30;
        o1.CopyTo(root, pos); pos += o1.Length;
        o2.CopyTo(root, pos); pos += o2.Length;
        o3.CopyTo(root, pos);
        File.WriteAllBytes(path, root);
    }

    [Fact]
    public void InputExitHook_AndOledAudioBloomCaps_EnforceMediaKeyPassthroughSyntheticFilterAndBurnInSafety()
    {
#if WINDOWS
        // Hardware Volume (0xAD..0xAF) and Media (0xB0..0xB3) virtual keys
        for (uint vk = 0xAD; vk <= 0xB3; vk++)
        {
            Assert.True(InputExitHook.IsMediaOrVolumeVirtualKey(vk));
            Assert.False(InputExitHook.ShouldTriggerKeyboardExit(vk, flags: 0u, elapsedMs: 5_000, allowMediaKeys: true));
            Assert.True(InputExitHook.ShouldTriggerKeyboardExit(vk, flags: 0u, elapsedMs: 5_000, allowMediaKeys: false));
        }

        // Synthetic LLKHF_INJECTED (0x10) keystrokes must never wake the screensaver
        Assert.False(InputExitHook.ShouldTriggerKeyboardExit(0x20u, flags: NativeWin32.LLKHF_INJECTED, elapsedMs: 5_000, allowMediaKeys: false));

        // Physical Escape triggers exit immediately even at 0 ms grace period
        Assert.True(InputExitHook.ShouldTriggerKeyboardExit(0x1Bu, flags: 0u, elapsedMs: 0, allowMediaKeys: true));
        Assert.False(InputExitHook.ShouldTriggerKeyboardExit(0x20u, flags: 0u, elapsedMs: 500, allowMediaKeys: true));
#endif

        // Cross-platform OLED beat-reactive bloom caps
        var lcd = MakeDisplay(tech: PanelTech.LCD);
        var oled = MakeDisplay(tech: PanelTech.OLED);
        Assert.Equal(1.0, ShaderProfileBuilder.ComputeMaxAllowedBloom(lcd, "operator"));
        Assert.Equal(0.22, ShaderProfileBuilder.ComputeMaxAllowedBloom(oled, "operator"));
        Assert.Equal(0.30, ShaderProfileBuilder.ComputeMaxAllowedBloom(oled, "beyond"));
    }

    [Fact]
    public void EmbeddedEngineBundle_Contains5Cc0OggStemsMcAudioJsAndCc0Dedication()
    {
        var asm = typeof(EngineExtractor).Assembly;
        using var stream = asm.GetManifestResourceStream("MatrixCalmonical.Assets.EngineBundle.zip");
        Assert.NotNull(stream);

        using var archive = new ZipArchive(stream!, ZipArchiveMode.Read);
        foreach (var stem in OfficialSoundtrackCatalog.Cc0Stems)
        {
            var entry = archive.GetEntry(stem.RelativeBundleUrl);
            Assert.NotNull(entry);
            Assert.True(entry!.Length > 100_000, $"Expected {stem.RelativeBundleUrl} > 100 KB, got {entry.Length}");
        }

        var mcAudioEntry = archive.GetEntry("js/mcAudio.js");
        Assert.NotNull(mcAudioEntry);
        using (var sr = new StreamReader(mcAudioEntry!.Open(), Encoding.UTF8))
        {
            string js = sr.ReadToEnd();
            Assert.Contains("__mcConfigureAudio", js);
            Assert.Contains("__mcUpdateAudioEnvelope", js);
        }

        var noticesEntry = archive.GetEntry("THIRD_PARTY_NOTICES.md");
        Assert.NotNull(noticesEntry);
        using (var sr = new StreamReader(noticesEntry!.Open(), Encoding.UTF8))
        {
            string notices = sr.ReadToEnd();
            Assert.Contains("CC0 1.0 Universal", notices);
        }
    }

    // -------------------------------------------------------------------------
    // 5. v1.7.0 Code Audit Fixes & Native Linux / macOS Cross-Platform Support
    // -------------------------------------------------------------------------

    [Fact]
    public void LocalMusicLibraryIndexer_AuditFixes_MultiPageOggCoverArtMp3XingDurationAndTxxxAlbumArtist()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"mc_v17_aud_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            // 1. Multi-page OGG Vorbis comment spanning 24 Ogg pages (~96 KB METADATA_BLOCK_PICTURE) must preserve tags
            string oggMultiPage = Path.Combine(tempDir, "large_art.ogg");
            WriteMultiPageOggVorbis(
                oggMultiPage,
                [
                    "TITLE=Clubbed to Death (Kurayamino Variation)",
                    "ARTIST=Rob Dougan",
                    "ALBUM=The Matrix OST",
                    "METADATA_BLOCK_PICTURE=" + new string('A', 96_000)
                ]);
            var parsedOgg = LocalMusicLibraryIndexer.ExtractTrackMetadata(oggMultiPage);
            Assert.True(parsedOgg.HasEmbeddedTags);
            Assert.Equal("Clubbed to Death (Kurayamino Variation)", parsedOgg.Title);
            Assert.Equal("Rob Dougan", parsedOgg.Artist);
            Assert.Equal("The Matrix OST", parsedOgg.Album);

            // 2. MP3 without TLEN frame: extracts TXXX ALBUMARTIST + Xing VBR frame-count duration (3828 frames @ 44.1 kHz = 100.01s)
            string mp3Xing = Path.Combine(tempDir, "xing_vbr.mp3");
            WriteMp3WithTxxxAndXingHeader(
                mp3Xing,
                title: "Navras",
                artist: "Juno Reactor",
                txxxDesc: "ALBUMARTIST",
                txxxVal: "Juno Reactor vs. Don Davis",
                totalFrames: 3828);
            var parsedMp3 = LocalMusicLibraryIndexer.ExtractTrackMetadata(mp3Xing);
            Assert.Equal("Navras", parsedMp3.Title);
            Assert.Equal("Juno Reactor vs. Don Davis", parsedMp3.AlbumArtist);
            Assert.InRange(parsedMp3.DurationSeconds, 99.9, 100.1);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void UnixDisplayEnvironmentProbe_ParsesLinuxXrandrWithDrmEdidAndMacSystemProfilerProMotionAndQdOled()
    {
        // 1. Linux dual-monitor xrandr + kernel /sys/class/drm EDID (DisplayID 2.x Tag 0x21 OLED on DP-1 + HDMI-A-1 -> HDMI-1 IPS)
        const string xrandrSample = """
            Screen 0: minimum 8 x 8, current 6400 x 2160, maximum 32767 x 32767
            DP-1 connected primary 3840x2160+0+0 (normal left inverted right x axis y axis) 698mm x 393mm
               3840x2160     60.00 + 239.99*+ 120.00  
            HDMI-1 connected 2560x1440+3840+0 (normal left inverted right x axis y axis) 597mm x 336mm
               2560x1440    143.91*+  59.95  
            DP-2 disconnected (normal left inverted right x axis y axis)
            """;

        byte[] oledEdid = BuildDisplayId2Edid(techBits: 0x02);
        var drmMap = new Dictionary<string, (byte[]? Edid, int Width, int Height)>(StringComparer.OrdinalIgnoreCase)
        {
            ["DP-1"] = (oledEdid, 3840, 2160),
            ["HDMI-A-1"] = (null, 2560, 1440)
        };

        var linuxParsed = UnixDisplayEnvironmentProbe.ParseXrandrOutput(xrandrSample, drmMap, defaultScale: 1.5);
        Assert.Equal(2, linuxParsed.Count);
        Assert.True(linuxParsed[0].IsPrimary);
        Assert.Equal(239.99, linuxParsed[0].RefreshRateHz);
        Assert.Equal(143.91, linuxParsed[1].RefreshRateHz);

        UnixDisplayEnvironmentProbe.Instance.SetNativeHostDisplays(linuxParsed);
        try
        {
            var detectedLinux = PanelDetector.DetectAll(new SaverConfig(), simulateOled: false, UnixDisplayEnvironmentProbe.Instance);
            Assert.Equal(2, detectedLinux.Count);
            Assert.Equal(PanelTech.OLED, detectedLinux[0].PanelTech);
            Assert.Equal("DisplayId2_Tag21_Oled", detectedLinux[0].ClassificationSource);
            Assert.Equal(PanelTech.LCD, detectedLinux[1].PanelTech);
        }
        finally
        {
            UnixDisplayEnvironmentProbe.Instance.SetNativeHostDisplays(null);
        }

        // 2. macOS SPDisplaysDataType JSON: MacBook Pro Liquid Retina XDR (Mini-LED -> LCD 120Hz) + External AW3225QF (QD-OLED 240Hz HDR)
        const string macJson = """
            {
              "SPDisplaysDataType": [
                {
                  "_name": "Apple M3 Max",
                  "spdisplays_ndrvs": [
                    {
                      "_name": "Color LCD",
                      "_spdisplays_pixels": "3456 x 2234",
                      "spdisplays_main": "spdisplays_yes",
                      "spdisplays_retina": "spdisplays_yes",
                      "spdisplays_resolution": "1728 x 1117 @ 120.00Hz"
                    },
                    {
                      "_name": "AW3225QF",
                      "_spdisplays_pixels": "3840 x 2160",
                      "spdisplays_hdr": "spdisplays_on",
                      "spdisplays_resolution": "3840 x 2160 @ 240.00Hz"
                    }
                  ]
                }
              ]
            }
            """;

        var macParsed = UnixDisplayEnvironmentProbe.ParseMacSystemProfilerJson(macJson);
        Assert.Equal(2, macParsed.Count);
        Assert.Equal(120.0, macParsed[0].RefreshRateHz);
        Assert.Equal(2.0, macParsed[0].DpiScale);
        Assert.Equal(240.0, macParsed[1].RefreshRateHz);
        Assert.True(macParsed[1].HdrActive);

        UnixDisplayEnvironmentProbe.Instance.SetNativeHostDisplays(macParsed);
        try
        {
            var detectedMac = PanelDetector.DetectAll(new SaverConfig(), simulateOled: false, UnixDisplayEnvironmentProbe.Instance);
            Assert.Equal(PanelTech.LCD, detectedMac[0].PanelTech);
            Assert.Equal(PanelTech.OLED, detectedMac[1].PanelTech);
            Assert.True(detectedMac[1].HdrActive);
        }
        finally
        {
            UnixDisplayEnvironmentProbe.Instance.SetNativeHostDisplays(null);
        }
    }

    [Fact]
    public void UnixDesktopInstaller_GeneratesValidLinuxFreedesktopEntriesAndMacAppBundleStructure()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"mc_unix_inst_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            string fakeExe = Path.Combine(tempRoot, "matrixcalmonical-src");
            File.WriteAllText(fakeExe, "binary-payload");

            // 1. Linux per-user install (~/.local/bin/matrixcalmonical + 2 .desktop launchers)
            string linuxHome = Path.Combine(tempRoot, "linux_home");
            var linRes = UnixDesktopInstaller.InstallCurrentUser(fakeExe, linuxHome, forceMacOs: false);
            Assert.True(linRes.Success);
            Assert.True(UnixDesktopInstaller.IsInstalledForCurrentUser(linuxHome, forceMacOs: false));
            Assert.True(File.Exists(Path.Combine(linuxHome, ".local", "bin", "matrixcalmonical")));
            string desktopEntry = File.ReadAllText(Path.Combine(linuxHome, ".local", "share", "applications", "matrixcalmonical.desktop"));
            Assert.Contains("--config", desktopEntry);

            var linUn = UnixDesktopInstaller.UninstallCurrentUser(linuxHome, forceMacOs: false);
            Assert.True(linUn.Success);
            Assert.False(UnixDesktopInstaller.IsInstalledForCurrentUser(linuxHome, forceMacOs: false));

            // 2. macOS per-user install (~/Applications/MatrixCalmonical.app/Contents/Info.plist + MacOS/matrixcalmonical)
            string macHome = Path.Combine(tempRoot, "mac_home");
            var macRes = UnixDesktopInstaller.InstallCurrentUser(fakeExe, macHome, forceMacOs: true);
            Assert.True(macRes.Success);
            Assert.True(UnixDesktopInstaller.IsInstalledForCurrentUser(macHome, forceMacOs: true));
            string plistPath = Path.Combine(macHome, "Applications", "MatrixCalmonical.app", "Contents", "Info.plist");
            Assert.True(File.Exists(plistPath));
            Assert.Contains("io.github.nonlinearsugar.MatrixCalmonical", File.ReadAllText(plistPath));

            var macUn = UnixDesktopInstaller.UninstallCurrentUser(macHome, forceMacOs: true);
            Assert.True(macUn.Success);
            Assert.False(UnixDesktopInstaller.IsInstalledForCurrentUser(macHome, forceMacOs: true));
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task UnixLoopbackServer_EnforcesCapabilityTokenBlocksTraversalServesStudioAndStreamsByteRanges()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"mc_loopback_{Guid.NewGuid():N}");
        string engineDir = Path.Combine(tempRoot, "engine");
        string musicDir = Path.Combine(tempRoot, "music");
        Directory.CreateDirectory(musicDir);
        try
        {
            EngineExtractor.EnsureExtractedTo(
                engineDir,
                OperatingSystem.IsWindows() ? $@"Local\MC_Loop_{Guid.NewGuid():N}" : $"MC_Loop_{Guid.NewGuid():N}");

            string trackFile = Path.Combine(musicDir, "01 - Rob Dougan - Clubbed to Death.flac");
            WriteSyntheticFlac(trackFile, 44100, 44100 * 10, ["TITLE=Clubbed to Death", "ARTIST=Rob Dougan"]);
            byte[] expectedTrackBytes = await File.ReadAllBytesAsync(trackFile);

            var cfg = new SaverConfig
            {
                AudioMode = AudioSourceMode.LocalMusicLibrary,
                LocalAudioPath = musicDir
            };
            var displays = new[] { MakeDisplay(tech: PanelTech.OLED) };

            using var server = new UnixLoopbackServer(engineDir, cfg, displays, simulateOled: true);
            using var http = new HttpClient();

            // 1. Missing or invalid capability token -> 403 Forbidden
            using var forbidden = await http.GetAsync($"http://127.0.0.1:{server.Port}/badtoken/api/state");
            Assert.Equal(System.Net.HttpStatusCode.Forbidden, forbidden.StatusCode);

            // 2. Path traversal escape attempt -> 404 Not Found
            using var traversal = await http.GetAsync($"{server.BaseTokenUrl}/engine/..%2F..%2Fetc%2Fpasswd");
            Assert.Equal(System.Net.HttpStatusCode.NotFound, traversal.StatusCode);

            // 3. Studio UI + State API + Injected Fullscreen Engine HTML
            string studio = await http.GetStringAsync(server.GetStudioUrl(openWizard: true));
            Assert.Contains("MATRIX CALMONICAL", studio);

            string stateJson = await http.GetStringAsync($"{server.BaseTokenUrl}/api/state");
            using (var doc = JsonDocument.Parse(stateJson))
            {
                Assert.Equal(16, doc.RootElement.GetProperty("presets").GetArrayLength());
            }

            string engineHtml = await http.GetStringAsync(server.BuildFullscreenDisplayUrl(0, isPrimary: true, suppressNewAudio: false));
            Assert.Contains("__mcLoopbackEventUrl", engineHtml);
            Assert.Contains("Oled2dLissajousOrbit", engineHtml);

            // 4. HTTP 206 Partial Content byte-range streaming of authorized local audio track
            var rangeReq = new HttpRequestMessage(HttpMethod.Get, $"{server.BaseTokenUrl}/api/audio-track/0");
            rangeReq.Headers.Range = new RangeHeaderValue(4, 19);
            using var rangeResp = await http.SendAsync(rangeReq);
            Assert.Equal(System.Net.HttpStatusCode.PartialContent, rangeResp.StatusCode);
            byte[] slice = await rangeResp.Content.ReadAsByteArrayAsync();
            Assert.Equal(16, slice.Length);
            Assert.Equal(expectedTrackBytes[4..20], slice);
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    private static void WriteMultiPageOggVorbis(string path, string[] comments)
    {
        using var fs = File.Create(path);
        // Page 0: Vorbis identification packet (< 255 bytes)
        fs.Write("OggS"u8);
        fs.Write(new byte[22]);
        fs.WriteByte(1);
        fs.WriteByte(11);
        fs.Write("\x01vorbis\x00\x00\x00\x00"u8);

        // Pages 1..N: Split large 0x03vorbis comment packet into realistic 4,080-byte (16 x 255-byte) Ogg pages
        byte[] vc = BuildVorbisCommentPayload(comments);
        byte[] pkt = new byte[7 + vc.Length];
        "\x03vorbis"u8.CopyTo(pkt);
        vc.CopyTo(pkt.AsSpan(7));

        int offset = 0;
        while (offset < pkt.Length)
        {
            int rem = pkt.Length - offset;
            int pageBytes = Math.Min(16 * 255, rem);
            bool finishesPacket = (offset + pageBytes) == pkt.Length;
            int full255 = pageBytes / 255;
            int tail = pageBytes % 255;
            int segCount = full255 + (finishesPacket ? 1 : (tail > 0 ? 1 : 0));

            fs.Write("OggS"u8);
            fs.Write(new byte[22]);
            fs.WriteByte((byte)segCount);
            for (int i = 0; i < full255; i++) fs.WriteByte(255);
            if (finishesPacket || tail > 0) fs.WriteByte((byte)tail);
            fs.Write(pkt.AsSpan(offset, pageBytes));
            offset += pageBytes;
        }
    }

    private static void WriteMp3WithTxxxAndXingHeader(
        string path,
        string title,
        string artist,
        string txxxDesc,
        string txxxVal,
        uint totalFrames)
    {
        using var frames = new MemoryStream();
        void AddUtf8Frame(string id, byte[] payloadWithoutEnc)
        {
            int len = 1 + payloadWithoutEnc.Length;
            frames.Write(Encoding.ASCII.GetBytes(id));
            Span<byte> sz = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(sz, len);
            frames.Write(sz);
            frames.Write([0x00, 0x00]);
            frames.WriteByte(3); // UTF-8
            frames.Write(payloadWithoutEnc);
        }

        AddUtf8Frame("TIT2", Encoding.UTF8.GetBytes(title));
        AddUtf8Frame("TPE1", Encoding.UTF8.GetBytes(artist));
        AddUtf8Frame("TXXX", Encoding.UTF8.GetBytes($"{txxxDesc}\0{txxxVal}"));

        byte[] id3Body = frames.ToArray();
        using var fs = File.Create(path);
        fs.Write("ID3"u8);
        fs.Write([0x03, 0x00, 0x00]);
        WriteSynchsafe28(fs, id3Body.Length);
        fs.Write(id3Body);

        // MPEG1 Layer III 128 kbps 44.1 kHz Stereo frame header (0xFF 0xFB 0x90 0x00) + 32-byte side info + "Xing"
        byte[] mpegFrame = new byte[417];
        mpegFrame[0] = 0xFF;
        mpegFrame[1] = 0xFB;
        mpegFrame[2] = 0x90;
        mpegFrame[3] = 0x00;
        "Xing"u8.CopyTo(mpegFrame.AsSpan(36));
        BinaryPrimitives.WriteUInt32BigEndian(mpegFrame.AsSpan(40, 4), 0x01u); // Frames flag
        BinaryPrimitives.WriteUInt32BigEndian(mpegFrame.AsSpan(44, 4), totalFrames);
        fs.Write(mpegFrame);
    }

    [Fact]
    public void Cycle1_AudioParserHardening_OggOpusDurationDualBomUtf16TxxxAndAdversarial64BitBounds()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"mc_c1_fuzz_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string cacheFile = Path.Combine(tempDir, "index-cache.json");
        try
        {
            // 1. Ogg Vorbis with 48,000 Hz sample rate and trailing page granule_position = 480,000 -> exact 10.00s
            string oggPath = Path.Combine(tempDir, "vorbis_10s.ogg");
            using (var fs = File.Create(oggPath))
            {
                // Page 0: Vorbis ID header (0x01 + "vorbis" + ver(0) + ch(2) + sr(48000))
                byte[] idPkt = new byte[30];
                "\x01vorbis"u8.CopyTo(idPkt);
                idPkt[11] = 2;
                BinaryPrimitives.WriteUInt32LittleEndian(idPkt.AsSpan(12, 4), 48000u);
                WriteSimpleOggPage(fs, idPkt, granule: 0);

                // Page 1: Vorbis comment header
                byte[] vc = BuildVorbisCommentPayload(["TITLE=Spybreak!", "ARTIST=Propellerheads"]);
                byte[] cPkt = new byte[7 + vc.Length];
                "\x03vorbis"u8.CopyTo(cPkt);
                vc.CopyTo(cPkt.AsSpan(7));
                WriteSimpleOggPage(fs, cPkt, granule: 0);

                // Page 2: Audio tail page with granule_position = 480,000
                WriteSimpleOggPage(fs, [0xAA, 0xBB, 0xCC, 0xDD], granule: 480_000);
            }

            // 2. Opus with 48,000 Hz granule clock and pre_skip = 312, granule = 240,312 -> exact 5.00s
            string opusPath = Path.Combine(tempDir, "opus_5s.opus");
            using (var fs = File.Create(opusPath))
            {
                byte[] head = new byte[19];
                "OpusHead"u8.CopyTo(head);
                head[8] = 1;
                head[9] = 2;
                BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(10, 2), 312);
                WriteSimpleOggPage(fs, head, granule: 0);

                byte[] vc = BuildVorbisCommentPayload(["TITLE=Navras", "ARTIST=Juno Reactor"]);
                byte[] tags = new byte[8 + vc.Length];
                "OpusTags"u8.CopyTo(tags);
                vc.CopyTo(tags.AsSpan(8));
                WriteSimpleOggPage(fs, tags, granule: 0);

                WriteSimpleOggPage(fs, [0x01, 0x02], granule: 240_312);
            }

            // 3. MP3 ID3v2.3 UTF-16 TXXX with dual BOM (01 FF FE <desc> 00 00 FF FE <val>)
            string dualBomMp3 = Path.Combine(tempDir, "dual_bom.mp3");
            using (var fs = File.Create(dualBomMp3))
            {
                using var payload = new MemoryStream();
                payload.WriteByte(1); // UTF-16 with BOM
                payload.Write([0xFF, 0xFE]);
                payload.Write(Encoding.Unicode.GetBytes("ALBUMARTIST"));
                payload.Write([0x00, 0x00]);
                payload.Write([0xFF, 0xFE]); // Second BOM before value (Picard / Mp3tag style)
                payload.Write(Encoding.Unicode.GetBytes("Don Davis"));
                byte[] frameBody = payload.ToArray();

                using var tag = new MemoryStream();
                tag.Write("TXXX"u8);
                Span<byte> sz = stackalloc byte[4];
                BinaryPrimitives.WriteInt32BigEndian(sz, frameBody.Length);
                tag.Write(sz);
                tag.Write([0x00, 0x00]);
                tag.Write(frameBody);
                byte[] tagBytes = tag.ToArray();

                fs.Write("ID3"u8);
                fs.Write([0x03, 0x00, 0x00]);
                WriteSynchsafe28(fs, tagBytes.Length);
                fs.Write(tagBytes);
                fs.Write(new byte[128]);
            }

            // 4. Adversarial 64-bit overflow M4A (size32=1, largesize=0xFFFFFFFFFFFFFFFF) & WMA (objSize=0x8000000000000020)
            string badM4a = Path.Combine(tempDir, "overflow.m4a");
            using (var fs = File.Create(badM4a))
            {
                Span<byte> box = stackalloc byte[24];
                BinaryPrimitives.WriteUInt32BigEndian(box[..4], 1u);
                "moov"u8.CopyTo(box[4..8]);
                BinaryPrimitives.WriteUInt64BigEndian(box[8..16], ulong.MaxValue);
                fs.Write(box);
            }

            string badWma = Path.Combine(tempDir, "overflow.wma");
            using (var fs = File.Create(badWma))
            {
                Span<byte> asf = stackalloc byte[54];
                new Guid("75B22630-668E-11CF-A6D9-00AA0062CE6C").TryWriteBytes(asf[..16]);
                BinaryPrimitives.WriteUInt64LittleEndian(asf[16..24], 54UL);
                BinaryPrimitives.WriteUInt32LittleEndian(asf[24..28], 1u);
                BinaryPrimitives.WriteUInt64LittleEndian(asf[46..54], 0x8000_0000_0000_0020UL);
                fs.Write(asf);
            }

            var snap = LocalMusicLibraryIndexer.ScanLibrary(tempDir, cacheFile);
            Assert.Equal(5, snap.Tracks.Count);

            var oggTrack = snap.Tracks.Single(t => t.FilePath.EndsWith("vorbis_10s.ogg", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("Spybreak!", oggTrack.Title);
            Assert.Equal(10.0, oggTrack.DurationSeconds, precision: 2);

            var opusTrack = snap.Tracks.Single(t => t.FilePath.EndsWith("opus_5s.opus", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("Navras", opusTrack.Title);
            Assert.Equal(5.0, opusTrack.DurationSeconds, precision: 2);

            var mp3Track = snap.Tracks.Single(t => t.FilePath.EndsWith("dual_bom.mp3", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("Don Davis", mp3Track.AlbumArtist);
            Assert.DoesNotContain('\uFEFF', mp3Track.AlbumArtist);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task Cycle1_UnixLoopbackServer_HandlesSuffixByteRangesOutOfBounds416AndConcurrentBurst()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"mc_c1_srv_{Guid.NewGuid():N}");
        string engineDir = Path.Combine(tempRoot, "engine");
        string musicDir = Path.Combine(tempRoot, "music");
        Directory.CreateDirectory(engineDir);
        Directory.CreateDirectory(musicDir);
        try
        {
            EngineExtractor.EnsureExtractedTo(engineDir, $"MatrixCalmonical_Test_{Guid.NewGuid():N}");
            string trackPath = Path.Combine(musicDir, "01 - Test.ogg");
            File.WriteAllBytes(trackPath, "0123456789ABCDEF"u8.ToArray()); // 16 bytes

            var cfg = new SaverConfig { AudioMode = AudioSourceMode.LocalMusicLibrary, LocalAudioPath = musicDir };
            var disp = MakeDisplay(tech: PanelTech.OLED);
            using var srv = new UnixLoopbackServer(engineDir, cfg, [disp], simulateOled: false);
            using var http = new System.Net.Http.HttpClient();

            // 1. RFC 9110 suffix byte range: bytes=-6 -> last 6 bytes "ABCDEF" (10-15/16)
            var suffixReq = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, $"{srv.BaseTokenUrl}/api/audio-track/0");
            suffixReq.Headers.TryAddWithoutValidation("Range", "bytes=-6");
            using var suffixResp = await http.SendAsync(suffixReq);
            Assert.Equal(System.Net.HttpStatusCode.PartialContent, suffixResp.StatusCode);
            Assert.Equal("ABCDEF", await suffixResp.Content.ReadAsStringAsync());

            // 2. Out-of-bounds range: bytes=99-120 -> 416 Range Not Satisfiable
            var oobReq = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, $"{srv.BaseTokenUrl}/api/audio-track/0");
            oobReq.Headers.TryAddWithoutValidation("Range", "bytes=99-120");
            using var oobResp = await http.SendAsync(oobReq);
            Assert.Equal(System.Net.HttpStatusCode.RequestedRangeNotSatisfiable, oobResp.StatusCode);

            // 3. 16-client concurrent state + cycle-preset burst
            var tasks = Enumerable.Range(0, 16).Select(async idx =>
            {
                if (idx % 4 == 0)
                {
                    using var postResp = await http.PostAsync(
                        $"{srv.BaseTokenUrl}/api/cycle-preset",
                        new System.Net.Http.StringContent("{}", Encoding.UTF8, "application/json"));
                    Assert.Equal(System.Net.HttpStatusCode.OK, postResp.StatusCode);
                }
                else
                {
                    using var getResp = await http.GetAsync($"{srv.BaseTokenUrl}/api/state");
                    Assert.Equal(System.Net.HttpStatusCode.OK, getResp.StatusCode);
                }
            });
            await Task.WhenAll(tasks);
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    private static void WriteSimpleOggPage(Stream fs, ReadOnlySpan<byte> packet, long granule)
    {
        Span<byte> hdr = stackalloc byte[27];
        "OggS"u8.CopyTo(hdr[..4]);
        BinaryPrimitives.WriteInt64LittleEndian(hdr[6..14], granule);
        hdr[26] = 1;
        fs.Write(hdr);
        fs.WriteByte((byte)packet.Length);
        fs.Write(packet);
    }

    [Fact]
    public async Task Cycle2_OggVorbisWavTranscoder_DecodesBundledCc0StemsToValidRiffWaveAndServesViaLoopback()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"mc_c2_wav_{Guid.NewGuid():N}");
        string engineDir = Path.Combine(tempRoot, "engine");
        string musicDir = Path.Combine(tempRoot, "music");
        Directory.CreateDirectory(engineDir);
        Directory.CreateDirectory(musicDir);
        try
        {
            EngineExtractor.EnsureExtractedTo(engineDir, $"MatrixCalmonical_C2_{Guid.NewGuid():N}");

            // 1. Verify all 5 bundled CC0 Ogg Vorbis stems decode to valid non-silent 16-bit PCM RIFF WAVE buffers
            foreach (var stem in OfficialSoundtrackCatalog.Cc0Stems)
            {
                byte[]? wav = OggVorbisWavTranscoder.GetOrTranscodeBundledStem(engineDir, stem.RelativeBundleUrl);
                Assert.NotNull(wav);
                Assert.True(wav!.Length > 44_000, $"Expected decoded PCM WAV > 44 KB for {stem.Id}");
                Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
                Assert.Equal("WAVE", Encoding.ASCII.GetString(wav, 8, 4));
                Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(20, 2)));  // Linear PCM
                Assert.Equal(16, BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(34, 2))); // 16-bit

                // Confirm non-silent audio waveform energy
                long absEnergy = 0;
                for (int off = 44; off + 2 <= Math.Min(wav.Length, 44 + 32768); off += 2)
                {
                    absEnergy += Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(off, 2)));
                }
                Assert.True(absEnergy > 50_000, $"Expected non-silent PCM energy for {stem.Id}");
            }

            // 2. Copy one real Ogg stem into user's local library folder & verify HTTP /api/cc0-wav and ?transcode=wav Range streaming
            string srcOgg = Path.Combine(engineDir, "audio", "cc0_lobby_breakbeat.ogg");
            File.Copy(srcOgg, Path.Combine(musicDir, "01 - Lobby Breakbeat.ogg"));

            var cfg = new SaverConfig { AudioMode = AudioSourceMode.LocalMusicLibrary, LocalAudioPath = musicDir };
            var disp = MakeDisplay(tech: PanelTech.OLED);
            using var srv = new UnixLoopbackServer(engineDir, cfg, [disp], simulateOled: false);
            using var http = new System.Net.Http.HttpClient();

            using var cc0Resp = await http.GetAsync($"{srv.BaseTokenUrl}/api/cc0-wav/audio%2Fcc0_lobby_breakbeat.ogg");
            Assert.Equal(System.Net.HttpStatusCode.OK, cc0Resp.StatusCode);
            Assert.Equal("audio/wav", cc0Resp.Content.Headers.ContentType?.MediaType);
            byte[] cc0Bytes = await cc0Resp.Content.ReadAsByteArrayAsync();
            Assert.Equal("RIFF", Encoding.ASCII.GetString(cc0Bytes, 0, 4));

            // Unknown or traversal stem names must be rejected (404)
            using var badStem = await http.GetAsync($"{srv.BaseTokenUrl}/api/cc0-wav/..%2Findex.html");
            Assert.Equal(System.Net.HttpStatusCode.NotFound, badStem.StatusCode);

            // Range request against on-the-fly transcoded local .ogg library track (?transcode=wav)
            var rangeReq = new System.Net.Http.HttpRequestMessage(
                System.Net.Http.HttpMethod.Get,
                $"{srv.BaseTokenUrl}/api/audio-track/0?transcode=wav");
            rangeReq.Headers.TryAddWithoutValidation("Range", "bytes=0-11");
            using var rangeResp = await http.SendAsync(rangeReq);
            Assert.Equal(System.Net.HttpStatusCode.PartialContent, rangeResp.StatusCode);
            byte[] slice = await rangeResp.Content.ReadAsByteArrayAsync();
            Assert.Equal(12, slice.Length);
            Assert.Equal("RIFF", Encoding.ASCII.GetString(slice, 0, 4));
            Assert.Equal("WAVE", Encoding.ASCII.GetString(slice, 8, 4));
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public void Cycle3_MacIoregEdidDisplayIdCorrelationAndIdleLaunchAgent_DetectsExternalOledWhileKeepingInternalMiniLedLcd()
    {
        // Build a 256-byte EDID + DisplayID 2.x Tag 0x21 OLED block for Vendor 0x1E6D, Product 0x7709, Serial 0x01020304
        // Notice the monitor name "Studio Ext 27" intentionally omits "OLED" so only raw DisplayID 2.x Tag 0x21 can detect OLED!
        byte[] oledEdid = new byte[256];
        new byte[] { 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00 }.CopyTo(oledEdid, 0);
        BinaryPrimitives.WriteUInt16BigEndian(oledEdid.AsSpan(8, 2), 0x1E6D);
        BinaryPrimitives.WriteUInt16LittleEndian(oledEdid.AsSpan(10, 2), 0x7709);
        BinaryPrimitives.WriteUInt32LittleEndian(oledEdid.AsSpan(12, 4), 0x01020304u);
        oledEdid[126] = 1; // 1 extension block

        // Descriptor 1 (offset 54): 0xFC Monitor Name "Studio Ext 27"
        oledEdid[54] = 0; oledEdid[55] = 0; oledEdid[56] = 0; oledEdid[57] = 0xFC; oledEdid[58] = 0;
        Encoding.ASCII.GetBytes("Studio Ext 27").CopyTo(oledEdid, 59);

        // Extension block at 128: DisplayID 2.0 (0x70) -> Data Block Tag 0x21 -> byte 27 bits [6:4] = 0x02 (OLED)
        int ext = 128;
        oledEdid[ext] = 0x70;
        oledEdid[ext + 1] = 0x20;
        oledEdid[ext + 2] = 32;
        int pos = ext + 5;
        oledEdid[pos] = 0x21;
        oledEdid[pos + 2] = 28;
        oledEdid[pos + 30] = 0x20; // 0x02 << 4 = OLED

        string hex = Convert.ToHexString(oledEdid).ToLowerInvariant();
        string fakeIoreg = $$"""
            +-o AppleCLCD2  <class AppleCLCD2, id 0x1000008a2>
              {
                "EDID" = <{{hex}}>
              }
            """;

        var parsedEdids = UnixDisplayEnvironmentProbe.ParseMacIoregEdidOutput(fakeIoreg);
        Assert.Single(parsedEdids);
        Assert.Equal((ushort)0x1E6D, parsedEdids[0].VendorId);
        Assert.Equal((ushort)0x7709, parsedEdids[0].ProductId);
        Assert.Equal("Studio Ext 27", parsedEdids[0].MonitorName);

        const string macSpJson = """
            {
              "SPDisplaysDataType": [
                {
                  "spdisplays_ndrvs": [
                    {
                      "_name": "Liquid Retina XDR",
                      "_spdisplays_pixels": "3456 x 2234",
                      "spdisplays_resolution": "1728 x 1117 @ 120.00Hz",
                      "spdisplays_main": "spdisplays_yes",
                      "spdisplays_connection_type": "spdisplays_internal"
                    },
                    {
                      "_name": "Unknown External",
                      "_spdisplays_display-vendor-id": "0x1e6d",
                      "_spdisplays_display-product-id": "0x7709",
                      "_spdisplays_pixels": "2560 x 1440",
                      "spdisplays_resolution": "2560 x 1440 @ 240.00Hz"
                    }
                  ]
                }
              ]
            }
            """;

        var macDisplays = UnixDisplayEnvironmentProbe.ParseMacSystemProfilerJson(macSpJson, parsedEdids);
        Assert.Equal(2, macDisplays.Count);
        Assert.Null(macDisplays[0].Edid);
        Assert.NotNull(macDisplays[1].Edid);
        Assert.Contains("Studio Ext 27", macDisplays[1].FriendlyName);

        try
        {
            UnixDisplayEnvironmentProbe.Instance.SetNativeHostDisplays(macDisplays);
            var detected = PanelDetector.DetectAll(new SaverConfig(), simulateOled: false, UnixDisplayEnvironmentProbe.Instance);
            Assert.Equal(2, detected.Count);
            Assert.Equal(PanelTech.LCD, detected[0].PanelTech);
            Assert.Equal(PanelTech.OLED, detected[1].PanelTech);
            Assert.Equal("DisplayId2_Tag21_Oled", detected[1].ClassificationSource);
        }
        finally
        {
            UnixDisplayEnvironmentProbe.Instance.SetNativeHostDisplays(null);
        }

        // Verify macOS idle LaunchAgent plist generation & clean uninstall
        string tempHome = Path.Combine(Path.GetTempPath(), $"mc_c3_mac_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempHome);
        try
        {
            string fakeCli = Path.Combine(tempHome, "fake-matrixcalmonical");
            File.WriteAllText(fakeCli, "stub");
            var instIdle = UnixDesktopInstaller.InstallMacIdleLaunchAgent(12, homeOverride: tempHome, cliExeOverride: fakeCli);
            Assert.True(instIdle.Success);
            string plistPath = UnixDesktopInstaller.GetMacIdleLaunchAgentPath(tempHome);
            Assert.True(File.Exists(plistPath));
            string plistXml = File.ReadAllText(plistPath);
            Assert.Contains("<string>--idle-check</string>", plistXml);
            Assert.Contains("<string>12</string>", plistXml);
            Assert.Contains("<string>Aqua</string>", plistXml);

            var uninst = UnixDesktopInstaller.UninstallCurrentUser(homeOverride: tempHome, forceMacOs: true);
            Assert.True(uninst.Success);
            Assert.False(File.Exists(plistPath));
        }
        finally
        {
            try { Directory.Delete(tempHome, recursive: true); } catch { }
        }
    }

    [Fact]
    public void Cycle4_LinuxWaylandHyprlandSwayJsonFractionalHiDpiDbusIdlePipeWireAndSystemdIdleUnits()
    {
        // Build a 256-byte EDID + DisplayID 2.x Tag 0x21 OLED block for DRM connector "HDMI-A-1"
        byte[] oledEdid = new byte[256];
        new byte[] { 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00 }.CopyTo(oledEdid, 0);
        oledEdid[126] = 1;
        oledEdid[54] = 0; oledEdid[55] = 0; oledEdid[56] = 0; oledEdid[57] = 0xFC; oledEdid[58] = 0;
        Encoding.ASCII.GetBytes("AW3225QF").CopyTo(oledEdid, 59);
        int ext = 128;
        oledEdid[ext] = 0x70;
        oledEdid[ext + 1] = 0x20;
        oledEdid[ext + 2] = 32;
        oledEdid[ext + 5] = 0x21;
        oledEdid[ext + 7] = 28;
        oledEdid[ext + 35] = 0x20; // OLED

        var drmMap = new Dictionary<string, (byte[]? Edid, int Width, int Height)>(StringComparer.OrdinalIgnoreCase)
        {
            ["HDMI-A-1"] = (oledEdid, 3840, 2160),
            ["eDP-1"] = (null, 2880, 1800)
        };

        // 1. Hyprland Wayland JSON: fractional 1.50 scale, 239.99 Hz, HDR preset, connector correlation ("HDMI-1" <-> "HDMI-A-1")
        const string hyprJson = """
            [
              {
                "id": 0,
                "name": "eDP-1",
                "make": "BOE",
                "model": "NE140QDM-NX1",
                "width": 2880,
                "height": 1800,
                "refreshRate": 120.00,
                "x": 0,
                "y": 0,
                "scale": 1.75,
                "focused": false,
                "disabled": false
              },
              {
                "id": 1,
                "name": "HDMI-1",
                "make": "Dell Inc.",
                "model": "Generic Display",
                "width": 3840,
                "height": 2160,
                "refreshRate": 239.991,
                "x": 1646,
                "y": 0,
                "scale": 1.50,
                "focused": true,
                "colorManagementPreset": "hdr",
                "disabled": false
              },
              {
                "id": 2,
                "name": "DP-3",
                "width": 1920,
                "height": 1080,
                "disabled": true
              }
            ]
            """;

        var hyprDisplays = UnixDisplayEnvironmentProbe.ParseHyprlandMonitorsJson(hyprJson, drmMap, 1.0);
        Assert.Equal(2, hyprDisplays.Count);
        Assert.Equal(1.75, hyprDisplays[0].DpiScale);
        Assert.False(hyprDisplays[0].IsPrimary);
        Assert.Equal(1.50, hyprDisplays[1].DpiScale);
        Assert.Equal(239.99, hyprDisplays[1].RefreshRateHz);
        Assert.True(hyprDisplays[1].IsPrimary);
        Assert.True(hyprDisplays[1].HdrActive);
        Assert.NotNull(hyprDisplays[1].Edid);

        // 2. Sway / wlroots IPC JSON: millihertz refresh (239991 -> 239.99 Hz), physical current_mode vs scaled rect, fractional 1.25 scale
        const string swayJson = """
            [
              {
                "name": "HDMI-A-1",
                "make": "Unknown",
                "model": "Unknown",
                "active": true,
                "scale": 1.25,
                "hdr": true,
                "current_mode": { "width": 3840, "height": 2160, "refresh": 239991 },
                "rect": { "x": 0, "y": 0, "width": 3072, "height": 1728 }
              }
            ]
            """;

        var swayDisplays = UnixDisplayEnvironmentProbe.ParseSwayOutputsJson(swayJson, drmMap, 1.0);
        Assert.Single(swayDisplays);
        Assert.Equal(3840, swayDisplays[0].Bounds.Width);
        Assert.Equal(2160, swayDisplays[0].Bounds.Height);
        Assert.Equal(239.99, swayDisplays[0].RefreshRateHz);
        Assert.Equal(1.25, swayDisplays[0].DpiScale);
        Assert.True(swayDisplays[0].HdrActive);
        Assert.Contains("AW3225QF", swayDisplays[0].FriendlyName);

        // 3. Single-monitor XWayland fallback ("XWAYLAND0" -> sole connected DRM EDID)
        var singleDrm = new Dictionary<string, (byte[]? Edid, int Width, int Height)>(StringComparer.OrdinalIgnoreCase)
        {
            ["DP-1"] = (oledEdid, 3840, 2160)
        };
        Assert.NotNull(UnixDisplayEnvironmentProbe.MatchConnectorEdid("XWAYLAND0", singleDrm));
        Assert.NotNull(UnixDisplayEnvironmentProbe.MatchConnectorEdid("DisplayPort-1", singleDrm));

        // 4. GNOME Mutter & KDE Freedesktop D-Bus idle millisecond parsing + PipeWire pw-dump active audio parsing
        Assert.True(UnixAudioAndPowerProbe.TryParseDbusIdleMilliseconds("(uint64 605120,)", out long mutterMs));
        Assert.Equal(605_120L, mutterMs);
        Assert.True(UnixAudioAndPowerProbe.TryParseDbusIdleMilliseconds("(uint32 45000,)", out long fdoMs));
        Assert.Equal(45_000L, fdoMs);

        const string pwRunningJson = """
            [
              {
                "id": 41,
                "info": {
                  "state": "suspended",
                  "props": { "media.class": "Audio/Sink" }
                }
              },
              {
                "id": 78,
                "info": {
                  "state": "running",
                  "props": { "media.class": "Stream/Output/Audio" }
                }
              }
            ]
            """;
        Assert.True(UnixAudioAndPowerProbe.ParsePipeWireAudioRunning(pwRunningJson));
        Assert.False(UnixAudioAndPowerProbe.ParsePipeWireAudioRunning(pwRunningJson.Replace("\"running\"", "\"idle\"")));

        // 5. Linux systemd --user idle service + timer unit generation & clean uninstall
        string tempHome = Path.Combine(Path.GetTempPath(), $"mc_c4_linux_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempHome);
        try
        {
            string fakeCli = Path.Combine(tempHome, "fake-matrixcalmonical");
            File.WriteAllText(fakeCli, "stub");

            var inst = UnixDesktopInstaller.InstallIdleAgent(15, homeOverride: tempHome, cliExeOverride: fakeCli, forceMacOs: false);
            Assert.True(inst.Success);
            string svcPath = UnixDesktopInstaller.GetLinuxIdleServicePath(tempHome);
            string tmrPath = UnixDesktopInstaller.GetLinuxIdleTimerPath(tempHome);
            Assert.True(File.Exists(svcPath));
            Assert.True(File.Exists(tmrPath));
            Assert.Contains("--idle-check 15", File.ReadAllText(svcPath));
            Assert.Contains("OnUnitActiveSec=30s", File.ReadAllText(tmrPath));

            var uninst = UnixDesktopInstaller.UninstallCurrentUser(homeOverride: tempHome, forceMacOs: false);
            Assert.True(uninst.Success);
            Assert.False(File.Exists(svcPath));
            Assert.False(File.Exists(tmrPath));
        }
        finally
        {
            try { Directory.Delete(tempHome, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task Cycle5_MobileMusicPickerEndpointSanitizerAndCyclePresetLocalAudioParity()
    {
        // 1. Adversarial SAF / DocumentPicker filename sanitization & MIME extension inference
        Assert.Equal("passwd.mp3", UnixLoopbackServer.SanitizeImportedAudioFileName("../../etc/passwd", "audio/mpeg", 1));
        Assert.Equal("01 - Spybreak!.flac", UnixLoopbackServer.SanitizeImportedAudioFileName("primary_Music/01 - Spybreak!", "audio/flac", 2));
        Assert.Equal("Clubbed to Death.m4a", UnixLoopbackServer.SanitizeImportedAudioFileName("Clubbed to Death.m4a", "audio/mp4", 3));
        Assert.Equal("Track_04.ogg", UnixLoopbackServer.SanitizeImportedAudioFileName("   ...   ", "audio/ogg", 4));

        // 2. End-to-end /api/mobile-pick-music + /api/cycle-preset local audio preservation
        string tempRoot = Path.Combine(Path.GetTempPath(), $"mc_c5_mob_{Guid.NewGuid():N}");
        string engineDir = Path.Combine(tempRoot, "engine");
        string musicDir = Path.Combine(tempRoot, "DeviceMusic");
        Directory.CreateDirectory(engineDir);
        Directory.CreateDirectory(musicDir);
        try
        {
            EngineExtractor.EnsureExtractedTo(engineDir, $"MatrixCalmonical_C5_{Guid.NewGuid():N}");
            string srcOgg = Path.Combine(engineDir, "audio", "cc0_lobby_breakbeat.ogg");
            File.Copy(srcOgg, Path.Combine(musicDir, "01 - Spybreak! (Propellerheads).ogg"));

            var cfg = new SaverConfig { AudioMode = AudioSourceMode.Off };
            var disp = MakeDisplay(tech: PanelTech.OLED);
            using var srv = new UnixLoopbackServer(engineDir, cfg, [disp], simulateOled: false)
            {
                SupportsMobileDeviceMusicFolder = true,
                SupportsMobileAudioFileImport = true,
                SuggestedMusicPath = "/storage/emulated/0/Music",
                MobileMusicPickerHandler = mode => Task.FromResult(
                    mode == "device-folder"
                        ? new MobileMusicPickResult(true, musicDir, "Using device Music folder", 0)
                        : new MobileMusicPickResult(true, musicDir, "Imported 1 audio track(s)", 1))
            };

            using var http = new System.Net.Http.HttpClient();
            string stateJson = await http.GetStringAsync($"{srv.BaseTokenUrl}/api/state");
            using (var stateDoc = JsonDocument.Parse(stateJson))
            {
                Assert.True(stateDoc.RootElement.GetProperty("canPickDeviceFolder").GetBoolean());
                Assert.True(stateDoc.RootElement.GetProperty("canImportAudioFiles").GetBoolean());
                Assert.Equal("/storage/emulated/0/Music", stateDoc.RootElement.GetProperty("suggestedMusicPath").GetString());
            }

            using var pickResp = await http.PostAsync(
                $"{srv.BaseTokenUrl}/api/mobile-pick-music",
                new System.Net.Http.StringContent("{\"mode\":\"device-folder\"}", Encoding.UTF8, "application/json"));
            Assert.Equal(System.Net.HttpStatusCode.OK, pickResp.StatusCode);
            using (var pickDoc = JsonDocument.Parse(await pickResp.Content.ReadAsStringAsync()))
            {
                Assert.True(pickDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("LocalMusicLibrary", pickDoc.RootElement.GetProperty("audioMode").GetString());
                Assert.Equal(musicDir, pickDoc.RootElement.GetProperty("selectedPath").GetString());
                Assert.Equal(1, pickDoc.RootElement.GetProperty("library").GetProperty("trackCount").GetInt32());
            }

            // Cycling worlds on mobile while LocalMusicLibrary is active MUST return audioMode == "local" & a valid firstTrackUrl
            using var cycleResp = await http.PostAsync(
                $"{srv.BaseTokenUrl}/api/cycle-preset",
                new System.Net.Http.StringContent("{}", Encoding.UTF8, "application/json"));
            Assert.Equal(System.Net.HttpStatusCode.OK, cycleResp.StatusCode);
            string cycleTrackUrl;
            using (var cycleDoc = JsonDocument.Parse(await cycleResp.Content.ReadAsStringAsync()))
            {
                Assert.True(cycleDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("local", cycleDoc.RootElement.GetProperty("audioMode").GetString());
                cycleTrackUrl = cycleDoc.RootElement.GetProperty("firstTrackUrl").GetString() ?? "";
                Assert.Contains("/api/audio-track/0", cycleTrackUrl);
            }

            using var audioStreamResp = await http.GetAsync(cycleTrackUrl);
            Assert.Equal(System.Net.HttpStatusCode.OK, audioStreamResp.StatusCode);
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public void Cycle6_IosAltStoreSourceSchemaAndPlistBundleConsistency()
    {
        string repoRoot = FindRepoRoot();
        string plistPath = Path.Combine(repoRoot, "src", "MatrixCalmonical.iOS", "Info.plist");
        string altStorePath = Path.Combine(repoRoot, "docs", "altstore.json");
        string iconPath = Path.Combine(repoRoot, "docs", "images", "app-icon.png");

        Assert.True(File.Exists(plistPath), $"Missing {plistPath}");
        Assert.True(File.Exists(altStorePath), $"Missing {altStorePath}");
        Assert.True(File.Exists(iconPath), $"Missing {iconPath}");

        // Verify square PNG app icon header
        byte[] iconBytes = File.ReadAllBytes(iconPath);
        Assert.True(iconBytes.Length > 1024);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, iconBytes.Take(4).ToArray());

        // Parse iOS Info.plist keys & verify Files.app sharing + 120Hz ProMotion + Local Networking
        string plistXml = File.ReadAllText(plistPath);
        var xdoc = System.Xml.Linq.XDocument.Parse(plistXml);
        var rootDict = xdoc.Root?.Element("dict");
        Assert.NotNull(rootDict);

        var plistMap = new Dictionary<string, System.Xml.Linq.XElement>(StringComparer.Ordinal);
        var elements = rootDict!.Elements().ToList();
        for (int i = 0; i + 1 < elements.Count; i++)
        {
            if (elements[i].Name.LocalName == "key")
            {
                plistMap[elements[i].Value] = elements[i + 1];
            }
        }

        Assert.Equal("io.github.nonlinearsugar.MatrixCalmonical", plistMap["CFBundleIdentifier"].Value);
        Assert.Equal("15.0", plistMap["MinimumOSVersion"].Value);
        Assert.Equal("true", plistMap["CADisableMinimumFrameDurationOnPhone"].Name.LocalName);
        Assert.Equal("true", plistMap["UIFileSharingEnabled"].Name.LocalName);

        // Verify AltStore / SideStore / Feather source JSON matches Info.plist case-sensitively
        using var altDoc = JsonDocument.Parse(File.ReadAllText(altStorePath));
        var root = altDoc.RootElement;
        Assert.Equal("https://nonlinearsugar.github.io/MatrixCalmonical/altstore.json", root.GetProperty("sourceURL").GetString());

        var apps = root.GetProperty("apps");
        Assert.Equal(1, apps.GetArrayLength());
        var app = apps[0];
        Assert.Equal(plistMap["CFBundleIdentifier"].Value, app.GetProperty("bundleIdentifier").GetString());
        Assert.Equal(0, app.GetProperty("appPermissions").GetProperty("entitlements").GetArrayLength());

        var versions = app.GetProperty("versions");
        Assert.True(versions.GetArrayLength() >= 1);
        var latest = versions[0];
        Assert.Equal(plistMap["MinimumOSVersion"].Value, latest.GetProperty("minOSVersion").GetString());
        Assert.True(latest.GetProperty("size").GetInt64() > 10_000_000L);
        string dlUrl = latest.GetProperty("downloadURL").GetString() ?? "";
        Assert.StartsWith("https://github.com/nonlinearsugar/MatrixCalmonical/releases/download/v", dlUrl, StringComparison.Ordinal);
        Assert.EndsWith("/MatrixCalmonical-ios-arm64.ipa", dlUrl, StringComparison.Ordinal);
    }

    [Fact]
    public void Cycle7_LifecycleStressCorruptConfigSelfHealingAndStaleTempCleanup()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"mc_c7_life_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            // 1. Corrupt / truncated / NUL-byte config.json self-healing & .corrupt quarantine
            string cfgPath = Path.Combine(tempRoot, "config.json");
            File.WriteAllText(cfgPath, "\0\0\0{\"Preset\": \"trinity\", broken_power_cut");
            var healed = SaverConfig.LoadFromPath(cfgPath);
            Assert.Equal("operator", healed.Preset);
            Assert.Equal(AudioSourceMode.Off, healed.AudioMode);
            Assert.True(File.Exists(cfgPath + ".corrupt"), "Expected corrupt config.json to be quarantined as .corrupt");
            Assert.True(File.Exists(cfgPath), "Expected healed default config.json to be written atomically");

            // Second load from healed file succeeds without rewriting .corrupt
            string healedJson = File.ReadAllText(cfgPath);
            Assert.Contains("\"Preset\": \"operator\"", healedJson);

            // 2. Corrupt music-index-v1.json self-healing on rescan
            string musicDir = Path.Combine(tempRoot, "music");
            string cachePath = Path.Combine(tempRoot, "music-index-v1.json");
            Directory.CreateDirectory(musicDir);
            File.WriteAllText(cachePath, "\0\0CORRUPT_CACHE_PAYLOAD{{{");
            File.WriteAllBytes(Path.Combine(musicDir, "01 - Navras.mp3"), new byte[256]);

            var snap = LocalMusicLibraryIndexer.ScanLibrary(musicDir, cachePath);
            Assert.Single(snap.Tracks);
            using (var cacheDoc = JsonDocument.Parse(File.ReadAllText(cachePath)))
            {
                Assert.Equal(JsonValueKind.Object, cacheDoc.RootElement.ValueKind);
            }

#if WINDOWS
            // 3. 50-cycle ActiveSaverMutex + 20-cycle InputExitHook + 50-cycle WM_POWERBROADCAST stress test
            string testMutex = $@"Local\MatrixCalmonical_Stress_{Guid.NewGuid():N}";
            for (int i = 0; i < 50; i++)
            {
                using var lease = ScreensaverRunner.TryAcquireActiveSaverMutex(testMutex);
                Assert.NotNull(lease);
                Assert.Null(ScreensaverRunner.TryAcquireActiveSaverMutex(testMutex));
            }

            for (int i = 0; i < 20; i++)
            {
                using var hook = new InputExitHook(() => true);
                hook.Install();
            }

            IntPtr powerBuf = Marshal.AllocHGlobal(24);
            try
            {
                byte[] guidBytes = NativeWin32.GUID_CONSOLE_DISPLAY_STATE.ToByteArray();
                Marshal.Copy(guidBytes, 0, powerBuf, 16);
                Marshal.WriteInt32(powerBuf, 16, 4);

                for (int cycle = 0; cycle < 50; cycle++)
                {
                    Marshal.WriteInt32(powerBuf, 20, 0); // Off
                    Assert.True(SaverForm.TryParseDisplayPowerStateMessage(
                        NativeWin32.WM_POWERBROADCAST,
                        new IntPtr(NativeWin32.PBT_POWERSETTINGCHANGE),
                        powerBuf,
                        out bool isOff));
                    Assert.True(isOff);

                    Marshal.WriteInt32(powerBuf, 20, 2); // Dim (ignored as still visible)
                    Assert.False(SaverForm.TryParseDisplayPowerStateMessage(
                        NativeWin32.WM_POWERBROADCAST,
                        new IntPtr(NativeWin32.PBT_POWERSETTINGCHANGE),
                        powerBuf,
                        out _));

                    Marshal.WriteInt32(powerBuf, 20, 1); // On (Wake)
                    Assert.True(SaverForm.TryParseDisplayPowerStateMessage(
                        NativeWin32.WM_POWERBROADCAST,
                        new IntPtr(NativeWin32.PBT_POWERSETTINGCHANGE),
                        powerBuf,
                        out bool isOffWake));
                    Assert.False(isOffWake);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(powerBuf);
            }

            // 4. Stale per-PID WebView2 temp fallback folder cleanup
            string fakeTempWv2 = Path.Combine(tempRoot, "TempMatrix");
            string deadDir = Path.Combine(fakeTempWv2, "wv2-highperf-999991-a1b2c3d4");
            string liveDir = Path.Combine(fakeTempWv2, "wv2-highperf-4242-e5f60718");
            string canonicalDir = Path.Combine(fakeTempWv2, "wv2-highperf");
            Directory.CreateDirectory(deadDir);
            Directory.CreateDirectory(liveDir);
            Directory.CreateDirectory(canonicalDir);

            int cleaned = WebViewEnvironmentHost.CleanupStaleFallbackProfilesBestEffort(
                fakeTempWv2,
                isPidAliveOverride: pid => pid == 4242);
            Assert.Equal(1, cleaned);
            Assert.False(Directory.Exists(deadDir));
            Assert.True(Directory.Exists(liveDir));
            Assert.True(Directory.Exists(canonicalDir));
#endif
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public void Cycle8_ShaderBundleHighpMobilePrecisionAndMultiHourClockWrapVerification()
    {
        string tempEngine = Path.Combine(Path.GetTempPath(), $"mc_c8_shd_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempEngine);
        try
        {
            EngineExtractor.EnsureExtractedTo(tempEngine, $"MatrixCalmonical_C8_{Guid.NewGuid():N}");

            // 1. Mobile GPUs (iOS Metal, Android Adreno/Mali) must NEVER compile rainPass or palettePass with FP16 lowp/mediump
            string vertGlsl = File.ReadAllText(Path.Combine(tempEngine, "shaders", "glsl", "rainPass.vert.glsl"));
            string fragGlsl = File.ReadAllText(Path.Combine(tempEngine, "shaders", "glsl", "rainPass.frag.glsl"));
            string palGlsl = File.ReadAllText(Path.Combine(tempEngine, "shaders", "glsl", "palettePass.frag.glsl"));
            string symGlsl = File.ReadAllText(Path.Combine(tempEngine, "shaders", "glsl", "rainPass.symbol.frag.glsl"));
            string wgsl = File.ReadAllText(Path.Combine(tempEngine, "shaders", "wgsl", "rainPass.wgsl"));
            string reglMain = File.ReadAllText(Path.Combine(tempEngine, "js", "regl", "main.js"));
            string reglUtils = File.ReadAllText(Path.Combine(tempEngine, "js", "regl", "utils.js"));
            string webgpuMain = File.ReadAllText(Path.Combine(tempEngine, "js", "webgpu", "main.js"));

            Assert.DoesNotContain("precision lowp float", vertGlsl, StringComparison.Ordinal);
            Assert.Contains("precision highp float;", vertGlsl, StringComparison.Ordinal);
            Assert.DoesNotContain("precision lowp float", fragGlsl, StringComparison.Ordinal);
            Assert.Contains("precision highp float;", fragGlsl, StringComparison.Ordinal);
            Assert.Contains("precision highp float;", palGlsl, StringComparison.Ordinal);
            Assert.Contains("fract(t)", palGlsl, StringComparison.Ordinal);

            // 2. Spatial seed decorrelation must bound simTime inside [0, 1) before adding to screenPos
            Assert.Contains("fract(simTime * 0.07341)", symGlsl, StringComparison.Ordinal);
            Assert.Contains("fract(simTime * 0.07341)", wgsl, StringComparison.Ordinal);

            // 3. Pause-aware 8192s shader clock & LCM(1..16)=720,720 tick wrap across both WebGL2 and WebGPU
            Assert.Contains("window.__mcShaderTimeSec", reglUtils, StringComparison.Ordinal);
            Assert.Contains("MC_TIME_WRAP_SEC = 8192.0", reglMain, StringComparison.Ordinal);
            Assert.Contains("MC_TICK_WRAP = 720720", reglMain, StringComparison.Ordinal);
            Assert.Contains("__mcAdvanceShaderClockForTest", reglMain, StringComparison.Ordinal);
            Assert.Contains("MC_TIME_WRAP_SEC = 8192.0", webgpuMain, StringComparison.Ordinal);
            Assert.Contains("MC_TICK_WRAP = 720720", webgpuMain, StringComparison.Ordinal);

            // 4. OLED protection script uses pause-aware bounded orbitElapsedSec phase reduction
            var disp = MakeDisplay(tech: PanelTech.OLED);
            var rp = ShaderProfileBuilder.Build(new SaverConfig(), disp);
            string protJs = ShaderProfileBuilder.BuildProtectionScript(rp, hideCursor: true);
            Assert.Contains("orbitElapsedSec", protJs, StringComparison.Ordinal);
            Assert.Contains("(orbitElapsedSec % opX) / opX", protJs, StringComparison.Ordinal);
        }
        finally
        {
            try { Directory.Delete(tempEngine, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task Cycle9_StudioAndWpfWizardUxFilterExportImportAndKeyboardParity()
    {
        // 1. Portable zero-PII profile export strips local paths & monitor hardware IDs while preserving visual/tag settings
        var sourceCfg = new SaverConfig
        {
            BehaviorMode = SaverBehaviorMode.Canonical,
            Preset = "trinity",
            FontOverride = "coptic",
            GlyphFlip = true,
            UseCustomColor = true,
            CustomHueDegrees = 42.0,
            CustomSaturation = 0.95,
            PowerMode = PowerProfileMode.Performance,
            BlankAfterMinutes = 30,
            OledOrbitXPx = 34,
            OledOrbitYPx = 22,
            OledOrbitPeriodSec = 240,
            AudioMode = AudioSourceMode.LocalMusicLibrary,
            LocalAudioPath = "/home/secretuser/Music/MatrixCollection",
            AudioReactiveRain = true,
            ShowNowPlayingHud = true
        };
        sourceCfg.MonitorOverrides["DEL41A9_SERIAL_999"] = MonitorPanelOverride.ForceOLED;
        sourceCfg.PresetMusicOverrides["trinity"] = new PresetMusicOverride
        {
            FilterKind = LocalModeFilterKind.Album,
            FilterValue = "The Matrix Resurrections (OST)"
        };
        sourceCfg.PresetMusicOverrides["operator"] = new PresetMusicOverride
        {
            FilterKind = LocalModeFilterKind.PlaylistOrPath,
            FilterValue = "/home/secretuser/Playlists/lobby.m3u8",
            LocalPathOverride = "/home/secretuser/Playlists/lobby.m3u8"
        };

        Assert.Equal("MatrixCalmonical-trinity-canonical.json", sourceCfg.BuildSuggestedProfileFileName());
        string exportedJson = sourceCfg.ExportPortableProfileJson();
        Assert.DoesNotContain("secretuser", exportedJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DEL41A9_SERIAL_999", exportedJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("lobby.m3u8", exportedJson, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("The Matrix Resurrections (OST)", exportedJson, StringComparison.Ordinal);

        // Importing onto another host preserves the destination host's LocalAudioPath & MonitorOverrides
        var hostBaseline = new SaverConfig
        {
            FirstRunCompleted = true,
            LocalAudioPath = "/Users/targethost/Music"
        };
        hostBaseline.MonitorOverrides["HOST_OLED_1"] = MonitorPanelOverride.ForceOLED;

        Assert.True(SaverConfig.TryImportPortableProfileJson(exportedJson, hostBaseline, out var imported, out string err), err);
        Assert.Equal(SaverBehaviorMode.Canonical, imported.BehaviorMode);
        Assert.Equal("trinity", imported.Preset);
        Assert.Equal("coptic", imported.FontOverride);
        Assert.True(imported.GlyphFlip);
        Assert.True(imported.UseCustomColor);
        Assert.Equal(42.0, imported.CustomHueDegrees);
        Assert.Equal(240, imported.OledOrbitPeriodSec);
        Assert.Equal("/Users/targethost/Music", imported.LocalAudioPath);
        Assert.Equal(MonitorPanelOverride.ForceOLED, imported.MonitorOverrides["HOST_OLED_1"]);
        Assert.Equal("The Matrix Resurrections (OST)", imported.PresetMusicOverrides["trinity"].FilterValue);
        Assert.False(imported.PresetMusicOverrides.ContainsKey("operator"));

        // Unrelated or corrupt JSON is rejected cleanly
        Assert.False(SaverConfig.TryImportPortableProfileJson("{\"name\":\"not-a-matrix-profile\"}", hostBaseline, out _, out string badErr));
        Assert.Contains("recognized MatrixCalmonical", badErr, StringComparison.Ordinal);
        Assert.False(SaverConfig.TryImportPortableProfileJson("{broken", hostBaseline, out _, out _));

        // 2. Unix/Mobile Studio HTML parity: 7-Step Wizard extras, Era Filters, Export/Import, ARIA & Keyboard Shortcuts
        string studioHtml = UnixStudioUiHtml.Build("http://127.0.0.1:9999/tok", forceWizardOnOpen: false);
        Assert.Contains("id=\"wizFilterRow\"", studioHtml, StringComparison.Ordinal);
        Assert.Contains("id=\"wizTypographyExtras\"", studioHtml, StringComparison.Ordinal);
        Assert.Contains("id=\"wizSleepExtras\"", studioHtml, StringComparison.Ordinal);
        Assert.Contains("id=\"wizAuditionBtn\"", studioHtml, StringComparison.Ordinal);
        Assert.Contains("id=\"manualPresetFilters\"", studioHtml, StringComparison.Ordinal);
        Assert.Contains("id=\"exportProfileBtn\"", studioHtml, StringComparison.Ordinal);
        Assert.Contains("id=\"importProfileBtn\"", studioHtml, StringComparison.Ordinal);
        Assert.Contains("id=\"orbitPeriodSlider\"", studioHtml, StringComparison.Ordinal);
        Assert.Contains("role=\"dialog\" aria-modal=\"true\"", studioHtml, StringComparison.Ordinal);
        Assert.Contains("e.key === 'ArrowLeft'", studioHtml, StringComparison.Ordinal);

        // 3. Loopback Server /api/apply-preset (preserves custom color/monitor overrides) + /api/export-profile + /api/import-profile
        string tempEngine = Path.Combine(Path.GetTempPath(), $"mc_c9_ux_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempEngine);
        try
        {
            EngineExtractor.EnsureExtractedTo(tempEngine, $"MatrixCalmonical_C9_{Guid.NewGuid():N}");
            var disp = MakeDisplay(tech: PanelTech.LCD);
            using var srv = new UnixLoopbackServer(tempEngine, hostBaseline.Clone(), [disp], simulateOled: false);
            using var http = new System.Net.Http.HttpClient();

            // /api/apply-preset preserves UseCustomColor, CustomHueDegrees, and MonitorOverrides!
            string applyBody = """
                {
                  "preset": "beyond",
                  "behaviorMode": "Canonical",
                  "simulateOled": false,
                  "config": {
                    "preset": "operator",
                    "behaviorMode": "Calm",
                    "useCustomColor": true,
                    "customHueDegrees": 185,
                    "customSaturation": 0.9,
                    "powerMode": "Efficiency",
                    "monitorOverrides": { "HOST_OLED_1": "ForceOLED" }
                  }
                }
                """;
            using var applyResp = await http.PostAsync(
                $"{srv.BaseTokenUrl}/api/apply-preset",
                new System.Net.Http.StringContent(applyBody, Encoding.UTF8, "application/json"));
            Assert.Equal(System.Net.HttpStatusCode.OK, applyResp.StatusCode);
            using (var applyDoc = JsonDocument.Parse(await applyResp.Content.ReadAsStringAsync()))
            {
                var c = applyDoc.RootElement.GetProperty("config");
                Assert.Equal("beyond", c.GetProperty("preset").GetString());
                Assert.Equal("Canonical", c.GetProperty("behaviorMode").GetString());
                Assert.True(c.GetProperty("useCustomColor").GetBoolean());
                Assert.Equal(185.0, c.GetProperty("customHueDegrees").GetDouble());
                Assert.Equal("Efficiency", c.GetProperty("powerMode").GetString());
                Assert.Equal("ForceOLED", c.GetProperty("monitorOverrides").GetProperty("HOST_OLED_1").GetString());
            }

            // /api/export-profile + /api/import-profile round-trip (camelCase <-> PascalCase interoperability)
            using var expResp = await http.PostAsync(
                $"{srv.BaseTokenUrl}/api/export-profile",
                new System.Net.Http.StringContent("{}", Encoding.UTF8, "application/json"));
            Assert.Equal(System.Net.HttpStatusCode.OK, expResp.StatusCode);
            string serverPortableJson;
            using (var expDoc = JsonDocument.Parse(await expResp.Content.ReadAsStringAsync()))
            {
                Assert.True(expDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("MatrixCalmonical-beyond-canonical.json", expDoc.RootElement.GetProperty("fileName").GetString());
                serverPortableJson = expDoc.RootElement.GetProperty("profileJson").GetString() ?? "";
                Assert.DoesNotContain("targethost", serverPortableJson, StringComparison.OrdinalIgnoreCase);
            }

            string impPayload = JsonSerializer.Serialize(new { profileJson = exportedJson, simulateOled = false });
            using var impResp = await http.PostAsync(
                $"{srv.BaseTokenUrl}/api/import-profile",
                new System.Net.Http.StringContent(impPayload, Encoding.UTF8, "application/json"));
            Assert.Equal(System.Net.HttpStatusCode.OK, impResp.StatusCode);
            using (var impDoc = JsonDocument.Parse(await impResp.Content.ReadAsStringAsync()))
            {
                Assert.True(impDoc.RootElement.GetProperty("ok").GetBoolean());
                var ic = impDoc.RootElement.GetProperty("config");
                Assert.Equal("trinity", ic.GetProperty("preset").GetString());
                Assert.Equal("/Users/targethost/Music", ic.GetProperty("localAudioPath").GetString());
            }
        }
        finally
        {
            try { Directory.Delete(tempEngine, recursive: true); } catch { }
        }

#if WINDOWS
        // 4. Windows WPF ConfigWindow offscreen verification: Manual Era Filter, Profile Import, & Keyboard Shortcuts
        Exception? staEx = null;
        var staThread = new Thread(() =>
        {
            try
            {
                _ = System.Windows.Application.Current
                    ?? new System.Windows.Application
                    {
                        ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown
                    };

                var win = new ConfigWindow(enablePreload: false)
                {
                    Left = -32000,
                    Top = -32000,
                    ShowInTaskbar = false,
                    ShowActivated = false,
                    WindowStartupLocation = System.Windows.WindowStartupLocation.Manual
                };
                try
                {
                    // Test portable JSON import into WPF ConfigWindow
                    Assert.True(win.TryApplyImportedProfileJson(exportedJson, out string wpfErr), wpfErr);
                    Assert.Equal("trinity", win.PresetCombo.SelectedValue);

                    // Test Manual Era Filter jumping when current preset ("trinity" = 3D) is filtered to "Animatrix"
                    win.ApplyManualPresetEraFilter("Animatrix", jumpToFirstIfFilteredOut: true);
                    Assert.Equal("second_renaissance", win.PresetCombo.SelectedValue);

                    // Test Wizard keyboard shortcuts: Right Arrow advances option, Escape cancels Wizard back to ManualStudio
                    win.EnterWizardMode(startAutoRotate: false);
                    Assert.Equal(ConfigSurfaceMode.InteractiveWizard, win.ActiveSurfaceMode);
                    string beforePacing = win.WizardState.PacingId;
                    Assert.True(win.HandleStudioShortcutKey(System.Windows.Input.Key.Right, System.Windows.Input.ModifierKeys.None, null));
                    Assert.NotEqual(beforePacing, win.WizardState.PacingId);

                    Assert.True(win.HandleStudioShortcutKey(System.Windows.Input.Key.Escape, System.Windows.Input.ModifierKeys.None, null));
                    Assert.Equal(ConfigSurfaceMode.ManualStudio, win.ActiveSurfaceMode);
                    // Escape from Wizard restores pre-Wizard preset ("second_renaissance")
                    Assert.Equal("second_renaissance", win.PresetCombo.SelectedValue);
                }
                finally
                {
                    win.Close();
                }
            }
            catch (Exception ex)
            {
                staEx = ex;
            }
        });
        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        staThread.Join();
        if (staEx is not null)
        {
            throw new InvalidOperationException($"WPF ConfigWindow STA test failed: {staEx}", staEx);
        }
#endif
    }

    [Fact]
    public void Cycle10_DistributionManifestsHomebrewCaskLinuxInstallerAndUpdateScriptConsistency()
    {
        string repoRoot = FindRepoRoot();
        string wingetVerPath = Path.Combine(repoRoot, "packaging", "winget", "nonlinearsugar.MatrixCalmonical.yaml");
        string wingetInstPath = Path.Combine(repoRoot, "packaging", "winget", "nonlinearsugar.MatrixCalmonical.installer.yaml");
        string wingetLocPath = Path.Combine(repoRoot, "packaging", "winget", "nonlinearsugar.MatrixCalmonical.locale.en-US.yaml");
        string caskPath = Path.Combine(repoRoot, "packaging", "homebrew", "Casks", "matrixcalmonical.rb");
        string linuxShPath = Path.Combine(repoRoot, "packaging", "linux", "install-linux.sh");
        string linuxDocPath = Path.Combine(repoRoot, "packaging", "linux", "README.md");
        string altStorePath = Path.Combine(repoRoot, "docs", "altstore.json");
        string updateScriptPath = Path.Combine(repoRoot, "scripts", "Update-DistributionManifests.ps1");
        string verifyScriptPath = Path.Combine(repoRoot, "scripts", "Verify-ReleaseArtifacts.ps1");

        Assert.True(File.Exists(wingetVerPath));
        Assert.True(File.Exists(wingetInstPath));
        Assert.True(File.Exists(wingetLocPath));
        Assert.True(File.Exists(caskPath));
        Assert.True(File.Exists(linuxShPath));
        Assert.True(File.Exists(linuxDocPath));
        Assert.True(File.Exists(altStorePath));
        Assert.True(File.Exists(updateScriptPath));
        Assert.True(File.Exists(verifyScriptPath));

        // 1. Cross-manifest version & SHA-256 consistency across WinGet, Homebrew Cask, and AltStore
        string wingetVerRaw = File.ReadAllText(wingetVerPath);
        string wingetInstRaw = File.ReadAllText(wingetInstPath);
        string wingetLocRaw = File.ReadAllText(wingetLocPath);
        string caskRaw = File.ReadAllText(caskPath);
        using var altDoc = JsonDocument.Parse(File.ReadAllText(altStorePath));
        string altLatestVer = altDoc.RootElement.GetProperty("apps")[0].GetProperty("versions")[0].GetProperty("version").GetString() ?? "";

        Assert.False(string.IsNullOrWhiteSpace(altLatestVer));
        Assert.Contains($"PackageVersion: {altLatestVer}", wingetVerRaw, StringComparison.Ordinal);
        Assert.Contains($"PackageVersion: {altLatestVer}", wingetInstRaw, StringComparison.Ordinal);
        Assert.Contains($"PackageVersion: {altLatestVer}", wingetLocRaw, StringComparison.Ordinal);
        Assert.Contains($"version \"{altLatestVer}\"", caskRaw, StringComparison.Ordinal);

        // Homebrew Cask structural & SHA-256 invariants
        Assert.Contains("cask \"matrixcalmonical\" do", caskRaw, StringComparison.Ordinal);
        Assert.Contains("depends_on macos: \">= :ventura\"", caskRaw, StringComparison.Ordinal);
        Assert.Contains("app \"MatrixCalmonical.app\"", caskRaw, StringComparison.Ordinal);
        Assert.Contains("binary \"#{appdir}/MatrixCalmonical.app/Contents/MacOS/matrixcalmonical\"", caskRaw, StringComparison.Ordinal);
        Assert.Matches(@"sha256\s+arm:\s+""[0-9a-f]{64}""", caskRaw);
        Assert.Matches(@"intel:\s+""[0-9a-f]{64}""", caskRaw);

        // 2. Linux per-user installer script: LF-only line endings, strict bash safety, and SHA-256 verification before tar extraction
        string linuxShRaw = File.ReadAllText(linuxShPath);
        Assert.DoesNotContain("\r\n", linuxShRaw, StringComparison.Ordinal);
        Assert.StartsWith("#!/usr/bin/env bash\n", linuxShRaw, StringComparison.Ordinal);
        Assert.Contains("set -euo pipefail", linuxShRaw, StringComparison.Ordinal);
        int shaVerifyPos = linuxShRaw.IndexOf("sha256sum -c", StringComparison.Ordinal);
        int tarExtractPos = linuxShRaw.IndexOf("tar -C", StringComparison.Ordinal);
        Assert.True(shaVerifyPos > 0 && tarExtractPos > shaVerifyPos, "install-linux.sh must verify SHA-256 before extracting tarball");

        // 3. Isolated sandbox execution of Update-DistributionManifests.ps1 + Verify-ReleaseArtifacts.ps1
        string tempRoot = Path.Combine(Path.GetTempPath(), $"mc_c10_pkg_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(tempRoot, "packaging", "winget"));
        Directory.CreateDirectory(Path.Combine(tempRoot, "packaging", "homebrew", "Casks"));
        Directory.CreateDirectory(Path.Combine(tempRoot, "docs"));
        string fakeDist = Path.Combine(tempRoot, "dist");
        Directory.CreateDirectory(fakeDist);

        try
        {
            File.Copy(wingetVerPath, Path.Combine(tempRoot, "packaging", "winget", "nonlinearsugar.MatrixCalmonical.yaml"));
            File.Copy(wingetInstPath, Path.Combine(tempRoot, "packaging", "winget", "nonlinearsugar.MatrixCalmonical.installer.yaml"));
            File.Copy(wingetLocPath, Path.Combine(tempRoot, "packaging", "winget", "nonlinearsugar.MatrixCalmonical.locale.en-US.yaml"));
            File.Copy(caskPath, Path.Combine(tempRoot, "packaging", "homebrew", "Casks", "matrixcalmonical.rb"));
            File.Copy(altStorePath, Path.Combine(tempRoot, "docs", "altstore.json"));

            string h1 = new('a', 64);
            string h2 = new('b', 64);
            string h3 = new('c', 64);
            string h4 = new('d', 64);
            string h5 = new('e', 64);

            var psi = new System.Diagnostics.ProcessStartInfo("pwsh")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-File");
            psi.ArgumentList.Add(updateScriptPath);
            psi.ArgumentList.Add("-Version");
            psi.ArgumentList.Add("v9.9.1");
            psi.ArgumentList.Add("-ReleaseDate");
            psi.ArgumentList.Add("2026-12-12");
            psi.ArgumentList.Add("-RootDir");
            psi.ArgumentList.Add(tempRoot);
            psi.ArgumentList.Add("-WinX64Sha256");
            psi.ArgumentList.Add(h1);
            psi.ArgumentList.Add("-WinArm64Sha256");
            psi.ArgumentList.Add(h2);
            psi.ArgumentList.Add("-MacArm64Sha256");
            psi.ArgumentList.Add(h3);
            psi.ArgumentList.Add("-MacX64Sha256");
            psi.ArgumentList.Add(h4);
            psi.ArgumentList.Add("-IosArm64Sha256");
            psi.ArgumentList.Add(h5);
            psi.ArgumentList.Add("-IosArm64SizeBytes");
            psi.ArgumentList.Add("20456789");

            using var proc = System.Diagnostics.Process.Start(psi);
            Assert.NotNull(proc);
            string outText = proc!.StandardOutput.ReadToEnd();
            string errText = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            Assert.True(proc.ExitCode == 0, $"Update-DistributionManifests.ps1 failed ({proc.ExitCode}): {errText}\n{outText}");

            string updatedInst = File.ReadAllText(Path.Combine(tempRoot, "packaging", "winget", "nonlinearsugar.MatrixCalmonical.installer.yaml"));
            string updatedCask = File.ReadAllText(Path.Combine(tempRoot, "packaging", "homebrew", "Casks", "matrixcalmonical.rb"));
            using var updatedAlt = JsonDocument.Parse(File.ReadAllText(Path.Combine(tempRoot, "docs", "altstore.json")));

            Assert.Contains("PackageVersion: 9.9.1", updatedInst, StringComparison.Ordinal);
            Assert.Contains(h1.ToUpperInvariant(), updatedInst, StringComparison.Ordinal);
            Assert.Contains(h2.ToUpperInvariant(), updatedInst, StringComparison.Ordinal);
            Assert.Contains("version \"9.9.1\"", updatedCask, StringComparison.Ordinal);
            Assert.Contains($"arm:   \"{h3}\",", updatedCask, StringComparison.Ordinal);
            Assert.Contains($"intel: \"{h4}\"", updatedCask, StringComparison.Ordinal);

            var versions = updatedAlt.RootElement.GetProperty("apps")[0].GetProperty("versions");
            Assert.True(versions.GetArrayLength() >= 2, "Expected Update-DistributionManifests.ps1 to prepend new version while preserving release history");
            Assert.Equal("9.9.1", versions[0].GetProperty("version").GetString());
            Assert.Equal("991", versions[0].GetProperty("buildVersion").GetString());
            Assert.Equal(20456789L, versions[0].GetProperty("size").GetInt64());
            Assert.Equal(h5, versions[0].GetProperty("sha256").GetString());
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public void Cycle11_Version180MetadataChangelogAndReleaseNotesExtractionConsistency()
    {
        string repoRoot = FindRepoRoot();
        string desktopCsproj = File.ReadAllText(Path.Combine(repoRoot, "src", "MatrixCalmonical", "MatrixCalmonical.csproj"));
        string winManifest = File.ReadAllText(Path.Combine(repoRoot, "src", "MatrixCalmonical", "app.manifest"));
        string androidCsproj = File.ReadAllText(Path.Combine(repoRoot, "src", "MatrixCalmonical.Android", "MatrixCalmonical.Android.csproj"));
        string iosCsproj = File.ReadAllText(Path.Combine(repoRoot, "src", "MatrixCalmonical.iOS", "MatrixCalmonical.iOS.csproj"));
        string iosPlist = File.ReadAllText(Path.Combine(repoRoot, "src", "MatrixCalmonical.iOS", "Info.plist"));
        string changelog = File.ReadAllText(Path.Combine(repoRoot, "CHANGELOG.md"));

        Assert.Contains("<Version>1.8.2</Version>", desktopCsproj, StringComparison.Ordinal);
        Assert.Contains("<AssemblyVersion>1.8.2.0</AssemblyVersion>", desktopCsproj, StringComparison.Ordinal);
        Assert.Contains("<FileVersion>1.8.2.0</FileVersion>", desktopCsproj, StringComparison.Ordinal);
        Assert.Contains("version=\"1.8.2.0\"", winManifest, StringComparison.Ordinal);

        Assert.Contains("<ApplicationDisplayVersion>1.8.2</ApplicationDisplayVersion>", androidCsproj, StringComparison.Ordinal);
        Assert.Contains("<ApplicationVersion>182</ApplicationVersion>", androidCsproj, StringComparison.Ordinal);
        Assert.Contains("<ApplicationDisplayVersion>1.8.2</ApplicationDisplayVersion>", iosCsproj, StringComparison.Ordinal);
        Assert.Contains("<ApplicationVersion>182</ApplicationVersion>", iosCsproj, StringComparison.Ordinal);
        Assert.Contains("<string>1.8.2</string>", iosPlist, StringComparison.Ordinal);
        Assert.Contains("<string>182</string>", iosPlist, StringComparison.Ordinal);

        Assert.StartsWith("1.8.2", BuildInfo.Current.Version, StringComparison.Ordinal);
        Assert.Contains("## [1.8.2]", changelog, StringComparison.Ordinal);
        Assert.Contains("[1.8.2]: https://github.com/nonlinearsugar/MatrixCalmonical/compare/v1.8.1...v1.8.2", changelog, StringComparison.Ordinal);
        Assert.Contains("## [1.8.0]", changelog, StringComparison.Ordinal);
        Assert.Contains("[1.8.0]: https://github.com/nonlinearsugar/MatrixCalmonical/compare/v1.7.0...v1.8.0", changelog, StringComparison.Ordinal);

        // Verify Get-ReleaseNotes.ps1 extracts the v1.8.2 changelog section cleanly
        string notesScript = Path.Combine(repoRoot, "scripts", "Get-ReleaseNotes.ps1");
        var psi = new System.Diagnostics.ProcessStartInfo("pwsh")
        {
            WorkingDirectory = repoRoot,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-File");
        psi.ArgumentList.Add(notesScript);
        psi.ArgumentList.Add("-Tag");
        psi.ArgumentList.Add("v1.8.2");

        using var proc = System.Diagnostics.Process.Start(psi);
        Assert.NotNull(proc);
        string notesOut = proc!.StandardOutput.ReadToEnd();
        string notesErr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        Assert.True(proc.ExitCode == 0, $"Get-ReleaseNotes.ps1 failed ({proc.ExitCode}): {notesErr}");
        Assert.Contains("## MatrixCalmonical v1.8.2", notesOut, StringComparison.Ordinal);
        Assert.Contains("install.ps1", notesOut, StringComparison.Ordinal);
        Assert.Contains("compare/v1.8.1...v1.8.2", notesOut, StringComparison.Ordinal);
    }

    [Fact]
    public void Cycle12_ZeroTempMsiInPlaceRegistrationAndSignPathPolicyVerification()
    {
        string repoRoot = FindRepoRoot();
        string codeSigningDoc = Path.Combine(repoRoot, "CODE_SIGNING.md");
        string wxsPath = Path.Combine(repoRoot, "packaging", "msi", "MatrixCalmonical.wxs");
        string icoPath = Path.Combine(repoRoot, "packaging", "msi", "MatrixCalmonical.ico");
        string signPathCfg = Path.Combine(repoRoot, "packaging", "msi", "signpath-artifact-config.xml");
        string buildMsiScript = Path.Combine(repoRoot, "scripts", "Build-WindowsMsi.ps1");
        string releaseYml = Path.Combine(repoRoot, ".github", "workflows", "release.yml");

        Assert.True(File.Exists(codeSigningDoc));
        Assert.True(File.Exists(wxsPath));
        Assert.True(File.Exists(icoPath));
        Assert.True(File.Exists(signPathCfg));
        Assert.True(File.Exists(buildMsiScript));

        // 1. Verify SignPath Foundation required OSS policy & privacy disclosures
        string policyText = File.ReadAllText(codeSigningDoc);
        Assert.Contains("SignPath.io", policyText, StringComparison.Ordinal);
        Assert.Contains("SignPath Foundation", policyText, StringComparison.Ordinal);
        Assert.Contains("This program will not transfer any information to other networked systems", policyText, StringComparison.Ordinal);

        // 2. Verify WiX v5 per-user zero-TEMP MSI & SignPath XML parse cleanly and match official v1.xsd contract
        var wxsXml = System.Xml.Linq.XDocument.Parse(File.ReadAllText(wxsPath));
        Assert.Contains("Scope=\"perUser\"", wxsXml.ToString(), StringComparison.Ordinal);
        Assert.Contains("EmbedCab=\"yes\"", wxsXml.ToString(), StringComparison.Ordinal);
        string spRaw = File.ReadAllText(signPathCfg);
        _ = System.Xml.Linq.XDocument.Parse(spRaw);
        Assert.Contains("http://signpath.io/artifact-configuration/v1", spRaw, StringComparison.Ordinal);
        Assert.Contains("authenticode-sign", spRaw, StringComparison.Ordinal);
        Assert.Contains("authenticode-verify", spRaw, StringComparison.Ordinal);
        Assert.Contains("max-matches=\"unbounded\"", spRaw, StringComparison.Ordinal);
        Assert.DoesNotContain("<cab-file", spRaw, StringComparison.Ordinal);

        string wfText = File.ReadAllText(releaseYml);
        Assert.Contains("signpath/github-action-submit-signing-request@", wfText, StringComparison.Ordinal);
        Assert.Contains("Build-WindowsMsi.ps1", wfText, StringComparison.Ordinal);

#if WINDOWS
        // 3. Verify ScreensaverInstaller registers zero-TEMP unbundled MSI layouts in-place without stranding sibling DLLs
        string tempRoot = Path.Combine(Path.GetTempPath(), $"mc_c12_msi_{Guid.NewGuid():N}");
        string msiDir = Path.Combine(tempRoot, "Programs", "MatrixCalmonical");
        string legacyDir = Path.Combine(tempRoot, "LegacyAppData", "MatrixCalmonical");
        Directory.CreateDirectory(msiDir);
        Directory.CreateDirectory(legacyDir);

        try
        {
            string msiScr = Path.Combine(msiDir, "MatrixCalmonical.scr");
            string msiWv2 = Path.Combine(msiDir, "WebView2Loader.dll");
            string msiWpf = Path.Combine(msiDir, "wpfgfx_cor3.dll");
            string legacyPortableScr = Path.Combine(legacyDir, "MatrixCalmonical.scr");

            File.WriteAllText(msiScr, "msi-scr");
            File.WriteAllText(msiWv2, "wv2-dll");
            File.WriteAllText(msiWpf, "wpf-dll");
            File.WriteAllText(legacyPortableScr, "old-portable-scr");

            Assert.True(ScreensaverInstaller.IsZeroTempUnbundledLayout(msiScr));
            Assert.False(ScreensaverInstaller.IsZeroTempUnbundledLayout(legacyPortableScr));

            var store = new InMemoryRegistryStore();
            var inst = ScreensaverInstaller.InstallCurrentUser(msiScr, legacyPortableScr, store);
            Assert.True(inst.Success, inst.Message);

            // Registered SCRNSAVE.EXE must point to the in-place MSI directory (NOT copied alone to legacyPortableScr),
            // and the stale standalone portable copy at legacyPortableScr must be cleaned up!
            string registered = ScreensaverInstaller.ExpandLongPath(store.GetString("SCRNSAVE.EXE") ?? "");
            Assert.Equal(Path.GetFullPath(msiScr), Path.GetFullPath(registered), ignoreCase: true);
            Assert.False(File.Exists(legacyPortableScr));

            // UninstallCurrentUser unregisters SCRNSAVE.EXE while leaving MSI-owned files intact for msiexec removal
            var uninst = ScreensaverInstaller.UninstallCurrentUser(msiScr, store, currentExeOverride: Path.Combine(tempRoot, "other.exe"));
            Assert.True(uninst.Success);
            Assert.Null(store.GetString("SCRNSAVE.EXE"));
            Assert.True(File.Exists(msiScr));

            // 4. Verify DisplayFusion ScreenSavers hijack neutralization clears legacy C:\WINDOWS\matrix.scr overrides
            var dfMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["ScreenSaversEnabled"] = "1",
                ["ScreenSaversSpan"] = "1",
                ["ScreenSaver_0_File"] = @"C:\WINDOWS\matrix.scr",
                ["ScreenSaver_0_UsePreview"] = "0",
                ["ScreenSaver_1_File"] = @"C:\WINDOWS\matrix.scr",
                ["ScreenSaver_1_UsePreview"] = "1",
                ["ScreenSaver_2_File"] = string.Empty
            };
            bool changed = ScreensaverInstaller.ApplyDisplayFusionScreensaverNeutralization(dfMap, registered);
            Assert.True(changed);
            Assert.Equal("0", dfMap["ScreenSaversEnabled"]);
            Assert.Equal("0", dfMap["ScreenSaversSpan"]);
            Assert.Equal(registered, dfMap["ScreenSaver_0_File"]);
            Assert.Equal(string.Empty, dfMap["ScreenSaver_1_File"]);
            Assert.False(ScreensaverInstaller.ApplyDisplayFusionScreensaverNeutralization(dfMap, registered));

            // 5. Verify Encoding.Latin1-safe Custom.theme [boot] SCRNSAVE.EXE synchronization (preserves 0xA9 copyright byte)
            string themePath = Path.Combine(tempRoot, "Custom.theme");
            string initialTheme = "; Copyright \u00A9 Microsoft Corp.\r\n[boot]\r\nSCRNSAVE.EXE=\r\n";
            File.WriteAllText(themePath, initialTheme, System.Text.Encoding.Latin1);
            Assert.True(ScreensaverInstaller.SyncWindowsThemeFileScreensaver(themePath, msiScr));
            byte[] afterWriteBytes = File.ReadAllBytes(themePath);
            Assert.Contains((byte)0xA9, afterWriteBytes);
            Assert.Contains($"SCRNSAVE.EXE={msiScr}", System.Text.Encoding.Latin1.GetString(afterWriteBytes), StringComparison.Ordinal);

            // Uninstall clears only MatrixCalmonical paths and leaves third-party screensavers untouched
            Assert.True(ScreensaverInstaller.SyncWindowsThemeFileScreensaver(themePath, null));
            Assert.Contains("SCRNSAVE.EXE=\r\n", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(themePath)), StringComparison.Ordinal);

            string thirdPartyTheme = Path.Combine(tempRoot, "ThirdParty.theme");
            File.WriteAllText(thirdPartyTheme, "[boot]\r\nSCRNSAVE.EXE=C:\\Windows\\System32\\scrnsave.scr\r\n", System.Text.Encoding.Latin1);
            Assert.False(ScreensaverInstaller.SyncWindowsThemeFileScreensaver(thirdPartyTheme, null));
            Assert.Contains("scrnsave.scr", File.ReadAllText(thirdPartyTheme, System.Text.Encoding.Latin1), StringComparison.Ordinal);
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
#endif
    }

    [Fact]
    public void OptInUpdater_And_WebBootstrappers_ValidateSemVerAssetsSha256AndCliParsing()
    {
        // 1. SemVer parsing & comparison
        Assert.True(AppUpdater.IsNewerVersion("1.8.1", "v1.8.2"));
        Assert.True(AppUpdater.IsNewerVersion("1.8.1+abc123", "1.9.0"));
        Assert.False(AppUpdater.IsNewerVersion("1.8.1", "v1.8.1"));
        Assert.False(AppUpdater.IsNewerVersion("1.9.0", "v1.8.1"));
        Assert.False(AppUpdater.IsNewerVersion("1.8.1", "not-a-version"));

        // 2. Platform asset selection across all 3 desktop OSes and 2 architectures
        Assert.Equal("MatrixCalmonical-win-x64.msi", AppUpdater.SelectPlatformAssetName(OSPlatform.Windows, Architecture.X64, preferMsiOnWindows: true));
        Assert.Equal("MatrixCalmonical-win-arm64.msi", AppUpdater.SelectPlatformAssetName(OSPlatform.Windows, Architecture.Arm64, preferMsiOnWindows: true));
        Assert.Equal("MatrixCalmonical-win-x64.scr", AppUpdater.SelectPlatformAssetName(OSPlatform.Windows, Architecture.X64, preferMsiOnWindows: false));
        Assert.Equal("MatrixCalmonical-macos-arm64.tar.gz", AppUpdater.SelectPlatformAssetName(OSPlatform.OSX, Architecture.Arm64));
        Assert.Equal("MatrixCalmonical-macos-x64.tar.gz", AppUpdater.SelectPlatformAssetName(OSPlatform.OSX, Architecture.X64));
        Assert.Equal("MatrixCalmonical-linux-x64.tar.gz", AppUpdater.SelectPlatformAssetName(OSPlatform.Linux, Architecture.X64));
        Assert.Equal("MatrixCalmonical-linux-arm64.tar.gz", AppUpdater.SelectPlatformAssetName(OSPlatform.Linux, Architecture.Arm64));

        // 3. GitHub Release JSON parsing
        string sampleJson = """
            {
              "tag_name": "v1.9.0",
              "html_url": "https://github.com/nonlinearsugar/MatrixCalmonical/releases/tag/v1.9.0",
              "assets": [
                {
                  "name": "MatrixCalmonical-win-x64.msi",
                  "size": 85647360,
                  "browser_download_url": "https://github.com/nonlinearsugar/MatrixCalmonical/releases/download/v1.9.0/MatrixCalmonical-win-x64.msi"
                },
                {
                  "name": "MatrixCalmonical-win-x64.msi.sha256",
                  "size": 94,
                  "browser_download_url": "https://github.com/nonlinearsugar/MatrixCalmonical/releases/download/v1.9.0/MatrixCalmonical-win-x64.msi.sha256"
                }
              ]
            }
            """;
        var parsed = AppUpdater.ParseLatestReleaseJson(sampleJson, "1.8.1", "MatrixCalmonical-win-x64.msi");
        Assert.Null(parsed.ErrorMessage);
        Assert.True(parsed.IsUpdateAvailable);
        Assert.Equal("1.9.0", parsed.LatestVersion);
        Assert.NotNull(parsed.Release);
        Assert.Equal(85647360L, parsed.Release!.AssetSizeBytes);

        var upToDate = AppUpdater.ParseLatestReleaseJson(sampleJson, "1.9.0", "MatrixCalmonical-win-x64.msi");
        Assert.False(upToDate.IsUpdateAvailable);

        // 4. SHA-256 verification (valid + tamper rejection)
        string tmpFile = Path.Combine(Path.GetTempPath(), $"mc_upd_test_{Guid.NewGuid():N}.bin");
        try
        {
            byte[] payload = System.Text.Encoding.UTF8.GetBytes("MatrixCalmonical verified update payload");
            File.WriteAllBytes(tmpFile, payload);
            string goodHex = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload)).ToLowerInvariant();
            Assert.True(AppUpdater.VerifyFileSha256(tmpFile, $"{goodHex}  MatrixCalmonical-win-x64.msi", out string actual, out string expected));
            Assert.Equal(goodHex, actual);
            Assert.Equal(goodHex, expected);

            string badHex = new string('0', 64);
            Assert.False(AppUpdater.VerifyFileSha256(tmpFile, $"{badHex}  MatrixCalmonical-win-x64.msi", out _, out _));
        }
        finally
        {
            if (File.Exists(tmpFile)) File.Delete(tmpFile);
        }

        // 5. CLI flag parsing (--update, --check-updates, --update --check)
        var upd = Program.ParseArguments(new[] { "--update" });
        Assert.Equal(Program.LaunchMode.Update, upd.Mode);
        Assert.False(upd.CheckOnly);

        var chk1 = Program.ParseArguments(new[] { "--check-updates" });
        Assert.Equal(Program.LaunchMode.Update, chk1.Mode);
        Assert.True(chk1.CheckOnly);

        var chk2 = Program.ParseArguments(new[] { "--update", "--check" });
        Assert.Equal(Program.LaunchMode.Update, chk2.Mode);
        Assert.True(chk2.CheckOnly);

        // 6. Web bootstrapper scripts exist and enforce SHA-256 verification
        string repoRoot = FindRepoRoot();
        string ps1 = File.ReadAllText(Path.Combine(repoRoot, "docs", "install.ps1"));
        string sh = File.ReadAllText(Path.Combine(repoRoot, "docs", "install.sh"));
        Assert.Contains("Get-FileHash", ps1, StringComparison.Ordinal);
        Assert.Contains("msiexec.exe", ps1, StringComparison.Ordinal);
        Assert.Contains("sha256sum", sh, StringComparison.Ordinal);
        Assert.Contains("shasum -a 256", sh, StringComparison.Ordinal);
    }

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "VENDOR_PIN.json")))
            {
                return dir;
            }
            dir = Path.GetDirectoryName(dir);
        }
        throw new DirectoryNotFoundException("Unable to locate MatrixCalmonical repository root (VENDOR_PIN.json).");
    }
}
