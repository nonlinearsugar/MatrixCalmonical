using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

namespace MatrixCalmonical;

/// <summary>
/// Native zero-dependency macOS AppKit + Metal WKWebView host via Objective-C runtime P/Invoke (osx-arm64 & osx-x64).
/// Supports ProMotion 120Hz+ & external 240Hz QD-OLED multi-monitor borderless screensaver windows, Retina HiDPI,
/// OS display-sleep immediate audio/GPU pause (CGDisplayIsAsleep), dark-appearance Settings Studio, and --self-test.
/// </summary>
internal static unsafe class MacAppKitHost
{
    [StructLayout(LayoutKind.Sequential)]
    private struct NSPoint
    {
        public double X;
        public double Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NSSize
    {
        public double Width;
        public double Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NSRect
    {
        public NSPoint Origin;
        public NSSize Size;
    }

    private sealed record MacScreenRecord(ParsedUnixDisplay Display, NSRect AppKitFrame);

    private const ulong NSWindowStyleMaskBorderless = 0;
    private const ulong NSWindowStyleMaskTitled = 1UL << 0;
    private const ulong NSWindowStyleMaskClosable = 1UL << 1;
    private const ulong NSWindowStyleMaskMiniaturizable = 1UL << 2;
    private const ulong NSWindowStyleMaskResizable = 1UL << 3;
    private const ulong NSBackingStoreBuffered = 2;
    private const nint NSScreenSaverWindowLevel = 1000;
    private const ulong NSViewWidthSizable = 2;
    private const ulong NSViewHeightSizable = 16;

    private static IntPtr _objcLib;
    private static IntPtr _cgLib;
    private static IntPtr _msgSendPtr;
    private static IntPtr _msgSendStretPtr;
    private static delegate* unmanaged[Cdecl]<IntPtr, IntPtr> _objcGetClass;
    private static delegate* unmanaged[Cdecl]<byte*, IntPtr> _selRegisterName;
    private static delegate* unmanaged[Cdecl]<uint, uint> _cgDisplayVendorNumber;
    private static delegate* unmanaged[Cdecl]<uint, uint> _cgDisplayModelNumber;
    private static delegate* unmanaged[Cdecl]<uint, uint> _cgDisplaySerialNumber;
    private static delegate* unmanaged[Cdecl]<uint, int> _cgDisplayIsBuiltin;
    private static bool _loaded;
    private static bool _appInitialized;

    public static bool EnsureInitialized()
    {
        if (_loaded)
        {
            return _msgSendPtr != IntPtr.Zero;
        }
        _loaded = true;

        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }

        if (!NativeLibrary.TryLoad("/usr/lib/libobjc.A.dylib", out _objcLib))
        {
            return false;
        }
        if (!NativeLibrary.TryLoad("/System/Library/Frameworks/Foundation.framework/Foundation", out _) ||
            !NativeLibrary.TryLoad("/System/Library/Frameworks/AppKit.framework/AppKit", out _) ||
            !NativeLibrary.TryLoad("/System/Library/Frameworks/WebKit.framework/WebKit", out _))
        {
            return false;
        }

        if (!NativeLibrary.TryGetExport(_objcLib, "objc_msgSend", out _msgSendPtr) ||
            !NativeLibrary.TryGetExport(_objcLib, "objc_getClass", out IntPtr getCls) ||
            !NativeLibrary.TryGetExport(_objcLib, "sel_registerName", out IntPtr selReg))
        {
            _msgSendPtr = IntPtr.Zero;
            return false;
        }

        NativeLibrary.TryGetExport(_objcLib, "objc_msgSend_stret", out _msgSendStretPtr);
        _objcGetClass = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)getCls;
        _selRegisterName = (delegate* unmanaged[Cdecl]<byte*, IntPtr>)selReg;

