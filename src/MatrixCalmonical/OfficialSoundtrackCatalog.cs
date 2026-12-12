using System.IO;
using System.Text;

namespace MatrixCalmonical;

public sealed record OfficialSoundtrackEntry(
    string Id,
    string Title,
    string ReleaseAlbum,
    string DefaultCc0StemId,
    string ProceduralVoiceId,
    IReadOnlyList<string> TitleKeywords,
    IReadOnlyList<string> AlbumKeywords,
    IReadOnlyList<string> ArtistComposerKeywords,
    IReadOnlyList<string> FallbackGenreKeywords);

public sealed record Cc0StemEntry(
    string Id,
    string DisplayName,
    string RelativeBundleUrl,
    string Description);

public sealed record ResolvedModeMusic(
    string Preset,
    SaverBehaviorMode BehaviorMode,
    bool IsOverridden,
    LocalModeFilterKind EffectiveFilterKind,
    string EffectiveFilterValue,
    OfficialSoundtrackEntry OfficialEntry,
    Cc0StemEntry EffectiveCc0Stem,
    string EffectiveLocalPath);

public sealed record ResolvedLocalPlaylist(
    ResolvedModeMusic ModeMusic,
    IReadOnlyList<IndexedAudioTrack> OrderedTracks,
    int DirectSoundtrackMatches,
    string MatchSummary);

