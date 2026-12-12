using System.Drawing;
using System.IO;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Media;
using Android.OS;
using Android.Service.Dreams;
using Android.Util;
using Android.Views;
using Android.Webkit;

namespace MatrixCalmonical;

/// <summary>
/// Air-gapped WebViewClient enforcing strict 127.0.0.1 loopback isolation inside Android WebView.
/// Blocks any accidental or third-party non-loopback network navigation or sub-resource fetch at the engine boundary.
/// </summary>
internal sealed class LoopbackOnlyWebViewClient : WebViewClient
{
    public override bool ShouldOverrideUrlLoading(WebView? view, IWebResourceRequest? request)
    {
        string? scheme = request?.Url?.Scheme;
        string? host = request?.Url?.Host;
        if (string.Equals(host, "127.0.0.1", StringComparison.Ordinal) ||
            string.Equals(scheme, "about", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        return true;
    }

    public override WebResourceResponse? ShouldInterceptRequest(WebView? view, IWebResourceRequest? request)
    {
        string? scheme = request?.Url?.Scheme;
        string? host = request?.Url?.Host;
        if (string.Equals(host, "127.0.0.1", StringComparison.Ordinal) ||
            string.Equals(scheme, "about", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(scheme, "data", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return new WebResourceResponse(
            "text/plain",
            "utf-8",
            403,
            "OfflineAirGapped",
            new Dictionary<string, string>(),
            System.IO.Stream.Null);
    }
}

internal static class AndroidHostHelper
{
    public static IReadOnlyList<DisplayDescriptor> ProbeAndConfigureAndroidDisplay(Context context, Window? window, SaverConfig config)
    {
        int widthPx = 1080;
        int heightPx = 2400;
        double density = Math.Clamp(context.Resources?.DisplayMetrics?.Density ?? 2.5f, 1.0, 4.5);
        double refreshHz = 60.0;
        bool isHdr = false;

        Display? display = null;
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            display = context.Display;
            var wm = context.GetSystemService(Context.WindowService) as IWindowManager;
            if (wm?.CurrentWindowMetrics?.Bounds is { } b && b.Width() > 0 && b.Height() > 0)
            {
                widthPx = b.Width();
                heightPx = b.Height();
            }
        }
        else
        {
#pragma warning disable CA1422, CS0618
            var wm = context.GetSystemService(Context.WindowService) as IWindowManager;
            display = wm?.DefaultDisplay;
            if (display is not null)
            {
                var dm = new DisplayMetrics();
                display.GetRealMetrics(dm);
                if (dm.WidthPixels > 0 && dm.HeightPixels > 0)
                {
                    widthPx = dm.WidthPixels;
                    heightPx = dm.HeightPixels;
                }
            }
#pragma warning restore CA1422, CS0618
        }

        if (display is not null)
        {
#pragma warning disable CA1422, CS0618
            refreshHz = Math.Clamp(display.RefreshRate, 30.0, 240.0);
            isHdr = display.IsHdr;

            // Request the highest supported native refresh rate (120Hz / 144Hz LTPO AMOLED) on the window
            var modes = display.GetSupportedModes();
            if (modes is { Length: > 0 })
            {
                Display.Mode? best = null;
                foreach (var m in modes)
                {
                    if (m.PhysicalWidth == widthPx && m.PhysicalHeight == heightPx)
                    {
                        if (best is null || m.RefreshRate > best.RefreshRate)
                        {
                            best = m;
                        }
                    }
                }
                best ??= modes.OrderByDescending(m => m.RefreshRate).First();
                refreshHz = Math.Clamp(Math.Max(refreshHz, best.RefreshRate), 30.0, 240.0);

                if (window?.Attributes is { } attrs && attrs.PreferredDisplayModeId != best.ModeId)
                {
                    attrs.PreferredDisplayModeId = best.ModeId;
                    window.Attributes = attrs;
                }
            }
#pragma warning restore CA1422, CS0618
        }

        string brandModel = $"{Build.Manufacturer} {Build.Model}".Trim();
        // Modern HDR high-density Android phones/foldables/TVs use AMOLED/OLED panels; tag friendly name when HDR/AMOLED
        bool likelyOled = isHdr ||
                          brandModel.Contains("Pixel", StringComparison.OrdinalIgnoreCase) ||
                          brandModel.Contains("SM-", StringComparison.OrdinalIgnoreCase) ||
                          brandModel.Contains("Galaxy", StringComparison.OrdinalIgnoreCase) ||
                          brandModel.Contains("OLED", StringComparison.OrdinalIgnoreCase) ||
                          brandModel.Contains("OnePlus", StringComparison.OrdinalIgnoreCase);

        string friendly = likelyOled && !brandModel.Contains("OLED", StringComparison.OrdinalIgnoreCase)
            ? $"{brandModel} OLED"
            : brandModel;

        var parsed = new ParsedUnixDisplay(
            ConnectorName: "ANDROID-0",
            FriendlyName: string.IsNullOrWhiteSpace(friendly) ? "Android OLED Display" : friendly,
            Bounds: new System.Drawing.Rectangle(0, 0, Math.Max(320, widthPx), Math.Max(240, heightPx)),
            DpiScale: density,
            IsPrimary: true,
            RefreshRateHz: Math.Round(refreshHz, 2),
            HdrActive: isHdr,
            Edid: null);

        UnixDisplayEnvironmentProbe.Instance.SetNativeHostDisplays([parsed]);
        return PanelDetector.DetectAll(config, simulateOled: false);
    }

    public static bool IsExternalAndroidAudioActive(Context context)
    {
        try
        {
            if (context.GetSystemService(Context.AudioService) is AudioManager am)
            {
                return am.IsMusicActive || am.Mode is Mode.InCall or Mode.InCommunication;
            }
        }
        catch { }
        return false;
    }

    public static string GetRequiredAudioPermission() =>
        OperatingSystem.IsAndroidVersionAtLeast(33)
            ? "android.permission.READ_MEDIA_AUDIO"
            : "android.permission.READ_EXTERNAL_STORAGE";

    public static string ResolveBestAndroidDeviceMusicDirectory(Context context)
    {
        try
        {
#pragma warning disable CA1422, CS0618
            string? pubMusic = Android.OS.Environment.GetExternalStoragePublicDirectory(Android.OS.Environment.DirectoryMusic)?.AbsolutePath;
#pragma warning restore CA1422, CS0618
            if (!string.IsNullOrWhiteSpace(pubMusic) && Directory.Exists(pubMusic))
            {
                return pubMusic;
            }
        }
        catch { }

        const string canonicalEmulated = "/storage/emulated/0/Music";
        if (Directory.Exists(canonicalEmulated))
        {
            return canonicalEmulated;
        }

        try
        {
            string? extAppMusic = context.GetExternalFilesDir(Android.OS.Environment.DirectoryMusic)?.AbsolutePath;
            if (!string.IsNullOrWhiteSpace(extAppMusic))
            {
                Directory.CreateDirectory(extAppMusic);
                return extAppMusic;
            }
        }
        catch { }

        string importedDir = UnixLoopbackServer.GetImportedMusicDirectory();
        Directory.CreateDirectory(importedDir);
        return importedDir;
    }

    public static MobileMusicPickResult ImportAudioUrisIntoAppLibrary(Context context, IReadOnlyList<Android.Net.Uri> uris)
    {
        if (uris.Count == 0)
        {
            return new MobileMusicPickResult(false, "", "No audio tracks were selected.");
        }

        string destDir = UnixLoopbackServer.GetImportedMusicDirectory();
        Directory.CreateDirectory(destDir);
        int imported = 0;

        for (int i = 0; i < uris.Count; i++)
        {
            var uri = uris[i];
            try
            {
                string? displayName = null;
                string? mime = context.ContentResolver?.GetType(uri);

                using (var cursor = context.ContentResolver?.Query(uri, ["_display_name"], null, null, null))
                {
                    if (cursor is not null && cursor.MoveToFirst())
                    {
                        int col = cursor.GetColumnIndex("_display_name");
                        if (col >= 0)
                        {
                            displayName = cursor.GetString(col);
                        }
                    }
                }

                displayName ??= uri.LastPathSegment;
                string safeName = UnixLoopbackServer.SanitizeImportedAudioFileName(displayName, mime, i + 1);
                string destPath = Path.Combine(destDir, safeName);
                string tmpPath = $"{destPath}.{System.Environment.ProcessId}.tmp";

                using var input = context.ContentResolver?.OpenInputStream(uri);
                if (input is null)
                {
                    continue;
                }

                using (var outFs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    input.CopyTo(outFs);
                }
                File.Move(tmpPath, destPath, overwrite: true);
                imported++;
            }
            catch { }
        }

        return imported > 0
            ? new MobileMusicPickResult(true, destDir, $"Imported {imported} audio track(s) into local library", imported)
            : new MobileMusicPickResult(false, "", "Unable to read selected audio track(s).");
    }

    public static WebView CreateConfiguredWebView(Context context)
    {
        var wv = new WebView(context);
        wv.SetBackgroundColor(Android.Graphics.Color.Black);
        wv.SetWebViewClient(new LoopbackOnlyWebViewClient());
        wv.SetWebChromeClient(new WebChromeClient());

        if (wv.Settings is { } s)
        {
            s.JavaScriptEnabled = true;
            s.DomStorageEnabled = true;
            s.MediaPlaybackRequiresUserGesture = false;
            s.AllowFileAccess = false;
            s.AllowContentAccess = false;
        }
        return wv;
    }

    public static void ApplyImmersiveEdgeToEdge(Window? window, bool keepScreenOn)
    {
        if (window is null) return;
        if (keepScreenOn)
        {
            window.AddFlags(WindowManagerFlags.KeepScreenOn);
        }
        else
        {
            window.ClearFlags(WindowManagerFlags.KeepScreenOn);
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            window.SetDecorFitsSystemWindows(false);
            if (window.InsetsController is { } ic)
            {
                ic.Hide(WindowInsets.Type.StatusBars() | WindowInsets.Type.NavigationBars());
                ic.SystemBarsBehavior = (int)WindowInsetsControllerBehavior.ShowTransientBarsBySwipe;
            }
        }
        else
        {
#pragma warning disable CA1422, CS0618
            if (window.DecorView is { } decor)
            {
                decor.SystemUiVisibility = (StatusBarVisibility)(
                    SystemUiFlags.ImmersiveSticky |
                    SystemUiFlags.LayoutStable |
                    SystemUiFlags.LayoutHideNavigation |
                    SystemUiFlags.LayoutFullscreen |
                    SystemUiFlags.HideNavigation |
                    SystemUiFlags.Fullscreen);
            }
#pragma warning restore CA1422, CS0618
        }
    }
}

internal sealed class AndroidMusicPickerBridge(Activity activity)
{
    public const int RequestCodeReadAudioPermission = 4101;
    public const int RequestCodeOpenAudioDocuments = 4102;

    private TaskCompletionSource<bool>? _permTcs;
    private TaskCompletionSource<MobileMusicPickResult>? _docTcs;

    public void AttachToServer(UnixLoopbackServer server)
    {
        server.SupportsMobileDeviceMusicFolder = true;
        server.SupportsMobileAudioFileImport = true;
        server.SuggestedMusicPath = AndroidHostHelper.ResolveBestAndroidDeviceMusicDirectory(activity);
        server.MobileMusicPickerHandler = HandlePickRequestAsync;
    }

    private async Task<MobileMusicPickResult> HandlePickRequestAsync(string mode)
    {
        if (string.Equals(mode, "device-folder", StringComparison.OrdinalIgnoreCase))
        {
            string perm = AndroidHostHelper.GetRequiredAudioPermission();
            bool granted = activity.CheckSelfPermission(perm) == Permission.Granted;
            if (!granted)
            {
                var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _permTcs = tcs;
                activity.RunOnUiThread(() => activity.RequestPermissions([perm], RequestCodeReadAudioPermission));
                granted = await tcs.Task.ConfigureAwait(false);
            }

            if (!granted)
            {
                return new MobileMusicPickResult(
                    false,
                    "",
                    "Audio storage permission denied. Tap 'Import Tracks' to pick files without storage permission.");
            }

            string folder = AndroidHostHelper.ResolveBestAndroidDeviceMusicDirectory(activity);
            return new MobileMusicPickResult(true, folder, $"Using device Music folder ({folder})", 0);
        }

        var docTcs = new TaskCompletionSource<MobileMusicPickResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _docTcs = docTcs;
        activity.RunOnUiThread(() =>
        {
            try
            {
                var intent = new Intent(Intent.ActionOpenDocument);
                intent.AddCategory(Intent.CategoryOpenable);
                intent.SetType("audio/*");
                intent.PutExtra(Intent.ExtraAllowMultiple, true);
                activity.StartActivityForResult(intent, RequestCodeOpenAudioDocuments);
            }
            catch (Exception ex)
            {
                _docTcs?.TrySetResult(new MobileMusicPickResult(false, "", $"Unable to open document picker: {ex.Message}"));
            }
        });

        return await docTcs.Task.ConfigureAwait(false);
    }

    public bool OnRequestPermissionsResult(int requestCode, Permission[] grantResults)
    {
        if (requestCode != RequestCodeReadAudioPermission)
        {
            return false;
        }
        bool ok = grantResults.Length > 0 && grantResults[0] == Permission.Granted;
        _permTcs?.TrySetResult(ok);
        return true;
    }

    public bool OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != RequestCodeOpenAudioDocuments)
        {
            return false;
        }

        if (resultCode != Result.Ok || data is null)
        {
            _docTcs?.TrySetResult(new MobileMusicPickResult(false, "", "Track import cancelled."));
            return true;
        }

        var uris = new List<Android.Net.Uri>();
        if (data.ClipData is { } clip)
        {
            for (int i = 0; i < clip.ItemCount; i++)
            {
                if (clip.GetItemAt(i)?.Uri is { } u)
                {
                    uris.Add(u);
                }
            }
        }
        else if (data.Data is { } singleUri)
        {
            uris.Add(singleUri);
        }

        _ = Task.Run(() =>
        {
            var res = AndroidHostHelper.ImportAudioUrisIntoAppLibrary(activity, uris);
            _docTcs?.TrySetResult(res);
        });
        return true;
    }
}

/// <summary>
/// Primary launcher Activity for Android phones, tablets, OLED foldables, and Android TV.
/// Renders 120Hz+ fullscreen digital rain with a touch-activated HUD drawer to switch presets, toggle audio,
/// or jump directly into the 7-Step Auto-Rotating Demo Wizard and Settings Studio.
/// </summary>
[Activity(
    Name = "io.github.nonlinearsugar.matrixcalmonical.MainActivity",
    Label = "MatrixCalmonical",
    MainLauncher = true,
    Exported = true,
    LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.UiMode | ConfigChanges.Density)]
[IntentFilter(
    ["android.intent.action.MAIN"],
    Categories = ["android.intent.category.LAUNCHER", "android.intent.category.LEANBACK_LAUNCHER"])]
public sealed class MainActivity : Activity
{
    private UnixLoopbackServer? _server;
    private WebView? _webView;
    private AndroidMusicPickerBridge? _musicPicker;
    private string _engineDir = "";
    private bool _inStudio;
    private bool _pickingExternalActivity;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        RequestWindowFeature(WindowFeatures.NoTitle);

        _engineDir = EngineExtractor.EnsureExtracted();
        var cfg = SaverConfig.Load();
        var displays = AndroidHostHelper.ProbeAndConfigureAndroidDisplay(this, Window, cfg);

        _server = new UnixLoopbackServer(_engineDir, cfg, displays, simulateOled: false);
        _musicPicker = new AndroidMusicPickerBridge(this);
        _musicPicker.AttachToServer(_server);
        _server.OpenStudioRequested += openWiz => RunOnUiThread(() => ShowStudio(openWiz));
        _server.CloseWindowRequested += () => RunOnUiThread(ShowFullscreenRain);
        _server.TestFullscreenRequested += (testCfg, simOled) => RunOnUiThread(() =>
        {
            var effDisplays = PanelDetector.DetectAll(testCfg, simOled);
            _server?.UpdateSessionConfigAndDisplays(testCfg, effDisplays, simOled);
            ShowFullscreenRain();
        });

        _webView = AndroidHostHelper.CreateConfiguredWebView(this);
        SetContentView(_webView);

        if (Intent?.GetBooleanExtra("open_studio", false) == true)
        {
            ShowStudio(openWizard: false);
        }
        else
        {
            ShowFullscreenRain();
        }
    }

    private void ShowFullscreenRain()
    {
        if (_server is null || _webView is null) return;
        _inStudio = false;
        AndroidHostHelper.ApplyImmersiveEdgeToEdge(Window, keepScreenOn: true);
        var cfg = SaverConfig.Load();
        var displays = AndroidHostHelper.ProbeAndConfigureAndroidDisplay(this, Window, cfg);
        _server.UpdateSessionConfigAndDisplays(cfg, displays, simulateOled: false);
        bool suppressAudio = cfg.RespectExistingAudio && AndroidHostHelper.IsExternalAndroidAudioActive(this);
        _webView.LoadUrl(_server.BuildFullscreenDisplayUrl(0, isPrimary: true, suppressAudio, mobileInteractive: true));
    }

    private void ShowStudio(bool openWizard)
    {
        if (_server is null || _webView is null) return;
        _inStudio = true;
        AndroidHostHelper.ApplyImmersiveEdgeToEdge(Window, keepScreenOn: false);
        _webView.LoadUrl(_server.GetStudioUrl(openWizard));
    }

    public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
    {
        if (keyCode == Keycode.Back && _inStudio)
        {
            ShowFullscreenRain();
            return true;
        }
        return base.OnKeyDown(keyCode, e);
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        if (_musicPicker?.OnRequestPermissionsResult(requestCode, grantResults) == true)
        {
            return;
        }
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
    }

    public override void StartActivityForResult(Intent? intent, int requestCode)
    {
        _pickingExternalActivity = true;
        base.StartActivityForResult(intent, requestCode);
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        _pickingExternalActivity = false;
        if (_musicPicker?.OnActivityResult(requestCode, resultCode, data) == true)
        {
            return;
        }
        base.OnActivityResult(requestCode, resultCode, data);
    }

    protected override void OnPause()
    {
        // Immediately silence audio and pause WebGL shaders when screen locks or app backgrounds,
        // while keeping Studio WebView JS alive if the system SAF audio file picker dialog is open.
        if (!_pickingExternalActivity)
        {
            _server?.SetDisplaySleepState(true);
            _webView?.OnPause();
            _webView?.PauseTimers();
        }
        base.OnPause();
    }

    protected override void OnResume()
    {
        base.OnResume();
        _webView?.ResumeTimers();
        _webView?.OnResume();
        _server?.SetDisplaySleepState(false);
        if (!_inStudio)
        {
            AndroidHostHelper.ApplyImmersiveEdgeToEdge(Window, keepScreenOn: true);
        }
    }

    protected override void OnDestroy()
    {
        try
        {
            _webView?.LoadUrl("about:blank");
            _webView?.Destroy();
        }
        catch { }
        _webView = null;
        _server?.Dispose();
        _server = null;
        base.OnDestroy();
    }
}

/// <summary>
/// Dedicated Settings Activity launched directly from Android System Settings -> Display -> Screen saver -> Gear icon.
/// </summary>
[Activity(
    Name = "io.github.nonlinearsugar.matrixcalmonical.SettingsActivity",
    Label = "MatrixCalmonical Settings",
    Exported = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.UiMode | ConfigChanges.Density)]
public sealed class SettingsActivity : Activity
{
    private UnixLoopbackServer? _server;
    private WebView? _webView;
    private AndroidMusicPickerBridge? _musicPicker;
    private bool _pickingExternalActivity;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        RequestWindowFeature(WindowFeatures.NoTitle);

