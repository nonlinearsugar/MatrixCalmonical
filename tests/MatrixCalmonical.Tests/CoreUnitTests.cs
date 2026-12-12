using System.Drawing;
using Xunit;

namespace MatrixCalmonical.Tests;

public sealed class CoreUnitTests
{
    private static DisplayDescriptor MakeDisplay(
        PanelTech tech = PanelTech.LCD,
        bool hdrActive = false,
        double sdrWhiteNits = 80.0,
        int width = 3840,
        int height = 2160,
        double dpiScale = 1.5,
        double hz = 120.0) =>
        new(
            MonitorHandle: IntPtr.Zero,
            DeviceName: @"\\.\DISPLAY1",
            MonitorKey: "TEST_MONITOR",
            FriendlyName: "Test Display",
            DevicePath: "",
            PhysicalBounds: new Rectangle(0, 0, width, height),
            DpiScale: dpiScale,
            IsPrimary: true,
            RefreshRateHz: hz,
            HdrActive: hdrActive,
            SdrWhiteNits: sdrWhiteNits,
            BitsPerColor: 10,
            DxgiColorSpace: hdrActive ? 12 : 0,
            MinLuminance: tech == PanelTech.OLED ? 0f : 0.05f,
            MaxLuminance: 1000f,
            MaxFullFrameLuminance: tech == PanelTech.OLED ? 250f : 600f,
            PanelTech: tech,
            ClassificationSource: "UnitTest");

    [Theory]
    [InlineData(0x02, true, PanelTech.OLED, "DisplayId2_Tag21_Oled")]
    [InlineData(0x01, true, PanelTech.LCD, "DisplayId2_Tag21_Lcd")]
    [InlineData(0x00, false, PanelTech.LCD, "")]
    public void TryClassifyDisplayId2_ParsesTag21DisplayTechnologyBits(
        byte techBits,
        bool expectedMatched,
        PanelTech expectedTech,
        string expectedSource)
    {
        byte[] edid = new byte[256];
        int ext = 128;
        edid[ext] = 0x70;       // DisplayID extension tag
        edid[ext + 1] = 0x20;   // Version 2.0
        edid[ext + 2] = 32;     // Section payload length
        int pos = ext + 5;
        edid[pos] = 0x21;       // Display Parameters Data Block
        edid[pos + 2] = 28;     // Payload length >= 28
        edid[pos + 30] = (byte)(techBits << 4); // Byte 27 bits [6:4]

        bool matched = PanelDetector.TryClassifyDisplayId2(edid, out PanelTech tech, out string source);

        Assert.Equal(expectedMatched, matched);
        if (expectedMatched)
        {
            Assert.Equal(expectedTech, tech);
            Assert.Equal(expectedSource, source);
        }
    }

    [Fact]
    public void TryClassifyDisplayId2_ReturnsFalse_WhenEdidTooShortOrMissingExtension()
    {
        Assert.False(PanelDetector.TryClassifyDisplayId2(null, out _, out _));
        Assert.False(PanelDetector.TryClassifyDisplayId2(new byte[128], out _, out _));

        byte[] nonDid = new byte[256];
        nonDid[128] = 0x02; // CEA-861, not DisplayID
        Assert.False(PanelDetector.TryClassifyDisplayId2(nonDid, out _, out _));
    }

    [Fact]
    public void ComputeHdrBrightnessGain_ClampsAndAppliesGamma22Curve()
    {
        double at80 = ShaderProfileBuilder.ComputeHdrBrightnessGain(80.0, 80.0);
        Assert.Equal(1.0, at80, precision: 6);

        double at100Over200 = ShaderProfileBuilder.ComputeHdrBrightnessGain(100.0, 200.0);
        Assert.Equal(Math.Pow(0.5, 1.0 / 2.2), at100Over200, precision: 6);

        double floorClamped = ShaderProfileBuilder.ComputeHdrBrightnessGain(1.0, 800.0);
        Assert.Equal(Math.Pow(0.08, 1.0 / 2.2), floorClamped, precision: 6);
    }

