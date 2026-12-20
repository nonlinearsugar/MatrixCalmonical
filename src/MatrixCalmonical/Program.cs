using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using WinFormsWebView2 = Microsoft.Web.WebView2.WinForms.WebView2;

namespace MatrixCalmonical;

internal static class Program
{
    private static readonly JsonSerializerOptions PrintJsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [STAThread]
    private static int Main(string[] args)
    {
        NativeWin32.SetProcessDpiAwarenessContext(NativeWin32.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        System.Windows.Forms.Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        System.Windows.Forms.Application.EnableVisualStyles();
        System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);

        var parsed = ParseArguments(args);
        bool isDiagnosticRun = parsed.SelfTest || !string.IsNullOrWhiteSpace(parsed.CapturePreviewsDir);
        InstallGlobalExceptionHandlers(isDiagnosticRun ? LaunchMode.Config : parsed.Mode);

        if (parsed.SelfTest)
        {
            return RunSelfTest(parsed.SimulateOled);
        }

        if (!string.IsNullOrWhiteSpace(parsed.CapturePreviewsDir))
        {
            return RunCapturePreviews(parsed.CapturePreviewsDir);
        }

        int exitCode = parsed.Mode switch
        {
            LaunchMode.Screensaver => ScreensaverRunner.Run(parsed.SimulateOled),
            LaunchMode.Preview => MiniPreviewHost.Run(parsed.TargetHwnd),
            LaunchMode.Install => RunCliInstall(install: true),
            LaunchMode.Uninstall => RunCliInstall(install: false),
            LaunchMode.Update => RunCliUpdate(parsed.CheckOnly),
            LaunchMode.Version => RunCliVersion(),
            _ => RunConfigWindow(parsed.TargetHwnd, parsed.OpenWizard)
        };

        // Guarantee zero lingering background COM/WebView2/SystemEvents threads once the UI or CLI session completes.
        Environment.Exit(exitCode);
        return exitCode;
    }

    internal enum LaunchMode
    {
        Config,
        Screensaver,
        Preview,
        Install,
        Uninstall,
        Update,
        Version
    }

    internal sealed record ParsedArgs(
        LaunchMode Mode,
        IntPtr TargetHwnd,
        bool SelfTest,
        bool SimulateOled,
        string? CapturePreviewsDir,
        bool OpenWizard = false,
        bool CheckOnly = false);

    internal static ParsedArgs ParseArguments(string[] args)
    {
        LaunchMode mode = LaunchMode.Config;
        IntPtr hwnd = IntPtr.Zero;
        bool selfTest = false;
        bool simulateOled = false;
        bool openWizard = false;
        bool checkOnly = false;
        string? capturePreviewsDir = null;

        for (int i = 0; i < args.Length; i++)
        {
            string raw = args[i].Trim();
            string lower = raw.ToLowerInvariant();

            if (lower == "--self-test")
            {
                selfTest = true;
                continue;
            }
            if (lower is "--wizard" or "--demo")
            {
                mode = LaunchMode.Config;
                openWizard = true;
                continue;
            }
            if (lower == "--capture-previews" && i + 1 < args.Length)
            {
                capturePreviewsDir = args[++i].Trim();
                continue;
            }
            if (lower == "--simulate-oled")
            {
                simulateOled = true;
                continue;
            }
            if (lower == "--install")
            {
                mode = LaunchMode.Install;
                continue;
            }
            if (lower == "--uninstall")
            {
                mode = LaunchMode.Uninstall;
                continue;
            }
            if (lower == "--update")
            {
                mode = LaunchMode.Update;
                continue;
            }
            if (lower is "--check-updates" or "--check-update")
            {
                mode = LaunchMode.Update;
                checkOnly = true;
                continue;
            }
            if (lower == "--check" && mode == LaunchMode.Update)
            {
                checkOnly = true;
                continue;
            }
            if (lower is "--version" or "-v")
            {
                mode = LaunchMode.Version;
                continue;
            }
            if (lower is "/s" or "-s")
            {
                mode = LaunchMode.Screensaver;
                continue;
            }
            if (lower.StartsWith("/c", StringComparison.Ordinal) || lower.StartsWith("-c", StringComparison.Ordinal))
            {
                mode = LaunchMode.Config;
                hwnd = ParseTrailingHwnd(raw, args, ref i);
                continue;
            }
            if (lower.StartsWith("/p", StringComparison.Ordinal) || lower.StartsWith("-p", StringComparison.Ordinal))
            {
                mode = LaunchMode.Preview;
                hwnd = ParseTrailingHwnd(raw, args, ref i);
                continue;
            }
        }

        return new ParsedArgs(mode, hwnd, selfTest, simulateOled, capturePreviewsDir, openWizard, checkOnly);
    }

    private static int RunCliUpdate(bool checkOnly)
    {
        if (!Console.IsOutputRedirected)
        {
            NativeWin32.AttachConsole(NativeWin32.ATTACH_PARENT_PROCESS);
        }

        try
        {
            var result = AppUpdater.CheckForUpdateAsync().GetAwaiter().GetResult();
            if (!string.IsNullOrWhiteSpace(result.ErrorMessage))
            {
                Console.Error.WriteLine(result.ErrorMessage);
                return 1;
            }

            if (!result.IsUpdateAvailable || result.Release is null)
            {
                Console.WriteLine($"MatrixCalmonical {result.CurrentVersion} is up to date (latest: {result.LatestVersion}).");
                return 0;
            }

            Console.WriteLine($"Update available: v{result.CurrentVersion} -> {result.Release.TagName} ({result.Release.AssetName})");
            if (checkOnly)
            {
                Console.WriteLine($"Release page: {result.Release.HtmlUrl}");
                Console.WriteLine("Run with --update to download, verify SHA-256, and install.");
                return 0;
            }

            string stageDir = Path.Combine(Path.GetTempPath(), $"MatrixCalmonical-Update-{result.Release.Version}");
            Console.WriteLine($"Downloading and verifying {result.Release.AssetName}...");
            string verifiedPath = AppUpdater.DownloadAndVerifyAssetAsync(result.Release, stageDir).GetAwaiter().GetResult();
            Console.WriteLine($"SHA-256 verified. Launching per-user installer ({Path.GetFileName(verifiedPath)})...");
            if (!AppUpdater.LaunchWindowsUpgradeDetached(verifiedPath, passiveUi: false))
            {
                Console.Error.WriteLine("Failed to launch installer process.");
                return 1;
            }
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Update failed: {ex.Message}");
            return 1;
        }
    }

