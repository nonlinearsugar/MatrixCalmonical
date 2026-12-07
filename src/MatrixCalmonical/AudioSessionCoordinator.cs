namespace MatrixCalmonical;

/// <summary>
/// Coordinates 100% local, primary-monitor-only screensaver audio (Tag-Indexed Local Music Library, Bundled 5-Track
/// CC0 1.0 Suite, and 0 KB Procedural Web Audio Synth), Windows Core Audio active-sound suppression, OS display-sleep
/// immediate audio cutoff, 30 Hz OLED-clamped WASAPI Loopback beat-reactivity, and the OLED-orbiting CRT "NOW PLAYING" HUD.
/// </summary>
internal sealed class AudioSessionCoordinator : IDisposable
{
    private readonly SaverConfig _config;
    private readonly IReadOnlyList<SaverForm> _forms;
    private readonly SaverForm? _primaryForm;
    private readonly CancellationTokenSource _cts = new();
    private readonly SmtcMediaBridge _smtc = new();
    private readonly LocalByoaPlayer _byoa = new();
    private CoreAudioController.WasapiLoopbackAnalyzer? _loopback;
    private System.Windows.Forms.Timer? _telemetryTimer;
    private int _tickCounter;
    private string? _activeStaticHudLine;
    private volatile bool _mediaKeysAllowed;
    private int _pausedForSleep;
    private int _disposed;

    public bool AllowMediaKeyPassthrough => _mediaKeysAllowed;

    public AudioSessionCoordinator(SaverConfig config, IReadOnlyList<SaverForm> forms)
    {
        _config = config;
        _forms = forms;
        _primaryForm = forms.FirstOrDefault(f => f.Display.IsPrimary) ?? forms.FirstOrDefault();
        _mediaKeysAllowed = config.AudioMode != AudioSourceMode.Off;
    }

    public static double ComputeMaxAllowedBloom(DisplayDescriptor display, string preset)
    {
        if (display.PanelTech == PanelTech.LCD)
        {
            return 1.0;
        }
        bool isOperator = string.Equals(preset, "operator", StringComparison.OrdinalIgnoreCase);
        return isOperator ? 0.22 : 0.30;
    }

    public void ApplyInitialMutePolicy()
    {
        bool sleeping = Volatile.Read(ref _pausedForSleep) != 0;
        bool primaryNeedsWebViewAudio = !sleeping &&
                                        _config.AudioMode is AudioSourceMode.BundledCc0Stems or AudioSourceMode.ProceduralSynth;
        foreach (var form in _forms)
        {
            bool isPrimary = ReferenceEquals(form, _primaryForm);
            form.SetWebViewMuted(!(isPrimary && primaryNeedsWebViewAudio));
        }
    }

    public async Task StartAsync()
    {
        if (_disposed != 0 || Volatile.Read(ref _pausedForSleep) != 0 || _forms.Count == 0)
        {
            return;
        }

        ApplyInitialMutePolicy();

        bool externalAlreadyPlaying = CoreAudioController.IsExternalAudioPlaying();
        if (externalAlreadyPlaying)
        {
            _mediaKeysAllowed = true;
        }

        var resolved = OfficialSoundtrackCatalog.ResolveForMode(_config);
        bool suppressNewLaunch = _config.RespectExistingAudio && externalAlreadyPlaying;

        if (!suppressNewLaunch &&
            _config.AudioMode != AudioSourceMode.Off &&
            !_cts.IsCancellationRequested &&
            Volatile.Read(ref _pausedForSleep) == 0)
        {
            _mediaKeysAllowed = true;
            await StartSelectedLocalAudioSourceAsync(resolved).ConfigureAwait(false);
        }

        if (_disposed != 0 || _cts.IsCancellationRequested || Volatile.Read(ref _pausedForSleep) != 0)
        {
            return;
        }

        if (_config.AudioReactiveRain)
        {
            _loopback = new CoreAudioController.WasapiLoopbackAnalyzer();
        }

        if (_config.AudioReactiveRain || _config.ShowNowPlayingHud)
        {
            StartTelemetryTimer();
        }
    }

