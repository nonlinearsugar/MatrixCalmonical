using Microsoft.Web.WebView2.Core;

namespace MatrixCanonical;

public sealed class FullscreenTestPool : IDisposable
{
    private readonly List<SaverForm> _forms = [];
    private bool _warming;
    private bool _disposed;

    public bool IsWarmed => !_disposed && _forms.Count > 0 && _forms.All(f => !f.IsDisposed && f.IsWarmReady);
    public IReadOnlyList<SaverForm> Forms => _forms;

    public event Action? WarmedChanged;

    public async Task WarmInBackgroundAsync(IReadOnlyList<DisplayDescriptor> displays, string engineDir)
    {
        if (_disposed || _warming || IsWarmed || displays.Count == 0)
        {
            return;
        }

        _warming = true;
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
            var tasks = new List<Task>(displays.Count);
            foreach (var d in displays)
            {
                var profile = ShaderProfileBuilder.Build(
                    warmupConfig,
                    d,
                    EffectivePowerProfile.HighPerf,
                    preload: true,
                    paused: true);
                var form = new SaverForm(engineDir, profile);
                _forms.Add(form);
                tasks.Add(form.WarmStandbyAsync(sharedEnv, profile));
            }

            await Task.WhenAll(tasks);
            if (!_disposed && IsWarmed)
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
