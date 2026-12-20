using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MatrixCalmonical;

public enum PowerProfileMode
{
    Auto,
    Performance,
    Efficiency
}

public enum MonitorPanelOverride
{
    Auto,
    ForceOLED,
    ForceLCD
}

public enum SaverBehaviorMode
{
    Calm,
    Canonical
}

[JsonConverter(typeof(AudioSourceModeJsonConverter))]
public enum AudioSourceMode
{
    Off = 0,
    LocalMusicLibrary = 1,
    BundledCc0Stems = 2,
    ProceduralSynth = 3
}

internal sealed class AudioSourceModeJsonConverter : JsonConverter<AudioSourceMode>
{
    public override AudioSourceMode Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            string? raw = reader.GetString()?.Trim();
            return raw?.ToLowerInvariant() switch
            {
                "localmusiclibrary" or "localbyoa" => AudioSourceMode.LocalMusicLibrary,
                "bundledcc0stems" => AudioSourceMode.BundledCc0Stems,
                "proceduralsynth" => AudioSourceMode.ProceduralSynth,
                _ => AudioSourceMode.Off
            };
        }
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int num))
        {
            return num switch
            {
                1 or 4 => AudioSourceMode.LocalMusicLibrary,
                2 => AudioSourceMode.BundledCc0Stems,
                3 => AudioSourceMode.ProceduralSynth,
                _ => AudioSourceMode.Off
            };
        }
        return AudioSourceMode.Off;
    }

    public override void Write(Utf8JsonWriter writer, AudioSourceMode value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}

public enum LocalModeFilterKind
{
    AutoSoundtrackMatch = 0,
    Album = 1,
    Artist = 2,
    Genre = 3,
    PlaylistOrPath = 4,
    AllLibraryTracks = 5
}

public sealed class PresetMusicOverride
{
    public LocalModeFilterKind FilterKind { get; set; } = LocalModeFilterKind.AutoSoundtrackMatch;
    public string FilterValue { get; set; } = "";
    public string CatalogEntryId { get; set; } = "auto";
    public string Cc0StemId { get; set; } = "auto";
    public string LocalPathOverride { get; set; } = "";

    public bool IsDefaultAuto =>
        FilterKind == LocalModeFilterKind.AutoSoundtrackMatch &&
        string.IsNullOrWhiteSpace(FilterValue) &&
        (string.IsNullOrWhiteSpace(CatalogEntryId) || string.Equals(CatalogEntryId, "auto", StringComparison.OrdinalIgnoreCase)) &&
        (string.IsNullOrWhiteSpace(Cc0StemId) || string.Equals(Cc0StemId, "auto", StringComparison.OrdinalIgnoreCase)) &&
        string.IsNullOrWhiteSpace(LocalPathOverride);

    public PresetMusicOverride Clone() => new()
    {
        FilterKind = FilterKind,
        FilterValue = FilterValue ?? "",
        CatalogEntryId = CatalogEntryId ?? "auto",
        Cc0StemId = Cc0StemId ?? "auto",
        LocalPathOverride = LocalPathOverride ?? ""
    };
}

public sealed record PresetVisualDefaults(
    string Preset,
    string DisplayName,
    string DefaultFont,
    bool Volumetric,
    double SymbolSizeDip,
    double AnimationSpeed,
    double Density,
    double FallSpeed,
    double CycleSpeed,
    double RaindropLength,
    double BloomSize,
    double BloomStrength,
    double DitherMagnitude,
    double SlantDegrees,
    double ForwardSpeed,
    double RippleSpeed,
    double RippleIntensity,
    bool GlyphFlip = false);