        if (NativeLibrary.TryLoad("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics", out _cgLib))
        {
            if (NativeLibrary.TryGetExport(_cgLib, "CGDisplayVendorNumber", out IntPtr vn))
                _cgDisplayVendorNumber = (delegate* unmanaged[Cdecl]<uint, uint>)vn;
            if (NativeLibrary.TryGetExport(_cgLib, "CGDisplayModelNumber", out IntPtr mn))
                _cgDisplayModelNumber = (delegate* unmanaged[Cdecl]<uint, uint>)mn;
            if (NativeLibrary.TryGetExport(_cgLib, "CGDisplaySerialNumber", out IntPtr sn))
                _cgDisplaySerialNumber = (delegate* unmanaged[Cdecl]<uint, uint>)sn;
            if (NativeLibrary.TryGetExport(_cgLib, "CGDisplayIsBuiltin", out IntPtr bi))
                _cgDisplayIsBuiltin = (delegate* unmanaged[Cdecl]<uint, int>)bi;
        }
        return true;
    }

    private static IntPtr EnsureNSApplication(nint activationPolicy)
    {
        IntPtr nsApp = SendPtr(Cls("NSApplication"), Sel("sharedApplication"));
        if (!_appInitialized)
        {
            _appInitialized = true;
            SendBool_nint(nsApp, Sel("setActivationPolicy:"), activationPolicy);
            SendVoid(nsApp, Sel("finishLaunching"));
        }
        else
        {
            SendBool_nint(nsApp, Sel("setActivationPolicy:"), activationPolicy);
        }
        return nsApp;
    }

    public static IReadOnlyList<ParsedUnixDisplay> ProbeDisplays()
    {
        var records = EnumerateMacScreenRecords();
        if (records.Count > 0)
        {
            var list = records.Select(r => r.Display).ToList();
            UnixDisplayEnvironmentProbe.Instance.SetNativeHostDisplays(list);
            return list;
        }
        return [];
    }

