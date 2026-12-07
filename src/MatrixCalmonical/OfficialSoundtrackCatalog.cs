namespace MatrixCalmonical;

public sealed record OfficialSoundtrackEntry(
    string Id,
    string Title,
    string ReleaseAlbum,
    string SpotifyUri,
    string SpotifyWebUrl,
    string YouTubeMusicUrl,
    string YouTubeVideoUrl,
    string DefaultCc0StemId,
    string ProceduralVoiceId,
    IReadOnlyList<string> LocalMatchKeywords);

public sealed record Cc0StemEntry(
    string Id,
    string DisplayName,
    string RelativeBundleUrl,
    string Description);

public sealed record ResolvedModeMusic(
    string Preset,
    SaverBehaviorMode BehaviorMode,
    bool IsOverridden,
    OfficialSoundtrackEntry OfficialEntry,
    string EffectiveSpotifyUri,
    string EffectiveYouTubeMusicUrl,
    string EffectiveYouTubeUrl,
    Cc0StemEntry EffectiveCc0Stem,
    string EffectiveLocalPath);

public static class OfficialSoundtrackCatalog
{
    public static readonly IReadOnlyList<Cc0StemEntry> Cc0Stems =
    [
        new("lobby_breakbeat",      "1999 Lobby Big-Beat & Breakbeat (CC0)",         "audio/cc0_lobby_breakbeat.ogg",      "128 BPM syncopated breakbeat & E-Phrygian acid mainframe bass."),
        new("chateau_techno",       "Reloaded Driving Cyber-Techno (CC0)",           "audio/cc0_chateau_techno.ogg",       "135 BPM driving 16th-note techno pulse & brushed-metal FM arpeggio."),
        new("architect_orchestral", "Dark Symphonic Brass & Timpani Tension (CC0)",  "audio/cc0_architect_orchestral.ogg", "72 BPM polytonal brass swells, cluster strings & orchestral timpani."),
        new("animatrix_ambient",    "Animatrix Floating Cyber-Ambient (CC0)",        "audio/cc0_animatrix_ambient.ogg",    "80 BPM warm Lydian pads, crystalline glitch bells & sub-bass horizon."),
        new("detective_glitch",     "Watanabe Cyber-Noir Trip-Hop & Glitch (CC0)",   "audio/cc0_detective_glitch.ogg",     "90 BPM swung rimshot trip-hop, upright minor bass & telegraph relays.")
    ];

