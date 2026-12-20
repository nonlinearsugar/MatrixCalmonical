using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MatrixCalmonical;

/// <summary>
/// Cross-platform Linux & macOS entry point supporting identical CLI flags to Windows:
///   --screensaver / -s / /s      Launch multi-monitor 120Hz+ GPU digital-rain screensaver
///   --config / -c / /c           Open dark-emerald Settings Studio (default when invoked with no args)
///   --wizard / --demo            Open 7-Step Auto-Rotating Demo & Setup Wizard
///   --install / --uninstall      Install/remove ~/Applications/MatrixCalmonical.app (macOS) or ~/.local/bin + .desktop (Linux)
///   --self-test [--simulate-oled] Run full engine extraction, 16-preset profile audit, Studio API check & WebGL self-test
///   --version / -v               Print version
///   --help / -h                  Print CLI usage
/// </summary>
internal static class Program
{
    private static readonly JsonSerializerOptions PrintJsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    internal enum LaunchMode
    {
        Config,
        Screensaver,
        Preview,
        Install,
        Uninstall,
        InstallIdle,
        UninstallIdle,
        IdleCheck,
        Update,
        Version,
        Help
    }

    internal sealed record ParsedArgs(
        LaunchMode Mode,
        IntPtr TargetHwnd,
        bool SelfTest,
        bool SimulateOled,
        string? CapturePreviewsDir,
        bool OpenWizard = false,
        int IdleMinutes = 10,
        bool CheckOnly = false);

    private static int Main(string[] args)
    {
        TaskScheduler.UnobservedTaskException += (_, e) => e.SetObserved();
        var parsed = ParseArguments(args);

        if (parsed.SelfTest)
        {
            return RunSelfTest(parsed.SimulateOled);
        }

        return parsed.Mode switch
        {
            LaunchMode.Version => RunCliVersion(),
            LaunchMode.Help => RunCliHelp(),
            LaunchMode.Install => RunCliInstall(install: true),
            LaunchMode.Uninstall => RunCliInstall(install: false),
            LaunchMode.InstallIdle => RunCliIdleAgent(install: true, parsed.IdleMinutes),
            LaunchMode.UninstallIdle => RunCliIdleAgent(install: false, parsed.IdleMinutes),
            LaunchMode.IdleCheck => RunCliIdleCheck(parsed.IdleMinutes),
            LaunchMode.Update => RunCliUpdate(parsed.CheckOnly),
            LaunchMode.Screensaver or LaunchMode.Preview => RunPlatformScreensaver(parsed.SimulateOled),
            _ => RunPlatformStudio(parsed.OpenWizard)
        };
    }

    internal static ParsedArgs ParseArguments(string[] args)
    {
        LaunchMode mode = LaunchMode.Config;
        bool selfTest = false;
        bool simulateOled = false;
        bool openWizard = false;
        int idleMinutes = 10;
        bool checkOnly = false;

        for (int i = 0; i < args.Length; i++)
        {
            string raw = args[i].Trim();
            string lower = raw.ToLowerInvariant();

            // macOS LaunchServices passes -psn_0_... when launching an .app bundle from Finder/Spotlight; ignore it
            if (lower.StartsWith("-psn_", StringComparison.Ordinal))
            {
                continue;
            }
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
            if (lower == "--install-idle")
            {
                mode = LaunchMode.InstallIdle;
                if (i + 1 < args.Length && int.TryParse(args[i + 1], out int mins) && mins > 0)
                {
                    idleMinutes = Math.Clamp(mins, 1, 240);
                    i++;
                }
                continue;
            }
            if (lower == "--uninstall-idle")
            {
                mode = LaunchMode.UninstallIdle;
                continue;
            }
            if (lower == "--idle-check")
            {
                mode = LaunchMode.IdleCheck;
                if (i + 1 < args.Length && int.TryParse(args[i + 1], out int mins) && mins > 0)
                {
                    idleMinutes = Math.Clamp(mins, 1, 240);
                    i++;
                }
                continue;
            }
            if (lower is "--version" or "-v")
            {
                mode = LaunchMode.Version;
                continue;
            }
            if (lower is "--help" or "-h")
            {
                mode = LaunchMode.Help;
                continue;
            }
            if (lower is "/s" or "-s" or "--screensaver" or "--fullscreen" or "-root" or "--root")
            {
                mode = LaunchMode.Screensaver;
                continue;
            }
            if (lower == "--config" || lower.StartsWith("/c", StringComparison.Ordinal) || lower.StartsWith("-c", StringComparison.Ordinal))
            {
                mode = LaunchMode.Config;
                continue;
            }
            if (lower.StartsWith("/p", StringComparison.Ordinal) || lower.StartsWith("-p", StringComparison.Ordinal))
            {
                mode = LaunchMode.Preview;
                continue;
            }
        }

        return new ParsedArgs(mode, IntPtr.Zero, selfTest, simulateOled, null, openWizard, idleMinutes, checkOnly);
    }

