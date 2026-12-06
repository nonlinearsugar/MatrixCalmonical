using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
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

    private readonly SaverConfig _workingConfig;
    private readonly DispatcherTimer _previewDebounceTimer;
    private readonly IntPtr _ownerHwnd;
    private readonly bool _enablePreload;
    private readonly FullscreenTestPool? _testPool;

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

    public ConfigWindow(IntPtr ownerHwnd = default, bool enablePreload = true)
    {
        _ownerHwnd = ownerHwnd;
        _enablePreload = enablePreload;
        _suppressEvents = true;
        InitializeComponent();

        var buildMeta = BuildInfo.Current;
        Title = $"MatrixCalmonical v{buildMeta.Version} — Screensaver Settings";
        VersionBadgeText.Text = buildMeta.VersionBadgeText;
        VersionBadgeBorder.ToolTip = buildMeta.FullTooltipText;
        BuildStampText.Text = buildMeta.BuildStampLine;
        BuildStampText.ToolTip = buildMeta.FullTooltipText;

        _workingConfig = SaverConfig.Load();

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

        await InitializePreviewWebViewAsync();
    }

    private void ConfigWindow_Closed(object? sender, EventArgs e)
    {
        _isClosed = true;
        Interlocked.Increment(ref _previewNavGeneration);
        _previewDebounceTimer.Stop();
        if (_displayEventsHooked)
        {
            try { SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged; } catch { }
            _displayEventsHooked = false;
        }
        DetachPreviewCoreHandlers();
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

        _testingFullscreen = true;
        SyncConfigFromControls();
        // Test with an in-memory snapshot; Cancel must still discard unsaved changes.
        var testConfig = _workingConfig.Clone();

        bool simOled = SimulateOledPreviewCheck.IsChecked == true;
        var displays = PanelDetector.DetectAll(testConfig, simOled);
        if (displays.Count == 0)
        {
            _testingFullscreen = false;
            return;
        }

        // Pause the embedded preview WebGL loop instead of destroying its warm GPU context
        if (_previewReady && PreviewWebView.CoreWebView2 is not null && _previewLoaded)
        {
            try { _ = PreviewWebView.CoreWebView2.ExecuteScriptAsync("if (window.__mcSetPaused) window.__mcSetPaused(true);"); } catch { }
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
                    try { _ = PreviewWebView.CoreWebView2.ExecuteScriptAsync("if (window.__mcSetPaused) window.__mcSetPaused(false);"); }
                    catch { NavigatePreview(); }
                }
                else
                {
                    NavigatePreview();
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
        _workingConfig.BehaviorMode = fresh.BehaviorMode;
        _workingConfig.ApplyPresetDefaults(fresh.Preset);
        _workingConfig.Renderer = fresh.Renderer;
        _workingConfig.GlyphFlip = fresh.GlyphFlip;
        _workingConfig.MasterOpacity = fresh.MasterOpacity;
        _workingConfig.UseCustomColor = fresh.UseCustomColor;
        _workingConfig.CustomHueDegrees = fresh.CustomHueDegrees;
        _workingConfig.CustomSaturation = fresh.CustomSaturation;
        _workingConfig.PowerMode = fresh.PowerMode;
        _workingConfig.BlankAfterMinutes = fresh.BlankAfterMinutes;
        _workingConfig.OledOrbitXPx = fresh.OledOrbitXPx;
        _workingConfig.OledOrbitYPx = fresh.OledOrbitYPx;
        _workingConfig.OledOrbitPeriodSec = fresh.OledOrbitPeriodSec;
        _workingConfig.MonitorOverrides.Clear();

        _previewWebGpuFallbackAttempted = false;
        _previewRendererOverride = null;
        _previewRecoveryTimestampsMs.Clear();

        SyncControlsFromConfig();
        SchedulePreviewRefresh(redetectDisplays: true, immediate: true);
        InvalidateAndRewarmTestPool();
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
