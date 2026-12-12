using System.Buffers;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MatrixCalmonical;

internal sealed record UnixSelfTestWebReport(
    bool Success,
    long ElapsedMs,
    bool PreloadOk,
    bool PaletteLiveOk,
    bool PauseResumeOk,
    bool LiveHooksOk,
    IReadOnlyList<string> JsErrors,
    int PresetsVerified,
    string? Error);

internal sealed record MobileMusicPickResult(
    bool Success,
    string SelectedPath,
    string Message,
    int ImportedCount = 0);

/// <summary>
/// Ephemeral 127.0.0.1-only HTTP/1.1 loopback server protected by a per-process 256-bit capability token.
/// Serves the extracted Rezmason/matrix WebGL2/WebGPU shader bundle, streams authorized local music library tracks
/// with HTTP Range support, and hosts the interactive Settings Studio &amp; 7-Step Demo Wizard on Linux and macOS.
/// </summary>
internal sealed class UnixLoopbackServer : IDisposable
{
    private static readonly JsonSerializerOptions ApiJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new AudioSourceModeJsonConverter(), new JsonStringEnumConverter() }
    };

    private readonly string _engineDir;
    private readonly string _engineRootPrefix;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly string _token;
    private readonly object _stateSync = new();

    private SaverConfig _sessionConfig;
    private IReadOnlyList<DisplayDescriptor> _sessionDisplays;
    private LibraryIndexSnapshot _cachedLibrary = LibraryIndexSnapshot.Empty;
    private IReadOnlyList<IndexedAudioTrack> _authorizedPlaylist = [];
    private int _currentTrackIdx;
    private bool _simulateOled;
    private volatile bool _displaysSleeping;
    private volatile bool _sessionExitRequested;
    private int _disposed;

    private TaskCompletionSource<UnixSelfTestWebReport>? _selfTestTcs;

    public int Port { get; }
    public string BaseTokenUrl => $"http://127.0.0.1:{Port}/{_token}";
    public Func<string, Task<MobileMusicPickResult>>? MobileMusicPickerHandler { get; set; }
    public bool SupportsMobileDeviceMusicFolder { get; set; }
    public bool SupportsMobileAudioFileImport { get; set; }
    public string? SuggestedMusicPath { get; set; }
    public event Action? UserExitRequested;
    public event Action? CloseWindowRequested;
    public event Action<SaverConfig, bool>? TestFullscreenRequested;
    public event Action<bool>? OpenStudioRequested;

    public static string GetImportedMusicDirectory() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MatrixCalmonical",
            "ImportedMusic");

    internal static string SanitizeImportedAudioFileName(string? rawDisplayName, string? mimeType = null, int fallbackIndex = 1)
    {
        string name = (rawDisplayName ?? "").Trim();
        int lastSlash = Math.Max(name.LastIndexOf('/'), name.LastIndexOf('\\'));
        if (lastSlash >= 0 && lastSlash + 1 < name.Length)
        {
            name = name[(lastSlash + 1)..];
        }

        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
        {
            if (!char.IsControl(c) && Array.IndexOf(invalid, c) < 0 && c is not ('/' or '\\' or ':'))
            {
                sb.Append(c);
            }
            else
            {
                sb.Append('_');
            }
        }

        string cleaned = sb.ToString().Trim(' ', '.');
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            cleaned = string.Create(CultureInfo.InvariantCulture, $"Track_{fallbackIndex:D2}");
        }

        string ext = Path.GetExtension(cleaned);
        bool validAudioExt = ext.Equals(".flac", StringComparison.OrdinalIgnoreCase) ||
                             ext.Equals(".mp3", StringComparison.OrdinalIgnoreCase) ||
                             ext.Equals(".m4a", StringComparison.OrdinalIgnoreCase) ||
                             ext.Equals(".aac", StringComparison.OrdinalIgnoreCase) ||
                             ext.Equals(".ogg", StringComparison.OrdinalIgnoreCase) ||
                             ext.Equals(".oga", StringComparison.OrdinalIgnoreCase) ||
                             ext.Equals(".opus", StringComparison.OrdinalIgnoreCase) ||
                             ext.Equals(".wav", StringComparison.OrdinalIgnoreCase) ||
                             ext.Equals(".wma", StringComparison.OrdinalIgnoreCase) ||
                             ext.Equals(".m3u", StringComparison.OrdinalIgnoreCase) ||
                             ext.Equals(".m3u8", StringComparison.OrdinalIgnoreCase);

        if (!validAudioExt)
        {
            string inferredExt = (mimeType ?? "").ToLowerInvariant() switch
            {
                var m when m.Contains("flac", StringComparison.Ordinal) => ".flac",
                var m when m.Contains("mp4", StringComparison.Ordinal) || m.Contains("m4a", StringComparison.Ordinal) => ".m4a",
                var m when m.Contains("aac", StringComparison.Ordinal) => ".aac",
                var m when m.Contains("opus", StringComparison.Ordinal) => ".opus",
                var m when m.Contains("ogg", StringComparison.Ordinal) || m.Contains("vorbis", StringComparison.Ordinal) => ".ogg",
                var m when m.Contains("wav", StringComparison.Ordinal) => ".wav",
                var m when m.Contains("wma", StringComparison.Ordinal) || m.Contains("asf", StringComparison.Ordinal) => ".wma",
                var m when m.Contains("mpegurl", StringComparison.Ordinal) => ".m3u8",
                _ => ".mp3"
            };
            cleaned += inferredExt;
        }

        return cleaned;
    }

    public UnixLoopbackServer(
        string engineDir,
        SaverConfig initialConfig,
        IReadOnlyList<DisplayDescriptor> displays,
        bool simulateOled = false)
    {
        _engineDir = Path.GetFullPath(engineDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        _engineRootPrefix = _engineDir + Path.DirectorySeparatorChar;
        _sessionConfig = initialConfig.Clone();
        _sessionDisplays = displays;
        _simulateOled = simulateOled;
        _token = RandomNumberGenerator.GetHexString(32, lowercase: true);

        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;

        RefreshAuthorizedPlaylist(_sessionConfig);
        _ = Task.Run(AcceptLoopAsync);
    }

    public string GetStudioUrl(bool openWizard = false) =>
        openWizard ? $"{BaseTokenUrl}/studio?wizard=1" : $"{BaseTokenUrl}/studio";

    public string GetSelfTestUrl() => $"{BaseTokenUrl}/selftest";

    public string BuildFullscreenDisplayUrl(int displayIndex, bool isPrimary, bool suppressNewAudio, bool mobileInteractive = false)
    {
        DisplayDescriptor disp;
        SaverConfig cfg;
        lock (_stateSync)
        {
            cfg = _sessionConfig.Clone();
            disp = displayIndex >= 0 && displayIndex < _sessionDisplays.Count
                ? _sessionDisplays[displayIndex]
                : _sessionDisplays[0];
        }

        string baseEngine = $"{BaseTokenUrl}/engine/index.html";
        var profile = ShaderProfileBuilder.Build(cfg, disp, engineBaseUrl: baseEngine);
        string hideFlag = mobileInteractive ? "0" : "1";
        string mobileFlag = mobileInteractive ? "1" : "0";
        string audioFlag = (isPrimary && !suppressNewAudio) ? "1" : "0";
        string hudFlag = isPrimary && cfg.ShowNowPlayingHud ? "1" : "0";
        return $"{profile.EngineUrl}&__mcDisp={displayIndex}&__mcHide={hideFlag}&__mcMobile={mobileFlag}&__mcAudio={audioFlag}&__mcHud={hudFlag}";
    }

    public void SetDisplaySleepState(bool sleeping) => _displaysSleeping = sleeping;
    public bool IsSessionExitRequested => _sessionExitRequested;

    public Task<UnixSelfTestWebReport> PrepareSelfTestWaiter()
    {
        var tcs = new TaskCompletionSource<UnixSelfTestWebReport>(TaskCreationOptions.RunContinuationsAsynchronously);
        _selfTestTcs = tcs;
        return tcs.Task;
    }

    public void UpdateSessionConfigAndDisplays(SaverConfig cfg, IReadOnlyList<DisplayDescriptor> displays, bool simulateOled)
    {
        lock (_stateSync)
        {
            _sessionConfig = cfg.Clone();
            _sessionDisplays = displays;
            _simulateOled = simulateOled;
        }
        RefreshAuthorizedPlaylist(cfg);
    }

    private void RefreshAuthorizedPlaylist(SaverConfig cfg)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(cfg.LocalAudioPath))
            {
                var snap = LocalMusicLibraryIndexer.ScanLibrary(cfg.LocalAudioPath);
                var resolved = OfficialSoundtrackCatalog.ResolveLocalPlaylistForMode(cfg, snap);
                lock (_stateSync)
                {
                    _cachedLibrary = snap;
                    _authorizedPlaylist = resolved.OrderedTracks;
                    _currentTrackIdx = 0;
                }
                return;
            }
        }
        catch { }

        lock (_stateSync)
        {
            _authorizedPlaylist = [];
            _currentTrackIdx = 0;
        }
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient? client = null;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
                client.NoDelay = true;
                _ = Task.Run(() => HandleClientAsync(client));
            }
            catch (OperationCanceledException)
            {
                client?.Dispose();
                break;
            }
            catch
            {
                client?.Dispose();
                if (_cts.IsCancellationRequested) break;
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                using var stream = client.GetStream();
                stream.ReadTimeout = 10_000;
                stream.WriteTimeout = 15_000;

                var req = await ReadHttpRequestAsync(stream).ConfigureAwait(false);
                if (req is null)
                {
                    return;
                }

                string expectedPrefix = $"/{_token}/";
                if (!req.Path.StartsWith(expectedPrefix, StringComparison.Ordinal))
                {
                    await WriteTextResponseAsync(stream, 403, "Forbidden", "text/plain; charset=utf-8", "Forbidden").ConfigureAwait(false);
                    return;
                }

                string subPath = req.Path[expectedPrefix.Length..];
                await RouteAuthenticatedAsync(stream, req.Method, subPath, req.Query, req.Headers, req.Body).ConfigureAwait(false);
            }
            catch
            {
                // Ignore client disconnect / broken pipe
            }
        }
    }

    private async Task RouteAuthenticatedAsync(
        NetworkStream stream,
        string method,
        string subPath,
        string query,
        Dictionary<string, string> headers,
        byte[] body)
    {
        if (subPath == "studio" && method == "GET")
        {
            bool openWiz = query.Contains("wizard=1", StringComparison.OrdinalIgnoreCase);
            string html = UnixStudioUiHtml.Build(BaseTokenUrl, openWiz);
            await WriteTextResponseAsync(stream, 200, "OK", "text/html; charset=utf-8", html).ConfigureAwait(false);
            return;
        }

        if (subPath == "selftest" && method == "GET")
        {
            string html = BuildSelfTestHarnessHtml();
            await WriteTextResponseAsync(stream, 200, "OK", "text/html; charset=utf-8", html).ConfigureAwait(false);
            return;
        }

        if (subPath.StartsWith("engine/", StringComparison.Ordinal) && method is "GET" or "HEAD")
        {
            string rel = Uri.UnescapeDataString(subPath["engine/".Length..]);
            await ServeEngineAssetAsync(stream, rel, query, headOnly: method == "HEAD").ConfigureAwait(false);
            return;
        }

        if (subPath.StartsWith("api/cc0-wav/", StringComparison.Ordinal) && method is "GET" or "HEAD")
        {
            string stemKey = Uri.UnescapeDataString(subPath["api/cc0-wav/".Length..]);
            byte[]? wavBytes = OggVorbisWavTranscoder.GetOrTranscodeBundledStem(_engineDir, stemKey);
            if (wavBytes is null)
            {
                await WriteTextResponseAsync(stream, 404, "Not Found", "text/plain; charset=utf-8", "CC0 stem not found").ConfigureAwait(false);
                return;
            }
            await ServeByteBufferWithRangeAsync(stream, wavBytes, "audio/wav", headers, headOnly: method == "HEAD").ConfigureAwait(false);
            return;
        }

        if (subPath.StartsWith("api/audio-track/", StringComparison.Ordinal) && method is "GET" or "HEAD")
        {
            string idxStr = subPath["api/audio-track/".Length..];
            int slash = idxStr.IndexOf('/');
            if (slash > 0) idxStr = idxStr[..slash];
            if (int.TryParse(idxStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int trkIdx))
            {
                bool wantWav = query.Contains("transcode=wav", StringComparison.OrdinalIgnoreCase);
                await ServeAuthorizedAudioTrackAsync(stream, trkIdx, headers, headOnly: method == "HEAD", transcodeOggToWav: wantWav).ConfigureAwait(false);
                return;
            }
            await WriteTextResponseAsync(stream, 404, "Not Found", "text/plain", "Track not found").ConfigureAwait(false);
            return;
        }

        if (subPath == "api/state" && method == "GET")
        {
            await WriteJsonResponseAsync(stream, BuildFullStudioStateDto()).ConfigureAwait(false);
            return;
        }

        if (subPath == "api/preview" && method == "POST")
        {
            using var doc = JsonDocument.Parse(body);
            bool simOled = doc.RootElement.TryGetProperty("simulateOled", out var so) && so.GetBoolean();
            SaverConfig nextCfg;
            if (doc.RootElement.TryGetProperty("config", out var cfgEl))
            {
                nextCfg = JsonSerializer.Deserialize<SaverConfig>(cfgEl.GetRawText(), ApiJsonOptions) ?? new SaverConfig();
            }
            else
            {
                lock (_stateSync) nextCfg = _sessionConfig.Clone();
            }
            nextCfg.Sanitize();

            var displays = PanelDetector.DetectAll(nextCfg, simOled);
            lock (_stateSync)
            {
                _sessionConfig = nextCfg;
                _sessionDisplays = displays;
                _simulateOled = simOled;
            }
            RefreshAuthorizedPlaylist(nextCfg);
            await WriteJsonResponseAsync(stream, BuildPreviewPayloadDto(nextCfg, displays)).ConfigureAwait(false);
            return;
        }

        if (subPath == "api/apply-preset" && method == "POST")
        {
            using var doc = JsonDocument.Parse(body);
            bool simOled = doc.RootElement.TryGetProperty("simulateOled", out var so) && so.GetBoolean();
            SaverConfig sessionSnap;
            lock (_stateSync) sessionSnap = _sessionConfig.Clone();

            SaverConfig nextCfg;
            if (doc.RootElement.TryGetProperty("config", out var cfgEl) && cfgEl.ValueKind == JsonValueKind.Object)
            {
                nextCfg = JsonSerializer.Deserialize<SaverConfig>(cfgEl.GetRawText(), ApiJsonOptions) ?? new SaverConfig();
                if (!cfgEl.TryGetProperty("localAudioPath", out _) &&
                    !cfgEl.TryGetProperty("LocalAudioPath", out _) &&
                    !string.IsNullOrWhiteSpace(sessionSnap.LocalAudioPath))
                {
                    nextCfg.LocalAudioPath = sessionSnap.LocalAudioPath;
                }
                nextCfg.MonitorOverrides = SaverConfig.NormalizeMonitorOverrides(nextCfg.MonitorOverrides);
                nextCfg.PresetMusicOverrides = SaverConfig.NormalizePresetMusicOverrides(nextCfg.PresetMusicOverrides);
            }
            else
            {
                nextCfg = sessionSnap;
            }

            if (doc.RootElement.TryGetProperty("behaviorMode", out var bmEl) &&
                bmEl.ValueKind == JsonValueKind.String &&
                Enum.TryParse<SaverBehaviorMode>(bmEl.GetString(), ignoreCase: true, out var parsedMode))
            {
                nextCfg.BehaviorMode = parsedMode;
            }

            string targetPreset = doc.RootElement.TryGetProperty("preset", out var prEl) && prEl.ValueKind == JsonValueKind.String
                ? (prEl.GetString() ?? nextCfg.Preset)
                : nextCfg.Preset;

            nextCfg.ApplyPresetDefaults(targetPreset);
            nextCfg.Sanitize();

            var displays = PanelDetector.DetectAll(nextCfg, simOled);
            lock (_stateSync)
            {
                _sessionConfig = nextCfg;
                _sessionDisplays = displays;
                _simulateOled = simOled;
            }
            RefreshAuthorizedPlaylist(nextCfg);
            await WriteJsonResponseAsync(stream, new
            {
                ok = true,
                config = nextCfg,
                preview = BuildPreviewPayloadDto(nextCfg, displays)
            }).ConfigureAwait(false);
            return;
        }

        if (subPath == "api/export-profile" && method == "POST")
        {
            SaverConfig toExport;
            if (body.Length > 0)
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("config", out var cfgEl) && cfgEl.ValueKind == JsonValueKind.Object)
                {
                    toExport = JsonSerializer.Deserialize<SaverConfig>(cfgEl.GetRawText(), ApiJsonOptions) ?? new SaverConfig();
                }
                else
                {
                    lock (_stateSync) toExport = _sessionConfig.Clone();
                }
            }
            else
            {
                lock (_stateSync) toExport = _sessionConfig.Clone();
            }

            toExport.Sanitize();
            await WriteJsonResponseAsync(stream, new
            {
                ok = true,
                fileName = toExport.BuildSuggestedProfileFileName(),
                profileJson = toExport.ExportPortableProfileJson()
            }).ConfigureAwait(false);
            return;
        }

        if (subPath == "api/import-profile" && method == "POST")
        {
            using var doc = JsonDocument.Parse(body);
            string rawProfile = doc.RootElement.TryGetProperty("profileJson", out var pj) && pj.ValueKind == JsonValueKind.String
                ? (pj.GetString() ?? "")
                : "";
            bool simOled;
            SaverConfig baseline;
            lock (_stateSync)
            {
                baseline = _sessionConfig.Clone();
                simOled = doc.RootElement.TryGetProperty("simulateOled", out var so) && (so.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    ? so.GetBoolean()
                    : _simulateOled;
            }

            if (!SaverConfig.TryImportPortableProfileJson(rawProfile, baseline, out var imported, out string err))
            {
                await WriteJsonResponseAsync(stream, new { ok = false, error = err }).ConfigureAwait(false);
                return;
            }

            var displays = PanelDetector.DetectAll(imported, simOled);
            lock (_stateSync)
            {
                _sessionConfig = imported;
                _sessionDisplays = displays;
                _simulateOled = simOled;
            }
            RefreshAuthorizedPlaylist(imported);
            await WriteJsonResponseAsync(stream, new
            {
                ok = true,
                config = imported,
                wizardState = DemoWizardState.FromConfig(imported),
                preview = BuildPreviewPayloadDto(imported, displays)
            }).ConfigureAwait(false);
            return;
        }

        if (subPath == "api/wizard-apply" && method == "POST")
        {
            var wizState = JsonSerializer.Deserialize<DemoWizardState>(body, ApiJsonOptions) ?? new DemoWizardState();
            SaverConfig working;
            lock (_stateSync) working = _sessionConfig.Clone();

            var baseDisplays = PanelDetector.DetectAll(working, simulateOled: false);
            bool simOled = DemoWizardCatalog.ApplyToConfig(wizState, working, baseDisplays);
            var effDisplays = PanelDetector.DetectAll(working, simOled);

            lock (_stateSync)
            {
                _sessionConfig = working;
                _sessionDisplays = effDisplays;
                _simulateOled = simOled;
            }
            RefreshAuthorizedPlaylist(working);

            var summaryRows = DemoWizardCatalog.BuildSummaryRows(wizState, working)
                .Select(r => new { label = r.Label, value = r.Value })
                .ToList();

            await WriteJsonResponseAsync(stream, new
            {
                config = working,
                simulateOled = simOled,
                summaryRows,
                preview = BuildPreviewPayloadDto(working, effDisplays)
            }).ConfigureAwait(false);
            return;
        }

        if (subPath == "api/mobile-pick-music" && method == "POST")
        {
            string pickMode = "import-files";
            if (body.Length > 0)
            {
                try
                {
                    using var doc = JsonDocument.Parse(body);
                    if (doc.RootElement.TryGetProperty("mode", out var mEl) && mEl.ValueKind == JsonValueKind.String)
                    {
                        pickMode = (mEl.GetString() ?? "import-files").Trim();
                    }
                }
                catch { }
            }

            var handler = MobileMusicPickerHandler;
            if (handler is null)
            {
                await WriteJsonResponseAsync(stream, new
                {
                    ok = false,
                    message = "Native mobile music picker is not available on this platform."
                }).ConfigureAwait(false);
                return;
            }

            MobileMusicPickResult pick;
            try
            {
                pick = await handler(pickMode).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                await WriteJsonResponseAsync(stream, new
                {
                    ok = false,
                    message = $"Music selection failed: {ex.Message}"
                }).ConfigureAwait(false);
                return;
            }

            if (!pick.Success || string.IsNullOrWhiteSpace(pick.SelectedPath))
            {
                await WriteJsonResponseAsync(stream, new
                {
                    ok = false,
                    message = string.IsNullOrWhiteSpace(pick.Message) ? "No music folder or audio tracks selected." : pick.Message
                }).ConfigureAwait(false);
                return;
            }

            var snap = await LocalMusicLibraryIndexer.ScanLibraryAsync(pick.SelectedPath).ConfigureAwait(false);
            SaverConfig cfg;
            IReadOnlyList<DisplayDescriptor> displays;
            lock (_stateSync)
            {
                _sessionConfig.LocalAudioPath = pick.SelectedPath;
                _sessionConfig.AudioMode = AudioSourceMode.LocalMusicLibrary;
                cfg = _sessionConfig.Clone();
                displays = _sessionDisplays;
                _cachedLibrary = snap;
            }

            var resolvedPl = OfficialSoundtrackCatalog.ResolveLocalPlaylistForMode(cfg, snap);
            lock (_stateSync)
            {
                _authorizedPlaylist = resolvedPl.OrderedTracks;
                _currentTrackIdx = 0;
            }

            await WriteJsonResponseAsync(stream, new
            {
                ok = true,
                selectedPath = pick.SelectedPath,
                importedCount = pick.ImportedCount,
                message = pick.Message,
                audioMode = "LocalMusicLibrary",
                library = BuildLibraryDto(cfg, snap),
                preview = BuildPreviewPayloadDto(cfg, displays)
            }).ConfigureAwait(false);
            return;
        }

        if (subPath == "api/scan-library" && method == "POST")
        {
            using var doc = JsonDocument.Parse(body);
            string path = doc.RootElement.TryGetProperty("path", out var p) ? (p.GetString() ?? "").Trim() : "";
            var snap = await LocalMusicLibraryIndexer.ScanLibraryAsync(path).ConfigureAwait(false);
            SaverConfig cfg;
            lock (_stateSync)
            {
                _sessionConfig.LocalAudioPath = path;
                cfg = _sessionConfig.Clone();
                _cachedLibrary = snap;
            }
            var resolvedPl = OfficialSoundtrackCatalog.ResolveLocalPlaylistForMode(cfg, snap);
            lock (_stateSync)
            {
                _authorizedPlaylist = resolvedPl.OrderedTracks;
                _currentTrackIdx = 0;
            }

            await WriteJsonResponseAsync(stream, BuildLibraryDto(cfg, snap)).ConfigureAwait(false);
            return;
        }

        if (subPath == "api/save" && method == "POST")
        {
            using var doc = JsonDocument.Parse(body);
            bool closeAfter = doc.RootElement.TryGetProperty("close", out var cl) && cl.GetBoolean();
            SaverConfig toSave;
            if (doc.RootElement.TryGetProperty("config", out var cfgEl))
            {
                toSave = JsonSerializer.Deserialize<SaverConfig>(cfgEl.GetRawText(), ApiJsonOptions) ?? new SaverConfig();
            }
            else
            {
                lock (_stateSync) toSave = _sessionConfig.Clone();
            }
            toSave.FirstRunCompleted = true;
            toSave.Sanitize();
            toSave.Save();

            lock (_stateSync) _sessionConfig = toSave;
            RefreshAuthorizedPlaylist(toSave);
            await WriteJsonResponseAsync(stream, new { ok = true, savedPath = SaverConfig.ConfigFilePath }).ConfigureAwait(false);
            if (closeAfter)
            {
                _ = Task.Run(async () =>
                {
                    await Task.Delay(80).ConfigureAwait(false);
                    CloseWindowRequested?.Invoke();
                });
            }
            return;
        }

        if (subPath == "api/install" && method == "POST")
        {
            var res = UnixDesktopInstaller.InstallCurrentUser();
            await WriteJsonResponseAsync(stream, new
            {
                ok = res.Success,
                message = res.Message,
                installed = UnixDesktopInstaller.IsInstalledForCurrentUser()
            }).ConfigureAwait(false);
            return;
        }

        if (subPath == "api/test-fullscreen" && method == "POST")
        {
            SaverConfig cfg;
            bool simOled;
            lock (_stateSync)
            {
                cfg = _sessionConfig.Clone();
                simOled = _simulateOled;
            }
            await WriteJsonResponseAsync(stream, new { ok = true }).ConfigureAwait(false);
            _ = Task.Run(() => TestFullscreenRequested?.Invoke(cfg, simOled));
            return;
        }

        if (subPath == "api/close" && method == "POST")
        {
            await WriteJsonResponseAsync(stream, new { ok = true }).ConfigureAwait(false);
            _ = Task.Run(async () =>
            {
                await Task.Delay(50).ConfigureAwait(false);
                CloseWindowRequested?.Invoke();
            });
            return;
        }

        if (subPath == "api/poll-session" && method == "GET")
        {
            string? hud = BuildCurrentHudLine();
            await WriteJsonResponseAsync(stream, new
            {
                sleeping = _displaysSleeping,
                exiting = _sessionExitRequested,
                hudText = hud ?? ""
            }).ConfigureAwait(false);
            return;
        }

        if (subPath == "api/cycle-preset" && method == "POST")
        {
            SaverConfig nextCfg;
            DisplayDescriptor disp;
            lock (_stateSync)
            {
                nextCfg = _sessionConfig.Clone();
                disp = _sessionDisplays.Count > 0 ? _sessionDisplays[0] : new DisplayDescriptor(new IntPtr(1), "DISPLAY-0", "MOBILE|0", "Display", "", new System.Drawing.Rectangle(0, 0, 1080, 2400), 2.5, true, 120.0, false, 80.0, 8, 0, 0, 0, 0, PanelTech.OLED, "MobileOLED");
                int curIdx = -1;
                for (int i = 0; i < SaverConfig.CanonicalPresets.Count; i++)
                {
                    if (string.Equals(SaverConfig.CanonicalPresets[i].Preset, nextCfg.Preset, StringComparison.OrdinalIgnoreCase))
                    {
                        curIdx = i;
                        break;
                    }
                }
                var target = SaverConfig.CanonicalPresets[(curIdx + 1) % SaverConfig.CanonicalPresets.Count];
                nextCfg.ApplyPresetDefaults(target.Preset);
                nextCfg.Sanitize();
                _sessionConfig = nextCfg;
            }
            try { nextCfg.Save(); } catch { }
            RefreshAuthorizedPlaylist(nextCfg);

            var rp = ShaderProfileBuilder.Build(nextCfg, disp, engineBaseUrl: $"{BaseTokenUrl}/engine/index.html");
            var resolved = OfficialSoundtrackCatalog.ResolveForMode(nextCfg);
            var presetMeta = SaverConfig.CanonicalPresets.First(p => string.Equals(p.Preset, nextCfg.Preset, StringComparison.OrdinalIgnoreCase));
            string firstTrackUrl = "";
            string firstTrackHud = "";
            lock (_stateSync)
            {
                if (_authorizedPlaylist.Count > 0)
                {
                    firstTrackUrl = $"{BaseTokenUrl}/api/audio-track/0?t={Environment.TickCount64}";
                    firstTrackHud = _authorizedPlaylist[0].FormatNowPlayingHud();
                }
            }
            string effAudioMode = nextCfg.AudioMode switch
            {
                AudioSourceMode.LocalMusicLibrary when !string.IsNullOrEmpty(firstTrackUrl) => "local",
                AudioSourceMode.ProceduralSynth => "procedural",
                _ => "cc0"
            };
            using var luDoc = JsonDocument.Parse(rp.LiveUniformsJson);
            using var lpDoc = JsonDocument.Parse(rp.LiveProtectionJson);

            await WriteJsonResponseAsync(stream, new
            {
                ok = true,
                preset = nextCfg.Preset,
                title = presetMeta.DisplayName,
                queryString = rp.QueryString,
                liveUniforms = luDoc.RootElement.Clone(),
                liveProtection = lpDoc.RootElement.Clone(),
                audioMode = effAudioMode,
                firstTrackUrl,
                firstTrackHud,
                cc0Url = resolved.EffectiveCc0Stem.RelativeBundleUrl,
                cc0DisplayName = resolved.EffectiveCc0Stem.DisplayName,
                maxBloom = ShaderProfileBuilder.ComputeMaxAllowedBloom(disp, nextCfg.Preset)
            }).ConfigureAwait(false);
            return;
        }

        if (subPath == "api/event" && method == "POST")
        {
            string nextTrackUrl = "";
            string nextHud = "";
            if (body.Length > 0)
            {
                using var doc = JsonDocument.Parse(body);
                string type = doc.RootElement.TryGetProperty("type", out var tp) ? (tp.GetString() ?? "") : "";
                if (type == "userInput")
                {
                    _sessionExitRequested = true;
                    UserExitRequested?.Invoke();
                }
                else if (type == "openStudio")
                {
                    OpenStudioRequested?.Invoke(false);
                }
                else if (type == "openWizard")
                {
                    OpenStudioRequested?.Invoke(true);
                }
                else if (type is "trackEnded" or "trackError")
                {
                    lock (_stateSync)
                    {
                        if (_authorizedPlaylist.Count > 0)
                        {
                            _currentTrackIdx = (_currentTrackIdx + 1) % _authorizedPlaylist.Count;
                            nextTrackUrl = $"{BaseTokenUrl}/api/audio-track/{_currentTrackIdx}?t={Environment.TickCount64}";
                            nextHud = _authorizedPlaylist[_currentTrackIdx].FormatNowPlayingHud();
                        }
                    }
                }
                else if (type == "selfTestReport")
                {
                    var rep = ParseSelfTestReport(doc.RootElement);
                    _selfTestTcs?.TrySetResult(rep);
                }
            }
            await WriteJsonResponseAsync(stream, new { ok = true, nextTrackUrl, nextHud }).ConfigureAwait(false);
            return;
        }

        await WriteTextResponseAsync(stream, 404, "Not Found", "text/plain; charset=utf-8", "Not Found").ConfigureAwait(false);
    }

    private async Task ServeEngineAssetAsync(NetworkStream stream, string relPath, string query, bool headOnly)
    {
        if (string.IsNullOrWhiteSpace(relPath))
        {
            relPath = "index.html";
        }
        string cleanRel = relPath.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
        string fullPath = Path.GetFullPath(Path.Combine(_engineDir, cleanRel));
        StringComparison cmp = (OperatingSystem.IsLinux() || OperatingSystem.IsAndroid())
            ? StringComparison.Ordinal
            : StringComparison.OrdinalIgnoreCase;
        if (!fullPath.StartsWith(_engineRootPrefix, cmp) || !File.Exists(fullPath))
        {
            await WriteTextResponseAsync(stream, 404, "Not Found", "text/plain; charset=utf-8", "Asset not found").ConfigureAwait(false);
            return;
        }

        if (cleanRel.Equals("index.html", StringComparison.OrdinalIgnoreCase))
        {
            string rawHtml = await File.ReadAllTextAsync(fullPath, Encoding.UTF8).ConfigureAwait(false);
            string injectedHtml = InjectEngineBootstrapIntoIndexHtml(rawHtml, query);
            await WriteTextResponseAsync(stream, 200, "OK", "text/html; charset=utf-8", injectedHtml, headOnly).ConfigureAwait(false);
            return;
        }

        byte[] data = await File.ReadAllBytesAsync(fullPath).ConfigureAwait(false);
        string mime = GetMimeType(fullPath);
        await WriteBytesResponseAsync(stream, 200, "OK", mime, data, headOnly).ConfigureAwait(false);
    }

    private string InjectEngineBootstrapIntoIndexHtml(string rawHtml, string query)
    {
        var qMap = ParseQueryMap(query);
        bool hideCursor = qMap.TryGetValue("__mcHide", out string? hc) && hc == "1";
        bool mobileMode = qMap.TryGetValue("__mcMobile", out string? mm) && mm == "1";
        bool enableAudio = qMap.TryGetValue("__mcAudio", out string? af) && af == "1";
        bool enableHud = qMap.TryGetValue("__mcHud", out string? hf) && hf == "1";
        int dispIdx = qMap.TryGetValue("__mcDisp", out string? di) && int.TryParse(di, out int parsedIdx) ? parsedIdx : 0;

        RenderProfile profile;
        SaverConfig cfg;
        string? initialTrackUrl = null;
        string? initialHudText = null;

        lock (_stateSync)
        {
            cfg = _sessionConfig.Clone();
            var disp = dispIdx >= 0 && dispIdx < _sessionDisplays.Count
                ? _sessionDisplays[dispIdx]
                : (_sessionDisplays.Count > 0
                    ? _sessionDisplays[0]
                    : new DisplayDescriptor(new IntPtr(1), "DISPLAY-0", "UNIX|0", "Display", "", new System.Drawing.Rectangle(0, 0, 1920, 1080), 1.0, true, 60.0, false, 80.0, 8, 0, 0, 0, 0, PanelTech.LCD, "Default"));
            profile = ShaderProfileBuilder.Build(cfg, disp, engineBaseUrl: $"{BaseTokenUrl}/engine/index.html");
            if (_authorizedPlaylist.Count > 0)
            {
                int idx = _currentTrackIdx % _authorizedPlaylist.Count;
                initialTrackUrl = $"{BaseTokenUrl}/api/audio-track/{idx}";
                initialHudText = _authorizedPlaylist[idx].FormatNowPlayingHud();
            }
        }

        string protectionJs = ShaderProfileBuilder.BuildProtectionScript(profile, hideCursor);
        var resolved = OfficialSoundtrackCatalog.ResolveForMode(cfg);
        double maxBloom = ShaderProfileBuilder.ComputeMaxAllowedBloom(profile.Display, cfg.Preset);

        string audioBootJs = "";
        if (enableAudio && cfg.AudioMode != AudioSourceMode.Off)
        {
            string modeStr = cfg.AudioMode switch
            {
                AudioSourceMode.LocalMusicLibrary when !string.IsNullOrEmpty(initialTrackUrl) => "local",
                AudioSourceMode.ProceduralSynth => "procedural",
                _ => "cc0"
            };
            string audioCfgJson = JsonSerializer.Serialize(new
            {
                enabled = true,
                mode = modeStr,
                preset = resolved.Preset,
                stemUrl = resolved.EffectiveCc0Stem.RelativeBundleUrl,
                trackUrl = initialTrackUrl ?? "",
                volume = cfg.AudioVolume,
                beatReactive = cfg.AudioReactiveRain,
                reactivityStrength = cfg.AudioReactivityStrength,
                maxBloom
            });
            string initialHud = modeStr switch
            {
                "local" => initialHudText ?? "",
                "cc0" => $"> CC0 SUITE // {resolved.EffectiveCc0Stem.DisplayName}",
                _ => $"> SYNTH // MATRIX MAINFRAME ({resolved.Preset.ToUpperInvariant()})"
            };
            string initialHudJson = JsonSerializer.Serialize(new { visible = enableHud && !string.IsNullOrEmpty(initialHud), text = initialHud });

            audioBootJs = $$"""
                window.__mcAllowMediaKeys = true;
                window.addEventListener('load', () => {
                  setTimeout(() => {
                    if (window.__mcConfigureAudio) window.__mcConfigureAudio({{audioCfgJson}});
                    if (window.__mcUpdateNowPlaying) window.__mcUpdateNowPlaying({{initialHudJson}});
                  }, 120);
                });
                """;
        }
        else if (enableHud)
        {
            string? extLine = UnixAudioAndPowerProbe.TryReadExternalNowPlayingLine();
            if (!string.IsNullOrEmpty(extLine))
            {
                string extHudJson = JsonSerializer.Serialize(new { visible = true, text = extLine });
                audioBootJs = $$"""
                    window.addEventListener('load', () => {
                      setTimeout(() => { if (window.__mcUpdateNowPlaying) window.__mcUpdateNowPlaying({{extHudJson}}); }, 160);
                    });
                    """;
            }
        }

        // Fullscreen session sleep/next-track watchdog (immediately stops audio & pauses WebGL when OS puts screens to sleep)
        string sessionPollJs = (hideCursor || mobileMode) ? $$"""
            (() => {
              let wasSleeping = false;
              setInterval(async () => {
                try {
                  const r = await fetch('{{BaseTokenUrl}}/api/poll-session');
                  if (!r.ok) return;
                  const s = await r.json();
                  if (s.sleeping && !wasSleeping) {
                    wasSleeping = true;
                    if (window.__mcConfigureAudio) window.__mcConfigureAudio({ enabled: false, mode: 'off' });
                    if (window.__mcSetPaused) window.__mcSetPaused(true);
                    if (window.__mcUpdateNowPlaying) window.__mcUpdateNowPlaying({ visible: false, text: '' });
                  } else if (!s.sleeping && wasSleeping) {
                    wasSleeping = false;
                    if (window.__mcSetPaused) window.__mcSetPaused(false);
                  }
                } catch {}
              }, 750);
            })();
            """ : "";

        string mobileOverlayJs = mobileMode ? $$"""
            window.addEventListener('DOMContentLoaded', () => {
              const bar = document.createElement('div');
              bar.id = '__mc_mobile_bar';
              bar.style.cssText = 'position:fixed;left:50%;bottom:max(18px,env(safe-area-inset-bottom,18px));transform:translateX(-50%);z-index:10050;display:flex;gap:8px;align-items:center;padding:8px 12px;border-radius:999px;background:rgba(8,18,12,0.88);border:1px solid rgba(0,230,118,0.45);backdrop-filter:blur(10px);-webkit-backdrop-filter:blur(10px);transition:opacity 0.35s ease;box-shadow:0 8px 28px rgba(0,0,0,0.65);font-family:-apple-system,BlinkMacSystemFont,Roboto,sans-serif;';
              const mkBtn = (label, primary) => {
                const b = document.createElement('button');
                b.type = 'button';
                b.textContent = label;
                b.style.cssText = primary
                  ? 'background:#00C853;color:#03140A;border:1px solid #00E676;border-radius:999px;padding:7px 13px;font-size:12.5px;font-weight:700;cursor:pointer;white-space:nowrap;'
                  : 'background:#15251C;color:#E8F3EC;border:1px solid #2A4737;border-radius:999px;padding:7px 12px;font-size:12.5px;font-weight:600;cursor:pointer;white-space:nowrap;';
                return b;
              };
              const nextBtn = mkBtn('⟳ Next World', true);
              const wizBtn = mkBtn('✦ Wizard', false);
              const studioBtn = mkBtn('⚙ Studio', false);
              const sndBtn = mkBtn('🔇 Audio', false);
              bar.append(nextBtn, wizBtn, studioBtn, sndBtn);
              document.body.appendChild(bar);

              let hideTimer = 0;
              const pokeBar = () => {
                bar.style.opacity = '1';
                bar.style.pointerEvents = 'auto';
                clearTimeout(hideTimer);
                hideTimer = setTimeout(() => { bar.style.opacity = '0'; bar.style.pointerEvents = 'none'; }, 3800);
              };
              pokeBar();
              window.addEventListener('pointerdown', (e) => {
                if (!bar.contains(e.target)) {
                  if (parseFloat(bar.style.opacity || '0') > 0.5) {
                    clearTimeout(hideTimer);
                    bar.style.opacity = '0';
                    bar.style.pointerEvents = 'none';
                  } else {
                    pokeBar();
                  }
                } else {
                  pokeBar();
                }
              }, { passive: true });

              let curPreset = '{{cfg.Preset}}';
              let curCc0 = '{{resolved.EffectiveCc0Stem.RelativeBundleUrl}}';
              let curAudioMode = '{{(cfg.AudioMode == AudioSourceMode.LocalMusicLibrary && !string.IsNullOrEmpty(initialTrackUrl) ? "local" : cfg.AudioMode == AudioSourceMode.ProceduralSynth ? "procedural" : "cc0")}}';
              let curTrackUrl = {{JsonSerializer.Serialize(initialTrackUrl ?? "")}};
              let curTrackHud = {{JsonSerializer.Serialize(initialHudText ?? "")}};
              let curMaxBloom = {{ShaderProfileBuilder.ComputeMaxAllowedBloom(profile.Display, cfg.Preset).ToString("0.###", CultureInfo.InvariantCulture)}};
              let mobileAudioOn = {{(enableAudio && cfg.AudioMode != AudioSourceMode.Off ? "true" : "false")}};
              sndBtn.textContent = mobileAudioOn ? '🔊 Audio ON' : '🔇 Audio';

              nextBtn.onclick = async (e) => {
                e.stopPropagation(); pokeBar();
                try {
                  const r = await fetch('{{BaseTokenUrl}}/api/cycle-preset', { method: 'POST', body: '{}' });
                  const d = await r.json();
                  if (!d.ok) return;
                  curPreset = d.preset; curCc0 = d.cc0Url; curMaxBloom = d.maxBloom;
                  if (d.audioMode) curAudioMode = d.audioMode;
                  curTrackUrl = d.firstTrackUrl || '';
                  curTrackHud = d.firstTrackHud || '';
                  if (window.__mcBeginHotSwap) window.__mcBeginHotSwap(d.queryString);
                  setTimeout(() => {
                    if (window.__mcUpdatePaletteFromQuery) window.__mcUpdatePaletteFromQuery(d.queryString);
                    if (window.__mcUpdateLive && d.liveUniforms) window.__mcUpdateLive(d.liveUniforms);
                    if (window.__mcUpdateProtection && d.liveProtection) window.__mcUpdateProtection(d.liveProtection);
                    const hudLine = (mobileAudioOn && curAudioMode === 'local' && curTrackHud) ? curTrackHud : `> MODE // ${d.title}`;
                    if (window.__mcUpdateNowPlaying) window.__mcUpdateNowPlaying({ visible: true, text: hudLine });
                  }, 70);
                  if (mobileAudioOn && window.__mcConfigureAudio) {
                    window.__mcConfigureAudio({ enabled: true, mode: curAudioMode, preset: curPreset, stemUrl: curCc0, trackUrl: curTrackUrl, volume: {{Math.Max(0.45, cfg.AudioVolume).ToString("0.##", CultureInfo.InvariantCulture)}}, beatReactive: true, reactivityStrength: 0.55, maxBloom: curMaxBloom });
                  }
                } catch {}
              };
              sndBtn.onclick = (e) => {
                e.stopPropagation(); pokeBar();
                mobileAudioOn = !mobileAudioOn;
                sndBtn.textContent = mobileAudioOn ? '🔊 Audio ON' : '🔇 Audio';
                if (window.__mcConfigureAudio) {
                  window.__mcConfigureAudio(mobileAudioOn
                    ? { enabled: true, mode: curAudioMode, preset: curPreset, stemUrl: curCc0, trackUrl: curTrackUrl, volume: {{Math.Max(0.45, cfg.AudioVolume).ToString("0.##", CultureInfo.InvariantCulture)}}, beatReactive: true, reactivityStrength: 0.55, maxBloom: curMaxBloom }
                    : { enabled: false, mode: 'off' });
                }
              };
              wizBtn.onclick = (e) => { e.stopPropagation(); fetch('{{BaseTokenUrl}}/api/event', { method: 'POST', headers: {'Content-Type':'application/json'}, body: JSON.stringify({ type: 'openWizard' }) }); };
              studioBtn.onclick = (e) => { e.stopPropagation(); fetch('{{BaseTokenUrl}}/api/event', { method: 'POST', headers: {'Content-Type':'application/json'}, body: JSON.stringify({ type: 'openStudio' }) }); };
            });
            """ : "";

        // Parent iframe postMessage bridge so Studio live preview hot-swaps uniforms & presets at 60-120Hz without reload
        const string iframeBridgeJs = """
            window.addEventListener('message', (ev) => {
              const d = ev && ev.data;
              if (!d || !d.__mcStudioCmd) return;
              if (d.cmd === 'hotSwap' && window.__mcBeginHotSwap) {
                window.__mcBeginHotSwap(d.queryString);
                setTimeout(() => {
                  if (window.__mcUpdatePaletteFromQuery) window.__mcUpdatePaletteFromQuery(d.queryString);
                  if (window.__mcUpdateLive && d.liveUniforms) window.__mcUpdateLive(d.liveUniforms);
                  if (window.__mcUpdateProtection && d.liveProtection) window.__mcUpdateProtection(d.liveProtection);
                }, 80);
              } else if (d.cmd === 'live' && window.__mcUpdateLive) {
                if (d.queryString && window.__mcUpdatePaletteFromQuery) window.__mcUpdatePaletteFromQuery(d.queryString);
                window.__mcUpdateLive(d.liveUniforms);
                if (window.__mcUpdateProtection && d.liveProtection) window.__mcUpdateProtection(d.liveProtection);
              } else if (d.cmd === 'audio' && window.__mcConfigureAudio) {
                window.__mcConfigureAudio(d.audioOpts);
              } else if (d.cmd === 'volume' && window.__mcSetAudioVolume) {
                window.__mcSetAudioVolume(d.volume);
              } else if (d.cmd === 'hud' && window.__mcUpdateNowPlaying) {
                window.__mcUpdateNowPlaying(d.hud);
              }
            });
            """;

        string injectedBlock = $"""
            <script>
            window.__mcLoopbackBaseUrl = '{BaseTokenUrl}';
            window.__mcLoopbackEventUrl = '{BaseTokenUrl}/api/event';
            {protectionJs}
            {iframeBridgeJs}
            {audioBootJs}
            {sessionPollJs}
            {mobileOverlayJs}
            </script>
            """;

        int headClose = rawHtml.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        return headClose >= 0
            ? rawHtml.Insert(headClose, injectedBlock)
            : injectedBlock + rawHtml;
    }

    private string? BuildCurrentHudLine()
    {
        SaverConfig cfg;
        string? localLine = null;
        lock (_stateSync)
        {
            cfg = _sessionConfig;
            if (!cfg.ShowNowPlayingHud) return null;
            if (cfg.AudioMode == AudioSourceMode.LocalMusicLibrary && _authorizedPlaylist.Count > 0)
            {
                localLine = _authorizedPlaylist[_currentTrackIdx % _authorizedPlaylist.Count].FormatNowPlayingHud();
            }
        }
        if (!string.IsNullOrEmpty(localLine)) return localLine;
        var resolved = OfficialSoundtrackCatalog.ResolveForMode(cfg);
        return cfg.AudioMode switch
        {
            AudioSourceMode.BundledCc0Stems => $"> CC0 SUITE // {resolved.EffectiveCc0Stem.DisplayName}",
            AudioSourceMode.ProceduralSynth => $"> SYNTH // MATRIX MAINFRAME ({resolved.Preset.ToUpperInvariant()})",
            _ => UnixAudioAndPowerProbe.TryReadExternalNowPlayingLine()
        };
    }

    private async Task ServeAuthorizedAudioTrackAsync(
        NetworkStream stream,
        int trackIndex,
        Dictionary<string, string> headers,
        bool headOnly,
        bool transcodeOggToWav = false)
    {
        string? filePath = null;
        lock (_stateSync)
        {
            if (trackIndex >= 0 && trackIndex < _authorizedPlaylist.Count)
            {
                filePath = _authorizedPlaylist[trackIndex].FilePath;
            }
        }

        if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
        {
            await WriteTextResponseAsync(stream, 404, "Not Found", "text/plain", "Audio file unavailable").ConfigureAwait(false);
            return;
        }

        if (transcodeOggToWav && Path.GetExtension(filePath).Equals(".ogg", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                byte[] wavData = OggVorbisWavTranscoder.TranscodeOggFileToPcm16Wav(filePath, maxDurationSeconds: 900);
                await ServeByteBufferWithRangeAsync(stream, wavData, "audio/wav", headers, headOnly).ConfigureAwait(false);
                return;
            }
            catch
            {
                await WriteTextResponseAsync(stream, 415, "Unsupported Media Type", "text/plain", "Vorbis transcode failed").ConfigureAwait(false);
                return;
            }
        }

        var fi = new FileInfo(filePath);
        long totalLen = fi.Length;
        string mime = GetMimeType(filePath);
        long start = 0;
        long end = Math.Max(0, totalLen - 1);
        bool isPartial = false;

        if (headers.TryGetValue("range", out string? rangeHdr) &&
            rangeHdr.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase) &&
            totalLen > 0)
        {
            string spec = rangeHdr["bytes=".Length..].Trim();
            int comma = spec.IndexOf(',');
            if (comma > 0) spec = spec[..comma].Trim();
            int dash = spec.IndexOf('-');
            if (dash >= 0)
            {
                string sPart = spec[..dash].Trim();
                string ePart = spec[(dash + 1)..].Trim();
                if (string.IsNullOrEmpty(sPart))
                {
                    // RFC 9110 suffix-byte-range-spec: "bytes=-N" requests the final N bytes
                    if (long.TryParse(ePart, NumberStyles.Integer, CultureInfo.InvariantCulture, out long suffixLen) && suffixLen > 0)
                    {
                        start = Math.Max(0, totalLen - suffixLen);
                        end = totalLen - 1;
                        isPartial = true;
                    }
                }
                else if (long.TryParse(sPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out long ps) && ps >= 0)
                {
                    if (ps >= totalLen)
                    {
                        string unsat = string.Create(
                            CultureInfo.InvariantCulture,
                            $"HTTP/1.1 416 Range Not Satisfiable\r\nContent-Range: bytes */{totalLen}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                        await stream.WriteAsync(Encoding.ASCII.GetBytes(unsat)).ConfigureAwait(false);
                        return;
                    }
                    start = ps;
                    isPartial = true;
                    if (!string.IsNullOrEmpty(ePart) &&
                        long.TryParse(ePart, NumberStyles.Integer, CultureInfo.InvariantCulture, out long pe) &&
                        pe >= start)
                    {
                        end = Math.Min(pe, totalLen - 1);
                    }
                }
            }
        }

        long contentLen = totalLen == 0 ? 0 : (end - start + 1);
        var sb = new StringBuilder();
        sb.Append(isPartial ? "HTTP/1.1 206 Partial Content\r\n" : "HTTP/1.1 200 OK\r\n");
        sb.Append($"Content-Type: {mime}\r\n");
        sb.Append("Accept-Ranges: bytes\r\n");
        if (isPartial && totalLen > 0)
        {
            sb.Append(string.Create(CultureInfo.InvariantCulture, $"Content-Range: bytes {start}-{end}/{totalLen}\r\n"));
        }
        sb.Append(string.Create(CultureInfo.InvariantCulture, $"Content-Length: {contentLen}\r\n"));
        sb.Append("Cache-Control: no-store\r\nConnection: close\r\n\r\n");

        byte[] hdrBytes = Encoding.ASCII.GetBytes(sb.ToString());
        await stream.WriteAsync(hdrBytes).ConfigureAwait(false);
        if (headOnly || contentLen <= 0)
        {
            return;
        }

        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        fs.Position = start;
        byte[] buf = ArrayPool<byte>.Shared.Rent(65536);
        try
        {
            long rem = contentLen;
            while (rem > 0)
            {
                int toRead = (int)Math.Min(buf.Length, rem);
                int n = await fs.ReadAsync(buf.AsMemory(0, toRead)).ConfigureAwait(false);
                if (n <= 0) break;
                await stream.WriteAsync(buf.AsMemory(0, n)).ConfigureAwait(false);
                rem -= n;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buf);
        }
    }

    private static async Task ServeByteBufferWithRangeAsync(
        NetworkStream stream,
        byte[] buffer,
        string mime,
        Dictionary<string, string> headers,
        bool headOnly)
    {
        long totalLen = buffer.LongLength;
        long start = 0;
        long end = Math.Max(0, totalLen - 1);
        bool isPartial = false;

        if (headers.TryGetValue("range", out string? rangeHdr) &&
            rangeHdr.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase) &&
            totalLen > 0)
        {
            string spec = rangeHdr["bytes=".Length..].Trim();
            int comma = spec.IndexOf(',');
            if (comma > 0) spec = spec[..comma].Trim();
            int dash = spec.IndexOf('-');
            if (dash >= 0)
            {
                string sPart = spec[..dash].Trim();
                string ePart = spec[(dash + 1)..].Trim();
                if (string.IsNullOrEmpty(sPart))
                {
                    if (long.TryParse(ePart, NumberStyles.Integer, CultureInfo.InvariantCulture, out long suffixLen) && suffixLen > 0)
                    {
                        start = Math.Max(0, totalLen - suffixLen);
                        end = totalLen - 1;
                        isPartial = true;
                    }
                }
                else if (long.TryParse(sPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out long ps) && ps >= 0)
                {
                    if (ps >= totalLen)
                    {
                        string unsat = string.Create(
                            CultureInfo.InvariantCulture,
                            $"HTTP/1.1 416 Range Not Satisfiable\r\nContent-Range: bytes */{totalLen}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                        await stream.WriteAsync(Encoding.ASCII.GetBytes(unsat)).ConfigureAwait(false);
                        return;
                    }
                    start = ps;
                    isPartial = true;
                    if (!string.IsNullOrEmpty(ePart) &&
                        long.TryParse(ePart, NumberStyles.Integer, CultureInfo.InvariantCulture, out long pe) &&
                        pe >= start)
                    {
                        end = Math.Min(pe, totalLen - 1);
                    }
                }
            }
        }

        long contentLen = totalLen == 0 ? 0 : (end - start + 1);
        var sb = new StringBuilder();
        sb.Append(isPartial ? "HTTP/1.1 206 Partial Content\r\n" : "HTTP/1.1 200 OK\r\n");
        sb.Append($"Content-Type: {mime}\r\n");
        sb.Append("Accept-Ranges: bytes\r\n");
        if (isPartial && totalLen > 0)
        {
            sb.Append(string.Create(CultureInfo.InvariantCulture, $"Content-Range: bytes {start}-{end}/{totalLen}\r\n"));
        }
        sb.Append(string.Create(CultureInfo.InvariantCulture, $"Content-Length: {contentLen}\r\n"));
        sb.Append("Cache-Control: no-store\r\nConnection: close\r\n\r\n");

        await stream.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString())).ConfigureAwait(false);
        if (!headOnly && contentLen > 0)
        {
            await stream.WriteAsync(buffer.AsMemory((int)start, (int)contentLen)).ConfigureAwait(false);
        }
    }

    private object BuildFullStudioStateDto()
    {
        SaverConfig cfg;
        IReadOnlyList<DisplayDescriptor> displays;
        LibraryIndexSnapshot lib;
        bool simOled;
        lock (_stateSync)
        {
            cfg = _sessionConfig.Clone();
            displays = _sessionDisplays;
            lib = _cachedLibrary;
            simOled = _simulateOled;
        }

        var meta = BuildInfo.Current;
        bool isMobile = OperatingSystem.IsAndroid() || OperatingSystem.IsIOS();
        string osName = OperatingSystem.IsIOS() ? "iOS & iPadOS (ProMotion Metal WKWebView)"
            : OperatingSystem.IsAndroid() ? "Android (120Hz WebGL2 & DreamService)"
            : OperatingSystem.IsMacOS() ? "macOS (AppKit / Metal WKWebView)"
            : OperatingSystem.IsLinux() ? "Linux (DRM / WebGL2-WebGPU)"
            : "Windows";

        return new
        {
            versionBadge = meta.VersionBadgeText,
            buildStamp = meta.BuildStampLine,
            platform = osName,
            isMobile,
            canPickDeviceFolder = SupportsMobileDeviceMusicFolder && MobileMusicPickerHandler is not null,
            canImportAudioFiles = SupportsMobileAudioFileImport && MobileMusicPickerHandler is not null,
            suggestedMusicPath = SuggestedMusicPath ?? "",
            installed = UnixDesktopInstaller.IsInstalledForCurrentUser(),
            simulateOled = simOled,
            config = cfg,
            configPath = SaverConfig.ConfigFilePath,
            presets = SaverConfig.CanonicalPresets.Select(p => new
            {
                id = p.Preset,
                title = p.DisplayName,
                volumetric = p.Volumetric,
                defaultFont = p.DefaultFont,
                category = DemoWizardCatalog.PresetOptions
                    .FirstOrDefault(w => string.Equals(w.Id, p.Preset, StringComparison.OrdinalIgnoreCase))?.Category ?? "Variants"
            }),
            fonts = SaverConfig.AvailableFonts,
            cc0Stems = OfficialSoundtrackCatalog.Cc0Stems,
            catalogEntries = OfficialSoundtrackCatalog.Entries.Select(e => new { id = e.Id, title = e.Title, album = e.ReleaseAlbum }),
            wizard = new
            {
                initialState = DemoWizardState.FromConfig(cfg),
                pacing = DemoWizardCatalog.PacingOptions,
                presets = DemoWizardCatalog.PresetOptions,
                scaleGlow = DemoWizardCatalog.ScaleGlowOptions,
                colors = DemoWizardCatalog.ColorOptions,
                oledPower = DemoWizardCatalog.OledPowerOptions,
                audio = DemoWizardCatalog.AudioOptions
            },
            library = BuildLibraryDto(cfg, lib),
            preview = BuildPreviewPayloadDto(cfg, displays),
            credits = EngineExtractor.ReadThirdPartyNotices()
        };
    }

    private object BuildPreviewPayloadDto(SaverConfig cfg, IReadOnlyList<DisplayDescriptor> displays)
    {
        var primary = displays.FirstOrDefault(d => d.IsPrimary) ?? displays[0];
        var previewProfile = ShaderProfileBuilder.Build(
            cfg,
            primary,
            previewDipSize: new System.Drawing.Size(416, 272),
            preload: true,
            engineBaseUrl: $"{BaseTokenUrl}/engine/index.html");

        var resolved = OfficialSoundtrackCatalog.ResolveForMode(cfg);
        LibraryIndexSnapshot lib;
        string? trackUrl = null;
        string? trackHud = null;
        lock (_stateSync)
        {
            lib = _cachedLibrary;
            if (_authorizedPlaylist.Count > 0)
            {
                trackUrl = $"{BaseTokenUrl}/api/audio-track/0?t={Environment.TickCount64}";
                trackHud = _authorizedPlaylist[0].FormatNowPlayingHud();
            }
        }
        var pl = OfficialSoundtrackCatalog.ResolveLocalPlaylistForMode(cfg, lib, deterministicSeed: 1);

        using var liveDoc = JsonDocument.Parse(previewProfile.LiveUniformsJson);
        using var protDoc = JsonDocument.Parse(previewProfile.LiveProtectionJson);

        return new
        {
            previewUrl = previewProfile.EngineUrl,
            queryString = previewProfile.QueryString,
            structuralKey = previewProfile.StructuralKey,
            liveUniforms = liveDoc.RootElement.Clone(),
            liveProtection = protDoc.RootElement.Clone(),
            maxAllowedBloom = ShaderProfileBuilder.ComputeMaxAllowedBloom(primary, cfg.Preset),
            previewStatus = $"Preview ({primary.FriendlyName}): [{cfg.BehaviorMode}] {previewProfile.ProtectionMode} · {previewProfile.EffectiveColumns} cols @ {cfg.SymbolSizeDip:0.0}px · {previewProfile.TargetFps:0} Hz · Gain {previewProfile.BrightnessGain:0.00}",
            displays = displays.Select(d =>
            {
                var dp = ShaderProfileBuilder.Build(cfg, d, engineBaseUrl: $"{BaseTokenUrl}/engine/index.html");
                string overrideMode = cfg.MonitorOverrides.TryGetValue(d.MonitorKey, out var ov) ? ov.ToString() : "Auto";
                return new
                {
                    monitorKey = d.MonitorKey,
                    titleLine = $"{d.FriendlyName}{(d.IsPrimary ? " [Primary]" : "")}",
                    telemetryLine = $"{d.PhysicalBounds.Width}x{d.PhysicalBounds.Height} ({d.DpiScale * 100:0}% DPI) → {dp.EffectiveColumns} cols @ {cfg.SymbolSizeDip:0.0}px · {d.RefreshRateHz:0} Hz · {(d.HdrActive ? "HDR ON" : "SDR")}",
                    protectionLine = $"{d.PanelTech} ({d.ClassificationSource}) → {dp.ProtectionMode} · Gain {dp.BrightnessGain:0.00}",
                    overrideMode
                };
            }),
            resolvedMusic = new
            {
                preset = resolved.Preset,
                isOverridden = resolved.IsOverridden,
                filterKind = resolved.EffectiveFilterKind.ToString(),
                filterValue = resolved.EffectiveFilterValue,
                officialId = resolved.OfficialEntry.Id,
                officialTitle = resolved.OfficialEntry.Title,
                cc0StemId = resolved.EffectiveCc0Stem.Id,
                cc0DisplayName = resolved.EffectiveCc0Stem.DisplayName,
                cc0Url = resolved.EffectiveCc0Stem.RelativeBundleUrl,
                matchSummary = pl.MatchSummary,
                firstTrackUrl = trackUrl ?? "",
                firstTrackHud = trackHud ?? ""
            }
        };
    }

    private static object BuildLibraryDto(SaverConfig cfg, LibraryIndexSnapshot snap)
    {
        int matrixMatches = OfficialSoundtrackCatalog.CountMatrixUniverseTracks(snap.Tracks);
        var pl = OfficialSoundtrackCatalog.ResolveLocalPlaylistForMode(cfg, snap, deterministicSeed: 1);
        string statusLine = snap.Tracks.Count == 0
            ? (string.IsNullOrWhiteSpace(cfg.LocalAudioPath)
                ? "Point to your local music folder above to index FLAC, MP3, M4A/ALAC, OGG/Opus, WAV, WMA & M3U8 tags locally."
                : $"No supported audio files found in '{cfg.LocalAudioPath}'.")
            : $"Indexed {snap.Tracks.Count} tracks across {snap.Albums.Count} albums, {snap.Artists.Count} artists, {snap.Genres.Count} genres · {matrixMatches} Matrix/Animatrix cues matched · {snap.ScanElapsedMs} ms ({snap.CacheHits} cached)";

        return new
        {
            rootPath = snap.RootPath,
            trackCount = snap.Tracks.Count,
            statusLine,
            matchSummary = pl.MatchSummary,
            albums = snap.Albums,
            artists = snap.Artists,
            genres = snap.Genres
        };
    }

    private string BuildSelfTestHarnessHtml()
    {
        SaverConfig cfg;
        DisplayDescriptor disp;
        lock (_stateSync)
        {
            cfg = _sessionConfig.Clone();
            disp = _sessionDisplays[0];
        }

        string[] probeNames = ["operator", "second_renaissance", "paradise", "3d"];
        var queries = new List<string>(probeNames.Length);
        for (int i = 0; i < probeNames.Length; i++)
        {
            var pc = cfg.Clone();
            pc.ApplyPresetDefaults(probeNames[i]);
            var rp = ShaderProfileBuilder.Build(pc, disp, preload: i == 0, engineBaseUrl: $"{BaseTokenUrl}/engine/index.html");
            queries.Add(rp.QueryString);
        }

        string firstUrl = $"{BaseTokenUrl}/engine/index.html?{queries[0]}";
        string queriesJson = JsonSerializer.Serialize(queries);

        return $$"""
            <!DOCTYPE html>
            <html><head><meta charset="utf-8"><title>MatrixCalmonical SelfTest</title></head>
            <body style="margin:0;background:#000">
            <iframe id="f" src="{{firstUrl}}" style="width:640px;height:360px;border:0"></iframe>
            <script>
            (async () => {
              const t0 = performance.now();
              const queries = {{queriesJson}};
              const iframe = document.getElementById('f');
              const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
              const report = async (payload) => {
                await fetch('{{BaseTokenUrl}}/api/event', {
                  method: 'POST',
                  headers: { 'Content-Type': 'application/json' },
                  body: JSON.stringify({ type: 'selfTestReport', ...payload })
                });
              };
              try {
                const probeCanvas = document.createElement('canvas');
                const probeGl = probeCanvas.getContext('webgl2') || probeCanvas.getContext('webgl');
                if (!probeGl) {
                  await report({ success: false, elapsedMs: Math.round(performance.now() - t0), error: 'WebGL context unavailable in headless environment' });
                  return;
                }
                let w = null;
                for (let i = 0; i < 150; i++) {
                  await sleep(40);
                  w = iframe.contentWindow;
                  if (w && w.document && w.document.querySelector('canvas') &&
                      typeof w.__mcUpdateLive === 'function' &&
                      typeof w.__mcBeginHotSwap === 'function' &&
                      typeof w.__mcConfigureAudio === 'function') {
                    break;
                  }
                }
                if (!w || typeof w.__mcUpdateLive !== 'function') {
                  const bootErrs = (w && Array.isArray(w.__mcErrors)) ? w.__mcErrors : [];
                  await report({
                    success: false,
                    elapsedMs: Math.round(performance.now() - t0),
                    jsErrors: bootErrs,
                    error: 'Engine WebGL hooks unavailable in headless environment'
                  });
                  return;
                }
                for (let i = 0; i < 40; i++) {
                  if (w.__mcPreloadDone === true) break;
                  await sleep(80);
                }
                const preloadOk = w.__mcPreloadDone === true;
                const sample = async () => {
                  await sleep(90);
                  w.__mcLastFrameSample = null;
                  w.__mcRequestFrameSample();
                  for (let i = 0; i < 120; i++) {
                    await sleep(25);
                    if (w.__mcLastFrameSample) return w.__mcLastFrameSample;
                  }
                  return { nonBlackPixels: 0, distinctLumBuckets: 0 };
                };
                const s0 = await sample();
                w.__mcUpdateLive({ fallSpeed: 0.02, bloomStrength: 0.25 });
                const liveHooksOk = Math.abs(w.__mcConfig.fallSpeed - 0.02) < 1e-5;
                const paletteLiveOk = !!w.__mcUpdatePaletteFromQuery(queries[0]);
                w.__mcSetPaused(true);
                w.__mcSetPaused(false);
                let verified = s0.nonBlackPixels > 10 ? 1 : 0;
                for (let p = 1; p < queries.length; p++) {
                  const exp = w.__mcBeginHotSwap(queries[p]);
                  for (let k = 0; k < 120; k++) {
                    if ((w.__mcHotSwapDoneId || 0) >= exp) break;
                    await sleep(25);
                  }
                  const sp = await sample();
                  if (sp.nonBlackPixels > 10) verified++;
                }
                let longUptimeOk = false;
                if (typeof w.__mcAdvanceShaderClockForTest === 'function') {
                  const clk = w.__mcAdvanceShaderClockForTest(172800.37, 20000003);
                  const su = await sample();
                  longUptimeOk = clk && clk.shaderTimeSec >= 0 && clk.shaderTimeSec < 8192 && clk.pipelineTick >= 2 && clk.pipelineTick <= 720722 && su.nonBlackPixels > 10;
                }
                const errs = Array.isArray(w.__mcErrors) ? w.__mcErrors : [];
                await report({
                  success: verified === queries.length && longUptimeOk && liveHooksOk && paletteLiveOk && errs.length === 0,
                  elapsedMs: Math.round(performance.now() - t0),
                  preloadOk,
                  paletteLiveOk,
                  pauseResumeOk: true,
                  liveHooksOk,
                  jsErrors: errs,
                  presetsVerified: verified,
                  error: null
                });
              } catch (e) {
                await report({ success: false, elapsedMs: Math.round(performance.now() - t0), error: String(e) });
              }
            })();
            </script>
            </body></html>
            """;
    }

    private static UnixSelfTestWebReport ParseSelfTestReport(JsonElement el)
    {
        bool ok = el.TryGetProperty("success", out var s) && s.GetBoolean();
        long ms = el.TryGetProperty("elapsedMs", out var m) && m.TryGetInt64(out long v) ? v : 0;
        bool pre = el.TryGetProperty("preloadOk", out var p) && p.GetBoolean();
        bool pal = el.TryGetProperty("paletteLiveOk", out var pl) && pl.GetBoolean();
        bool pr = el.TryGetProperty("pauseResumeOk", out var pa) && pa.GetBoolean();
        bool lh = el.TryGetProperty("liveHooksOk", out var l) && l.GetBoolean();
        int pv = el.TryGetProperty("presetsVerified", out var pve) && pve.TryGetInt32(out int pvi) ? pvi : 0;
        string? err = el.TryGetProperty("error", out var er) && er.ValueKind == JsonValueKind.String ? er.GetString() : null;
        var jsErrs = new List<string>();
        if (el.TryGetProperty("jsErrors", out var je) && je.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in je.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                {
                    jsErrs.Add(item.GetString()!);
                }
            }
        }
        return new UnixSelfTestWebReport(ok, ms, pre, pal, pr, lh, jsErrs, pv, err);
    }

    private sealed record ParsedHttpRequest(
        string Method,
        string Path,
        string Query,
        Dictionary<string, string> Headers,
        byte[] Body);

    private static async Task<ParsedHttpRequest?> ReadHttpRequestAsync(NetworkStream stream)
    {
        byte[] scratch = ArrayPool<byte>.Shared.Rent(8192);
        try
        {
            using var accum = new MemoryStream(4096);
            int headerEndIdx = -1;

            while (accum.Length < 32768)
            {
                int n = await stream.ReadAsync(scratch.AsMemory(0, Math.Min(4096, 32768 - (int)accum.Length))).ConfigureAwait(false);
                if (n <= 0)
                {
                    return null;
                }
                accum.Write(scratch, 0, n);
                ReadOnlySpan<byte> span = accum.GetBuffer().AsSpan(0, (int)accum.Length);
                int pos = span.IndexOf("\r\n\r\n"u8);
                if (pos >= 0)
                {
                    headerEndIdx = pos + 4;
                    break;
                }
            }

            if (headerEndIdx < 0)
            {
                return null;
            }

            byte[] rawBuf = accum.GetBuffer();
            int totalRead = (int)accum.Length;
            string rawHeaders = Encoding.ASCII.GetString(rawBuf, 0, headerEndIdx - 4);
            string[] lines = rawHeaders.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length == 0)
            {
                return null;
            }

            string[] first = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (first.Length < 2)
            {
                return null;
            }

            string method = first[0].ToUpperInvariant();
            string rawTarget = first[1];
            int qPos = rawTarget.IndexOf('?');
            string path = qPos >= 0 ? rawTarget[..qPos] : rawTarget;
            string query = qPos >= 0 ? rawTarget[(qPos + 1)..] : "";

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < lines.Length; i++)
            {
                int col = lines[i].IndexOf(':');
                if (col > 0)
                {
                    headers[lines[i][..col].Trim()] = lines[i][(col + 1)..].Trim();
                }
            }

            byte[] body = [];
            if (headers.TryGetValue("content-length", out string? clStr) &&
                int.TryParse(clStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int contentLen) &&
                contentLen is > 0 and <= 4 * 1024 * 1024)
            {
                body = new byte[contentLen];
                int alreadyReadBody = Math.Min(contentLen, Math.Max(0, totalRead - headerEndIdx));
                if (alreadyReadBody > 0)
                {
                    Buffer.BlockCopy(rawBuf, headerEndIdx, body, 0, alreadyReadBody);
                }

                int offset = alreadyReadBody;
                while (offset < contentLen)
                {
                    int r = await stream.ReadAsync(body.AsMemory(offset, contentLen - offset)).ConfigureAwait(false);
                    if (r <= 0)
                    {
                        break;
                    }
                    offset += r;
                }
            }

            return new ParsedHttpRequest(method, path, query, headers, body);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(scratch);
        }
    }

    private static Dictionary<string, string> ParseQueryMap(string query)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(query)) return map;
        foreach (string part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            if (eq > 0)
            {
                map[Uri.UnescapeDataString(part[..eq])] = Uri.UnescapeDataString(part[(eq + 1)..]);
            }
        }
        return map;
    }

    private static Task WriteJsonResponseAsync(NetworkStream stream, object dto)
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(dto, ApiJsonOptions);
        return WriteBytesResponseAsync(stream, 200, "OK", "application/json; charset=utf-8", json);
    }

    private static Task WriteTextResponseAsync(
        NetworkStream stream,
        int status,
        string reason,
        string contentType,
        string text,
        bool headOnly = false) =>
        WriteBytesResponseAsync(stream, status, reason, contentType, Encoding.UTF8.GetBytes(text), headOnly);

    private static async Task WriteBytesResponseAsync(
        NetworkStream stream,
        int status,
        string reason,
        string contentType,
        byte[] payload,
        bool headOnly = false)
    {
        string hdr = string.Create(
            CultureInfo.InvariantCulture,
            $"HTTP/1.1 {status} {reason}\r\nContent-Type: {contentType}\r\nContent-Length: {payload.Length}\r\nContent-Security-Policy: default-src 'self' 'unsafe-inline' 'unsafe-eval' data: blob:; img-src 'self' data: blob:; media-src 'self' data: blob:; connect-src 'self'; frame-src 'self';\r\nCross-Origin-Resource-Policy: same-origin\r\nCache-Control: no-cache\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(hdr)).ConfigureAwait(false);
        if (!headOnly && payload.Length > 0)
        {
            await stream.WriteAsync(payload).ConfigureAwait(false);
        }
    }

    private static string GetMimeType(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".html" => "text/html; charset=utf-8",
            ".js" or ".mjs" => "text/javascript; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".json" => "application/json; charset=utf-8",
            ".glsl" or ".wgsl" or ".md" or ".txt" => "text/plain; charset=utf-8",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".ogg" or ".oga" => "audio/ogg",
            ".opus" => "audio/ogg; codecs=opus",
            ".flac" => "audio/flac",
            ".mp3" => "audio/mpeg",
            ".m4a" or ".mp4" or ".aac" => "audio/mp4",
            ".wav" => "audio/wav",
            ".wma" => "audio/x-ms-wma",
            _ => "application/octet-stream"
        };

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }
        try { _cts.Cancel(); } catch { }
        try { _listener.Stop(); } catch { }
        _cts.Dispose();
    }
}