    private static List<MacScreenRecord> EnumerateMacScreenRecords()
    {
        var list = new List<MacScreenRecord>();
        if (!EnsureInitialized())
        {
            return list;
        }

        try
        {
            var ioregEdids = UnixDisplayEnvironmentProbe.ProbeMacIoregEdids();
            IntPtr screensArr = SendPtr(Cls("NSScreen"), Sel("screens"));
            if (screensArr == IntPtr.Zero)
            {
                return list;
            }

            IntPtr screenNumberKey = CreateNSString("NSScreenNumber");
            nuint count = SendNUInt(screensArr, Sel("count"));
            for (nuint i = 0; i < count; i++)
            {
                IntPtr scr = SendPtr_nuint(screensArr, Sel("objectAtIndex:"), i);
                if (scr == IntPtr.Zero) continue;

                NSRect frame = SendRect(scr, Sel("frame"));
                double scale = SendDouble(scr, Sel("backingScaleFactor"));
                if (!double.IsFinite(scale) || scale <= 0.0) scale = 1.0;

                nint maxFps = SendNInt(scr, Sel("maximumFramesPerSecond"));
                double hz = maxFps is >= 24 and <= 1000 ? maxFps : 60.0;

                string name = ReadNSString(SendPtr(scr, Sel("localizedName"))) ?? $"macOS Display {i + 1}";
                if (name.Contains("Liquid Retina XDR", StringComparison.OrdinalIgnoreCase) &&
                    !name.Contains("Mini-LED", StringComparison.OrdinalIgnoreCase))
                {
                    name += " Mini-LED";
                }

                // Correlate NSScreen -> CGDirectDisplayID -> IOKit raw EDID (DisplayID 2.x Tag 0x21 + 0xFC model name)
                uint? cgVendor = null, cgModel = null, cgSerial = null;
                bool isBuiltin = name.Contains("Built-in", StringComparison.OrdinalIgnoreCase) ||
                                 name.Contains("Liquid Retina XDR", StringComparison.OrdinalIgnoreCase);
                IntPtr devDesc = SendPtr(scr, Sel("deviceDescription"));
                if (devDesc != IntPtr.Zero)
                {
                    IntPtr numObj = SendPtr_Ptr(devDesc, Sel("objectForKey:"), screenNumberKey);
                    if (numObj != IntPtr.Zero)
                    {
                        uint cgId = SendUInt(numObj, Sel("unsignedIntValue"));
                        if (cgId != 0)
                        {
                            if (_cgDisplayIsBuiltin != null) isBuiltin = _cgDisplayIsBuiltin(cgId) != 0;
                            if (_cgDisplayVendorNumber != null) cgVendor = _cgDisplayVendorNumber(cgId);
                            if (_cgDisplayModelNumber != null) cgModel = _cgDisplayModelNumber(cgId);
                            if (_cgDisplaySerialNumber != null) cgSerial = _cgDisplaySerialNumber(cgId);
                        }
                    }
                }

                byte[]? matchedEdid = UnixDisplayEnvironmentProbe.MatchMacEdidRecord(
                    ioregEdids,
                    cgVendor,
                    cgModel,
                    cgSerial,
                    name,
                    isBuiltin);
                string? edidName = PanelDetector.ParseEdidMonitorName(matchedEdid);
                if (!string.IsNullOrWhiteSpace(edidName) && !name.Contains(edidName, StringComparison.OrdinalIgnoreCase))
                {
                    name = $"{name} ({edidName})";
                }

                double edr = 1.0;
                if (RespondsTo(scr, Sel("maximumExtendedDynamicRangeColorComponentsValue")))
                {
                    edr = SendDouble(scr, Sel("maximumExtendedDynamicRangeColorComponentsValue"));
                }

                int physX = (int)Math.Round(frame.Origin.X * scale);
                int physY = (int)Math.Round(frame.Origin.Y * scale);
                int physW = Math.Max(320, (int)Math.Round(frame.Size.Width * scale));
                int physH = Math.Max(240, (int)Math.Round(frame.Size.Height * scale));

                var parsed = new ParsedUnixDisplay(
                    ConnectorName: $"NSSCREEN-{i + 1}",
                    FriendlyName: name,
                    Bounds: new Rectangle(physX, physY, physW, physH),
                    DpiScale: scale,
                    IsPrimary: i == 0,
                    RefreshRateHz: hz,
                    HdrActive: double.IsFinite(edr) && edr > 1.08,
                    Edid: matchedEdid);

                list.Add(new MacScreenRecord(parsed, frame));
            }
        }
        catch { }

        return list;
    }