    [Fact]
    public void Build_AppliesLcdAndOledProtectionRules()
    {
        var cfg = new SaverConfig();
        cfg.ApplyPresetDefaults("operator");
        cfg.BloomStrength = 0.80;

        var lcd = MakeDisplay(PanelTech.LCD);
        var lcdProf = ShaderProfileBuilder.Build(cfg, lcd);
        Assert.Equal(ProtectionMode.LcdCanonical, lcdProf.ProtectionMode);
        Assert.False(lcdProf.Volumetric);
        Assert.Equal(1.0, lcdProf.BrightnessGain);
        Assert.Equal(0.80, lcdProf.BloomStrength, precision: 4);

        var oled = MakeDisplay(PanelTech.OLED, hdrActive: false);
        var oledOpProf = ShaderProfileBuilder.Build(cfg, oled);
        Assert.Equal(ProtectionMode.Oled2dLissajousOrbit, oledOpProf.ProtectionMode);
        Assert.False(oledOpProf.Volumetric);
        Assert.Equal(0.52, oledOpProf.BrightnessGain, precision: 4);
        Assert.Equal(0.22, oledOpProf.BloomStrength, precision: 4);

        cfg.ApplyPresetDefaults("classic");
        cfg.BloomStrength = 0.80;
        var oledClassicProf = ShaderProfileBuilder.Build(cfg, oled);
        Assert.Equal(ProtectionMode.Oled2dLissajousOrbit, oledClassicProf.ProtectionMode);
        Assert.False(oledClassicProf.Volumetric);
        Assert.Equal(0.68, oledClassicProf.BrightnessGain, precision: 4);
        Assert.Equal(0.30, oledClassicProf.BloomStrength, precision: 4);

        cfg.ApplyPresetDefaults("3d");
        cfg.BloomStrength = 0.80;
        var oled3dProf = ShaderProfileBuilder.Build(cfg, oled);
        Assert.Equal(ProtectionMode.Oled3dVolumetricDrift, oled3dProf.ProtectionMode);
        Assert.True(oled3dProf.Volumetric);
        Assert.Equal(0.68, oled3dProf.BrightnessGain, precision: 4);
        Assert.Equal(0.30, oled3dProf.BloomStrength, precision: 4);
    }

    [Fact]
    public void Build_Respects3DQuadBudgetOnUltrawideTinyGlyphs()
    {
        var cfg = new SaverConfig();
        cfg.ApplyPresetDefaults("3d");
        cfg.SymbolSizeDip = 5.0;
        cfg.Density = 2.5;

        var ultrawide = MakeDisplay(width: 7680, height: 2160, dpiScale: 1.0);
        var profile = ShaderProfileBuilder.Build(cfg, ultrawide);

        Assert.True(profile.Volumetric);
        Assert.InRange(profile.EffectiveColumns, 24, 260);
        Assert.Contains("density=", profile.QueryString);
    }

    [Fact]
    public void SaverConfig_Sanitize_ClampsOutOfRangeFields()
    {
        var cfg = new SaverConfig
        {
            Preset = "nonexistent-preset",
            FontOverride = "unknown-font",
            Renderer = "INVALID",
            SymbolSizeDip = 999.0,
            AnimationSpeed = 0.0,
            Density = 10.0,
            MasterOpacity = 0.0,
            CustomHueDegrees = -50.0,
            BlankAfterMinutes = 9999,
            OledOrbitXPx = 500
        };

        cfg.Sanitize();

        Assert.Equal("operator", cfg.Preset);
        Assert.Equal("", cfg.FontOverride);
        Assert.Equal("regl", cfg.Renderer);
        Assert.Equal(64.0, cfg.SymbolSizeDip);
        Assert.Equal(0.10, cfg.AnimationSpeed);
        Assert.Equal(2.50, cfg.Density);
        Assert.Equal(0.05, cfg.MasterOpacity);
        Assert.Equal(0.0, cfg.CustomHueDegrees);
        Assert.Equal(240, cfg.BlankAfterMinutes);
        Assert.Equal(120, cfg.OledOrbitXPx);
    }

