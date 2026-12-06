using Microsoft.Web.WebView2.Core;

namespace MatrixCalmonical;

public sealed class FullscreenTestPool : IDisposable
{
    private readonly object _sync = new();
    private readonly List<SaverForm> _forms = [];
    private IReadOnlyList<DisplayDescriptor>? _pendingDisplays;
    private string? _pendingEngineDir;
    private bool _pendingRewarm;
    private bool _warming;
    private bool _disposed;
    private int _generation;

    public bool IsWarmed
    {
        get
        {
            lock (_sync)
            {
                return !_disposed && _forms.Count > 0 && _forms.All(f => !f.IsDisposed && f.IsWarmReady);
            }
        }
    }

    public IReadOnlyList<SaverForm> Forms
    {
        get
        {
            lock (_sync)
            {
                return _forms.ToArray();
            }
        }
    }

    public event Action? WarmedChanged;

    public void Reset()
    {
        List<SaverForm> toDispose;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }
            _generation++;
            _pendingRewarm = false;
            _pendingDisplays = null;
            _pendingEngineDir = null;
            toDispose = DetachFormsLocked();
        }
        DisposeForms(toDispose);
    }

    public async Task WarmInBackgroundAsync(
        IReadOnlyList<DisplayDescriptor> displays,
        string engineDir,
        bool forceRewarm = false)
    {
        int startGeneration;
        List<SaverForm>? preClear = null;
        lock (_sync)
        {
            if (_disposed || displays.Count == 0)
            {
                return;
            }

            if (_warming)
            {
                if (forceRewarm)
                {
                    _generation++;
                    _pendingRewarm = true;
                    _pendingDisplays = displays;
                    _pendingEngineDir = engineDir;
                }
                return;
            }

            if (forceRewarm)
            {
                _generation++;
                preClear = DetachFormsLocked();
            }
            else if (!_disposed && _forms.Count > 0 && _forms.All(f => !f.IsDisposed && f.IsWarmReady))
            {
                return;
            }

            _warming = true;
            startGeneration = _generation;
        }

        if (preClear is not null)
        {
            DisposeForms(preClear);
        }

        try
        {
            var currentDisplays = displays;
            string currentEngineDir = engineDir;
            int passGeneration = startGeneration;

            while (true)
            {
                lock (_sync)
                {
                    if (_disposed || currentDisplays.Count == 0)
                    {
                        return;
                    }
                    _pendingRewarm = false;
                    _pendingDisplays = null;
                    _pendingEngineDir = null;
                }

                try
                {
                    var warmupConfig = new SaverConfig();
                    warmupConfig.ApplyPresetDefaults("operator");
                    warmupConfig.Renderer = "regl";

                    var sharedEnv = await WebViewEnvironmentHost.GetSharedEnvironmentAsync(EffectivePowerProfile.HighPerf);

                    List<SaverForm> oldForms;
                    var batchForms = new List<SaverForm>(currentDisplays.Count);
                    var tasks = new List<Task>(currentDisplays.Count);

                    lock (_sync)
                    {
                        if (_disposed || _generation != passGeneration)
                        {
                            goto CheckPending;
                        }
                        oldForms = DetachFormsLocked();
                    }

                    DisposeForms(oldForms);

                    foreach (var d in currentDisplays)
                    {
                        var profile = ShaderProfileBuilder.Build(
                            warmupConfig,
                            d,
                            EffectivePowerProfile.HighPerf,
                            preload: true,
                            paused: true);
                        var form = new SaverForm(currentEngineDir, profile);
                        batchForms.Add(form);
                    }

                    lock (_sync)
                    {
                        if (_disposed || _generation != passGeneration)
                        {
                            DisposeForms(batchForms);
                            goto CheckPending;
                        }
                        _forms.AddRange(batchForms);
                    }

                    foreach (var form in batchForms)
                    {
                        var profile = ShaderProfileBuilder.Build(
                            warmupConfig,
                            form.Display,
                            EffectivePowerProfile.HighPerf,
                            preload: true,
                            paused: true);
                        tasks.Add(form.WarmStandbyAsync(sharedEnv, profile));
                    }

                    await Task.WhenAll(tasks);

                    bool notify = false;
                    lock (_sync)
                    {
                        notify = !_disposed &&
                                 _generation == passGeneration &&
                                 !_pendingRewarm &&
                                 _forms.Count > 0 &&
                                 _forms.All(f => !f.IsDisposed && f.IsWarmReady);
                    }
                    if (notify)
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

            CheckPending:
                List<SaverForm>? pendingClear = null;
                lock (_sync)
                {
                    if (_disposed || !_pendingRewarm || _pendingDisplays is null || _pendingEngineDir is null)
                    {
                        break;
                    }

                    currentDisplays = _pendingDisplays;
                    currentEngineDir = _pendingEngineDir;
                    passGeneration = _generation;
                    pendingClear = DetachFormsLocked();
                }
                DisposeForms(pendingClear);
            }
        }
        finally
        {
            lock (_sync)
            {
                _warming = false;
            }
        }
    }

    public bool CanServe(SaverConfig config, IReadOnlyList<DisplayDescriptor> displays)
    {
        lock (_sync)
        {
            if (_disposed ||
                _forms.Count == 0 ||
                !_forms.All(f => !f.IsDisposed && f.IsWarmReady) ||
                ShaderProfileBuilder.ResolvePowerProfile(config) != EffectivePowerProfile.HighPerf ||
                !string.Equals(config.Renderer, "regl", StringComparison.OrdinalIgnoreCase) ||
                displays.Count != _forms.Count)
            {
                return false;
            }

            for (int i = 0; i < displays.Count; i++)
            {
                var warmed = _forms[i].Display;
                var current = displays[i];
                if (warmed.MonitorKey != current.MonitorKey ||
                    warmed.PhysicalBounds != current.PhysicalBounds ||
                    warmed.PanelTech != current.PanelTech ||
                    warmed.HdrActive != current.HdrActive ||
                    Math.Abs(warmed.SdrWhiteNits - current.SdrWhiteNits) > 1e-3 ||
                    !string.Equals(warmed.ClassificationSource, current.ClassificationSource, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }
    }

    internal void SeedFormsForTest(IEnumerable<SaverForm> forms)
    {
        lock (_sync)
        {
            _forms.Clear();
            _forms.AddRange(forms);
        }
    }

    private List<SaverForm> DetachFormsLocked()
    {
        var copy = _forms.ToList();
        _forms.Clear();
        return copy;
    }

    private void ClearForms()
    {
        List<SaverForm> toDispose;
        lock (_sync)
        {
            toDispose = DetachFormsLocked();
        }
        DisposeForms(toDispose);
    }

    private static void DisposeForms(List<SaverForm> forms)
    {
        foreach (var f in forms)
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
    }

    public void Dispose()
    {
        List<SaverForm> toDispose;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _generation++;
            _pendingRewarm = false;
            _pendingDisplays = null;
            _pendingEngineDir = null;
            toDispose = DetachFormsLocked();
        }
        DisposeForms(toDispose);
    }
}