    public static int RunScreensaver(string engineDir, SaverConfig config, bool simulateOled)
    {
        if (!EnsureInitialized())
        {
            Console.Error.WriteLine("macOS AppKit/WebKit initialization failed.");
            return 1;
        }

        IntPtr nsApp = EnsureNSApplication(activationPolicy: 1); // Accessory (no Dock bounce)
        var screenRecords = EnumerateMacScreenRecords();
        if (screenRecords.Count > 0)
        {
            UnixDisplayEnvironmentProbe.Instance.SetNativeHostDisplays(screenRecords.Select(r => r.Display).ToList());
        }

        var displays = PanelDetector.DetectAll(config, simulateOled);
        if (displays.Count == 0)
        {
            return 0;
        }

        bool externalPlaying = UnixAudioAndPowerProbe.IsExternalAudioPlaying();
        bool suppressAudio = config.RespectExistingAudio && externalPlaying;

        using var server = new UnixLoopbackServer(engineDir, config, displays, simulateOled);
        var windows = new List<(IntPtr Window, IntPtr WebView)>(displays.Count);
        int exitRequested = 0;

        server.UserExitRequested += () => Interlocked.Exchange(ref exitRequested, 1);

        try
        {
            for (int i = 0; i < displays.Count; i++)
            {
                NSRect rect = i < screenRecords.Count
                    ? screenRecords[i].AppKitFrame
                    : new NSRect
                    {
                        Origin = new NSPoint { X = displays[i].PhysicalBounds.X, Y = displays[i].PhysicalBounds.Y },
                        Size = new NSSize { Width = displays[i].PhysicalBounds.Width, Height = displays[i].PhysicalBounds.Height }
                    };

                string url = server.BuildFullscreenDisplayUrl(i, displays[i].IsPrimary, suppressAudio);
                var (win, wv) = CreateWebViewWindow(
                    rect,
                    NSWindowStyleMaskBorderless,
                    title: "MatrixCalmonical",
                    url: url,
                    screenSaverLevel: true);

                SendVoid_Ptr(win, Sel("makeKeyAndOrderFront:"), IntPtr.Zero);
                windows.Add((win, wv));
            }

            SendVoid_Bool(nsApp, Sel("activateIgnoringOtherApps:"), true);
            SendVoid(Cls("NSCursor"), Sel("hide"));

            var sw = Stopwatch.StartNew();
            long blankMs = config.BlankAfterMinutes > 0 ? config.BlankAfterMinutes * 60_000L : 0L;
            bool blankTriggered = false;
            bool wasAsleep = false;

            while (Volatile.Read(ref exitRequested) == 0 && !server.IsSessionExitRequested)
            {
                PumpMainRunLoopSlice(0.05);

                bool asleepNow = UnixAudioAndPowerProbe.AreDisplaysAsleep();
                if (!blankTriggered && blankMs > 0 && sw.ElapsedMilliseconds >= blankMs)
                {
                    blankTriggered = true;
                    server.SetDisplaySleepState(true);
                    TryTriggerMacDisplaySleep();
                }

                if (asleepNow && !wasAsleep)
                {
                    wasAsleep = true;
                    server.SetDisplaySleepState(true);
                }
                else if (!asleepNow && wasAsleep)
                {
                    // Display woke back up from OS sleep -> exit screensaver cleanly
                    break;
                }
            }
        }
        finally
        {
            try { SendVoid(Cls("NSCursor"), Sel("unhide")); } catch { }
            foreach (var (win, wv) in windows)
            {
                CloseWebViewWindow(win, wv);
            }
            PumpMainRunLoopSlice(0.03);
        }

        return 0;
    }

    public static int RunStudioWindow(string engineDir, bool openWizard)
    {
        if (!EnsureInitialized())
        {
            Console.Error.WriteLine("macOS AppKit/WebKit initialization failed.");
            return 1;
        }

        IntPtr nsApp = EnsureNSApplication(activationPolicy: 0); // Regular app window
        ProbeDisplays();

        var cfg = SaverConfig.Load();
        var displays = PanelDetector.DetectAll(cfg, simulateOled: false);
        using var server = new UnixLoopbackServer(engineDir, cfg, displays, simulateOled: false);

        int closeFlag = 0;
        (SaverConfig Config, bool SimOled)? pendingFsTest = null;

        server.CloseWindowRequested += () => Interlocked.Exchange(ref closeFlag, 1);
        server.TestFullscreenRequested += (testCfg, simOled) =>
        {
            pendingFsTest = (testCfg, simOled);
        };

        NSRect primaryRect = EnumerateMacScreenRecords().FirstOrDefault()?.AppKitFrame
            ?? new NSRect { Origin = new NSPoint { X = 0, Y = 0 }, Size = new NSSize { Width = 1440, Height = 900 } };

        double w = Math.Min(1180.0, Math.Max(960.0, primaryRect.Size.Width - 60.0));
        double h = Math.Min(820.0, Math.Max(640.0, primaryRect.Size.Height - 80.0));
        var winRect = new NSRect
        {
            Origin = new NSPoint
            {
                X = primaryRect.Origin.X + (primaryRect.Size.Width - w) / 2.0,
                Y = primaryRect.Origin.Y + (primaryRect.Size.Height - h) / 2.0
            },
            Size = new NSSize { Width = w, Height = h }
        };

        ulong style = NSWindowStyleMaskTitled | NSWindowStyleMaskClosable | NSWindowStyleMaskMiniaturizable | NSWindowStyleMaskResizable;
        var (win, wv) = CreateWebViewWindow(
            winRect,
            style,
            title: $"MatrixCalmonical v{BuildInfo.Current.Version} — Screensaver Settings",
            url: server.GetStudioUrl(openWizard),
            screenSaverLevel: false);

        ApplyDarkAquaAppearanceBestEffort(win);
        SendVoid_Ptr(win, Sel("makeKeyAndOrderFront:"), IntPtr.Zero);
        SendVoid_Bool(nsApp, Sel("activateIgnoringOtherApps:"), true);

        try
        {
            while (Volatile.Read(ref closeFlag) == 0)
            {
                PumpMainRunLoopSlice(0.05);
                if (!SendBool(win, Sel("isVisible")))
                {
                    break;
                }

                if (pendingFsTest is { } fsReq)
                {
                    pendingFsTest = null;
                    RunScreensaver(engineDir, fsReq.Config, fsReq.SimOled);
                    SendVoid_Ptr(win, Sel("makeKeyAndOrderFront:"), IntPtr.Zero);
                }
            }
        }
        finally
        {
            CloseWebViewWindow(win, wv);
            PumpMainRunLoopSlice(0.03);
        }

        return 0;
    }

