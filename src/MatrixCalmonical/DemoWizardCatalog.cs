using System.Globalization;

namespace MatrixCalmonical;

public enum ConfigSurfaceMode
{
    WelcomeChoice,
    InteractiveWizard,
    ManualStudio
}

public enum WizardStepId
{
    Pacing = 0,
    PresetWorld = 1,
    ScaleAndGlow = 2,
    ColorAndGlyphs = 3,
    OledAndPower = 4,
    AudioAndSoundtrack = 5,
    Summary = 6
}

public sealed record WizardChoiceCard(
    string Id,
    string Title,
    string Subtitle,
    string Badge = "",
    string Category = "All");

public sealed class DemoWizardState
{
    public WizardStepId CurrentStep { get; set; } = WizardStepId.Pacing;
    public string PacingId { get; set; } = "calm_default";
    public string PresetCategoryFilter { get; set; } = "All";
    public string PresetId { get; set; } = "operator";
    public string ScaleGlowId { get; set; } = "calibrated_default";
    public string ColorId { get; set; } = "preset_authentic";
    public string FontOverride { get; set; } = "";
    public bool? MirrorGlyphsOverride { get; set; }
    public string OledPowerId { get; set; } = "auto_smart";
    public int BlankMinutes { get; set; } = 0;
    public string AudioChoiceId { get; set; } = "silent_off";
    public bool AudioReactiveRain { get; set; } = false;
    public bool ShowNowPlayingHud { get; set; } = false;

    public static DemoWizardState FromConfig(SaverConfig cfg)
    {
        cfg.Sanitize();
        string pacing = cfg.BehaviorMode == SaverBehaviorMode.Canonical
            ? (cfg.AnimationSpeed >= 1.25 ? "overclocked_surge" : "canonical_film")
            : (cfg.AnimationSpeed <= 0.78 ? "zen_stillness" : "calm_default");

        string color = "preset_authentic";
        if (cfg.UseCustomColor)
        {
            color = cfg.CustomSaturation <= 0.20 ? "silver_ink"
                : cfg.CustomHueDegrees is >= 128 and <= 160 ? "phosphor_1999"
                : cfg.CustomHueDegrees is >= 90 and < 128 ? "reloaded_green"
                : cfg.CustomHueDegrees is >= 25 and <= 65 ? "amber_terminal"
                : cfg.CustomHueDegrees is >= 165 and <= 210 ? "cyber_cyan"
                : "red_pill";
        }

        string oledPower = cfg.PowerMode switch
        {
            PowerProfileMode.Performance => "max_hz_perf",
            PowerProfileMode.Efficiency => "eco_whisper",
            _ => "auto_smart"
        };

        string audioChoice = cfg.AudioMode switch
        {
            AudioSourceMode.OfficialCloudSoundtrack => cfg.CloudProvider is CloudMusicProvider.YouTubeMusic or CloudMusicProvider.YouTube
                ? "ytmusic_official"
                : "spotify_official",
            AudioSourceMode.BundledCc0Stems => "cc0_suite",
            AudioSourceMode.ProceduralSynth => "procedural_synth",
            AudioSourceMode.LocalByoa => "local_byoa",
            _ => "silent_off"
        };

        return new DemoWizardState
        {
            CurrentStep = WizardStepId.Pacing,
            PacingId = pacing,
            PresetId = cfg.Preset,
            ScaleGlowId = "calibrated_default",
            ColorId = color,
            FontOverride = cfg.FontOverride,
            MirrorGlyphsOverride = null,
            OledPowerId = oledPower,
            BlankMinutes = cfg.BlankAfterMinutes,
            AudioChoiceId = audioChoice,
            AudioReactiveRain = cfg.AudioReactiveRain,
            ShowNowPlayingHud = cfg.ShowNowPlayingHud
        };
    }
}

public static class DemoWizardCatalog
{
    public const int TotalSteps = 7;

