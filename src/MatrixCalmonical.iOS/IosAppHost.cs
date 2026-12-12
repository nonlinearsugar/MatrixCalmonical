using System.Drawing;
using AVFoundation;
using CoreGraphics;
using Foundation;
using UIKit;
using WebKit;

namespace MatrixCalmonical;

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
    private NSObject? _resignToken;
    private NSObject? _bgToken;
    private NSObject? _activeToken;
    private bool _inStudio;

    public override bool PrefersStatusBarHidden() => true;
    public override bool PrefersHomeIndicatorAutoHidden => !_inStudio;

    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        if (View is null) return;
        View.BackgroundColor = UIColor.Black;

        string engineDir = EngineExtractor.EnsureExtracted();
        var cfg = SaverConfig.Load();
        var displays = ProbeIosScreen(cfg);

        _server = new UnixLoopbackServer(engineDir, cfg, displays, simulateOled: false);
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
            BackgroundColor = UIColor.Black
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
                _server?.SetDisplaySleepState(true);
                UIApplication.SharedApplication.IdleTimerDisabled = false;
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