    private static int RunCliVersion()
    {
        if (!Console.IsOutputRedirected)
        {
            NativeWin32.AttachConsole(NativeWin32.ATTACH_PARENT_PROCESS);
        }

        var asm = typeof(Program).Assembly;
        string? infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        string ver = !string.IsNullOrWhiteSpace(infoVer)
            ? infoVer.Split('+')[0]
            : (asm.GetName().Version?.ToString(3) ?? "0.0.0");
        Console.WriteLine($"MatrixCalmonical {ver}");
        return 0;
    }

    private static int RunCliInstall(bool install)
    {
        if (!Console.IsOutputRedirected)
        {
            NativeWin32.AttachConsole(NativeWin32.ATTACH_PARENT_PROCESS);
        }

        var res = install
            ? ScreensaverInstaller.InstallCurrentUser()
            : ScreensaverInstaller.UninstallCurrentUser();
        Console.WriteLine(res.Message);
        return res.Success ? 0 : 1;
    }

    private static bool TryParseHwndValue(string? raw, out IntPtr hwnd)
    {
        hwnd = IntPtr.Zero;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string trimmed = raw.Trim();
        if (!long.TryParse(
                trimmed,
                System.Globalization.NumberStyles.AllowLeadingSign,
                System.Globalization.CultureInfo.InvariantCulture,
                out long val) ||
            val <= 0)
        {
            return false;
        }

        if (IntPtr.Size == 4 && val > int.MaxValue)
        {
            return false;
        }

        hwnd = new IntPtr(val);
        return true;
    }

    private static IntPtr ParseTrailingHwnd(string arg, string[] allArgs, ref int index)
    {
        int colon = arg.IndexOf(':');
        if (colon >= 0)
        {
            string inline = arg[(colon + 1)..].Trim();
            if (!string.IsNullOrEmpty(inline))
            {
                return TryParseHwndValue(inline, out IntPtr inlineHwnd) ? inlineHwnd : IntPtr.Zero;
            }
        }

        if (index + 1 < allArgs.Length && TryParseHwndValue(allArgs[index + 1], out IntPtr nextHwnd))
        {
            index++;
            return nextHwnd;
        }

        return IntPtr.Zero;
    }

