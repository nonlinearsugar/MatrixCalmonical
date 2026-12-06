using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using WinFormsWebView2 = Microsoft.Web.WebView2.WinForms.WebView2;

namespace MatrixCanonical;

public sealed class SaverForm : Form
{
    private const int MaxProcessRecoveryAttempts = 2;

    private readonly string _engineDir;
    private readonly Panel _cloakPanel;
    private readonly System.Windows.Forms.Timer _revealFallbackTimer;

    private WinFormsWebView2? _webView;
    private CoreWebView2Environment? _sharedEnvironment;
    private RenderProfile _profile;
    private string? _protectionScriptId;
    private bool _webGpuFallbackAttempted;
    private int _processRecoveryAttempts;
    private bool _revealed;
    private bool _disposed;
    private bool _isStandbyMode;

    public bool IsWarmReady { get; private set; }
    public DisplayDescriptor Display => _profile.Display;
    public event Action? UserInputDetected;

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

        try
        {
            string queryJson = JsonSerializer.Serialize(profile.QueryString);
            string startRes = await _webView.CoreWebView2.ExecuteScriptAsync(
                $"window.__mcBeginHotSwap ? window.__mcBeginHotSwap({queryJson}) : 0");
            if (int.TryParse(startRes.Trim(), out int expectedId) && expectedId > 0)
            {
                for (int attempt = 0; attempt < 250; attempt++)
                {
                    string doneRes = await _webView.CoreWebView2.ExecuteScriptAsync("window.__mcHotSwapDoneId ?? 0");
                    if (int.TryParse(doneRes.Trim(), out int doneId) && doneId >= expectedId)
                    {
                        break;
                    }
                    await Task.Delay(8);
                }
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
            _revealFallbackTimer.Stop();
            RevealWebView();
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

    public async Task AttachWebViewAsync(CoreWebView2Environment sharedEnvironment, RenderProfile profile)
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
        _webGpuFallbackAttempted = false;
        _processRecoveryAttempts = 0;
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
                _processRecoveryAttempts = 0;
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
            var cfg = SaverConfig.Load();
            _profile = ShaderProfileBuilder.Build(cfg, _profile.Display, _profile.PowerProfile, rendererOverride: "regl");
            if (!string.IsNullOrEmpty(_protectionScriptId))
            {
                _webView.CoreWebView2.RemoveScriptToExecuteOnDocumentCreated(_protectionScriptId);
            }
            _protectionScriptId = await _webView.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(
                ShaderProfileBuilder.BuildProtectionScript(_profile, hideCursor: true));
            _webView.CoreWebView2.Navigate(_profile.EngineUrl);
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

        _revealFallbackTimer.Stop();
        _revealed = false;
        _cloakPanel.Visible = true;
        _cloakPanel.BringToFront();

        if (_isStandbyMode)
        {
            IsWarmReady = false;
            DisposeWebViewOnly();
            return;
        }

        if (_processRecoveryAttempts >= MaxProcessRecoveryAttempts)
        {
            return;
        }

        _processRecoveryAttempts++;
        var kind = e.ProcessFailedKind;
        if (kind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
        {
            WebViewEnvironmentHost.InvalidateEnvironment(_profile.PowerProfile);
        }

        try
        {
            BeginInvoke(new Action(() => _ = RecoverProcessAsync(kind)));
        }
        catch { }
    }

    private async Task RecoverProcessAsync(CoreWebView2ProcessFailedKind kind)
    {
        if (_disposed || IsDisposed)
        {
            return;
        }

        try
        {
            await Task.Delay(kind == CoreWebView2ProcessFailedKind.BrowserProcessExited ? 500 : 400);
            if (_disposed || IsDisposed)
            {
                return;
            }

            if (kind != CoreWebView2ProcessFailedKind.BrowserProcessExited &&
                kind is CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.FrameRenderProcessExited &&
                _webView?.CoreWebView2 is not null)
            {
                _webView.CoreWebView2.Reload();
                return;
            }

            var env = _sharedEnvironment;
            if (kind == CoreWebView2ProcessFailedKind.BrowserProcessExited || env is null)
            {
                env = await WebViewEnvironmentHost.GetSharedEnvironmentAsync(_profile.PowerProfile);
            }

            if (!_disposed && !IsDisposed)
            {
                await AttachWebViewAsync(env, _profile);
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
