// Copyright (c) 2026 nonlinearsugar (MIT).
using System.Drawing;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Xunit;

namespace MatrixCalmonical.Tests;

public sealed class Win11CompatibilityMatrixTests
{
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
        string mutexName = $@"Local\MC_TestExtract_{Guid.NewGuid():N}";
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

            var store = new InMemoryRegistryStore();
            store.SetString("SCRNSAVE.EXE", @"C:\Users\nonlinearsugar\AppData\Local\MatrixCanonical\MatrixCanonical.scr");
            store.SetString("ScreenSaveActive", "1");

            Assert.True(ScreensaverInstaller.IsLegacyMatrixCanonicalPath(store.GetString("SCRNSAVE.EXE")));
            Assert.False(ScreensaverInstaller.IsInstalledForCurrentUser(store));

            var uninst = ScreensaverInstaller.UninstallCurrentUser(Path.Combine(tempDir, "MatrixCalmonical.scr"), store);
            Assert.True(uninst.Success);
            Assert.Null(store.GetString("SCRNSAVE.EXE"));
            Assert.Equal("0", store.GetString("ScreenSaveActive"));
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

        // Summary rows & FromConfig round-trip (7 rows including Audio & Soundtrack)
        customState.AudioChoiceId = "ytmusic_official";
        customState.AudioReactiveRain = true;
        customState.ShowNowPlayingHud = true;
        DemoWizardCatalog.ApplyToConfig(customState, cfg, displays);
        Assert.Equal(AudioSourceMode.OfficialCloudSoundtrack, cfg.AudioMode);
        Assert.Equal(CloudMusicProvider.YouTubeMusic, cfg.CloudProvider);
        Assert.True(cfg.AudioReactiveRain);
        Assert.True(cfg.ShowNowPlayingHud);

        var summary = DemoWizardCatalog.BuildSummaryRows(customState, cfg);
        Assert.Equal(7, summary.Count);
        Assert.Contains(summary, r => r.Label == "Visual World" && r.Value.Contains("Beyond", StringComparison.Ordinal));
        Assert.Contains(summary, r => r.Label == "Audio & Soundtrack" && r.Value.Contains("YouTube Music", StringComparison.Ordinal));
        Assert.Contains(summary, r => r.Label == "Monitor Sleep Timer" && r.Value.Contains("30 min", StringComparison.Ordinal));