    private static int RunConfigWindow(IntPtr ownerHwnd, bool openWizard = false)
    {
        var wpfApp = System.Windows.Application.Current
            ?? new System.Windows.Application
            {
                ShutdownMode = System.Windows.ShutdownMode.OnMainWindowClose
            };
        wpfApp.DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true;
            try
            {
                System.Windows.MessageBox.Show(
                    $"Unexpected error: {e.Exception.Message}",
                    "MatrixCalmonical",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Warning);
            }
            catch { }
        };
        var window = new ConfigWindow(ownerHwnd, enablePreload: true, forceWizardOnOpen: openWizard);
        return wpfApp.Run(window);
    }

    private static void InstallGlobalExceptionHandlers(LaunchMode mode)
    {
        TaskScheduler.UnobservedTaskException += (_, e) => e.SetObserved();

        if (mode is not (LaunchMode.Screensaver or LaunchMode.Preview))
        {
            return;
        }

        // A screensaver or desk.cpl preview must never surface a crash dialog over the desktop or settings host.
        System.Windows.Forms.Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        System.Windows.Forms.Application.ThreadException += (_, _) =>
        {
            if (mode == LaunchMode.Screensaver)
            {
                try { Cursor.Show(); } catch { }
            }
            Environment.Exit(1);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, _) =>
        {
            if (mode == LaunchMode.Screensaver)
            {
                try { Cursor.Show(); } catch { }
            }
            Environment.Exit(1);
        };
    }

    private static int RunSelfTest(bool simulateOled)
    {
        if (!Console.IsOutputRedirected)
        {
            NativeWin32.AttachConsole(NativeWin32.ATTACH_PARENT_PROCESS);
        }

        try
        {
            string engineDir = EngineExtractor.EnsureExtracted();
            string indexPath = Path.Combine(engineDir, "index.html");
            string noticesPath = Path.Combine(engineDir, "THIRD_PARTY_NOTICES.md");
            if (!File.Exists(indexPath) || !File.Exists(noticesPath))
            {
                Console.Error.WriteLine("Engine extraction verification failed: missing index.html or THIRD_PARTY_NOTICES.md.");
                return 2;
            }

            var config = SaverConfig.Load();
            var displays = PanelDetector.DetectAll(config, simulateOled);
            if (displays.Count == 0)
            {
                Console.Error.WriteLine("No active monitors detected.");
                return 3;
            }

            var profiles = displays.Select(d => ShaderProfileBuilder.Build(config, d)).ToList();

            // Also verify non-operator preset URL generation & OLED 3D drift branch
            var classicTestCfg = config.Clone();
            classicTestCfg.ApplyPresetDefaults("classic");
            var classicProfile = ShaderProfileBuilder.Build(classicTestCfg, displays[0]);

            var presetAudit = SaverConfig.CanonicalPresets.Select(p =>
            {
                var c = config.Clone();
                c.ApplyPresetDefaults(p.Preset);
                var rp = ShaderProfileBuilder.Build(c, displays[0]);
                return new
                {
                    preset = p.Preset,
                    fallSpeed = c.FallSpeed,
                    protectionMode = rp.ProtectionMode,
                    volumetric = rp.Volumetric,
                    url = rp.EngineUrl
                };
            }).ToList();

            // Verify WebView2 GLSL/WebGL rendering across operator (cold + preload), Animatrix second_renaissance, paradise, and 3d presets (in-place hot-swap)
            var shaderProbeNames = new[] { "operator", "second_renaissance", "paradise", "3d" };
            var shaderTargets = new List<(string Name, RenderProfile Profile)>();
            for (int i = 0; i < shaderProbeNames.Length; i++)
            {
                string presetName = shaderProbeNames[i];
                var pc = config.Clone();
                pc.ApplyPresetDefaults(presetName);
                shaderTargets.Add((presetName, ShaderProfileBuilder.Build(pc, displays[0], preload: i == 0)));
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            var webViewCheck = RunHeadlessWebViewCheck(engineDir, shaderTargets);
            var configUiCheck = RunOffscreenConfigUiCheck();
            sw.Stop();
            bool allOk = webViewCheck.Success && configUiCheck.Ok;

            var report = new
            {
                ok = allOk,
                simulateOled,
                behaviorMode = config.BehaviorMode,
                elapsedMs = sw.ElapsedMilliseconds,
                engineDirectory = engineDir,
                monitors = profiles.Select(p => new
                {
                    deviceName = p.Display.DeviceName,
                    monitorKey = p.Display.MonitorKey,
                    friendlyName = p.Display.FriendlyName,
                    bounds = $"{p.Display.PhysicalBounds.Width}x{p.Display.PhysicalBounds.Height}@{p.Display.PhysicalBounds.Left},{p.Display.PhysicalBounds.Top}",
                    dpiScale = p.Display.DpiScale,
                    refreshHz = p.Display.RefreshRateHz,
                    hdrActive = p.Display.HdrActive,
                    sdrWhiteNits = Math.Round(p.Display.SdrWhiteNits, 1),
                    dxgiColorSpace = p.Display.DxgiColorSpace,
                    minLuminance = p.Display.MinLuminance,
                    maxLuminance = p.Display.MaxLuminance,
                    maxFullFrameLuminance = p.Display.MaxFullFrameLuminance,
                    panelTech = p.Display.PanelTech,
                    classificationSource = p.Display.ClassificationSource,
                    powerProfile = p.PowerProfile,
                    protectionMode = p.ProtectionMode,
                    brightnessGain = Math.Round(p.BrightnessGain, 4),
                    volumetric = p.Volumetric,
                    symbolSizeDip = p.SymbolSizeDip,
                    effectiveColumns = p.EffectiveColumns,
                    animationSpeed = p.AnimationSpeed,
                    targetFps = p.TargetFps,
                    resolutionScale = p.ResolutionScale,
                    bloomSize = p.BloomSize,
                    bloomStrength = p.BloomStrength,
                    ditherMagnitude = p.DitherMagnitude,
                    url = p.EngineUrl
                }),
                nonOperatorProbe = new
                {
                    preset = "classic",
                    protectionMode = classicProfile.ProtectionMode,
                    volumetric = classicProfile.Volumetric,
                    brightnessGain = Math.Round(classicProfile.BrightnessGain, 4),
                    url = classicProfile.EngineUrl
                },
                presetUrlsVerified = presetAudit.Count,
                paradiseFallSpeed = presetAudit.FirstOrDefault(p => p.preset == "paradise")?.fallSpeed,
                webViewCheck,
                configUiCheck
            };

            Console.WriteLine(JsonSerializer.Serialize(report, PrintJsonOptions));
            return allOk ? 0 : 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.ToString());
            return 1;
        }
    }

    private sealed record ConfigUiVerificationResult(
        bool Ok,
        int MonitorCardsRendered,
        int WizardStepsVerified,
        string VersionBadge,
        string BuildStamp,
        string? Error);

    private static ConfigUiVerificationResult RunOffscreenConfigUiCheck()
    {
        try
        {
            EngineExtractor.EnsureExtracted();
            var app = System.Windows.Application.Current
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

            win.Show();
            win.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            int cards = win.MonitorsItemsControl.Items.Count;
            int presetCount = win.PresetCombo.Items.Count;
            string versionBadge = win.VersionBadgeText.Text;
            string buildStamp = win.BuildStampText.Text;

            // Verify First-Launch Welcome surface + 6-Step Interactive Demo Wizard surface switching
            win.SwitchSurfaceMode(ConfigSurfaceMode.WelcomeChoice);
            bool welcomeOk = win.WelcomeChoicePanel.Visibility == System.Windows.Visibility.Visible &&
                             win.ManualSettingsScrollViewer.Visibility == System.Windows.Visibility.Collapsed;

            win.EnterWizardMode(startAutoRotate: false);
            int wizardStepsOk = 0;
            for (int step = 0; step < DemoWizardCatalog.TotalSteps; step++)
            {
                if (step > 0)
                {
                    win.WizardState.CurrentStep = (WizardStepId)step;
                    win.EnterWizardStepForVerification((WizardStepId)step);
                }

                bool stepValid = step < DemoWizardCatalog.TotalSteps - 1
                    ? win.WizardCardsItemsControl.Items.Count > 0
                    : win.WizardSummaryItemsControl.Items.Count == 7;
                if (stepValid)
                {
                    wizardStepsOk++;
                }
            }

            win.SwitchSurfaceMode(ConfigSurfaceMode.ManualStudio);
            bool manualRestoredOk = win.ManualSettingsScrollViewer.Visibility == System.Windows.Visibility.Visible &&
                                    win.InteractiveWizardPanel.Visibility == System.Windows.Visibility.Collapsed;

            win.Close();
            win.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);

            bool stampOk = !string.IsNullOrWhiteSpace(versionBadge) &&
                           !string.IsNullOrWhiteSpace(buildStamp) &&
                           !buildStamp.Contains("unavailable", StringComparison.OrdinalIgnoreCase);
            bool presetsOk = presetCount == SaverConfig.CanonicalPresets.Count;
            bool wizardOk = welcomeOk && wizardStepsOk == DemoWizardCatalog.TotalSteps && manualRestoredOk;
            bool ok = cards > 0 && stampOk && presetsOk && wizardOk;
            string? err = cards <= 0
                ? "No monitor cards rendered."
                : (!stampOk ? $"Invalid build stamp: '{versionBadge}' / '{buildStamp}'"
                : (!presetsOk ? $"PresetCombo count {presetCount} != {SaverConfig.CanonicalPresets.Count}"
                : (!wizardOk ? $"Wizard/Welcome surface check failed (welcome={welcomeOk}, steps={wizardStepsOk}/{DemoWizardCatalog.TotalSteps}, manual={manualRestoredOk})" : null)));
            return new ConfigUiVerificationResult(ok, cards, wizardStepsOk, versionBadge, buildStamp, err);
        }
        catch (Exception ex)
        {
            return new ConfigUiVerificationResult(false, 0, 0, "", "", ex.ToString());
        }
    }

    private sealed record PresetWebViewCheck(
        string Preset,
        string LoadMode,
        bool Success,
        bool CanvasFound,
        int CanvasWidth,
        int CanvasHeight,
        int NonBlackPixels,
        int DistinctLumBuckets,
        bool LiveHooksOk,
        long ReadyMs,
        IReadOnlyList<string> JsErrors,
        string? Error);

    private sealed record WebViewVerificationResult(
        bool Success,
        string ControllerMode,
        long ColdReadyMs,
        bool CanvasFound,
        int CanvasWidth,
        int CanvasHeight,
        bool PreloadOk,
        bool PaletteLiveOk,
        bool PauseResumeOk,
        bool LiveHooksOk,
        IReadOnlyList<string> JsErrors,
        IReadOnlyList<PresetWebViewCheck> PresetChecks,
        string? Error);

    private static WebViewVerificationResult RunHeadlessWebViewCheck(
        string engineDir,
        IReadOnlyList<(string Name, RenderProfile Profile)> targets)
    {
        WebViewVerificationResult? result = null;

        using var hostForm = new Form
        {
            Text = "MatrixCalmonical_SelfTest",
            FormBorderStyle = FormBorderStyle.None,
            StartPosition = FormStartPosition.Manual,
            Location = new System.Drawing.Point(-32000, -32000),
            Size = new System.Drawing.Size(640, 360),
            ShowInTaskbar = false,
            BackColor = System.Drawing.Color.Black
        };

        var webView = new WinFormsWebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = System.Drawing.Color.Black
        };
        hostForm.Controls.Add(webView);

        hostForm.Shown += async (_, _) =>
        {
            CoreWebView2CompositionController? compController = null;
            string controllerMode = "WinFormsWebView2";
            try
            {
                var firstProfile = targets[0].Profile;
                var env = await WebViewEnvironmentHost.GetSharedEnvironmentAsync(
                    firstProfile.PowerProfile,
                    explicitScope: "SelfTest");

                CoreWebView2 core;
                try
                {
                    await webView.EnsureCoreWebView2Async(env);
                    core = webView.CoreWebView2;
                }
                catch (System.Runtime.InteropServices.COMException comEx)
                    when (comEx.HResult == unchecked((int)0x80070578))
                {
                    // Windowed child HWND creation returns ERROR_INVALID_WINDOW_HANDLE on non-Default desktops
                    // (e.g. headless/sandboxed desktops); fall back to windowless CompositionController.
                    controllerMode = "CompositionControllerFallback";
                    compController = await env.CreateCoreWebView2CompositionControllerAsync(hostForm.Handle);
                    compController.Bounds = hostForm.ClientRectangle;
                    core = compController.CoreWebView2;
                }

                try { core.IsMuted = true; } catch { }
                core.SetVirtualHostNameToFolderMapping(
                    ShaderProfileBuilder.VirtualHostName,
                    engineDir,
                    CoreWebView2HostResourceAccessKind.Allow);

                var activeJsErrors = new List<string>();
                core.WebMessageReceived += (_, args) =>
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(args.WebMessageAsJson);
                        if (doc.RootElement.TryGetProperty("type", out var t) &&
                            t.GetString() == "jsError" &&
                            doc.RootElement.TryGetProperty("message", out var m))
                        {
                            activeJsErrors.Add(m.GetString() ?? "unknown");
                        }
                    }
                    catch { }
                };

                var presetChecks = new List<PresetWebViewCheck>(targets.Count);
                long coldReadyMs = 0;
                bool preloadOk = false;
                bool paletteLiveOk = false;
                bool pauseResumeOk = false;

                async Task<(int NonBlackPixels, int DistinctLumBuckets, long PipelineTick)> SampleFrameAsync()
                {
                    await core.ExecuteScriptAsync("if (window.__mcRequestFrameSample) window.__mcRequestFrameSample();");
                    for (int sampleAttempt = 0; sampleAttempt < 200; sampleAttempt++)
                    {
                        await Task.Delay(25);
                        string sampleJson = await core.ExecuteScriptAsync("window.__mcLastFrameSample ? JSON.stringify(window.__mcLastFrameSample) : ''");
                        string sampleUnescaped = JsonSerializer.Deserialize<string>(sampleJson) ?? "";
                        if (!string.IsNullOrEmpty(sampleUnescaped))
                        {
                            using var sDoc = JsonDocument.Parse(sampleUnescaped);
                            var sr = sDoc.RootElement;
                            return (
                                sr.GetProperty("nonBlackPixels").GetInt32(),
                                sr.GetProperty("distinctLumBuckets").GetInt32(),
                                sr.GetProperty("pipelineTick").GetInt64());
                        }
                    }
                    return (0, 0, 0);
                }

                var (firstPresetName, firstTargetProfile) = targets[0];
                string? activeScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(
                    ShaderProfileBuilder.BuildProtectionScript(firstTargetProfile, hideCursor: false));

                var navTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                void OnNav(object? _, CoreWebView2NavigationCompletedEventArgs navArgs) =>
                    navTcs.TrySetResult(navArgs.IsSuccess);

                var coldSw = System.Diagnostics.Stopwatch.StartNew();
                core.NavigationCompleted += OnNav;
                bool navOk = false;
                try
                {
                    core.Navigate(firstTargetProfile.EngineUrl);
                    var completed = await Task.WhenAny(navTcs.Task, Task.Delay(10000));
                    navOk = completed == navTcs.Task && await navTcs.Task;
                }
                finally
                {
                    core.NavigationCompleted -= OnNav;
                }

                if (!navOk)
                {
                    presetChecks.Add(new PresetWebViewCheck(
                        firstPresetName,
                        "ColdNavigate",
                        false,
                        false,
                        0,
                        0,
                        0,
                        0,
                        false,
                        coldSw.ElapsedMilliseconds,
                        activeJsErrors.ToArray(),
                        "Navigation failed or timed out."));
                }
                else
                {
                    bool hasCanvas = false;
                    int width = 0;
                    int height = 0;
                    bool hooksReady = false;

                    for (int attempt = 0; attempt < 60; attempt++)
                    {
                        await Task.Delay(attempt == 0 ? 40 : 40);
                        string readyJson = await core.ExecuteScriptAsync(@"
                            (() => {
                                const c = document.querySelector('canvas');
                                const hooks = typeof window.__mcUpdateLive === 'function' &&
                                              typeof window.__mcUpdateProtection === 'function' &&
                                              typeof window.__mcHotSwap === 'function' &&
                                              typeof window.__mcUpdatePaletteFromQuery === 'function' &&
                                              typeof window.__mcSetPaused === 'function' &&
                                              typeof window.__mcConfigureAudio === 'function' &&
                                              typeof window.__mcUpdateAudioEnvelope === 'function' &&
                                              typeof window.__mcUpdateNowPlaying === 'function';
                                return JSON.stringify({
                                    hasCanvas: !!c,
                                    width: c ? c.width : 0,
                                    height: c ? c.height : 0,
                                    hooksReady: hooks
                                });
                            })()
                        ");
                        string readyUnescaped = JsonSerializer.Deserialize<string>(readyJson) ?? "{}";
                        using var readyDoc = JsonDocument.Parse(readyUnescaped);
                        var r = readyDoc.RootElement;
                        hasCanvas = r.GetProperty("hasCanvas").GetBoolean();
                        width = r.GetProperty("width").GetInt32();
                        height = r.GetProperty("height").GetInt32();
                        hooksReady = r.GetProperty("hooksReady").GetBoolean();
                        if (hasCanvas && width > 0 && height > 0 && hooksReady)
                        {
                            break;
                        }
                    }

                    coldSw.Stop();
                    coldReadyMs = coldSw.ElapsedMilliseconds;

                    // Wait up to 4 seconds for background asset preloading to finish
                    for (int attempt = 0; attempt < 40; attempt++)
                    {
                        string preJson = await core.ExecuteScriptAsync("window.__mcPreloadDone === true ? '1' : '0'");
                        if (preJson.Contains('1'))
                        {
                            preloadOk = true;
                            break;
                        }
                        await Task.Delay(100);
                    }

                    var (firstNonBlack, firstBuckets, _) = await SampleFrameAsync();

                    string testQueryJson = JsonSerializer.Serialize(firstTargetProfile.QueryString);
                    string liveTestJson = await core.ExecuteScriptAsync($@"
                        (() => {{
                            const liveOk = typeof window.__mcUpdateLive === 'function';
                            const protOk = typeof window.__mcUpdateProtection === 'function';
                            const palFn = typeof window.__mcUpdatePaletteFromQuery === 'function';
                            const pauseFn = typeof window.__mcSetPaused === 'function';
                            if (liveOk) window.__mcUpdateLive({{ fallSpeed: 0.02, bloomStrength: 0.25 }});
                            if (protOk) window.__mcUpdateProtection({{ brightnessGain: 0.9, opacity: 1.0 }});
                            const palOk = palFn ? window.__mcUpdatePaletteFromQuery({testQueryJson}) : false;
                            let pauseOk = false;
                            if (pauseFn) {{
                                window.__mcSetPaused(true);
                                window.__mcSetPaused(false);
                                pauseOk = true;
                            }}
                            const c = document.querySelector('canvas');
                            const errs = Array.isArray(window.__mcErrors) ? window.__mcErrors : [];
                            const fallSpeedOk = !!(window.__mcConfig && Math.abs(window.__mcConfig.fallSpeed - 0.02) < 1e-6);
                            const bloomOk = !!(window.__mcConfig && Math.abs(window.__mcConfig.bloomStrength - 0.25) < 1e-6);
                            return JSON.stringify({{
                                hasCanvas: !!c,
                                width: c ? c.width : 0,
                                height: c ? c.height : 0,
                                liveHooksOk: liveOk && protOk && fallSpeedOk && bloomOk,
                                paletteLiveOk: !!palOk,
                                pauseResumeOk: pauseOk,
                                errors: errs
                            }});
                        }})()
                    ");

                    await Task.Delay(80);
                    string postErrJson = await core.ExecuteScriptAsync("JSON.stringify(Array.isArray(window.__mcErrors) ? window.__mcErrors : [])");
                    string postErrUnescaped = JsonSerializer.Deserialize<string>(postErrJson) ?? "[]";
                    using (var postDoc = JsonDocument.Parse(postErrUnescaped))
                    {
                        foreach (var err in postDoc.RootElement.EnumerateArray())
                        {
                            string? s = err.GetString();
                            if (!string.IsNullOrWhiteSpace(s) && !activeJsErrors.Contains(s))
                            {
                                activeJsErrors.Add(s);
                            }
                        }
                    }

                    string unescaped = JsonSerializer.Deserialize<string>(liveTestJson) ?? "{}";
                    using var probeDoc = JsonDocument.Parse(unescaped);
                    var root = probeDoc.RootElement;
                    hasCanvas = root.GetProperty("hasCanvas").GetBoolean();
                    width = root.GetProperty("width").GetInt32();
                    height = root.GetProperty("height").GetInt32();
                    bool liveHooksOk = root.GetProperty("liveHooksOk").GetBoolean();
                    paletteLiveOk = root.GetProperty("paletteLiveOk").GetBoolean();
                    pauseResumeOk = root.GetProperty("pauseResumeOk").GetBoolean();
                    foreach (var err in root.GetProperty("errors").EnumerateArray())
                    {
                        string? s = err.GetString();
                        if (!string.IsNullOrWhiteSpace(s) && !activeJsErrors.Contains(s))
                        {
                            activeJsErrors.Add(s);
                        }
                    }

                    bool okFirst = hasCanvas &&
                                   width > 0 &&
                                   height > 0 &&
                                   firstNonBlack > 20 &&
                                   firstBuckets >= 3 &&
                                   liveHooksOk &&
                                   preloadOk &&
                                   paletteLiveOk &&
                                   pauseResumeOk &&
                                   activeJsErrors.Count == 0;
                    presetChecks.Add(new PresetWebViewCheck(
                        firstPresetName,
                        "ColdNavigate",
                        okFirst,
                        hasCanvas,
                        width,
                        height,
                        firstNonBlack,
                        firstBuckets,
                        liveHooksOk,
                        coldReadyMs,
                        activeJsErrors.ToArray(),
                        okFirst ? null : $"Preset '{firstPresetName}' failed canvas, pixel readback ({firstNonBlack}px/{firstBuckets} buckets), preload, or live hook check."));

                    // Now test in-place WebGL hot-swap for all remaining presets
                    for (int i = 1; i < targets.Count; i++)
                    {
                        var (presetName, targetProfile) = targets[i];
                        activeJsErrors.Clear();
                        var hotSw = System.Diagnostics.Stopwatch.StartNew();
                        string qJson = JsonSerializer.Serialize(targetProfile.QueryString);
                        string startRes = await core.ExecuteScriptAsync(
                            $"window.__mcBeginHotSwap ? window.__mcBeginHotSwap({qJson}) : 0");
                        bool swapDone = false;
                        if (int.TryParse(startRes.Trim(), out int expectedId) && expectedId > 0)
                        {
                            for (int attempt = 0; attempt < 250; attempt++)
                            {
                                string doneRes = await core.ExecuteScriptAsync("window.__mcHotSwapDoneId ?? 0");
                                if (int.TryParse(doneRes.Trim(), out int doneId) && doneId >= expectedId)
                                {
                                    swapDone = true;
                                    break;
                                }
                                await Task.Delay(8);
                            }
                        }

                        if (swapDone)
                        {
                            await core.ExecuteScriptAsync(
                                $"if (window.__mcUpdateProtection) window.__mcUpdateProtection({targetProfile.LiveProtectionJson});");
                        }
                        hotSw.Stop();

                        var (hNonBlack, hBuckets, hTick) = swapDone
                            ? await SampleFrameAsync()
                            : (0, 0, 0L);

                        string checkJson = await core.ExecuteScriptAsync(@"
                            (() => {
                                const c = document.querySelector('canvas');
                                const errs = Array.isArray(window.__mcErrors) ? window.__mcErrors : [];
                                const hooksOk = typeof window.__mcUpdateLive === 'function' && typeof window.__mcUpdateProtection === 'function';
                                return JSON.stringify({
                                    hasCanvas: !!c,
                                    width: c ? c.width : 0,
                                    height: c ? c.height : 0,
                                    liveHooksOk: hooksOk,
                                    errors: errs
                                });
                            })()
                        ");
                        string chkUnescaped = JsonSerializer.Deserialize<string>(checkJson) ?? "{}";
                        using var chkDoc = JsonDocument.Parse(chkUnescaped);
                        var cr = chkDoc.RootElement;
                        bool hc = cr.GetProperty("hasCanvas").GetBoolean();
                        int hw = cr.GetProperty("width").GetInt32();
                        int hh = cr.GetProperty("height").GetInt32();
                        bool hHooks = cr.GetProperty("liveHooksOk").GetBoolean() && swapDone;
                        foreach (var err in cr.GetProperty("errors").EnumerateArray())
                        {
                            string? s = err.GetString();
                            if (!string.IsNullOrWhiteSpace(s) && !activeJsErrors.Contains(s))
                            {
                                activeJsErrors.Add(s);
                            }
                        }

                        bool tickOk = !string.Equals(presetName, "paradise", StringComparison.OrdinalIgnoreCase) || hTick >= 3;
                        bool okHot = hc &&
                                     hw > 0 &&
                                     hh > 0 &&
                                     hNonBlack > 20 &&
                                     hBuckets >= 3 &&
                                     tickOk &&
                                     hHooks &&
                                     activeJsErrors.Count == 0;
                        presetChecks.Add(new PresetWebViewCheck(
                            presetName,
                            "HotSwap",
                            okHot,
                            hc,
                            hw,
                            hh,
                            hNonBlack,
                            hBuckets,
                            hHooks,
                            hotSw.ElapsedMilliseconds,
                            activeJsErrors.ToArray(),
                            okHot ? null : $"Preset '{presetName}' failed in-place hot-swap check ({hNonBlack}px/{hBuckets} buckets, tick={hTick})."));
                    }

                    // Verify 48-hour (172,800s) + 20,000,003-frame (> 2^24) simulated continuous uptime precision
                    activeJsErrors.Clear();
                    var longSw = System.Diagnostics.Stopwatch.StartNew();
                    string advJson = await core.ExecuteScriptAsync(
                        "window.__mcAdvanceShaderClockForTest ? JSON.stringify(window.__mcAdvanceShaderClockForTest(172800.37, 20000003)) : '{}'");
                    string advUnescaped = JsonSerializer.Deserialize<string>(advJson) ?? "{}";
                    using var advDoc = JsonDocument.Parse(advUnescaped);
                    bool clockWrappedOk = advDoc.RootElement.TryGetProperty("shaderTimeSec", out var stEl) &&
                                          stEl.GetDouble() is >= 0.0 and < 8192.0 &&
                                          advDoc.RootElement.TryGetProperty("pipelineTick", out var ptEl) &&
                                          ptEl.GetInt64() is >= 2 and <= 720722;
                    var (uNonBlack, uBuckets, _) = await SampleFrameAsync();
                    longSw.Stop();
                    bool okLongUptime = clockWrappedOk && uNonBlack > 20 && uBuckets >= 3 && activeJsErrors.Count == 0;
                    presetChecks.Add(new PresetWebViewCheck(
                        "3d_48h_uptime",
                        "LongUptime48h",
                        okLongUptime,
                        true,
                        width,
                        height,
                        uNonBlack,
                        uBuckets,
                        clockWrappedOk,
                        longSw.ElapsedMilliseconds,
                        activeJsErrors.ToArray(),
                        okLongUptime ? null : $"48h simulated uptime failed (wrapped={clockWrappedOk}, {uNonBlack}px/{uBuckets} buckets)."));
                }

                bool allOk = presetChecks.All(c => c.Success) && preloadOk && paletteLiveOk && pauseResumeOk;
                var primary = presetChecks.FirstOrDefault();
                var allErrors = presetChecks.SelectMany(c => c.JsErrors).Distinct().ToArray();
                result = new WebViewVerificationResult(
                    allOk,
                    controllerMode,
                    coldReadyMs,
                    primary?.CanvasFound ?? false,
                    primary?.CanvasWidth ?? 0,
                    primary?.CanvasHeight ?? 0,
                    preloadOk,
                    paletteLiveOk,
                    pauseResumeOk,
                    presetChecks.All(c => c.LiveHooksOk),
                    allErrors,
                    presetChecks,
                    allOk ? null : "One or more shader preset checks failed.");
            }
            catch (Exception ex)
            {
                result = new WebViewVerificationResult(
                    false,
                    controllerMode,
                    0,
                    false,
                    0,
                    0,
                    false,
                    false,
                    false,
                    false,
                    Array.Empty<string>(),
                    Array.Empty<PresetWebViewCheck>(),
                    ex.ToString());
            }
            finally
            {
                try { compController?.Close(); } catch { }
                try { webView.Dispose(); } catch { }
                if (!hostForm.IsDisposed)
                {
                    hostForm.Close();
                }
            }
        };

        System.Windows.Forms.Application.Run(hostForm);
        return result ?? new WebViewVerificationResult(
            false,
            "None",
            0,
            false,
            0,
            0,
            false,
            false,
            false,
            false,
            Array.Empty<string>(),
            Array.Empty<PresetWebViewCheck>(),
            "Self-test exited without result.");
    }

    private static int RunCapturePreviews(string outDir)
    {
        if (!Console.IsOutputRedirected)
        {
            NativeWin32.AttachConsole(NativeWin32.ATTACH_PARENT_PROCESS);
        }

        try
        {
            Directory.CreateDirectory(outDir);
            string engineDir = EngineExtractor.EnsureExtracted();
            var baseCfg = new SaverConfig();
            var captureDisplay = new DisplayDescriptor(
                MonitorHandle: IntPtr.Zero,
                DeviceName: "CAPTURE",
                MonitorKey: "CAPTURE_1280x720",
                FriendlyName: "Preview Capture",
                DevicePath: "",
                PhysicalBounds: new System.Drawing.Rectangle(0, 0, 1280, 720),
                DpiScale: 1.0,
                IsPrimary: true,
                RefreshRateHz: 60.0,
                HdrActive: false,
                SdrWhiteNits: 80.0,
                BitsPerColor: 8,
                DxgiColorSpace: 0,
                MinLuminance: 0.2f,
                MaxLuminance: 400.0f,
                MaxFullFrameLuminance: 400.0f,
                PanelTech: PanelTech.LCD,
                ClassificationSource: "Capture");

            var presets = new[] { "operator", "3d", "resurrections", "paradise" };
            var targets = presets.Select((preset, i) =>
            {
                var c = baseCfg.Clone();
                c.ApplyPresetDefaults(preset);
                return (Preset: preset, Profile: ShaderProfileBuilder.Build(c, captureDisplay, EffectivePowerProfile.HighPerf, preload: i == 0));
            }).ToList();

            Exception? captureError = null;
            using var hostForm = new Form
            {
                Text = "MatrixCalmonical_Capture",
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.Manual,
                Location = new System.Drawing.Point(-32000, -32000),
                ClientSize = new System.Drawing.Size(1280, 720),
                ShowInTaskbar = false,
                BackColor = System.Drawing.Color.Black
            };

            var webView = new WinFormsWebView2
            {
                Dock = DockStyle.Fill,
                DefaultBackgroundColor = System.Drawing.Color.Black
            };
            hostForm.Controls.Add(webView);

            hostForm.Shown += async (_, _) =>
            {
                CoreWebView2CompositionController? compController = null;
                try
                {
                    var env = await WebViewEnvironmentHost.GetSharedEnvironmentAsync(
                        EffectivePowerProfile.HighPerf,
                        explicitScope: "SelfTest");

                    CoreWebView2 core;
                    try
                    {
                        await webView.EnsureCoreWebView2Async(env);
                        core = webView.CoreWebView2;
                    }
                    catch (System.Runtime.InteropServices.COMException comEx)
                        when (comEx.HResult == unchecked((int)0x80070578))
                    {
                        compController = await env.CreateCoreWebView2CompositionControllerAsync(hostForm.Handle);
                        compController.Bounds = new System.Drawing.Rectangle(0, 0, 1280, 720);
                        core = compController.CoreWebView2;
                    }

                    core.SetVirtualHostNameToFolderMapping(
                        ShaderProfileBuilder.VirtualHostName,
                        engineDir,
                        CoreWebView2HostResourceAccessKind.Allow);

                    await core.AddScriptToExecuteOnDocumentCreatedAsync(
                        ShaderProfileBuilder.BuildProtectionScript(targets[0].Profile, hideCursor: false));

                    var navTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    void OnNav(object? _, CoreWebView2NavigationCompletedEventArgs navArgs) =>
                        navTcs.TrySetResult(navArgs.IsSuccess);

                    core.NavigationCompleted += OnNav;
                    core.Navigate(targets[0].Profile.EngineUrl);
                    await Task.WhenAny(navTcs.Task, Task.Delay(10000));
                    core.NavigationCompleted -= OnNav;

                    for (int a = 0; a < 100; a++)
                    {
                        string ready = await core.ExecuteScriptAsync("window.__mcPreloadDone === true && typeof window.__mcRequestPng === 'function' ? '1' : '0'");
                        if (ready.Contains('1'))
                        {
                            break;
                        }
                        await Task.Delay(50);
                    }

                    async Task CaptureCurrentAsync(string preset)
                    {
                        await core.ExecuteScriptAsync("window.__mcRequestPng && window.__mcRequestPng();");
                        string dataUrl = "";
                        for (int k = 0; k < 200; k++)
                        {
                            await Task.Delay(30);
                            string raw = await core.ExecuteScriptAsync("window.__mcLastPng || ''");
                            string parsedUrl = JsonSerializer.Deserialize<string>(raw) ?? "";
                            if (parsedUrl.StartsWith("data:image/png;base64,", StringComparison.Ordinal))
                            {
                                dataUrl = parsedUrl;
                                break;
                            }
                        }

                        if (string.IsNullOrEmpty(dataUrl))
                        {
                            throw new InvalidOperationException($"Timed out capturing PNG for preset '{preset}'.");
                        }

                        byte[] bytes = Convert.FromBase64String(dataUrl["data:image/png;base64,".Length..]);
                        string outPath = Path.Combine(outDir, $"preview-{preset}.png");
                        await File.WriteAllBytesAsync(outPath, bytes);
                        Console.WriteLine($"Captured {outPath} ({bytes.Length} bytes)");
                    }

                    await CaptureCurrentAsync(targets[0].Preset);

                    for (int i = 1; i < targets.Count; i++)
                    {
                        var (preset, profile) = targets[i];
                        string qJson = JsonSerializer.Serialize(profile.QueryString);
                        string startRes = await core.ExecuteScriptAsync($"window.__mcBeginHotSwap ? window.__mcBeginHotSwap({qJson}) : 0");
                        if (int.TryParse(startRes.Trim(), out int expectedId) && expectedId > 0)
                        {
                            for (int attempt = 0; attempt < 250; attempt++)
                            {
                                string doneRes = await core.ExecuteScriptAsync("window.__mcHotSwapDoneId ?? 0");
                                if (int.TryParse(doneRes.Trim(), out int doneId) && doneId >= expectedId)
                                {
                                    break;
                                }
                                await Task.Delay(8);
                            }
                        }
                        await CaptureCurrentAsync(preset);
                    }
                }
                catch (Exception ex)
                {
                    captureError = ex;
                }
                finally
                {
                    try { compController?.Close(); } catch { }
                    try { webView.Dispose(); } catch { }
                    if (!hostForm.IsDisposed)
                    {
                        hostForm.Close();
                    }
                }
            };

            System.Windows.Forms.Application.Run(hostForm);
            if (captureError is not null)
            {
                Console.Error.WriteLine(captureError.ToString());
                return 1;
            }

            var wpfApp = System.Windows.Application.Current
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

            string opPngPath = Path.Combine(outDir, "preview-operator.png");
            if (File.Exists(opPngPath))
            {
                var bmp = new System.Windows.Media.Imaging.BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(opPngPath, UriKind.Absolute);
                bmp.EndInit();

                win.PreviewFallbackOverlay.Child = new System.Windows.Controls.Image
                {
                    Source = bmp,
                    Stretch = System.Windows.Media.Stretch.UniformToFill
                };
                win.PreviewFallbackOverlay.Visibility = System.Windows.Visibility.Visible;
            }

            win.Show();
            win.UpdateLayout();
            win.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Render);

            int pw = Math.Max(1180, (int)Math.Ceiling(win.ActualWidth));
            int ph = Math.Max(820, (int)Math.Ceiling(win.ActualHeight));
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(
                pw,
                ph,
                96,
                96,
                System.Windows.Media.PixelFormats.Pbgra32);
            rtb.Render(win);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            string uiPath = Path.Combine(outDir, "settings-ui.png");
            using (var fs = File.Create(uiPath))
            {
                encoder.Save(fs);
            }
            Console.WriteLine($"Captured {uiPath}");

            win.Close();
            win.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.ToString());
            return 1;
        }
    }
}