    // Live oEmbed-verified official Spotify and YouTube Music / WaterTower / Topic URIs (zero distributed copyrighted audio)
    public static readonly IReadOnlyList<OfficialSoundtrackEntry> Entries =
    [
        new(
            "matrix_1999_clubbed",
            "Rob Dougan — Clubbed to Death (Kurayamino Variation)",
            "The Matrix: Music From The Motion Picture (1999)",
            "spotify:track:5xdcu6GzK7PhjKbkj7iuDZ",
            "https://open.spotify.com/track/5xdcu6GzK7PhjKbkj7iuDZ",
            "https://music.youtube.com/watch?v=OwGuSPXPyX4",
            "https://www.youtube.com/watch?v=OwGuSPXPyX4",
            "lobby_breakbeat",
            "mainframe",
            ["clubbed to death", "kurayamino", "rob dougan", "the matrix 1999"]),

        new(
            "matrix_1999_spybreak_ost",
            "Propellerheads — Spybreak! & The Matrix (1999) OST Album",
            "Music From And Inspired By The Motion Picture The Matrix (1999)",
            "spotify:album:5BofYSCt13mhMt4WkIJr7O",
            "https://open.spotify.com/album/5BofYSCt13mhMt4WkIJr7O",
            "https://music.youtube.com/watch?v=VBCDiYFMD8s",
            "https://www.youtube.com/watch?v=VBCDiYFMD8s",
            "lobby_breakbeat",
            "mainframe",
            ["spybreak", "propellerheads", "rock is dead", "mindfields", "wake up"]),

        new(
            "reloaded_session_burly",
            "Linkin Park — Session / Juno Reactor & Don Davis — Burly Brawl",
            "The Matrix Reloaded: The Album (2003)",
            "spotify:track:7HvvaUdnIMLjeLr9b9OtYn",
            "https://open.spotify.com/track/7HvvaUdnIMLjeLr9b9OtYn",
            "https://music.youtube.com/watch?v=xJgrLGxlxAw",
            "https://www.youtube.com/watch?v=xJgrLGxlxAw",
            "lobby_breakbeat",
            "mainframe",
            ["session", "burly brawl", "linkin park", "matrix reloaded"]),

        new(
            "reloaded_mona_lisa",
            "Juno Reactor & Don Davis — Mona Lisa Overdrive",
            "The Matrix Reloaded: The Album (2003)",
            "spotify:track:6m7mgnkUOpQGzvaqdIeyye",
            "https://open.spotify.com/track/6m7mgnkUOpQGzvaqdIeyye",
            "https://music.youtube.com/watch?v=QQsf8wRiEoc",
            "https://www.youtube.com/watch?v=QQsf8wRiEoc",
            "chateau_techno",
            "volumetric",
            ["mona lisa overdrive", "highway", "freeway", "juno reactor", "reloaded"]),

        new(
            "revolutions_navras",
            "Juno Reactor vs. Don Davis — Navras & Revolutions OST",
            "The Matrix Revolutions: Music From The Motion Picture (2003)",
            "spotify:track:1Bjgk8W01w4wx2SMCldsYZ",
            "https://open.spotify.com/track/1Bjgk8W01w4wx2SMCldsYZ",
            "https://music.youtube.com/watch?v=0ydLf9qDPHY&list=OLAK5uy_lVTwhHbz1k1oGuJrm6QyNbhQtUbr4sGew",
            "https://www.youtube.com/watch?v=0ydLf9qDPHY&list=OLAK5uy_lVTwhHbz1k1oGuJrm6QyNbhQtUbr4sGew",
            "architect_orchestral",
            "mainframe",
            ["navras", "tetsujin", "logos", "revolutions"]),

        new(
            "resurrections_ost_album",
            "Johnny Klimek & Tom Tykwer — Opening & Full Resurrections OST",
            "The Matrix Resurrections (Original Motion Picture Soundtrack, 2021)",
            "spotify:album:6RjA1eIgIas30qqvsu0X9W",
            "https://open.spotify.com/album/6RjA1eIgIas30qqvsu0X9W",
            "https://music.youtube.com/watch?v=t_7St124GP8&list=PLgjDtL79oYmRgt9rNT1mRY6yhOtpTrNF0",
            "https://www.youtube.com/watch?v=t_7St124GP8&list=PLgjDtL79oYmRgt9rNT1mRY6yhOtpTrNF0",
            "architect_orchestral",
            "volumetric",
            ["resurrections", "opening", "klimek", "tykwer", "white rabbit"]),

        new(
            "animatrix_second_renaissance",
            "Overseer — Supermoves / Juno Reactor — Conga Fury",
            "The Animatrix: The Album (2003)",
            "spotify:track:7AsTQd5CqLTQoMJ35ex0XC",
            "https://open.spotify.com/track/7AsTQd5CqLTQoMJ35ex0XC",
            "https://music.youtube.com/watch?v=MwZmPJFNVbw",
            "https://www.youtube.com/watch?v=MwZmPJFNVbw",
            "architect_orchestral",
            "archive",
            ["supermoves", "overseer", "conga fury", "who am i", "peace orchestra", "second renaissance", "animatrix"]),

        new(
            "animatrix_beyond",
            "Juno Reactor — Masters of the Universe",
            "The Animatrix: The Album (2003)",
            "spotify:track:4izqtT6oRtE8B7w40Vtif8",
            "https://open.spotify.com/track/4izqtT6oRtE8B7w40Vtif8",
            "https://music.youtube.com/watch?v=HaxHKd381u4",
            "https://www.youtube.com/watch?v=HaxHKd381u4",
            "animatrix_ambient",
            "meditative",
            ["masters of the universe", "beyond", "under the gun", "ren 2", "photek", "animatrix"]),

        new(
            "animatrix_detective_noir",
            "Death in Vegas — Hands Around My Throat / Meat Beat Manifesto",
            "The Animatrix: The Album (2003)",
            "spotify:track:6FgY0tpl4Jv714uPuAokeZ",
            "https://open.spotify.com/track/6FgY0tpl4Jv714uPuAokeZ",
            "https://music.youtube.com/watch?v=LPwGwqc2jAc",
            "https://www.youtube.com/watch?v=LPwGwqc2jAc",
            "detective_glitch",
            "noir",
            ["hands around my throat", "death in vegas", "martenot waves", "detective", "she's unreal", "animatrix"]),

        new(
            "reloaded_chateau",
            "Rob Dougan — Chateau",
            "The Matrix Reloaded: The Album (2003)",
            "spotify:track:1viZxeZ8VGndv574m0f4QD",
            "https://open.spotify.com/track/1viZxeZ8VGndv574m0f4QD",
            "https://music.youtube.com/watch?v=KCNOe7s1lD0",
            "https://www.youtube.com/watch?v=KCNOe7s1lD0",
            "architect_orchestral",
            "storm",
            ["chateau", "nightmare", "merovingian", "unable to speak"]),

        new(
            "matrix_1999_don_davis_score",
            "Don Davis — The Matrix (Original Motion Picture Score)",
            "The Matrix: Original Motion Picture Score / 25th Anniversary Edition",
            "spotify:album:67y8bL7BCvqQny0nw0U5gv",
            "https://open.spotify.com/album/67y8bL7BCvqQny0nw0U5gv",
            "https://music.youtube.com/watch?v=g8wrFVJoeGc&list=OLAK5uy_lVTwhHbz1k1oGuJrm6QyNbhQtUbr4sGew",
            "https://www.youtube.com/watch?v=g8wrFVJoeGc&list=OLAK5uy_lVTwhHbz1k1oGuJrm6QyNbhQtUbr4sGew",
            "animatrix_ambient",
            "meditative",
            ["trinity infinity", "main title", "ontological shock", "don davis", "score"]),

        new(
            "resurrections_trinity_theme",
            "Johnny Klimek & Tom Tykwer — Neo and Trinity Theme (Exomorph Remix)",
            "The Matrix Resurrections (Original Motion Picture Soundtrack, 2021)",
            "spotify:track:0WXSegbPK3PiWeO9kq3vxj",
            "https://open.spotify.com/track/0WXSegbPK3PiWeO9kq3vxj",
            "https://music.youtube.com/watch?v=7pOTYrKVfmk&list=PLgjDtL79oYmRgt9rNT1mRY6yhOtpTrNF0",
            "https://www.youtube.com/watch?v=7pOTYrKVfmk&list=PLgjDtL79oYmRgt9rNT1mRY6yhOtpTrNF0",
            "chateau_techno",
            "volumetric",
            ["neo and trinity", "meeting trinity", "exomorph", "trinity"]),

        new(
            "resurrections_morpheus_dojo",
            "Johnny Klimek & Tom Tykwer — The Dojo",
            "The Matrix Resurrections (Original Motion Picture Soundtrack, 2021)",
            "spotify:track:7g5b7Am6SLhHdK4tXppObw",
            "https://open.spotify.com/track/7g5b7Am6SLhHdK4tXppObw",
            "https://music.youtube.com/watch?v=LYNJwYgx4GA&list=PLgjDtL79oYmRgt9rNT1mRY6yhOtpTrNF0",
            "https://www.youtube.com/watch?v=LYNJwYgx4GA&list=PLgjDtL79oYmRgt9rNT1mRY6yhOtpTrNF0",
            "chateau_techno",
            "volumetric",
            ["the dojo", "morpheus", "my dream ended here"]),

        new(
            "resurrections_bugs_simulatte",
            "Johnny Klimek & Tom Tykwer — Simulatte Brawl",
            "The Matrix Resurrections (Original Motion Picture Soundtrack, 2021)",
            "spotify:track:32nDHxnxvxYL7uoct50WaO",
            "https://open.spotify.com/track/32nDHxnxvxYL7uoct50WaO",
            "https://music.youtube.com/watch?v=t_7St124GP8&list=PLgjDtL79oYmRgt9rNT1mRY6yhOtpTrNF0",
            "https://www.youtube.com/watch?v=t_7St124GP8&list=PLgjDtL79oYmRgt9rNT1mRY6yhOtpTrNF0",
            "chateau_techno",
            "volumetric",
            ["simulatte", "it's in my mind", "bugs", "infiltration"]),

        new(
            "reloaded_furious_angels",
            "Rob Dougan — Furious Angels (Instrumental)",
            "The Matrix Reloaded: The Album (2003)",
            "spotify:track:4q3sIShrRD8QlXcbDM5Qx4",
            "https://open.spotify.com/track/4q3sIShrRD8QlXcbDM5Qx4",
            "https://music.youtube.com/watch?v=VHMDeNyxFBg&list=OLAK5uy_l-UicwthdVU3XAykqEHvNcHRzLwHzp-kU",
            "https://www.youtube.com/watch?v=VHMDeNyxFBg&list=OLAK5uy_l-UicwthdVU3XAykqEHvNcHRzLwHzp-kU",
            "chateau_techno",
            "mainframe",
            ["furious angels", "palimpsest", "rob dougan"]),

        new(
            "revolutions_neodammerung",
            "Don Davis — Neodämmerung",
            "The Matrix Revolutions: Music From The Motion Picture (2003)",
            "spotify:track:2CVEOhlCKnvj9W8JaOIHee",
            "https://open.spotify.com/track/2CVEOhlCKnvj9W8JaOIHee",
            "https://music.youtube.com/watch?v=g8wrFVJoeGc&list=OLAK5uy_lVTwhHbz1k1oGuJrm6QyNbhQtUbr4sGew",
            "https://www.youtube.com/watch?v=g8wrFVJoeGc&list=OLAK5uy_lVTwhHbz1k1oGuJrm6QyNbhQtUbr4sGew",
            "animatrix_ambient",
            "meditative",
            ["neodammerung", "neodämmerung", "spirit of the universe", "twilight"]),

        new(
            "matrix_1999_prime_audio_soup",
            "Meat Beat Manifesto — Prime Audio Soup (1999 Construct)",
            "The Matrix: Music From The Motion Picture (1999)",
            "spotify:track:3p40LXDOrM1xuLqrufIxPG",
            "https://open.spotify.com/track/3p40LXDOrM1xuLqrufIxPG",
            "https://music.youtube.com/watch?v=7xI8mCKLiRM",
            "https://www.youtube.com/watch?v=7xI8mCKLiRM",
            "lobby_breakbeat",
            "meditative",
            ["prime audio soup", "meat beat manifesto", "construct", "neomatrixology"])
    ];