    [Theory]
    [InlineData("index.html", true)]
    [InlineData("shaders/glsl/rainPass.frag.glsl", true)]
    [InlineData("../outside.txt", false)]
    [InlineData("sub/../../outside.txt", false)]
    [InlineData(@"..\staging_sibling\evil.txt", false)]
    public void IsSafeExtractionPath_RejectsDirectoryTraversalAndSiblingPrefixes(string entryName, bool expectedSafe)
    {
        string baseDir = Path.Combine(Path.GetTempPath(), "mc_zip_test", "staging");
        bool safe = EngineExtractor.IsSafeExtractionPath(baseDir, entryName, out _);
        Assert.Equal(expectedSafe, safe);
    }

#if WINDOWS
    [Fact]
    public void ParseArguments_HandlesScreensaverPreviewSelfTestAndCliModes()
    {
        var s = Program.ParseArguments(["/s", "--simulate-oled"]);
        Assert.Equal(Program.LaunchMode.Screensaver, s.Mode);
        Assert.True(s.SimulateOled);

        var p = Program.ParseArguments(["/p", "123456"]);
        Assert.Equal(Program.LaunchMode.Preview, p.Mode);
        Assert.Equal(new IntPtr(123456), p.TargetHwnd);

        var c = Program.ParseArguments(["/c:654321"]);
        Assert.Equal(Program.LaunchMode.Config, c.Mode);
        Assert.Equal(new IntPtr(654321), c.TargetHwnd);

        var inst = Program.ParseArguments(["--install"]);
        Assert.Equal(Program.LaunchMode.Install, inst.Mode);

        var uninst = Program.ParseArguments(["--uninstall"]);
        Assert.Equal(Program.LaunchMode.Uninstall, uninst.Mode);

        var ver = Program.ParseArguments(["--version"]);
        Assert.Equal(Program.LaunchMode.Version, ver.Mode);

        var st = Program.ParseArguments(["--self-test", "--simulate-oled"]);
        Assert.True(st.SelfTest);
        Assert.True(st.SimulateOled);

        var shortVer = Program.ParseArguments(["-v"]);
        Assert.Equal(Program.LaunchMode.Version, shortVer.Mode);

        var spaceC = Program.ParseArguments(["-c", "98765"]);
        Assert.Equal(Program.LaunchMode.Config, spaceC.Mode);
        Assert.Equal(new IntPtr(98765), spaceC.TargetHwnd);
    }