        var recovered = DemoWizardState.FromConfig(cfg);
        Assert.Equal("zen_stillness", recovered.PacingId);
        Assert.Equal("beyond", recovered.PresetId);
        Assert.Equal("amber_terminal", recovered.ColorId);
        Assert.Equal(30, recovered.BlankMinutes);
        Assert.Equal("ytmusic_official", recovered.AudioChoiceId);
        Assert.True(recovered.AudioReactiveRain);
        Assert.True(recovered.ShowNowPlayingHud);
    }

    // -------------------------------------------------------------------------
    // 4. v1.5.0 Audio, Official Matrix Soundtracks, Per-Mode Overrides & Input
    // -------------------------------------------------------------------------

    [Fact]
    public void OfficialSoundtrackCatalog_All16ModesPairDistinctlyAndAllowPerModeAndGlobalOverrides()
    {
        var cfg = new SaverConfig();
        Assert.Equal(AudioSourceMode.Off, cfg.AudioMode);
        Assert.True(cfg.RespectExistingAudio);
        Assert.False(cfg.AudioReactiveRain);
        Assert.False(cfg.ShowNowPlayingHud);

        // Operator Calm vs Canonical resolves Clubbed to Death vs Spybreak!/1999 OST
        var calmOp = OfficialSoundtrackCatalog.ResolveForMode(cfg, "operator");
        Assert.Equal("matrix_1999_clubbed", calmOp.OfficialEntry.Id);
        Assert.False(calmOp.IsOverridden);

        cfg.BehaviorMode = SaverBehaviorMode.Canonical;
        var canonOp = OfficialSoundtrackCatalog.ResolveForMode(cfg, "operator");
        Assert.Equal("matrix_1999_spybreak_ost", canonOp.OfficialEntry.Id);

        // Every one of the 16 canonical presets resolves valid Spotify & YouTube Music URIs and CC0 stems
        foreach (var preset in SaverConfig.CanonicalPresets)
        {
            var resolved = OfficialSoundtrackCatalog.ResolveForMode(cfg, preset.Preset);
            Assert.True(OfficialSoundtrackCatalog.IsAllowedSpotifyUri(resolved.EffectiveSpotifyUri));
            Assert.True(OfficialSoundtrackCatalog.IsAllowedYouTubeUrl(resolved.EffectiveYouTubeMusicUrl));
            Assert.True(OfficialSoundtrackCatalog.IsAllowedYouTubeUrl(resolved.EffectiveYouTubeUrl));
            Assert.StartsWith("audio/cc0_", resolved.EffectiveCc0Stem.RelativeBundleUrl, StringComparison.Ordinal);
        }

        // Per-mode override applies ONLY to the overridden preset
        cfg.PresetMusicOverrides["detective_noir"] = new PresetMusicOverride
        {
            CatalogEntryId = "reloaded_chateau",
            CustomSpotifyUri = "https://open.spotify.com/album/6RjA1eIgIas30qqvsu0X9W",
            CustomYouTubeUrl = "https://www.youtube.com/watch?v=OwGuSPXPyX4",
            Cc0StemId = "lobby_breakbeat"
        };
        var noirResolved = OfficialSoundtrackCatalog.ResolveForMode(cfg, "detective_noir");
        Assert.True(noirResolved.IsOverridden);
        Assert.Equal("reloaded_chateau", noirResolved.OfficialEntry.Id);
        Assert.Equal("spotify:album:6RjA1eIgIas30qqvsu0X9W", noirResolved.EffectiveSpotifyUri);
        Assert.Equal("https://music.youtube.com/watch?v=OwGuSPXPyX4", noirResolved.EffectiveYouTubeMusicUrl);
        Assert.Equal("https://www.youtube.com/watch?v=OwGuSPXPyX4", noirResolved.EffectiveYouTubeUrl);
        Assert.Equal("lobby_breakbeat", noirResolved.EffectiveCc0Stem.Id);

        var beyondUnchanged = OfficialSoundtrackCatalog.ResolveForMode(cfg, "beyond");
        Assert.False(beyondUnchanged.IsOverridden);
        Assert.Equal("animatrix_beyond", beyondUnchanged.OfficialEntry.Id);

        // Global lock overrides across all 16 modes
        cfg.LockGlobalMusicSelection = true;
        cfg.GlobalMusicOverride = new PresetMusicOverride { CatalogEntryId = "revolutions_neodammerung" };
        Assert.Equal("revolutions_neodammerung", OfficialSoundtrackCatalog.ResolveForMode(cfg, "beyond").OfficialEntry.Id);
        Assert.Equal("revolutions_neodammerung", OfficialSoundtrackCatalog.ResolveForMode(cfg, "detective_noir").OfficialEntry.Id);
    }

    [Theory]
    [InlineData("spotify:album:5BofYSCt13mhMt4WkIJr7O", true)]
    [InlineData("spotify:track:5xdcu6GzK7PhjKbkj7iuDZ", true)]
    [InlineData("https://open.spotify.com/playlist/37i9dQZF1DXcBWIGoYBM5M", true)]
    [InlineData("https://music.youtube.com/watch?v=OwGuSPXPyX4", true)]
    [InlineData("https://www.youtube.com/playlist?list=PLgjDtL79oYmRgt9rNT1mRY6yhOtpTrNF0", true)]
    [InlineData("file:///C:/Windows/System32/calc.exe", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("cmd.exe /c whoami", false)]
    [InlineData("http://open.spotify.com/album/5BofYSCt13mhMt4WkIJr7O", false)]
    [InlineData("https://evil.example.com/watch?v=OwGuSPXPyX4", false)]
    [InlineData("spotify:track:bad;rm -rf", false)]
    public void OfficialSoundtrackCatalog_IsAllowedMusicUri_EnforcesStrictProtocolAndHostAllowlist(
        string candidate,
        bool expectedAllowed)
    {
        Assert.Equal(expectedAllowed, OfficialSoundtrackCatalog.IsAllowedMusicUri(candidate));
    }

    [Fact]
    public void OfficialSoundtrackCatalog_OrderLocalTracksForPreset_PrioritizesModeMatchedTracksAndPersistsOverrides()
    {
        var files = new[]
        {
            @"C:\Music\Ambient\01_Random_Track.flac",
            @"C:\Music\Matrix\04_Rob_Dougan_Clubbed_to_Death.flac",
            @"C:\Music\Animatrix\09_Hands_Around_My_Throat_Death_In_Vegas.mp3"
        };

        var noirEntry = OfficialSoundtrackCatalog.GetDefaultEntryForPreset("detective_noir", SaverBehaviorMode.Calm);
        var orderedNoir = OfficialSoundtrackCatalog.OrderLocalTracksForPreset(files, noirEntry, shuffleRemainder: false);
        Assert.EndsWith("09_Hands_Around_My_Throat_Death_In_Vegas.mp3", orderedNoir[0], StringComparison.OrdinalIgnoreCase);

        var opEntry = OfficialSoundtrackCatalog.GetDefaultEntryForPreset("operator", SaverBehaviorMode.Calm);
        var orderedOp = OfficialSoundtrackCatalog.OrderLocalTracksForPreset(files, opEntry, shuffleRemainder: false);
        Assert.EndsWith("04_Rob_Dougan_Clubbed_to_Death.flac", orderedOp[0], StringComparison.OrdinalIgnoreCase);

        // SaverConfig JSON persistence & sanitization strips malicious custom URLs and preserves valid overrides
        string tempDir = Path.Combine(Path.GetTempPath(), $"mc_aud_cfg_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string path = Path.Combine(tempDir, "config.json");
            var cfg = new SaverConfig
            {
                AudioMode = AudioSourceMode.OfficialCloudSoundtrack,
                CloudProvider = CloudMusicProvider.YouTubeMusic,
                AudioVolume = 1.8, // must clamp to 1.0
                AudioReactivityStrength = -0.5 // must clamp to 0.10
            };
            cfg.PresetMusicOverrides["beyond"] = new PresetMusicOverride
            {
                CatalogEntryId = "reloaded_furious_angels",
                CustomSpotifyUri = "file:///C:/Windows/System32/cmd.exe", // must be scrubbed
                CustomYouTubeUrl = "https://music.youtube.com/watch?v=HaxHKd381u4"
            };
            cfg.PresetMusicOverrides["unknown_fake_preset"] = new PresetMusicOverride { CatalogEntryId = "reloaded_chateau" };
            cfg.SaveToPath(path);

            var reloaded = SaverConfig.LoadFromPath(path);
            Assert.Equal(AudioSourceMode.OfficialCloudSoundtrack, reloaded.AudioMode);
            Assert.Equal(CloudMusicProvider.YouTubeMusic, reloaded.CloudProvider);
            Assert.Equal(1.0, reloaded.AudioVolume);
            Assert.Equal(0.10, reloaded.AudioReactivityStrength);
            Assert.False(reloaded.PresetMusicOverrides.ContainsKey("unknown_fake_preset"));
            Assert.True(reloaded.PresetMusicOverrides.TryGetValue("beyond", out var bOv));
            Assert.Equal("", bOv!.CustomSpotifyUri);
            Assert.Equal("https://music.youtube.com/watch?v=HaxHKd381u4", bOv.CustomYouTubeUrl);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void InputExitHook_AndOledAudioBloomCaps_EnforceMediaKeyPassthroughSyntheticFilterAndBurnInSafety()
    {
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

        // OLED beat-reactive bloom caps
        var lcd = MakeDisplay(tech: PanelTech.LCD);
        var oled = MakeDisplay(tech: PanelTech.OLED);
        Assert.Equal(1.0, AudioSessionCoordinator.ComputeMaxAllowedBloom(lcd, "operator"));
        Assert.Equal(0.22, AudioSessionCoordinator.ComputeMaxAllowedBloom(oled, "operator"));
        Assert.Equal(0.30, AudioSessionCoordinator.ComputeMaxAllowedBloom(oled, "beyond"));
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
}
