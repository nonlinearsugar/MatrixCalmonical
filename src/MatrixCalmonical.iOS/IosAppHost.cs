using System.Drawing;
using System.IO;
using AVFoundation;
using CoreGraphics;
using Foundation;
using UIKit;
using UniformTypeIdentifiers;
using WebKit;

namespace MatrixCalmonical;

/// <summary>
/// Air-gapped WKNavigationDelegate enforcing strict 127.0.0.1 loopback isolation inside iOS &amp; iPadOS WKWebView.
/// </summary>
internal sealed class LoopbackOnlyWkNavigationDelegate : WKNavigationDelegate
{
    public override void DecidePolicy(
        WKWebView webView,
        WKNavigationAction navigationAction,
        Action<WKNavigationActionPolicy> decisionHandler)
    {
        NSUrl? url = navigationAction.Request?.Url;
        string? scheme = url?.Scheme;
        string? host = url?.Host;

        if (string.Equals(host, "127.0.0.1", StringComparison.Ordinal) ||
            string.Equals(scheme, "about", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(scheme, "data", StringComparison.OrdinalIgnoreCase))
        {
            decisionHandler(WKNavigationActionPolicy.Allow);
            return;
        }

        decisionHandler(WKNavigationActionPolicy.Cancel);
    }
}

public static class Program
{
    private static void Main(string[] args)
    {
        UIApplication.Main(args, null, typeof(AppDelegate));
    }
}

[Register("AppDelegate")]
public sealed class AppDelegate : UIApplicationDelegate
{
    public override UIWindow? Window { get; set; }

    public override bool FinishedLaunching(UIApplication application, NSDictionary? launchOptions)
    {
        // Use Ambient audio category so MatrixCalmonical never interrupts already-playing Apple Music / Podcasts / calls
        try
        {
            _ = AVAudioSession.SharedInstance().SetCategory(AVAudioSessionCategory.Ambient);
        }
        catch { }

#pragma warning disable CA1422
        var window = new UIWindow(UIScreen.MainScreen.Bounds)
        {
            BackgroundColor = UIColor.Black,
            RootViewController = new MatrixViewController()
        };
#pragma warning restore CA1422

        Window = window;
        window.MakeKeyAndVisible();
        return true;
    }
}

public sealed class MatrixViewController : UIViewController
{
    private UnixLoopbackServer? _server;
    private WKWebView? _webView;
    private UIDocumentPickerViewController? _activeDocumentPicker;
    private NSObject? _resignToken;
    private NSObject? _bgToken;
    private NSObject? _activeToken;
    private bool _inStudio;
    private bool _presentingDocumentPicker;

    public override bool PrefersStatusBarHidden() => true;
    public override bool PrefersHomeIndicatorAutoHidden => !_inStudio;

    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        if (View is null) return;
        View.BackgroundColor = UIColor.Black;

        string filesSharedDir = EnsureIosFilesAppMusicDirectory();
        string engineDir = EngineExtractor.EnsureExtracted();
        var cfg = SaverConfig.Load();
        var displays = ProbeIosScreen(cfg);

        _server = new UnixLoopbackServer(engineDir, cfg, displays, simulateOled: false)
        {
            SupportsMobileDeviceMusicFolder = true,
            SupportsMobileAudioFileImport = true,
            SuggestedMusicPath = filesSharedDir,
            MobileMusicPickerHandler = HandleIosMusicPickAsync
        };
        _server.OpenStudioRequested += openWiz => InvokeOnMainThread(() => ShowStudio(openWiz));
        _server.CloseWindowRequested += () => InvokeOnMainThread(ShowFullscreenRain);
        _server.TestFullscreenRequested += (testCfg, simOled) => InvokeOnMainThread(() =>
        {
            var effDisplays = PanelDetector.DetectAll(testCfg, simOled);
            _server?.UpdateSessionConfigAndDisplays(testCfg, effDisplays, simOled);
            ShowFullscreenRain();
        });

