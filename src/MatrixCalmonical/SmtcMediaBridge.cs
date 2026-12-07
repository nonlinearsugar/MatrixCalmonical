using System.Diagnostics;
using System.IO;
using Windows.Media.Control;

namespace MatrixCalmonical;

/// <summary>
/// Bridges Official Matrix & Animatrix soundtracks to the user's signed-in Spotify, YouTube Music, or YouTube sessions
/// using OS protocol/app-window handoff and Windows 11 System Media Transport Controls (SMTC), with deterministic
/// background HWND tracking and WM_CLOSE teardown on wake / DPMS sleep.
/// </summary>
internal sealed class SmtcMediaBridge : IDisposable
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private IntPtr _spawnedAppHwnd = IntPtr.Zero;
    private bool _weInitiatedOrResumedPlayback;
    private string? _targetAppHint;
    private int _disposed;

    public async Task<bool> LaunchOrResumeOfficialSoundtrackAsync(
        CloudMusicProvider provider,
        ResolvedModeMusic resolved,
        Action? reassertScreensaverTopMost,
        CancellationToken ct)
    {
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        }
        catch
        {
            _manager = null;
        }

        if (provider == CloudMusicProvider.ActiveSmtcSessionOnly)
        {
            _targetAppHint = null;
            return await TryEnsureSmtcPlayingAsync(appHint: null, timeoutMs: 1800, ct);
        }

        if (provider == CloudMusicProvider.SpotifyDesktop)
        {
            string uri = resolved.EffectiveSpotifyUri;
            if (!OfficialSoundtrackCatalog.IsAllowedSpotifyUri(uri))
            {
                return false;
            }

            _targetAppHint = "spotify";
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = uri,
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Minimized
                });
            }
            catch
            {
                return false;
            }

            reassertScreensaverTopMost?.Invoke();
            return await TryEnsureSmtcPlayingAsync("spotify", timeoutMs: 4000, ct);
        }

        // YouTube Music or YouTube: launch dedicated background --app Chromium window & track its top-level HWND
        string targetUrl = provider == CloudMusicProvider.YouTubeMusic
            ? resolved.EffectiveYouTubeMusicUrl
            : resolved.EffectiveYouTubeUrl;
        if (!OfficialSoundtrackCatalog.IsAllowedYouTubeUrl(targetUrl))
        {
            return false;
        }

        string? browserExe = FindInstalledChromiumAppBrowser();
        var beforeHwnds = SnapshotChromiumTopLevelWindows();

        try
        {
            if (!string.IsNullOrEmpty(browserExe))
            {
                _targetAppHint = Path.GetFileNameWithoutExtension(browserExe).ToLowerInvariant();
                Process.Start(new ProcessStartInfo
                {
                    FileName = browserExe,
                    Arguments = $"--new-window --app=\"{targetUrl}\" --window-size=480,360 --window-position=-32000,-32000",
                    UseShellExecute = false
                });
            }
            else
            {
                _targetAppHint = null;
                Process.Start(new ProcessStartInfo
                {
                    FileName = targetUrl,
                    UseShellExecute = true
                });
            }
        }
        catch
        {
            return false;
        }

        // Detect newly created --app Chrome_WidgetWin_1 HWND and push strictly behind topmost screensaver forms
        var sw = Stopwatch.StartNew();
        while (!ct.IsCancellationRequested && sw.ElapsedMilliseconds < 2200 && _spawnedAppHwnd == IntPtr.Zero)
        {
            await Task.Delay(120, ct).ConfigureAwait(false);
            var afterHwnds = SnapshotChromiumTopLevelWindows();
            foreach (IntPtr candidate in afterHwnds)
            {
                if (!beforeHwnds.Contains(candidate))
                {
                    _spawnedAppHwnd = candidate;
                    PushWindowToBottomNoActivate(candidate);
                    reassertScreensaverTopMost?.Invoke();
                    break;
                }
            }
        }

        reassertScreensaverTopMost?.Invoke();
        bool playing = await TryEnsureSmtcPlayingAsync(_targetAppHint, timeoutMs: 3800, ct);
        if (_spawnedAppHwnd != IntPtr.Zero)
        {
            PushWindowToBottomNoActivate(_spawnedAppHwnd);
            reassertScreensaverTopMost?.Invoke();
        }
        return playing;
    }

    private async Task<bool> TryEnsureSmtcPlayingAsync(string? appHint, int timeoutMs, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        while (!ct.IsCancellationRequested && sw.ElapsedMilliseconds < timeoutMs)
        {
            try
            {
                _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                var session = SelectMatchingSession(_manager, appHint);
                if (session is not null)
                {
                    var info = session.GetPlaybackInfo();
                    if (info?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                    {
                        _weInitiatedOrResumedPlayback = true;
                        return true;
                    }

                    bool sentPlay = await session.TryPlayAsync();
                    if (sentPlay)
                    {
                        _weInitiatedOrResumedPlayback = true;
                        await Task.Delay(320, ct).ConfigureAwait(false);
                        var postInfo = session.GetPlaybackInfo();
                        if (postInfo?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing ||
                            CoreAudioController.IsExternalAudioPlaying(threshold: 0.0018f, samples: 2, sampleIntervalMs: 30))
                        {
                            return true;
                        }
                    }
                }
                else if (CoreAudioController.IsExternalAudioPlaying(threshold: 0.0022f, samples: 2, sampleIntervalMs: 30))
                {
                    _weInitiatedOrResumedPlayback = true;
                    return true;
                }
            }
            catch { }

            await Task.Delay(250, ct).ConfigureAwait(false);
        }

        return CoreAudioController.IsExternalAudioPlaying(threshold: 0.0022f, samples: 2, sampleIntervalMs: 25);
    }

    public async Task<string?> TryReadNowPlayingLineAsync()
    {
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = SelectMatchingSession(_manager, _targetAppHint) ?? _manager?.GetCurrentSession();
            if (session is null)
            {
                return null;
            }

            var info = session.GetPlaybackInfo();
            if (info?.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
            {
                return null;
            }

            var props = await session.TryGetMediaPropertiesAsync();
            if (props is null || string.IsNullOrWhiteSpace(props.Title))
            {
                return null;
            }

            string artist = string.IsNullOrWhiteSpace(props.Artist) ? "" : $"{props.Artist.Trim()} — ";
            string appTag = FriendlySourceName(session.SourceAppUserModelId);
            return $"> AUDIO // {artist}{props.Title.Trim()}{(string.IsNullOrEmpty(appTag) ? "" : $" [{appTag}]")}";
        }
        catch
        {
            return null;
        }
    }

    public void PauseAndCleanupBestEffort()
    {
        try
        {
            if (_weInitiatedOrResumedPlayback && _manager is not null)
            {
                var session = SelectMatchingSession(_manager, _targetAppHint) ?? _manager.GetCurrentSession();
                if (session is not null)
                {
                    _ = session.TryPauseAsync();
                }
                _weInitiatedOrResumedPlayback = false;
            }
        }
        catch { }

        IntPtr hwnd = Interlocked.Exchange(ref _spawnedAppHwnd, IntPtr.Zero);
        if (hwnd != IntPtr.Zero && NativeWin32.IsWindow(hwnd))
        {
            try
            {
                NativeWin32.PostMessageW(hwnd, NativeWin32.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            }
            catch { }
        }
    }

    private static GlobalSystemMediaTransportControlsSession? SelectMatchingSession(
        GlobalSystemMediaTransportControlsSessionManager? mgr,
        string? appHint)
    {
        if (mgr is null)
        {
            return null;
        }

        var sessions = mgr.GetSessions();
        if (sessions is null || sessions.Count == 0)
        {
            return mgr.GetCurrentSession();
        }

        if (!string.IsNullOrWhiteSpace(appHint))
        {
            foreach (var s in sessions)
            {
                if (!string.IsNullOrWhiteSpace(s.SourceAppUserModelId) &&
                    s.SourceAppUserModelId.Contains(appHint, StringComparison.OrdinalIgnoreCase))
                {
                    return s;
                }
            }
        }

        return mgr.GetCurrentSession() ?? sessions[0];
    }

    private static string FriendlySourceName(string? aumid)
    {
        if (string.IsNullOrWhiteSpace(aumid))
        {
            return "";
        }
        if (aumid.Contains("spotify", StringComparison.OrdinalIgnoreCase)) return "SPOTIFY";
        if (aumid.Contains("msedge", StringComparison.OrdinalIgnoreCase)) return "EDGE";
        if (aumid.Contains("chrome", StringComparison.OrdinalIgnoreCase)) return "CHROME";
        if (aumid.Contains("brave", StringComparison.OrdinalIgnoreCase)) return "BRAVE";
        if (aumid.Contains("firefox", StringComparison.OrdinalIgnoreCase)) return "FIREFOX";
        if (aumid.Contains("applemusic", StringComparison.OrdinalIgnoreCase)) return "APPLE MUSIC";
        return "";
    }

    private static string? FindInstalledChromiumAppBrowser()
    {
        string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string progFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        string[] candidates =
        [
            Path.Combine(progFilesX86, "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(progFiles, "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(progFiles, "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(localApp, "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(progFiles, "BraveSoftware", "Brave-Browser", "Application", "brave.exe"),
            Path.Combine(localApp, "BraveSoftware", "Brave-Browser", "Application", "brave.exe")
        ];

        return candidates.FirstOrDefault(File.Exists);
    }

    private static HashSet<IntPtr> SnapshotChromiumTopLevelWindows()
    {
        var set = new HashSet<IntPtr>();
        char[] clsBuf = new char[64];
        try
        {
            NativeWin32.EnumWindows((hWnd, _) =>
            {
                int n = NativeWin32.GetClassNameW(hWnd, clsBuf, clsBuf.Length);
                if (n > 0)
                {
                    string cls = new(clsBuf, 0, n);
                    if (string.Equals(cls, "Chrome_WidgetWin_1", StringComparison.Ordinal))
                    {
                        set.Add(hWnd);
                    }
                }
                return true;
            }, IntPtr.Zero);
        }
        catch { }
        return set;
    }

    private static void PushWindowToBottomNoActivate(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero || !NativeWin32.IsWindow(hWnd))
        {
            return;
        }
        try
        {
            NativeWin32.SetWindowPos(
                hWnd,
                NativeWin32.HWND_BOTTOM,
                0,
                0,
                0,
                0,
                NativeWin32.SWP_NOMOVE | NativeWin32.SWP_NOSIZE | NativeWin32.SWP_NOACTIVATE);
        }
        catch { }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }
        PauseAndCleanupBestEffort();
    }
}
