using System.IO;
using System.Windows.Media;
using System.Windows.Threading;

namespace MatrixCalmonical;

/// <summary>
/// Bring-Your-Own-Audio (BYOA) local soundtrack player running on the primary UI dispatcher with cosine fade-in and
/// preset-matched track prioritization (zero bundled copyrighted audio).
/// </summary>
internal sealed class LocalByoaPlayer : IDisposable
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".flac", ".wav", ".ogg", ".m4a", ".aac", ".wma"
    };

    private readonly Dispatcher _dispatcher;
    private MediaPlayer? _player;
    private DispatcherTimer? _fadeTimer;
    private IReadOnlyList<string> _playlist = [];
    private int _currentIndex;
    private double _targetVolume = 0.55;
    private int _fadeStep;
    private bool _disposed;

    public string? CurrentTrackLabel { get; private set; }
    public bool IsPlaying { get; private set; }

    public LocalByoaPlayer(Dispatcher? dispatcher = null)
    {
        _dispatcher = dispatcher ?? Dispatcher.CurrentDispatcher;
    }

    public static IReadOnlyList<string> DiscoverAudioFiles(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return [];
        }

        try
        {
            string trimmed = path.Trim().Trim('"');
            if (File.Exists(trimmed))
            {
                return SupportedExtensions.Contains(Path.GetExtension(trimmed))
                    ? [Path.GetFullPath(trimmed)]
                    : [];
            }

            if (Directory.Exists(trimmed))
            {
                return Directory.EnumerateFiles(trimmed, "*.*", SearchOption.AllDirectories)
                    .Where(f => SupportedExtensions.Contains(Path.GetExtension(f)))
                    .Take(1000)
                    .ToList();
            }
        }
        catch { }

        return [];
    }

    public bool TryStart(ResolvedModeMusic resolved, double volume, bool shuffle)
    {
        var rawFiles = DiscoverAudioFiles(resolved.EffectiveLocalPath);
        if (rawFiles.Count == 0)
        {
            return false;
        }

        _playlist = OfficialSoundtrackCatalog.OrderLocalTracksForPreset(
            rawFiles,
            resolved.OfficialEntry,
            shuffleRemainder: shuffle);
        _currentIndex = 0;
        _targetVolume = Math.Clamp(volume, 0.0, 1.0);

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

        string file = _playlist[_currentIndex % _playlist.Count];
        try
        {
            if (_player is null)
            {
                _player = new MediaPlayer();
                _player.MediaEnded += OnMediaEnded;
                _player.MediaFailed += OnMediaFailed;
            }

            _player.Open(new Uri(file, UriKind.Absolute));
            _player.Volume = fadeIn ? 0.0 : _targetVolume;
            _player.Play();
            IsPlaying = true;
            CurrentTrackLabel = $"> LOCAL // {Path.GetFileNameWithoutExtension(file)}";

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
            AdvanceNextTrack();
        }
    }

    private void OnMediaEnded(object? sender, EventArgs e) => AdvanceNextTrack();
    private void OnMediaFailed(object? sender, ExceptionEventArgs e) => AdvanceNextTrack();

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