        var wkCfg = new WKWebViewConfiguration
        {
            AllowsInlineMediaPlayback = true,
            MediaTypesRequiringUserActionForPlayback = WKAudiovisualMediaTypes.None
        };

        _webView = new WKWebView(CGRect.Empty, wkCfg)
        {
            TranslatesAutoresizingMaskIntoConstraints = false,
            Opaque = false,
            BackgroundColor = UIColor.Black,
            NavigationDelegate = new LoopbackOnlyWkNavigationDelegate()
        };
        _webView.ScrollView.BackgroundColor = UIColor.Black;
        _webView.ScrollView.ContentInsetAdjustmentBehavior = UIScrollViewContentInsetAdjustmentBehavior.Never;

        View.AddSubview(_webView);
        NSLayoutConstraint.ActivateConstraints(
        [
            _webView.TopAnchor.ConstraintEqualTo(View.TopAnchor),
            _webView.BottomAnchor.ConstraintEqualTo(View.BottomAnchor),
            _webView.LeadingAnchor.ConstraintEqualTo(View.LeadingAnchor),
            _webView.TrailingAnchor.ConstraintEqualTo(View.TrailingAnchor)
        ]);

        // Immediately mute audio & pause WebGL shaders on screen lock or background transition
        _resignToken = NSNotificationCenter.DefaultCenter.AddObserver(
            UIApplication.WillResignActiveNotification,
            _ =>
            {
                if (!_presentingDocumentPicker)
                {
                    _server?.SetDisplaySleepState(true);
                    UIApplication.SharedApplication.IdleTimerDisabled = false;
                }
            });

        _bgToken = NSNotificationCenter.DefaultCenter.AddObserver(
            UIApplication.DidEnterBackgroundNotification,
            _ =>
            {
                _server?.SetDisplaySleepState(true);
                UIApplication.SharedApplication.IdleTimerDisabled = false;
            });

        _activeToken = NSNotificationCenter.DefaultCenter.AddObserver(
            UIApplication.DidBecomeActiveNotification,
            _ =>
            {
                _server?.SetDisplaySleepState(false);
                UIApplication.SharedApplication.IdleTimerDisabled = !_inStudio;
            });

        ShowFullscreenRain();
    }

    private IReadOnlyList<DisplayDescriptor> ProbeIosScreen(SaverConfig cfg)
    {
#pragma warning disable CA1422
        UIScreen screen = View?.Window?.WindowScene?.Screen ?? UIScreen.MainScreen;
#pragma warning restore CA1422

        double scale = Math.Clamp((double)screen.NativeScale, 1.0, 4.0);
        CGRect nativeBounds = screen.NativeBounds;
        int physW = Math.Max(320, (int)Math.Round(nativeBounds.Width));
        int physH = Math.Max(240, (int)Math.Round(nativeBounds.Height));
        double maxHz = Math.Clamp(screen.MaximumFramesPerSecond, 30, 240);

        bool isWideGamutP3 = screen.TraitCollection.DisplayGamut == UIDisplayGamut.P3;
        bool isPhone = UIDevice.CurrentDevice.UserInterfaceIdiom == UIUserInterfaceIdiom.Phone;
        // Super Retina XDR iPhones (3x NativeScale) & ProMotion P3 OLED iPhones/iPads
        bool isOled = (isPhone && scale >= 2.8) || (isPhone && isWideGamutP3 && maxHz >= 120);
        string deviceLabel = isOled
            ? $"{UIDevice.CurrentDevice.Model} Super Retina OLED"
            : $"{UIDevice.CurrentDevice.Model} Liquid Retina";

        var parsed = new ParsedUnixDisplay(
            ConnectorName: "IOS-0",
            FriendlyName: deviceLabel,
            Bounds: new Rectangle(0, 0, physW, physH),
            DpiScale: scale,
            IsPrimary: true,
            RefreshRateHz: maxHz,
            HdrActive: isWideGamutP3 && isOled,
            Edid: null);

        UnixDisplayEnvironmentProbe.Instance.SetNativeHostDisplays([parsed]);
        return PanelDetector.DetectAll(cfg, simulateOled: false);
    }

