using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace MatrixCalmonical;

public sealed record IndexedAudioTrack(
    string FilePath,
    long FileLength,
    long LastWriteUtcTicks,
    string Title,
    string Artist,
    string AlbumArtist,
    string Album,
    string Composer,
    string Genre,
    int Year,
    int TrackNumber,
    int DiscNumber,
    double DurationSeconds,
    bool HasEmbeddedTags)
{
    public string EffectiveArtist =>
        !string.IsNullOrWhiteSpace(Artist) ? Artist
        : !string.IsNullOrWhiteSpace(AlbumArtist) ? AlbumArtist
        : !string.IsNullOrWhiteSpace(Composer) ? Composer
        : "";

    public string FormatNowPlayingHud()
    {
        string title = string.IsNullOrWhiteSpace(Title) ? Path.GetFileNameWithoutExtension(FilePath) : Title.Trim();
        string artist = EffectiveArtist.Trim();
        string album = (Album ?? "").Trim();

        var sb = new StringBuilder("> LOCAL // ");
        if (!string.IsNullOrEmpty(artist))
        {
            sb.Append(artist).Append(" — ");
        }
        sb.Append(title);
        if (!string.IsNullOrEmpty(album))
        {
            sb.Append(" [").Append(album).Append(']');
        }
        return sb.ToString();
    }
}

public sealed record LibraryFacetItem(string Value, string DisplayLabel, int TrackCount);

public sealed record LibraryIndexSnapshot(
    string RootPath,
    IReadOnlyList<IndexedAudioTrack> Tracks,
    IReadOnlyList<string> PlaylistFiles,
    IReadOnlyList<LibraryFacetItem> Albums,
    IReadOnlyList<LibraryFacetItem> Artists,
    IReadOnlyList<LibraryFacetItem> Genres,
    int CacheHits,
    int ParsedHeaders,
    long ScanElapsedMs)
{
    public static readonly LibraryIndexSnapshot Empty = new(
        RootPath: "",
        Tracks: [],
        PlaylistFiles: [],
        Albums: [],
        Artists: [],
        Genres: [],
        CacheHits: 0,
        ParsedHeaders: 0,
        ScanElapsedMs: 0);
}

