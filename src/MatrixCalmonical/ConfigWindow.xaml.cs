using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace MatrixCalmonical;

public partial class ConfigWindow : Window
{
    private const int MaxPreviewRecoveryAttempts = 2;
    private const long PreviewRecoveryWindowMs = 60_000;

    public sealed class MonitorCardViewModel
    {
        public required string MonitorKey { get; init; }
        public required string TitleLine { get; init; }
        public required string TelemetryLine { get; init; }
        public required string ProtectionLine { get; init; }
        public required string OverrideMode { get; set; }
    }

    public sealed class WizardCardViewModel
    {
        public required string Id { get; init; }
        public required string Title { get; init; }
        public required string Subtitle { get; init; }
        public required string Badge { get; init; }
        public required Visibility BadgeVisibility { get; init; }
        public required string IndicatorGlyph { get; init; }
        public required SolidColorBrush IndicatorBrush { get; init; }
        public required SolidColorBrush CardBg { get; init; }
        public required SolidColorBrush CardBorder { get; init; }
        public required Thickness CardBorderThickness { get; init; }
    }

    public sealed class WizardSummaryRowViewModel
    {
        public required string Label { get; init; }
        public required string Value { get; init; }
    }

    private const int DemoRotationIntervalMs = 3600;
    private const int DemoRotationTickMs = 90;

    private readonly SaverConfig _workingConfig;
    private readonly DispatcherTimer _previewDebounceTimer;
    private readonly DispatcherTimer _demoRotateTimer;
    private readonly IntPtr _ownerHwnd;
    private readonly bool _enablePreload;
    private readonly bool _forceWizardOnOpen;
    private readonly FullscreenTestPool? _testPool;
    private readonly LocalByoaPlayer _auditionByoaPlayer = new();
    private bool _auditionPreviewAudio;
    private LibraryIndexSnapshot _cachedLibrarySnapshot = LibraryIndexSnapshot.Empty;
    private long _libraryScanGeneration;

    private ConfigSurfaceMode _surfaceMode = ConfigSurfaceMode.ManualStudio;
    private string _manualPresetCategoryFilter = "All";
    private DemoWizardState _wizardState = new();
    private SaverConfig? _preWizardSnapshot;
    private bool _preWizardSimOled;
    private bool _wizardAutoRotateMasterEnabled = true;
    private bool _wizardAutoRotatePausedOnStep;
    private int _demoRotationElapsedMs;
    private readonly HashSet<WizardStepId> _wizardStepLocked = [];

    private string _engineDir = string.Empty;
    private IReadOnlyList<DisplayDescriptor> _displays = [];
    private CoreWebView2? _previewCore;
    private string? _protectionScriptId;
    private string? _previewRendererOverride;
    private string? _lastStructuralKey;
    private string? _lastRenderer;
    private string? _lastPipelineKey;
    private string? _lastColorKey;
    private string? _lastCardSignature;
    private string? _installNote;
    private readonly Queue<long> _previewRecoveryTimestampsMs = new();
    private long _previewNavGeneration;
    private bool _previewWebGpuFallbackAttempted;
    private bool _suppressEvents;
    private bool _previewReady;
    private bool _previewLoaded;
    private bool _assetsPreloaded;
    private bool _poolWarmed;
    private bool _hotSwapInFlight;
    private bool _testingFullscreen;
    private bool _pendingPoolRewarm;
    private bool _displayEventsHooked;
    private volatile bool _isClosed;

    internal ConfigSurfaceMode ActiveSurfaceMode => _surfaceMode;
    internal DemoWizardState WizardState => _wizardState;

    public ConfigWindow(IntPtr ownerHwnd = default, bool enablePreload = true, bool forceWizardOnOpen = false)
    {
        _ownerHwnd = ownerHwnd;
        _enablePreload = enablePreload;
        _forceWizardOnOpen = forceWizardOnOpen;
        _suppressEvents = true;
        InitializeComponent();

        var buildMeta = BuildInfo.Current;
        Title = $"MatrixCalmonical v{buildMeta.Version} — Screensaver Settings";
        VersionBadgeText.Text = buildMeta.VersionBadgeText;
        VersionBadgeBorder.ToolTip = buildMeta.FullTooltipText;
        BuildStampText.Text = buildMeta.BuildStampLine;
        BuildStampText.ToolTip = buildMeta.FullTooltipText;

        _workingConfig = SaverConfig.Load();
        PopulateAudioOverrideCombos();
        _demoRotateTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(DemoRotationTickMs) };
        _demoRotateTimer.Tick += DemoRotateTimer_Tick;