/// <summary>
/// 100% offline, zero-network local metadata matching catalog pairing each of the 16 Matrix &amp; Animatrix visual presets
/// with its canonical soundtrack cue (Title / Album / Artist / Composer / Mood Genre) and bundled CC0 1.0 stem.
/// </summary>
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

    public static readonly IReadOnlyList<OfficialSoundtrackEntry> Entries =
    [
        new(
            "matrix_1999_clubbed",
            "Rob Dougan — Clubbed to Death (Kurayamino Variation)",
            "The Matrix: Music From The Motion Picture (1999)",
            "lobby_breakbeat",
            "mainframe",
            ["clubbed to death", "kurayamino"],
            ["the matrix", "music from the motion picture"],
            ["rob dougan"],
            ["trip-hop", "big beat", "breakbeat", "electronic", "soundtrack"]),

        new(
            "matrix_1999_spybreak_ost",
            "Propellerheads — Spybreak! & The Matrix (1999) OST",
            "The Matrix: Music From The Motion Picture (1999)",
            "lobby_breakbeat",
            "mainframe",
            ["spybreak", "mindfields", "dragula", "ultrasonic sound", "leave you far behind", "wake up"],
            ["the matrix", "music from the motion picture"],
            ["propellerheads", "the prodigy", "lunatic calm", "hive", "rob zombie"],
            ["big beat", "breakbeat", "industrial", "electronic", "soundtrack"]),

        new(
            "reloaded_session_burly",
            "Linkin Park — Session / Juno Reactor & Don Davis — Burly Brawl",
            "The Matrix Reloaded: The Album (2003)",
            "lobby_breakbeat",
            "mainframe",
            ["session", "burly brawl", "zion", "dread rock"],
            ["matrix reloaded"],
            ["linkin park", "juno reactor", "don davis", "fluke", "oakenfold"],
            ["breakbeat", "electronic", "industrial", "soundtrack"]),

        new(
            "reloaded_mona_lisa",
            "Juno Reactor & Don Davis — Mona Lisa Overdrive",
            "The Matrix Reloaded: The Album (2003)",
            "chateau_techno",
            "volumetric",
            ["mona lisa overdrive", "komit", "teahouse"],
            ["matrix reloaded"],
            ["juno reactor", "don davis"],
            ["techno", "trance", "electronic", "soundtrack"]),

        new(
            "revolutions_navras",
            "Juno Reactor vs. Don Davis — Navras & Tetsujin",
            "The Matrix Revolutions: Music From The Motion Picture (2003)",
            "architect_orchestral",
            "mainframe",
            ["navras", "tetsujin", "the trainman cometh", "in my head"],
            ["matrix revolutions"],
            ["juno reactor", "don davis", "pale 3"],
            ["orchestral", "soundtrack", "score", "classical", "electronic"]),

        new(
            "resurrections_ost_album",
            "Johnny Klimek & Tom Tykwer — Opening (The Matrix Resurrections)",
            "The Matrix Resurrections (Original Motion Picture Soundtrack, 2021)",
            "architect_orchestral",
            "volumetric",
            ["opening", "two and the same", "white rabbit"],
            ["matrix resurrections"],
            ["johnny klimek", "tom tykwer", "klimek", "tykwer"],
            ["electronic", "soundtrack", "score", "ambient"]),

        new(
            "animatrix_second_renaissance",
            "Overseer — Supermoves / Juno Reactor — Conga Fury",
            "The Animatrix: The Album (2003)",
            "architect_orchestral",
            "archive",
            ["supermoves", "conga fury", "who am i", "big wednesday"],
            ["animatrix"],
            ["overseer", "peace orchestra", "juno reactor", "freeland"],
            ["big beat", "downtempo", "electronic", "soundtrack"]),

        new(
            "animatrix_beyond",
            "Juno Reactor — Masters of the Universe / Photek — Ren 2",
            "The Animatrix: The Album (2003)",
            "animatrix_ambient",
            "meditative",
            ["masters of the universe", "ren 2", "under the gun"],
            ["animatrix"],
            ["juno reactor", "photek", "supreme beings of leisure", "tech itch"],
            ["ambient", "idm", "drum and bass", "electronic", "downtempo"]),

        new(
            "animatrix_detective_noir",
            "Death in Vegas — Hands Around My Throat / Meat Beat Manifesto",
            "The Animatrix: The Album (2003)",
            "detective_glitch",
            "noir",
            ["hands around my throat", "martenot waves", "karma hunter"],
            ["animatrix"],
            ["death in vegas", "meat beat manifesto"],
            ["trip-hop", "acid jazz", "downtempo", "jazz", "darkwave"]),

        new(
            "reloaded_chateau",
            "Rob Dougan — Chateau",
            "The Matrix Reloaded: The Album (2003)",
            "architect_orchestral",
            "storm",
            ["chateau", "merovingian"],
            ["matrix reloaded"],
            ["rob dougan", "don davis"],
            ["orchestral", "gothic", "breakbeat", "soundtrack"]),

        new(
            "matrix_1999_don_davis_score",
            "Don Davis — Trinity Infinity & Original 1999 Orchestral Score",
            "The Matrix: Original Motion Picture Score (1999)",
            "animatrix_ambient",
            "meditative",
            ["trinity infinity", "unable to speak", "ontological shock", "anything is possible", "main title"],
            ["original motion picture score", "the matrix"],
            ["don davis"],
            ["score", "orchestral", "classical", "soundtrack", "ambient"]),

        new(
            "resurrections_trinity_theme",
            "Johnny Klimek & Tom Tykwer — Neo and Trinity Theme",
            "The Matrix Resurrections (Original Motion Picture Soundtrack, 2021)",
            "chateau_techno",
            "volumetric",
            ["neo and trinity", "meeting trinity", "exomorph", "sunrise"],
            ["matrix resurrections"],
            ["johnny klimek", "tom tykwer", "exomorph"],
            ["techno", "electronic", "ambient", "soundtrack"]),

        new(
            "resurrections_morpheus_dojo",
            "Johnny Klimek & Tom Tykwer — The Dojo",
            "The Matrix Resurrections (Original Motion Picture Soundtrack, 2021)",
            "chateau_techno",
            "volumetric",
            ["the dojo", "my dream ended here", "it's in my mind"],
            ["matrix resurrections"],
            ["johnny klimek", "tom tykwer", "marcel dettmann"],
            ["techno", "industrial", "electronic", "soundtrack"]),

        new(
            "resurrections_bugs_simulatte",
            "Johnny Klimek & Tom Tykwer — Simulatte Brawl",
            "The Matrix Resurrections (Original Motion Picture Soundtrack, 2021)",
            "chateau_techno",
            "volumetric",
            ["simulatte", "infiltration", "flow", "bullet time"],
            ["matrix resurrections"],
            ["johnny klimek", "tom tykwer", "gudrun gut"],
            ["techno", "breakbeat", "electronic", "soundtrack"]),

        new(
            "reloaded_furious_angels",
            "Rob Dougan — Furious Angels (Instrumental)",
            "The Matrix Reloaded: The Album (2003)",
            "chateau_techno",
            "mainframe",
            ["furious angels"],
            ["matrix reloaded", "furious angels"],
            ["rob dougan"],
            ["breakbeat", "orchestral", "trip-hop", "soundtrack"]),

        new(
            "revolutions_neodammerung",
            "Don Davis — Neodämmerung",
            "The Matrix Revolutions: Music From The Motion Picture (2003)",
            "animatrix_ambient",
            "meditative",
            ["neodammerung", "neodämmerung", "spirit of the universe", "why, mr. anderson"],
            ["matrix revolutions"],
            ["don davis"],
            ["choral", "classical", "orchestral", "ambient", "score"]),

        new(
            "matrix_1999_prime_audio_soup",
            "Meat Beat Manifesto — Prime Audio Soup (1999 Construct)",
            "The Matrix: Music From The Motion Picture (1999)",
            "lobby_breakbeat",
            "meditative",
            ["prime audio soup", "begin again"],
            ["the matrix", "actual sounds + voices"],
            ["meat beat manifesto"],
            ["dub", "trip-hop", "idm", "downtempo", "electronic"])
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
        var filterKind = ov?.FilterKind ?? LocalModeFilterKind.AutoSoundtrackMatch;
        string filterValue = (ov?.FilterValue ?? "").Trim();

        OfficialSoundtrackEntry chosenEntry = defaultEntry;
        if (ov is not null &&
            !string.IsNullOrWhiteSpace(ov.CatalogEntryId) &&
            !string.Equals(ov.CatalogEntryId, "auto", StringComparison.OrdinalIgnoreCase))
        {
            chosenEntry = Entries.FirstOrDefault(e => string.Equals(e.Id, ov.CatalogEntryId, StringComparison.OrdinalIgnoreCase))
                ?? defaultEntry;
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
        if (filterKind == LocalModeFilterKind.PlaylistOrPath && !string.IsNullOrWhiteSpace(filterValue))
        {
            effLocal = filterValue;
        }

        return new ResolvedModeMusic(
            Preset: preset,
            BehaviorMode: cfg.BehaviorMode,
            IsOverridden: isOverridden,
            EffectiveFilterKind: filterKind,
            EffectiveFilterValue: filterValue,
            OfficialEntry: chosenEntry,
            EffectiveCc0Stem: effStem,
            EffectiveLocalPath: effLocal);
    }

    /// <summary>
    /// Resolves and ranks indexed local tracks for the active mode using embedded tag metadata (Title, Album, Artist,
    /// AlbumArtist, Composer, Genre) and user per-mode Album/Artist/Genre/Playlist overrides.
    /// </summary>
    public static ResolvedLocalPlaylist ResolveLocalPlaylistForMode(
        SaverConfig cfg,
        LibraryIndexSnapshot? preloadedLibrary = null,
        string? presetOverride = null,
        int? deterministicSeed = null)
    {
        var resolved = ResolveForMode(cfg, presetOverride);

        // If mode has a dedicated PlaylistOrPath override pointing to a different folder, file, or .m3u8 playlist, scan it directly
        LibraryIndexSnapshot snapshot;
        if (resolved.EffectiveFilterKind == LocalModeFilterKind.PlaylistOrPath &&
            !string.IsNullOrWhiteSpace(resolved.EffectiveLocalPath))
        {
            snapshot = LocalMusicLibraryIndexer.ScanLibrary(resolved.EffectiveLocalPath);
        }
        else if (preloadedLibrary is not null &&
                 string.Equals(preloadedLibrary.RootPath, (cfg.LocalAudioPath ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
        {
            snapshot = preloadedLibrary;
        }
        else
        {
            snapshot = LocalMusicLibraryIndexer.ScanLibrary(resolved.EffectiveLocalPath);
        }

        if (snapshot.Tracks.Count == 0)
        {
            return new ResolvedLocalPlaylist(resolved, [], 0, "No local tracks indexed");
        }

        List<IndexedAudioTrack> selected;
        switch (resolved.EffectiveFilterKind)
        {
            case LocalModeFilterKind.Album when !string.IsNullOrEmpty(resolved.EffectiveFilterValue):
                selected = snapshot.Tracks
                    .Where(t => string.Equals(t.Album.Trim(), resolved.EffectiveFilterValue, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (selected.Count > 0)
                {
                    var orderedAlbum = cfg.ShuffleLocalAudio ? ShuffleList(selected, deterministicSeed) : selected;
                    return new ResolvedLocalPlaylist(resolved, orderedAlbum, selected.Count, $"Album: {resolved.EffectiveFilterValue} ({selected.Count} tracks)");
                }
                break;

            case LocalModeFilterKind.Artist when !string.IsNullOrEmpty(resolved.EffectiveFilterValue):
                selected = snapshot.Tracks
                    .Where(t =>
                        string.Equals(t.Artist.Trim(), resolved.EffectiveFilterValue, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(t.AlbumArtist.Trim(), resolved.EffectiveFilterValue, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(t.Composer.Trim(), resolved.EffectiveFilterValue, StringComparison.OrdinalIgnoreCase) ||
                        ContainsNormalized(t.Artist, resolved.EffectiveFilterValue) ||
                        ContainsNormalized(t.Composer, resolved.EffectiveFilterValue))
                    .ToList();
                if (selected.Count > 0)
                {
                    var orderedArtist = cfg.ShuffleLocalAudio ? ShuffleList(selected, deterministicSeed) : selected;
                    return new ResolvedLocalPlaylist(resolved, orderedArtist, selected.Count, $"Artist: {resolved.EffectiveFilterValue} ({selected.Count} tracks)");
                }
                break;

            case LocalModeFilterKind.Genre when !string.IsNullOrEmpty(resolved.EffectiveFilterValue):
                selected = snapshot.Tracks
                    .Where(t => string.Equals(t.Genre.Trim(), resolved.EffectiveFilterValue, StringComparison.OrdinalIgnoreCase) ||
                                ContainsNormalized(t.Genre, resolved.EffectiveFilterValue))
                    .ToList();
                if (selected.Count > 0)
                {
                    var orderedGenre = cfg.ShuffleLocalAudio ? ShuffleList(selected, deterministicSeed) : selected;
                    return new ResolvedLocalPlaylist(resolved, orderedGenre, selected.Count, $"Genre: {resolved.EffectiveFilterValue} ({selected.Count} tracks)");
                }
                break;

            case LocalModeFilterKind.PlaylistOrPath:
                var orderedPath = cfg.ShuffleLocalAudio ? ShuffleList(snapshot.Tracks.ToList(), deterministicSeed) : snapshot.Tracks;
                return new ResolvedLocalPlaylist(resolved, orderedPath, snapshot.Tracks.Count, $"Custom Path/Playlist ({snapshot.Tracks.Count} tracks)");

            case LocalModeFilterKind.AllLibraryTracks:
                var allTracks = cfg.ShuffleLocalAudio ? ShuffleList(snapshot.Tracks.ToList(), deterministicSeed) : snapshot.Tracks;
                return new ResolvedLocalPlaylist(resolved, allTracks, 0, $"Full Library ({snapshot.Tracks.Count} tracks)");
        }

        // Default AutoSoundtrackMatch: multi-field tag scoring (Title > Album > Artist/Composer > Genre > Filename)
        var scored = snapshot.Tracks
            .Select(t => (Track: t, Score: ScoreTrackForEntry(t, resolved.OfficialEntry)))
            .ToList();

        var directSoundtrack = scored
            .Where(x => x.Score >= 80)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Track.DiscNumber <= 0 ? 1 : x.Track.DiscNumber)
            .ThenBy(x => x.Track.TrackNumber <= 0 ? int.MaxValue : x.Track.TrackNumber)
            .ThenBy(x => x.Track.Title, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Track)
            .ToList();

        var moodMatched = scored
            .Where(x => x.Score is > 0 and < 80)
            .OrderByDescending(x => x.Score)
            .Select(x => x.Track)
            .ToList();

        var remainder = scored
            .Where(x => x.Score == 0)
            .Select(x => x.Track)
            .ToList();

        if (cfg.ShuffleLocalAudio)
        {
            moodMatched = ShuffleList(moodMatched, deterministicSeed);
            remainder = ShuffleList(remainder, deterministicSeed);
        }

        var combined = new List<IndexedAudioTrack>(snapshot.Tracks.Count);
        combined.AddRange(directSoundtrack);
        combined.AddRange(moodMatched);
        combined.AddRange(remainder);

        string summary = directSoundtrack.Count > 0
            ? $"{directSoundtrack.Count} matched soundtrack track(s) prioritized (of {snapshot.Tracks.Count})"
            : moodMatched.Count > 0
                ? $"{moodMatched.Count} mood/genre-matched track(s) prioritized (of {snapshot.Tracks.Count})"
                : $"All {snapshot.Tracks.Count} library track(s)";

        return new ResolvedLocalPlaylist(resolved, combined, directSoundtrack.Count, summary);
    }

    public static int CountMatrixUniverseTracks(IEnumerable<IndexedAudioTrack> tracks)
    {
        int count = 0;
        foreach (var t in tracks)
        {
            foreach (var entry in Entries)
            {
                if (ScoreTrackForEntry(t, entry) >= 80)
                {
                    count++;
                    break;
                }
            }
        }
        return count;
    }

    public static int ScoreTrackForEntry(IndexedAudioTrack track, OfficialSoundtrackEntry entry)
    {
        string normTitle = NormalizeTokens(track.Title);
        string normAlbum = NormalizeTokens(track.Album);
        string normPeople = NormalizeTokens($"{track.Artist} {track.AlbumArtist} {track.Composer}");
        string normGenre = NormalizeTokens(track.Genre);
        string normPath = NormalizeTokens($"{Path.GetFileNameWithoutExtension(track.FilePath)} {Path.GetFileName(Path.GetDirectoryName(track.FilePath) ?? "")}");

        int score = 0;

        // 1. Exact/phrase Title tag match (+140..+110 pts)
        for (int i = 0; i < entry.TitleKeywords.Count; i++)
        {
            string kw = NormalizeTokens(entry.TitleKeywords[i]);
            if (string.IsNullOrEmpty(kw)) continue;
            if (normTitle.Contains(kw, StringComparison.Ordinal))
            {
                score += 140 - Math.Min(30, i * 6);
            }
            else if (normPath.Contains(kw, StringComparison.Ordinal))
            {
                score += 95 - Math.Min(20, i * 4);
            }
        }

        // 2. Album tag match (+90 pts)
        for (int i = 0; i < entry.AlbumKeywords.Count; i++)
        {
            string kw = NormalizeTokens(entry.AlbumKeywords[i]);
            if (string.IsNullOrEmpty(kw)) continue;
            if (normAlbum.Contains(kw, StringComparison.Ordinal))
            {
                score += 90;
                break;
            }
            if (normPath.Contains(kw, StringComparison.Ordinal))
            {
                score += 55;
                break;
            }
        }

        // 3. Artist / AlbumArtist / Composer tag match (+60 pts; +85 if paired with Album/Title or Matrix composer)
        for (int i = 0; i < entry.ArtistComposerKeywords.Count; i++)
        {
            string kw = NormalizeTokens(entry.ArtistComposerKeywords[i]);
            if (string.IsNullOrEmpty(kw)) continue;
            if (normPeople.Contains(kw, StringComparison.Ordinal))
            {
                score += (kw is "don davis" or "juno reactor" or "rob dougan" or "johnny klimek") ? 85 : 60;
                break;
            }
            if (normPath.Contains(kw, StringComparison.Ordinal))
            {
                score += 45;
                break;
            }
        }

        // 4. Mood / Genre tag fallback (+20 pts so non-Matrix libraries still match mode energy!)
        for (int i = 0; i < entry.FallbackGenreKeywords.Count; i++)
        {
            string kw = NormalizeTokens(entry.FallbackGenreKeywords[i]);
            if (!string.IsNullOrEmpty(kw) && normGenre.Contains(kw, StringComparison.Ordinal))
            {
                score += 20;
                break;
            }
        }

        return score;
    }

    private static bool ContainsNormalized(string haystack, string needle)
    {
        string h = NormalizeTokens(haystack);
        string n = NormalizeTokens(needle);
        return !string.IsNullOrEmpty(n) && h.Contains(n, StringComparison.Ordinal);
    }

    internal static string NormalizeTokens(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "";
        }

        var sb = new StringBuilder(raw.Length);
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

    private static List<IndexedAudioTrack> ShuffleList(List<IndexedAudioTrack> source, int? seed)
    {
        if (source.Count <= 1)
        {
            return source;
        }
        var copy = new List<IndexedAudioTrack>(source);
        var rng = seed.HasValue ? new Random(seed.Value) : Random.Shared;
        for (int i = copy.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (copy[i], copy[j]) = (copy[j], copy[i]);
        }
        return copy;
    }
}