        string engineDir = EngineExtractor.EnsureExtracted();
        var cfg = SaverConfig.Load();
        var displays = AndroidHostHelper.ProbeAndConfigureAndroidDisplay(this, Window, cfg);

        _server = new UnixLoopbackServer(engineDir, cfg, displays, simulateOled: false);
        _musicPicker = new AndroidMusicPickerBridge(this);
        _musicPicker.AttachToServer(_server);
        _server.CloseWindowRequested += () => RunOnUiThread(Finish);
        _server.TestFullscreenRequested += (_, _) => RunOnUiThread(() =>
        {
            var intent = new Intent(this, typeof(MainActivity));
            StartActivity(intent);
        });

        _webView = AndroidHostHelper.CreateConfiguredWebView(this);
        SetContentView(_webView);
        _webView.LoadUrl(_server.GetStudioUrl(openWizard: false));
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        if (_musicPicker?.OnRequestPermissionsResult(requestCode, grantResults) == true)
        {
            return;
        }
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
    }

    public override void StartActivityForResult(Intent? intent, int requestCode)
    {
        _pickingExternalActivity = true;
        base.StartActivityForResult(intent, requestCode);
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        _pickingExternalActivity = false;
        if (_musicPicker?.OnActivityResult(requestCode, resultCode, data) == true)
        {
            return;
        }
        base.OnActivityResult(requestCode, resultCode, data);
    }