    [Theory]
    [InlineData("MatrixCalmonical.scr", true)]
    [InlineData("MatrixCalmonical-win-x64.scr", true)]
    [InlineData("MatrixCalmonical-win-arm64.scr", true)]
    [InlineData(@"C:\Windows\System32\MatrixCalmonical.scr", true)]
    [InlineData("OtherSaver.scr", false)]
    [InlineData("MatrixCalmonicalOld.scr", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    public void IsMatrixCalmonicalPath_MatchesExpectedFilenamesOnly(string? candidate, bool expected)
    {
        Assert.Equal(expected, ScreensaverInstaller.IsMatrixCalmonicalPath(candidate));
    }

    [Fact]
    public void ResolveRegistrationPath_HandlesSpacesAndNonSpacePaths()
    {
        string noSpace = @"C:\MatrixCalmonical\MatrixCalmonical.scr";
        Assert.Equal(noSpace, ScreensaverInstaller.ResolveRegistrationPath(noSpace));

        string dirWithSpace = Path.Combine(Path.GetTempPath(), "mc test dir");
        Directory.CreateDirectory(dirWithSpace);
        try
        {
            string fileWithSpace = Path.Combine(dirWithSpace, "MatrixCalmonical.scr");
            File.WriteAllText(fileWithSpace, "");
            string resolved = ScreensaverInstaller.ResolveRegistrationPath(fileWithSpace);
            Assert.False(string.IsNullOrWhiteSpace(resolved));
            Assert.True(File.Exists(resolved));
            Assert.True(ScreensaverInstaller.IsMatrixCalmonicalPath(resolved));
        }
        finally
        {
            try { Directory.Delete(dirWithSpace, recursive: true); } catch { }
        }
    }
#else
    [Fact]
    public void UnixParseArguments_HandlesScreensaverWizardFinderPsnAndSelfTestModes()
    {
        var s = Program.ParseArguments(["--screensaver", "--simulate-oled"]);
        Assert.Equal(Program.LaunchMode.Screensaver, s.Mode);
        Assert.True(s.SimulateOled);

        var wiz = Program.ParseArguments(["-psn_0_12345", "--wizard"]);
        Assert.Equal(Program.LaunchMode.Config, wiz.Mode);
        Assert.True(wiz.OpenWizard);

        var inst = Program.ParseArguments(["--install"]);
        Assert.Equal(Program.LaunchMode.Install, inst.Mode);

        var uninst = Program.ParseArguments(["--uninstall"]);
        Assert.Equal(Program.LaunchMode.Uninstall, uninst.Mode);

        var ver = Program.ParseArguments(["--version"]);
        Assert.Equal(Program.LaunchMode.Version, ver.Mode);

        var st = Program.ParseArguments(["--self-test", "--simulate-oled"]);
        Assert.True(st.SelfTest);
        Assert.True(st.SimulateOled);
    }
#endif

    [Fact]
    public void TryClassifyDisplayId2_RejectsTruncatedBlockLength()
    {
        byte[] edid = new byte[256];
        int ext = 128;
        edid[ext] = 0x70;
        edid[ext + 1] = 0x20;
        edid[ext + 2] = 10; // Section length too small for 29-byte Tag 0x21 payload
        int pos = ext + 5;
        edid[pos] = 0x21;
        edid[pos + 2] = 28;
        edid[pos + 30] = 0x20;

        Assert.False(PanelDetector.TryClassifyDisplayId2(edid, out _, out _));
    }

#if WINDOWS
    [Fact]
    public async Task TryAcquireActiveSaverMutex_BlocksConcurrentThreadAcquisition()
    {
        using var first = ScreensaverRunner.TryAcquireActiveSaverMutex();
        if (first is null)
        {
            // Another live screensaver instance holds the mutex on this host; skip contention assertion safely.
            return;
        }

        var second = await Task.Run(() => ScreensaverRunner.TryAcquireActiveSaverMutex());
        Assert.Null(second);
    }

    [Theory]
    [InlineData(Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind.BrowserProcessExited, ProcessRecoveryAction.RecreateWebView)]
    [InlineData(Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind.RenderProcessExited, ProcessRecoveryAction.Reload)]
    [InlineData(Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind.FrameRenderProcessExited, ProcessRecoveryAction.Reload)]
    [InlineData(Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind.RenderProcessUnresponsive, ProcessRecoveryAction.Reload)]
    [InlineData(Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind.GpuProcessExited, ProcessRecoveryAction.Reload)]
    [InlineData(Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind.UtilityProcessExited, ProcessRecoveryAction.Ignore)]
    [InlineData(Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind.PpapiPluginProcessExited, ProcessRecoveryAction.Ignore)]
    public void ClassifyProcessFailure_MapsKindsToRecoveryActions(
        Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind kind,
        ProcessRecoveryAction expected)
    {
        Assert.Equal(expected, SaverForm.ClassifyProcessFailure(kind));
    }
#endif

    [Fact]
    public void NormalizeMonitorOverrides_IsCaseInsensitiveAndDropsInvalidEntries()
    {
        var raw = new Dictionary<string, MonitorPanelOverride>(StringComparer.Ordinal)
        {
            ["SAM7476\\7&36B48320&0&UID512"] = MonitorPanelOverride.ForceOLED,
            ["DEL41A8\\1"] = MonitorPanelOverride.Auto,
            ["BOGUS\\1"] = (MonitorPanelOverride)42,
            [" "] = MonitorPanelOverride.ForceLCD
        };

        var normalized = SaverConfig.NormalizeMonitorOverrides(raw);

        Assert.Single(normalized);
        Assert.True(normalized.TryGetValue("sam7476\\7&36b48320&0&uid512", out var mode));
        Assert.Equal(MonitorPanelOverride.ForceOLED, mode);
        Assert.Empty(SaverConfig.NormalizeMonitorOverrides(null));
    }

    [Fact]
    public void BuildProtectionScript_UsesSingleCancelableOrbitLoop()
    {
        var profile = ShaderProfileBuilder.Build(new SaverConfig(), MakeDisplay(PanelTech.OLED));
        string script = ShaderProfileBuilder.BuildProtectionScript(profile, hideCursor: true);

        Assert.Contains("cancelAnimationFrame(orbitRaf)", script);
        Assert.Contains("if (!orbitRaf)", script);
        Assert.DoesNotContain("orbitRunning", script);
    }

    [Theory]
    [InlineData("MAG 342CQR E2", "MAG 342CQR E2", PanelTech.LCD)]
    [InlineData("MSI MAG342CQR", "MSI MAG342CQR", PanelTech.LCD)]
    [InlineData("MSI MAG 342CQPV", "MAG 342CQPV", PanelTech.LCD)]
    [InlineData("Odyssey G95NC", "Odyssey G95NC", PanelTech.LCD)]
    [InlineData("DELL AW2725QF", "DELL AW2725QF", PanelTech.LCD)]
    [InlineData("DELL AW2725DM", "DELL AW2725DM", PanelTech.LCD)]
    [InlineData("MSI MAG321UPF", "MSI MAG321UPF", PanelTech.LCD)]
    [InlineData("MSI MEG 342C QD-OLED", "MEG 342C", PanelTech.OLED)]
    [InlineData("MEG 342C", "MEG 342C", PanelTech.OLED)]
    [InlineData("DELL AW2725DF", "AW2725DF", PanelTech.OLED)]
    [InlineData("DELL AW2725Q", "AW2725Q", PanelTech.OLED)]
    [InlineData("MSI MAG321UP", "MAG321UP", PanelTech.OLED)]
    [InlineData("MSI MPG 341CQP", "MPG 341CQP", PanelTech.OLED)]
    public void ClassifyPanel_DistinguishesLcdAndOledModelNamesWithoutPrefixCollisions(
        string friendlyName,
        string edidName,
        PanelTech expected)
    {
        var cfg = new SaverConfig();
        var (tech, _) = PanelDetector.ClassifyPanel(
            cfg,
            simulateOled: false,
            monitorKey: "TEST\\1",
            friendlyName: friendlyName,
            edid: null,
            edidMonitorName: edidName,
            hdrActive: false,
            dxgi: null);

        Assert.Equal(expected, tech);
    }

    [Fact]
    public void ClassifyPanel_Hdr400VaLcdDoesNotFalsePositiveOnDxgiAblHeuristic()
    {
        var cfg = new SaverConfig();
        var hdr400Va = new DxgiOutputInfo(
            MonitorHandle: IntPtr.Zero,
            DeviceName: @"\\.\DISPLAY2",
            BitsPerColor: 10,
            ColorSpace: 12,
            MinLuminance: 0f,
            MaxLuminance: 417.7f,
            MaxFullFrameLuminance: 276.8f);

        var (vaTech, _) = PanelDetector.ClassifyPanel(
            cfg,
            simulateOled: false,
            monitorKey: "GENERIC\\VA",
            friendlyName: "Generic 34 Curved",
            edid: null,
            edidMonitorName: null,
            hdrActive: true,
            dxgi: hdr400Va);
        Assert.Equal(PanelTech.LCD, vaTech);

        var realOledHdr = new DxgiOutputInfo(
            MonitorHandle: IntPtr.Zero,
            DeviceName: @"\\.\DISPLAY3",
            BitsPerColor: 10,
            ColorSpace: 12,
            MinLuminance: 0.0001f,
            MaxLuminance: 993f,
            MaxFullFrameLuminance: 254f);

        var (oledTech, oledSource) = PanelDetector.ClassifyPanel(
            cfg,
            simulateOled: false,
            monitorKey: "GENERIC\\OLED",
            friendlyName: "Generic HDR Display",
            edid: null,
            edidMonitorName: null,
            hdrActive: true,
            dxgi: realOledHdr);
        Assert.Equal(PanelTech.OLED, oledTech);
        Assert.Equal("DxgiHdrAblHeuristic", oledSource);
    }

    [Theory]
    [InlineData("operator", 0.52, 0.22)]
    [InlineData("classic", 0.68, 0.30)]
    [InlineData("megacity", 0.68, 0.30)]
    [InlineData("resurrections", 0.68, 0.30)]
    [InlineData("nightmare", 0.68, 0.30)]
    [InlineData("paradise", 0.68, 0.30)]
    public void Build_Preserves2dGeometryWithLissajousOrbitOnOledAcrossAll2dPresets(
        string preset,
        double expectedGain,
        double expectedBloomCap)
    {
        var cfg = new SaverConfig();
        cfg.ApplyPresetDefaults(preset);
        cfg.BloomStrength = 0.80;

        var oled = MakeDisplay(PanelTech.OLED, hdrActive: false);
        var profile = ShaderProfileBuilder.Build(cfg, oled);

        Assert.Equal(ProtectionMode.Oled2dLissajousOrbit, profile.ProtectionMode);
        Assert.False(profile.Volumetric);
        Assert.Equal(expectedGain, profile.BrightnessGain, precision: 4);
        Assert.Equal(expectedBloomCap, profile.BloomStrength, precision: 4);
        Assert.Contains("volumetric=false", profile.EngineUrl);
    }
}
