using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace MatrixCalmonical;

/// <summary>
/// Native Linux multi-monitor desktop host supporting:
/// 1. Tier 1: In-process GTK 3 + WebKit2GTK (4.1 / 4.0) via dynamic NativeLibrary.TryLoad (zero hard .so dependency)
///    for borderless per-monitor fullscreen screensaver windows, blank cursor, and dark Settings Studio.
/// 2. Tier 2: Automatic isolated local Chromium / Chrome / Brave / Edge --app / kiosk / headless WebGL2 fallback when
///    WebKit2GTK is not installed on the workstation or CI runner.
/// </summary>
internal static unsafe class LinuxDesktopHost
{
    private const int GtkWindowToplevel = 0;
    private const int GdkBlankCursor = -2;

    private static IntPtr _gtkLib;
    private static IntPtr _gdkLib;
    private static IntPtr _webkitLib;
    private static IntPtr _gobjLib;
    private static bool _probedLibs;
    private static bool _hasGtkWebKit;
    private static bool _gtkInitialized;

    private static delegate* unmanaged[Cdecl]<IntPtr, IntPtr, int> _gtkInitCheck;
    private static delegate* unmanaged[Cdecl]<int, IntPtr> _gtkWindowNew;
    private static delegate* unmanaged[Cdecl]<IntPtr, byte*, void> _gtkWindowSetTitle;
    private static delegate* unmanaged[Cdecl]<IntPtr, int, int, void> _gtkWindowSetDefaultSize;
    private static delegate* unmanaged[Cdecl]<IntPtr, int, int, void> _gtkWindowMove;
    private static delegate* unmanaged[Cdecl]<IntPtr, int, void> _gtkWindowSetDecorated;
    private static delegate* unmanaged[Cdecl]<IntPtr, void> _gtkWindowFullscreen;
    private static delegate* unmanaged[Cdecl]<IntPtr, IntPtr, int, void> _gtkWindowFullscreenOnMonitor;
    private static delegate* unmanaged[Cdecl]<IntPtr, IntPtr> _gtkWindowGetScreen;
    private static delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void> _gtkContainerAdd;
    private static delegate* unmanaged[Cdecl]<IntPtr, void> _gtkWidgetShowAll;
    private static delegate* unmanaged[Cdecl]<IntPtr, void> _gtkWidgetDestroy;
    private static delegate* unmanaged[Cdecl]<IntPtr, IntPtr> _gtkWidgetGetWindow;
    private static delegate* unmanaged[Cdecl]<int> _gtkEventsPending;
    private static delegate* unmanaged[Cdecl]<int, int> _gtkMainIterationDo;
    private static delegate* unmanaged[Cdecl]<IntPtr, int, IntPtr> _gdkCursorNewForDisplay;
    private static delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void> _gdkWindowSetCursor;
    private static delegate* unmanaged[Cdecl]<IntPtr> _gdkDisplayGetDefault;
    private static delegate* unmanaged[Cdecl]<IntPtr, int> _gdkDisplayGetNMonitors;
    private static delegate* unmanaged[Cdecl]<IntPtr> _webkitWebViewNew;
    private static delegate* unmanaged[Cdecl]<IntPtr, byte*, void> _webkitWebViewLoadUri;
    private static delegate* unmanaged[Cdecl]<IntPtr, IntPtr> _webkitWebViewGetSettings;
    private static delegate* unmanaged[Cdecl]<IntPtr, int, void> _webkitSettingsSetEnableWebgl;
    private static delegate* unmanaged[Cdecl]<IntPtr, int, void> _webkitSettingsSetEnableWebaudio;
    private static delegate* unmanaged[Cdecl]<IntPtr, int, void> _webkitSettingsSetMediaGesture;
    private static delegate* unmanaged[Cdecl]<IntPtr, byte*, IntPtr, IntPtr, IntPtr, int, ulong> _gSignalConnectData;