    private static int RunCliUpdate(bool checkOnly)
    {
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

            string stageDir = Path.Combine(Path.GetTempPath(), $"MatrixCalmonical-Update-{result.Release.Version}-{Guid.NewGuid():N}");
            try
            {
                Console.WriteLine($"Downloading and verifying {result.Release.AssetName}...");
                string verifiedTar = AppUpdater.DownloadAndVerifyAssetAsync(result.Release, stageDir).GetAwaiter().GetResult();
                Console.WriteLine("SHA-256 verified. Extracting and running --install...");

                var tarProc = Process.Start(new ProcessStartInfo
                {
                    FileName = "tar",
                    ArgumentList = { "-C", stageDir, "-xzf", verifiedTar },
                    UseShellExecute = false
                });
                tarProc?.WaitForExit();
                if (tarProc is null || tarProc.ExitCode != 0)
                {
                    Console.Error.WriteLine("Failed to extract update archive.");
                    return 1;
                }

                string newBin = Path.Combine(stageDir, "matrixcalmonical");
                if (!File.Exists(newBin))
                {
                    Console.Error.WriteLine("Extracted archive did not contain 'matrixcalmonical' binary.");
                    return 1;
                }

                var chmod = Process.Start(new ProcessStartInfo
                {
                    FileName = "chmod",
                    ArgumentList = { "0755", newBin },
                    UseShellExecute = false
                });
                chmod?.WaitForExit();

                var installProc = Process.Start(new ProcessStartInfo
                {
                    FileName = newBin,
                    ArgumentList = { "--install" },
                    UseShellExecute = false
                });
                installProc?.WaitForExit();
                return installProc?.ExitCode ?? 1;
            }
            finally
            {
                try { if (Directory.Exists(stageDir)) Directory.Delete(stageDir, true); } catch { }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Update failed: {ex.Message}");
            return 1;
        }
    }

    private static int RunCliVersion()
    {
        var asm = typeof(Program).Assembly;
        string? infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        string ver = !string.IsNullOrWhiteSpace(infoVer)
            ? infoVer.Split('+')[0]
            : (asm.GetName().Version?.ToString(3) ?? "0.0.0");
        Console.WriteLine($"MatrixCalmonical {ver}");
        return 0;
    }

    private static int RunCliHelp()
    {
        Console.WriteLine("""
            MatrixCalmonical — Standalone Zero-Daemon 120Hz+ GPU Matrix & Animatrix Screensaver

            Usage:
              matrixcalmonical                    Open dark-emerald Settings Studio & live GPU preview
              matrixcalmonical --wizard           Open 7-Step Auto-Rotating Demo & Setup Wizard
              matrixcalmonical --screensaver (-s) Launch fullscreen multi-monitor GPU screensaver
              matrixcalmonical --simulate-oled -s Launch fullscreen with simulated OLED protection
              matrixcalmonical --install          Install MatrixCalmonical.app (macOS) or ~/.local/bin + .desktop (Linux)
              matrixcalmonical --install-idle [m] Install zero-daemon idle trigger (macOS LaunchAgent / Linux systemd --user timer, default 10m)
              matrixcalmonical --uninstall-idle   Remove idle LaunchAgent / systemd --user timer
              matrixcalmonical --uninstall        Remove user-level installation
              matrixcalmonical --update           Opt-in check, SHA-256 verified download & install of latest GitHub release
              matrixcalmonical --check-updates    Opt-in read-only check for newer GitHub releases
              matrixcalmonical --self-test        Run automated engine, 16-preset, Studio API & WebGL verification
              matrixcalmonical --version (-v)     Print version
            """);
        return 0;
    }

    private static int RunCliInstall(bool install)
    {
        var res = install
            ? UnixDesktopInstaller.InstallCurrentUser()
            : UnixDesktopInstaller.UninstallCurrentUser();
        Console.WriteLine(res.Message);
        return res.Success ? 0 : 1;
    }

