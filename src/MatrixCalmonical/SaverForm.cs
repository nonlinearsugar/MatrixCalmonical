using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using WinFormsWebView2 = Microsoft.Web.WebView2.WinForms.WebView2;

namespace MatrixCalmonical;

public enum ProcessRecoveryAction
{
    Ignore,
    Reload,
    RecreateWebView
}

public sealed class SaverForm : Form
{
    private const int MaxProcessRecoveryAttempts = 2;
    private const int InputGracePeriodMs = 1500;
    private static readonly TimeSpan RecoveryBudgetWindow = TimeSpan.FromSeconds(60);

    private readonly string _engineDir;
    private readonly Panel _cloakPanel;
    private readonly System.Windows.Forms.Timer _revealFallbackTimer;
    private readonly Stopwatch _sessionTimer = Stopwatch.StartNew();

    private WinFormsWebView2? _webView;
    private CoreWebView2Environment? _sharedEnvironment;
    private RenderProfile _profile;
    private string? _protectionScriptId;
    private bool _webGpuFallbackAttempted;
    private int _processRecoveryAttempts;
    private DateTime _lastRecoveryUtc = DateTime.MinValue;
    private long _attachGeneration;
    private long _activationGeneration;
    private bool _revealed;
    private bool _disposed;
    private bool _isStandbyMode;
    private bool _desiredMuted = true;
    private string? _pendingWebAudioConfigJson;
    private readonly List<IntPtr> _powerNotificationHandles = new(3);
    private bool _osDisplayCurrentlyOff;

    public bool IsWarmReady { get; private set; }
    public DisplayDescriptor Display => _profile.Display;
    public event Action? UserInputDetected;
    public event Action? DisplayPowerOffDetected;
    public event Action? DisplayPowerWakeDetected;

    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<bool>? AllowMediaKeysPredicate { get; set; }

    /// <summary>
    /// In-memory configuration of the running session. Used for renderer fallback so unsaved /c test settings are
    /// honored instead of re-reading config.json from disk.
    /// </summary>
    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public SaverConfig? SessionConfig { get; set; }

    internal static bool ShouldAcceptInputExit(long elapsedMs, bool isEscape) =>
        isEscape || elapsedMs >= InputGracePeriodMs;

    internal static bool CanRevealAfterWarmActivation(
        bool swapDone,
        bool postSwapOk,
        bool navigatedFresh,
        bool isDisposed,
        bool isStandbyMode,
        long capturedGeneration,
        long currentGeneration) =>
        swapDone &&
        postSwapOk &&
        !navigatedFresh &&
        !isDisposed &&
        !isStandbyMode &&
        capturedGeneration == currentGeneration;

    internal void SetWarmReadyForTest(bool ready) => IsWarmReady = ready;

    internal static ProcessRecoveryAction ClassifyProcessFailure(CoreWebView2ProcessFailedKind kind) => kind switch
    {
        CoreWebView2ProcessFailedKind.BrowserProcessExited => ProcessRecoveryAction.RecreateWebView,
        CoreWebView2ProcessFailedKind.RenderProcessExited => ProcessRecoveryAction.Reload,
        CoreWebView2ProcessFailedKind.FrameRenderProcessExited => ProcessRecoveryAction.Reload,
        CoreWebView2ProcessFailedKind.RenderProcessUnresponsive => ProcessRecoveryAction.Reload,
        // GPU process restarts automatically, but every WebGL context is lost; regl does not restore contexts.
        CoreWebView2ProcessFailedKind.GpuProcessExited => ProcessRecoveryAction.Reload,
        // Utility / plugin / sandbox-helper / crashpad exits do not affect rendering.
        _ => ProcessRecoveryAction.Ignore
    };

    public SaverForm(string engineDir, RenderProfile initialProfile)
    {
        _engineDir = engineDir;
        _profile = initialProfile;

        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = initialProfile.Display.PhysicalBounds;
        BackColor = Color.Black;
        TopMost = true;
        ShowInTaskbar = false;
        KeyPreview = true;

        _cloakPanel = new Panel
        {
            BackColor = Color.Black,
            Dock = DockStyle.Fill
        };
        _cloakPanel.MouseDown += HandleWinFormsMouseDown;
        Controls.Add(_cloakPanel);

        KeyDown += HandleWinFormsKeyDown;
        MouseDown += HandleWinFormsMouseDown;

        _revealFallbackTimer = new System.Windows.Forms.Timer { Interval = 2500 };
        _revealFallbackTimer.Tick += (_, _) =>
        {
            _revealFallbackTimer.Stop();
            RevealWebView();
        };
    }