    protected override void OnPause()
    {
        if (!_pickingExternalActivity)
        {
            _server?.SetDisplaySleepState(true);
            _webView?.OnPause();
        }
        base.OnPause();
    }

    protected override void OnResume()
    {
        base.OnResume();
        _webView?.OnResume();
        _server?.SetDisplaySleepState(false);
    }

    protected override void OnDestroy()
    {
        try
        {
            _webView?.LoadUrl("about:blank");
            _webView?.Destroy();
        }
        catch { }
        _webView = null;
        _server?.Dispose();
        _server = null;
        base.OnDestroy();
    }
}

/// <summary>
/// Native Android OS Screen Saver (DreamService / Daydream) for phones, tablets, docks, and Android TV / Google TV.
/// Appears under Android Settings -> Display -> Screen saver, respects existing audio, and halts audio/GPU immediately on sleep.
/// </summary>
[Service(
    Name = "io.github.nonlinearsugar.matrixcalmonical.MatrixDreamService",
    Label = "MatrixCalmonical",
    Permission = "android.permission.BIND_DREAM_SERVICE",
    Exported = true)]
[IntentFilter(["android.service.dreams.DreamService"], Categories = ["android.intent.category.DEFAULT"])]
[MetaData("android.service.dream", Resource = "@xml/matrix_dream_info")]
public sealed class MatrixDreamService : DreamService
{
    private UnixLoopbackServer? _server;
    private WebView? _webView;