    public static UnixSelfTestWebReport RunHeadlessWebSelfTest(string engineDir, SaverConfig cfg, IReadOnlyList<DisplayDescriptor> displays, bool simulateOled)
    {
        if (!EnsureInitialized())
        {
            return new UnixSelfTestWebReport(false, 0, false, false, false, false, [], 0, "AppKit/WebKit unavailable");
        }

        using var server = new UnixLoopbackServer(engineDir, cfg, displays, simulateOled);
        var waitTask = server.PrepareSelfTestWaiter();

        IntPtr win = IntPtr.Zero;
        IntPtr wv = IntPtr.Zero;
        var sw = Stopwatch.StartNew();
        try
        {
            EnsureNSApplication(activationPolicy: 2); // Prohibited / background UI
            var offscreen = new NSRect
            {
                Origin = new NSPoint { X = 32, Y = 32 },
                Size = new NSSize { Width = 640, Height = 360 }
            };
            (win, wv) = CreateWebViewWindow(offscreen, NSWindowStyleMaskBorderless, "MatrixCalmonical_SelfTest", server.GetSelfTestUrl(), screenSaverLevel: false);
            SendVoid_Double(win, Sel("setAlphaValue:"), 0.01);
            SendVoid_Bool(win, Sel("setIgnoresMouseEvents:"), true);
            SendVoid_Ptr(win, Sel("orderBack:"), IntPtr.Zero);

            while (!waitTask.IsCompleted && sw.ElapsedMilliseconds < 14_000)
            {
                PumpMainRunLoopSlice(0.04);
            }

            if (waitTask.IsCompletedSuccessfully)
            {
                return waitTask.Result;
            }

            return new UnixSelfTestWebReport(
                Success: false,
                ElapsedMs: sw.ElapsedMilliseconds,
                PreloadOk: false,
                PaletteLiveOk: false,
                PauseResumeOk: false,
                LiveHooksOk: false,
                JsErrors: [],
                PresetsVerified: 0,
                Error: "Timed out waiting for WKWebView WebGL self-test frame sample (headless macOS VM without Metal WindowServer?)");
        }
        catch (Exception ex)
        {
            return new UnixSelfTestWebReport(false, sw.ElapsedMilliseconds, false, false, false, false, [], 0, ex.Message);
        }
        finally
        {
            if (win != IntPtr.Zero)
            {
                CloseWebViewWindow(win, wv);
                PumpMainRunLoopSlice(0.02);
            }
        }
    }