    public static readonly IReadOnlyList<WizardChoiceCard> PacingOptions =
    [
        new("calm_default", "Calm Ambient", "Relaxed everyday screensaver speeds, 50% stream sparsity, and soft wave ripples.", "Recommended"),
        new("zen_stillness", "Zen Stillness", "Ultra-slow meditative rain (0.65x pace) with extra breathing room between columns.", "Ultra-Calm"),
        new("canonical_film", "Canonical Film (1:1)", "Authentic Rezmason/matrix movie speeds, full 1.0 rain density, and crisp CRT bloom.", "1:1 Upstream"),
        new("overclocked_surge", "Overclocked Surge", "High-velocity operator cascade (1.40x pace) with rapid glyph cipher mutation.", "High Energy")
    ];

    public static readonly IReadOnlyList<WizardChoiceCard> PresetOptions =
    [
        new("operator", "The Matrix (1999) — Operator", "Classic teal-green CRT phosphor grid with expanding box ripples.", "Default", "Films"),
        new("classic", "Reloaded (2003) — Classic 2D", "Crisp emerald sequel title rain on a stationary katakana grid.", "Trilogy", "Films"),
        new("3d", "Reloaded (2003) — 3D Volumetric", "Fly forward through multi-layered 3D perspective curtains of code.", "3D Depth", "3D"),
        new("megacity", "Revolutions (2003) — Megacity", "Bold architectural Revolutions opening-title skyline symbols.", "Trilogy", "Films"),
        new("resurrections", "Resurrections (2021)", "135 high-detail symbols with dual-layer metallic specular glints.", "Modern", "Films"),
        new("second_renaissance", "Animatrix — Second Renaissance", "Radial Coptic Zion Archive mandala with brushed amber-gold metal.", "Animatrix", "Animatrix"),
        new("beyond", "Animatrix — Beyond", "Koji Morimoto haunted-house gravity glitch in violet, cyan & sunlit white.", "Animatrix", "Animatrix"),
        new("detective_noir", "Animatrix — Detective Story", "Shinichiro Watanabe slanted silver-ink cyber-noir with pixel grain.", "Animatrix", "Animatrix"),
        new("nightmare", "Older Matrix — Nightmare", "Wind-slanted crimson Gothic runes illuminated by thunder flashes.", "Lore", "Variants"),
        new("paradise", "Older Matrix — Paradise", "Serene golden Coptic script radiating from above in circular waves.", "Lore", "Variants"),
        new("trinity", "Resurrections 3D — Trinity", "Volumetric emerald rain with golden brushed-metal specular glints.", "3D Glint", "3D"),
        new("morpheus", "Resurrections 3D — Morpheus", "Deep crimson-magenta 3D rain with emerald mesh glint highlights.", "3D Glint", "3D"),
        new("bugs", "Resurrections 3D — Bugs", "Fast volumetric amber-gold rain with electric cyan sand glints.", "3D Glint", "3D"),
        new("palimpsest", "Upstream — Palimpsest", "Diagonal slate-blue & parchment-gold cipher inspired by Furious Angels.", "Variant", "Variants"),
        new("twilight", "Upstream — Twilight", "Slow dusk cascade blending indigo, violet, and warm horizon gold.", "Variant", "Variants"),
        new("neomatrixology", "Upstream — NeoMatrixology", "Minimalist geometric golden-lime block cipher.", "Variant", "Variants")
    ];

    public static readonly IReadOnlyList<WizardChoiceCard> ScaleGlowOptions =
    [
        new("calibrated_default", "Balanced Calibrated Grid", "Uniform DPI-matched glyph size and balanced phosphor glow across monitors.", "Recommended"),
        new("fine_terminal", "Fine High-Density Terminal", "Smaller, crisp characters (0.75x size) with a denser curtain of active streams.", "Detailed"),
        new("bold_cinema", "Bold Cinema Titles", "Larger hero glyphs (1.40x size) for effortless legibility on 4K or couch setups.", "Large Type"),
        new("phosphor_halo", "Deep CRT Phosphor Halo", "Lush wide outer bloom pyramid for maximum vintage CRT monitor atmosphere.", "Rich Glow")
    ];