    private static int _gtkScreensaverClosed;
    private static int _gtkStudioClosed;

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void OnGtkWindowDestroyed(IntPtr widget, IntPtr userData)
    {
        if (userData == (IntPtr)1)
        {
            Interlocked.Exchange(ref _gtkScreensaverClosed, 1);
        }
        else if (userData == (IntPtr)2)
        {
            Interlocked.Exchange(ref _gtkStudioClosed, 1);
        }
    }

    private static bool EnsureGtkWebKitInitialized()
    {
        if (_gtkInitialized)
        {
            return true;
        }

        if (!_probedLibs)
        {
            _probedLibs = true;
            if (OperatingSystem.IsLinux() &&
                NativeLibrary.TryLoad("libgtk-3.so.0", out _gtkLib) &&
                NativeLibrary.TryLoad("libgdk-3.so.0", out _gdkLib) &&
                NativeLibrary.TryLoad("libgobject-2.0.so.0", out _gobjLib) &&
                (NativeLibrary.TryLoad("libwebkit2gtk-4.1.so.0", out _webkitLib) ||
                 NativeLibrary.TryLoad("libwebkit2gtk-4.0.so.37", out _webkitLib)))
            {
                try
                {
                    _gtkInitCheck = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, int>)NativeLibrary.GetExport(_gtkLib, "gtk_init_check");
                    _gtkWindowNew = (delegate* unmanaged[Cdecl]<int, IntPtr>)NativeLibrary.GetExport(_gtkLib, "gtk_window_new");
                    _gtkWindowSetTitle = (delegate* unmanaged[Cdecl]<IntPtr, byte*, void>)NativeLibrary.GetExport(_gtkLib, "gtk_window_set_title");
                    _gtkWindowSetDefaultSize = (delegate* unmanaged[Cdecl]<IntPtr, int, int, void>)NativeLibrary.GetExport(_gtkLib, "gtk_window_set_default_size");
                    _gtkWindowMove = (delegate* unmanaged[Cdecl]<IntPtr, int, int, void>)NativeLibrary.GetExport(_gtkLib, "gtk_window_move");
                    _gtkWindowSetDecorated = (delegate* unmanaged[Cdecl]<IntPtr, int, void>)NativeLibrary.GetExport(_gtkLib, "gtk_window_set_decorated");
                    _gtkWindowFullscreen = (delegate* unmanaged[Cdecl]<IntPtr, void>)NativeLibrary.GetExport(_gtkLib, "gtk_window_fullscreen");
                    NativeLibrary.TryGetExport(_gtkLib, "gtk_window_fullscreen_on_monitor", out IntPtr fsMon);
                    _gtkWindowFullscreenOnMonitor = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, int, void>)fsMon;
                    _gtkWindowGetScreen = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)NativeLibrary.GetExport(_gtkLib, "gtk_window_get_screen");
                    _gtkContainerAdd = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)NativeLibrary.GetExport(_gtkLib, "gtk_container_add");
                    _gtkWidgetShowAll = (delegate* unmanaged[Cdecl]<IntPtr, void>)NativeLibrary.GetExport(_gtkLib, "gtk_widget_show_all");
                    _gtkWidgetDestroy = (delegate* unmanaged[Cdecl]<IntPtr, void>)NativeLibrary.GetExport(_gtkLib, "gtk_widget_destroy");
                    _gtkWidgetGetWindow = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)NativeLibrary.GetExport(_gtkLib, "gtk_widget_get_window");
                    _gtkEventsPending = (delegate* unmanaged[Cdecl]<int>)NativeLibrary.GetExport(_gtkLib, "gtk_events_pending");
                    _gtkMainIterationDo = (delegate* unmanaged[Cdecl]<int, int>)NativeLibrary.GetExport(_gtkLib, "gtk_main_iteration_do");

                    _gdkDisplayGetDefault = (delegate* unmanaged[Cdecl]<IntPtr>)NativeLibrary.GetExport(_gdkLib, "gdk_display_get_default");
                    _gdkCursorNewForDisplay = (delegate* unmanaged[Cdecl]<IntPtr, int, IntPtr>)NativeLibrary.GetExport(_gdkLib, "gdk_cursor_new_for_display");
                    _gdkWindowSetCursor = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)NativeLibrary.GetExport(_gdkLib, "gdk_window_set_cursor");
                    NativeLibrary.TryGetExport(_gdkLib, "gdk_display_get_n_monitors", out IntPtr getNMons);
                    _gdkDisplayGetNMonitors = (delegate* unmanaged[Cdecl]<IntPtr, int>)getNMons;

                    _webkitWebViewNew = (delegate* unmanaged[Cdecl]<IntPtr>)NativeLibrary.GetExport(_webkitLib, "webkit_web_view_new");
                    _webkitWebViewLoadUri = (delegate* unmanaged[Cdecl]<IntPtr, byte*, void>)NativeLibrary.GetExport(_webkitLib, "webkit_web_view_load_uri");
                    _webkitWebViewGetSettings = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)NativeLibrary.GetExport(_webkitLib, "webkit_web_view_get_settings");
                    NativeLibrary.TryGetExport(_webkitLib, "webkit_settings_set_enable_webgl", out IntPtr setGl);
                    _webkitSettingsSetEnableWebgl = (delegate* unmanaged[Cdecl]<IntPtr, int, void>)setGl;
                    NativeLibrary.TryGetExport(_webkitLib, "webkit_settings_set_enable_webaudio", out IntPtr setWa);
                    _webkitSettingsSetEnableWebaudio = (delegate* unmanaged[Cdecl]<IntPtr, int, void>)setWa;
                    NativeLibrary.TryGetExport(_webkitLib, "webkit_settings_set_media_playback_requires_user_gesture", out IntPtr setMg);
                    _webkitSettingsSetMediaGesture = (delegate* unmanaged[Cdecl]<IntPtr, int, void>)setMg;

                    _gSignalConnectData = (delegate* unmanaged[Cdecl]<IntPtr, byte*, IntPtr, IntPtr, IntPtr, int, ulong>)NativeLibrary.GetExport(_gobjLib, "g_signal_connect_data");
                    _hasGtkWebKit = true;
                }
                catch
                {
                    _hasGtkWebKit = false;
                }
            }
        }

        if (!_hasGtkWebKit)
        {
            return false;
        }

        if (_gtkInitCheck(IntPtr.Zero, IntPtr.Zero) == 0)
        {
            return false;
        }

        _gtkInitialized = true;
        return true;
    }

    public static int RunScreensaver(string engineDir, SaverConfig config, bool simulateOled)
    {
        var displays = PanelDetector.DetectAll(config, simulateOled);
        if (displays.Count == 0)
        {
            return 0;
        }

        bool externalPlaying = UnixAudioAndPowerProbe.IsExternalAudioPlaying();
        bool suppressAudio = config.RespectExistingAudio && externalPlaying;
        using var server = new UnixLoopbackServer(engineDir, config, displays, simulateOled);

        if (EnsureGtkWebKitInitialized())
        {
            return RunGtkScreensaverSession(server, config, displays, suppressAudio);
        }

        string? browserExe = LocateChromiumBrowser();
        if (!string.IsNullOrEmpty(browserExe))
        {
            return RunChromiumScreensaverSession(browserExe, server, config, displays, suppressAudio);
        }

        Console.Error.WriteLine("MatrixCalmonical requires either libwebkit2gtk-4.1 (or 4.0) or Chromium/Chrome/Brave/Edge on an active X11/Wayland display.");
        return 1;
    }

    public static int RunStudioWindow(string engineDir, bool openWizard)
    {
        var cfg = SaverConfig.Load();
        var displays = PanelDetector.DetectAll(cfg, simulateOled: false);
        using var server = new UnixLoopbackServer(engineDir, cfg, displays, simulateOled: false);

        if (EnsureGtkWebKitInitialized())
        {
            return RunGtkStudioSession(engineDir, server, openWizard);
        }

        string? browserExe = LocateChromiumBrowser();
        if (!string.IsNullOrEmpty(browserExe))
        {
            return RunChromiumStudioSession(browserExe, engineDir, server, openWizard);
        }

        Console.Error.WriteLine("MatrixCalmonical Settings requires either libwebkit2gtk-4.1 (or 4.0) or Chromium/Chrome/Brave/Edge on an active X11/Wayland display.");
        return 1;
    }

    public static UnixSelfTestWebReport RunHeadlessWebSelfTest(
        string engineDir,
        SaverConfig cfg,
        IReadOnlyList<DisplayDescriptor> displays,
        bool simulateOled)
    {
        using var server = new UnixLoopbackServer(engineDir, cfg, displays, simulateOled);
        var waitTask = server.PrepareSelfTestWaiter();
        var sw = Stopwatch.StartNew();

        // Prefer headless Chromium with SwiftShader/ANGLE WebGL2 in CI & headless servers (works even without X11/Wayland!)
        string? browserExe = LocateChromiumBrowser();
        if (!string.IsNullOrEmpty(browserExe))
        {
            string tempProfile = Path.Combine(Path.GetTempPath(), $"mc_linux_st_{Environment.ProcessId}_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempProfile);
            Process? proc = null;
            try
            {
                string args =
                    $"--headless=new --no-sandbox --disable-gpu-sandbox --use-gl=angle --use-angle=swiftshader --enable-unsafe-swiftshader " +
                    $"--autoplay-policy=no-user-gesture-required --no-first-run --no-default-browser-check --disable-background-networking " +
                    $"--user-data-dir=\"{tempProfile}\" --window-size=640,360 \"{server.GetSelfTestUrl()}\"";
                proc = Process.Start(new ProcessStartInfo(browserExe, args)
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                if (proc is not null)
                {
                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();
                }

                if (waitTask.Wait(TimeSpan.FromSeconds(15)))
                {
                    return waitTask.Result;
                }
            }
            catch { }
            finally
            {
                try { if (proc is { HasExited: false }) proc.Kill(entireProcessTree: true); } catch { }
                proc?.Dispose();
                try { Directory.Delete(tempProfile, recursive: true); } catch { }
            }
        }

        // Fallback to GTK + WebKit2GTK if an X11/Wayland/Xvfb display is active
        if (EnsureGtkWebKitInitialized())
        {
            IntPtr win = _gtkWindowNew(GtkWindowToplevel);
            _gtkWindowSetDecorated(win, 0);
            _gtkWindowSetDefaultSize(win, 640, 360);
            IntPtr wv = CreateConfiguredWebKitView(server.GetSelfTestUrl());
            _gtkContainerAdd(win, wv);
            _gtkWidgetShowAll(win);
            try
            {
                while (!waitTask.IsCompleted && sw.ElapsedMilliseconds < 14_000)
                {
                    PumpGtkEvents();
                    Thread.Sleep(20);
                }
                if (waitTask.IsCompletedSuccessfully)
                {
                    return waitTask.Result;
                }
            }
            finally
            {
                try { _gtkWidgetDestroy(win); PumpGtkEvents(); } catch { }
            }
        }

        return new UnixSelfTestWebReport(
            false,
            sw.ElapsedMilliseconds,
            false,
            false,
            false,
            false,
            [],
            0,
            "No WebGL2 headless browser (Chromium/Chrome) or active X11/Wayland WebKit2GTK display available.");
    }

    private static int RunGtkScreensaverSession(
        UnixLoopbackServer server,
        SaverConfig config,
        IReadOnlyList<DisplayDescriptor> displays,
        bool suppressAudio)
    {
        Interlocked.Exchange(ref _gtkScreensaverClosed, 0);
        var windows = new List<IntPtr>(displays.Count);
        server.UserExitRequested += () => Interlocked.Exchange(ref _gtkScreensaverClosed, 1);

        try
        {
            IntPtr dpy = _gdkDisplayGetDefault();
            IntPtr blankCursor = dpy != IntPtr.Zero ? _gdkCursorNewForDisplay(dpy, GdkBlankCursor) : IntPtr.Zero;
            int gdkMonitorCount = (dpy != IntPtr.Zero && _gdkDisplayGetNMonitors != null)
                ? _gdkDisplayGetNMonitors(dpy)
                : displays.Count;

            for (int i = 0; i < displays.Count; i++)
            {
                var d = displays[i];
                var b = d.PhysicalBounds;
                double scale = d.DpiScale > 0.5 ? d.DpiScale : 1.0;
                int logicalW = Math.Max(320, (int)Math.Round(b.Width / scale));
                int logicalH = Math.Max(240, (int)Math.Round(b.Height / scale));

                IntPtr win = _gtkWindowNew(GtkWindowToplevel);
                _gtkWindowSetDecorated(win, 0);
                SetUtf8Title(win, "MatrixCalmonical");
                _gtkWindowMove(win, b.X, b.Y);
                _gtkWindowSetDefaultSize(win, logicalW, logicalH);

                string url = server.BuildFullscreenDisplayUrl(i, d.IsPrimary, suppressAudio);
                IntPtr wv = CreateConfiguredWebKitView(url);
                _gtkContainerAdd(win, wv);
                ConnectDestroySignal(win, (IntPtr)1);
                _gtkWidgetShowAll(win);

                if (_gtkWindowFullscreenOnMonitor != null && i < gdkMonitorCount)
                {
                    IntPtr screen = _gtkWindowGetScreen(win);
                    if (screen != IntPtr.Zero)
                    {
                        _gtkWindowFullscreenOnMonitor(win, screen, i);
                    }
                    else
                    {
                        _gtkWindowFullscreen(win);
                    }
                }
                else
                {
                    _gtkWindowFullscreen(win);
                }

                if (blankCursor != IntPtr.Zero)
                {
                    IntPtr gdkWin = _gtkWidgetGetWindow(win);
                    if (gdkWin != IntPtr.Zero)
                    {
                        _gdkWindowSetCursor(gdkWin, blankCursor);
                    }
                }
                windows.Add(win);
            }

            var sw = Stopwatch.StartNew();
            long blankMs = config.BlankAfterMinutes > 0 ? config.BlankAfterMinutes * 60_000L : 0L;
            bool blankTriggered = false;
            bool wasAsleep = false;

            while (Volatile.Read(ref _gtkScreensaverClosed) == 0 && !server.IsSessionExitRequested)
            {
                PumpGtkEvents();
                Thread.Sleep(25);

                if (!blankTriggered && blankMs > 0 && sw.ElapsedMilliseconds >= blankMs)
                {
                    blankTriggered = true;
                    server.SetDisplaySleepState(true);
                    TryTriggerLinuxDpmsOff();
                }

                bool asleep = UnixAudioAndPowerProbe.AreDisplaysAsleep();
                if (asleep && !wasAsleep)
                {
                    wasAsleep = true;
                    server.SetDisplaySleepState(true);
                }
                else if (!asleep && wasAsleep)
                {
                    break;
                }
            }
        }
        finally
        {
            foreach (IntPtr w in windows)
            {
                try { _gtkWidgetDestroy(w); } catch { }
            }
            PumpGtkEvents();
        }
        return 0;
    }

    private static int RunGtkStudioSession(string engineDir, UnixLoopbackServer server, bool openWizard)
    {
        Interlocked.Exchange(ref _gtkStudioClosed, 0);
        (SaverConfig Config, bool SimOled)? pendingFs = null;

        server.CloseWindowRequested += () => Interlocked.Exchange(ref _gtkStudioClosed, 1);
        server.TestFullscreenRequested += (c, s) => pendingFs = (c, s);

        IntPtr win = _gtkWindowNew(GtkWindowToplevel);
        SetUtf8Title(win, $"MatrixCalmonical v{BuildInfo.Current.Version} — Screensaver Settings");
        _gtkWindowSetDefaultSize(win, 1180, 820);
        IntPtr wv = CreateConfiguredWebKitView(server.GetStudioUrl(openWizard));
        _gtkContainerAdd(win, wv);
        ConnectDestroySignal(win, (IntPtr)2);
        _gtkWidgetShowAll(win);

        try
        {
            while (Volatile.Read(ref _gtkStudioClosed) == 0)
            {
                PumpGtkEvents();
                Thread.Sleep(25);
                if (pendingFs is { } req)
                {
                    pendingFs = null;
                    RunScreensaver(engineDir, req.Config, req.SimOled);
                }
            }
        }
        finally
        {
            try { if (Volatile.Read(ref _gtkStudioClosed) == 0) _gtkWidgetDestroy(win); } catch { }
            PumpGtkEvents();
        }
        return 0;
    }

    private static int RunChromiumScreensaverSession(
        string browserExe,
        UnixLoopbackServer server,
        SaverConfig config,
        IReadOnlyList<DisplayDescriptor> displays,
        bool suppressAudio)
    {
        string profileDir = Path.Combine(Path.GetTempPath(), $"mc_kiosk_{Environment.ProcessId}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(profileDir);
        var procs = new List<Process>();

        bool isWayland = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));
        string ozoneFlag = isWayland ? "--ozone-platform-hint=auto " : "";

        try
        {
            for (int i = 0; i < displays.Count; i++)
            {
                var b = displays[i].PhysicalBounds;
                string subProf = Path.Combine(profileDir, $"d{i}");
                Directory.CreateDirectory(subProf);
                string url = server.BuildFullscreenDisplayUrl(i, displays[i].IsPrimary, suppressAudio);
                string args =
                    $"{ozoneFlag}--user-data-dir=\"{subProf}\" --no-first-run --no-default-browser-check --disable-background-networking " +
                    $"--no-proxy-server --autoplay-policy=no-user-gesture-required --window-position={b.X},{b.Y} " +
                    $"--window-size={b.Width},{b.Height} --start-fullscreen --kiosk --app=\"{url}\"";

                var p = Process.Start(new ProcessStartInfo(browserExe, args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true
                });
                if (p is not null)
                {
                    p.BeginErrorReadLine();
                    procs.Add(p);
                }
            }

            var sw = Stopwatch.StartNew();
            long blankMs = config.BlankAfterMinutes > 0 ? config.BlankAfterMinutes * 60_000L : 0L;
            bool blankTriggered = false;
            bool wasAsleep = false;

            while (!server.IsSessionExitRequested && procs.Any(p => !p.HasExited))
            {
                Thread.Sleep(60);
                if (!blankTriggered && blankMs > 0 && sw.ElapsedMilliseconds >= blankMs)
                {
                    blankTriggered = true;
                    server.SetDisplaySleepState(true);
                    TryTriggerLinuxDpmsOff();
                }

                bool asleep = UnixAudioAndPowerProbe.AreDisplaysAsleep();
                if (asleep && !wasAsleep)
                {
                    wasAsleep = true;
                    server.SetDisplaySleepState(true);
                }
                else if (!asleep && wasAsleep)
                {
                    break;
                }
            }
        }
        finally
        {
            foreach (var p in procs)
            {
                try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { }
                p.Dispose();
            }
            try { Directory.Delete(profileDir, recursive: true); } catch { }
        }
        return 0;
    }

    private static int RunChromiumStudioSession(string browserExe, string engineDir, UnixLoopbackServer server, bool openWizard)
    {
        string profileDir = Path.Combine(Path.GetTempPath(), $"mc_studio_{Environment.ProcessId}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(profileDir);
        int closeFlag = 0;
        (SaverConfig Config, bool SimOled)? pendingFs = null;

        server.CloseWindowRequested += () => Interlocked.Exchange(ref closeFlag, 1);
        server.TestFullscreenRequested += (c, s) => pendingFs = (c, s);

        string args =
            $"--user-data-dir=\"{profileDir}\" --no-first-run --no-default-browser-check --disable-background-networking " +
            $"--no-proxy-server --autoplay-policy=no-user-gesture-required --window-size=1180,820 --app=\"{server.GetStudioUrl(openWizard)}\"";

        Process? proc = null;
        try
        {
            proc = Process.Start(new ProcessStartInfo(browserExe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true
            });
            if (proc is null) return 1;
            proc.BeginErrorReadLine();

            while (!proc.HasExited && Volatile.Read(ref closeFlag) == 0)
            {
                Thread.Sleep(60);
                if (pendingFs is { } req)
                {
                    pendingFs = null;
                    RunScreensaver(engineDir, req.Config, req.SimOled);
                }
            }
        }
        finally
        {
            try { if (proc is { HasExited: false }) proc.Kill(entireProcessTree: true); } catch { }
            proc?.Dispose();
            try { Directory.Delete(profileDir, recursive: true); } catch { }
        }
        return 0;
    }

    private static IntPtr CreateConfiguredWebKitView(string url)
    {
        IntPtr wv = _webkitWebViewNew();
        IntPtr settings = _webkitWebViewGetSettings(wv);
        if (settings != IntPtr.Zero)
        {
            if (_webkitSettingsSetEnableWebgl != null) _webkitSettingsSetEnableWebgl(settings, 1);
            if (_webkitSettingsSetEnableWebaudio != null) _webkitSettingsSetEnableWebaudio(settings, 1);
            if (_webkitSettingsSetMediaGesture != null) _webkitSettingsSetMediaGesture(settings, 0);
        }

        IntPtr utf8 = Marshal.StringToCoTaskMemUTF8(url);
        try { _webkitWebViewLoadUri(wv, (byte*)utf8); }
        finally { Marshal.FreeCoTaskMem(utf8); }
        return wv;
    }

    private static void SetUtf8Title(IntPtr win, string title)
    {
        IntPtr utf8 = Marshal.StringToCoTaskMemUTF8(title);
        try { _gtkWindowSetTitle(win, (byte*)utf8); }
        finally { Marshal.FreeCoTaskMem(utf8); }
    }

    private static void ConnectDestroySignal(IntPtr widget, IntPtr tag)
    {
        IntPtr sig = Marshal.StringToCoTaskMemUTF8("destroy");
        try
        {
            delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void> cb = &OnGtkWindowDestroyed;
            _gSignalConnectData(widget, (byte*)sig, (IntPtr)cb, tag, IntPtr.Zero, 0);
        }
        finally
        {
            Marshal.FreeCoTaskMem(sig);
        }
    }

    private static void PumpGtkEvents()
    {
        int guard = 0;
        while (_gtkEventsPending() != 0 && guard++ < 128)
        {
            _gtkMainIterationDo(0);
        }
    }

    internal static string? LocateChromiumBrowser()
    {
        string[] candidates =
        [
            "chromium",
            "chromium-browser",
            "google-chrome",
            "google-chrome-stable",
            "brave-browser",
            "microsoft-edge",
            "microsoft-edge-stable",
            "/snap/bin/chromium"
        ];

        string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "/usr/local/bin:/usr/bin:/bin";
        string[] dirs = pathEnv.Split(':', StringSplitOptions.RemoveEmptyEntries);

        foreach (string c in candidates)
        {
            if (c.StartsWith('/'))
            {
                if (File.Exists(c)) return c;
                continue;
            }
            foreach (string d in dirs)
            {
                string full = Path.Combine(d, c);
                if (File.Exists(full))
                {
                    return full;
                }
            }
        }
        return null;
    }

    private static void TryTriggerLinuxDpmsOff()
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("HYPRLAND_INSTANCE_SIGNATURE")) &&
            TryRunDpmsCommand("hyprctl", "dispatch dpms off"))
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SWAYSOCK")) &&
            TryRunDpmsCommand("swaymsg", "output * power off"))
        {
            return;
        }

        string desktop = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "";
        if (desktop.Contains("KDE", StringComparison.OrdinalIgnoreCase) &&
            TryRunDpmsCommand("kscreen-doctor", "--dpms off"))
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DISPLAY")))
        {
            TryRunDpmsCommand("xset", "dpms force off");
        }
    }

    private static bool TryRunDpmsCommand(string fileName, string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo(fileName, arguments)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            return p is not null && p.WaitForExit(800) && p.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
