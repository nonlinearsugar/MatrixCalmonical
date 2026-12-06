using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using WinFormsWebView2 = Microsoft.Web.WebView2.WinForms.WebView2;

namespace MatrixCanonical;

public enum ProcessRecoveryAction
{
    Ignore,
    Reload,
    RecreateWebView
}

public sealed class SaverForm : Form
{
    private const int MaxProcessRecoveryAttempts = 2;
    private static readonly TimeSpan RecoveryBudgetWindow = TimeSpan.FromSeconds(60);

    private readonly string _engineDir;
    private readonly Panel _cloakPanel;
    private readonly System.Windows.Forms.Timer _revealFallbackTimer;

    private WinFormsWebView2? _webView;
    private CoreWebView2Environment? _sharedEnvironment;
    private RenderProfile _profile;
    private string? _protectionScriptId;
    private bool _webGpuFallbackAttempted;
    private int _processRecoveryAttempts;
    private DateTime _lastRecoveryUtc = DateTime.MinValue;
    private bool _revealed;
    private bool _disposed;
    private bool _isStandbyMode;

    public bool IsWarmReady { get; private set; }
    public DisplayDescriptor Display => _profile.Display;
    public event Action? UserInputDetected;

    /// <summary>
    /// In-memory configuration of the running session. Used for renderer fallback so unsaved /c test settings are
    /// honored instead of re-reading config.json from disk.
    /// </summary>
    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public SaverConfig? SessionConfig { get; set; }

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
        _cloakPanel.MouseDown += (_, _) => UserInputDetected?.Invoke();
        Controls.Add(_cloakPanel);

        KeyDown += (_, _) => UserInputDetected?.Invoke();
        MouseDown += (_, _) => UserInputDetected?.Invoke();

