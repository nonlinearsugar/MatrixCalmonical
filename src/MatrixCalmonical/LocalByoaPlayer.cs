using System.Windows.Media;
using System.Windows.Threading;

namespace MatrixCalmonical;

/// <summary>
/// 100% local, tag-aware Bring-Your-Own-Audio (BYOA) soundtrack player running on the primary UI dispatcher with
/// cosine fade-in and tag-formatted CRT HUD labels.
/// </summary>
internal sealed class LocalByoaPlayer : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private MediaPlayer? _player;
    private DispatcherTimer? _fadeTimer;
    private IReadOnlyList<IndexedAudioTrack> _playlist = [];
    private int _currentIndex;
    private int _consecutiveFailures;
    private double _targetVolume = 0.55;
    private int _fadeStep;
    private bool _disposed;

    public string? CurrentTrackLabel { get; private set; }
    public bool IsPlaying { get; private set; }

    public LocalByoaPlayer(Dispatcher? dispatcher = null)
    {
        _dispatcher = dispatcher ?? Dispatcher.CurrentDispatcher;
    }

    public bool TryStart(SaverConfig cfg, LibraryIndexSnapshot? preloadedLibrary = null)
    {
        var resolvedPlaylist = OfficialSoundtrackCatalog.ResolveLocalPlaylistForMode(cfg, preloadedLibrary);
        if (resolvedPlaylist.OrderedTracks.Count == 0)
        {
            return false;
        }

        _playlist = resolvedPlaylist.OrderedTracks;
        _currentIndex = 0;
        _consecutiveFailures = 0;
        _targetVolume = Math.Clamp(cfg.AudioVolume, 0.0, 1.0);

        InvokeOnDispatcher(() => StartCurrentTrackCore(fadeIn: true));
        return true;
    }

    public void SetVolume(double volume)
    {
        _targetVolume = Math.Clamp(volume, 0.0, 1.0);
        InvokeOnDispatcher(() =>
        {
            if (_player is not null && (_fadeTimer is null || !_fadeTimer.IsEnabled))
            {
                _player.Volume = _targetVolume;
            }
        });
    }

    public void Stop()
    {
        InvokeOnDispatcher(() =>
        {
            IsPlaying = false;
            CurrentTrackLabel = null;
            if (_fadeTimer is not null)
            {
                _fadeTimer.Stop();
                _fadeTimer = null;
            }
            if (_player is not null)
            {
                try
                {
                    _player.MediaEnded -= OnMediaEnded;
                    _player.MediaFailed -= OnMediaFailed;
                    _player.Stop();
                    _player.Close();
                }
                catch { }
                _player = null;
            }
        });
    }

    private void StartCurrentTrackCore(bool fadeIn)
    {
        if (_disposed || _playlist.Count == 0)
        {
            return;
        }

        var track = _playlist[_currentIndex % _playlist.Count];
        try
        {
            if (_player is null)
            {
                _player = new MediaPlayer();
                _player.MediaEnded += OnMediaEnded;
                _player.MediaFailed += OnMediaFailed;
            }

            _player.Open(new Uri(track.FilePath, UriKind.Absolute));
            _player.Volume = fadeIn ? 0.0 : _targetVolume;
            _player.Play();
            IsPlaying = true;
            CurrentTrackLabel = track.FormatNowPlayingHud();

            if (fadeIn)
            {
                _fadeStep = 0;
                _fadeTimer?.Stop();
                _fadeTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(60), DispatcherPriority.Background, (_, _) =>
                {
                    if (_disposed || _player is null)
                    {
                        _fadeTimer?.Stop();
                        return;
                    }
                    _fadeStep++;
                    double progress = Math.Clamp(_fadeStep / 22.0, 0.0, 1.0);
                    double cosineGain = (1.0 - Math.Cos(progress * Math.PI)) * 0.5;
                    _player.Volume = _targetVolume * cosineGain;
                    if (progress >= 1.0)
                    {
                        _fadeTimer?.Stop();
                    }
                }, _dispatcher);
                _fadeTimer.Start();
            }
        }
        catch
        {
            HandleTrackFailureAndAdvance();
        }
    }

    private void OnMediaEnded(object? sender, EventArgs e)
    {
        _consecutiveFailures = 0;
        AdvanceNextTrack();
    }

    private void OnMediaFailed(object? sender, ExceptionEventArgs e) =>
        HandleTrackFailureAndAdvance();

    private void HandleTrackFailureAndAdvance()
    {
        if (_disposed || _playlist.Count == 0)
        {
            return;
        }

        _consecutiveFailures++;
        if (_consecutiveFailures >= _playlist.Count)
        {
            // Every track in the resolved playlist failed to open/decode; stop cleanly instead of recursing forever.
            Stop();
            return;
        }

        AdvanceNextTrack();
    }

    private void AdvanceNextTrack()
    {
        if (_disposed || _playlist.Count == 0)
        {
            return;
        }
        _currentIndex = (_currentIndex + 1) % _playlist.Count;
        StartCurrentTrackCore(fadeIn: false);
    }

    private void InvokeOnDispatcher(Action action)
    {
        if (_dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            try { _dispatcher.BeginInvoke(action); } catch { }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        Stop();
    }
}