    public static readonly IReadOnlyList<WizardChoiceCard> ColorOptions =
    [
        new("preset_authentic", "Authentic Preset Grading", "Uses each film or Animatrix preset's native multi-stop color palette.", "Recommended"),
        new("phosphor_1999", "1999 CRT Phosphor Teal", "Warm P39 cathode-ray teal-green tint (140° hue, 85% saturation).", "Classic"),
        new("reloaded_green", "Reloaded Electric Green", "Deep neon Matrix emerald (110° hue, 92% saturation).", "Vivid"),
        new("amber_terminal", "Zion Mainframe Amber", "Retro monochrome amber-gold terminal phosphor (42° hue, 95% saturation).", "Warm"),
        new("red_pill", "Red Pill Crimson", "High-contrast sentinel crimson phosphor (0° hue, 95% saturation).", "Bold"),
        new("cyber_cyan", "Construct Ice Cyan", "Cool electric ice-blue Matrix hue (185° hue, 90% saturation).", "Cool"),
        new("silver_ink", "Monochrome Silver Ink", "Minimalist low-saturation silver-white noir rain (200° hue, 8% saturation).", "Noir")
    ];

    public static readonly IReadOnlyList<WizardChoiceCard> OledPowerOptions =
    [
        new("auto_smart", "Smart Hardware Auto-Detect", "Probes DisplayID/EDID/DXGI per monitor (OLEDs orbit & cap nits; LCDs run full) + AC/Battery Auto GPU.", "Recommended"),
        new("oled_force_all", "Maximum OLED Care (All Displays)", "Forces orbital pixel-shift / 3D drift and gentle luminance caps on every connected monitor.", "Max Safety"),
        new("max_hz_perf", "Unlocked 120Hz–240Hz Performance", "Hardware panel auto-detect paired with dedicated high-performance GPU at 1.0x native resolution.", "120Hz+"),
        new("eco_whisper", "Whisper Efficiency (Low Power)", "Caps frame rate at 45 FPS and 0.60x resolution on low-power GPU for cool, silent operation.", "Eco / Quiet")
    ];

    public static readonly IReadOnlyList<WizardChoiceCard> AudioOptions =
    [
        new("silent_off", "Silent Screensaver (Off)", "100% silent operation (default). Keeps your room quiet while idle; zero audio threads run.", "Recommended"),
        new("spotify_official", "Official Matrix Soundtracks — Spotify", "Hooks each visual mode's verified official Matrix or Animatrix soundtrack in Spotify (with offline CC0 fallback).", "Mode-Matched"),
        new("ytmusic_official", "Official Matrix Soundtracks — YouTube Music", "Plays each mode's official soundtrack in a hidden background --app window using your signed-in YouTube Music account.", "Mode-Matched"),
        new("cc0_suite", "Bundled 5-Track CC0 Matrix Suite (Offline)", "Plays mode-matched 1999 breakbeat, Reloaded techno, dark orchestral brass, Animatrix ambient & noir glitch loops.", "100% Offline"),
        new("procedural_synth", "Procedural Matrix Mainframe Synth (0 KB)", "Real-time generative Web Audio CRT hum, E-Phrygian drone, data-stream ticks, and Nightmare storm thunder.", "Generative"),
        new("local_byoa", "Local Soundtrack Folder (BYOA)", "Plays your own local .flac/.mp3/.wav music folder and prioritizes tracks matching the active Matrix mode.", "Local Files")
    ];