/// <summary>
/// High-throughput, zero-daemon, header-only audio metadata indexer with persistent fingerprint caching
/// (%LOCALAPPDATA%\MatrixCalmonical\music-index-v1.json). Reads only tag header blocks (skipping cover-art blobs
/// and compressed PCM payloads via Seek) across FLAC, MP3 (ID3v2.2/2.3/2.4 + ID3v1), M4A/MP4/ALAC/AAC (ISO ilst),
/// OGG/Opus (Vorbis Comments), WAV (RIFF INFO + ID3), WMA (ASF Content/Extended descriptors), and M3U/M3U8 playlists.
/// </summary>
public static class LocalMusicLibraryIndexer
{
    public static readonly IReadOnlySet<string> SupportedAudioExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".flac", ".mp3", ".m4a", ".mp4", ".aac", ".ogg", ".opus", ".wav", ".wma"
    };

    public static readonly IReadOnlySet<string> SupportedPlaylistExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".m3u", ".m3u8"
    };

    private static readonly string[] Id3v1Genres =
    [
        "Blues", "Classic Rock", "Country", "Dance", "Disco", "Funk", "Grunge", "Hip-Hop", "Jazz", "Metal",
        "New Age", "Oldies", "Other", "Pop", "R&B", "Rap", "Reggae", "Rock", "Techno", "Industrial",
        "Alternative", "Ska", "Death Metal", "Pranks", "Soundtrack", "Euro-Techno", "Ambient", "Trip-Hop",
        "Vocal", "Jazz+Funk", "Fusion", "Trance", "Classical", "Instrumental", "Acid", "House", "Game",
        "Sound Clip", "Gospel", "Noise", "AlternRock", "Bass", "Soul", "Punk", "Space", "Meditative",
        "Instrumental Pop", "Instrumental Rock", "Ethnic", "Gothic", "Darkwave", "Techno-Industrial",
        "Electronic", "Pop-Folk", "Eurodance", "Dream", "Southern Rock", "Comedy", "Cult", "Gangsta",
        "Top 40", "Christian Rap", "Pop/Funk", "Jungle", "Native American", "Cabaret", "New Wave",
        "Psychedelic", "Rave", "Showtunes", "Trailer", "Lo-Fi", "Tribal", "Acid Punk", "Acid Jazz",
        "Polka", "Retro", "Musical", "Rock & Roll", "Hard Rock"
    ];

    private static readonly Guid AsfHeaderGuid = new("75B22630-668E-11CF-A6D9-00AA0062CE6C");
    private static readonly Guid AsfFilePropertiesGuid = new("8CABDCA1-A947-11CF-8EE4-00C00C205365");
    private static readonly Guid AsfContentDescriptionGuid = new("75B22633-668E-11CF-A6D9-00AA0062CE6C");
    private static readonly Guid AsfExtendedContentGuid = new("D2D0A440-E307-11D2-97F0-00A0C95EA850");

    private sealed class PersistedIndexCache
    {
        public int SchemaVersion { get; set; } = 1;
        public List<IndexedAudioTrack> Entries { get; set; } = [];
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    private static readonly object CacheSync = new();
    private static Dictionary<string, IndexedAudioTrack>? _inMemoryCache;

    public static string DefaultCacheFilePath
    {
        get
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(root))
            {
                root = Path.GetTempPath();
            }
            return Path.Combine(root, "MatrixCalmonical", "music-index-v1.json");
        }
    }

    public static Task<LibraryIndexSnapshot> ScanLibraryAsync(
        string? rawPath,
        string? cacheFilePathOverride = null,
        CancellationToken ct = default) =>
        Task.Run(() => ScanLibrary(rawPath, cacheFilePathOverride, ct), ct);

    public static LibraryIndexSnapshot ScanLibrary(
        string? rawPath,
        string? cacheFilePathOverride = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return LibraryIndexSnapshot.Empty;
        }

        string cleaned = rawPath.Trim().Trim('"');
        var sw = Stopwatch.StartNew();
        string cachePath = string.IsNullOrWhiteSpace(cacheFilePathOverride) ? DefaultCacheFilePath : cacheFilePathOverride;
        var cacheMap = LoadCacheMap(cachePath);

        var discoveredAudioFiles = new List<FileInfo>();
        var discoveredPlaylists = new List<string>();
        bool preserveExplicitPlaylistOrder = false;

        try
        {
            if (File.Exists(cleaned))
            {
                string ext = Path.GetExtension(cleaned);
                if (SupportedPlaylistExtensions.Contains(ext))
                {
                    preserveExplicitPlaylistOrder = true;
                    string fullPlaylist = Path.GetFullPath(cleaned);
                    discoveredPlaylists.Add(fullPlaylist);
                    foreach (string resolvedTrack in ResolveM3uPlaylistPaths(fullPlaylist))
                    {
                        if (File.Exists(resolvedTrack) && SupportedAudioExtensions.Contains(Path.GetExtension(resolvedTrack)))
                        {
                            discoveredAudioFiles.Add(new FileInfo(resolvedTrack));
                        }
                    }
                }
                else if (SupportedAudioExtensions.Contains(ext))
                {
                    discoveredAudioFiles.Add(new FileInfo(Path.GetFullPath(cleaned)));
                }
            }
            else if (Directory.Exists(cleaned))
            {
                var enumOpts = new EnumerationOptions
                {
                    IgnoreInaccessible = true,
                    RecurseSubdirectories = true,
                    MaxRecursionDepth = 16,
                    ReturnSpecialDirectories = false
                };

                var dirInfo = new DirectoryInfo(Path.GetFullPath(cleaned));
                foreach (var fi in dirInfo.EnumerateFiles("*", enumOpts))
                {
                    if (ct.IsCancellationRequested)
                    {
                        break;
                    }
                    string ext = fi.Extension;
                    if (SupportedAudioExtensions.Contains(ext))
                    {
                        discoveredAudioFiles.Add(fi);
                    }
                    else if (SupportedPlaylistExtensions.Contains(ext))
                    {
                        discoveredPlaylists.Add(fi.FullName);
                    }
                }
            }
        }
        catch
        {
            return LibraryIndexSnapshot.Empty;
        }

        if (discoveredAudioFiles.Count == 0 && discoveredPlaylists.Count == 0)
        {
            sw.Stop();
            return LibraryIndexSnapshot.Empty with
            {
                RootPath = cleaned,
                ScanElapsedMs = sw.ElapsedMilliseconds
            };
        }

        var results = new IndexedAudioTrack[discoveredAudioFiles.Count];
        var misses = new List<(int Index, FileInfo Info)>();
        int cacheHits = 0;

        for (int i = 0; i < discoveredAudioFiles.Count; i++)
        {
            var fi = discoveredAudioFiles[i];
            long len = fi.Length;
            long ticks = fi.LastWriteTimeUtc.Ticks;
            if (cacheMap.TryGetValue(fi.FullName, out var cached) &&
                cached.FileLength == len &&
                cached.LastWriteUtcTicks == ticks)
            {
                results[i] = cached;
                cacheHits++;
            }
            else
            {
                misses.Add((i, fi));
            }
        }

        if (misses.Count > 0)
        {
            var newlyParsed = new ConcurrentBag<IndexedAudioTrack>();
            var parallelOpts = new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 16),
                CancellationToken = ct
            };

            try
            {
                Parallel.ForEach(misses, parallelOpts, item =>
                {
                    var parsed = ExtractTrackMetadata(item.Info.FullName, item.Info.Length, item.Info.LastWriteTimeUtc.Ticks);
                    results[item.Index] = parsed;
                    newlyParsed.Add(parsed);
                });
            }
            catch (OperationCanceledException)
            {
                return LibraryIndexSnapshot.Empty;
            }

            UpdateAndPersistCacheMap(cachePath, cacheMap, newlyParsed);
        }

        var tracks = preserveExplicitPlaylistOrder
            ? results.Where(t => t is not null).ToList()
            : results
                .Where(t => t is not null)
                .OrderBy(t => string.IsNullOrWhiteSpace(t.Album) ? "\uFFFF" : t.Album, StringComparer.OrdinalIgnoreCase)
                .ThenBy(t => t.DiscNumber <= 0 ? 1 : t.DiscNumber)
                .ThenBy(t => t.TrackNumber <= 0 ? int.MaxValue : t.TrackNumber)
                .ThenBy(t => t.Title, StringComparer.OrdinalIgnoreCase)
                .ToList();

        var albums = tracks
            .Where(t => !string.IsNullOrWhiteSpace(t.Album))
            .GroupBy(t => t.Album.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                string albumName = g.First().Album.Trim();
                string primaryArtist = g.Select(x => x.EffectiveArtist).FirstOrDefault(a => !string.IsNullOrWhiteSpace(a)) ?? "";
                string label = string.IsNullOrEmpty(primaryArtist)
                    ? $"{albumName} ({g.Count()})"
                    : $"{albumName} — {primaryArtist} ({g.Count()})";
                return new LibraryFacetItem(albumName, label, g.Count());
            })
            .OrderBy(f => f.Value, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var artists = tracks
            .SelectMany(t => new[] { t.Artist, t.AlbumArtist, t.Composer }
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .Select(a => a.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase))
            .GroupBy(a => a, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                string name = g.First();
                return new LibraryFacetItem(name, $"{name} ({g.Count()})", g.Count());
            })
            .OrderBy(f => f.Value, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var genres = tracks
            .Where(t => !string.IsNullOrWhiteSpace(t.Genre))
            .GroupBy(t => t.Genre.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                string name = g.First().Genre.Trim();
                return new LibraryFacetItem(name, $"{name} ({g.Count()})", g.Count());
            })
            .OrderByDescending(f => f.TrackCount)
            .ThenBy(f => f.Value, StringComparer.OrdinalIgnoreCase)
            .ToList();

        discoveredPlaylists.Sort(StringComparer.OrdinalIgnoreCase);
        sw.Stop();

        return new LibraryIndexSnapshot(
            RootPath: cleaned,
            Tracks: tracks,
            PlaylistFiles: discoveredPlaylists,
            Albums: albums,
            Artists: artists,
            Genres: genres,
            CacheHits: cacheHits,
            ParsedHeaders: misses.Count,
            ScanElapsedMs: sw.ElapsedMilliseconds);
    }

    public static IReadOnlyList<string> ResolveM3uPlaylistPaths(string playlistPath)
    {
        if (string.IsNullOrWhiteSpace(playlistPath) || !File.Exists(playlistPath))
        {
            return [];
        }

        var list = new List<string>();
        string baseDir = Path.GetDirectoryName(Path.GetFullPath(playlistPath)) ?? "";
        try
        {
            foreach (string rawLine in File.ReadLines(playlistPath, Encoding.UTF8))
            {
                string line = rawLine.Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith('#'))
                {
                    continue;
                }

                string candidate = line;
                if (Uri.TryCreate(line, UriKind.Absolute, out var uri) && uri.IsFile)
                {
                    candidate = uri.LocalPath;
                }
                else if (!Path.IsPathRooted(candidate))
                {
                    candidate = Path.GetFullPath(Path.Combine(baseDir, candidate));
                }

                if (File.Exists(candidate) && SupportedAudioExtensions.Contains(Path.GetExtension(candidate)))
                {
                    list.Add(candidate);
                }
            }
        }
        catch { }
        return list;
    }

    public static IndexedAudioTrack ExtractTrackMetadata(string filePath)
    {
        var fi = new FileInfo(filePath);
        return ExtractTrackMetadata(fi.FullName, fi.Exists ? fi.Length : 0, fi.Exists ? fi.LastWriteTimeUtc.Ticks : 0);
    }

    public static IndexedAudioTrack ExtractTrackMetadata(string fullPath, long fileLength, long lastWriteUtcTicks)
    {
        var acc = new TagAccumulator();
        string ext = Path.GetExtension(fullPath).ToLowerInvariant();

        try
        {
            using var fs = new FileStream(
                fullPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 8192,
                FileOptions.SequentialScan);

            switch (ext)
            {
                case ".flac":
                    ParseFlac(fs, acc);
                    break;
                case ".mp3":
                    ParseMp3(fs, acc);
                    break;
                case ".m4a" or ".mp4" or ".aac":
                    ParseIsoBmff(fs, acc);
                    break;
                case ".ogg" or ".opus":
                    ParseOggVorbisOrOpus(fs, acc);
                    break;
                case ".wav":
                    ParseWav(fs, acc);
                    break;
                case ".wma":
                    ParseAsfWma(fs, acc);
                    break;
            }
        }
        catch
        {
            // Fall back cleanly to path/filename inference if file is locked or malformed
        }

        bool hasEmbedded = acc.HasAnyTag;
        ApplyFilenameFallbackIfMissing(fullPath, acc);

        return new IndexedAudioTrack(
            FilePath: fullPath,
            FileLength: fileLength,
            LastWriteUtcTicks: lastWriteUtcTicks,
            Title: CleanTagString(acc.Title),
            Artist: CleanTagString(acc.Artist),
            AlbumArtist: CleanTagString(acc.AlbumArtist),
            Album: CleanTagString(acc.Album),
            Composer: CleanTagString(acc.Composer),
            Genre: NormalizeGenre(acc.Genre),
            Year: acc.Year,
            TrackNumber: acc.TrackNumber,
            DiscNumber: acc.DiscNumber,
            DurationSeconds: Math.Max(0.0, Math.Round(acc.DurationSeconds, 2)),
            HasEmbeddedTags: hasEmbedded);
    }

    private sealed class TagAccumulator
    {
        public string Title = "";
        public string Artist = "";
        public string AlbumArtist = "";
        public string Album = "";
        public string Composer = "";
        public string Genre = "";
        public int Year;
        public int TrackNumber;
        public int DiscNumber;
        public double DurationSeconds;

        public bool HasAnyTag =>
            !string.IsNullOrWhiteSpace(Title) ||
            !string.IsNullOrWhiteSpace(Artist) ||
            !string.IsNullOrWhiteSpace(Album) ||
            !string.IsNullOrWhiteSpace(Composer) ||
            !string.IsNullOrWhiteSpace(Genre);
    }

    // -------------------------------------------------------------------------
    // 1. FLAC (STREAMINFO + VORBIS_COMMENT; skips PICTURE blocks via Seek)
    // -------------------------------------------------------------------------
    private static void ParseFlac(Stream s, TagAccumulator acc)
    {
        Span<byte> magic = stackalloc byte[4];
        if (s.ReadAtLeast(magic, 4, throwOnEndOfStream: false) < 4)
        {
            return;
        }

        // Handle rare ID3v2 header prepended before fLaC
        if (magic[0] == (byte)'I' && magic[1] == (byte)'D' && magic[2] == (byte)'3')
        {
            s.Position = 0;
            ParseId3v2(s, acc);
            if (s.ReadAtLeast(magic, 4, throwOnEndOfStream: false) < 4)
            {
                return;
            }
        }

        if (magic[0] != (byte)'f' || magic[1] != (byte)'L' || magic[2] != (byte)'a' || magic[3] != (byte)'C')
        {
            return;
        }

        Span<byte> blockHdr = stackalloc byte[4];
        Span<byte> si = stackalloc byte[18];
        for (int guard = 0; guard < 64 && s.Position + 4 <= s.Length; guard++)
        {
            if (s.ReadAtLeast(blockHdr, 4, throwOnEndOfStream: false) < 4)
            {
                break;
            }

            bool isLast = (blockHdr[0] & 0x80) != 0;
            int blockType = blockHdr[0] & 0x7F;
            int blockLen = (blockHdr[1] << 16) | (blockHdr[2] << 8) | blockHdr[3];
            if (blockLen < 0 || s.Position + blockLen > s.Length)
            {
                break;
            }

            long nextPos = s.Position + blockLen;
            if (blockType == 0 && blockLen >= 18)
            {
                // STREAMINFO: bytes [10..17] hold 20-bit sampleRate, 3-bit channels, 5-bit bps, 36-bit totalSamples
                if (s.ReadAtLeast(si, 18, throwOnEndOfStream: false) == 18)
                {
                    int sampleRate = (si[10] << 12) | (si[11] << 4) | (si[12] >> 4);
                    long totalSamples = ((long)(si[13] & 0x0F) << 32) |
                                        ((long)si[14] << 24) |
                                        ((long)si[15] << 16) |
                                        ((long)si[16] << 8) |
                                        si[17];
                    if (sampleRate > 0 && totalSamples > 0)
                    {
                        acc.DurationSeconds = (double)totalSamples / sampleRate;
                    }
                }
            }
            else if (blockType == 4 && blockLen is > 4 and <= 2 * 1024 * 1024)
            {
                byte[] buf = new byte[blockLen];
                if (s.ReadAtLeast(buf, blockLen, throwOnEndOfStream: false) == blockLen)
                {
                    ParseVorbisCommentPayload(buf, acc);
                }
            }

            s.Position = nextPos;
            if (isLast)
            {
                break;
            }
        }
    }

    private static void ParseVorbisCommentPayload(ReadOnlySpan<byte> data, TagAccumulator acc)
    {
        if (data.Length < 8)
        {
            return;
        }

        int pos = 0;
        uint vendorLen = BinaryPrimitives.ReadUInt32LittleEndian(data[pos..]);
        pos += 4;
        if (vendorLen > (uint)(data.Length - pos - 4))
        {
            return;
        }
        pos += (int)vendorLen;

        uint count = BinaryPrimitives.ReadUInt32LittleEndian(data[pos..]);
        pos += 4;
        uint maxComments = Math.Min(count, 512u);

        for (uint i = 0; i < maxComments && pos + 4 <= data.Length; i++)
        {
            uint len = BinaryPrimitives.ReadUInt32LittleEndian(data[pos..]);
            pos += 4;
            if (len > (uint)(data.Length - pos))
            {
                break;
            }

            string comment = Encoding.UTF8.GetString(data.Slice(pos, (int)len));
            pos += (int)len;

            int eq = comment.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            string key = comment[..eq].Trim().ToUpperInvariant();
            string val = comment[(eq + 1)..].Trim();
            if (string.IsNullOrEmpty(val))
            {
                continue;
            }

            ApplyKeyValueTag(key, val, acc);
        }
    }

    // -------------------------------------------------------------------------
    // 2. MP3 (ID3v2.2 / ID3v2.3 / ID3v2.4 + Xing/VBRI/CBR duration + ID3v1.1)
    // -------------------------------------------------------------------------
    private static void ParseMp3(Stream s, TagAccumulator acc)
    {
        ParseId3v2(s, acc);
        long audioStart = s.Position;

        if (acc.DurationSeconds <= 0 && s.Length - audioStart >= 64)
        {
            ParseMpegDurationAfterId3(s, audioStart, acc);
        }

        if ((!acc.HasAnyTag || string.IsNullOrWhiteSpace(acc.Title) || string.IsNullOrWhiteSpace(acc.Album)) &&
            s.Length >= 128)
        {
            ParseId3v1(s, acc);
        }
    }

    private static readonly int[] Mpeg1Layer3Bitrates = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 0];
    private static readonly int[] Mpeg2Layer3Bitrates = [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160, 0];
    private static readonly int[] Mpeg1SampleRates = [44100, 48000, 32000, 0];

    private static void ParseMpegDurationAfterId3(Stream s, long searchStart, TagAccumulator acc)
    {
        s.Position = searchStart;
        byte[] probe = new byte[(int)Math.Min(4096, s.Length - searchStart)];
        int read = s.ReadAtLeast(probe, probe.Length, throwOnEndOfStream: false);
        if (read < 48)
        {
            return;
        }

        for (int i = 0; i <= read - 44; i++)
        {
            if (probe[i] != 0xFF || (probe[i + 1] & 0xE0) != 0xE0)
            {
                continue;
            }

            int versionBits = (probe[i + 1] >> 3) & 0x03; // 3=MPEG1, 2=MPEG2, 0=MPEG2.5
            int layerBits = (probe[i + 1] >> 1) & 0x03;   // 1=Layer III
            if (versionBits == 1 || layerBits != 1)
            {
                continue;
            }

            int brIdx = (probe[i + 2] >> 4) & 0x0F;
            int srIdx = (probe[i + 2] >> 2) & 0x03;
            int chanMode = (probe[i + 3] >> 6) & 0x03;    // 3=Mono
            if (brIdx is 0 or 15 || srIdx == 3)
            {
                continue;
            }

            int baseSr = Mpeg1SampleRates[srIdx];
            int sampleRate = versionBits == 3 ? baseSr : (versionBits == 2 ? baseSr / 2 : baseSr / 4);
            int bitrateKbps = versionBits == 3 ? Mpeg1Layer3Bitrates[brIdx] : Mpeg2Layer3Bitrates[brIdx];
            int samplesPerFrame = versionBits == 3 ? 1152 : 576;
            if (sampleRate <= 0 || bitrateKbps <= 0)
            {
                continue;
            }

            // Check Xing / Info VBR header at side-info offset
            int sideInfoLen = versionBits == 3
                ? (chanMode == 3 ? 17 : 32)
                : (chanMode == 3 ? 9 : 17);
            int xingOff = i + 4 + sideInfoLen;
            if (xingOff + 16 <= read)
            {
                ReadOnlySpan<byte> xSpan = probe.AsSpan(xingOff);
                if (xSpan[..4].SequenceEqual("Xing"u8) || xSpan[..4].SequenceEqual("Info"u8))
                {
                    uint xFlags = BinaryPrimitives.ReadUInt32BigEndian(xSpan[4..8]);
                    if ((xFlags & 0x01) != 0)
                    {
                        uint totalFrames = BinaryPrimitives.ReadUInt32BigEndian(xSpan[8..12]);
                        if (totalFrames > 0)
                        {
                            acc.DurationSeconds = ((double)totalFrames * samplesPerFrame) / sampleRate;
                            return;
                        }
                    }
                }
            }

            // Check Fraunhofer VBRI header at fixed offset +36 from frame header
            int vbriOff = i + 4 + 32;
            if (vbriOff + 18 <= read)
            {
                ReadOnlySpan<byte> vSpan = probe.AsSpan(vbriOff);
                if (vSpan[..4].SequenceEqual("VBRI"u8))
                {
                    uint totalFrames = BinaryPrimitives.ReadUInt32BigEndian(vSpan[14..18]);
                    if (totalFrames > 0)
                    {
                        acc.DurationSeconds = ((double)totalFrames * samplesPerFrame) / sampleRate;
                        return;
                    }
                }
            }

            // CBR bitrate estimate over audio payload bytes (subtracting trailing 128B ID3v1 if present)
            long audioBytes = Math.Max(0, s.Length - (searchStart + i));
            if (audioBytes > 128)
            {
                acc.DurationSeconds = (audioBytes * 8.0) / (bitrateKbps * 1000.0);
            }
            return;
        }
    }

    private static void ParseId3v2(Stream s, TagAccumulator acc)
    {
        long startPos = s.Position;
        Span<byte> hdr = stackalloc byte[10];
        if (s.ReadAtLeast(hdr, 10, throwOnEndOfStream: false) < 10)
        {
            s.Position = startPos;
            return;
        }

        if (hdr[0] != (byte)'I' || hdr[1] != (byte)'D' || hdr[2] != (byte)'3')
        {
            s.Position = startPos;
            return;
        }

        int major = hdr[3]; // 2, 3, or 4
        byte flags = hdr[5];
        int tagSize = ReadSynchsafeInt28(hdr[6..10]);
        if (tagSize <= 0)
        {
            return;
        }

        long tagEnd = Math.Min(s.Length, s.Position + tagSize);

        // Skip optional extended header (bit 6)
        if ((flags & 0x40) != 0 && s.Position + 4 <= tagEnd)
        {
            Span<byte> extSizeBuf = stackalloc byte[4];
            if (s.ReadAtLeast(extSizeBuf, 4, throwOnEndOfStream: false) == 4)
            {
                int extSize = major == 4
                    ? ReadSynchsafeInt28(extSizeBuf) - 4
                    : BinaryPrimitives.ReadInt32BigEndian(extSizeBuf);
                if (extSize > 0 && s.Position + extSize <= tagEnd)
                {
                    s.Position += extSize;
                }
            }
        }

        int frameHdrLen = major == 2 ? 6 : 10;
        Span<byte> fhdr = stackalloc byte[10];

        while (s.Position + frameHdrLen <= tagEnd)
        {
            if (s.ReadAtLeast(fhdr[..frameHdrLen], frameHdrLen, throwOnEndOfStream: false) < frameHdrLen)
            {
                break;
            }

            if (fhdr[0] == 0)
            {
                // Reached zero padding
                break;
            }

            string frameId;
            int frameSize;
            bool frameUnsync = false;
            bool hasDataLenIndicator = false;

            if (major == 2)
            {
                frameId = Encoding.ASCII.GetString(fhdr[..3]);
                frameSize = (fhdr[3] << 16) | (fhdr[4] << 8) | fhdr[5];
            }
            else
            {
                frameId = Encoding.ASCII.GetString(fhdr[..4]);
                frameSize = major == 4
                    ? ReadSynchsafeInt28(fhdr[4..8])
                    : BinaryPrimitives.ReadInt32BigEndian(fhdr[4..8]);
                if (major == 4)
                {
                    frameUnsync = (fhdr[9] & 0x02) != 0;
                    hasDataLenIndicator = (fhdr[9] & 0x01) != 0;
                }
            }

            if (frameSize <= 0 || s.Position + frameSize > tagEnd)
            {
                break;
            }

            long nextFramePos = s.Position + frameSize;
            if (IsWantedId3TextFrame(frameId) && frameSize <= 256 * 1024)
            {
                byte[] payload = new byte[frameSize];
                if (s.ReadAtLeast(payload, frameSize, throwOnEndOfStream: false) == frameSize)
                {
                    ReadOnlySpan<byte> span = payload;
                    if (hasDataLenIndicator && span.Length > 4)
                    {
                        span = span[4..];
                    }
                    if (frameUnsync || (flags & 0x80) != 0)
                    {
                        span = RemoveId3Unsync(span);
                    }

                    if (frameId is "TXXX" or "TXX")
                    {
                        ApplyId3UserTextFrame(span, acc);
                    }
                    else
                    {
                        string text = DecodeId3TextFrame(span);
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            ApplyId3Frame(frameId, text, acc);
                        }
                    }
                }
            }

            s.Position = nextFramePos;
        }

        s.Position = tagEnd;
    }

    private static bool IsWantedId3TextFrame(string id) => id is
        "TIT2" or "TT2" or
        "TPE1" or "TP1" or
        "TPE2" or "TP2" or
        "TALB" or "TAL" or
        "TCOM" or "TCM" or
        "TCON" or "TCO" or
        "TYER" or "TDRC" or "TDOR" or "TYE" or
        "TRCK" or "TRK" or
        "TPOS" or "TPA" or
        "TLEN" or "TLE" or
        "TXXX" or "TXX";

    private static void ApplyId3UserTextFrame(ReadOnlySpan<byte> payload, TagAccumulator acc)
    {
        if (payload.Length <= 2)
        {
            return;
        }
        byte enc = payload[0];
        ReadOnlySpan<byte> body = payload[1..];
        string decoded = enc switch
        {
            0 => Encoding.Latin1.GetString(body),
            1 => DecodeUtf16WithBom(body),
            2 => Encoding.BigEndianUnicode.GetString(body),
            _ => Encoding.UTF8.GetString(body)
        };
        int sep = decoded.IndexOf('\0');
        if (sep <= 0 || sep + 1 >= decoded.Length)
        {
            return;
        }
        string desc = decoded[..sep].Trim().ToUpperInvariant();
        string val = decoded[(sep + 1)..].Trim('\0', '\uFEFF', ' ', '\t', '\r', '\n');
        if (!string.IsNullOrEmpty(desc) && !string.IsNullOrEmpty(val))
        {
            ApplyKeyValueTag(desc, val, acc);
        }
    }

    private static string DecodeId3TextFrame(ReadOnlySpan<byte> payload)
    {
        if (payload.Length <= 1)
        {
            return "";
        }

        byte enc = payload[0];
        ReadOnlySpan<byte> body = payload[1..];
        string raw = enc switch
        {
            0 => Encoding.Latin1.GetString(body),
            1 => DecodeUtf16WithBom(body),
            2 => Encoding.BigEndianUnicode.GetString(body),
            3 => Encoding.UTF8.GetString(body),
            _ => Encoding.UTF8.GetString(body)
        };

        // ID3v2.4 multi-value frames separate values with '\0'; take first or join cleanly
        int nul = raw.IndexOf('\0');
        if (nul >= 0)
        {
            string first = raw[..nul].Trim();
            if (!string.IsNullOrEmpty(first))
            {
                return first;
            }
        }
        return raw.Trim('\0', '\uFEFF', ' ', '\t', '\r', '\n');
    }

    private static string DecodeUtf16WithBom(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 2)
        {
            if (bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                return Encoding.Unicode.GetString(bytes[2..]);
            }
            if (bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                return Encoding.BigEndianUnicode.GetString(bytes[2..]);
            }
        }
        return Encoding.Unicode.GetString(bytes);
    }

    private static ReadOnlySpan<byte> RemoveId3Unsync(ReadOnlySpan<byte> src)
    {
        byte[] dst = new byte[src.Length];
        int w = 0;
        for (int i = 0; i < src.Length; i++)
        {
            dst[w++] = src[i];
            if (src[i] == 0xFF && i + 1 < src.Length && src[i + 1] == 0x00)
            {
                i++;
            }
        }
        return dst.AsSpan(0, w);
    }

    private static void ApplyId3Frame(string id, string val, TagAccumulator acc)
    {
        switch (id)
        {
            case "TIT2" or "TT2":
                if (string.IsNullOrWhiteSpace(acc.Title)) acc.Title = val;
                break;
            case "TPE1" or "TP1":
                if (string.IsNullOrWhiteSpace(acc.Artist)) acc.Artist = val;
                break;
            case "TPE2" or "TP2":
                if (string.IsNullOrWhiteSpace(acc.AlbumArtist)) acc.AlbumArtist = val;
                break;
            case "TALB" or "TAL":
                if (string.IsNullOrWhiteSpace(acc.Album)) acc.Album = val;
                break;
            case "TCOM" or "TCM":
                if (string.IsNullOrWhiteSpace(acc.Composer)) acc.Composer = val;
                break;
            case "TCON" or "TCO":
                if (string.IsNullOrWhiteSpace(acc.Genre)) acc.Genre = val;
                break;
            case "TYER" or "TDRC" or "TDOR" or "TYE":
                if (acc.Year == 0) acc.Year = ParseLeadingInt(val, maxDigits: 4);
                break;
            case "TRCK" or "TRK":
                if (acc.TrackNumber == 0) acc.TrackNumber = ParseSlashLeadingInt(val);
                break;
            case "TPOS" or "TPA":
                if (acc.DiscNumber == 0) acc.DiscNumber = ParseSlashLeadingInt(val);
                break;
            case "TLEN" or "TLE":
                if (acc.DurationSeconds <= 0 && long.TryParse(val.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long ms) && ms > 0)
                {
                    acc.DurationSeconds = ms / 1000.0;
                }
                break;
        }
    }

    private static void ParseId3v1(Stream s, TagAccumulator acc)
    {
        s.Position = s.Length - 128;
        Span<byte> buf = stackalloc byte[128];
        if (s.ReadAtLeast(buf, 128, throwOnEndOfStream: false) < 128)
        {
            return;
        }
        if (buf[0] != (byte)'T' || buf[1] != (byte)'A' || buf[2] != (byte)'G')
        {
            return;
        }

        string title = Encoding.Latin1.GetString(buf.Slice(3, 30)).Trim('\0', ' ');
        string artist = Encoding.Latin1.GetString(buf.Slice(33, 30)).Trim('\0', ' ');
        string album = Encoding.Latin1.GetString(buf.Slice(63, 30)).Trim('\0', ' ');
        string yearStr = Encoding.Latin1.GetString(buf.Slice(93, 4)).Trim('\0', ' ');

        if (string.IsNullOrWhiteSpace(acc.Title) && !string.IsNullOrEmpty(title)) acc.Title = title;
        if (string.IsNullOrWhiteSpace(acc.Artist) && !string.IsNullOrEmpty(artist)) acc.Artist = artist;
        if (string.IsNullOrWhiteSpace(acc.Album) && !string.IsNullOrEmpty(album)) acc.Album = album;
        if (acc.Year == 0) acc.Year = ParseLeadingInt(yearStr, 4);

        if (acc.TrackNumber == 0 && buf[125] == 0 && buf[126] > 0)
        {
            acc.TrackNumber = buf[126];
        }
        byte genreIdx = buf[127];
        if (string.IsNullOrWhiteSpace(acc.Genre) && genreIdx < Id3v1Genres.Length)
        {
            acc.Genre = Id3v1Genres[genreIdx];
        }
    }

    // -------------------------------------------------------------------------
    // 3. ISO BMFF (.m4a / .mp4 / .aac — ALAC & AAC iTunes ilst atoms)
    // -------------------------------------------------------------------------
    private static void ParseIsoBmff(Stream s, TagAccumulator acc) =>
        WalkIsoBoxes(s, s.Length, depth: 0, acc);

    private static void WalkIsoBoxes(Stream s, long containerEnd, int depth, TagAccumulator acc)
    {
        if (depth > 8)
        {
            return;
        }

        Span<byte> hdr = stackalloc byte[16];
        Span<byte> mvhd = stackalloc byte[32];
        while (s.Position + 8 <= containerEnd)
        {
            long boxStart = s.Position;
            if (s.ReadAtLeast(hdr[..8], 8, throwOnEndOfStream: false) < 8)
            {
                break;
            }

            uint size32 = BinaryPrimitives.ReadUInt32BigEndian(hdr[..4]);
            uint typeCode = BinaryPrimitives.ReadUInt32BigEndian(hdr[4..8]);
            long boxSize = size32;

            if (size32 == 1)
            {
                if (s.ReadAtLeast(hdr[8..16], 8, throwOnEndOfStream: false) < 8)
                {
                    break;
                }
                ulong largeSize = BinaryPrimitives.ReadUInt64BigEndian(hdr[8..16]);
                if (largeSize < 16 || largeSize > (ulong)(containerEnd - boxStart))
                {
                    break;
                }
                boxSize = (long)largeSize;
            }
            else if (size32 == 0)
            {
                boxSize = containerEnd - boxStart;
            }

            if (boxSize < 8 || boxSize > containerEnd - boxStart)
            {
                break;
            }

            long boxEnd = boxStart + boxSize;
            string boxName = Encoding.Latin1.GetString(hdr.Slice(4, 4));

            if (boxName is "moov" or "udta")
            {
                WalkIsoBoxes(s, boxEnd, depth + 1, acc);
            }
            else if (boxName == "meta")
            {
                // 'meta' is a FullBox (4-byte version+flags) before child boxes
                if (s.Position + 4 < boxEnd)
                {
                    s.Position += 4;
                    WalkIsoBoxes(s, boxEnd, depth + 1, acc);
                }
            }
            else if (boxName == "mvhd" && boxEnd - s.Position >= 24)
            {
                int toRead = (int)Math.Min(32, boxEnd - s.Position);
                if (s.ReadAtLeast(mvhd[..toRead], toRead, throwOnEndOfStream: false) == toRead)
                {
                    byte ver = mvhd[0];
                    if (ver == 0 && toRead >= 20)
                    {
                        uint scale = BinaryPrimitives.ReadUInt32BigEndian(mvhd[12..16]);
                        uint dur = BinaryPrimitives.ReadUInt32BigEndian(mvhd[16..20]);
                        if (scale > 0 && dur > 0) acc.DurationSeconds = (double)dur / scale;
                    }
                    else if (ver == 1 && toRead >= 32)
                    {
                        uint scale = BinaryPrimitives.ReadUInt32BigEndian(mvhd[20..24]);
                        ulong dur = BinaryPrimitives.ReadUInt64BigEndian(mvhd[24..32]);
                        if (scale > 0 && dur > 0) acc.DurationSeconds = (double)dur / scale;
                    }
                }
            }
            else if (boxName == "ilst")
            {
                ParseIsoIlst(s, boxEnd, acc);
            }
            else
            {
                _ = typeCode;
            }

            s.Position = boxEnd;
        }
    }

    private static void ParseIsoIlst(Stream s, long ilstEnd, TagAccumulator acc)
    {
        Span<byte> hdr = stackalloc byte[8];
        while (s.Position + 8 <= ilstEnd)
        {
            long itemStart = s.Position;
            if (s.ReadAtLeast(hdr, 8, throwOnEndOfStream: false) < 8)
            {
                break;
            }

            uint itemSize = BinaryPrimitives.ReadUInt32BigEndian(hdr[..4]);
            if (itemSize < 8 || itemStart + itemSize > ilstEnd)
            {
                break;
            }

            long itemEnd = itemStart + itemSize;
            string itemType = Encoding.Latin1.GetString(hdr[4..8]);

            // Skip 'covr' cover-art payloads immediately without reading bytes
            if (itemType != "covr" && itemSize <= 128 * 1024)
            {
                ReadIsoDataAtom(s, itemEnd, itemType, acc);
            }

            s.Position = itemEnd;
        }
    }

    private static void ReadIsoDataAtom(Stream s, long itemEnd, string itemType, TagAccumulator acc)
    {
        Span<byte> dh = stackalloc byte[16];
        while (s.Position + 16 <= itemEnd)
        {
            long dStart = s.Position;
            if (s.ReadAtLeast(dh, 16, throwOnEndOfStream: false) < 16)
            {
                break;
            }

            uint dSize = BinaryPrimitives.ReadUInt32BigEndian(dh[..4]);
            string dName = Encoding.Latin1.GetString(dh[4..8]);
            if (dSize < 16 || dStart + dSize > itemEnd)
            {
                break;
            }

            if (dName == "data")
            {
                uint dataType = BinaryPrimitives.ReadUInt32BigEndian(dh[8..12]);
                int payloadLen = (int)dSize - 16;
                if (payloadLen > 0 && payloadLen <= 65536)
                {
                    byte[] buf = new byte[payloadLen];
                    if (s.ReadAtLeast(buf, payloadLen, throwOnEndOfStream: false) == payloadLen)
                    {
                        ApplyIsoAtomValue(itemType, dataType, buf, acc);
                    }
                }
                break;
            }

            s.Position = dStart + dSize;
        }
    }

    private static void ApplyIsoAtomValue(string itemType, uint dataType, ReadOnlySpan<byte> buf, TagAccumulator acc)
    {
        if (itemType == "trkn" && buf.Length >= 4)
        {
            int trk = BinaryPrimitives.ReadUInt16BigEndian(buf[2..4]);
            if (trk > 0) acc.TrackNumber = trk;
            return;
        }
        if (itemType == "disk" && buf.Length >= 4)
        {
            int dsk = BinaryPrimitives.ReadUInt16BigEndian(buf[2..4]);
            if (dsk > 0) acc.DiscNumber = dsk;
            return;
        }
        if (itemType == "gnre" && buf.Length >= 2)
        {
            int gIdx = BinaryPrimitives.ReadUInt16BigEndian(buf[..2]) - 1;
            if (gIdx >= 0 && gIdx < Id3v1Genres.Length && string.IsNullOrWhiteSpace(acc.Genre))
            {
                acc.Genre = Id3v1Genres[gIdx];
            }
            return;
        }

        string text = dataType == 2
            ? Encoding.BigEndianUnicode.GetString(buf).Trim('\0', ' ')
            : Encoding.UTF8.GetString(buf).Trim('\0', ' ');
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        switch (itemType)
        {
            case "\u00A9nam":
                acc.Title = text;
                break;
            case "\u00A9ART":
                acc.Artist = text;
                break;
            case "aART":
                acc.AlbumArtist = text;
                break;
            case "\u00A9alb":
                acc.Album = text;
                break;
            case "\u00A9wrt":
                acc.Composer = text;
                break;
            case "\u00A9gen":
                acc.Genre = text;
                break;
            case "\u00A9day":
                acc.Year = ParseLeadingInt(text, 4);
                break;
        }
    }

    // -------------------------------------------------------------------------
    // 4. OGG Vorbis & Opus (OggS page framing -> 0x03vorbis / OpusTags)
    // -------------------------------------------------------------------------
    private static void ParseOggVorbisOrOpus(Stream s, TagAccumulator acc)
    {
        using var packetBuf = new MemoryStream(8192);
        Span<byte> pageHdr = stackalloc byte[27];
        Span<byte> segTable = stackalloc byte[255];
        uint vorbisSampleRate = 0;
        bool isOpusStream = false;
        ushort opusPreSkip = 0;

        static void InspectCodecIdPacket(MemoryStream buf, ref uint vorbisSr, ref bool isOpus, ref ushort preSkip)
        {
            if (buf.Length < 16)
            {
                return;
            }
            ReadOnlySpan<byte> pkt = buf.GetBuffer().AsSpan(0, (int)buf.Length);
            if (pkt.Length >= 16 && pkt[0] == 0x01 && pkt[1..7].SequenceEqual("vorbis"u8))
            {
                vorbisSr = BinaryPrimitives.ReadUInt32LittleEndian(pkt[12..16]);
            }
            else if (pkt.Length >= 12 && pkt[..8].SequenceEqual("OpusHead"u8))
            {
                isOpus = true;
                preSkip = BinaryPrimitives.ReadUInt16LittleEndian(pkt[10..12]);
            }
        }

        static bool TryParseBufferedCommentPacket(MemoryStream buf, TagAccumulator target)
        {
            if (buf.Length <= 8)
            {
                return false;
            }
            ReadOnlySpan<byte> pkt = buf.GetBuffer().AsSpan(0, (int)buf.Length);
            if (pkt.Length > 7 && pkt[0] == 0x03 && pkt[1..7].SequenceEqual("vorbis"u8))
            {
                ParseVorbisCommentPayload(pkt[7..], target);
                return true;
            }
            if (pkt.Length > 8 && pkt[..8].SequenceEqual("OpusTags"u8))
            {
                ParseVorbisCommentPayload(pkt[8..], target);
                return true;
            }
            return false;
        }

        // Allow up to 512 Ogg pages so embedded METADATA_BLOCK_PICTURE album art (> 48 KB across 12+ pages) never drops tags
        for (int page = 0; page < 512 && s.Position + 27 <= s.Length; page++)
        {
            if (s.ReadAtLeast(pageHdr, 27, throwOnEndOfStream: false) < 27)
            {
                break;
            }
            if (pageHdr[0] != (byte)'O' || pageHdr[1] != (byte)'g' || pageHdr[2] != (byte)'g' || pageHdr[3] != (byte)'S')
            {
                break;
            }

            int numSegs = pageHdr[26];
            if (s.ReadAtLeast(segTable[..numSegs], numSegs, throwOnEndOfStream: false) < numSegs)
            {
                break;
            }

            for (int i = 0; i < numSegs; i++)
            {
                int segLen = segTable[i];
                if (segLen > 0)
                {
                    if (s.Position + segLen > s.Length)
                    {
                        TryParseBufferedCommentPacket(packetBuf, acc);
                        PopulateOggDurationFromTail(s, vorbisSampleRate, isOpusStream, opusPreSkip, acc);
                        return;
                    }

                    if (packetBuf.Length + segLen <= 4 * 1024 * 1024)
                    {
                        byte[] tmp = new byte[segLen];
                        if (s.ReadAtLeast(tmp, segLen, throwOnEndOfStream: false) < segLen)
                        {
                            TryParseBufferedCommentPacket(packetBuf, acc);
                            PopulateOggDurationFromTail(s, vorbisSampleRate, isOpusStream, opusPreSkip, acc);
                            return;
                        }
                        packetBuf.Write(tmp, 0, segLen);
                    }
                    else
                    {
                        s.Position += segLen;
                    }
                }

                if (segLen < 255)
                {
                    if (vorbisSampleRate == 0 && !isOpusStream)
                    {
                        InspectCodecIdPacket(packetBuf, ref vorbisSampleRate, ref isOpusStream, ref opusPreSkip);
                    }
                    if (TryParseBufferedCommentPacket(packetBuf, acc))
                    {
                        PopulateOggDurationFromTail(s, vorbisSampleRate, isOpusStream, opusPreSkip, acc);
                        return;
                    }
                    packetBuf.SetLength(0);
                }
            }
        }

        // If an unusually huge (>512-page) METADATA_BLOCK_PICTURE truncated the comment packet, still extract all preceding tags
        TryParseBufferedCommentPacket(packetBuf, acc);
        PopulateOggDurationFromTail(s, vorbisSampleRate, isOpusStream, opusPreSkip, acc);
    }

    private static void PopulateOggDurationFromTail(
        Stream s,
        uint vorbisSampleRate,
        bool isOpusStream,
        ushort opusPreSkip,
        TagAccumulator acc)
    {
        if (acc.DurationSeconds > 0 || (!isOpusStream && vorbisSampleRate == 0) || s.Length < 27)
        {
            return;
        }

        int tailLen = (int)Math.Min(16384, s.Length);
        s.Position = s.Length - tailLen;
        byte[] tail = new byte[tailLen];
        int read = s.ReadAtLeast(tail, tailLen, throwOnEndOfStream: false);
        if (read < 27)
        {
            return;
        }

        for (int i = read - 27; i >= 0; i--)
        {
            if (tail[i] == (byte)'O' && tail[i + 1] == (byte)'g' && tail[i + 2] == (byte)'g' && tail[i + 3] == (byte)'S')
            {
                long granule = BinaryPrimitives.ReadInt64LittleEndian(tail.AsSpan(i + 6, 8));
                if (granule > 0)
                {
                    if (isOpusStream)
                    {
                        long effective = Math.Max(0, granule - opusPreSkip);
                        if (effective > 0) acc.DurationSeconds = effective / 48000.0;
                    }
                    else if (vorbisSampleRate > 0)
                    {
                        acc.DurationSeconds = (double)granule / vorbisSampleRate;
                    }
                    return;
                }
            }
        }
    }

    // -------------------------------------------------------------------------
    // 5. WAV (RIFF WAVE -> fmt/data duration, LIST INFO & embedded ID3v2)
    // -------------------------------------------------------------------------
    private static void ParseWav(Stream s, TagAccumulator acc)
    {
        Span<byte> riff = stackalloc byte[12];
        if (s.ReadAtLeast(riff, 12, throwOnEndOfStream: false) < 12)
        {
            return;
        }
        if (!riff[..4].SequenceEqual("RIFF"u8) || !riff[8..12].SequenceEqual("WAVE"u8))
        {
            return;
        }

        uint byteRate = 0;
        uint dataBytes = 0;
        Span<byte> ch = stackalloc byte[8];
        Span<byte> fmt = stackalloc byte[16];
        Span<byte> listType = stackalloc byte[4];

        while (s.Position + 8 <= s.Length)
        {
            if (s.ReadAtLeast(ch, 8, throwOnEndOfStream: false) < 8)
            {
                break;
            }
            string id = Encoding.ASCII.GetString(ch[..4]);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(ch[4..8]);
            long chunkEnd = s.Position + size + (size & 1);
            if (s.Position + size > s.Length)
            {
                break;
            }

            if (id == "fmt " && size >= 16)
            {
                if (s.ReadAtLeast(fmt, 16, throwOnEndOfStream: false) == 16)
                {
                    byteRate = BinaryPrimitives.ReadUInt32LittleEndian(fmt[8..12]);
                }
            }
            else if (id == "data")
            {
                dataBytes = size;
            }
            else if (id == "LIST" && size >= 4 && size <= 256 * 1024)
            {
                if (s.ReadAtLeast(listType, 4, throwOnEndOfStream: false) == 4 && listType.SequenceEqual("INFO"u8))
                {
                    ParseWavListInfo(s, s.Position + size - 4, acc);
                }
            }
            else if (id.Equals("id3 ", StringComparison.OrdinalIgnoreCase) && size > 10)
            {
                ParseId3v2(s, acc);
            }

            if (chunkEnd > s.Length) break;
            s.Position = chunkEnd;
        }

        if (byteRate > 0 && dataBytes > 0 && acc.DurationSeconds <= 0)
        {
            acc.DurationSeconds = (double)dataBytes / byteRate;
        }
    }

    private static void ParseWavListInfo(Stream s, long infoEnd, TagAccumulator acc)
    {
        Span<byte> sh = stackalloc byte[8];
        while (s.Position + 8 <= infoEnd)
        {
            if (s.ReadAtLeast(sh, 8, throwOnEndOfStream: false) < 8)
            {
                break;
            }
            string subId = Encoding.ASCII.GetString(sh[..4]);
            uint subLen = BinaryPrimitives.ReadUInt32LittleEndian(sh[4..8]);
            if (subLen == 0 || s.Position + subLen > infoEnd || subLen > 16384)
            {
                break;
            }

            long next = s.Position + subLen + (subLen & 1);
            byte[] buf = new byte[subLen];
            if (s.ReadAtLeast(buf, (int)subLen, throwOnEndOfStream: false) == (int)subLen)
            {
                string val = Encoding.UTF8.GetString(buf).Trim('\0', ' ');
                if (!string.IsNullOrEmpty(val))
                {
                    switch (subId)
                    {
                        case "INAM": if (string.IsNullOrWhiteSpace(acc.Title)) acc.Title = val; break;
                        case "IART": if (string.IsNullOrWhiteSpace(acc.Artist)) acc.Artist = val; break;
                        case "IPRD": if (string.IsNullOrWhiteSpace(acc.Album)) acc.Album = val; break;
                        case "IGNR": if (string.IsNullOrWhiteSpace(acc.Genre)) acc.Genre = val; break;
                        case "ICRD": if (acc.Year == 0) acc.Year = ParseLeadingInt(val, 4); break;
                        case "ITRK": if (acc.TrackNumber == 0) acc.TrackNumber = ParseSlashLeadingInt(val); break;
                    }
                }
            }
            if (next > infoEnd) break;
            s.Position = next;
        }
    }

    // -------------------------------------------------------------------------
    // 6. WMA / ASF (ASF_Header_Object -> Content & Extended Content Descriptors)
    // -------------------------------------------------------------------------
    private static void ParseAsfWma(Stream s, TagAccumulator acc)
    {
        Span<byte> hdr = stackalloc byte[30];
        if (s.ReadAtLeast(hdr, 30, throwOnEndOfStream: false) < 30)
        {
            return;
        }

        Guid rootGuid = new(hdr[..16]);
        if (rootGuid != AsfHeaderGuid)
        {
            return;
        }

        ulong totalHdrSize = BinaryPrimitives.ReadUInt64LittleEndian(hdr[16..24]);
        uint subObjects = BinaryPrimitives.ReadUInt32LittleEndian(hdr[24..28]);
        long hdrEnd = (long)Math.Min((ulong)s.Length, totalHdrSize);

        Span<byte> objHdr = stackalloc byte[24];
        Span<byte> fp = stackalloc byte[64];
        for (uint i = 0; i < Math.Min(subObjects, 64u) && s.Position + 24 <= hdrEnd; i++)
        {
            long objStart = s.Position;
            if (s.ReadAtLeast(objHdr, 24, throwOnEndOfStream: false) < 24)
            {
                break;
            }
            Guid objGuid = new(objHdr[..16]);
            ulong objSize = BinaryPrimitives.ReadUInt64LittleEndian(objHdr[16..24]);
            if (objSize < 24 || objSize > (ulong)(hdrEnd - objStart))
            {
                break;
            }

            long objEnd = objStart + (long)objSize;
            ulong rawPayloadLen = objSize - 24;

            if (objGuid == AsfFilePropertiesGuid && rawPayloadLen >= 64)
            {
                if (s.ReadAtLeast(fp, 64, throwOnEndOfStream: false) == 64)
                {
                    ulong playDur100Ns = BinaryPrimitives.ReadUInt64LittleEndian(fp[40..48]);
                    ulong prerollMs = BinaryPrimitives.ReadUInt64LittleEndian(fp[56..64]);
                    double sec = (playDur100Ns / 10_000_000.0) - (prerollMs / 1000.0);
                    if (sec > 0) acc.DurationSeconds = sec;
                }
            }
            else if (objGuid == AsfContentDescriptionGuid && rawPayloadLen is >= 10 and <= 131072)
            {
                int payloadLen = (int)rawPayloadLen;
                byte[] buf = new byte[payloadLen];
                if (s.ReadAtLeast(buf, payloadLen, throwOnEndOfStream: false) == payloadLen)
                {
                    ushort titleLen = BinaryPrimitives.ReadUInt16LittleEndian(buf.AsSpan(0, 2));
                    ushort authorLen = BinaryPrimitives.ReadUInt16LittleEndian(buf.AsSpan(2, 2));
                    int pos = 10;
                    if (titleLen > 0 && pos + titleLen <= buf.Length)
                    {
                        acc.Title = Encoding.Unicode.GetString(buf, pos, titleLen).Trim('\0', ' ');
                    }
                    pos += titleLen;
                    if (authorLen > 0 && pos + authorLen <= buf.Length)
                    {
                        acc.Artist = Encoding.Unicode.GetString(buf, pos, authorLen).Trim('\0', ' ');
                    }
                }
            }
            else if (objGuid == AsfExtendedContentGuid && rawPayloadLen is >= 2 and <= 524288)
            {
                int payloadLen = (int)rawPayloadLen;
                byte[] buf = new byte[payloadLen];
                if (s.ReadAtLeast(buf, payloadLen, throwOnEndOfStream: false) == payloadLen)
                {
                    ParseAsfExtendedDescriptors(buf, acc);
                }
            }

            s.Position = objEnd;
        }
    }

    private static void ParseAsfExtendedDescriptors(ReadOnlySpan<byte> buf, TagAccumulator acc)
    {
        int count = BinaryPrimitives.ReadUInt16LittleEndian(buf[..2]);
        int pos = 2;
        for (int i = 0; i < Math.Min(count, 256) && pos + 2 <= buf.Length; i++)
        {
            int nameLen = BinaryPrimitives.ReadUInt16LittleEndian(buf.Slice(pos, 2));
            pos += 2;
            if (pos + nameLen + 4 > buf.Length) break;

            string name = Encoding.Unicode.GetString(buf.Slice(pos, nameLen)).Trim('\0');
            pos += nameLen;

            ushort dataType = BinaryPrimitives.ReadUInt16LittleEndian(buf.Slice(pos, 2));
            ushort valLen = BinaryPrimitives.ReadUInt16LittleEndian(buf.Slice(pos + 2, 2));
            pos += 4;
            if (pos + valLen > buf.Length) break;

            ReadOnlySpan<byte> valSpan = buf.Slice(pos, valLen);
            pos += valLen;

            string strVal = dataType switch
            {
                0 => Encoding.Unicode.GetString(valSpan).Trim('\0', ' '),
                3 when valLen >= 4 => BinaryPrimitives.ReadUInt32LittleEndian(valSpan).ToString(CultureInfo.InvariantCulture),
                _ => ""
            };
            if (string.IsNullOrEmpty(strVal)) continue;

            switch (name.ToUpperInvariant())
            {
                case "WM/ALBUMTITLE": acc.Album = strVal; break;
                case "WM/ALBUMARTIST": acc.AlbumArtist = strVal; break;
                case "WM/COMPOSER": acc.Composer = strVal; break;
                case "WM/GENRE": acc.Genre = strVal; break;
                case "WM/YEAR": acc.Year = ParseLeadingInt(strVal, 4); break;
                case "WM/TRACKNUMBER": acc.TrackNumber = ParseSlashLeadingInt(strVal); break;
                case "WM/PARTOFSET": acc.DiscNumber = ParseSlashLeadingInt(strVal); break;
            }
        }
    }

    // -------------------------------------------------------------------------
    // Shared Tag Normalization, Filename Inference & Incremental Cache Storage
    // -------------------------------------------------------------------------
    private static void ApplyKeyValueTag(string upperKey, string val, TagAccumulator acc)
    {
        switch (upperKey)
        {
            case "TITLE":
                if (string.IsNullOrWhiteSpace(acc.Title)) acc.Title = val;
                break;
            case "ARTIST" or "PERFORMER":
                if (string.IsNullOrWhiteSpace(acc.Artist)) acc.Artist = val;
                break;
            case "ALBUMARTIST" or "ALBUM_ARTIST" or "ALBUM ARTIST":
                if (string.IsNullOrWhiteSpace(acc.AlbumArtist)) acc.AlbumArtist = val;
                break;
            case "ALBUM":
                if (string.IsNullOrWhiteSpace(acc.Album)) acc.Album = val;
                break;
            case "COMPOSER":
                if (string.IsNullOrWhiteSpace(acc.Composer)) acc.Composer = val;
                break;
            case "GENRE":
                if (string.IsNullOrWhiteSpace(acc.Genre)) acc.Genre = val;
                break;
            case "DATE" or "YEAR" or "ORIGINALYEAR" or "ORIGINALDATE":
                if (acc.Year == 0) acc.Year = ParseLeadingInt(val, 4);
                break;
            case "TRACKNUMBER" or "TRACK":
                if (acc.TrackNumber == 0) acc.TrackNumber = ParseSlashLeadingInt(val);
                break;
            case "DISCNUMBER" or "DISC":
                if (acc.DiscNumber == 0) acc.DiscNumber = ParseSlashLeadingInt(val);
                break;
        }
    }

    private static void ApplyFilenameFallbackIfMissing(string fullPath, TagAccumulator acc)
    {
        string fileStem = Path.GetFileNameWithoutExtension(fullPath).Trim();
        string parentDir = Path.GetFileName(Path.GetDirectoryName(fullPath) ?? "").Trim();

        // Parse optional leading track number (e.g. "04 - Rob Dougan - Clubbed to Death" or "04_Clubbed_to_Death")
        string rem = fileStem;
        int idx = 0;
        while (idx < rem.Length && char.IsDigit(rem[idx]))
        {
            idx++;
        }
        if (idx is >= 1 and <= 3 && idx < rem.Length && (rem[idx] is ' ' or '-' or '_' or '.'))
        {
            if (acc.TrackNumber == 0 && int.TryParse(rem[..idx], NumberStyles.Integer, CultureInfo.InvariantCulture, out int trk))
            {
                acc.TrackNumber = trk;
            }
            rem = rem[idx..].TrimStart(' ', '-', '_', '.');
        }

        if (string.IsNullOrWhiteSpace(acc.Title))
        {
            int dash = rem.IndexOf(" - ", StringComparison.Ordinal);
            if (dash > 0 && string.IsNullOrWhiteSpace(acc.Artist))
            {
                acc.Artist = rem[..dash].Replace('_', ' ').Trim();
                acc.Title = rem[(dash + 3)..].Replace('_', ' ').Trim();
            }
            else
            {
                acc.Title = rem.Replace('_', ' ').Trim();
            }
        }

        if (string.IsNullOrWhiteSpace(acc.Album) && !string.IsNullOrEmpty(parentDir) &&
            !parentDir.Equals("Music", StringComparison.OrdinalIgnoreCase))
        {
            acc.Album = parentDir;
        }
    }

    internal static string NormalizeGenre(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "";
        }

        string s = CleanTagString(raw);
        // Expand ID3v2 "(24)" or "(24)Soundtrack" genre references
        if (s.StartsWith('('))
        {
            int close = s.IndexOf(')');
            if (close > 1)
            {
                string inner = s[1..close];
                string tail = s[(close + 1)..].Trim();
                if (!string.IsNullOrEmpty(tail))
                {
                    return tail;
                }
                if (int.TryParse(inner, NumberStyles.Integer, CultureInfo.InvariantCulture, out int gIdx) &&
                    gIdx >= 0 && gIdx < Id3v1Genres.Length)
                {
                    return Id3v1Genres[gIdx];
                }
            }
        }
        else if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int bareIdx) &&
                 bareIdx >= 0 && bareIdx < Id3v1Genres.Length)
        {
            return Id3v1Genres[bareIdx];
        }

        return s;
    }

    private static string CleanTagString(string? s)
    {
        if (string.IsNullOrWhiteSpace(s))
        {
            return "";
        }
        return s.Replace('\0', ' ').Trim('\uFEFF', ' ', '\t', '\r', '\n');
    }

    private static int ReadSynchsafeInt28(ReadOnlySpan<byte> b) =>
        ((b[0] & 0x7F) << 21) |
        ((b[1] & 0x7F) << 14) |
        ((b[2] & 0x7F) << 7) |
        (b[3] & 0x7F);

    private static int ParseSlashLeadingInt(string s)
    {
        int slash = s.IndexOf('/');
        string part = slash >= 0 ? s[..slash] : s;
        return ParseLeadingInt(part, 4);
    }

    private static int ParseLeadingInt(string s, int maxDigits)
    {
        string trimmed = s.Trim();
        int len = 0;
        while (len < trimmed.Length && len < maxDigits && char.IsDigit(trimmed[len]))
        {
            len++;
        }
        return len > 0 && int.TryParse(trimmed[..len], NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)
            ? v
            : 0;
    }

    private static Dictionary<string, IndexedAudioTrack> LoadCacheMap(string cacheFilePath)
    {
        bool useDefaultSingleton = string.Equals(cacheFilePath, DefaultCacheFilePath, (OperatingSystem.IsLinux() || OperatingSystem.IsAndroid()) ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
        lock (CacheSync)
        {
            if (useDefaultSingleton && _inMemoryCache is not null)
            {
                return new Dictionary<string, IndexedAudioTrack>(_inMemoryCache, PathComparer);
            }

            var map = new Dictionary<string, IndexedAudioTrack>(PathComparer);
            try
            {
                if (File.Exists(cacheFilePath))
                {
                    string json = File.ReadAllText(cacheFilePath, Encoding.UTF8);
                    var persisted = JsonSerializer.Deserialize<PersistedIndexCache>(json);
                    if (persisted is { SchemaVersion: 1, Entries: not null })
                    {
                        foreach (var entry in persisted.Entries)
                        {
                            if (!string.IsNullOrWhiteSpace(entry.FilePath))
                            {
                                map[entry.FilePath] = entry;
                            }
                        }
                    }
                }
            }
            catch { }

            if (useDefaultSingleton)
            {
                _inMemoryCache = new Dictionary<string, IndexedAudioTrack>(map, PathComparer);
            }
            return map;
        }
    }

    private static void UpdateAndPersistCacheMap(
        string cacheFilePath,
        Dictionary<string, IndexedAudioTrack> workingMap,
        IEnumerable<IndexedAudioTrack> updatedEntries)
    {
        bool useDefaultSingleton = string.Equals(cacheFilePath, DefaultCacheFilePath, (OperatingSystem.IsLinux() || OperatingSystem.IsAndroid()) ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
        lock (CacheSync)
        {
            foreach (var entry in updatedEntries)
            {
                workingMap[entry.FilePath] = entry;
            }

            // Cap cache at 150,000 entries to prevent unbounded disk growth over years
            if (workingMap.Count > 150_000)
            {
                var keep = workingMap.Values.TakeLast(120_000).ToList();
                workingMap.Clear();
                foreach (var k in keep) workingMap[k.FilePath] = k;
            }

            if (useDefaultSingleton)
            {
                _inMemoryCache = new Dictionary<string, IndexedAudioTrack>(workingMap, PathComparer);
            }

            try
            {
                string? dir = Path.GetDirectoryName(cacheFilePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                var dto = new PersistedIndexCache
                {
                    SchemaVersion = 1,
                    Entries = workingMap.Values.ToList()
                };
                string tmp = $"{cacheFilePath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(dto), Encoding.UTF8);
                File.Move(tmp, cacheFilePath, overwrite: true);
            }
            catch { }
        }
    }
}
