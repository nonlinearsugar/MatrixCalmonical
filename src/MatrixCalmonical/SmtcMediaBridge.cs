using Windows.Media.Control;

namespace MatrixCalmonical;

/// <summary>
/// Strictly read-only Windows 11 System Media Transport Controls (SMTC) reader used solely to display the currently
/// playing external media title/artist in the optional OLED-orbiting CRT "NOW PLAYING" ticker. Never launches browsers,
/// never opens protocol URIs, and never sends Play/Pause commands to existing user media sessions.
/// </summary>
internal sealed class SmtcMediaBridge : IDisposable
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private int _disposed;

    public async Task<string?> TryReadNowPlayingLineAsync()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return null;
        }

        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var mgr = _manager;
            if (mgr is null)
            {
                return null;
            }

            GlobalSystemMediaTransportControlsSession? activePlayingSession = null;
            var current = mgr.GetCurrentSession();
            if (current?.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
            {
                activePlayingSession = current;
            }
            else
            {
                var all = mgr.GetSessions();
                if (all is not null)
                {
                    foreach (var s in all)
                    {
                        if (s?.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                        {
                            activePlayingSession = s;
                            break;
                        }
                    }
                }
            }

            if (activePlayingSession is null)
            {
                return null;
            }

            var props = await activePlayingSession.TryGetMediaPropertiesAsync();
            if (props is null || string.IsNullOrWhiteSpace(props.Title))
            {
                return null;
            }

            string artist = string.IsNullOrWhiteSpace(props.Artist) ? "" : $"{props.Artist.Trim()} — ";
            string appTag = FriendlySourceName(activePlayingSession.SourceAppUserModelId);
            return $"> EXTERNAL // {artist}{props.Title.Trim()}{(string.IsNullOrEmpty(appTag) ? "" : $" [{appTag}]")}";
        }
        catch
        {
            return null;
        }
    }

    private static string FriendlySourceName(string? aumid)
    {
        if (string.IsNullOrWhiteSpace(aumid))
        {
            return "";
        }
        if (aumid.Contains("spotify", StringComparison.OrdinalIgnoreCase)) return "SPOTIFY";
        if (aumid.Contains("foobar", StringComparison.OrdinalIgnoreCase)) return "FOOBAR2000";
        if (aumid.Contains("musicbee", StringComparison.OrdinalIgnoreCase)) return "MUSICBEE";
        if (aumid.Contains("plexamp", StringComparison.OrdinalIgnoreCase)) return "PLEXAMP";
        if (aumid.Contains("vlc", StringComparison.OrdinalIgnoreCase)) return "VLC";
        if (aumid.Contains("applemusic", StringComparison.OrdinalIgnoreCase)) return "APPLE MUSIC";
        if (aumid.Contains("zunemusic", StringComparison.OrdinalIgnoreCase) || aumid.Contains("mediaplayer", StringComparison.OrdinalIgnoreCase)) return "MEDIA PLAYER";
        if (aumid.Contains("msedge", StringComparison.OrdinalIgnoreCase)) return "EDGE";
        if (aumid.Contains("chrome", StringComparison.OrdinalIgnoreCase)) return "CHROME";
        if (aumid.Contains("firefox", StringComparison.OrdinalIgnoreCase)) return "FIREFOX";
        return "";
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _disposed, 1);
        _manager = null;
    }
}