    private void ShowFullscreenRain()
    {
        if (_server is null || _webView is null) return;
        _inStudio = false;
        UIApplication.SharedApplication.IdleTimerDisabled = true;
        if (OperatingSystem.IsIOSVersionAtLeast(16))
        {
            SetNeedsUpdateOfHomeIndicatorAutoHidden();
        }

        var cfg = SaverConfig.Load();
        var displays = ProbeIosScreen(cfg);
        _server.UpdateSessionConfigAndDisplays(cfg, displays, simulateOled: false);

        bool otherAudio = false;
        try { otherAudio = AVAudioSession.SharedInstance().OtherAudioPlaying; } catch { }
        bool suppressAudio = cfg.RespectExistingAudio && otherAudio;

        string url = _server.BuildFullscreenDisplayUrl(0, isPrimary: true, suppressAudio, mobileInteractive: true);
        if (NSUrl.FromString(url) is { } nsUrl)
        {
            _webView.LoadRequest(new NSUrlRequest(nsUrl));
        }
    }

    private void ShowStudio(bool openWizard)
    {
        if (_server is null || _webView is null) return;
        _inStudio = true;
        UIApplication.SharedApplication.IdleTimerDisabled = false;
        if (OperatingSystem.IsIOSVersionAtLeast(16))
        {
            SetNeedsUpdateOfHomeIndicatorAutoHidden();
        }

        string url = _server.GetStudioUrl(openWizard);
        if (NSUrl.FromString(url) is { } nsUrl)
        {
            _webView.LoadRequest(new NSUrlRequest(nsUrl));
        }
    }

    private static string EnsureIosFilesAppMusicDirectory()
    {
        string docsDir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrWhiteSpace(docsDir))
        {
            docsDir = UnixLoopbackServer.GetImportedMusicDirectory();
        }

        try
        {
            Directory.CreateDirectory(docsDir);
            string readmePath = Path.Combine(docsDir, "README-Drop-Music-Here.txt");
            if (!File.Exists(readmePath))
            {
                File.WriteAllText(
                    readmePath,
                    "Drop local FLAC, MP3, M4A, AAC, OGG, Opus, WAV, or M3U8 Matrix & Animatrix soundtrack folders here via Apple Files.app or Finder, then tap 'Device Music' in MatrixCalmonical Settings.\n");
            }
        }
        catch { }

