using Microsoft.Web.WebView2.Core;

namespace MatrixCanonical;

public sealed class FullscreenTestPool : IDisposable
{
    private readonly List<SaverForm> _forms = [];
    private IReadOnlyList<DisplayDescriptor>? _pendingDisplays;
    private string? _pendingEngineDir;
    private bool _pendingRewarm;
    private bool _warming;
    private bool _disposed;

    public bool IsWarmed => !_disposed && _forms.Count > 0 && _forms.All(f => !f.IsDisposed && f.IsWarmReady);
    public IReadOnlyList<SaverForm> Forms => _forms;

    public event Action? WarmedChanged;

    public void Reset()
    {
        if (_disposed)
        {
            return;
        }
        _pendingRewarm = false;
        _pendingDisplays = null;
        _pendingEngineDir = null;
        ClearForms();
    }

    public async Task WarmInBackgroundAsync(
        IReadOnlyList<DisplayDescriptor> displays,
        string engineDir,
        bool forceRewarm = false)
    {
        if (_disposed || displays.Count == 0)
        {
            return;
        }

        if (_warming)
        {
            if (forceRewarm)
            {
                _pendingRewarm = true;
                _pendingDisplays = displays;
                _pendingEngineDir = engineDir;
            }
            return;
        }

        if (forceRewarm)
        {
            ClearForms();
        }
        else if (IsWarmed)
        {
            return;
        }

        _warming = true;
        try
        {
            var currentDisplays = displays;
            string currentEngineDir = engineDir;

            while (!_disposed && currentDisplays.Count > 0)
            {
                _pendingRewarm = false;
                _pendingDisplays = null;
                _pendingEngineDir = null;

                try
                {
                    var warmupConfig = new SaverConfig();
                    warmupConfig.ApplyPresetDefaults("operator");
                    warmupConfig.Renderer = "regl";

                    var sharedEnv = await WebViewEnvironmentHost.GetSharedEnvironmentAsync(EffectivePowerProfile.HighPerf);
                    if (_disposed)
                    {
                        return;
                    }

                    ClearForms();
                    var tasks = new List<Task>(currentDisplays.Count);
                    foreach (var d in currentDisplays)
                    {
                        var profile = ShaderProfileBuilder.Build(
                            warmupConfig,
                            d,
                            EffectivePowerProfile.HighPerf,
                            preload: true,
                            paused: true);
                        var form = new SaverForm(currentEngineDir, profile);
                        _forms.Add(form);
                        tasks.Add(form.WarmStandbyAsync(sharedEnv, profile));
                    }

                    await Task.WhenAll(tasks);
                    if (!_disposed && !_pendingRewarm && IsWarmed)
                    {
                        WarmedChanged?.Invoke();
                    }
                }
                catch (System.Runtime.InteropServices.COMException comEx)
                    when (comEx.HResult == unchecked((int)0x80070578))
                {
                    // Headless desktop fallback: dispose partial forms quietly.
                    ClearForms();
                }
                catch
                {
                    ClearForms();
                }

                if (_disposed || !_pendingRewarm || _pendingDisplays is null || _pendingEngineDir is null)
                {
                    break;
                }

                currentDisplays = _pendingDisplays;
                currentEngineDir = _pendingEngineDir;
                ClearForms();
            }
        }
        finally
        {
            _warming = false;
        }
    }

    public bool CanServe(SaverConfig config, IReadOnlyList<DisplayDescriptor> displays)
    {
        if (!IsWarmed ||
            ShaderProfileBuilder.ResolvePowerProfile(config) != EffectivePowerProfile.HighPerf ||
            !string.Equals(config.Renderer, "regl", StringComparison.OrdinalIgnoreCase) ||
            displays.Count != _forms.Count)
        {
            return false;
        }

        for (int i = 0; i < displays.Count; i++)
        {
            if (_forms[i].Display.MonitorKey != displays[i].MonitorKey ||
                _forms[i].Display.PhysicalBounds != displays[i].PhysicalBounds)
            {
                return false;
            }
        }

        return true;
    }

    private void ClearForms()
    {
        foreach (var f in _forms)
        {
            try
            {
                f.DisposeWebViewOnly();
                if (!f.IsDisposed)
                {
                    f.Close();
                    f.Dispose();
                }
            }
            catch { }
        }
        _forms.Clear();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ClearForms();
    }
}