    public static OfficialSoundtrackEntry GetDefaultEntryForPreset(string preset, SaverBehaviorMode behaviorMode)
    {
        string key = (preset ?? "operator").Trim().ToLowerInvariant();
        string targetId = key switch
        {
            "operator" => behaviorMode == SaverBehaviorMode.Canonical
                ? "matrix_1999_spybreak_ost"
                : "matrix_1999_clubbed",
            "classic" => "reloaded_session_burly",
            "3d" => "reloaded_mona_lisa",
            "megacity" => "revolutions_navras",
            "resurrections" => "resurrections_ost_album",
            "second_renaissance" => "animatrix_second_renaissance",
            "beyond" => "animatrix_beyond",
            "detective_noir" => "animatrix_detective_noir",
            "nightmare" => "reloaded_chateau",
            "paradise" => "matrix_1999_don_davis_score",
            "trinity" => "resurrections_trinity_theme",
            "morpheus" => "resurrections_morpheus_dojo",
            "bugs" => "resurrections_bugs_simulatte",
            "palimpsest" => "reloaded_furious_angels",
            "twilight" => "revolutions_neodammerung",
            "neomatrixology" => "matrix_1999_prime_audio_soup",
            _ => "matrix_1999_clubbed"
        };

        return Entries.First(e => string.Equals(e.Id, targetId, StringComparison.OrdinalIgnoreCase));
    }