    public static IReadOnlyList<WizardChoiceCard> GetPresetsForFilter(string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter) || string.Equals(filter, "All", StringComparison.OrdinalIgnoreCase))
        {
            return PresetOptions;
        }

        if (string.Equals(filter, "Films", StringComparison.OrdinalIgnoreCase))
        {
            return PresetOptions
                .Where(p => p.Category == "Films" || p.Id == "3d")
                .ToList();
        }

        return PresetOptions
            .Where(p => string.Equals(p.Category, filter, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    public static (string StepNumberLabel, string StepTitle, string StepSubtitle) GetStepHeader(WizardStepId step) =>
        step switch
        {
            WizardStepId.Pacing => (
                "STEP 1 OF 7 · PACING & ENERGY",
                "How calm or intense should the rain feel?",
                "Watch each rhythm cycle live on the left, or click any card to lock in your preferred pace."),
            WizardStepId.PresetWorld => (
                "STEP 2 OF 7 · FILM & ANIMATRIX WORLD",
                "Choose your Matrix visual era",
                "Auto-rotates through all 16 film, Animatrix, 3D volumetric, and lore presets using your Step 1 pace."),
            WizardStepId.ScaleAndGlow => (
                "STEP 3 OF 7 · GLYPH SCALE, DENSITY & GLOW",
                "Dial in character size and CRT phosphor halo",
                "Calibrated automatically for your monitor DPI so ultrawide and standard displays match."),
            WizardStepId.ColorAndGlyphs => (
                "STEP 4 OF 7 · COLOR SIGNATURE & ALPHABET",
                "Keep authentic film grading or tint the cipher",
                "Preview custom CRT phosphor hues and optionally swap glyph alphabets or mirror katakana."),
            WizardStepId.OledAndPower => (
                "STEP 5 OF 7 · OLED PROTECTION, POWER & SLEEP",
                "Protect your panels and tune GPU efficiency",
                "MatrixCalmonical probes each monitor automatically; choose your protection policy and sleep timer."),
            WizardStepId.AudioAndSoundtrack => (
                "STEP 6 OF 7 · AUDIO, OFFICIAL SOUNDTRACKS & BEAT-SYNC",
                "Keep it silent or pair official Matrix music to each mode",
                "Off by default, primary monitor only, and stays silent automatically if another app is already playing audio."),
            _ => (
                "STEP 7 OF 7 · READY TO LAUNCH",
                "Review your custom MatrixCalmonical profile",
                "Test fullscreen across all monitors, jump into manual sliders for per-mode music overrides, or save & finish.")
        };

    public static IReadOnlyList<WizardChoiceCard> GetActiveStepCards(DemoWizardState state) =>
        state.CurrentStep switch
        {
            WizardStepId.Pacing => PacingOptions,
            WizardStepId.PresetWorld => GetPresetsForFilter(state.PresetCategoryFilter),
            WizardStepId.ScaleAndGlow => ScaleGlowOptions,
            WizardStepId.ColorAndGlyphs => ColorOptions,
            WizardStepId.OledAndPower => OledPowerOptions,
            WizardStepId.AudioAndSoundtrack => AudioOptions,
            _ => []
        };

    public static string GetSelectedCardId(DemoWizardState state) =>
        state.CurrentStep switch
        {
            WizardStepId.Pacing => state.PacingId,
            WizardStepId.PresetWorld => state.PresetId,
            WizardStepId.ScaleAndGlow => state.ScaleGlowId,
            WizardStepId.ColorAndGlyphs => state.ColorId,
            WizardStepId.OledAndPower => state.OledPowerId,
            WizardStepId.AudioAndSoundtrack => state.AudioChoiceId,
            _ => ""
        };

    public static void SelectCard(DemoWizardState state, string cardId)
    {
        if (string.IsNullOrWhiteSpace(cardId))
        {
            return;
        }

        switch (state.CurrentStep)
        {
            case WizardStepId.Pacing:
                if (PacingOptions.Any(o => o.Id == cardId)) state.PacingId = cardId;
                break;
            case WizardStepId.PresetWorld:
                if (PresetOptions.Any(o => o.Id == cardId)) state.PresetId = cardId;
                break;
            case WizardStepId.ScaleAndGlow:
                if (ScaleGlowOptions.Any(o => o.Id == cardId)) state.ScaleGlowId = cardId;
                break;
            case WizardStepId.ColorAndGlyphs:
                if (ColorOptions.Any(o => o.Id == cardId)) state.ColorId = cardId;
                break;
            case WizardStepId.OledAndPower:
                if (OledPowerOptions.Any(o => o.Id == cardId)) state.OledPowerId = cardId;
                break;
            case WizardStepId.AudioAndSoundtrack:
                if (AudioOptions.Any(o => o.Id == cardId)) state.AudioChoiceId = cardId;
                break;
        }
    }

    public static WizardChoiceCard? StepRotation(DemoWizardState state, int delta)
    {
        var cards = GetActiveStepCards(state);
        if (cards.Count == 0)
        {
            return null;
        }

        string currentId = GetSelectedCardId(state);
        int idx = -1;
        for (int i = 0; i < cards.Count; i++)
        {
            if (string.Equals(cards[i].Id, currentId, StringComparison.OrdinalIgnoreCase))
            {
                idx = i;
                break;
            }
        }

        int nextIdx = idx < 0
            ? 0
            : (((idx + delta) % cards.Count) + cards.Count) % cards.Count;
        var chosen = cards[nextIdx];
        SelectCard(state, chosen.Id);
        return chosen;
    }

    public static bool ApplyToConfig(
        DemoWizardState state,
        SaverConfig target,
        IReadOnlyList<DisplayDescriptor>? detectedDisplays = null)
    {
        // 1. Pacing & BehaviorMode
        target.BehaviorMode = state.PacingId is "canonical_film" or "overclocked_surge"
            ? SaverBehaviorMode.Canonical
            : SaverBehaviorMode.Calm;

        // 2. Base preset defaults for that BehaviorMode
        target.ApplyPresetDefaults(state.PresetId);

        switch (state.PacingId)
        {
            case "zen_stillness":
                target.AnimationSpeed = Math.Round(target.AnimationSpeed * 0.65, 2);
                target.Density = Math.Clamp(Math.Round(target.Density * 0.76, 2), 0.20, 2.50);
                target.BloomStrength = Math.Clamp(Math.Round(target.BloomStrength * 0.85, 2), 0.05, 1.0);
                break;
            case "overclocked_surge":
                target.AnimationSpeed = Math.Clamp(Math.Round(target.AnimationSpeed * 1.40, 2), 0.20, 3.00);
                target.CycleSpeed = Math.Clamp(Math.Round(target.CycleSpeed * 1.35, 4), 0.0005, 0.50);
                break;
        }

        // 3. Scale, Density & Glow profile
        switch (state.ScaleGlowId)
        {
            case "fine_terminal":
                target.SymbolSizeDip = Math.Clamp(Math.Round(target.SymbolSizeDip * 0.75, 1), 5.5, 64.0);
                target.Density = Math.Clamp(Math.Round(target.Density * 1.20, 2), 0.20, 2.50);
                break;
            case "bold_cinema":
                target.SymbolSizeDip = Math.Clamp(Math.Round(target.SymbolSizeDip * 1.40, 1), 6.0, 64.0);
                break;
            case "phosphor_halo":
                target.BloomSize = Math.Max(target.BloomSize, 0.58);
                target.BloomStrength = Math.Max(target.BloomStrength, 0.52);
                break;
        }

        // 4. Color signature & typography
        switch (state.ColorId)
        {
            case "phosphor_1999":
                target.UseCustomColor = true;
                target.CustomHueDegrees = 140.0;
                target.CustomSaturation = 0.85;
                break;
            case "reloaded_green":
                target.UseCustomColor = true;
                target.CustomHueDegrees = 110.0;
                target.CustomSaturation = 0.92;
                break;
            case "amber_terminal":
                target.UseCustomColor = true;
                target.CustomHueDegrees = 42.0;
                target.CustomSaturation = 0.95;
                break;
            case "red_pill":
                target.UseCustomColor = true;
                target.CustomHueDegrees = 0.0;
                target.CustomSaturation = 0.95;
                break;
            case "cyber_cyan":
                target.UseCustomColor = true;
                target.CustomHueDegrees = 185.0;
                target.CustomSaturation = 0.90;
                break;
            case "silver_ink":
                target.UseCustomColor = true;
                target.CustomHueDegrees = 200.0;
                target.CustomSaturation = 0.08;
                break;
            default:
                target.UseCustomColor = false;
                break;
        }

        if (!string.IsNullOrEmpty(state.FontOverride) &&
            SaverConfig.AvailableFonts.Contains(state.FontOverride, StringComparer.Ordinal))
        {
            target.FontOverride = state.FontOverride;
        }

        if (state.MirrorGlyphsOverride.HasValue)
        {
            target.GlyphFlip = state.MirrorGlyphsOverride.Value;
        }

        // 5. OLED protection & GPU power mode
        bool simulateOledPreview = false;
        switch (state.OledPowerId)
        {
            case "oled_force_all":
                target.PowerMode = PowerProfileMode.Auto;
                simulateOledPreview = true;
                target.MonitorOverrides.Clear();
                if (detectedDisplays is not null)
                {
                    foreach (var d in detectedDisplays)
                    {
                        if (!string.IsNullOrWhiteSpace(d.MonitorKey))
                        {
                            target.MonitorOverrides[d.MonitorKey] = MonitorPanelOverride.ForceOLED;
                        }
                    }
                }
                break;
            case "max_hz_perf":
                target.PowerMode = PowerProfileMode.Performance;
                target.MonitorOverrides.Clear();
                break;
            case "eco_whisper":
                target.PowerMode = PowerProfileMode.Efficiency;
                target.MonitorOverrides.Clear();
                break;
            default:
                target.PowerMode = PowerProfileMode.Auto;
                target.MonitorOverrides.Clear();
                break;
        }

        target.BlankAfterMinutes = Math.Clamp(state.BlankMinutes, 0, 240);

        // 6. Audio & Mode-Matched Official Soundtracks
        switch (state.AudioChoiceId)
        {
            case "spotify_official":
                target.AudioMode = AudioSourceMode.OfficialCloudSoundtrack;
                target.CloudProvider = CloudMusicProvider.SpotifyDesktop;
                break;
            case "ytmusic_official":
                target.AudioMode = AudioSourceMode.OfficialCloudSoundtrack;
                target.CloudProvider = CloudMusicProvider.YouTubeMusic;
                break;
            case "cc0_suite":
                target.AudioMode = AudioSourceMode.BundledCc0Stems;
                break;
            case "procedural_synth":
                target.AudioMode = AudioSourceMode.ProceduralSynth;
                break;
            case "local_byoa":
                target.AudioMode = AudioSourceMode.LocalByoa;
                break;
            default:
                target.AudioMode = AudioSourceMode.Off;
                break;
        }

        target.AudioReactiveRain = state.AudioReactiveRain;
        target.ShowNowPlayingHud = state.ShowNowPlayingHud;
        target.Sanitize();
        return simulateOledPreview;
    }

    public static IReadOnlyList<(string Label, string Value)> BuildSummaryRows(DemoWizardState state, SaverConfig cfg)
    {
        string pacingTitle = PacingOptions.FirstOrDefault(o => o.Id == state.PacingId)?.Title ?? state.PacingId;
        string presetTitle = PresetOptions.FirstOrDefault(o => o.Id == state.PresetId)?.Title ?? state.PresetId;
        string scaleTitle = ScaleGlowOptions.FirstOrDefault(o => o.Id == state.ScaleGlowId)?.Title ?? state.ScaleGlowId;
        string colorTitle = ColorOptions.FirstOrDefault(o => o.Id == state.ColorId)?.Title ?? state.ColorId;
        string oledTitle = OledPowerOptions.FirstOrDefault(o => o.Id == state.OledPowerId)?.Title ?? state.OledPowerId;
        string audioTitle = AudioOptions.FirstOrDefault(o => o.Id == state.AudioChoiceId)?.Title ?? state.AudioChoiceId;
        var resolvedMusic = OfficialSoundtrackCatalog.ResolveForMode(cfg);
        string audioExtras = cfg.AudioMode == AudioSourceMode.Off
            ? (cfg.AudioReactiveRain ? " · WASAPI Beat-Sync ON" : "")
            : $" → {resolvedMusic.OfficialEntry.Title}{(cfg.AudioReactiveRain ? " · Beat-Sync ON" : "")}";

        string fontLabel = string.IsNullOrEmpty(cfg.FontOverride) ? "Preset Default" : cfg.FontOverride;
        string sleepLabel = cfg.BlankAfterMinutes == 0
            ? "Never (Continuous)"
            : string.Create(CultureInfo.InvariantCulture, $"After {cfg.BlankAfterMinutes} min (DPMS Sleep)");

        return
        [
            ("Pacing & Mode", $"{pacingTitle} ({cfg.BehaviorMode}, {cfg.AnimationSpeed:0.00}x speed)"),
            ("Visual World", presetTitle),
            ("Scale & Glow", $"{scaleTitle} ({cfg.SymbolSizeDip:0.0}px glyphs · Bloom {cfg.BloomStrength:0.00})"),
            ("Color & Typography", $"{colorTitle} · Font: {fontLabel}{(cfg.GlyphFlip ? " · Mirrored" : "")}"),
            ("OLED & GPU Power", oledTitle),
            ("Audio & Soundtrack", $"{audioTitle}{audioExtras}"),
            ("Monitor Sleep Timer", sleepLabel)
        ];
    }
}