        _revealFallbackTimer = new System.Windows.Forms.Timer { Interval = 2500 };
        _revealFallbackTimer.Tick += (_, _) =>
        {
            _revealFallbackTimer.Stop();
            RevealWebView();
        };
    }

    protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified)
    {
        // Keep physical pixel bounds exact across mixed-DPI monitors
        var b = _profile.Display.PhysicalBounds;
        base.SetBoundsCore(b.X, b.Y, b.Width, b.Height, BoundsSpecified.All);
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
            if (_disposed || IsDisposed || _webView != webView)
            {
                return;
            }

            var core = webView.CoreWebView2;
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
                    !_disposed &&
                    !IsDisposed &&
                    _webView == webView)
                {
                    IsWarmReady = true;
                }
            }
            finally
            {
                core.NavigationCompleted -= OnWarmNav;
            }
        }
        catch (System.Runtime.InteropServices.COMException comEx)
            when (comEx.HResult == unchecked((int)0x80070578))
        {
            // Non-Default Win32 desktop; keep IsWarmReady = false safely.
        }
        catch
        {
            // Keep screen black and fall back cleanly if standby initialization fails.
        }
    }

    public async Task ActivateWarmProfileAsync(RenderProfile profile)
    {
        if (_disposed || IsDisposed || !IsWarmReady || _webView?.CoreWebView2 is null)
        {
            return;
        }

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
        try
        {
            string queryJson = JsonSerializer.Serialize(profile.QueryString);
            string startRes = await _webView.CoreWebView2.ExecuteScriptAsync(
                $"window.__mcBeginHotSwap ? window.__mcBeginHotSwap({queryJson}) : 0");
            bool swapDone = false;
            if (int.TryParse(startRes.Trim(), out int expectedId) && expectedId > 0)
            {
                for (int attempt = 0; attempt < 250; attempt++)
                {
                    if (_webView?.CoreWebView2 is null)
                    {
                        return;
                    }
                    string doneRes = await _webView.CoreWebView2.ExecuteScriptAsync("window.__mcHotSwapDoneId ?? 0");
                    if (int.TryParse(doneRes.Trim(), out int doneId) && doneId >= expectedId)
                    {
                        swapDone = true;
                        break;
                    }
                    await Task.Delay(8);
                }
            }

            if (!swapDone)
            {
                // In-place pipeline swap failed or timed out (e.g. asset decode error destroyed the old pipeline):
                // fall back to a full navigation; reveal is driven by firstFrame / the reveal fallback timer.
                navigatedFresh = await NavigateFreshAsync(profile);
                return;
            }

            if (_webView?.CoreWebView2 is null)
            {
                return;
            }

            string postScript =
                $"if (window.__mcUpdateProtection) window.__mcUpdateProtection({profile.LiveProtectionJson}); " +
                "if (window.__mcResetInputGrace) window.__mcResetInputGrace(); " +
                "if (window.__mcSetPaused) window.__mcSetPaused(false);";
            await _webView.CoreWebView2.ExecuteScriptAsync(postScript);
        }
        catch { }
        finally
        {
            if (!navigatedFresh)
            {
                _revealFallbackTimer.Stop();
                RevealWebView();
            }
        }
    }

    private async Task<bool> NavigateFreshAsync(RenderProfile profile)
    {
        var core = _webView?.CoreWebView2;
        if (_disposed || IsDisposed || core is null)
        {
            return false;
        }

        try
        {
            if (!string.IsNullOrEmpty(_protectionScriptId))
            {
                core.RemoveScriptToExecuteOnDocumentCreated(_protectionScriptId);
                _protectionScriptId = null;
            }
            _protectionScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(
                ShaderProfileBuilder.BuildProtectionScript(profile, hideCursor: true));
            if (_disposed || IsDisposed || _webView?.CoreWebView2 != core)
            {
                return false;
            }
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
            _webGpuFallbackAttempted = false;
            _processRecoveryAttempts = 0;
            _lastRecoveryUtc = DateTime.MinValue;
        }
        _revealFallbackTimer.Stop();
        _cloakPanel.Visible = true;
        _cloakPanel.BringToFront();

        DisposeWebViewOnly();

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
            if (_disposed || IsDisposed || _webView != webView)
            {
                return;
            }

            var core = webView.CoreWebView2;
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

            core.Navigate(_profile.EngineUrl);
        }
        catch (System.Runtime.InteropServices.COMException comEx)
            when (comEx.HResult == unchecked((int)0x80070578))
        {
            // Expected on non-Default Win32 desktops (e.g. headless/sandboxed test sessions); keep black cloak safely.
        }
        catch
        {
            // Keep screen black rather than crashing the screensaver
        }
    }

    public void DisposeWebViewOnly()
    {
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
        if (_disposed || IsDisposed)
        {
            return;
        }

        if (e.IsSuccess && !_revealed && !_isStandbyMode)
        {
            _revealFallbackTimer.Start();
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
                BeginInvoke(new Action(() => _ = FallbackToReglAsync()));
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

        if (_isStandbyMode)
        {
            IsWarmReady = false;
            DisposeWebViewOnly();
            return;
        }

        var now = DateTime.UtcNow;
        if (now - _lastRecoveryUtc > RecoveryBudgetWindow)
        {
            _processRecoveryAttempts = 0;
        }

        if (_processRecoveryAttempts >= MaxProcessRecoveryAttempts)
        {
            return;
        }

        _processRecoveryAttempts++;
        _lastRecoveryUtc = now;

        try
        {
            BeginInvoke(new Action(() => _ = RecoverProcessAsync(action)));
        }
        catch { }
    }

    private async Task RecoverProcessAsync(ProcessRecoveryAction action)
    {
        if (_disposed || IsDisposed)
        {
            return;
        }

        try
        {
            await Task.Delay(action == ProcessRecoveryAction.RecreateWebView ? 500 : 400);
            if (_disposed || IsDisposed)
            {
                return;
            }

            if (action == ProcessRecoveryAction.Reload && _webView?.CoreWebView2 is not null)
            {
                _webView.CoreWebView2.Reload();
                return;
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
        if (_disposed || IsDisposed || _revealed)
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
            if (disposing)
            {
                DisposeWebViewOnly();
                _revealFallbackTimer.Dispose();
                _cloakPanel.Dispose();
            }
        }
        base.Dispose(disposing);
    }
}