    public static ResolvedModeMusic ResolveForMode(SaverConfig cfg, string? presetOverride = null)
    {
        string preset = string.IsNullOrWhiteSpace(presetOverride) ? cfg.Preset : presetOverride.Trim().ToLowerInvariant();
        var defaultEntry = GetDefaultEntryForPreset(preset, cfg.BehaviorMode);

        PresetMusicOverride? ov = cfg.LockGlobalMusicSelection
            ? cfg.GlobalMusicOverride
            : (cfg.PresetMusicOverrides.TryGetValue(preset, out var perMode) ? perMode : null);

        bool isOverridden = ov is not null && !ov.IsDefaultAuto;
        OfficialSoundtrackEntry chosenEntry = defaultEntry;
        if (ov is not null &&
            !string.IsNullOrWhiteSpace(ov.CatalogEntryId) &&
            !string.Equals(ov.CatalogEntryId, "auto", StringComparison.OrdinalIgnoreCase))
        {
            chosenEntry = Entries.FirstOrDefault(e => string.Equals(e.Id, ov.CatalogEntryId, StringComparison.OrdinalIgnoreCase))
                ?? defaultEntry;
        }

        string effSpotify = chosenEntry.SpotifyUri;
        if (ov is not null && !string.IsNullOrWhiteSpace(ov.CustomSpotifyUri) && IsAllowedSpotifyUri(ov.CustomSpotifyUri))
        {
            effSpotify = NormalizeSpotifyDesktopUri(ov.CustomSpotifyUri);
        }

        string effYtm = chosenEntry.YouTubeMusicUrl;
        string effYt = chosenEntry.YouTubeVideoUrl;
        if (ov is not null && !string.IsNullOrWhiteSpace(ov.CustomYouTubeUrl) && IsAllowedYouTubeUrl(ov.CustomYouTubeUrl))
        {
            string cleanYt = ov.CustomYouTubeUrl.Trim();
            effYtm = ConvertToYouTubeHost(cleanYt, useMusicSubdomain: true);
            effYt = ConvertToYouTubeHost(cleanYt, useMusicSubdomain: false);
        }

        string stemId = (ov is not null &&
                         !string.IsNullOrWhiteSpace(ov.Cc0StemId) &&
                         !string.Equals(ov.Cc0StemId, "auto", StringComparison.OrdinalIgnoreCase))
            ? ov.Cc0StemId
            : chosenEntry.DefaultCc0StemId;
        var effStem = Cc0Stems.FirstOrDefault(s => string.Equals(s.Id, stemId, StringComparison.OrdinalIgnoreCase))
            ?? Cc0Stems[0];

        string effLocal = (ov is not null && !string.IsNullOrWhiteSpace(ov.LocalPathOverride))
            ? ov.LocalPathOverride.Trim()
            : (cfg.LocalAudioPath ?? "").Trim();

        return new ResolvedModeMusic(
            preset,
            cfg.BehaviorMode,
            isOverridden,
            chosenEntry,
            effSpotify,
            effYtm,
            effYt,
            effStem,
            effLocal);
    }