    public override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        Interactive = false;
        Fullscreen = true;
        ScreenBright = false; // OLED-safe dim ambient brightness policy

        string engineDir = EngineExtractor.EnsureExtracted();
        var cfg = SaverConfig.Load();
        var displays = AndroidHostHelper.ProbeAndConfigureAndroidDisplay(this, Window, cfg);

        _server = new UnixLoopbackServer(engineDir, cfg, displays, simulateOled: false);
        _server.UserExitRequested += () => _webView?.Post(Finish);

        _webView = AndroidHostHelper.CreateConfiguredWebView(this);
        SetContentView(_webView);
        AndroidHostHelper.ApplyImmersiveEdgeToEdge(Window, keepScreenOn: true);
    }

    public override void OnDreamingStarted()
    {
        base.OnDreamingStarted();
        if (_server is null || _webView is null) return;
        _server.SetDisplaySleepState(false);
        var cfg = SaverConfig.Load();
        bool suppressAudio = cfg.RespectExistingAudio && AndroidHostHelper.IsExternalAndroidAudioActive(this);
        _webView.OnResume();
        _webView.ResumeTimers();
        _webView.LoadUrl(_server.BuildFullscreenDisplayUrl(0, isPrimary: true, suppressAudio, mobileInteractive: false));
    }

    public override void OnDreamingStopped()
    {
        // Immediately stop audio & GPU shaders the moment Android stops the screensaver or powers off the display
        _server?.SetDisplaySleepState(true);
        try
        {
            _webView?.LoadUrl("about:blank");
            _webView?.OnPause();
            _webView?.PauseTimers();
        }
        catch { }
        base.OnDreamingStopped();
    }

    public override void OnDetachedFromWindow()
    {
        try
        {
            _webView?.Destroy();
        }
        catch { }
        _webView = null;
        _server?.Dispose();
        _server = null;
        base.OnDetachedFromWindow();
    }
}