        if (_enablePreload)
        {
            _testPool = new FullscreenTestPool();
            _testPool.WarmedChanged += () =>
            {
                if (_isClosed)
                {
                    return;
                }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_isClosed || _testPool is null)
                    {
                        return;
                    }
                    _poolWarmed = _testPool.IsWarmed;
                    UpdateStatusLine();
                }));
            };
        }

        _previewDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _previewDebounceTimer.Tick += (_, _) =>
        {
            _previewDebounceTimer.Stop();
            if (_isClosed)
            {
                return;
            }
            var profile = BuildPreviewProfile();
            if (profile is not null &&
                _previewReady &&
                PreviewWebView.CoreWebView2 is not null &&
                _previewLoaded &&
                string.Equals(_lastRenderer, "regl", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(profile.Renderer, "regl", StringComparison.OrdinalIgnoreCase))
            {
                _ = HotSwapPreviewAsync(profile);
            }
            else
            {
                NavigatePreview();
            }
        };

        Loaded += ConfigWindow_Loaded;
        Closed += ConfigWindow_Closed;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var helper = new WindowInteropHelper(this);
        if (_ownerHwnd != IntPtr.Zero && NativeWin32.IsWindow(_ownerHwnd))
        {
            // Never set cross-process GWLP_HWNDPARENT ownership: desk.cpl blocks its UI thread in WaitForSingleObject
            // while /c is open, which deadlocks synchronous owner SendMessage calls during window close/teardown.
            NativeWin32.GetWindowThreadProcessId(_ownerHwnd, out uint ownerPid);
            if (ownerPid == (uint)Environment.ProcessId)
            {
                helper.Owner = _ownerHwnd;
            }
            else if (NativeWin32.GetWindowRect(_ownerHwnd, out var rc) && rc.Width > 0 && rc.Height > 0)
            {
                var (workArea, dpiScale) = ResolveTargetMonitorGeometry(rc);
                double winW = double.IsNaN(Width) || Width <= 0 ? 1180.0 : Width;
                double winH = double.IsNaN(Height) || Height <= 0 ? 820.0 : Height;

                double workLeftDip = workArea.Left / dpiScale;
                double workTopDip = workArea.Top / dpiScale;
                double workRightDip = workArea.Right / dpiScale;
                double workBottomDip = workArea.Bottom / dpiScale;

                double centerX = (rc.Left + rc.Width / 2.0) / dpiScale;
                double centerY = (rc.Top + rc.Height / 2.0) / dpiScale;
                double maxLeft = Math.Max(workLeftDip, workRightDip - winW);
                double maxTop = Math.Max(workTopDip, workBottomDip - winH);

                Left = Math.Clamp(centerX - (winW / 2.0), workLeftDip, maxLeft);
                Top = Math.Clamp(centerY - (winH / 2.0), workTopDip, maxTop);
            }
        }
        IntPtr hwnd = helper.Handle;
        int dark = 1;
        NativeWin32.DwmSetWindowAttribute(hwnd, NativeWin32.DWMWA_USE_IMMUTABLE_DARK_MODE, ref dark, sizeof(int));
    }

    private (System.Drawing.Rectangle WorkArea, double DpiScale) ResolveTargetMonitorGeometry(NativeWin32.RECT ownerRect)
    {
        var ownerDrawRect = new System.Drawing.Rectangle(
            ownerRect.Left,
            ownerRect.Top,
            Math.Max(1, ownerRect.Width),
            Math.Max(1, ownerRect.Height));

        IntPtr bestMonitor = IntPtr.Zero;
        System.Drawing.Rectangle bestWork = System.Drawing.Rectangle.Empty;
        long bestArea = -1;

        try
        {
            NativeWin32.EnumDisplayMonitors(
                IntPtr.Zero,
                IntPtr.Zero,
                (IntPtr hMon, IntPtr _, ref NativeWin32.RECT _, IntPtr _) =>
                {
                    var mi = new NativeWin32.MONITORINFOEXW
                    {
                        cbSize = (uint)Marshal.SizeOf<NativeWin32.MONITORINFOEXW>()
                    };
                    if (NativeWin32.GetMonitorInfoW(hMon, ref mi))
                    {
                        var monBounds = new System.Drawing.Rectangle(
                            mi.rcMonitor.Left,
                            mi.rcMonitor.Top,
                            mi.rcMonitor.Width,
                            mi.rcMonitor.Height);
                        var inter = System.Drawing.Rectangle.Intersect(monBounds, ownerDrawRect);
                        long area = (long)inter.Width * inter.Height;
                        if (area > bestArea)
                        {
                            bestArea = area;
                            bestMonitor = hMon;
                            bestWork = new System.Drawing.Rectangle(
                                mi.rcWork.Left,
                                mi.rcWork.Top,
                                mi.rcWork.Width,
                                mi.rcWork.Height);
                        }
                    }
                    return true;
                },
                IntPtr.Zero);
        }
        catch { }

        if (bestWork.Width <= 0 || bestWork.Height <= 0)
        {
            var screen = System.Windows.Forms.Screen.FromRectangle(ownerDrawRect);
            bestWork = screen.WorkingArea;
        }

        double dpiScale = 0.0;
        if (bestMonitor != IntPtr.Zero)
        {
            try
            {
                if (NativeWin32.GetDpiForMonitor(bestMonitor, NativeWin32.MDT_EFFECTIVE_DPI, out uint dpiX, out _) == 0 &&
                    dpiX > 0)
                {
                    dpiScale = dpiX / 96.0;
                }
            }
            catch { }
        }

        if (dpiScale <= 0.0 || double.IsNaN(dpiScale))
        {
            dpiScale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            if (dpiScale <= 0.0 || double.IsNaN(dpiScale))
            {
                dpiScale = 1.0;
            }
        }

        return (bestWork, dpiScale);
    }

    private async void ConfigWindow_Loaded(object sender, RoutedEventArgs e)
    {
        if (_isClosed)
        {
            return;
        }

        SyncControlsFromConfig();
        RefreshMonitorCards(redetectDisplays: true);
        UpdateInstallButtonState();
        if (!string.IsNullOrWhiteSpace(_workingConfig.LocalAudioPath))
        {
            _ = RefreshLocalLibraryIndexAsync(_workingConfig.LocalAudioPath);
        }

        if (_forceWizardOnOpen)
        {
            EnterWizardMode(startAutoRotate: true);
        }
        else if (_enablePreload && !_workingConfig.FirstRunCompleted)
        {
            SwitchSurfaceMode(ConfigSurfaceMode.WelcomeChoice);
        }
        else
        {
            SwitchSurfaceMode(ConfigSurfaceMode.ManualStudio);
        }
        if (!_displayEventsHooked)
        {
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            _displayEventsHooked = true;
        }

        try
        {
            _engineDir = EngineExtractor.EnsureExtracted();
        }
        catch (Exception ex)
        {
            if (!_isClosed)
            {
                PreviewFallbackText.Text = $"Unable to extract rendering engine: {ex.Message}\n\nSettings can still be edited and saved.";
                PreviewFallbackOverlay.Visibility = Visibility.Visible;
            }
            return;
        }

        if (_isClosed)
        {
            return;
        }

        try
        {
            await InitializePreviewWebViewAsync();
        }
        catch (Exception ex)
        {
            if (!_isClosed)
            {
                PreviewFallbackText.Text = $"Preview initialization error: {ex.Message}";
                PreviewFallbackOverlay.Visibility = Visibility.Visible;
            }
        }
    }

    private void ConfigWindow_Closed(object? sender, EventArgs e)
    {
        _isClosed = true;
        Interlocked.Increment(ref _previewNavGeneration);
        _previewDebounceTimer.Stop();
        _demoRotateTimer.Stop();
        if (_displayEventsHooked)
        {
            try { SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged; } catch { }
            _displayEventsHooked = false;
        }
        DetachPreviewCoreHandlers();
        try { _auditionByoaPlayer.Dispose(); } catch { }
        try { _testPool?.Dispose(); } catch { }
        try { PreviewWebView.Dispose(); } catch { }
    }

    private void DetachPreviewCoreHandlers()
    {
        if (_previewCore is null)
        {
            return;
        }

        try
        {
            _previewCore.ProcessFailed -= OnPreviewProcessFailed;
            _previewCore.WebMessageReceived -= OnPreviewWebMessageReceived;
            _previewCore.NavigationCompleted -= OnPreviewNavigationCompleted;
        }
        catch { }
        _previewCore = null;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (_isClosed)
        {
            return;
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_isClosed || !IsLoaded)
            {
                return;
            }
            RefreshMonitorCards(redetectDisplays: true);
            InvalidateAndRewarmTestPool();
            if (!_testingFullscreen)
            {
                SchedulePreviewRefresh(redetectDisplays: false, immediate: true);
            }
        }));
    }

    private void InvalidateAndRewarmTestPool()
    {
        if (!_enablePreload || _testPool is null)
        {
            return;
        }

        _poolWarmed = false;
        if (_testingFullscreen)
        {
            _pendingPoolRewarm = true;
            UpdateStatusLine();
            return;
        }

        _testPool.Reset();
        if (!_isClosed && !string.IsNullOrEmpty(_engineDir) && _displays.Count > 0)
        {
            _ = _testPool.WarmInBackgroundAsync(_displays, _engineDir, forceRewarm: true);
        }
        UpdateStatusLine();
    }

    private void OnPreviewWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs msgArgs)
    {
        if (_isClosed)
        {
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(msgArgs.WebMessageAsJson);
            if (!doc.RootElement.TryGetProperty("type", out var tp))
            {
                return;
            }

            string? msgType = tp.GetString();
            if (msgType == "preloadComplete")
            {
                _assetsPreloaded = true;
                UpdateStatusLine();
                if (_enablePreload && _testPool is not null && !string.IsNullOrEmpty(_engineDir) && _displays.Count > 0)
                {
                    _ = _testPool.WarmInBackgroundAsync(_displays, _engineDir);
                }
            }
            else if (msgType == "jsError")
            {
                string errorMsg = doc.RootElement.TryGetProperty("message", out var mp)
                    ? (mp.GetString() ?? "Unknown shader error")
                    : "Unknown shader error";
                string activeRenderer = _lastRenderer ?? _previewRendererOverride ?? _workingConfig.Renderer;

                if (!_previewWebGpuFallbackAttempted &&
                    string.Equals(activeRenderer, "webgpu", StringComparison.OrdinalIgnoreCase))
                {
                    _previewWebGpuFallbackAttempted = true;
                    _previewRendererOverride = "regl";
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (_isClosed)
                        {
                            return;
                        }
                        PreviewFallbackText.Text = "WebGPU preview unavailable on this GPU; falling back to regl (WebGL)...";
                        PreviewFallbackOverlay.Visibility = Visibility.Visible;
                        NavigatePreview();
                    }));
                }
                else
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (_isClosed)
                        {
                            return;
                        }
                        _previewLoaded = false;
                        PreviewFallbackText.Text = $"Preview renderer error: {errorMsg}\n\nSettings still save cleanly.";
                        PreviewFallbackOverlay.Visibility = Visibility.Visible;
                    }));
                }
            }
            else if (msgType == "contextLost")
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_isClosed || !IsLoaded)
                    {
                        return;
                    }

                    _previewLoaded = false;
                    if (!TryConsumePreviewRecoveryBudget(_previewRecoveryTimestampsMs, Environment.TickCount64))
                    {
                        PreviewFallbackText.Text = "Preview unavailable after repeated WebGL context losses. Settings still save cleanly.";
                        PreviewFallbackOverlay.Visibility = Visibility.Visible;
                        return;
                    }

                    PreviewFallbackText.Text = "WebGL context lost; recovering preview...";
                    PreviewFallbackOverlay.Visibility = Visibility.Visible;
                    NavigatePreview();
                }));
            }
        }
        catch { }
    }

    internal static bool TryConsumePreviewRecoveryBudget(
        Queue<long> attemptTimestampsUtcMs,
        long nowMs,
        int maxAttempts = MaxPreviewRecoveryAttempts,
        long windowMs = PreviewRecoveryWindowMs)
    {
        while (attemptTimestampsUtcMs.Count > 0 && nowMs - attemptTimestampsUtcMs.Peek() >= windowMs)
        {
            attemptTimestampsUtcMs.Dequeue();
        }

        if (attemptTimestampsUtcMs.Count >= maxAttempts)
        {
            return false;
        }

        attemptTimestampsUtcMs.Enqueue(nowMs);
        return true;
    }

    private void OnPreviewNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs navArgs)
    {
        if (_isClosed)
        {
            return;
        }

        _previewLoaded = navArgs.IsSuccess;
        if (navArgs.IsSuccess)
        {
            PreviewFallbackOverlay.Visibility = Visibility.Collapsed;
            SyncPreviewAuditionState();
        }
    }

    private async Task InitializePreviewWebViewAsync()
    {
        if (_isClosed)
        {
            return;
        }

        if (!WebViewEnvironmentHost.IsWebView2RuntimeAvailable(out _))
        {
            PreviewFallbackText.Text =
                "Microsoft Edge WebView2 Runtime is not installed. Install the Evergreen WebView2 Runtime from Microsoft to enable GPU rendering.";
            PreviewFallbackOverlay.Visibility = Visibility.Visible;
            return;
        }

        try
        {
            var env = await WebViewEnvironmentHost.GetSharedEnvironmentAsync(
                EffectivePowerProfile.HighPerf);
            if (_isClosed)
            {
                return;
            }

            await PreviewWebView.EnsureCoreWebView2Async(env);
            if (_isClosed)
            {
                return;
            }

            var core = PreviewWebView.CoreWebView2;
            if (core is null)
            {
                return;
            }

            DetachPreviewCoreHandlers();
            _previewCore = core;
            core.IsMuted = !_auditionPreviewAudio;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;

            core.SetVirtualHostNameToFolderMapping(
                ShaderProfileBuilder.VirtualHostName,
                _engineDir,
                CoreWebView2HostResourceAccessKind.Allow);

            core.ProcessFailed += OnPreviewProcessFailed;
            core.WebMessageReceived += OnPreviewWebMessageReceived;
            core.NavigationCompleted += OnPreviewNavigationCompleted;

            _previewReady = true;
            NavigatePreview();
        }
        catch (COMException comEx) when (comEx.HResult == unchecked((int)0x80070578))
        {
            if (!_isClosed)
            {
                PreviewFallbackText.Text = "Live WebView2 preview unavailable on non-Default desktop.";
                PreviewFallbackOverlay.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            if (!_isClosed)
            {
                PreviewFallbackText.Text = $"Preview unavailable: {ex.Message}";
                PreviewFallbackOverlay.Visibility = Visibility.Visible;
            }
        }
    }

    private void OnPreviewProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        if (_isClosed || !IsLoaded)
        {
            return;
        }

        var kind = e.ProcessFailedKind;
        var action = SaverForm.ClassifyProcessFailure(kind);
        if (action == ProcessRecoveryAction.Ignore)
        {
            return;
        }

        CoreWebView2Environment? failedEnv = null;
        try { failedEnv = (sender as CoreWebView2)?.Environment; } catch { }

        _ = Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                if (_isClosed || !IsLoaded)
                {
                    return;
                }

                _previewLoaded = false;
                PreviewFallbackText.Text = "Preview renderer restarted after GPU reset...";
                PreviewFallbackOverlay.Visibility = Visibility.Visible;

                if (!TryConsumePreviewRecoveryBudget(_previewRecoveryTimestampsMs, Environment.TickCount64))
                {
                    PreviewFallbackText.Text = "Preview unavailable after repeated renderer failures. Settings still save cleanly.";
                    return;
                }

                if (action == ProcessRecoveryAction.RecreateWebView)
                {
                    _previewReady = false;
                    WebViewEnvironmentHost.InvalidateEnvironment(EffectivePowerProfile.HighPerf, failedEnv);
                    await Task.Delay(400);
                    if (!_isClosed && IsLoaded)
                    {
                        // A WebView2 control cannot be re-initialized with a different environment; replace it.
                        RecreatePreviewWebView();
                        await InitializePreviewWebViewAsync();
                    }
                    return;
                }

                await Task.Delay(300);
                if (!_isClosed && IsLoaded && PreviewWebView.CoreWebView2 is not null)
                {
                    NavigatePreview();
                }
            }
            catch { }
        });
    }

    private void RecreatePreviewWebView()
    {
        if (_isClosed)
        {
            return;
        }

        DetachPreviewCoreHandlers();
        _protectionScriptId = null;
        _previewLoaded = false;
        _lastRenderer = null;
        _lastPipelineKey = null;

        var old = PreviewWebView;
        if (old.Parent is not System.Windows.Controls.Panel panel)
        {
            return;
        }

        int index = panel.Children.IndexOf(old);
        panel.Children.Remove(old);
        try { old.Dispose(); } catch { }

        var fresh = new Microsoft.Web.WebView2.Wpf.WebView2
        {
            DefaultBackgroundColor = System.Drawing.Color.Black
        };
        panel.Children.Insert(Math.Clamp(index, 0, panel.Children.Count), fresh);
        PreviewWebView = fresh;
    }

    private bool TrySaveConfig()
    {
        try
        {
            _workingConfig.FirstRunCompleted = true;
            _workingConfig.Save();
            return true;
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                this,
                $"Settings could not be saved to {SaverConfig.ConfigFilePath}:\n\n{ex.Message}",
                "MatrixCalmonical",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return false;
        }
    }

    private void SyncControlsFromConfig()
    {
        _suppressEvents = true;
        try
        {
            bool isCanonical = _workingConfig.BehaviorMode == SaverBehaviorMode.Canonical;
            CalmModeRadio.IsChecked = !isCanonical;
            CanonicalModeRadio.IsChecked = isCanonical;

            UpdateManualPresetEraFilterVisuals();
            PresetCombo.SelectedValue = _workingConfig.Preset;
            FontCombo.SelectedValue = _workingConfig.FontOverride;
            RendererCombo.SelectedValue = _workingConfig.Renderer;

            SymbolSizeSlider.Value = _workingConfig.SymbolSizeDip;
            MasterSpeedSlider.Value = _workingConfig.AnimationSpeed;
            DensitySlider.Value = _workingConfig.Density;
            FallSpeedSlider.Value = _workingConfig.FallSpeed;
            CycleSpeedSlider.Value = _workingConfig.CycleSpeed;
            TrailLengthSlider.Value = _workingConfig.RaindropLength;
            BloomSizeSlider.Value = _workingConfig.BloomSize;
            BloomStrengthSlider.Value = _workingConfig.BloomStrength;
            RippleSpeedSlider.Value = _workingConfig.RippleSpeed;
            RippleIntensitySlider.Value = _workingConfig.RippleIntensity;
            DitherSlider.Value = _workingConfig.DitherMagnitude;
            SlantSlider.Value = _workingConfig.SlantDegrees;
            ForwardSpeedSlider.Value = _workingConfig.ForwardSpeed;
            OpacitySlider.Value = _workingConfig.MasterOpacity;
            GlyphFlipCheck.IsChecked = _workingConfig.GlyphFlip;

            CustomColorCheck.IsChecked = _workingConfig.UseCustomColor;
            HueSlider.Value = _workingConfig.CustomHueDegrees;
            SaturationSlider.Value = _workingConfig.CustomSaturation;

            PowerModeCombo.SelectedValue = _workingConfig.PowerMode.ToString();
            BlankMinutesSlider.Value = _workingConfig.BlankAfterMinutes;
            OrbitXSlider.Value = _workingConfig.OledOrbitXPx;
            OrbitYSlider.Value = _workingConfig.OledOrbitYPx;
            OrbitPeriodSlider.Value = _workingConfig.OledOrbitPeriodSec;

            AudioModeCombo.SelectedValue = _workingConfig.AudioMode.ToString();
            LockGlobalMusicCheck.IsChecked = _workingConfig.LockGlobalMusicSelection;
            LocalAudioPathBox.Text = _workingConfig.LocalAudioPath ?? "";
            ShuffleLocalAudioCheck.IsChecked = _workingConfig.ShuffleLocalAudio;
            AudioVolumeSlider.Value = _workingConfig.AudioVolume;
            AudioReactivitySlider.Value = _workingConfig.AudioReactivityStrength;
            RespectExistingAudioCheck.IsChecked = _workingConfig.RespectExistingAudio;
            AudioReactiveRainCheck.IsChecked = _workingConfig.AudioReactiveRain;
            ShowNowPlayingHudCheck.IsChecked = _workingConfig.ShowNowPlayingHud;

            SyncModeMusicOverrideControlsCore();
            UpdateAudioSubPanelVisibility();
            UpdateValueLabels();
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    private void SyncConfigFromControls()
    {
        _workingConfig.BehaviorMode = CanonicalModeRadio.IsChecked == true
            ? SaverBehaviorMode.Canonical
            : SaverBehaviorMode.Calm;

        if (PresetCombo.SelectedValue is string preset)
        {
            _workingConfig.Preset = preset;
        }
        if (FontCombo.SelectedValue is string font)
        {
            _workingConfig.FontOverride = font;
        }
        if (RendererCombo.SelectedValue is string renderer)
        {
            _workingConfig.Renderer = renderer;
        }

        _workingConfig.SymbolSizeDip = Math.Round(SymbolSizeSlider.Value, 1);
        _workingConfig.AnimationSpeed = Math.Round(MasterSpeedSlider.Value, 2);
        _workingConfig.Density = Math.Round(DensitySlider.Value, 2);
        _workingConfig.FallSpeed = Math.Round(FallSpeedSlider.Value, 3);
        _workingConfig.CycleSpeed = Math.Round(CycleSpeedSlider.Value, 4);
        _workingConfig.RaindropLength = Math.Round(TrailLengthSlider.Value, 2);
        _workingConfig.BloomSize = Math.Round(BloomSizeSlider.Value, 2);
        _workingConfig.BloomStrength = Math.Round(BloomStrengthSlider.Value, 2);
        _workingConfig.RippleSpeed = Math.Round(RippleSpeedSlider.Value, 3);
        _workingConfig.RippleIntensity = Math.Round(RippleIntensitySlider.Value, 2);
        _workingConfig.DitherMagnitude = Math.Round(DitherSlider.Value, 3);
        _workingConfig.SlantDegrees = Math.Round(SlantSlider.Value, 1);
        _workingConfig.ForwardSpeed = Math.Round(ForwardSpeedSlider.Value, 2);
        _workingConfig.MasterOpacity = Math.Round(OpacitySlider.Value, 2);
        _workingConfig.GlyphFlip = GlyphFlipCheck.IsChecked == true;

        _workingConfig.UseCustomColor = CustomColorCheck.IsChecked == true;
        _workingConfig.CustomHueDegrees = Math.Round(HueSlider.Value, 0);
        _workingConfig.CustomSaturation = Math.Round(SaturationSlider.Value, 2);

        if (PowerModeCombo.SelectedValue is string powerStr &&
            Enum.TryParse<PowerProfileMode>(powerStr, out var pm))
        {
            _workingConfig.PowerMode = pm;
        }

        _workingConfig.BlankAfterMinutes = (int)Math.Round(BlankMinutesSlider.Value);
        _workingConfig.OledOrbitXPx = (int)Math.Round(OrbitXSlider.Value);
        _workingConfig.OledOrbitYPx = (int)Math.Round(OrbitYSlider.Value);
        _workingConfig.OledOrbitPeriodSec = (int)Math.Round(OrbitPeriodSlider.Value);

        if (AudioModeCombo.SelectedValue is string audioStr &&
            Enum.TryParse<AudioSourceMode>(audioStr, out var am))
        {
            _workingConfig.AudioMode = am;
        }
        _workingConfig.LockGlobalMusicSelection = LockGlobalMusicCheck.IsChecked == true;
        _workingConfig.LocalAudioPath = (LocalAudioPathBox.Text ?? "").Trim();
        _workingConfig.ShuffleLocalAudio = ShuffleLocalAudioCheck.IsChecked == true;
        _workingConfig.AudioVolume = Math.Round(AudioVolumeSlider.Value, 2);
        _workingConfig.AudioReactivityStrength = Math.Round(AudioReactivitySlider.Value, 2);
        _workingConfig.RespectExistingAudio = RespectExistingAudioCheck.IsChecked == true;
        _workingConfig.AudioReactiveRain = AudioReactiveRainCheck.IsChecked == true;
        _workingConfig.ShowNowPlayingHud = ShowNowPlayingHudCheck.IsChecked == true;

        CommitModeCustomPathBoxToWorkingConfig();
        _workingConfig.Sanitize();
    }

    private void UpdateValueLabels()
    {
        SymbolSizeValue.Text = $"{SymbolSizeSlider.Value:0.0} px";
        MasterSpeedValue.Text = $"{MasterSpeedSlider.Value:0.00}x";
        DensityValue.Text = DensitySlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        FallSpeedValue.Text = FallSpeedSlider.Value.ToString("0.000", CultureInfo.InvariantCulture);
        CycleSpeedValue.Text = CycleSpeedSlider.Value.ToString("0.0000", CultureInfo.InvariantCulture);
        TrailLengthValue.Text = TrailLengthSlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        BloomSizeValue.Text = BloomSizeSlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        BloomStrengthValue.Text = BloomStrengthSlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        RippleSpeedValue.Text = RippleSpeedSlider.Value.ToString("0.000", CultureInfo.InvariantCulture);
        RippleIntensityValue.Text = RippleIntensitySlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        DitherValue.Text = DitherSlider.Value.ToString("0.000", CultureInfo.InvariantCulture);
        SlantValue.Text = $"{SlantSlider.Value:0.#}°";
        ForwardSpeedValue.Text = ForwardSpeedSlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        OpacityValue.Text = OpacitySlider.Value.ToString("0.00", CultureInfo.InvariantCulture);

        HueValue.Text = $"{HueSlider.Value:0}°";
        SaturationValue.Text = SaturationSlider.Value.ToString("0.00", CultureInfo.InvariantCulture);
        ColorSwatch.Background = new SolidColorBrush(HslToMediaColor(HueSlider.Value / 360.0, SaturationSlider.Value, 0.55));

        int blankMin = (int)Math.Round(BlankMinutesSlider.Value);
        BlankMinutesValue.Text = blankMin == 0 ? "Off" : $"{blankMin}m";
        OrbitXValue.Text = $"±{(int)Math.Round(OrbitXSlider.Value)}px";
        OrbitYValue.Text = $"±{(int)Math.Round(OrbitYSlider.Value)}px";
        OrbitPeriodValue.Text = $"{(int)Math.Round(OrbitPeriodSlider.Value)}s";

        AudioVolumeValue.Text = $"{(int)Math.Round(AudioVolumeSlider.Value * 100.0)}%";
        AudioReactivityValue.Text = $"{(int)Math.Round(AudioReactivitySlider.Value * 100.0)}%";
    }

    private void RefreshMonitorCards(bool redetectDisplays = false)
    {
        bool simOled = SimulateOledPreviewCheck.IsChecked == true;
        if (redetectDisplays || _displays.Count == 0)
        {
            _displays = PanelDetector.DetectAll(_workingConfig, simOled);
        }

        var cards = new List<MonitorCardViewModel>(_displays.Count);
        var signatureParts = new List<string>(_displays.Count);
        foreach (var d in _displays)
        {
            var profile = ShaderProfileBuilder.Build(_workingConfig, d);
            string ov = _workingConfig.MonitorOverrides.TryGetValue(d.MonitorKey, out var m)
                ? m.ToString()
                : "Auto";

            int dpiPct = (int)Math.Round(d.DpiScale * 100.0);
            string hdrLabel = d.HdrActive ? $"HDR ON (SDR {d.SdrWhiteNits:0} nits)" : "SDR";
            var vm = new MonitorCardViewModel
            {
                MonitorKey = d.MonitorKey,
                TitleLine = $"{d.FriendlyName}{(d.IsPrimary ? " [Primary]" : "")}",
                TelemetryLine = $"{d.PhysicalBounds.Width}x{d.PhysicalBounds.Height} ({dpiPct}% DPI) → {profile.EffectiveColumns} cols @ {profile.SymbolSizeDip:0.0}px · {d.RefreshRateHz:0.#} Hz · {hdrLabel}",
                ProtectionLine = $"{d.PanelTech} ({d.ClassificationSource}) → {profile.ProtectionMode} · Gain {profile.BrightnessGain:0.00}",
                OverrideMode = ov
            };
            cards.Add(vm);
            signatureParts.Add($"{vm.MonitorKey}:{vm.TelemetryLine}:{vm.ProtectionLine}:{vm.OverrideMode}");
        }

        string nextSignature = string.Join("|", signatureParts);
        if (!string.Equals(_lastCardSignature, nextSignature, StringComparison.Ordinal))
        {
            _lastCardSignature = nextSignature;
            bool prevSuppress = _suppressEvents;
            _suppressEvents = true;
            try
            {
                MonitorsItemsControl.ItemsSource = cards;
            }
            finally
            {
                _suppressEvents = prevSuppress;
            }
        }

        UpdateStatusLine();
    }

    private void UpdateStatusLine()
    {
        if (_displays.Count == 0)
        {
            return;
        }

        var p = ShaderProfileBuilder.Build(_workingConfig, _displays[0], rendererOverride: _previewRendererOverride);
        string warmupSuffix = (_assetsPreloaded ? " · Assets Preloaded" : "") +
                              (_poolWarmed ? " · Fast Test Ready" : "") +
                              (!string.IsNullOrWhiteSpace(_previewRendererOverride) ? $" · Preview Fallback: {_previewRendererOverride}" : "") +
                              (!string.IsNullOrWhiteSpace(_installNote) ? $" · {_installNote}" : "");
        string modeTag = _workingConfig.BehaviorMode == SaverBehaviorMode.Canonical ? "Canonical" : "Calm";
        PreviewStatusText.Text =
            $"Preview ({_displays[0].FriendlyName}): [{modeTag}] {p.ProtectionMode} · {p.EffectiveColumns} cols @ {p.SymbolSizeDip:0.0}px · " +
            $"{p.TargetFps:0.#} Hz · Res {p.ResolutionScale:0.00}x · Gain {p.BrightnessGain:0.00}{warmupSuffix}";
    }

    private RenderProfile? BuildPreviewProfile()
    {
        if (_displays.Count == 0)
        {
            return null;
        }

        var previewSize = new System.Drawing.Size(
            (int)Math.Max(200, PreviewWebView.ActualWidth),
            (int)Math.Max(140, PreviewWebView.ActualHeight));
        return ShaderProfileBuilder.Build(
            _workingConfig,
            _displays[0],
            EffectivePowerProfile.HighPerf,
            rendererOverride: _previewRendererOverride,
            previewDipSize: previewSize,
            preload: _enablePreload);
    }

    private void SchedulePreviewRefresh(bool redetectDisplays = false, bool immediate = false)
    {
        RefreshMonitorCards(redetectDisplays);

        var profile = BuildPreviewProfile();
        if (profile is null)
        {
            return;
        }

        if (_previewReady && PreviewWebView.CoreWebView2 is not null && _previewLoaded)
        {
            var core = PreviewWebView.CoreWebView2;
            bool sameRegl = string.Equals(_lastRenderer, "regl", StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(profile.Renderer, "regl", StringComparison.OrdinalIgnoreCase);

            if (sameRegl && string.Equals(_lastPipelineKey, profile.PipelineKey, StringComparison.Ordinal))
            {
                // Tier 1 (0 ms, no pipeline rebuild): uniform + protection + live palette
                _previewDebounceTimer.Stop();
                bool colorChanged = !string.Equals(_lastColorKey, profile.ColorKey, StringComparison.Ordinal);
                _lastColorKey = profile.ColorKey;
                _lastStructuralKey = profile.StructuralKey;

                string paletteCall = colorChanged
                    ? $"if (window.__mcUpdatePaletteFromQuery) window.__mcUpdatePaletteFromQuery({JsonSerializer.Serialize(profile.QueryString)}); "
                    : "";
                string script =
                    paletteCall +
                    $"if (window.__mcUpdateLive) window.__mcUpdateLive({profile.LiveUniformsJson}); " +
                    $"if (window.__mcUpdateProtection) window.__mcUpdateProtection({profile.LiveProtectionJson});";
                _ = core.ExecuteScriptAsync(script);
                return;
            }

            if (sameRegl)
            {
                // Tier 2 (~15-40 ms, in-place WebGL hot-swap without page reload)
                _previewDebounceTimer.Stop();
                if (immediate)
                {
                    _ = HotSwapPreviewAsync(profile);
                }
                else
                {
                    _previewDebounceTimer.Start();
                }
                return;
            }
        }

        // Tier 3 (renderer swap or initial load)
        _previewDebounceTimer.Stop();
        if (immediate)
        {
            NavigatePreview();
        }
        else
        {
            _previewDebounceTimer.Start();
        }
    }

    private async Task HotSwapPreviewAsync(RenderProfile profile)
    {
        if (_isClosed || !_previewReady || PreviewWebView.CoreWebView2 is null || !_previewLoaded)
        {
            NavigatePreview();
            return;
        }

        if (_hotSwapInFlight)
        {
            _previewDebounceTimer.Stop();
            _previewDebounceTimer.Start();
            return;
        }

        _hotSwapInFlight = true;
        long startNavGen = Volatile.Read(ref _previewNavGeneration);
        try
        {
            var core = PreviewWebView.CoreWebView2;
            string queryJson = JsonSerializer.Serialize(profile.QueryString);
            string startRes = await core.ExecuteScriptAsync(
                $"window.__mcBeginHotSwap ? window.__mcBeginHotSwap({queryJson}) : 0");
            if (_isClosed || Volatile.Read(ref _previewNavGeneration) != startNavGen)
            {
                return;
            }
            if (!int.TryParse(startRes.Trim(), out int expectedId) || expectedId <= 0)
            {
                NavigatePreview();
                return;
            }

            bool swapDone = false;
            for (int attempt = 0; attempt < 250; attempt++)
            {
                if (_isClosed || Volatile.Read(ref _previewNavGeneration) != startNavGen || PreviewWebView.CoreWebView2 != core)
                {
                    return;
                }
                string doneRes = await core.ExecuteScriptAsync("window.__mcHotSwapDoneId ?? 0");
                if (int.TryParse(doneRes.Trim(), out int doneId) && doneId >= expectedId)
                {
                    swapDone = true;
                    break;
                }
                await Task.Delay(8);
            }

            if (_isClosed || Volatile.Read(ref _previewNavGeneration) != startNavGen)
            {
                return;
            }

            if (!swapDone)
            {
                NavigatePreview();
                return;
            }

            var latest = BuildPreviewProfile() ?? profile;
            _lastRenderer = profile.Renderer;
            _lastPipelineKey = profile.PipelineKey;
            _lastColorKey = latest.ColorKey;
            _lastStructuralKey = latest.StructuralKey;

            string syncScript =
                $"if (window.__mcUpdatePaletteFromQuery) window.__mcUpdatePaletteFromQuery({JsonSerializer.Serialize(latest.QueryString)}); " +
                $"if (window.__mcUpdateLive) window.__mcUpdateLive({latest.LiveUniformsJson}); " +
                $"if (window.__mcUpdateProtection) window.__mcUpdateProtection({latest.LiveProtectionJson});";
            await core.ExecuteScriptAsync(syncScript);

            if (!_isClosed &&
                Volatile.Read(ref _previewNavGeneration) == startNavGen &&
                !string.Equals(latest.PipelineKey, profile.PipelineKey, StringComparison.Ordinal))
            {
                _previewDebounceTimer.Stop();
                _previewDebounceTimer.Start();
            }
        }
        catch
        {
            if (!_isClosed)
            {
                NavigatePreview();
            }
        }
        finally
        {
            _hotSwapInFlight = false;
        }
    }

    private void NavigatePreview() => _ = NavigatePreviewAsync();

    private async Task NavigatePreviewAsync()
    {
        var profile = BuildPreviewProfile();
        if (_isClosed || profile is null || !_previewReady || string.IsNullOrEmpty(_engineDir))
        {
            return;
        }

        CoreWebView2? core;
        try { core = PreviewWebView.CoreWebView2; }
        catch { return; }
        if (core is null)
        {
            return;
        }

        long gen = Interlocked.Increment(ref _previewNavGeneration);
        try
        {
            _previewLoaded = false;
            _lastRenderer = profile.Renderer;
            _lastPipelineKey = profile.PipelineKey;
            _lastColorKey = profile.ColorKey;
            _lastStructuralKey = profile.StructuralKey;

            if (!string.IsNullOrEmpty(_protectionScriptId))
            {
                core.RemoveScriptToExecuteOnDocumentCreated(_protectionScriptId);
                _protectionScriptId = null;
            }

            string scriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(
                ShaderProfileBuilder.BuildProtectionScript(profile, hideCursor: false));

            if (_isClosed || Volatile.Read(ref _previewNavGeneration) != gen || PreviewWebView.CoreWebView2 != core)
            {
                try { core.RemoveScriptToExecuteOnDocumentCreated(scriptId); } catch { }
                return;
            }

            _protectionScriptId = scriptId;
            core.Navigate(profile.EngineUrl);
        }
        catch { }
    }

    private void BehaviorMode_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _suppressEvents || _isClosed)
        {
            return;
        }

        var nextMode = ReferenceEquals(sender, CanonicalModeRadio)
            ? SaverBehaviorMode.Canonical
            : SaverBehaviorMode.Calm;
        if (_workingConfig.BehaviorMode == nextMode)
        {
            return;
        }

        _previewRecoveryTimestampsMs.Clear();
        _workingConfig.BehaviorMode = nextMode;
        _workingConfig.ApplyPresetDefaults(_workingConfig.Preset);
        SyncControlsFromConfig();
        SyncPreviewAuditionState();
        SchedulePreviewRefresh(immediate: true);
        InvalidateAndRewarmTestPool();
    }

    private void PresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _suppressEvents || _isClosed)
        {
            return;
        }

        if (PresetCombo.SelectedValue is string preset)
        {
            _previewRecoveryTimestampsMs.Clear();
            _workingConfig.ApplyPresetDefaults(preset);
            SyncControlsFromConfig();
            SyncPreviewAuditionState();
            SchedulePreviewRefresh(immediate: true);
        }
    }

    private void OnAnyControlChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _suppressEvents || _isClosed)
        {
            return;
        }

        if (ReferenceEquals(sender, RendererCombo))
        {
            _previewWebGpuFallbackAttempted = false;
            _previewRendererOverride = null;
            _previewRecoveryTimestampsMs.Clear();
        }

        SyncConfigFromControls();
        UpdateValueLabels();
        bool simOledChanged = ReferenceEquals(sender, SimulateOledPreviewCheck);
        SchedulePreviewRefresh(redetectDisplays: simOledChanged, immediate: simOledChanged);
        if (simOledChanged)
        {
            InvalidateAndRewarmTestPool();
        }
    }

    private void OnSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || _suppressEvents || _isClosed)
        {
            return;
        }

        SyncConfigFromControls();
        UpdateValueLabels();
        SchedulePreviewRefresh();
    }

    private void MonitorOverride_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _suppressEvents || _isClosed)
        {
            return;
        }

        if (sender is System.Windows.Controls.ComboBox combo &&
            combo.Tag is string key &&
            combo.SelectedValue is string val &&
            Enum.TryParse<MonitorPanelOverride>(val, out var mode))
        {
            var existing = _workingConfig.MonitorOverrides.TryGetValue(key, out var cur)
                ? cur
                : MonitorPanelOverride.Auto;
            if (existing == mode)
            {
                return;
            }

            if (mode == MonitorPanelOverride.Auto)
            {
                _workingConfig.MonitorOverrides.Remove(key);
            }
            else
            {
                _workingConfig.MonitorOverrides[key] = mode;
            }
            SchedulePreviewRefresh(redetectDisplays: true, immediate: true);
            InvalidateAndRewarmTestPool();
        }
    }

    private void ColorSwatchPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string tag)
        {
            string[] parts = tag.Split(',');
            if (parts.Length == 2 &&
                double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double hue) &&
                double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double sat))
            {
                _suppressEvents = true;
                CustomColorCheck.IsChecked = true;
                HueSlider.Value = hue;
                SaturationSlider.Value = sat;
                _suppressEvents = false;

                SyncConfigFromControls();
                UpdateValueLabels();
                SchedulePreviewRefresh(immediate: true);
            }
        }
    }

    private async void TestFullscreen_Click(object sender, RoutedEventArgs e)
    {
        if (_testingFullscreen || _isClosed)
        {
            return;
        }

        if (string.IsNullOrEmpty(_engineDir))
        {
            try { _engineDir = EngineExtractor.EnsureExtracted(); }
            catch { return; }
        }

        using var activeLease = ScreensaverRunner.TryAcquireActiveSaverMutex();
        if (activeLease is null)
        {
            return;
        }

        bool wasAutoRotating = _demoRotateTimer.IsEnabled;
        _demoRotateTimer.Stop();
        _testingFullscreen = true;
        if (_surfaceMode == ConfigSurfaceMode.ManualStudio)
        {
            SyncConfigFromControls();
        }
        // Test with an in-memory snapshot; Cancel must still discard unsaved changes.
        var testConfig = _workingConfig.Clone();

        bool simOled = SimulateOledPreviewCheck.IsChecked == true;
        var displays = PanelDetector.DetectAll(testConfig, simOled);
        if (displays.Count == 0)
        {
            _testingFullscreen = false;
            if (wasAutoRotating && _surfaceMode == ConfigSurfaceMode.InteractiveWizard)
            {
                _demoRotateTimer.Start();
            }
            return;
        }

        // Pause the embedded preview WebGL loop and mute preview audition during fullscreen test
        _auditionByoaPlayer.Stop();
        if (_previewReady && PreviewWebView.CoreWebView2 is not null && _previewLoaded)
        {
            try
            {
                PreviewWebView.CoreWebView2.IsMuted = true;
                _ = PreviewWebView.CoreWebView2.ExecuteScriptAsync(
                    "if (window.__mcSetPaused) window.__mcSetPaused(true); if (window.__mcSetAudioPaused) window.__mcSetAudioPaused(true);");
            }
            catch { }
        }

        Hide();
        try
        {
            if (_testPool is not null && _testPool.CanServe(testConfig, displays))
            {
                await ScreensaverRunner.RunWarmPoolInProcessAsync(testConfig, displays, _testPool);
            }
            else
            {
                await ScreensaverRunner.RunInProcessAsync(testConfig, _engineDir, displays);
            }
        }
        catch
        {
            // Never let a failed test session crash the settings window.
        }
        finally
        {
            _testingFullscreen = false;
            if (!_isClosed && IsLoaded)
            {
                Show();
                Activate();
                if (_enablePreload && _testPool is not null)
                {
                    if (_pendingPoolRewarm || !_testPool.IsWarmed)
                    {
                        _pendingPoolRewarm = false;
                        RefreshMonitorCards(redetectDisplays: true);
                        InvalidateAndRewarmTestPool();
                    }
                    else
                    {
                        _poolWarmed = _testPool.IsWarmed;
                        UpdateStatusLine();
                    }
                }
                if (_previewReady && PreviewWebView.CoreWebView2 is not null && _previewLoaded)
                {
                    try
                    {
                        _ = PreviewWebView.CoreWebView2.ExecuteScriptAsync("if (window.__mcSetPaused) window.__mcSetPaused(false);");
                        SyncPreviewAuditionState();
                    }
                    catch { NavigatePreview(); }
                }
                else
                {
                    NavigatePreview();
                }
                if (wasAutoRotating && _surfaceMode == ConfigSurfaceMode.InteractiveWizard)
                {
                    _demoRotateTimer.Start();
                }
            }
        }
    }

    private void CreditsButton_Click(object sender, RoutedEventArgs e)
    {
        var credits = new CreditsWindow { Owner = this };
        credits.ShowDialog();
    }

    private void UpdateInstallButtonState()
    {
        InstallScreensaverButton.Content = ScreensaverInstaller.IsInstalledForCurrentUser()
            ? "Active Screensaver ✓"
            : "Set as Screensaver";
    }

    private void InstallScreensaver_Click(object sender, RoutedEventArgs e)
    {
        SyncConfigFromControls();
        if (!TrySaveConfig())
        {
            return;
        }

        var result = ScreensaverInstaller.InstallCurrentUser();
        _installNote = result.Success ? "Registered in Windows Screen Saver Settings" : result.Message;
        UpdateInstallButtonState();
        UpdateStatusLine();
    }

    private void ResetDefaults_Click(object sender, RoutedEventArgs e)
    {
        var fresh = new SaverConfig();
        CopyConfigValues(fresh, _workingConfig, preserveFirstRun: true);
        _auditionPreviewAudio = false;
        _manualPresetCategoryFilter = "All";

        _previewWebGpuFallbackAttempted = false;
        _previewRendererOverride = null;
        _previewRecoveryTimestampsMs.Clear();

        SyncControlsFromConfig();
        SyncPreviewAuditionState();
        SchedulePreviewRefresh(redetectDisplays: true, immediate: true);
        InvalidateAndRewarmTestPool();
    }

    internal void ApplyManualPresetEraFilter(string filter, bool jumpToFirstIfFilteredOut)
    {
        _manualPresetCategoryFilter = string.IsNullOrWhiteSpace(filter) ? "All" : filter;
        var allowedIds = DemoWizardCatalog.GetPresetsForFilter(_manualPresetCategoryFilter)
            .Select(p => p.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (jumpToFirstIfFilteredOut &&
            allowedIds.Count > 0 &&
            !allowedIds.Contains(_workingConfig.Preset))
        {
            string firstId = DemoWizardCatalog.GetPresetsForFilter(_manualPresetCategoryFilter)[0].Id;
            _previewRecoveryTimestampsMs.Clear();
            _workingConfig.ApplyPresetDefaults(firstId);
        }

        SyncControlsFromConfig();
        if (jumpToFirstIfFilteredOut)
        {
            SyncPreviewAuditionState();
            SchedulePreviewRefresh(immediate: true);
        }
    }

    private void UpdateManualPresetEraFilterVisuals()
    {
        var allowedIds = DemoWizardCatalog.GetPresetsForFilter(_manualPresetCategoryFilter)
            .Select(p => p.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (object itemObj in PresetCombo.Items)
        {
            if (itemObj is ComboBoxItem cbi && cbi.Tag is string tag)
            {
                bool keepVisible = allowedIds.Count == 0 ||
                                   allowedIds.Contains(tag) ||
                                   string.Equals(tag, _workingConfig.Preset, StringComparison.OrdinalIgnoreCase);
                cbi.Visibility = keepVisible ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        Style activeBtnStyle = (Style)FindResource("AccentOutlineButton");
        Style normalBtnStyle = (Style)FindResource("DarkButton");
        ManualFilterAll.Style = _manualPresetCategoryFilter == "All" ? activeBtnStyle : normalBtnStyle;
        ManualFilterFilms.Style = _manualPresetCategoryFilter == "Films" ? activeBtnStyle : normalBtnStyle;
        ManualFilterAnimatrix.Style = _manualPresetCategoryFilter == "Animatrix" ? activeBtnStyle : normalBtnStyle;
        ManualFilter3D.Style = _manualPresetCategoryFilter == "3D" ? activeBtnStyle : normalBtnStyle;
        ManualFilterVariants.Style = _manualPresetCategoryFilter == "Variants" ? activeBtnStyle : normalBtnStyle;
    }

    private void ManualPresetFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string filter)
        {
            ApplyManualPresetEraFilter(filter, jumpToFirstIfFilteredOut: true);
        }
    }

    internal bool TryApplyImportedProfileJson(string json, out string errorMessage)
    {
        if (!SaverConfig.TryImportPortableProfileJson(json, _workingConfig, out var imported, out errorMessage))
        {
            return false;
        }

        CopyConfigValues(imported, _workingConfig, preserveFirstRun: true);
        _manualPresetCategoryFilter = "All";
        _wizardState = DemoWizardState.FromConfig(_workingConfig);
        _previewWebGpuFallbackAttempted = false;
        _previewRendererOverride = null;
        _previewRecoveryTimestampsMs.Clear();

        if (_surfaceMode == ConfigSurfaceMode.InteractiveWizard)
        {
            ApplyWizardStateAndRefreshUi(redetectDisplays: true, immediatePreview: true);
        }
        else
        {
            SyncControlsFromConfig();
            SyncPreviewAuditionState();
            SchedulePreviewRefresh(redetectDisplays: true, immediate: true);
            InvalidateAndRewarmTestPool();
        }
        _installNote = $"Imported profile ({_workingConfig.Preset} · {_workingConfig.BehaviorMode})";
        UpdateStatusLine();
        return true;
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        if (CheckUpdatesButton is null)
        {
            return;
        }

        CheckUpdatesButton.IsEnabled = false;
        CheckUpdatesButton.Content = "Checking...";
        _installNote = "Checking GitHub Releases...";
        UpdateStatusLine();

        try
        {
            var result = await AppUpdater.CheckForUpdateAsync();
            if (!string.IsNullOrWhiteSpace(result.ErrorMessage))
            {
                _installNote = result.ErrorMessage;
                UpdateStatusLine();
                System.Windows.MessageBox.Show(
                    this,
                    result.ErrorMessage,
                    "MatrixCalmonical — Check for Updates",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            if (!result.IsUpdateAvailable || result.Release is null)
            {
                _installNote = $"Up to date (v{result.CurrentVersion})";
                UpdateStatusLine();
                System.Windows.MessageBox.Show(
                    this,
                    $"MatrixCalmonical v{result.CurrentVersion} is already the latest release.",
                    "MatrixCalmonical — Up to Date",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            double sizeMb = result.Release.AssetSizeBytes > 0
                ? result.Release.AssetSizeBytes / (1024.0 * 1024.0)
                : 0.0;
            string sizeNote = sizeMb > 0 ? $" ({sizeMb:F1} MB)" : "";
            var confirm = System.Windows.MessageBox.Show(
                this,
                $"A new version of MatrixCalmonical is available:\n\n" +
                $"  Installed:  v{result.CurrentVersion}\n" +
                $"  Latest:     {result.Release.TagName}\n" +
                $"  Package:    {result.Release.AssetName}{sizeNote}\n\n" +
                "Download, verify its SHA-256 checksum, and run the per-user installer now?",
                "MatrixCalmonical — Update Available",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes)
            {
                _installNote = $"Update available: {result.Release.TagName}";
                UpdateStatusLine();
                return;
            }

            CheckUpdatesButton.Content = "Downloading...";
            var progress = new Progress<double>(p =>
            {
                int pct = (int)Math.Round(p * 100.0);
                CheckUpdatesButton.Content = $"Downloading {pct}%";
                _installNote = $"Downloading {result.Release.AssetName} ({pct}%)...";
                UpdateStatusLine();
            });

            string stageDir = Path.Combine(Path.GetTempPath(), $"MatrixCalmonical-Update-{result.Release.Version}");
            string verifiedPath = await AppUpdater.DownloadAndVerifyAssetAsync(result.Release, stageDir, progress);
            _installNote = $"Verified {result.Release.TagName} SHA-256 · Launching installer...";
            UpdateStatusLine();

            if (AppUpdater.LaunchWindowsUpgradeDetached(verifiedPath, passiveUi: true))
            {
                Close();
            }
        }
        catch (Exception ex)
        {
            _installNote = $"Update failed: {ex.Message}";
            UpdateStatusLine();
            System.Windows.MessageBox.Show(
                this,
                $"Could not complete update:\n\n{ex.Message}",
                "MatrixCalmonical — Update Error",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        finally
        {
            if (CheckUpdatesButton is not null)
            {
                CheckUpdatesButton.Content = "Check for Updates";
                CheckUpdatesButton.IsEnabled = true;
            }
        }
    }

    private void ExportProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_surfaceMode == ConfigSurfaceMode.ManualStudio)
        {
            SyncConfigFromControls();
        }

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export Portable MatrixCalmonical Profile (.json)",
            Filter = "MatrixCalmonical Profile (*.json)|*.json",
            DefaultExt = ".json",
            FileName = _workingConfig.BuildSuggestedProfileFileName()
        };

        if (dlg.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dlg.FileName))
        {
            try
            {
                string portableJson = _workingConfig.ExportPortableProfileJson();
                File.WriteAllText(dlg.FileName, portableJson, System.Text.Encoding.UTF8);
                _installNote = $"Exported portable profile: {Path.GetFileName(dlg.FileName)}";
                UpdateStatusLine();
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(
                    this,
                    $"Could not write profile to '{dlg.FileName}':\n\n{ex.Message}",
                    "MatrixCalmonical — Export Profile",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
    }

    private void ImportProfile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Import Portable MatrixCalmonical Profile (.json)",
            Filter = "MatrixCalmonical Profile (*.json)|*.json|All Files (*.*)|*.*"
        };

        if (dlg.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dlg.FileName))
        {
            try
            {
                string rawJson = File.ReadAllText(dlg.FileName, System.Text.Encoding.UTF8);
                if (!TryApplyImportedProfileJson(rawJson, out string err))
                {
                    System.Windows.MessageBox.Show(
                        this,
                        $"Could not import '{Path.GetFileName(dlg.FileName)}':\n\n{err}",
                        "MatrixCalmonical — Import Profile",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(
                    this,
                    $"Could not read '{dlg.FileName}':\n\n{ex.Message}",
                    "MatrixCalmonical — Import Profile",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
    }

    private void ConfigWindow_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        Key effectiveKey = e.Key == Key.System ? e.SystemKey : e.Key;
        if (HandleStudioShortcutKey(effectiveKey, Keyboard.Modifiers, Keyboard.FocusedElement))
        {
            e.Handled = true;
        }
    }

    internal bool HandleStudioShortcutKey(Key key, ModifierKeys modifiers, object? focusedElement)
    {
        if (_isClosed || _testingFullscreen)
        {
            return false;
        }

        bool ctrlOnly = (modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift)) == ModifierKeys.Control;
        if (ctrlOnly && key == Key.S)
        {
            if (_surfaceMode == ConfigSurfaceMode.InteractiveWizard)
            {
                DemoWizardCatalog.ApplyToConfig(_wizardState, _workingConfig, _displays);
                if (TrySaveConfig())
                {
                    Close();
                }
            }
            else
            {
                Save_Click(this, new RoutedEventArgs());
            }
            return true;
        }

        if ((modifiers == ModifierKeys.None && key == Key.F5) || (ctrlOnly && key == Key.T))
        {
            TestFullscreen_Click(this, new RoutedEventArgs());
            return true;
        }

        if (modifiers == ModifierKeys.None && key == Key.Escape)
        {
            if (IsAnyComboDropDownOpen(focusedElement as DependencyObject))
            {
                return false;
            }

            if (_surfaceMode == ConfigSurfaceMode.InteractiveWizard)
            {
                WizardCancelToManual_Click(this, new RoutedEventArgs());
                return true;
            }
            if (_surfaceMode == ConfigSurfaceMode.WelcomeChoice)
            {
                WelcomeGoManual_Click(this, new RoutedEventArgs());
                return true;
            }

            Close();
            return true;
        }

        if (modifiers == ModifierKeys.None &&
            _surfaceMode == ConfigSurfaceMode.InteractiveWizard &&
            _wizardState.CurrentStep != WizardStepId.Summary &&
            focusedElement is not System.Windows.Controls.TextBox and not System.Windows.Controls.ComboBox and not System.Windows.Controls.ComboBoxItem and not System.Windows.Controls.Slider)
        {
            if (key == Key.Left)
            {
                WizardPrevOption_Click(this, new RoutedEventArgs());
                return true;
            }
            if (key == Key.Right)
            {
                WizardNextOption_Click(this, new RoutedEventArgs());
                return true;
            }
        }

        return false;
    }

    private static bool IsAnyComboDropDownOpen(DependencyObject? focused)
    {
        var cur = focused;
        while (cur is not null)
        {
            if (cur is System.Windows.Controls.ComboBox cb && cb.IsDropDownOpen)
            {
                return true;
            }
            cur = cur is Visual || cur is System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(cur)
                : LogicalTreeHelper.GetParent(cur);
        }
        return false;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        SyncConfigFromControls();
        if (TrySaveConfig())
        {
            Close();
        }
    }

    // -------------------------------------------------------------------------
    // First-Launch Welcome Chooser & Interactive Auto-Rotating Demo Wizard
    // -------------------------------------------------------------------------

    internal void SwitchSurfaceMode(ConfigSurfaceMode mode)
    {
        _surfaceMode = mode;
        if (mode != ConfigSurfaceMode.InteractiveWizard)
        {
            _demoRotateTimer.Stop();
            DemoShowcaseBanner.Visibility = Visibility.Collapsed;
        }

        WelcomeChoicePanel.Visibility = mode == ConfigSurfaceMode.WelcomeChoice ? Visibility.Visible : Visibility.Collapsed;
        InteractiveWizardPanel.Visibility = mode == ConfigSurfaceMode.InteractiveWizard ? Visibility.Visible : Visibility.Collapsed;
        ManualSettingsScrollViewer.Visibility = mode == ConfigSurfaceMode.ManualStudio ? Visibility.Visible : Visibility.Collapsed;
        ManualFooterBar.Visibility = mode == ConfigSurfaceMode.ManualStudio ? Visibility.Visible : Visibility.Collapsed;
        LeftPreviewColumn.Width = new GridLength(mode == ConfigSurfaceMode.ManualStudio ? 430 : 450);
    }

    private void PersistFirstRunDismissedBestEffort()
    {
        _workingConfig.FirstRunCompleted = true;
        try
        {
            string path = SaverConfig.ConfigFilePath;
            var diskCfg = System.IO.File.Exists(path) ? SaverConfig.LoadFromPath(path) : new SaverConfig();
            diskCfg.FirstRunCompleted = true;
            diskCfg.SaveToPath(path);
        }
        catch { }
    }

    private void WelcomeStartWizard_Click(object sender, RoutedEventArgs e)
    {
        EnterWizardMode(startAutoRotate: true);
    }

    private void WelcomeUseDefaults_Click(object sender, RoutedEventArgs e)
    {
        ApplyFullFactoryDefaultsAndSave();
    }

    private void WelcomeGoManual_Click(object sender, RoutedEventArgs e)
    {
        PersistFirstRunDismissedBestEffort();
        SwitchSurfaceMode(ConfigSurfaceMode.ManualStudio);
    }

    private void LaunchWizardButton_Click(object sender, RoutedEventArgs e)
    {
        if (_surfaceMode == ConfigSurfaceMode.ManualStudio)
        {
            SyncConfigFromControls();
        }
        EnterWizardMode(startAutoRotate: true);
    }

    internal void EnterWizardMode(bool startAutoRotate = true)
    {
        _preWizardSnapshot = _workingConfig.Clone();
        _preWizardSimOled = SimulateOledPreviewCheck.IsChecked == true;
        _wizardState = DemoWizardState.FromConfig(_workingConfig);
        _wizardStepLocked.Clear();
        _wizardAutoRotateMasterEnabled = startAutoRotate;
        _wizardAutoRotatePausedOnStep = !startAutoRotate;
        _demoRotationElapsedMs = 0;

        WizardRegisterScreensaverCheck.IsChecked = !ScreensaverInstaller.IsInstalledForCurrentUser();
        SwitchSurfaceMode(ConfigSurfaceMode.InteractiveWizard);
        ApplyWizardStateAndRefreshUi(redetectDisplays: false, immediatePreview: true);
        SyncAutoRotateTimerState();
    }

    private void ApplyFullFactoryDefaultsAndSave()
    {
        _demoRotateTimer.Stop();
        var fresh = new SaverConfig { FirstRunCompleted = true };
        CopyConfigValues(fresh, _workingConfig, preserveFirstRun: false);
        _workingConfig.FirstRunCompleted = true;
        _auditionPreviewAudio = false;

        _suppressEvents = true;
        SimulateOledPreviewCheck.IsChecked = false;
        _suppressEvents = false;

        TrySaveConfig();
        _installNote = "Applied recommended Calm Ambient defaults";
        SwitchSurfaceMode(ConfigSurfaceMode.ManualStudio);
        SyncControlsFromConfig();
        SyncPreviewAuditionState();
        SchedulePreviewRefresh(redetectDisplays: true, immediate: true);
        InvalidateAndRewarmTestPool();
    }

    private void WizardUseDefaults_Click(object sender, RoutedEventArgs e)
    {
        ApplyFullFactoryDefaultsAndSave();
    }

    private void WizardCancelToManual_Click(object sender, RoutedEventArgs e)
    {
        _demoRotateTimer.Stop();
        if (_preWizardSnapshot is not null)
        {
            CopyConfigValues(_preWizardSnapshot, _workingConfig, preserveFirstRun: true);

            _suppressEvents = true;
            SimulateOledPreviewCheck.IsChecked = _preWizardSimOled;
            _suppressEvents = false;
        }

        PersistFirstRunDismissedBestEffort();
        SwitchSurfaceMode(ConfigSurfaceMode.ManualStudio);
        SyncControlsFromConfig();
        SyncPreviewAuditionState();
        SchedulePreviewRefresh(redetectDisplays: true, immediate: true);
        InvalidateAndRewarmTestPool();
    }

    private void WizardOpenManualKeepChoices_Click(object sender, RoutedEventArgs e)
    {
        _demoRotateTimer.Stop();
        PersistFirstRunDismissedBestEffort();
        SwitchSurfaceMode(ConfigSurfaceMode.ManualStudio);
        SyncControlsFromConfig();
        SchedulePreviewRefresh(redetectDisplays: true, immediate: true);
        InvalidateAndRewarmTestPool();
    }

    private void WizardFinish_Click(object sender, RoutedEventArgs e)
    {
        _demoRotateTimer.Stop();
        DemoWizardCatalog.ApplyToConfig(_wizardState, _workingConfig, _displays);
        if (!TrySaveConfig())
        {
            return;
        }

        if (WizardRegisterScreensaverCheck.IsChecked == true)
        {
            ScreensaverInstaller.InstallCurrentUser();
        }
        Close();
    }

    private void DemoRotateTimer_Tick(object? sender, EventArgs e)
    {
        if (_isClosed ||
            _testingFullscreen ||
            _surfaceMode != ConfigSurfaceMode.InteractiveWizard ||
            _wizardState.CurrentStep == WizardStepId.Summary)
        {
            _demoRotateTimer.Stop();
            return;
        }

        _demoRotationElapsedMs += DemoRotationTickMs;
        double pct = Math.Clamp((_demoRotationElapsedMs * 100.0) / DemoRotationIntervalMs, 0.0, 100.0);
        DemoCountdownBar.Value = pct;

        if (_demoRotationElapsedMs >= DemoRotationIntervalMs)
        {
            _demoRotationElapsedMs = 0;
            DemoCountdownBar.Value = 0;
            DemoWizardCatalog.StepRotation(_wizardState, +1);
            ApplyWizardStateAndRefreshUi(
                redetectDisplays: _wizardState.CurrentStep == WizardStepId.OledAndPower,
                immediatePreview: true);
        }
    }

    private void SyncAutoRotateTimerState()
    {
        bool canRotate = _surfaceMode == ConfigSurfaceMode.InteractiveWizard &&
                         _wizardState.CurrentStep != WizardStepId.Summary;
        bool shouldRun = canRotate && _wizardAutoRotateMasterEnabled && !_wizardAutoRotatePausedOnStep;

        if (shouldRun)
        {
            DemoCountdownBar.Value = Math.Clamp((_demoRotationElapsedMs * 100.0) / DemoRotationIntervalMs, 0.0, 100.0);
            if (!_demoRotateTimer.IsEnabled)
            {
                _demoRotateTimer.Start();
            }
            WizardAutoRotateButton.Content = "⟳ Auto-Rotate Demo: ON";
            WizardAutoRotateHintText.Text = "Cycling options live every 3.6s — click any card below to lock it in.";
            DemoShowcaseBadgeText.Text = "⟳ LIVE DEMO ROTATION";
            DemoShowcaseStepHintText.Text = "Auto-cycling (3.6s)";
        }
        else
        {
            _demoRotateTimer.Stop();
            DemoCountdownBar.Value = canRotate ? 100.0 : 0.0;
            WizardAutoRotateButton.Content = _wizardAutoRotateMasterEnabled
                ? "▶ Resume Auto-Rotate"
                : "⟳ Auto-Rotate Demo: OFF";
            WizardAutoRotateHintText.Text = _wizardStepLocked.Contains(_wizardState.CurrentStep)
                ? "Locked on your selection — click Next Step → or ▶ Resume Auto-Rotate."
                : "Auto-rotation paused — click cards freely or ▶ Resume Auto-Rotate.";
            DemoShowcaseBadgeText.Text = "✦ SELECTED PREVIEW";
            DemoShowcaseStepHintText.Text = _wizardState.CurrentStep == WizardStepId.Summary ? "Final Review" : "Locked";
        }
    }

    private void WizardAutoRotateToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_wizardAutoRotateMasterEnabled && !_wizardAutoRotatePausedOnStep)
        {
            _wizardAutoRotateMasterEnabled = false;
            _wizardAutoRotatePausedOnStep = true;
        }
        else
        {
            _wizardAutoRotateMasterEnabled = true;
            _wizardAutoRotatePausedOnStep = false;
            _wizardStepLocked.Remove(_wizardState.CurrentStep);
            _demoRotationElapsedMs = 0;
        }
        SyncAutoRotateTimerState();
    }

    private void WizardPrevOption_Click(object sender, RoutedEventArgs e)
    {
        _wizardAutoRotatePausedOnStep = true;
        _wizardStepLocked.Add(_wizardState.CurrentStep);
        _demoRotationElapsedMs = 0;
        DemoWizardCatalog.StepRotation(_wizardState, -1);
        ApplyWizardStateAndRefreshUi(
            redetectDisplays: _wizardState.CurrentStep == WizardStepId.OledAndPower,
            immediatePreview: true);
        SyncAutoRotateTimerState();
    }

    private void WizardNextOption_Click(object sender, RoutedEventArgs e)
    {
        _wizardAutoRotatePausedOnStep = true;
        _wizardStepLocked.Add(_wizardState.CurrentStep);
        _demoRotationElapsedMs = 0;
        DemoWizardCatalog.StepRotation(_wizardState, +1);
        ApplyWizardStateAndRefreshUi(
            redetectDisplays: _wizardState.CurrentStep == WizardStepId.OledAndPower,
            immediatePreview: true);
        SyncAutoRotateTimerState();
    }

    private void WizardChoiceCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string id)
        {
            DemoWizardCatalog.SelectCard(_wizardState, id);
            _wizardStepLocked.Add(_wizardState.CurrentStep);
            _wizardAutoRotatePausedOnStep = true;
            _demoRotationElapsedMs = 0;
            ApplyWizardStateAndRefreshUi(
                redetectDisplays: _wizardState.CurrentStep == WizardStepId.OledAndPower,
                immediatePreview: true);
            SyncAutoRotateTimerState();
        }
    }

    private void WizardStepTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn &&
            btn.Tag is string raw &&
            int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int stepIdx) &&
            stepIdx is >= 0 and < DemoWizardCatalog.TotalSteps)
        {
            NavigateToWizardStep((WizardStepId)stepIdx);
        }
    }

    private void WizardPrevStep_Click(object sender, RoutedEventArgs e)
    {
        int prev = Math.Max(0, (int)_wizardState.CurrentStep - 1);
        NavigateToWizardStep((WizardStepId)prev);
    }

    private void WizardNextStep_Click(object sender, RoutedEventArgs e)
    {
        int next = Math.Min(DemoWizardCatalog.TotalSteps - 1, (int)_wizardState.CurrentStep + 1);
        NavigateToWizardStep((WizardStepId)next);
    }

    internal void EnterWizardStepForVerification(WizardStepId nextStep) => NavigateToWizardStep(nextStep);

    private void NavigateToWizardStep(WizardStepId nextStep)
    {
        _wizardState.CurrentStep = nextStep;
        _demoRotationElapsedMs = 0;
        _wizardAutoRotatePausedOnStep = !_wizardAutoRotateMasterEnabled ||
                                        nextStep == WizardStepId.Summary ||
                                        _wizardStepLocked.Contains(nextStep);
        ApplyWizardStateAndRefreshUi(redetectDisplays: false, immediatePreview: false);
        SyncAutoRotateTimerState();
    }

    private void WizardPresetFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string filter)
        {
            _wizardState.PresetCategoryFilter = filter;
            var filtered = DemoWizardCatalog.GetPresetsForFilter(filter);
            if (filtered.Count > 0 && !filtered.Any(c => c.Id == _wizardState.PresetId))
            {
                _wizardState.PresetId = filtered[0].Id;
            }
            _demoRotationElapsedMs = 0;
            ApplyWizardStateAndRefreshUi(redetectDisplays: false, immediatePreview: true);
            SyncAutoRotateTimerState();
        }
    }

    private void WizardTypographyExtra_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _suppressEvents || _isClosed || _surfaceMode != ConfigSurfaceMode.InteractiveWizard)
        {
            return;
        }

        if (WizardFontCombo.SelectedValue is string f)
        {
            _wizardState.FontOverride = f;
        }
        _wizardState.MirrorGlyphsOverride = WizardMirrorCheck.IsChecked == true;
        _wizardAutoRotatePausedOnStep = true;
        ApplyWizardStateAndRefreshUi(redetectDisplays: false, immediatePreview: true);
        SyncAutoRotateTimerState();
    }

    private void WizardSleepPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn &&
            btn.Tag is string raw &&
            int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int mins))
        {
            _wizardState.BlankMinutes = mins;
            ApplyWizardStateAndRefreshUi(redetectDisplays: false, immediatePreview: false);
        }
    }

    private void WizardAudioExtra_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _suppressEvents || _isClosed || _surfaceMode != ConfigSurfaceMode.InteractiveWizard)
        {
            return;
        }

        _wizardState.AudioReactiveRain = WizardBeatSyncCheck.IsChecked == true;
        _wizardState.ShowNowPlayingHud = WizardNowPlayingHudCheck.IsChecked == true;
        _wizardAutoRotatePausedOnStep = true;
        ApplyWizardStateAndRefreshUi(redetectDisplays: false, immediatePreview: false);
        SyncAutoRotateTimerState();
    }

    private void ApplyWizardStateAndRefreshUi(bool redetectDisplays, bool immediatePreview)
    {
        bool simOled = DemoWizardCatalog.ApplyToConfig(_wizardState, _workingConfig, _displays);

        bool prevSuppress = _suppressEvents;
        _suppressEvents = true;
        try
        {
            bool simChanged = (SimulateOledPreviewCheck.IsChecked == true) != simOled;
            SimulateOledPreviewCheck.IsChecked = simOled;
            redetectDisplays |= simChanged;

            WizardFontCombo.SelectedValue = _wizardState.FontOverride;
            WizardMirrorCheck.IsChecked = _workingConfig.GlyphFlip;
            WizardBeatSyncCheck.IsChecked = _wizardState.AudioReactiveRain;
            WizardNowPlayingHudCheck.IsChecked = _wizardState.ShowNowPlayingHud;
        }
        finally
        {
            _suppressEvents = prevSuppress;
        }

        SyncControlsFromConfig();
        var resolvedWizardMusic = OfficialSoundtrackCatalog.ResolveForMode(_workingConfig);
        string wizPresetName = DemoWizardCatalog.PresetOptions.FirstOrDefault(p => p.Id == _wizardState.PresetId)?.Title ?? _workingConfig.Preset;
        string folderStatus = _cachedLibrarySnapshot.Tracks.Count > 0
            ? $" · Indexed Library: {_cachedLibrarySnapshot.Tracks.Count} tracks ({_cachedLibrarySnapshot.Albums.Count} albums)"
            : (!string.IsNullOrWhiteSpace(_workingConfig.LocalAudioPath) ? $" · Folder: {_workingConfig.LocalAudioPath}" : "");
        WizardMatchedSoundtrackText.Text =
            $"Mode Profile for {wizPresetName}: {resolvedWizardMusic.OfficialEntry.Title} · Built-In CC0: {resolvedWizardMusic.EffectiveCc0Stem.DisplayName}{folderStatus}";
        WizardBrowseMusicFolderButton.Visibility = _wizardState.AudioChoiceId == "local_library"
            ? Visibility.Visible
            : Visibility.Collapsed;

        var (stepNum, title, subtitle) = DemoWizardCatalog.GetStepHeader(_wizardState.CurrentStep);
        WizardStepBadgeText.Text = stepNum;
        WizardStepTitleText.Text = title;
        WizardStepSubtitleText.Text = subtitle;

        bool isSummary = _wizardState.CurrentStep == WizardStepId.Summary;
        WizardAutoRotateBar.Visibility = isSummary ? Visibility.Collapsed : Visibility.Visible;
        WizardCardsItemsControl.Visibility = isSummary ? Visibility.Collapsed : Visibility.Visible;
        WizardPresetFilterPanel.Visibility = _wizardState.CurrentStep == WizardStepId.PresetWorld ? Visibility.Visible : Visibility.Collapsed;
        WizardTypographyExtrasPanel.Visibility = _wizardState.CurrentStep == WizardStepId.ColorAndGlyphs ? Visibility.Visible : Visibility.Collapsed;
        WizardSleepExtrasPanel.Visibility = _wizardState.CurrentStep == WizardStepId.OledAndPower ? Visibility.Visible : Visibility.Collapsed;
        WizardAudioExtrasPanel.Visibility = _wizardState.CurrentStep == WizardStepId.AudioAndSoundtrack ? Visibility.Visible : Visibility.Collapsed;
        WizardSummaryPanel.Visibility = isSummary ? Visibility.Visible : Visibility.Collapsed;

        WizardPrevStepButton.IsEnabled = _wizardState.CurrentStep != WizardStepId.Pacing;
        WizardNextStepButton.Visibility = isSummary ? Visibility.Collapsed : Visibility.Visible;
        WizardFinishButton.Visibility = isSummary ? Visibility.Visible : Visibility.Collapsed;

        Style activeBtnStyle = (Style)FindResource("AccentOutlineButton");
        Style normalBtnStyle = (Style)FindResource("DarkButton");

        System.Windows.Controls.Button[] stepTabs = [WizTab0, WizTab1, WizTab2, WizTab3, WizTab4, WizTab5, WizTab6];
        for (int i = 0; i < stepTabs.Length; i++)
        {
            stepTabs[i].Style = (i == (int)_wizardState.CurrentStep) ? activeBtnStyle : normalBtnStyle;
        }

        WizFilterAll.Style = _wizardState.PresetCategoryFilter == "All" ? activeBtnStyle : normalBtnStyle;
        WizFilterFilms.Style = _wizardState.PresetCategoryFilter == "Films" ? activeBtnStyle : normalBtnStyle;
        WizFilterAnimatrix.Style = _wizardState.PresetCategoryFilter == "Animatrix" ? activeBtnStyle : normalBtnStyle;
        WizFilter3D.Style = _wizardState.PresetCategoryFilter == "3D" ? activeBtnStyle : normalBtnStyle;
        WizFilterVariants.Style = _wizardState.PresetCategoryFilter == "Variants" ? activeBtnStyle : normalBtnStyle;

        WizSleep0.Style = _wizardState.BlankMinutes == 0 ? activeBtnStyle : normalBtnStyle;
        WizSleep15.Style = _wizardState.BlankMinutes == 15 ? activeBtnStyle : normalBtnStyle;
        WizSleep30.Style = _wizardState.BlankMinutes == 30 ? activeBtnStyle : normalBtnStyle;
        WizSleep60.Style = _wizardState.BlankMinutes == 60 ? activeBtnStyle : normalBtnStyle;

        if (!isSummary)
        {
            var rawCards = DemoWizardCatalog.GetActiveStepCards(_wizardState);
            string selectedId = DemoWizardCatalog.GetSelectedCardId(_wizardState);
            var activeBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x00, 0xE6, 0x76));
            var mutedBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x6E, 0x8C, 0x7C));
            var activeBg = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x16, 0x35, 0x24));
            var normalBg = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x17, 0x22, 0x1C));
            var normalBorder = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x28, 0x41, 0x33));

            var vms = rawCards.Select(c =>
            {
                bool isSel = string.Equals(c.Id, selectedId, StringComparison.OrdinalIgnoreCase);
                return new WizardCardViewModel
                {
                    Id = c.Id,
                    Title = c.Title,
                    Subtitle = c.Subtitle,
                    Badge = c.Badge,
                    BadgeVisibility = string.IsNullOrEmpty(c.Badge) ? Visibility.Collapsed : Visibility.Visible,
                    IndicatorGlyph = isSel ? "●" : "○",
                    IndicatorBrush = isSel ? activeBrush : mutedBrush,
                    CardBg = isSel ? activeBg : normalBg,
                    CardBorder = isSel ? activeBrush : normalBorder,
                    CardBorderThickness = isSel ? new Thickness(1.5) : new Thickness(1.0)
                };
            }).ToList();

            WizardCardsItemsControl.ItemsSource = vms;
        }
        else
        {
            var rows = DemoWizardCatalog.BuildSummaryRows(_wizardState, _workingConfig)
                .Select(r => new WizardSummaryRowViewModel { Label = r.Label, Value = r.Value })
                .ToList();
            WizardSummaryItemsControl.ItemsSource = rows;
        }

        string presetLabel = DemoWizardCatalog.PresetOptions.FirstOrDefault(p => p.Id == _wizardState.PresetId)?.Title ?? _workingConfig.Preset;
        string paceLabel = DemoWizardCatalog.PacingOptions.FirstOrDefault(p => p.Id == _wizardState.PacingId)?.Title ?? _workingConfig.BehaviorMode.ToString();
        DemoShowcaseTitleText.Text = $"{presetLabel} · {paceLabel}";
        DemoShowcaseBanner.Visibility = Visibility.Visible;

        SyncPreviewAuditionState();
        SchedulePreviewRefresh(redetectDisplays: redetectDisplays, immediate: immediatePreview);
        if (redetectDisplays)
        {
            InvalidateAndRewarmTestPool();
        }
    }

    // -------------------------------------------------------------------------
    // 100% Local Audio, Tag-Indexed Music Library & Per-Mode Pairing Handlers
    // -------------------------------------------------------------------------

    private void PopulateAudioOverrideCombos()
    {
        ModeCatalogOverrideCombo.Items.Clear();
        ModeCatalogOverrideCombo.Items.Add(new ComboBoxItem
        {
            Content = "Auto — Mode's Default Matrix / Animatrix Tag Profile",
            Tag = "auto"
        });
        foreach (var entry in OfficialSoundtrackCatalog.Entries)
        {
            ModeCatalogOverrideCombo.Items.Add(new ComboBoxItem
            {
                Content = $"{entry.Title}  [{entry.ReleaseAlbum}]",
                Tag = entry.Id
            });
        }

        ModeCc0OverrideCombo.Items.Clear();
        ModeCc0OverrideCombo.Items.Add(new ComboBoxItem
        {
            Content = "Auto — Mode-Matched CC0 Stem",
            Tag = "auto"
        });
        foreach (var stem in OfficialSoundtrackCatalog.Cc0Stems)
        {
            ModeCc0OverrideCombo.Items.Add(new ComboBoxItem
            {
                Content = stem.DisplayName,
                Tag = stem.Id
            });
        }
    }

    private async Task RefreshLocalLibraryIndexAsync(string? rawPath)
    {
        string trimmed = (rawPath ?? "").Trim();
        long scanGen = Interlocked.Increment(ref _libraryScanGeneration);

        if (string.IsNullOrEmpty(trimmed))
        {
            _cachedLibrarySnapshot = LibraryIndexSnapshot.Empty;
            LocalIndexStatusText.Text =
                "Point to your local music folder above to index FLAC, MP3, M4A/ALAC, OGG/Opus, WAV, WMA & M3U8 tags locally.";
            _suppressEvents = true;
            try { SyncModeMusicOverrideControlsCore(); }
            finally { _suppressEvents = false; }
            return;
        }

        LocalIndexStatusText.Text = "Scanning & validating incremental local audio tag index...";
        var snapshot = await LocalMusicLibraryIndexer.ScanLibraryAsync(trimmed);
        if (_isClosed || Volatile.Read(ref _libraryScanGeneration) != scanGen)
        {
            return;
        }

        _cachedLibrarySnapshot = snapshot;
        if (snapshot.Tracks.Count == 0)
        {
            LocalIndexStatusText.Text =
                $"No supported audio files found in '{trimmed}' (.flac, .mp3, .m4a, .aac, .ogg, .opus, .wav, .wma, .m3u8).";
        }
        else
        {
            int matrixMatches = OfficialSoundtrackCatalog.CountMatrixUniverseTracks(snapshot.Tracks);
            string matchSuffix = matrixMatches > 0
                ? $" · {matrixMatches} Matrix/Animatrix soundtrack track(s) auto-recognized"
                : "";
            LocalIndexStatusText.Text =
                $"Indexed {snapshot.Tracks.Count:N0} track(s) across {snapshot.Albums.Count:N0} album(s), {snapshot.Artists.Count:N0} artist(s) & {snapshot.Genres.Count:N0} genre(s) in {snapshot.ScanElapsedMs} ms " +
                $"({snapshot.CacheHits:N0} cached, {snapshot.ParsedHeaders:N0} parsed){matchSuffix}.";
        }

        _suppressEvents = true;
        try
        {
            SyncModeMusicOverrideControlsCore();
        }
        finally
        {
            _suppressEvents = false;
        }

        if (_surfaceMode == ConfigSurfaceMode.InteractiveWizard)
        {
            ApplyWizardStateAndRefreshUi(redetectDisplays: false, immediatePreview: false);
        }
        else if (_auditionPreviewAudio)
        {
            SyncPreviewAuditionState();
        }
    }

    private PresetMusicOverride GetOrCreateEditableOverrideSlot()
    {
        if (_workingConfig.LockGlobalMusicSelection)
        {
            _workingConfig.GlobalMusicOverride ??= new PresetMusicOverride();
            return _workingConfig.GlobalMusicOverride;
        }

        string key = (_workingConfig.Preset ?? "operator").Trim().ToLowerInvariant();
        if (!_workingConfig.PresetMusicOverrides.TryGetValue(key, out var slot) || slot is null)
        {
            slot = new PresetMusicOverride();
            _workingConfig.PresetMusicOverrides[key] = slot;
        }
        return slot;
    }

    private void PruneEditableOverrideIfDefault()
    {
        if (_workingConfig.LockGlobalMusicSelection)
        {
            return;
        }

        string key = (_workingConfig.Preset ?? "operator").Trim().ToLowerInvariant();
        if (_workingConfig.PresetMusicOverrides.TryGetValue(key, out var slot) && (slot is null || slot.IsDefaultAuto))
        {
            _workingConfig.PresetMusicOverrides.Remove(key);
        }
    }

    private void PopulateFacetComboForKind(LocalModeFilterKind kind, string currentValue)
    {
        ModeFacetValueCombo.Items.Clear();
        IReadOnlyList<LibraryFacetItem> facets = kind switch
        {
            LocalModeFilterKind.Album => _cachedLibrarySnapshot.Albums,
            LocalModeFilterKind.Artist => _cachedLibrarySnapshot.Artists,
            LocalModeFilterKind.Genre => _cachedLibrarySnapshot.Genres,
            _ => []
        };

        foreach (var f in facets)
        {
            ModeFacetValueCombo.Items.Add(new ComboBoxItem
            {
                Content = f.DisplayLabel,
                Tag = f.Value
            });
        }

        if (!string.IsNullOrEmpty(currentValue) &&
            !facets.Any(f => string.Equals(f.Value, currentValue, StringComparison.OrdinalIgnoreCase)))
        {
            ModeFacetValueCombo.Items.Insert(0, new ComboBoxItem
            {
                Content = currentValue,
                Tag = currentValue
            });
        }

        if (!string.IsNullOrEmpty(currentValue))
        {
            ModeFacetValueCombo.SelectedValue = facets
                .FirstOrDefault(f => string.Equals(f.Value, currentValue, StringComparison.OrdinalIgnoreCase))?.Value
                ?? currentValue;
        }
        else if (ModeFacetValueCombo.Items.Count > 0)
        {
            ModeFacetValueCombo.SelectedIndex = 0;
        }
    }

    private void SyncModeMusicOverrideControlsCore()
    {
        string key = (_workingConfig.Preset ?? "operator").Trim().ToLowerInvariant();
        PresetMusicOverride? activeOv = _workingConfig.LockGlobalMusicSelection
            ? _workingConfig.GlobalMusicOverride
            : (_workingConfig.PresetMusicOverrides.TryGetValue(key, out var pm) ? pm : null);

        var filterKind = activeOv?.FilterKind ?? LocalModeFilterKind.AutoSoundtrackMatch;
        string filterValue = activeOv?.FilterValue ?? "";
        string customLocalPath = !string.IsNullOrWhiteSpace(activeOv?.LocalPathOverride)
            ? activeOv!.LocalPathOverride
            : filterValue;
        string catTag = string.IsNullOrWhiteSpace(activeOv?.CatalogEntryId) ? "auto" : activeOv!.CatalogEntryId;
        string stemTag = string.IsNullOrWhiteSpace(activeOv?.Cc0StemId) ? "auto" : activeOv!.Cc0StemId;

        ModeLocalFilterKindCombo.SelectedValue = filterKind.ToString();
        if (ModeLocalFilterKindCombo.SelectedValue is null)
        {
            ModeLocalFilterKindCombo.SelectedValue = LocalModeFilterKind.AutoSoundtrackMatch.ToString();
        }

        ModeCatalogOverrideCombo.SelectedValue = catTag;
        if (ModeCatalogOverrideCombo.SelectedValue is null)
        {
            ModeCatalogOverrideCombo.SelectedValue = "auto";
        }

        ModeCc0OverrideCombo.SelectedValue = stemTag;
        if (ModeCc0OverrideCombo.SelectedValue is null)
        {
            ModeCc0OverrideCombo.SelectedValue = "auto";
        }

        ModeCatalogOverrideCombo.Visibility = filterKind == LocalModeFilterKind.AutoSoundtrackMatch
            ? Visibility.Visible
            : Visibility.Collapsed;
        ModeFacetValueCombo.Visibility = filterKind is LocalModeFilterKind.Album or LocalModeFilterKind.Artist or LocalModeFilterKind.Genre
            ? Visibility.Visible
            : Visibility.Collapsed;
        ModeCustomPathPanel.Visibility = filterKind == LocalModeFilterKind.PlaylistOrPath
            ? Visibility.Visible
            : Visibility.Collapsed;

        switch (filterKind)
        {
            case LocalModeFilterKind.Album:
                ModeFilterDetailLabel.Text = "Indexed Album for Mode";
                ModeFilterDetailHint.Text = "Populated from FLAC/ID3/M4A/Vorbis Album tags";
                PopulateFacetComboForKind(filterKind, filterValue);
                break;
            case LocalModeFilterKind.Artist:
                ModeFilterDetailLabel.Text = "Indexed Artist / Composer";
                ModeFilterDetailHint.Text = "Populated from Artist, AlbumArtist & Composer tags";
                PopulateFacetComboForKind(filterKind, filterValue);
                break;
            case LocalModeFilterKind.Genre:
                ModeFilterDetailLabel.Text = "Indexed Genre for Mode";
                ModeFilterDetailHint.Text = "Populated from embedded Genre tags";
                PopulateFacetComboForKind(filterKind, filterValue);
                break;
            case LocalModeFilterKind.PlaylistOrPath:
                ModeFilterDetailLabel.Text = "Mode Folder / File / .m3u8";
                ModeFilterDetailHint.Text = "Dedicated playlist or folder for this mode";
                ModeCustomPathBox.Text = customLocalPath;
                break;
            case LocalModeFilterKind.AllLibraryTracks:
                ModeFilterDetailLabel.Text = "Library Scope";
                ModeFilterDetailHint.Text = "All indexed tracks in your music folder";
                break;
            default:
                ModeFilterDetailLabel.Text = "Soundtrack Tag Profile";
                ModeFilterDetailHint.Text = "Auto-matches Title, Album, Artist, Composer & Mood";
                break;
        }

        var resolved = OfficialSoundtrackCatalog.ResolveForMode(_workingConfig);
        string presetTitle = DemoWizardCatalog.PresetOptions.FirstOrDefault(p => p.Id == key)?.Title ?? key.ToUpperInvariant();
        string scopeBadge = _workingConfig.LockGlobalMusicSelection
            ? "GLOBAL LOCK"
            : (resolved.IsOverridden ? "CUSTOM OVERRIDE" : "DEFAULT MODE PAIRING");
        ModeMusicHeaderText.Text = $"ACTIVE MODE MUSIC · {presetTitle.ToUpperInvariant()} [{scopeBadge}]";

        string localResolutionNote = "";
        if (_cachedLibrarySnapshot.Tracks.Count > 0)
        {
            var pl = OfficialSoundtrackCatalog.ResolveLocalPlaylistForMode(_workingConfig, _cachedLibrarySnapshot, deterministicSeed: 1);
            localResolutionNote = $" · Local Library: {pl.MatchSummary}";
        }
        ModeMusicResolvedText.Text =
            $"Target Profile: {resolved.OfficialEntry.Title} · Built-In CC0: {resolved.EffectiveCc0Stem.DisplayName}{localResolutionNote}";
        ResetModeMusicButton.IsEnabled = resolved.IsOverridden || _workingConfig.LockGlobalMusicSelection;
    }

    private void UpdateAudioSubPanelVisibility()
    {
        LocalByoaSubPanel.Visibility = _workingConfig.AudioMode == AudioSourceMode.LocalMusicLibrary
            ? Visibility.Visible
            : Visibility.Collapsed;
        Cc0MusicSubPanel.Visibility = _workingConfig.AudioMode == AudioSourceMode.BundledCc0Stems
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void CommitModeCustomPathBoxToWorkingConfig()
    {
        if (ModeLocalFilterKindCombo.SelectedValue is not string kindStr ||
            !Enum.TryParse<LocalModeFilterKind>(kindStr, out var kind) ||
            kind != LocalModeFilterKind.PlaylistOrPath)
        {
            return;
        }

        string pathVal = (ModeCustomPathBox.Text ?? "").Trim();
        var slot = GetOrCreateEditableOverrideSlot();
        slot.FilterKind = LocalModeFilterKind.PlaylistOrPath;
        slot.FilterValue = pathVal;
        slot.LocalPathOverride = pathVal;
        PruneEditableOverrideIfDefault();
    }

    private void OnAudioControlChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _suppressEvents || _isClosed)
        {
            return;
        }

        SyncConfigFromControls();
        _suppressEvents = true;
        try
        {
            SyncModeMusicOverrideControlsCore();
            UpdateAudioSubPanelVisibility();
        }
        finally
        {
            _suppressEvents = false;
        }
        if (_workingConfig.AudioMode == AudioSourceMode.LocalMusicLibrary &&
            !string.IsNullOrWhiteSpace(_workingConfig.LocalAudioPath) &&
            !string.Equals(_cachedLibrarySnapshot.RootPath, _workingConfig.LocalAudioPath, StringComparison.OrdinalIgnoreCase))
        {
            _ = RefreshLocalLibraryIndexAsync(_workingConfig.LocalAudioPath);
        }
        SyncPreviewAuditionState();
    }

    private void OnAudioSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || _suppressEvents || _isClosed)
        {
            return;
        }

        SyncConfigFromControls();
        UpdateValueLabels();
        if (_auditionPreviewAudio)
        {
            double vol = Math.Clamp(_workingConfig.AudioVolume, 0.0, 1.0);
            if (_workingConfig.AudioMode == AudioSourceMode.LocalMusicLibrary && _auditionByoaPlayer.IsPlaying)
            {
                _auditionByoaPlayer.SetVolume(vol);
            }
            else if (_previewReady && _previewCore is not null && _previewLoaded)
            {
                string volInv = vol.ToString("0.###", CultureInfo.InvariantCulture);
                _ = _previewCore.ExecuteScriptAsync($"if (window.__mcSetAudioVolume) window.__mcSetAudioVolume({volInv});");
            }
        }
    }

    private void OnModeLocalFilterKindChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _suppressEvents || _isClosed)
        {
            return;
        }

        if (ModeLocalFilterKindCombo.SelectedValue is not string kindStr ||
            !Enum.TryParse<LocalModeFilterKind>(kindStr, out var kind))
        {
            return;
        }

        var slot = GetOrCreateEditableOverrideSlot();
        slot.FilterKind = kind;
        slot.LocalPathOverride = "";
        if (kind is LocalModeFilterKind.Album or LocalModeFilterKind.Artist or LocalModeFilterKind.Genre)
        {
            IReadOnlyList<LibraryFacetItem> facets = kind switch
            {
                LocalModeFilterKind.Album => _cachedLibrarySnapshot.Albums,
                LocalModeFilterKind.Artist => _cachedLibrarySnapshot.Artists,
                _ => _cachedLibrarySnapshot.Genres
            };
            slot.FilterValue = facets.Count > 0 ? facets[0].Value : "";
        }
        else if (kind != LocalModeFilterKind.PlaylistOrPath)
        {
            slot.FilterValue = "";
        }

        PruneEditableOverrideIfDefault();
        _suppressEvents = true;
        try
        {
            SyncModeMusicOverrideControlsCore();
        }
        finally
        {
            _suppressEvents = false;
        }
        SyncPreviewAuditionState();
    }

    private void OnModeFacetValueChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _suppressEvents || _isClosed)
        {
            return;
        }

        if (ModeFacetValueCombo.SelectedValue is string val)
        {
            var slot = GetOrCreateEditableOverrideSlot();
            slot.FilterValue = val;
            PruneEditableOverrideIfDefault();
            _workingConfig.Sanitize();

            _suppressEvents = true;
            try { SyncModeMusicOverrideControlsCore(); }
            finally { _suppressEvents = false; }
            SyncPreviewAuditionState();
        }
    }

    private void OnModeMusicOverrideChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _suppressEvents || _isClosed)
        {
            return;
        }

        var slot = GetOrCreateEditableOverrideSlot();
        if (ModeCatalogOverrideCombo.SelectedValue is string catId)
        {
            slot.CatalogEntryId = catId;
        }
        if (ModeCc0OverrideCombo.SelectedValue is string stemId)
        {
            slot.Cc0StemId = stemId;
        }
        PruneEditableOverrideIfDefault();
        _workingConfig.Sanitize();

        _suppressEvents = true;
        try
        {
            SyncModeMusicOverrideControlsCore();
        }
        finally
        {
            _suppressEvents = false;
        }
        SyncPreviewAuditionState();
    }

    private void OnModeCustomPathBoxChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _suppressEvents || _isClosed)
        {
            return;
        }

        CommitModeCustomPathBoxToWorkingConfig();
        _workingConfig.Sanitize();
        _suppressEvents = true;
        try { SyncModeMusicOverrideControlsCore(); }
        finally { _suppressEvents = false; }
        SyncPreviewAuditionState();
    }

    private void BrowseModeCustomPath_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select Mode Playlist (.m3u/.m3u8) or Audio Track",
            Filter = "Playlists & Audio (*.m3u8;*.m3u;*.flac;*.mp3;*.m4a;*.aac;*.ogg;*.opus;*.wav;*.wma)|*.m3u8;*.m3u;*.flac;*.mp3;*.m4a;*.aac;*.ogg;*.opus;*.wav;*.wma|All Files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dlg.FileName))
        {
            var slot = GetOrCreateEditableOverrideSlot();
            slot.FilterKind = LocalModeFilterKind.PlaylistOrPath;
            slot.FilterValue = dlg.FileName;
            slot.LocalPathOverride = dlg.FileName;
            ModeCustomPathBox.Text = dlg.FileName;

            _suppressEvents = true;
            try { SyncModeMusicOverrideControlsCore(); }
            finally { _suppressEvents = false; }
            SyncPreviewAuditionState();
        }
    }

    private void ResetModeMusic_Click(object sender, RoutedEventArgs e)
    {
        if (_workingConfig.LockGlobalMusicSelection)
        {
            _workingConfig.GlobalMusicOverride = new PresetMusicOverride();
            _workingConfig.LockGlobalMusicSelection = false;
        }
        else
        {
            string key = (_workingConfig.Preset ?? "operator").Trim().ToLowerInvariant();
            _workingConfig.PresetMusicOverrides.Remove(key);
        }

        SyncControlsFromConfig();
        SyncPreviewAuditionState();
    }

    private void OnLocalAudioPathChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _suppressEvents || _isClosed)
        {
            return;
        }

        _workingConfig.LocalAudioPath = (LocalAudioPathBox.Text ?? "").Trim();
        _ = RefreshLocalLibraryIndexAsync(_workingConfig.LocalAudioPath);
        SyncPreviewAuditionState();
    }

    private void RescanLocalLibrary_Click(object sender, RoutedEventArgs e)
    {
        _workingConfig.LocalAudioPath = (LocalAudioPathBox.Text ?? "").Trim();
        _ = RefreshLocalLibraryIndexAsync(_workingConfig.LocalAudioPath);
    }

    private void BrowseLocalAudioFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Select Local Music Library Folder"
        };
        if (!string.IsNullOrWhiteSpace(_workingConfig.LocalAudioPath) && Directory.Exists(_workingConfig.LocalAudioPath))
        {
            dlg.InitialDirectory = _workingConfig.LocalAudioPath;
        }
        if (dlg.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dlg.FolderName))
        {
            _workingConfig.LocalAudioPath = dlg.FolderName;
            LocalAudioPathBox.Text = dlg.FolderName;
            _ = RefreshLocalLibraryIndexAsync(dlg.FolderName);
            SyncPreviewAuditionState();
        }
    }

    private void BrowseLocalAudioFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select Local Playlist (.m3u8/.m3u) or Audio Track",
            Filter = "Audio & Playlists (*.flac;*.mp3;*.m4a;*.aac;*.ogg;*.opus;*.wav;*.wma;*.m3u8;*.m3u)|*.flac;*.mp3;*.m4a;*.aac;*.ogg;*.opus;*.wav;*.wma;*.m3u8;*.m3u|All Files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dlg.FileName))
        {
            _workingConfig.LocalAudioPath = dlg.FileName;
            LocalAudioPathBox.Text = dlg.FileName;
            _ = RefreshLocalLibraryIndexAsync(dlg.FileName);
            SyncPreviewAuditionState();
        }
    }

    private void AuditionAudioButton_Click(object sender, RoutedEventArgs e)
    {
        _auditionPreviewAudio = !_auditionPreviewAudio;
        SyncPreviewAuditionState();
    }

    private void SyncPreviewAuditionState()
    {
        AuditionAudioButton.Content = _auditionPreviewAudio ? "🔊 Audition: ON" : "🔇 Audition: OFF";
        WizardAuditionButton.Content = _auditionPreviewAudio ? "🔊 Audition: ON" : "🔊 Audition Sound";

        var core = _previewCore;
        var resolved = OfficialSoundtrackCatalog.ResolveForMode(_workingConfig);

        if (_previewReady && core is not null && _previewLoaded)
        {
            if (_workingConfig.ShowNowPlayingHud)
            {
                string hudLine = _workingConfig.AudioMode switch
                {
                    AudioSourceMode.LocalMusicLibrary when _auditionByoaPlayer.IsPlaying && !string.IsNullOrWhiteSpace(_auditionByoaPlayer.CurrentTrackLabel)
                        => _auditionByoaPlayer.CurrentTrackLabel!,
                    AudioSourceMode.BundledCc0Stems => $"> CC0 SUITE // {resolved.EffectiveCc0Stem.DisplayName}",
                    AudioSourceMode.ProceduralSynth => $"> SYNTH // MATRIX MAINFRAME ({resolved.Preset.ToUpperInvariant()})",
                    _ => $"> LOCAL PROFILE // {resolved.OfficialEntry.Title}"
                };
                _ = core.ExecuteScriptAsync(
                    $"if (window.__mcUpdateNowPlaying) window.__mcUpdateNowPlaying({JsonSerializer.Serialize(new { visible = true, text = hudLine })});");
            }
            else
            {
                _ = core.ExecuteScriptAsync("if (window.__mcUpdateNowPlaying) window.__mcUpdateNowPlaying({ visible: false, text: '' });");
            }
        }

        if (!_auditionPreviewAudio)
        {
            _auditionByoaPlayer.Stop();
            if (core is not null)
            {
                try
                {
                    core.IsMuted = true;
                    if (_previewLoaded)
                    {
                        _ = core.ExecuteScriptAsync("if (window.__mcConfigureAudio) window.__mcConfigureAudio({enabled:false});");
                    }
                }
                catch { }
            }
            return;
        }

        if (_workingConfig.AudioMode == AudioSourceMode.LocalMusicLibrary &&
            _auditionByoaPlayer.TryStart(_workingConfig, _cachedLibrarySnapshot))
        {
            if (core is not null)
            {
                try
                {
                    core.IsMuted = true;
                    if (_previewLoaded)
                    {
                        _ = core.ExecuteScriptAsync("if (window.__mcConfigureAudio) window.__mcConfigureAudio({enabled:false});");
                        if (_workingConfig.ShowNowPlayingHud && !string.IsNullOrWhiteSpace(_auditionByoaPlayer.CurrentTrackLabel))
                        {
                            _ = core.ExecuteScriptAsync(
                                $"if (window.__mcUpdateNowPlaying) window.__mcUpdateNowPlaying({JsonSerializer.Serialize(new { visible = true, text = _auditionByoaPlayer.CurrentTrackLabel })});");
                        }
                    }
                }
                catch { }
            }
            return;
        }

        _auditionByoaPlayer.Stop();
        if (!_previewReady || core is null || !_previewLoaded)
        {
            return;
        }

        try
        {
            core.IsMuted = false;
            string webMode = _workingConfig.AudioMode == AudioSourceMode.ProceduralSynth ? "procedural" : "cc0";
            string payload = JsonSerializer.Serialize(new
            {
                enabled = true,
                mode = webMode,
                preset = resolved.Preset,
                stemUrl = resolved.EffectiveCc0Stem.RelativeBundleUrl,
                volume = Math.Clamp(_workingConfig.AudioVolume, 0.0, 1.0)
            });
            _ = core.ExecuteScriptAsync($"if (window.__mcConfigureAudio) window.__mcConfigureAudio({payload});");
        }
        catch { }
    }

    private static void CopyConfigValues(SaverConfig source, SaverConfig dest, bool preserveFirstRun)
    {
        bool prevFirstRun = dest.FirstRunCompleted;
        var clone = source.Clone();
        dest.ConfigVersion = clone.ConfigVersion;
        dest.FirstRunCompleted = preserveFirstRun ? prevFirstRun : clone.FirstRunCompleted;
        dest.BehaviorMode = clone.BehaviorMode;
        dest.Preset = clone.Preset;
        dest.FontOverride = clone.FontOverride;
        dest.Renderer = clone.Renderer;
        dest.SymbolSizeDip = clone.SymbolSizeDip;
        dest.AnimationSpeed = clone.AnimationSpeed;
        dest.Density = clone.Density;
        dest.FallSpeed = clone.FallSpeed;
        dest.CycleSpeed = clone.CycleSpeed;
        dest.RaindropLength = clone.RaindropLength;
        dest.BloomSize = clone.BloomSize;
        dest.BloomStrength = clone.BloomStrength;
        dest.DitherMagnitude = clone.DitherMagnitude;
        dest.SlantDegrees = clone.SlantDegrees;
        dest.GlyphFlip = clone.GlyphFlip;
        dest.ForwardSpeed = clone.ForwardSpeed;
        dest.RippleSpeed = clone.RippleSpeed;
        dest.RippleIntensity = clone.RippleIntensity;
        dest.MasterOpacity = clone.MasterOpacity;
        dest.UseCustomColor = clone.UseCustomColor;
        dest.CustomHueDegrees = clone.CustomHueDegrees;
        dest.CustomSaturation = clone.CustomSaturation;
        dest.PowerMode = clone.PowerMode;
        dest.BlankAfterMinutes = clone.BlankAfterMinutes;
        dest.OledOrbitXPx = clone.OledOrbitXPx;
        dest.OledOrbitYPx = clone.OledOrbitYPx;
        dest.OledOrbitPeriodSec = clone.OledOrbitPeriodSec;
        dest.MonitorOverrides = clone.MonitorOverrides;
        dest.AudioMode = clone.AudioMode;
        dest.LockGlobalMusicSelection = clone.LockGlobalMusicSelection;
        dest.GlobalMusicOverride = clone.GlobalMusicOverride;
        dest.PresetMusicOverrides = clone.PresetMusicOverrides;
        dest.AudioVolume = clone.AudioVolume;
        dest.RespectExistingAudio = clone.RespectExistingAudio;
        dest.AudioReactiveRain = clone.AudioReactiveRain;
        dest.AudioReactivityStrength = clone.AudioReactivityStrength;
        dest.ShowNowPlayingHud = clone.ShowNowPlayingHud;
        dest.LocalAudioPath = clone.LocalAudioPath;
        dest.ShuffleLocalAudio = clone.ShuffleLocalAudio;
    }

    private static System.Windows.Media.Color HslToMediaColor(double h, double s, double l)
    {
        double a = s * Math.Min(l, 1.0 - l);
        double F(double n)
        {
            double k = (n + h * 12.0) % 12.0;
            return l - a * Math.Max(-1.0, Math.Min(Math.Min(k - 3.0, 9.0 - k), 1.0));
        }
        byte r = (byte)Math.Clamp((int)Math.Round(F(0) * 255.0), 0, 255);
        byte g = (byte)Math.Clamp((int)Math.Round(F(8) * 255.0), 0, 255);
        byte b = (byte)Math.Clamp((int)Math.Round(F(4) * 255.0), 0, 255);
        return System.Windows.Media.Color.FromRgb(r, g, b);
    }
}