    private static (IntPtr Window, IntPtr WebView) CreateWebViewWindow(
        NSRect frame,
        ulong styleMask,
        string title,
        string url,
        bool screenSaverLevel)
    {
        IntPtr winAlloc = SendPtr(Cls("NSWindow"), Sel("alloc"));
        IntPtr win = SendInitWindow(
            winAlloc,
            Sel("initWithContentRect:styleMask:backing:defer:"),
            frame,
            styleMask,
            NSBackingStoreBuffered,
            false);

        SendVoid_Bool(win, Sel("setReleasedWhenClosed:"), false);
        IntPtr black = SendPtr(Cls("NSColor"), Sel("blackColor"));
        SendVoid_Ptr(win, Sel("setBackgroundColor:"), black);

        IntPtr nsTitle = CreateNSString(title);
        SendVoid_Ptr(win, Sel("setTitle:"), nsTitle);

        if (screenSaverLevel)
        {
            SendVoid_nint(win, Sel("setLevel:"), NSScreenSaverWindowLevel);
            // NSWindowCollectionBehaviorCanJoinAllSpaces (1) | FullScreenAuxiliary (256)
            SendVoid_nuint(win, Sel("setCollectionBehavior:"), 1UL | 256UL);
        }

        IntPtr wkCfg = SendPtr(SendPtr(Cls("WKWebViewConfiguration"), Sel("alloc")), Sel("init"));
        if (RespondsTo(wkCfg, Sel("setMediaTypesRequiringUserActionForPlayback:")))
        {
            SendVoid_nuint(wkCfg, Sel("setMediaTypesRequiringUserActionForPlayback:"), 0UL);
        }

        var localRect = new NSRect
        {
            Origin = new NSPoint { X = 0, Y = 0 },
            Size = frame.Size
        };
        IntPtr wvAlloc = SendPtr(Cls("WKWebView"), Sel("alloc"));
        IntPtr wv = SendInitWebView(wvAlloc, Sel("initWithFrame:configuration:"), localRect, wkCfg);
        SendVoid_nuint(wv, Sel("setAutoresizingMask:"), NSViewWidthSizable | NSViewHeightSizable);

        // Suppress white flash before dark HTML paints
        if (RespondsTo(wv, Sel("setValue:forKey:")))
        {
            IntPtr noNum = SendPtr_Bool(Cls("NSNumber"), Sel("numberWithBool:"), false);
            IntPtr keyStr = CreateNSString("drawsBackground");
            SendVoid_Ptr_Ptr(wv, Sel("setValue:forKey:"), noNum, keyStr);
        }

        SendVoid_Ptr(win, Sel("setContentView:"), wv);

        IntPtr nsUrlStr = CreateNSString(url);
        IntPtr nsUrl = SendPtr_Ptr(Cls("NSURL"), Sel("URLWithString:"), nsUrlStr);
        IntPtr nsReq = SendPtr_Ptr(Cls("NSURLRequest"), Sel("requestWithURL:"), nsUrl);
        SendPtr_Ptr(wv, Sel("loadRequest:"), nsReq);

        return (win, wv);
    }

    private static void CloseWebViewWindow(IntPtr win, IntPtr wv)
    {
        try
        {
            if (wv != IntPtr.Zero)
            {
                IntPtr blankUrl = SendPtr_Ptr(Cls("NSURL"), Sel("URLWithString:"), CreateNSString("about:blank"));
                IntPtr req = SendPtr_Ptr(Cls("NSURLRequest"), Sel("requestWithURL:"), blankUrl);
                SendPtr_Ptr(wv, Sel("loadRequest:"), req);
            }
        }
        catch { }
        try
        {
            if (win != IntPtr.Zero)
            {
                SendVoid_Ptr(win, Sel("orderOut:"), IntPtr.Zero);
                SendVoid(win, Sel("close"));
            }
        }
        catch { }
    }