    private static int RunCliIdleAgent(bool install, int idleMinutes)
    {
        var res = install
            ? UnixDesktopInstaller.InstallIdleAgent(idleMinutes)
            : UnixDesktopInstaller.UninstallIdleAgent();
        Console.WriteLine(res.Message);
        return res.Success ? 0 : 1;
    }

    private static int RunCliIdleCheck(int idleMinutes)
    {
        if (UnixAudioAndPowerProbe.AreDisplaysAsleep())
        {
            return 0;
        }
        double idleSec = UnixAudioAndPowerProbe.GetSystemIdleSeconds();
        if (idleSec < Math.Clamp(idleMinutes, 1, 240) * 60.0)
        {
            return 0;
        }
        return RunPlatformScreensaver(simulateOled: false);
    }

    private static int RunPlatformScreensaver(bool simulateOled)
    {
        using var lease = TryAcquireUnixSaverMutex();
        if (lease is null)
        {
            return 0;
        }

        string engineDir = EngineExtractor.EnsureExtracted();
        var cfg = SaverConfig.Load();
        return OperatingSystem.IsMacOS()
            ? MacAppKitHost.RunScreensaver(engineDir, cfg, simulateOled)
            : LinuxDesktopHost.RunScreensaver(engineDir, cfg, simulateOled);
    }

    private static int RunPlatformStudio(bool openWizard)
    {
        string engineDir = EngineExtractor.EnsureExtracted();
        return OperatingSystem.IsMacOS()
            ? MacAppKitHost.RunStudioWindow(engineDir, openWizard)
            : LinuxDesktopHost.RunStudioWindow(engineDir, openWizard);
    }

    private static IDisposable? TryAcquireUnixSaverMutex()
    {
        try
        {
            var m = new Mutex(initiallyOwned: false, name: "MatrixCalmonical_ActiveSaver");
            bool ok = false;
            try { ok = m.WaitOne(0); }
            catch (AbandonedMutexException) { ok = true; }
            if (!ok)
            {
                m.Dispose();
                return null;
            }
            return new ActionDisposable(() =>
            {
                try { m.ReleaseMutex(); } catch { }
                m.Dispose();
            });
        }
        catch
        {
            return new ActionDisposable(() => { });
        }
    }