    public static bool IsAllowedMusicUri(string? raw) =>
        IsAllowedSpotifyUri(raw) || IsAllowedYouTubeUrl(raw);

    public static bool IsAllowedSpotifyUri(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string s = raw.Trim();
        if (s.StartsWith("spotify:", StringComparison.OrdinalIgnoreCase))
        {
            string[] parts = s.Split(':', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 3 &&
                parts[1].ToLowerInvariant() is "album" or "track" or "playlist" &&
                parts[2].All(c => char.IsLetterOrDigit(c) || c is '_' or '-'))
            {
                return true;
            }
            return false;
        }

        if (!Uri.TryCreate(s, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return string.Equals(uri.Host, "open.spotify.com", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsAllowedYouTubeUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) ||
            !Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string host = uri.Host.ToLowerInvariant();
        return host is "music.youtube.com" or "www.youtube.com" or "youtube.com" or "youtu.be";
    }

    public static string NormalizeSpotifyDesktopUri(string raw)
    {
        string s = raw.Trim();
        if (s.StartsWith("spotify:", StringComparison.OrdinalIgnoreCase))
        {
            return s;
        }

        if (Uri.TryCreate(s, UriKind.Absolute, out var uri) &&
            string.Equals(uri.Host, "open.spotify.com", StringComparison.OrdinalIgnoreCase))
        {
            string[] segs = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i + 1 < segs.Length; i++)
            {
                string kind = segs[i].ToLowerInvariant();
                if (kind is "album" or "track" or "playlist" &&
                    segs[i + 1].All(c => char.IsLetterOrDigit(c) || c is '_' or '-'))
                {
                    return $"spotify:{kind}:{segs[i + 1]}";
                }
            }
        }
        return s;
    }

    public static string ConvertToYouTubeHost(string url, bool useMusicSubdomain)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return url.Trim();
        }