    private static void ApplyDarkAquaAppearanceBestEffort(IntPtr win)
    {
        try
        {
            IntPtr darkName = CreateNSString("NSAppearanceNameDarkAqua");
            IntPtr app = SendPtr_Ptr(Cls("NSAppearance"), Sel("appearanceNamed:"), darkName);
            if (app != IntPtr.Zero && RespondsTo(win, Sel("setAppearance:")))
            {
                SendVoid_Ptr(win, Sel("setAppearance:"), app);
            }
        }
        catch { }
    }

    private static void PumpMainRunLoopSlice(double seconds)
    {
        IntPtr nsApp = SendPtr(Cls("NSApplication"), Sel("sharedApplication"));
        IntPtr distantPast = SendPtr(Cls("NSDate"), Sel("distantPast"));
        IntPtr waitUntil = SendPtr_Double(Cls("NSDate"), Sel("dateWithTimeIntervalSinceNow:"), seconds);
        IntPtr defaultMode = CreateNSString("kCFRunLoopDefaultMode");

        IntPtr ev = SendNextEvent(
            nsApp,
            Sel("nextEventMatchingMask:untilDate:inMode:dequeue:"),
            ulong.MaxValue,
            waitUntil,
            defaultMode,
            true);

        while (ev != IntPtr.Zero)
        {
            SendVoid_Ptr(nsApp, Sel("sendEvent:"), ev);
            ev = SendNextEvent(
                nsApp,
                Sel("nextEventMatchingMask:untilDate:inMode:dequeue:"),
                ulong.MaxValue,
                distantPast,
                defaultMode,
                true);
        }
        SendVoid(nsApp, Sel("updateWindows"));
    }

    private static void TryTriggerMacDisplaySleep()
    {
        try
        {
            var psi = new ProcessStartInfo("pmset", "displaysleepnow")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(1000);
        }
        catch { }
    }

    // -------------------------------------------------------------------------
    // Typed Non-Variadic Objective-C Message Dispatchers (ARM64 + x86_64 Safe)
    // -------------------------------------------------------------------------

    private static IntPtr Cls(string name)
    {
        IntPtr utf8 = Marshal.StringToCoTaskMemUTF8(name);
        try { return _objcGetClass(utf8); }
        finally { Marshal.FreeCoTaskMem(utf8); }
    }

    private static IntPtr Sel(string name)
    {
        IntPtr utf8 = Marshal.StringToCoTaskMemUTF8(name);
        try { return _selRegisterName((byte*)utf8); }
        finally { Marshal.FreeCoTaskMem(utf8); }
    }