    private void HandleWinFormsKeyDown(object? sender, KeyEventArgs e)
    {
        if (AllowMediaKeysPredicate?.Invoke() == true &&
            InputExitHook.IsMediaOrVolumeVirtualKey((uint)e.KeyCode))
        {
            return;
        }
        if (ShouldAcceptInputExit(_sessionTimer.ElapsedMilliseconds, e.KeyCode == Keys.Escape))
        {
            UserInputDetected?.Invoke();
        }
    }

    private void HandleWinFormsMouseDown(object? sender, MouseEventArgs e)
    {
        if (ShouldAcceptInputExit(_sessionTimer.ElapsedMilliseconds, isEscape: false))
        {
            UserInputDetected?.Invoke();
        }
    }

    protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified)
    {
        // Keep physical pixel bounds exact across mixed-DPI monitors
        var b = _profile.Display.PhysicalBounds;
        base.SetBoundsCore(b.X, b.Y, b.Width, b.Height, BoundsSpecified.All);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RegisterDisplayPowerNotifications();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        UnregisterDisplayPowerNotifications();
        base.OnHandleDestroyed(e);
    }

    private void RegisterDisplayPowerNotifications()
    {
        UnregisterDisplayPowerNotifications();
        if (!IsHandleCreated || _disposed)
        {
            return;
        }

        Guid[] guids =
        [
            NativeWin32.GUID_CONSOLE_DISPLAY_STATE,
            NativeWin32.GUID_SESSION_DISPLAY_STATUS,
            NativeWin32.GUID_MONITOR_POWER_ON
        ];

        for (int i = 0; i < guids.Length; i++)
        {
            try
            {
                Guid g = guids[i];
                IntPtr h = NativeWin32.RegisterPowerSettingNotification(
                    Handle,
                    ref g,
                    NativeWin32.DEVICE_NOTIFY_WINDOW_HANDLE);
                if (h != IntPtr.Zero)
                {
                    _powerNotificationHandles.Add(h);
                }
            }
            catch { }
        }
    }

    private void UnregisterDisplayPowerNotifications()
    {
        for (int i = 0; i < _powerNotificationHandles.Count; i++)
        {
            IntPtr h = _powerNotificationHandles[i];
            if (h != IntPtr.Zero)
            {
                try { NativeWin32.UnregisterPowerSettingNotification(h); } catch { }
            }
        }
        _powerNotificationHandles.Clear();
    }

    /// <summary>
    /// Inspects Win32 WM_POWERBROADCAST (GUID_CONSOLE_DISPLAY_STATE / GUID_SESSION_DISPLAY_STATUS / GUID_MONITOR_POWER_ON /
    /// PBT_APMSUSPEND) and WM_SYSCOMMAND (SC_MONITORPOWER) messages to detect OS-driven monitor sleep and wake transitions.
    /// </summary>
    internal static bool TryParseDisplayPowerStateMessage(
        int msg,
        IntPtr wParam,
        IntPtr lParam,
        out bool isDisplayOff)
    {
        isDisplayOff = false;

        if (msg == NativeWin32.WM_SYSCOMMAND)
        {
            long cmd = wParam.ToInt64() & 0xFFF0L;
            if (cmd == NativeWin32.SC_MONITORPOWER)
            {
                long level = lParam.ToInt64();
                if (level is 1L or 2L)
                {
                    isDisplayOff = true;
                    return true;
                }
                if (level == -1L)
                {
                    isDisplayOff = false;
                    return true;
                }
            }
            return false;
        }

        if (msg != NativeWin32.WM_POWERBROADCAST)
        {
            return false;
        }

        int pbt = unchecked((int)wParam.ToInt64());
        if (pbt == NativeWin32.PBT_APMSUSPEND)
        {
            isDisplayOff = true;
            return true;
        }

        if (pbt != NativeWin32.PBT_POWERSETTINGCHANGE || lParam == IntPtr.Zero)
        {
            return false;
        }

        // POWERBROADCAST_SETTING: [0..15] Guid PowerSetting, [16..19] uint DataLength, [20..] Data
        Guid setting = Marshal.PtrToStructure<Guid>(lParam);
        if (setting != NativeWin32.GUID_CONSOLE_DISPLAY_STATE &&
            setting != NativeWin32.GUID_SESSION_DISPLAY_STATUS &&
            setting != NativeWin32.GUID_MONITOR_POWER_ON)
        {
            return false;
        }

        int dataLen = Marshal.ReadInt32(lParam, 16);
        if (dataLen <= 0)
        {
            return false;
        }

        int state = dataLen >= 4 ? Marshal.ReadInt32(lParam, 20) : Marshal.ReadByte(lParam, 20);
        // 0 = PowerMonitorOff, 1 = PowerMonitorOn, 2 = PowerMonitorDim (dimming is still visible; only 0 is powered off)
        if (state == 0)
        {
            isDisplayOff = true;
            return true;
        }
        if (state == 1)
        {
            isDisplayOff = false;
            return true;
        }

        return false;
    }

    protected override void WndProc(ref Message m)
    {
        if (!_disposed && TryParseDisplayPowerStateMessage(m.Msg, m.WParam, m.LParam, out bool isOff))
        {
            if (isOff)
            {
                if (!_osDisplayCurrentlyOff)
                {
                    _osDisplayCurrentlyOff = true;
                    DisplayPowerOffDetected?.Invoke();
                }
            }
            else if (_osDisplayCurrentlyOff)
            {
                _osDisplayCurrentlyOff = false;
                DisplayPowerWakeDetected?.Invoke();
            }
        }

        base.WndProc(ref m);
    }

    public async Task WarmStandbyAsync(CoreWebView2Environment sharedEnvironment, RenderProfile warmupProfile)
    {
        if (_disposed || IsDisposed)
        {
            return;
        }

        _isStandbyMode = true;
        IsWarmReady = false;
        _sharedEnvironment = sharedEnvironment;
        _profile = warmupProfile;
        _revealed = false;
        _webGpuFallbackAttempted = false;
        _processRecoveryAttempts = 0;
        _revealFallbackTimer.Stop();
        _cloakPanel.Visible = true;
        _cloakPanel.BringToFront();

        DisposeWebViewOnly();
        long generation = Interlocked.Increment(ref _attachGeneration);

        if (!IsHandleCreated)
        {
            CreateHandle();
        }

        var webView = new WinFormsWebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Color.Black
        };
        _webView = webView;
        Controls.Add(webView);
        _cloakPanel.BringToFront();
        webView.CreateControl();

        try
        {
            await webView.EnsureCoreWebView2Async(sharedEnvironment);
            if (!IsCurrentAttach(webView, generation))
            {
                CleanupStaleWebView(webView);
                return;
            }

            var core = webView.CoreWebView2;
            try { core.IsMuted = true; } catch { }
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;

            core.SetVirtualHostNameToFolderMapping(
                ShaderProfileBuilder.VirtualHostName,
                _engineDir,
                CoreWebView2HostResourceAccessKind.Allow);

            core.WebMessageReceived += OnWebMessageReceived;
            core.NavigationCompleted += OnNavigationCompleted;
            core.ProcessFailed += OnProcessFailed;

            _protectionScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(
                ShaderProfileBuilder.BuildProtectionScript(_profile, hideCursor: true));
            if (!IsCurrentAttach(webView, generation))
            {
                CleanupStaleWebView(webView);
                return;
            }

            var navTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnWarmNav(object? _, CoreWebView2NavigationCompletedEventArgs args) =>
                navTcs.TrySetResult(args.IsSuccess);

            core.NavigationCompleted += OnWarmNav;
            try
            {
                core.Navigate(_profile.EngineUrl);
                var completed = await Task.WhenAny(navTcs.Task, Task.Delay(8000));
                if (completed == navTcs.Task &&
                    await navTcs.Task &&
                    IsCurrentAttach(webView, generation))
                {
                    bool hotSwapReady = false;
                    for (int attempt = 0; attempt < 60; attempt++)
                    {
                        if (!IsCurrentAttach(webView, generation) || webView.CoreWebView2 != core)
                        {
                            break;
                        }
                        string readyRes = await core.ExecuteScriptAsync("typeof window.__mcBeginHotSwap === 'function' ? '1' : '0'");
                        if (readyRes.Contains('1'))
                        {
                            hotSwapReady = true;
                            break;
                        }
                        await Task.Delay(35);
                    }

                    if (hotSwapReady && IsCurrentAttach(webView, generation))
                    {
                        IsWarmReady = true;
                    }
                }
            }
            finally
            {
                try { core.NavigationCompleted -= OnWarmNav; } catch { }
            }
        }
        catch (System.Runtime.InteropServices.COMException comEx)
            when (comEx.HResult == unchecked((int)0x80070578))
        {
            // Non-Default Win32 desktop; keep IsWarmReady = false safely and dispose broken control.
            CleanupFailedAttach(webView, generation);
        }
        catch
        {
            // Keep screen black and fall back cleanly if standby initialization fails.
            CleanupFailedAttach(webView, generation);
        }
    }

    public async Task ActivateWarmProfileAsync(RenderProfile profile)
    {
        if (_disposed || IsDisposed || !IsWarmReady || _webView?.CoreWebView2 is null)
        {
            return;
        }

        long activationGen = Interlocked.Increment(ref _activationGeneration);
        _sessionTimer.Restart();
        _osDisplayCurrentlyOff = false;
        _isStandbyMode = false;
        _processRecoveryAttempts = 0;
        _profile = profile;
        _webGpuFallbackAttempted = false;
        _revealed = false;
        _cloakPanel.Visible = true;
        _cloakPanel.BringToFront();

        Bounds = profile.Display.PhysicalBounds;
        TopMost = true;
        Show();
        BringToFront();
        _revealFallbackTimer.Stop();
        _revealFallbackTimer.Start();

        bool navigatedFresh = false;
        bool swapDone = false;
        bool postSwapOk = false;
        try
        {
            string queryJson = JsonSerializer.Serialize(profile.QueryString);
            string startRes = await _webView.CoreWebView2.ExecuteScriptAsync(
                $"window.__mcBeginHotSwap ? window.__mcBeginHotSwap({queryJson}) : 0");
            if (_disposed || IsDisposed || _isStandbyMode || Volatile.Read(ref _activationGeneration) != activationGen || _webView?.CoreWebView2 is null)
            {
                return;
            }
            if (int.TryParse(startRes.Trim(), out int expectedId) && expectedId > 0)
            {
                for (int attempt = 0; attempt < 250; attempt++)
                {
                    if (_disposed || IsDisposed || _isStandbyMode || Volatile.Read(ref _activationGeneration) != activationGen || _webView?.CoreWebView2 is null)
                    {
                        return;
                    }
                    string doneRes = await _webView.CoreWebView2.ExecuteScriptAsync("window.__mcHotSwapDoneId ?? 0");
                    if (_disposed || IsDisposed || _isStandbyMode || Volatile.Read(ref _activationGeneration) != activationGen || _webView?.CoreWebView2 is null)
                    {
                        return;
                    }
                    if (int.TryParse(doneRes.Trim(), out int doneId) && doneId >= expectedId)
                    {
                        swapDone = true;
                        break;
                    }
                    await Task.Delay(8);
                }
            }

            if (_disposed || IsDisposed || _isStandbyMode || Volatile.Read(ref _activationGeneration) != activationGen || _webView?.CoreWebView2 is null)
            {
                return;
            }

            if (!swapDone)
            {
                // In-place pipeline swap failed or timed out (e.g. asset decode error destroyed the old pipeline):
                // fall back to a full navigation; reveal is driven by firstFrame / the reveal fallback timer.
                navigatedFresh = await NavigateFreshAsync(profile);
                return;
            }

            string allowMediaJs = AllowMediaKeysPredicate?.Invoke() == true ? "true" : "false";
            string postScript =
                $"window.__mcAllowMediaKeys = {allowMediaJs}; " +
                $"if (window.__mcUpdateProtection) window.__mcUpdateProtection({profile.LiveProtectionJson}); " +
                "if (window.__mcResetInputGrace) window.__mcResetInputGrace(); " +
                "if (window.__mcSetPaused) window.__mcSetPaused(false);";
            await _webView.CoreWebView2.ExecuteScriptAsync(postScript);
            ApplyPendingWebAudioIfReady();
            if (_disposed || IsDisposed || _isStandbyMode || Volatile.Read(ref _activationGeneration) != activationGen)
            {
                return;
            }
            postSwapOk = true;
        }
        catch { }
        finally
        {
            long currentGen = Volatile.Read(ref _activationGeneration);
            if (CanRevealAfterWarmActivation(
                    swapDone,
                    postSwapOk,
                    navigatedFresh,
                    _disposed || IsDisposed,
                    _isStandbyMode,
                    activationGen,
                    currentGen) &&
                _webView?.CoreWebView2 is not null)
            {
                _revealFallbackTimer.Stop();
                RevealWebView();
            }
            else if (!navigatedFresh || _isStandbyMode || currentGen != activationGen)
            {
                // Do not reveal an uninitialized, deactivated, or failed WebView over the cloak panel.
                _revealFallbackTimer.Stop();
            }
        }
    }

    private async Task<bool> NavigateFreshAsync(RenderProfile profile)
    {
        var core = _webView?.CoreWebView2;
        if (_disposed || IsDisposed || _isStandbyMode || core is null)
        {
            return false;
        }

        long capturedActivationGen = Volatile.Read(ref _activationGeneration);
        try
        {
            if (!string.IsNullOrEmpty(_protectionScriptId))
            {
                core.RemoveScriptToExecuteOnDocumentCreated(_protectionScriptId);
                _protectionScriptId = null;
            }
            string scriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(
                ShaderProfileBuilder.BuildProtectionScript(profile, hideCursor: true));
            if (_disposed ||
                IsDisposed ||
                _isStandbyMode ||
                Volatile.Read(ref _activationGeneration) != capturedActivationGen ||
                _webView?.CoreWebView2 != core)
            {
                try { core.RemoveScriptToExecuteOnDocumentCreated(scriptId); } catch { }
                return false;
            }
            _protectionScriptId = scriptId;
            core.Navigate(profile.EngineUrl);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void DeactivateToStandby()
    {
        Interlocked.Increment(ref _activationGeneration);
        _isStandbyMode = true;
        _revealFallbackTimer.Stop();
        _revealed = false;
        if (_webView?.CoreWebView2 is not null)
        {
            try { _ = _webView.CoreWebView2.ExecuteScriptAsync("if (window.__mcSetPaused) window.__mcSetPaused(true);"); } catch { }
        }

        if (!_disposed && !IsDisposed)
        {
            _cloakPanel.Visible = true;
            _cloakPanel.BringToFront();
            TopMost = false;
            Hide();
        }
    }

    public Task AttachWebViewAsync(CoreWebView2Environment sharedEnvironment, RenderProfile profile) =>
        AttachWebViewCoreAsync(sharedEnvironment, profile, isRecovery: false);

    private async Task AttachWebViewCoreAsync(CoreWebView2Environment sharedEnvironment, RenderProfile profile, bool isRecovery)
    {
        if (_disposed || IsDisposed)
        {
            return;
        }

        _isStandbyMode = false;
        IsWarmReady = false;

        _sharedEnvironment = sharedEnvironment;
        _profile = profile;
        _revealed = false;
        _protectionScriptId = null;
        if (!isRecovery)
        {
            // Recovery re-attaches must not refill the crash budget, otherwise a crash-looping browser respawns forever.
            _sessionTimer.Restart();
            _webGpuFallbackAttempted = false;
            _processRecoveryAttempts = 0;
            _lastRecoveryUtc = DateTime.MinValue;
        }
        _revealFallbackTimer.Stop();
        _cloakPanel.Visible = true;
        _cloakPanel.BringToFront();

        DisposeWebViewOnly();
        long generation = Interlocked.Increment(ref _attachGeneration);

        var webView = new WinFormsWebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Color.Black
        };
        _webView = webView;
        Controls.Add(webView);
        _cloakPanel.BringToFront();

        try
        {
            await webView.EnsureCoreWebView2Async(sharedEnvironment);
            if (!IsCurrentAttach(webView, generation))
            {
                CleanupStaleWebView(webView);
                return;
            }

            var core = webView.CoreWebView2;
            try { core.IsMuted = _desiredMuted; } catch { }
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;

            core.SetVirtualHostNameToFolderMapping(
                ShaderProfileBuilder.VirtualHostName,
                _engineDir,
                CoreWebView2HostResourceAccessKind.Allow);

            core.WebMessageReceived += OnWebMessageReceived;
            core.NavigationCompleted += OnNavigationCompleted;
            core.ProcessFailed += OnProcessFailed;

            _protectionScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(
                ShaderProfileBuilder.BuildProtectionScript(_profile, hideCursor: true));
            if (!IsCurrentAttach(webView, generation) || webView.CoreWebView2 != core)
            {
                CleanupStaleWebView(webView);
                return;
            }

            core.Navigate(_profile.EngineUrl);
        }
        catch (System.Runtime.InteropServices.COMException comEx)
            when (comEx.HResult == unchecked((int)0x80070578))
        {
            // Expected on non-Default Win32 desktops (e.g. headless/sandboxed test sessions); keep black cloak safely.
            CleanupFailedAttach(webView, generation);
        }
        catch
        {
            // Keep screen black rather than crashing the screensaver
            CleanupFailedAttach(webView, generation);
        }
    }

    private bool IsCurrentAttach(WinFormsWebView2 webView, long generation) =>
        !_disposed &&
        !IsDisposed &&
        Volatile.Read(ref _attachGeneration) == generation &&
        ReferenceEquals(_webView, webView);

    private void CleanupStaleWebView(WinFormsWebView2 webView)
    {
        if (!ReferenceEquals(_webView, webView))
        {
            try { Controls.Remove(webView); } catch { }
            try { webView.Dispose(); } catch { }
        }
    }

    private void CleanupFailedAttach(WinFormsWebView2 webView, long generation)
    {
        if (Volatile.Read(ref _attachGeneration) == generation && ReferenceEquals(_webView, webView))
        {
            DisposeWebViewOnly();
        }
        else
        {
            CleanupStaleWebView(webView);
        }
    }

    public void DisposeWebViewOnly()
    {
        Interlocked.Increment(ref _attachGeneration);
        _revealFallbackTimer.Stop();
        if (_webView is not null)
        {
            var old = _webView;
            _webView = null;
            try
            {
                if (old.CoreWebView2 is not null)
                {
                    old.CoreWebView2.WebMessageReceived -= OnWebMessageReceived;
                    old.CoreWebView2.NavigationCompleted -= OnNavigationCompleted;
                    old.CoreWebView2.ProcessFailed -= OnProcessFailed;
                }
            }
            catch { }

            try
            {
                Controls.Remove(old);
                old.Dispose();
            }
            catch { }
        }

        if (!_disposed && !IsDisposed)
        {
            _cloakPanel.Visible = true;
            _cloakPanel.BringToFront();
        }
    }

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (_disposed || IsDisposed || _osDisplayCurrentlyOff)
        {
            return;
        }

        if (e.IsSuccess && !_revealed && !_isStandbyMode)
        {
            _revealFallbackTimer.Start();
            ApplyPendingWebAudioIfReady();
        }
    }

    public void SetWebViewMuted(bool muted)
    {
        _desiredMuted = muted;
        void Apply()
        {
            if (_disposed || IsDisposed)
            {
                return;
            }
            try
            {
                if (_webView?.CoreWebView2 is not null)
                {
                    _webView.CoreWebView2.IsMuted = muted;
                }
            }
            catch { }
        }

        if (InvokeRequired)
        {
            try { BeginInvoke(new Action(Apply)); } catch { }
        }
        else
        {
            Apply();
        }
    }

    public Task ConfigureWebAudioAsync(bool enabled, string mode, string preset, string stemUrl, double volume)
    {
        _pendingWebAudioConfigJson = JsonSerializer.Serialize(new
        {
            enabled,
            mode,
            preset,
            stemUrl,
            volume
        });

        ApplyPendingWebAudioIfReady();
        return Task.CompletedTask;
    }

    private void ApplyPendingWebAudioIfReady()
    {
        string? cfgJson = _pendingWebAudioConfigJson;
        bool allowMedia = AllowMediaKeysPredicate?.Invoke() == true;

        void Apply()
        {
            if (_disposed || IsDisposed || _isStandbyMode || _osDisplayCurrentlyOff || _webView?.CoreWebView2 is null)
            {
                return;
            }
            try
            {
                _webView.CoreWebView2.IsMuted = _desiredMuted;
                string script = $"window.__mcAllowMediaKeys = {(allowMedia ? "true" : "false")};";
                if (!string.IsNullOrEmpty(cfgJson))
                {
                    script += $" if (window.__mcConfigureAudio) window.__mcConfigureAudio({cfgJson});";
                }
                _ = _webView.CoreWebView2.ExecuteScriptAsync(script);
            }
            catch { }
        }

        if (InvokeRequired)
        {
            try { BeginInvoke(new Action(Apply)); } catch { }
        }
        else
        {
            Apply();
        }
    }

    internal void PushAudioEnvelope(CoreAudioController.AudioEnvelopeSnapshot snap, double strength, double maxBloom)
    {
        void Apply()
        {
            if (_disposed || IsDisposed || _isStandbyMode || _osDisplayCurrentlyOff || _webView?.CoreWebView2 is null)
            {
                return;
            }
            try
            {
                string payload = JsonSerializer.Serialize(new
                {
                    active = snap.Active,
                    bass = Math.Round(snap.Bass, 4),
                    mid = Math.Round(snap.Mid, 4),
                    onset = Math.Round(snap.Onset, 4),
                    strength = Math.Round(strength, 3),
                    maxBloom = Math.Round(maxBloom, 3)
                });
                _ = _webView.CoreWebView2.ExecuteScriptAsync(
                    $"if (window.__mcUpdateAudioEnvelope) window.__mcUpdateAudioEnvelope({payload});");
            }
            catch { }
        }

        if (InvokeRequired)
        {
            try { BeginInvoke(new Action(Apply)); } catch { }
        }
        else
        {
            Apply();
        }
    }

    public void UpdateNowPlayingHud(bool visible, string text)
    {
        void Apply()
        {
            if (_disposed || IsDisposed || _isStandbyMode || _osDisplayCurrentlyOff || _webView?.CoreWebView2 is null)
            {
                return;
            }
            try
            {
                string payload = JsonSerializer.Serialize(new { visible, text });
                _ = _webView.CoreWebView2.ExecuteScriptAsync(
                    $"if (window.__mcUpdateNowPlaying) window.__mcUpdateNowPlaying({payload});");
            }
            catch { }
        }

        if (InvokeRequired)
        {
            try { BeginInvoke(new Action(Apply)); } catch { }
        }
        else
        {
            Apply();
        }
    }

    public void ResetAudioEffectsOnStandby()
    {
        _pendingWebAudioConfigJson = null;
        void Apply()
        {
            if (_disposed || IsDisposed || _webView?.CoreWebView2 is null)
            {
                return;
            }
            try
            {
                _webView.CoreWebView2.IsMuted = true;
                _ = _webView.CoreWebView2.ExecuteScriptAsync(
                    "if (window.__mcConfigureAudio) window.__mcConfigureAudio({ enabled: false, mode: 'off' }); " +
                    "if (window.__mcUpdateAudioEnvelope) window.__mcUpdateAudioEnvelope({ active: false }); " +
                    "if (window.__mcUpdateNowPlaying) window.__mcUpdateNowPlaying({ visible: false, text: '' });");
            }
            catch { }
        }

        if (InvokeRequired)
        {
            try { BeginInvoke(new Action(Apply)); } catch { }
        }
        else
        {
            Apply();
        }
    }

    public void ReassertTopMostNoActivate()
    {
        void Apply()
        {
            if (_disposed || IsDisposed || _isStandbyMode || !IsHandleCreated)
            {
                return;
            }
            try
            {
                NativeWin32.SetWindowPos(
                    Handle,
                    NativeWin32.HWND_TOPMOST,
                    0,
                    0,
                    0,
                    0,
                    NativeWin32.SWP_NOMOVE | NativeWin32.SWP_NOSIZE | NativeWin32.SWP_NOACTIVATE);
            }
            catch { }
        }

        if (InvokeRequired)
        {
            try { BeginInvoke(new Action(Apply)); } catch { }
        }
        else
        {
            Apply();
        }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_disposed || IsDisposed)
        {
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            if (!doc.RootElement.TryGetProperty("type", out var typeProp))
            {
                return;
            }

            string? msgType = typeProp.GetString();
            if (msgType == "firstFrame")
            {
                _revealFallbackTimer.Stop();
                RevealWebView();
            }
            else if (msgType == "userInput")
            {
                UserInputDetected?.Invoke();
            }
            else if (msgType == "jsError" &&
                     !_webGpuFallbackAttempted &&
                     string.Equals(_profile.Renderer, "webgpu", StringComparison.OrdinalIgnoreCase))
            {
                _webGpuFallbackAttempted = true;
                try { BeginInvoke(new Action(() => _ = FallbackToReglAsync())); } catch { }
            }
            else if (msgType == "contextLost")
            {
                if (_isStandbyMode || _osDisplayCurrentlyOff)
                {
                    IsWarmReady = false;
                    DisposeWebViewOnly();
                    return;
                }

                if (!TryConsumeRecoveryBudget())
                {
                    return;
                }

                _revealFallbackTimer.Stop();
                _revealed = false;
                _cloakPanel.Visible = true;
                _cloakPanel.BringToFront();
                try { BeginInvoke(new Action(() => _ = RecoverContextLostAsync())); } catch { }
            }
        }
        catch { }
    }

    private bool TryConsumeRecoveryBudget()
    {
        var now = DateTime.UtcNow;
        if (now - _lastRecoveryUtc > RecoveryBudgetWindow)
        {
            _processRecoveryAttempts = 0;
        }

        if (_processRecoveryAttempts >= MaxProcessRecoveryAttempts)
        {
            return false;
        }

        _processRecoveryAttempts++;
        _lastRecoveryUtc = now;
        return true;
    }

    private async Task RecoverContextLostAsync()
    {
        if (_disposed || IsDisposed || _isStandbyMode || _osDisplayCurrentlyOff)
        {
            return;
        }

        try
        {
            if (await NavigateFreshAsync(_profile))
            {
                return;
            }

            if (!_disposed && !IsDisposed)
            {
                var env = _sharedEnvironment ?? await WebViewEnvironmentHost.GetSharedEnvironmentAsync(_profile.PowerProfile);
                if (!_disposed && !IsDisposed)
                {
                    await AttachWebViewCoreAsync(env, _profile, isRecovery: true);
                }
            }
        }
        catch { }
    }

    private async Task FallbackToReglAsync()
    {
        if (_disposed || IsDisposed || _webView?.CoreWebView2 is null)
        {
            return;
        }

        try
        {
            var cfg = SessionConfig?.Clone() ?? SaverConfig.Load();
            _profile = ShaderProfileBuilder.Build(cfg, _profile.Display, _profile.PowerProfile, rendererOverride: "regl");
            await NavigateFreshAsync(_profile);
        }
        catch { }
    }

    public void PauseForDisplaySleep()
    {
        _revealFallbackTimer.Stop();
        _revealed = false;
        if (_webView?.CoreWebView2 is not null)
        {
            try { _ = _webView.CoreWebView2.ExecuteScriptAsync("if (window.__mcSetPaused) window.__mcSetPaused(true);"); } catch { }
        }
        if (!_disposed && !IsDisposed)
        {
            _cloakPanel.Visible = true;
            _cloakPanel.BringToFront();
        }
    }

    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        if (_disposed || IsDisposed)
        {
            return;
        }

        var action = ClassifyProcessFailure(e.ProcessFailedKind);
        if (action == ProcessRecoveryAction.Ignore)
        {
            return;
        }

        _revealFallbackTimer.Stop();
        _revealed = false;
        _cloakPanel.Visible = true;
        _cloakPanel.BringToFront();

        if (action == ProcessRecoveryAction.RecreateWebView)
        {
            // Instance-guarded: sibling forms reporting the same crash must not evict an already-recreated environment.
            WebViewEnvironmentHost.InvalidateEnvironment(_profile.PowerProfile, _sharedEnvironment);
        }

        if (_isStandbyMode || _osDisplayCurrentlyOff)
        {
            IsWarmReady = false;
            DisposeWebViewOnly();
            return;
        }

        if (!TryConsumeRecoveryBudget())
        {
            return;
        }

        try
        {
            BeginInvoke(new Action(() => _ = RecoverProcessAsync(action)));
        }
        catch { }
    }

    private async Task RecoverProcessAsync(ProcessRecoveryAction action)
    {
        if (_disposed || IsDisposed || _osDisplayCurrentlyOff)
        {
            return;
        }

        try
        {
            await Task.Delay(action == ProcessRecoveryAction.RecreateWebView ? 500 : 400);
            if (_disposed || IsDisposed || _osDisplayCurrentlyOff)
            {
                return;
            }

            if (action == ProcessRecoveryAction.Reload && _webView?.CoreWebView2 is not null)
            {
                try
                {
                    _webView.CoreWebView2.Reload();
                    return;
                }
                catch
                {
                    // CoreWebView2 may have transitioned to closed/invalid; fall back to full re-attach.
                }
            }

            var env = await WebViewEnvironmentHost.GetSharedEnvironmentAsync(_profile.PowerProfile);
            if (!_disposed && !IsDisposed)
            {
                await AttachWebViewCoreAsync(env, _profile, isRecovery: true);
            }
        }
        catch
        {
            // Keep form cleanly black-cloaked if recovery throws
        }
    }

    private void RevealWebView()
    {
        if (_disposed || IsDisposed || _revealed || _isStandbyMode)
        {
            return;
        }

        _revealed = true;
        _cloakPanel.Visible = false;
    }

    protected override void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            _disposed = true;
            Interlocked.Increment(ref _attachGeneration);
            Interlocked.Increment(ref _activationGeneration);
            if (disposing)
            {
                DisposeWebViewOnly();
                _revealFallbackTimer.Dispose();
                _cloakPanel.Dispose();
            }
        }
        UnregisterDisplayPowerNotifications();
        base.Dispose(disposing);
    }
}