        return docsDir;
    }

    private async Task<MobileMusicPickResult> HandleIosMusicPickAsync(string mode)
    {
        if (string.Equals(mode, "device-folder", StringComparison.OrdinalIgnoreCase))
        {
            string docsDir = EnsureIosFilesAppMusicDirectory();
            string importedDir = UnixLoopbackServer.GetImportedMusicDirectory();
            var docsSnap = await LocalMusicLibraryIndexer.ScanLibraryAsync(docsDir).ConfigureAwait(false);
            if (docsSnap.Tracks.Count > 0)
            {
                return new MobileMusicPickResult(true, docsDir, $"Using Files.app MatrixCalmonical folder ({docsSnap.Tracks.Count} track(s))", 0);
            }

            if (Directory.Exists(importedDir))
            {
                var impSnap = await LocalMusicLibraryIndexer.ScanLibraryAsync(importedDir).ConfigureAwait(false);
                if (impSnap.Tracks.Count > 0)
                {
                    return new MobileMusicPickResult(true, importedDir, $"Using imported audio library ({impSnap.Tracks.Count} track(s))", 0);
                }
            }

            return new MobileMusicPickResult(
                true,
                docsDir,
                "Selected Files.app 'On My iPhone/iPad -> MatrixCalmonical' folder (drop albums there or tap 'Import Tracks')",
                0);
        }

        var tcs = new TaskCompletionSource<MobileMusicPickResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        InvokeOnMainThread(() =>
        {
            try
            {
                var contentTypes = new List<UTType>();
                foreach (string uti in new[] { "public.audio", "public.m3u-playlist", "org.xiph.flac", "org.xiph.ogg" })
                {
                    if (UTType.CreateFromIdentifier(uti) is { } t)
                    {
                        contentTypes.Add(t);
                    }
                }
                if (contentTypes.Count == 0 && UTType.CreateFromIdentifier("public.item") is { } fallbackType)
                {
                    contentTypes.Add(fallbackType);
                }

                var picker = new UIDocumentPickerViewController(contentTypes.ToArray(), asCopy: true)
                {
                    AllowsMultipleSelection = true
                };
                _activeDocumentPicker = picker;
                _presentingDocumentPicker = true;

                picker.DidPickDocumentAtUrls += (_, e) =>
                {
                    _presentingDocumentPicker = false;
                    _activeDocumentPicker = null;
                    NSUrl[] pickedUrls = e.Urls ?? [];
                    _ = Task.Run(() =>
                    {
                        var importRes = CopyPickedIosUrlsIntoLibrary(pickedUrls);
                        tcs.TrySetResult(importRes);
                    });
                };

                picker.WasCancelled += (_, _) =>
                {
                    _presentingDocumentPicker = false;
                    _activeDocumentPicker = null;
                    tcs.TrySetResult(new MobileMusicPickResult(false, "", "Track import cancelled."));
                };

                UIViewController presenter = this;
                while (presenter.PresentedViewController is not null)
                {
                    presenter = presenter.PresentedViewController;
                }
                presenter.PresentViewController(picker, animated: true, completionHandler: null);
            }
            catch (Exception ex)
            {
                _presentingDocumentPicker = false;
                _activeDocumentPicker = null;
                tcs.TrySetResult(new MobileMusicPickResult(false, "", $"Unable to open iOS Files picker: {ex.Message}"));
            }
        });

        return await tcs.Task.ConfigureAwait(false);
    }

    private static MobileMusicPickResult CopyPickedIosUrlsIntoLibrary(NSUrl[] urls)
    {
        if (urls.Length == 0)
        {
            return new MobileMusicPickResult(false, "", "No audio tracks were selected.");
        }

        string destDir = UnixLoopbackServer.GetImportedMusicDirectory();
        Directory.CreateDirectory(destDir);
        int imported = 0;

        for (int i = 0; i < urls.Length; i++)
        {
            NSUrl url = urls[i];
            bool scoped = false;
            try
            {
                scoped = url.StartAccessingSecurityScopedResource();
                string? srcPath = url.Path;
                if (string.IsNullOrWhiteSpace(srcPath) || !File.Exists(srcPath))
                {
                    continue;
                }

                string rawName = url.LastPathComponent ?? Path.GetFileName(srcPath);
                string safeName = UnixLoopbackServer.SanitizeImportedAudioFileName(rawName, null, i + 1);
                string destPath = Path.Combine(destDir, safeName);
                string tmpPath = $"{destPath}.{Environment.ProcessId}.tmp";

                File.Copy(srcPath, tmpPath, overwrite: true);
                File.Move(tmpPath, destPath, overwrite: true);
                imported++;
            }
            catch { }
            finally
            {
                if (scoped)
                {
                    try { url.StopAccessingSecurityScopedResource(); } catch { }
                }
            }
        }

        return imported > 0
            ? new MobileMusicPickResult(true, destDir, $"Imported {imported} audio track(s) from Files", imported)
            : new MobileMusicPickResult(false, "", "Unable to read selected audio file(s).");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_resignToken is not null) NSNotificationCenter.DefaultCenter.RemoveObserver(_resignToken);
            if (_bgToken is not null) NSNotificationCenter.DefaultCenter.RemoveObserver(_bgToken);
            if (_activeToken is not null) NSNotificationCenter.DefaultCenter.RemoveObserver(_activeToken);
            _resignToken = null;
            _bgToken = null;
            _activeToken = null;
            _server?.Dispose();
            _server = null;
        }
        base.Dispose(disposing);
    }
}