    private static bool RespondsTo(IntPtr obj, IntPtr sel)
    {
        var fn = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, byte>)_msgSendPtr;
        return fn(obj, Sel("respondsToSelector:"), sel) != 0;
    }

    private static IntPtr CreateNSString(string text)
    {
        IntPtr utf8 = Marshal.StringToCoTaskMemUTF8(text);
        try
        {
            var fn = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr>)_msgSendPtr;
            return fn(Cls("NSString"), Sel("stringWithUTF8String:"), utf8);
        }
        finally
        {
            Marshal.FreeCoTaskMem(utf8);
        }
    }

    private static string? ReadNSString(IntPtr nsStr)
    {
        if (nsStr == IntPtr.Zero) return null;
        IntPtr utf8 = SendPtr(nsStr, Sel("UTF8String"));
        return utf8 == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(utf8);
    }

    private static void SendVoid(IntPtr r, IntPtr s) =>
        ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)_msgSendPtr)(r, s);

    private static void SendVoid_Ptr(IntPtr r, IntPtr s, IntPtr a) =>
        ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, void>)_msgSendPtr)(r, s, a);

    private static void SendVoid_Ptr_Ptr(IntPtr r, IntPtr s, IntPtr a, IntPtr b) =>
        ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, void>)_msgSendPtr)(r, s, a, b);

    private static void SendVoid_Bool(IntPtr r, IntPtr s, bool a) =>
        ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, byte, void>)_msgSendPtr)(r, s, a ? (byte)1 : (byte)0);

    private static void SendVoid_nint(IntPtr r, IntPtr s, nint a) =>
        ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, nint, void>)_msgSendPtr)(r, s, a);

    private static void SendVoid_nuint(IntPtr r, IntPtr s, ulong a) =>
        ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, ulong, void>)_msgSendPtr)(r, s, a);

    private static void SendVoid_Double(IntPtr r, IntPtr s, double a) =>
        ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, double, void>)_msgSendPtr)(r, s, a);

    private static bool SendBool(IntPtr r, IntPtr s) =>
        ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, byte>)_msgSendPtr)(r, s) != 0;

    private static bool SendBool_nint(IntPtr r, IntPtr s, nint a) =>
        ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, nint, byte>)_msgSendPtr)(r, s, a) != 0;

    private static IntPtr SendPtr(IntPtr r, IntPtr s) =>
        ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr>)_msgSendPtr)(r, s);

    private static IntPtr SendPtr_Ptr(IntPtr r, IntPtr s, IntPtr a) =>
        ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr>)_msgSendPtr)(r, s, a);

    private static IntPtr SendPtr_Bool(IntPtr r, IntPtr s, bool a) =>
        ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, byte, IntPtr>)_msgSendPtr)(r, s, a ? (byte)1 : (byte)0);

    private static IntPtr SendPtr_Double(IntPtr r, IntPtr s, double a) =>
        ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, double, IntPtr>)_msgSendPtr)(r, s, a);

    private static IntPtr SendPtr_nuint(IntPtr r, IntPtr s, nuint a) =>
        ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, nuint, IntPtr>)_msgSendPtr)(r, s, a);

    private static nuint SendNUInt(IntPtr r, IntPtr s) =>
        ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, nuint>)_msgSendPtr)(r, s);

    private static uint SendUInt(IntPtr r, IntPtr s) =>
        ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, uint>)_msgSendPtr)(r, s);

    private static nint SendNInt(IntPtr r, IntPtr s) =>
        ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, nint>)_msgSendPtr)(r, s);

    private static double SendDouble(IntPtr r, IntPtr s) =>
        ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, double>)_msgSendPtr)(r, s);

    private static NSRect SendRect(IntPtr r, IntPtr s)
    {
        if (RuntimeInformation.ProcessArchitecture == Architecture.X64 && _msgSendStretPtr != IntPtr.Zero)
        {
            var stret = (delegate* unmanaged[Cdecl]<out NSRect, IntPtr, IntPtr, void>)_msgSendStretPtr;
            stret(out NSRect res, r, s);
            return res;
        }
        return ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, NSRect>)_msgSendPtr)(r, s);
    }

    private static IntPtr SendInitWindow(IntPtr r, IntPtr s, NSRect rect, ulong style, ulong backing, bool defer)
    {
        var fn = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, NSRect, ulong, ulong, byte, IntPtr>)_msgSendPtr;
        return fn(r, s, rect, style, backing, defer ? (byte)1 : (byte)0);
    }

    private static IntPtr SendInitWebView(IntPtr r, IntPtr s, NSRect rect, IntPtr cfg)
    {
        var fn = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, NSRect, IntPtr, IntPtr>)_msgSendPtr;
        return fn(r, s, rect, cfg);
    }

    private static IntPtr SendNextEvent(IntPtr r, IntPtr s, ulong mask, IntPtr untilDate, IntPtr mode, bool dequeue)
    {
        var fn = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, ulong, IntPtr, IntPtr, byte, IntPtr>)_msgSendPtr;
        return fn(r, s, mask, untilDate, mode, dequeue ? (byte)1 : (byte)0);
    }
}