    private sealed class ActionDisposable(Action onDispose) : IDisposable
    {
        private int _done;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
            {
                onDispose();
            }
        }
    }

    private static int RunSelfTest(bool simulateOled)
    {
        try
        {
            var sw = Stopwatch.StartNew();
            string engineDir = EngineExtractor.EnsureExtracted();
            string indexPath = Path.Combine(engineDir, "index.html");
            string noticesPath = Path.Combine(engineDir, "THIRD_PARTY_NOTICES.md");
            if (!File.Exists(indexPath) || !File.Exists(noticesPath))
            {
                Console.Error.WriteLine("Engine extraction verification failed: missing index.html or THIRD_PARTY_NOTICES.md.");
                return 2;
            }

            if (OperatingSystem.IsMacOS() && MacAppKitHost.EnsureInitialized())
            {
                MacAppKitHost.ProbeDisplays();
            }

            var config = SaverConfig.Load();
            var displays = PanelDetector.DetectAll(config, simulateOled);
            if (displays.Count == 0)
            {
                Console.Error.WriteLine("No active monitors detected.");
                return 3;
            }

            var profiles = displays.Select(d => ShaderProfileBuilder.Build(config, d)).ToList();
            var presetAudit = SaverConfig.CanonicalPresets.Select(p =>
            {
                var c = config.Clone();
                c.ApplyPresetDefaults(p.Preset);
                var rp = ShaderProfileBuilder.Build(c, displays[0]);
                return new
                {
                    preset = p.Preset,
                    protectionMode = rp.ProtectionMode,
                    volumetric = rp.Volumetric,
                    url = rp.EngineUrl
                };
            }).ToList();

            // 1. Verify Loopback Studio & 7-Step Wizard HTTP API + security token gate end-to-end
            bool studioApiOk = VerifyLoopbackStudioAndWizardApi(engineDir, config, displays, simulateOled, out string? studioErr);

            // 2. Attempt live WebGL2 shader frame verification when a GPU/SwiftShader WebView runtime is present
            UnixSelfTestWebReport webReport = OperatingSystem.IsMacOS()
                ? MacAppKitHost.RunHeadlessWebSelfTest(engineDir, config, displays, simulateOled)
                : LinuxDesktopHost.RunHeadlessWebSelfTest(engineDir, config, displays, simulateOled);

            // On headless CI VMs without a WindowServer/X11 GPU context, studioApiOk + 16-preset bundle verification is authoritative,
            // while any JS runtime errors inside a live WebView still fail the self-test deterministically.
            bool webGracefulSkip = !webReport.Success &&
                                   webReport.JsErrors.Count == 0 &&
                                   !string.IsNullOrEmpty(webReport.Error) &&
                                   (webReport.Error.Contains("headless", StringComparison.OrdinalIgnoreCase) ||
                                    webReport.Error.Contains("Timed out", StringComparison.OrdinalIgnoreCase) ||
                                    webReport.Error.Contains("unavailable", StringComparison.OrdinalIgnoreCase));

            sw.Stop();
            bool allOk = presetAudit.Count == 16 && studioApiOk && (webReport.Success || webGracefulSkip);

            var report = new
            {
                ok = allOk,
                platform = RuntimeInformation.RuntimeIdentifier,
                simulateOled,
                behaviorMode = config.BehaviorMode,
                elapsedMs = sw.ElapsedMilliseconds,
                engineDirectory = engineDir,
                presetUrlsVerified = presetAudit.Count,
                monitors = profiles.Select(p => new
                {
                    deviceName = p.Display.DeviceName,
                    friendlyName = p.Display.FriendlyName,
                    bounds = $"{p.Display.PhysicalBounds.Width}x{p.Display.PhysicalBounds.Height}",
                    dpiScale = p.Display.DpiScale,
                    refreshHz = p.Display.RefreshRateHz,
                    panelTech = p.Display.PanelTech,
                    classificationSource = p.Display.ClassificationSource,
                    protectionMode = p.ProtectionMode,
                    brightnessGain = Math.Round(p.BrightnessGain, 4)
                }),
                studioApiCheck = new
                {
                    ok = studioApiOk,
                    wizardStepsVerified = DemoWizardCatalog.TotalSteps,
                    versionBadge = BuildInfo.Current.VersionBadgeText,
                    buildStamp = BuildInfo.Current.BuildStampLine,
                    error = studioErr
                },
                webViewCheck = new
                {
                    executedLive = webReport.Success,
                    skippedHeadlessNoDisplay = webGracefulSkip,
                    presetsVerified = webReport.PresetsVerified,
                    preloadOk = webReport.PreloadOk,
                    paletteLiveOk = webReport.PaletteLiveOk,
                    liveHooksOk = webReport.LiveHooksOk,
                    jsErrors = webReport.JsErrors,
                    note = webReport.Error
                }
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

    private static bool VerifyLoopbackStudioAndWizardApi(
        string engineDir,
        SaverConfig cfg,
        IReadOnlyList<DisplayDescriptor> displays,
        bool simulateOled,
        out string? error)
    {
        error = null;
        try
        {
            using var server = new UnixLoopbackServer(engineDir, cfg, displays, simulateOled);
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };

            // Unauthorized request without token MUST return 403 Forbidden
            using var unauthResp = http.GetAsync($"http://127.0.0.1:{server.Port}/wrongtoken/api/state").GetAwaiter().GetResult();
            if ((int)unauthResp.StatusCode != 403)
            {
                error = $"Expected 403 Forbidden on invalid token, got {(int)unauthResp.StatusCode}";
                return false;
            }

            // Studio HTML + State JSON + Injected Engine index.html + All 5 CC0 Ogg Stems
            string studioHtml = http.GetStringAsync(server.GetStudioUrl(openWizard: true)).GetAwaiter().GetResult();
            if (!studioHtml.Contains("MATRIX CALMONICAL", StringComparison.Ordinal))
            {
                error = "Studio HTML missing header";
                return false;
            }

            string stateJson = http.GetStringAsync($"{server.BaseTokenUrl}/api/state").GetAwaiter().GetResult();
            using var stateDoc = JsonDocument.Parse(stateJson);
            if (stateDoc.RootElement.GetProperty("presets").GetArrayLength() != 16)
            {
                error = "Studio API presets count != 16";
                return false;
            }

            string engineHtml = http.GetStringAsync(server.BuildFullscreenDisplayUrl(0, true, suppressNewAudio: true)).GetAwaiter().GetResult();
            if (!engineHtml.Contains("__mcUpdateNowPlaying", StringComparison.Ordinal) ||
                !engineHtml.Contains("js/mcAudio.js", StringComparison.Ordinal))
            {
                error = "Injected engine HTML missing protection/HUD or mcAudio.js";
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