    private async Task StartSelectedLocalAudioSourceAsync(ResolvedModeMusic resolved)
    {
        switch (_config.AudioMode)
        {
            case AudioSourceMode.LocalMusicLibrary:
            {
                // Index/validate cached tags off the UI thread, then start playback on the UI dispatcher
                var snapshot = await LocalMusicLibraryIndexer.ScanLibraryAsync(_config.LocalAudioPath, ct: _cts.Token)
                    .ConfigureAwait(false);
                if (_cts.IsCancellationRequested || Volatile.Read(ref _pausedForSleep) != 0 || _disposed != 0)
                {
                    return;
                }

                if (_byoa.TryStart(_config, snapshot))
                {
                    _activeStaticHudLine = _byoa.CurrentTrackLabel;
                    return;
                }

                // Graceful offline fallback if user's local folder is empty or unconfigured
                await StartPrimaryWebViewAudioAsync("cc0", resolved).ConfigureAwait(false);
                break;
            }

            case AudioSourceMode.BundledCc0Stems:
                await StartPrimaryWebViewAudioAsync("cc0", resolved).ConfigureAwait(false);
                break;

            case AudioSourceMode.ProceduralSynth:
                await StartPrimaryWebViewAudioAsync("procedural", resolved).ConfigureAwait(false);
                break;
        }
    }

    private async Task StartPrimaryWebViewAudioAsync(string webMode, ResolvedModeMusic resolved)
    {
        if (_primaryForm is null || _disposed != 0 || Volatile.Read(ref _pausedForSleep) != 0)
        {
            return;
        }

        _activeStaticHudLine = webMode == "cc0"
            ? $"> CC0 SUITE // {resolved.EffectiveCc0Stem.DisplayName}"
            : $"> SYNTH // MATRIX MAINFRAME ({resolved.Preset.ToUpperInvariant()})";

        _primaryForm.SetWebViewMuted(false);
        await _primaryForm.ConfigureWebAudioAsync(
            enabled: true,
            mode: webMode,
            preset: resolved.Preset,
            stemUrl: resolved.EffectiveCc0Stem.RelativeBundleUrl,
            volume: _config.AudioVolume).ConfigureAwait(false);
    }

    private void StartTelemetryTimer()
    {
        if (_primaryForm is null || _primaryForm.IsDisposed)
        {
            return;
        }

        void EnsureOnUi()
        {
            if (_disposed != 0 || Volatile.Read(ref _pausedForSleep) != 0)
            {
                return;
            }
            _telemetryTimer = new System.Windows.Forms.Timer { Interval = 34 };
            _telemetryTimer.Tick += async (_, _) =>
            {
                if (_disposed != 0 || Volatile.Read(ref _pausedForSleep) != 0)
                {
                    return;
                }

                _tickCounter++;
                if (_loopback is not null)
                {
                    var snap = _loopback.ReadSnapshot();
                    foreach (var form in _forms)
                    {
                        double maxBloom = ComputeMaxAllowedBloom(form.Display, _config.Preset);
                        form.PushAudioEnvelope(snap, _config.AudioReactivityStrength, maxBloom);
                    }
                }

                if (_config.ShowNowPlayingHud && _primaryForm is not null && (_tickCounter == 2 || _tickCounter % 35 == 0))
                {
                    string? hudLine = _byoa.IsPlaying
                        ? _byoa.CurrentTrackLabel
                        : (_activeStaticHudLine ?? await _smtc.TryReadNowPlayingLineAsync());
                    _primaryForm.UpdateNowPlayingHud(!string.IsNullOrWhiteSpace(hudLine), hudLine ?? "");
                }
            };
            _telemetryTimer.Start();
        }

        if (_primaryForm.InvokeRequired)
        {
            try { _primaryForm.BeginInvoke(new Action(EnsureOnUi)); } catch { }
        }
        else
        {
            EnsureOnUi();
        }
    }

    /// <summary>
    /// Invoked immediately on OS display power-off (GUID_CONSOLE_DISPLAY_STATE == 0 / SC_MONITORPOWER) so zero audio
    /// continues playing after the monitors go to sleep.
    /// </summary>
    public void PauseForDisplaySleep()
    {
        if (Interlocked.Exchange(ref _pausedForSleep, 1) != 0)
        {
            return;
        }
        _mediaKeysAllowed = false;
        try { _cts.Cancel(); } catch { }
        try { _telemetryTimer?.Stop(); } catch { }
        try { _byoa.Stop(); } catch { }
        try { _loopback?.Dispose(); _loopback = null; } catch { }
        foreach (var f in _forms)
        {
            try
            {
                f.ResetAudioEffectsOnStandby();
                f.SetWebViewMuted(true);
            }
            catch { }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try { _cts.Cancel(); } catch { }
        try { _telemetryTimer?.Stop(); _telemetryTimer?.Dispose(); } catch { }
        try { _loopback?.Dispose(); } catch { }
        try { _byoa.Dispose(); } catch { }
        try { _smtc.Dispose(); } catch { }
        foreach (var f in _forms)
        {
            try
            {
                f.ResetAudioEffectsOnStandby();
                f.SetWebViewMuted(true);
            }
            catch { }
        }
        _cts.Dispose();
    }
}