public sealed class SaverConfig
{
    private const int CurrentConfigVersion = 4;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new AudioSourceModeJsonConverter(), new JsonStringEnumConverter() }
    };

    private static readonly JsonSerializerOptions PortableJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        Converters = { new AudioSourceModeJsonConverter(), new JsonStringEnumConverter() }
    };

    private static readonly HashSet<string> KnownPortableJsonKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        nameof(ConfigVersion),
        nameof(BehaviorMode),
        nameof(Preset),
        nameof(FontOverride),
        nameof(Renderer),
        nameof(SymbolSizeDip),
        nameof(AnimationSpeed),
        nameof(Density),
        nameof(FallSpeed),
        nameof(UseCustomColor),
        nameof(PowerMode),
        nameof(AudioMode)
    };

    public int ConfigVersion { get; set; } = CurrentConfigVersion;
    public bool FirstRunCompleted { get; set; } = false;
    public SaverBehaviorMode BehaviorMode { get; set; } = SaverBehaviorMode.Calm;
    public string Preset { get; set; } = "operator";
    public string FontOverride { get; set; } = "";
    public string Renderer { get; set; } = "regl";

    public double SymbolSizeDip { get; set; } = 9.0;
    public double AnimationSpeed { get; set; } = 1.0;
    public double Density { get; set; } = 0.50;
    public double FallSpeed { get; set; } = 0.20;
    public double CycleSpeed { get; set; } = 0.0030;
    public double RaindropLength { get; set; } = 1.5;
    public double BloomSize { get; set; } = 0.38;
    public double BloomStrength { get; set; } = 0.28;
    public double DitherMagnitude { get; set; } = 0.08;
    public double SlantDegrees { get; set; } = 0.0;
    public bool GlyphFlip { get; set; } = false;
    public double ForwardSpeed { get; set; } = 0.08;
    public double RippleSpeed { get; set; } = 0.08;
    public double RippleIntensity { get; set; } = 0.24;
    public double MasterOpacity { get; set; } = 1.0;

    public bool UseCustomColor { get; set; } = false;
    public double CustomHueDegrees { get; set; } = 120.0;
    public double CustomSaturation { get; set; } = 0.90;

    public PowerProfileMode PowerMode { get; set; } = PowerProfileMode.Auto;
    public int BlankAfterMinutes { get; set; } = 0;

    public int OledOrbitXPx { get; set; } = 28;
    public int OledOrbitYPx { get; set; } = 20;
    public int OledOrbitPeriodSec { get; set; } = 180;

    public Dictionary<string, MonitorPanelOverride> MonitorOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // --- 100% Local Audio, Tag-Indexed Music Library & WASAPI Beat-Reactivity (Off by default) ---
    public AudioSourceMode AudioMode { get; set; } = AudioSourceMode.Off;
    public bool LockGlobalMusicSelection { get; set; } = false;
    public PresetMusicOverride GlobalMusicOverride { get; set; } = new();
    public Dictionary<string, PresetMusicOverride> PresetMusicOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public double AudioVolume { get; set; } = 0.55;
    public bool RespectExistingAudio { get; set; } = true;
    public bool AudioReactiveRain { get; set; } = false;
    public double AudioReactivityStrength { get; set; } = 0.50;
    public bool ShowNowPlayingHud { get; set; } = false;
    public string LocalAudioPath { get; set; } = "";
    public bool ShuffleLocalAudio { get; set; } = true;

    private static string GetAppDataRoot()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (!string.IsNullOrWhiteSpace(appData))
        {
            return appData;
        }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            return Path.Combine(userProfile, "AppData", "Roaming");
        }

        return Path.GetTempPath();
    }

    internal static string? TestConfigFilePathOverride { get; set; }

    public static string ConfigFilePath =>
        !string.IsNullOrWhiteSpace(TestConfigFilePathOverride)
            ? TestConfigFilePathOverride
            : Path.Combine(
                GetAppDataRoot(),
                "MatrixCalmonical",
                "config.json");

    internal static string LegacyConfigFilePath =>
        Path.Combine(
            GetAppDataRoot(),
            "MatrixCanonical",
            "config.json");

    public static readonly IReadOnlyList<PresetVisualDefaults> CanonicalPresets =
    [
        // Core Film Trilogy & Resurrections
        new("operator",           "The Matrix (1999) — Operator",                       "matrixcode",     false,  9.0, 1.00, 0.50, 0.200, 0.0030, 1.50, 0.38, 0.28, 0.08,   0.0, 0.08, 0.080, 0.24),
        new("classic",            "The Matrix Reloaded (2003) — Classic",               "matrixcode",     false, 12.0, 1.00, 0.50, 0.100, 0.0100, 0.75, 0.32, 0.26, 0.08,   0.0, 0.08, 0.080, 0.24),
        new("3d",                 "The Matrix Reloaded (2003) — 3D Volumetric",         "matrixcode",     true,   6.5, 1.00, 0.55, 0.125, 0.0075, 0.30, 0.35, 0.35, 0.08,   0.0, 0.06, 0.080, 0.24),
        new("megacity",           "The Matrix Revolutions (2003) — Megacity",           "megacity",       false, 24.0, 0.50, 0.50, 0.150, 0.0150, 0.75, 0.36, 0.38, 0.08,   0.0, 0.08, 0.080, 0.24),
        new("resurrections",      "The Matrix Resurrections (2021)",                    "resurrections",  false, 13.5, 1.00, 0.50, 0.100, 0.0100, 0.75, 0.36, 0.38, 0.08,   0.0, 0.08, 0.080, 0.24),

        // The Animatrix (2003) Collection
        new("second_renaissance", "The Animatrix — Second Renaissance (01 Archive)",    "coptic",         false, 22.0, 1.00, 0.55, 0.035, 0.0035, 0.65, 0.35, 0.32, 0.08,   0.0, 0.08, 0.045, 0.24),
        new("beyond",             "The Animatrix — Beyond (Haunted Glitch)",            "huberfishD",     false, 18.0, 1.00, 0.50, 0.040, 0.0045, 0.85, 0.38, 0.30, 0.08,   0.0, 0.08, 0.055, 0.24),
        new("detective_noir",     "The Animatrix — Detective Story (Monochrome Noir)",  "matrixcode",     false, 11.5, 1.00, 0.52, 0.140, 0.0080, 0.95, 0.30, 0.25, 0.08,  12.0, 0.08, 0.080, 0.22, GlyphFlip: true),

        // Older Matrix Lore & Upstream Rezmason/matrix Variants
        new("nightmare",          "Older Matrix — Nightmare (Gothic Lightning)",        "gothic",         false, 16.0, 1.00, 0.65, 0.450, 0.1200, 0.50, 0.36, 0.40, 0.08,  22.5, 0.08, 0.080, 0.24),
        new("paradise",           "Older Matrix — Paradise (Radial Coptic Gold)",       "coptic",         false, 24.0, 1.00, 0.55, 0.020, 0.0025, 0.40, 0.32, 0.30, 0.08,   0.0, 0.08, 0.032, 0.22),
        new("trinity",            "Resurrections 3D — Trinity (Gold Metal Glints)",     "resurrections",  true,  10.5, 1.00, 0.55, 0.110, 0.0045, 0.30, 0.35, 0.34, 0.08,   0.0, 0.06, 0.080, 0.24),
        new("morpheus",           "Resurrections 3D — Morpheus (Crimson Mesh Glints)",  "resurrections",  true,  10.5, 1.00, 0.55, 0.110, 0.0055, 0.40, 0.35, 0.34, 0.08,   0.0, 0.04, 0.080, 0.24),
        new("bugs",               "Resurrections 3D — Bugs (Amber & Cyan Glints)",      "resurrections",  true,  10.5, 1.00, 0.55, 0.110, 0.0045, 0.30, 0.35, 0.34, 0.08,   0.0, 0.10, 0.080, 0.24),
        new("palimpsest",         "Upstream Variant — Palimpsest (Furious Angels)",     "huberfishA",     false, 20.0, 1.00, 0.55, 0.180, 0.0100, 1.20, 0.34, 0.20, 0.08, -11.2, 0.08, 0.080, 0.24),
        new("twilight",           "Upstream Variant — Twilight (Violet Dusk Cipher)",   "huberfishD",     false, 18.0, 1.00, 0.52, 0.050, 0.0100, 0.90, 0.32, 0.12, 0.08,   0.0, 0.08, 0.080, 0.24),
        new("neomatrixology",     "Upstream Variant — NeoMatrixology (Minimalist Gold)","neomatrixology", false, 22.0, 0.80, 0.52, 0.120, 0.0100, 0.75, 0.34, 0.32, 0.08,   0.0, 0.08, 0.080, 0.24),
    ];

    public static readonly IReadOnlyList<PresetVisualDefaults> UpstreamCanonicalPresets =
    [
        // 1:1 Authentic Film / Upstream Rezmason/matrix Pacing, Density & CRT Bloom
        new("operator",           "The Matrix (1999) — Operator",                       "matrixcode",     false, 16.0, 1.00, 1.00, 0.600, 0.0100, 1.50, 0.60, 0.75, 0.05,   0.0, 0.25, 0.200, 0.75),
        new("classic",            "The Matrix Reloaded (2003) — Classic",               "matrixcode",     false, 20.0, 1.00, 1.00, 0.300, 0.0300, 0.75, 0.40, 0.70, 0.05,   0.0, 0.25, 0.200, 0.75),
        new("3d",                 "The Matrix Reloaded (2003) — 3D Volumetric",         "matrixcode",     true,  13.5, 1.00, 1.00, 0.500, 0.0300, 0.30, 0.40, 0.70, 0.05,   0.0, 0.25, 0.200, 0.75),
        new("megacity",           "The Matrix Revolutions (2003) — Megacity",           "megacity",       false, 36.0, 0.50, 1.00, 0.300, 0.0300, 0.75, 0.40, 0.70, 0.05,   0.0, 0.25, 0.200, 0.75),
        new("resurrections",      "The Matrix Resurrections (2021)",                    "resurrections",  false, 24.0, 1.00, 1.00, 0.300, 0.0300, 0.75, 0.40, 0.70, 0.05,   0.0, 0.25, 0.200, 0.75),

        new("second_renaissance", "The Animatrix — Second Renaissance (01 Archive)",    "coptic",         false, 28.0, 1.00, 1.00, 0.080, 0.0080, 0.65, 0.45, 0.75, 0.05,   0.0, 0.25, 0.120, 0.75),
        new("beyond",             "The Animatrix — Beyond (Haunted Glitch)",            "huberfishD",     false, 26.0, 1.00, 1.00, 0.090, 0.0120, 0.85, 0.50, 0.65, 0.05,   0.0, 0.25, 0.140, 0.75),
        new("detective_noir",     "The Animatrix — Detective Story (Monochrome Noir)",  "matrixcode",     false, 18.0, 1.00, 1.00, 0.380, 0.0250, 0.95, 0.35, 0.45, 0.06,  12.0, 0.25, 0.200, 0.75, GlyphFlip: true),

        new("nightmare",          "Older Matrix — Nightmare (Gothic Lightning)",        "gothic",         false, 28.0, 1.00, 1.00, 1.200, 0.3500, 0.50, 0.40, 0.70, 0.05,  22.5, 0.25, 0.200, 0.75),
        new("paradise",           "Older Matrix — Paradise (Radial Coptic Gold)",       "coptic",         false, 36.0, 1.00, 1.00, 0.020, 0.0050, 0.40, 0.40, 1.00, 0.05,   0.0, 0.25, 0.100, 0.75),
        new("trinity",            "Resurrections 3D — Trinity (Gold Metal Glints)",     "resurrections",  true,  18.0, 1.00, 0.75, 0.300, 0.0100, 0.30, 0.40, 0.70, 0.05,   0.0, 0.20, 0.200, 0.75),
        new("morpheus",           "Resurrections 3D — Morpheus (Crimson Mesh Glints)",  "resurrections",  true,  18.0, 1.00, 0.75, 0.300, 0.0150, 0.40, 0.40, 0.70, 0.05,   0.0, 0.10, 0.200, 0.75),
        new("bugs",               "Resurrections 3D — Bugs (Amber & Cyan Glints)",      "resurrections",  true,  18.0, 1.00, 0.75, 0.300, 0.0100, 0.30, 0.40, 0.70, 0.05,   0.0, 0.40, 0.200, 0.75),
        new("palimpsest",         "Upstream Variant — Palimpsest (Furious Angels)",     "huberfishA",     false, 34.0, 1.00, 1.00, 0.500, 0.0300, 1.20, 0.40, 0.20, 0.05, -11.2, 0.25, 0.200, 0.75),
        new("twilight",           "Upstream Variant — Twilight (Violet Dusk Cipher)",   "huberfishD",     false, 28.0, 1.00, 1.00, 0.100, 0.0300, 0.90, 0.40, 0.10, 0.05,   0.0, 0.25, 0.200, 0.75),
        new("neomatrixology",     "Upstream Variant — NeoMatrixology (Minimalist Gold)","neomatrixology", false, 34.0, 0.80, 1.00, 0.300, 0.0300, 0.75, 0.40, 0.70, 0.05,   0.0, 0.25, 0.200, 0.75),
    ];

    public static readonly IReadOnlyList<string> AvailableFonts =
    [
        "",
        "matrixcode",
        "megacity",
        "resurrections",
        "gothic",
        "coptic",
        "neomatrixology",
        "huberfishA",
        "huberfishD"
    ];

    public static PresetVisualDefaults GetPresetDefaults(string preset, SaverBehaviorMode behaviorMode = SaverBehaviorMode.Calm)
    {
        var table = behaviorMode == SaverBehaviorMode.Canonical
            ? UpstreamCanonicalPresets
            : CanonicalPresets;
        return table.FirstOrDefault(p => string.Equals(p.Preset, preset, StringComparison.OrdinalIgnoreCase))
            ?? table[0];
    }

    public void ApplyPresetDefaults(string preset)
    {
        var mode = Enum.IsDefined(BehaviorMode) ? BehaviorMode : SaverBehaviorMode.Calm;
        BehaviorMode = mode;
        var d = GetPresetDefaults(preset, mode);
        Preset = d.Preset;
        FontOverride = "";
        SymbolSizeDip = d.SymbolSizeDip;
        AnimationSpeed = d.AnimationSpeed;
        Density = d.Density;
        FallSpeed = d.FallSpeed;
        CycleSpeed = d.CycleSpeed;
        RaindropLength = d.RaindropLength;
        BloomSize = d.BloomSize;
        BloomStrength = d.BloomStrength;
        DitherMagnitude = d.DitherMagnitude;
        SlantDegrees = d.SlantDegrees;
        GlyphFlip = d.GlyphFlip;
        ForwardSpeed = d.ForwardSpeed;
        RippleSpeed = d.RippleSpeed;
        RippleIntensity = d.RippleIntensity;
    }

    public static SaverConfig Load() => LoadWithLegacyFallback(ConfigFilePath, LegacyConfigFilePath);

    internal static SaverConfig LoadWithLegacyFallback(string primaryPath, string legacyPath)
    {
        if (!string.IsNullOrWhiteSpace(primaryPath) &&
            !File.Exists(primaryPath) &&
            !string.IsNullOrWhiteSpace(legacyPath) &&
            File.Exists(legacyPath))
        {
            var migrated = LoadFromPath(legacyPath);
            try { migrated.SaveToPath(primaryPath); } catch { }
            return migrated;
        }
        return LoadFromPath(primaryPath);
    }

    internal static SaverConfig LoadFromPath(string path)
    {
        bool sawCorruptJson = false;
        try
        {
            if (!string.IsNullOrWhiteSpace(path))
            {
                string? json = null;
                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        if (!File.Exists(path))
                        {
                            break;
                        }
                        json = File.ReadAllText(path, Encoding.UTF8);
                        break;
                    }
                    catch (Exception ex) when (
                        attempt < 5 &&
                        ((ex is IOException && ex is not FileNotFoundException && ex is not DirectoryNotFoundException) ||
                         ex is UnauthorizedAccessException))
                    {
                        // Transient sharing violation (OneDrive sync, Defender scan, concurrent /c Save); back off and retry.
                        Thread.Sleep(40 * (attempt + 1));
                    }
                }

                if (json is not null)
                {
                    int diskVersion = 1;
                    using (var doc = JsonDocument.Parse(json))
                    {
                        if (doc.RootElement.ValueKind != JsonValueKind.Object)
                        {
                            throw new JsonException("Root config element must be a JSON object.");
                        }
                        if (doc.RootElement.TryGetProperty("ConfigVersion", out var vProp) &&
                            vProp.TryGetInt32(out int parsedVer))
                        {
                            diskVersion = parsedVer;
                        }
                    }

                    var cfg = JsonSerializer.Deserialize<SaverConfig>(json, JsonOptions);
                    if (cfg is not null)
                    {
                        cfg.MonitorOverrides = NormalizeMonitorOverrides(cfg.MonitorOverrides);
                        cfg.PresetMusicOverrides = NormalizePresetMusicOverrides(cfg.PresetMusicOverrides);
                        if (diskVersion < 3)
                        {
                            cfg.ApplyPresetDefaults(cfg.Preset);
                        }
                        if (diskVersion < CurrentConfigVersion)
                        {
                            cfg.ConfigVersion = CurrentConfigVersion;
                            try
                            {
                                cfg.SaveToPath(path);
                            }
                            catch
                            {
                                // Persisting the migration is best-effort; never discard the user's settings over it.
                                cfg.Sanitize();
                            }
                        }
                        else
                        {
                            cfg.Sanitize();
                        }
                        return cfg;
                    }
                }
            }
        }
        catch (JsonException)
        {
            sawCorruptJson = true;
        }
        catch
        {
            // Fall back to canonical defaults if config file is inaccessible
        }

        var def = new SaverConfig();
        def.Sanitize();

        if (sawCorruptJson && !string.IsNullOrWhiteSpace(path))
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Move(path, path + ".corrupt", overwrite: true);
                }
                def.SaveToPath(path);
            }
            catch { }
        }

        return def;
    }

    public void Save() => SaveToPath(ConfigFilePath);

    internal void SaveToPath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Sanitize();
        string fullPath = Path.GetFullPath(path);
        string? dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string tempPath = $"{fullPath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        string json = JsonSerializer.Serialize(this, JsonOptions);
        try
        {
            File.WriteAllText(tempPath, json, Encoding.UTF8);
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    File.Move(tempPath, fullPath, overwrite: true);
                    break;
                }
                catch (Exception ex) when (attempt < 5 && ex is IOException or UnauthorizedAccessException)
                {
                    // Transient sharing violation (concurrent reader, AV scanner, cloud sync); back off and retry.
                    Thread.Sleep(40 * (attempt + 1));
                }
            }
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { }
            }
        }
    }

    public SaverConfig Clone()
    {
        var copy = (SaverConfig)MemberwiseClone();
        copy.MonitorOverrides = new Dictionary<string, MonitorPanelOverride>(MonitorOverrides, StringComparer.OrdinalIgnoreCase);
        copy.GlobalMusicOverride = (GlobalMusicOverride ?? new PresetMusicOverride()).Clone();
        var pmCopy = new Dictionary<string, PresetMusicOverride>(StringComparer.OrdinalIgnoreCase);
        if (PresetMusicOverrides is not null)
        {
            foreach (var (k, v) in PresetMusicOverrides)
            {
                if (!string.IsNullOrWhiteSpace(k) && v is not null)
                {
                    pmCopy[k] = v.Clone();
                }
            }
        }
        copy.PresetMusicOverrides = pmCopy;
        return copy;
    }

    /// <summary>
    /// Builds a deterministic suggested filename for exporting a shareable MatrixCalmonical JSON profile.
    /// </summary>
    public string BuildSuggestedProfileFileName()
    {
        Sanitize();
        string modeSlug = BehaviorMode == SaverBehaviorMode.Canonical ? "canonical" : "calm";
        return $"MatrixCalmonical-{Preset}-{modeSlug}.json";
    }

    /// <summary>
    /// Exports a cross-platform portable JSON profile with all machine-local filesystem paths and hardware monitor IDs stripped
    /// so profiles can be shared safely across Windows, macOS, Linux, Android, and iOS with zero PII leakage.
    /// </summary>
    public string ExportPortableProfileJson()
    {
        var portable = Clone();
        portable.Sanitize();
        portable.FirstRunCompleted = true;
        portable.LocalAudioPath = "";
        portable.MonitorOverrides.Clear();
        portable.GlobalMusicOverride = StripLocalPathsFromOverride(portable.GlobalMusicOverride);

        var cleanedMap = new Dictionary<string, PresetMusicOverride>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, ov) in portable.PresetMusicOverrides)
        {
            var stripped = StripLocalPathsFromOverride(ov);
            if (!stripped.IsDefaultAuto)
            {
                cleanedMap[k] = stripped;
            }
        }
        portable.PresetMusicOverrides = cleanedMap;
        return JsonSerializer.Serialize(portable, PortableJsonOptions);
    }

    private static PresetMusicOverride StripLocalPathsFromOverride(PresetMusicOverride? ov)
    {
        var cleaned = SanitizeMusicOverride(ov);
        if (cleaned.FilterKind == LocalModeFilterKind.PlaylistOrPath)
        {
            cleaned.FilterKind = LocalModeFilterKind.AutoSoundtrackMatch;
            cleaned.FilterValue = "";
        }
        cleaned.LocalPathOverride = "";
        return cleaned;
    }

    /// <summary>
    /// Parses and sanitizes an imported JSON profile (accepting both Windows PascalCase and Unix/Mobile camelCase JSON),
    /// while preserving the host machine's existing local music root and per-monitor hardware overrides when omitted.
    /// </summary>
    public static bool TryImportPortableProfileJson(
        string? json,
        SaverConfig? hostBaseline,
        out SaverConfig imported,
        out string errorMessage)
    {
        imported = hostBaseline?.Clone() ?? new SaverConfig();
        errorMessage = "";

        if (string.IsNullOrWhiteSpace(json))
        {
            errorMessage = "Profile file is empty.";
            return false;
        }

        if (json.Length > 256 * 1024)
        {
            errorMessage = "Profile file exceeds maximum allowed size (256 KB).";
            return false;
        }

        try
        {
            var docOpts = new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            };
            using (var doc = JsonDocument.Parse(json, docOpts))
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    errorMessage = "Profile JSON root must be a JSON object.";
                    return false;
                }

                bool hasRecognizedField = false;
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (KnownPortableJsonKeys.Contains(prop.Name))
                    {
                        hasRecognizedField = true;
                        break;
                    }
                }

                if (!hasRecognizedField)
                {
                    errorMessage = "JSON file does not contain any recognized MatrixCalmonical profile fields.";
                    return false;
                }
            }

            var parsed = JsonSerializer.Deserialize<SaverConfig>(json, PortableJsonOptions);
            if (parsed is null)
            {
                errorMessage = "Unable to deserialize MatrixCalmonical profile.";
                return false;
            }

            parsed.MonitorOverrides = NormalizeMonitorOverrides(parsed.MonitorOverrides);
            parsed.PresetMusicOverrides = NormalizePresetMusicOverrides(parsed.PresetMusicOverrides);
            parsed.Sanitize();

            if (hostBaseline is not null)
            {
                parsed.FirstRunCompleted = hostBaseline.FirstRunCompleted || parsed.FirstRunCompleted;
                if (string.IsNullOrWhiteSpace(parsed.LocalAudioPath) && !string.IsNullOrWhiteSpace(hostBaseline.LocalAudioPath))
                {
                    parsed.LocalAudioPath = hostBaseline.LocalAudioPath;
                }
                if (parsed.MonitorOverrides.Count == 0 && hostBaseline.MonitorOverrides.Count > 0)
                {
                    parsed.MonitorOverrides = new Dictionary<string, MonitorPanelOverride>(
                        hostBaseline.MonitorOverrides,
                        StringComparer.OrdinalIgnoreCase);
                }
            }

            imported = parsed;
            return true;
        }
        catch (JsonException jex)
        {
            errorMessage = $"Invalid JSON syntax: {jex.Message}";
            return false;
        }
        catch (Exception ex)
        {
            errorMessage = $"Unable to import profile: {ex.Message}";
            return false;
        }
    }

    internal static Dictionary<string, PresetMusicOverride> NormalizePresetMusicOverrides(
        IReadOnlyDictionary<string, PresetMusicOverride>? source)
    {
        var result = new Dictionary<string, PresetMusicOverride>(StringComparer.OrdinalIgnoreCase);
        if (source is null)
        {
            return result;
        }

        foreach (var (key, val) in source)
        {
            if (string.IsNullOrWhiteSpace(key) || val is null)
            {
                continue;
            }
            if (!CanonicalPresets.Any(p => string.Equals(p.Preset, key, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            var cleaned = SanitizeMusicOverride(val);
            if (!cleaned.IsDefaultAuto)
            {
                result[key.ToLowerInvariant()] = cleaned;
            }
        }
        return result;
    }

    internal static PresetMusicOverride SanitizeMusicOverride(PresetMusicOverride? raw)
    {
        if (raw is null)
        {
            return new PresetMusicOverride();
        }

        var kind = Enum.IsDefined(raw.FilterKind) ? raw.FilterKind : LocalModeFilterKind.AutoSoundtrackMatch;
        string filterVal = (raw.FilterValue ?? "").Trim();

        string catId = string.IsNullOrWhiteSpace(raw.CatalogEntryId) ? "auto" : raw.CatalogEntryId.Trim();
        if (!string.Equals(catId, "auto", StringComparison.OrdinalIgnoreCase) &&
            !OfficialSoundtrackCatalog.Entries.Any(e => string.Equals(e.Id, catId, StringComparison.OrdinalIgnoreCase)))
        {
            catId = "auto";
        }

        string stem = string.IsNullOrWhiteSpace(raw.Cc0StemId) ? "auto" : raw.Cc0StemId.Trim();
        if (!string.Equals(stem, "auto", StringComparison.OrdinalIgnoreCase) &&
            !OfficialSoundtrackCatalog.Cc0Stems.Any(s => string.Equals(s.Id, stem, StringComparison.OrdinalIgnoreCase)))
        {
            stem = "auto";
        }

        string localPath = (raw.LocalPathOverride ?? "").Trim();
        if (kind is LocalModeFilterKind.Album or LocalModeFilterKind.Artist or LocalModeFilterKind.Genre &&
            string.IsNullOrEmpty(filterVal))
        {
            kind = LocalModeFilterKind.AutoSoundtrackMatch;
        }
        if (kind == LocalModeFilterKind.PlaylistOrPath && string.IsNullOrEmpty(localPath) && string.IsNullOrEmpty(filterVal))
        {
            kind = LocalModeFilterKind.AutoSoundtrackMatch;
        }

        return new PresetMusicOverride
        {
            FilterKind = kind,
            FilterValue = filterVal,
            CatalogEntryId = catId,
            Cc0StemId = stem,
            LocalPathOverride = localPath
        };
    }

    /// <summary>
    /// System.Text.Json replaces the property-initialized dictionary with a default (case-sensitive) one and accepts
    /// undefined numeric enum values; rebuild with the canonical comparer and drop invalid / no-op entries.
    /// </summary>
    internal static Dictionary<string, MonitorPanelOverride> NormalizeMonitorOverrides(
        IReadOnlyDictionary<string, MonitorPanelOverride>? source)
    {
        var result = new Dictionary<string, MonitorPanelOverride>(StringComparer.OrdinalIgnoreCase);
        if (source is null)
        {
            return result;
        }

        foreach (var (key, value) in source)
        {
            if (string.IsNullOrWhiteSpace(key) ||
                !Enum.IsDefined(value) ||
                value == MonitorPanelOverride.Auto)
            {
                continue;
            }
            result[key] = value;
        }
        return result;
    }

    internal static double ClampFinite(double value, double min, double max, double fallback) =>
        double.IsNaN(value) || double.IsInfinity(value)
            ? Math.Clamp(fallback, min, max)
            : Math.Clamp(value, min, max);

    public void Sanitize()
    {
        if (!Enum.IsDefined(BehaviorMode))
        {
            BehaviorMode = SaverBehaviorMode.Calm;
        }

        if (!CanonicalPresets.Any(p => string.Equals(p.Preset, Preset, StringComparison.OrdinalIgnoreCase)))
        {
            Preset = "operator";
        }
        else
        {
            Preset = GetPresetDefaults(Preset, BehaviorMode).Preset;
        }

        if (!string.IsNullOrEmpty(FontOverride) && !AvailableFonts.Contains(FontOverride, StringComparer.Ordinal))
        {
            FontOverride = "";
        }

        var presetDefaults = GetPresetDefaults(Preset, BehaviorMode);
        ConfigVersion = CurrentConfigVersion;
        Renderer = string.Equals(Renderer, "webgpu", StringComparison.OrdinalIgnoreCase) ? "webgpu" : "regl";
        SymbolSizeDip = ClampFinite(SymbolSizeDip, 5.0, 64.0, presetDefaults.SymbolSizeDip);
        AnimationSpeed = ClampFinite(AnimationSpeed, 0.10, 3.00, presetDefaults.AnimationSpeed);
        Density = ClampFinite(Density, 0.15, 2.50, presetDefaults.Density);
        FallSpeed = ClampFinite(FallSpeed, 0.005, 3.00, presetDefaults.FallSpeed);
        CycleSpeed = ClampFinite(CycleSpeed, 0.0005, 0.50, presetDefaults.CycleSpeed);
        RaindropLength = ClampFinite(RaindropLength, 0.10, 5.00, presetDefaults.RaindropLength);
        BloomSize = ClampFinite(BloomSize, 0.0, 1.0, presetDefaults.BloomSize);
        BloomStrength = ClampFinite(BloomStrength, 0.0, 1.0, presetDefaults.BloomStrength);
        DitherMagnitude = ClampFinite(DitherMagnitude, 0.0, 0.50, presetDefaults.DitherMagnitude);
        SlantDegrees = ClampFinite(SlantDegrees, -90.0, 90.0, presetDefaults.SlantDegrees);
        ForwardSpeed = ClampFinite(ForwardSpeed, 0.0, 2.00, presetDefaults.ForwardSpeed);
        RippleSpeed = ClampFinite(RippleSpeed, 0.0, 1.00, presetDefaults.RippleSpeed);
        RippleIntensity = ClampFinite(RippleIntensity, 0.0, 1.00, presetDefaults.RippleIntensity);
        MasterOpacity = ClampFinite(MasterOpacity, 0.05, 1.0, 1.0);

        CustomHueDegrees = ClampFinite(CustomHueDegrees, 0.0, 360.0, 120.0);
        CustomSaturation = ClampFinite(CustomSaturation, 0.0, 1.0, 0.90);
        BlankAfterMinutes = Math.Clamp(BlankAfterMinutes, 0, 240);

        OledOrbitXPx = Math.Clamp(OledOrbitXPx, 0, 120);
        OledOrbitYPx = Math.Clamp(OledOrbitYPx, 0, 90);
        OledOrbitPeriodSec = Math.Clamp(OledOrbitPeriodSec, 30, 900);

        if (!Enum.IsDefined(AudioMode))
        {
            AudioMode = AudioSourceMode.Off;
        }
        AudioVolume = ClampFinite(AudioVolume, 0.0, 1.0, 0.55);
        AudioReactivityStrength = ClampFinite(AudioReactivityStrength, 0.10, 1.0, 0.50);
        LocalAudioPath = (LocalAudioPath ?? "").Trim();
        GlobalMusicOverride = SanitizeMusicOverride(GlobalMusicOverride);
        PresetMusicOverrides = NormalizePresetMusicOverrides(PresetMusicOverrides);
    }
}