        if (string.Equals(uri.Host, "youtu.be", StringComparison.OrdinalIgnoreCase))
        {
            string vid = uri.AbsolutePath.Trim('/');
            if (!string.IsNullOrEmpty(vid))
            {
                string targetHost = useMusicSubdomain ? "music.youtube.com" : "www.youtube.com";
                return $"https://{targetHost}/watch?v={vid}";
            }
        }

        var builder = new UriBuilder(uri)
        {
            Scheme = Uri.UriSchemeHttps,
            Host = useMusicSubdomain ? "music.youtube.com" : "www.youtube.com",
            Port = -1
        };
        return builder.Uri.AbsoluteUri;
    }

    public static IReadOnlyList<string> OrderLocalTracksForPreset(
        IEnumerable<string> candidateFilePaths,
        OfficialSoundtrackEntry entry,
        bool shuffleRemainder = true,
        int? deterministicSeed = null)
    {
        var files = candidateFilePaths
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (files.Count <= 1)
        {
            return files;
        }

        static string NormalizeMatchTokens(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return "";
            }
            var sb = new System.Text.StringBuilder(raw.Length);
            bool prevSpace = true;
            foreach (char ch in raw)
            {
                if (char.IsLetterOrDigit(ch) || ch == '\'')
                {
                    sb.Append(char.ToLowerInvariant(ch));
                    prevSpace = false;
                }
                else if (!prevSpace)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
            }
            return sb.ToString().Trim();
        }

        var scored = files.Select(path =>
        {
            string hay = NormalizeMatchTokens(
                $"{System.IO.Path.GetFileNameWithoutExtension(path)} {System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(path) ?? "")}");
            int score = 0;
            for (int i = 0; i < entry.LocalMatchKeywords.Count; i++)
            {
                string kw = NormalizeMatchTokens(entry.LocalMatchKeywords[i]);
                if (!string.IsNullOrEmpty(kw) && hay.Contains(kw, StringComparison.Ordinal))
                {
                    score += (entry.LocalMatchKeywords.Count - i) * 10;
                }
            }
            return (Path: path, Score: score);
        }).ToList();

        var matched = scored
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Path, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Path)
            .ToList();

        var unmatched = scored
            .Where(x => x.Score == 0)
            .Select(x => x.Path)
            .ToList();

        if (shuffleRemainder && unmatched.Count > 1)
        {
            var rng = deterministicSeed.HasValue ? new Random(deterministicSeed.Value) : Random.Shared;
            for (int i = unmatched.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (unmatched[i], unmatched[j]) = (unmatched[j], unmatched[i]);
            }
        }

        matched.AddRange(unmatched);
        return matched;
    }
}
