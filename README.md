# MatrixCalmonical

[![License: MIT](https://img.shields.io/badge/License-MIT-00E676.svg)](LICENSE)
[![Windows 11](https://img.shields.io/badge/Windows%2011-x64%20%7C%20ARM64-0078D6.svg)](https://github.com/nonlinearsugar/MatrixCalmonical/releases/latest)
[![macOS](https://img.shields.io/badge/macOS-Apple%20Silicon%20%7C%20Intel-111111.svg)](https://github.com/nonlinearsugar/MatrixCalmonical/releases/latest)
[![Linux](https://img.shields.io/badge/Linux-x64%20%7C%20ARM64-FCC624.svg)](https://github.com/nonlinearsugar/MatrixCalmonical/releases/latest)
[![Android](https://img.shields.io/badge/Android-APK%20%2B%20DreamService-3DDC84.svg)](https://github.com/nonlinearsugar/MatrixCalmonical/releases/latest)
[![iOS & iPadOS](https://img.shields.io/badge/iOS%20%26%20iPadOS-arm64%20IPA-000000.svg)](https://github.com/nonlinearsugar/MatrixCalmonical/releases/latest)
[![.NET 10 LTS Single-File](https://img.shields.io/badge/.NET%2010%20LTS-Zero--Daemon%20Native-512BD4.svg)](src/MatrixCalmonical/MatrixCalmonical.csproj)
[![100% Offline](https://img.shields.io/badge/Runtime-100%25%20Offline%20%2F%20Zero%20Telemetry-19241E.svg)](SECURITY.md)
[![SLSA Provenance](https://img.shields.io/badge/SLSA-GitHub%20Attested-2E7D32.svg)](SECURITY.md#verifying-release-binary-authenticity)
[![120fps AV1 Showcase](https://img.shields.io/badge/Interactive%20Gallery-64s%20120fps%20AV1%20%2B%2015s%20Hover%20Video-00E676.svg)](https://nonlinearsugar.github.io/MatrixCalmonical/)
[![Changelog](https://img.shields.io/badge/Changelog-v1.8.1-00C853.svg)](CHANGELOG.md)

A standalone, zero-daemon, **100% offline GPU digital-rain screensaver for Windows 11 (`.scr`), macOS (`MatrixCalmonical.app` + CLI), Linux (`x64` & `ARM64`), Android (`.apk` + OS `DreamService` Screensaver), and iOS / iPadOS (`.ipa`)** powered by Jeremy Sachs' canonical [`Rezmason/matrix`](https://github.com/Rezmason/matrix) shader engine — named **MatrixCalmonical** for its dual design: **Calm Ambient** by default for peaceful everyday screensaving, and **1:1 Canonical** on demand for authentic film speeds, density, and CRT glow. Engineered with **120Hz+ multi-monitor & ProMotion/LTPO VSync**, **automatic OLED burn-in protection**, **16 presets** spanning the *Matrix* films, *The Animatrix*, and upstream *Rezmason* variants, and an optional **100% local OS-guarded Audio & Tag-Indexed Music Library layer** (off by default, with immediate audio/GPU cutoff on OS monitor sleep or screen lock).

[![Click to Play Full-Resolution 64-Second 120fps AV1 Showcase — Calmonical Default & 1:1 Canonical Speeds](docs/images/hero-operator.webp)](https://nonlinearsugar.github.io/MatrixCalmonical/?play=showcase)

> **▶ Compare Calmonical (Default) & 1:1 Canonical Film Speeds Live in 120fps 10-Bit AV1 (`64s` Showcase + `15s` Hover Gallery):**
> - [**▶ Play 64-Second 120fps AV1 Showcase — Calmonical Speeds (Default Calm Ambient)**](https://nonlinearsugar.github.io/MatrixCalmonical/?play=showcase) *(4.0s per mode across all 16 modes, ordered by popularity)*.
> - [**⚡ Play 64-Second 120fps AV1 Showcase — 1:1 Canonical Upstream Film Speeds**](https://nonlinearsugar.github.io/MatrixCalmonical/?mode=canonical&play=showcase) *(toggle live mid-video or press `M` to A/B compare speeds at the exact same timestamp)*.
> - [**🎛 Open the Interactive 16-Mode Hover-Video Gallery (`15s` of 120fps AV1 video per mode · defaults to Calmonical with live `Calmonical ↔ 1:1 Canonical` toggle)**](https://nonlinearsugar.github.io/MatrixCalmonical/#presets).

---

## Why MatrixCalmonical?

Most desktop Matrix screensavers are either legacy 32-bit GDI ports that stutter above 60Hz, heavy wallpaper daemons burning RAM and GPU in the background while you work or game, or static WebGL loops that risk uneven subpixel wear on QD-OLED and WOLED monitors.

- **Zero background daemon:** Packaged as a single portable `.scr` file. Nothing runs in the system tray or background when the screensaver or Settings window is closed.
- **Calm by default, 1:1 Canonical on demand:** Ships in **Calm Ambient** mode for peaceful everyday screensaver viewing, with a prominent toggle at the top of Settings to switch instantly to **Canonical (1:1 Film / Upstream)** speeds, density, and CRT bloom.
- **Guided 7-Step Interactive Demo & Setup Wizard:** First launch asks how you want to start — launch a **7-step auto-rotating live GPU showcase** to dial in pacing, film/*Animatrix* world, scale/glow, color/alphabet, OLED/sleep policy, and 100% local mode-matched audio effortlessly, apply **Full Recommended Defaults** in one click, or jump straight to **Full Manual** sliders (and re-open `✦ Demo & Wizard` anytime).
- **100% Local Audio & Tag-Indexed Music Collection (Off by Default):** Silent out of the box, primary monitor only, stops immediately when Windows puts your monitors to sleep (`GUID_CONSOLE_DISPLAY_STATE`), and stays silent via Windows Core Audio if another app is already playing sound. Opt in to index your local **FLAC / MP3 / M4A / OGG / Opus / WAV / WMA / M3U8** collection with automatic tag-based *Matrix*/*Animatrix* mode pairing (plus per-mode Album, Artist, Genre, and Playlist overrides), a **5-track `CC0 1.0` built-in suite**, a **`0 KB` procedural mainframe synth**, and **OLED-safe `WASAPI Loopback` beat-reactive rain**.
- **Automatic per-monitor OLED protection:** Reads DisplayID 2.x, EDID, and DXGI HDR hardware telemetry on every display — keeping Mini-LED/IPS/VA monitors at full brightness while applying irrational Lissajous pixel-orbiting (2D), volumetric camera drift (3D), and calibrated SDR/HDR luminance caps on OLED panels.
- **Built for 120Hz+ & mixed-DPI ultrawides:** Locks every display to its native refresh rate without secondary-monitor frame throttling, calibrating glyph sizes uniformly across 16:9 laptops, 21:9 ultrawides, and 32:9 super-ultrawides.
- **100% offline & zero telemetry:** Every shader, MSDF font atlas, texture, CC0 audio stem, and JS library is embedded inside the `.scr` binary with Chromium network subsystems disabled.

---

## 30-Second Quick Start (Windows 11, macOS, Linux, Android & iOS)

### Windows 11 (`x64` & `ARM64` — One-Line Installer, Per-User `.msi`, or Portable `.scr`)
1. **Option A — One-Line Per-User Bootstrapper (PowerShell, Zero UAC, SHA-256 Verified):**
   ```powershell
   irm https://nonlinearsugar.github.io/MatrixCalmonical/install.ps1 | iex
   ```
   *(Automatically detects `x64`/`ARM64`, downloads the latest zero-`%TEMP%` `.msi`, verifies its SHA-256 digest & optional SLSA attestation, and registers MatrixCalmonical per-user.)*
2. **Option B — Per-User Zero-`%TEMP%` Windows Installer (`MatrixCalmonical-win-x64.msi` / `win-arm64.msi`, Recommended for ThreatLocker / WDAC / Enterprise):**
   - Installs per-user into `%LOCALAPPDATA%\Programs\MatrixCalmonical\` (**zero UAC / Admin required**) with unbundled native runtime DLLs so **zero executable files ever extract to `%TEMP%`**, creates Start Menu shortcuts, and supports silent deployment (`msiexec /i MatrixCalmonical-win-x64.msi /qn`).
3. **Option C — Zero-Install Single-File Portable `.scr` (`MatrixCalmonical-win-x64.scr` / `win-arm64.scr`):**
   - Grab **`MatrixCalmonical-win-x64.scr`** from [**GitHub Releases**](https://github.com/nonlinearsugar/MatrixCalmonical/releases/latest) and double-click it to open Settings (or register per-user via `.\MatrixCalmonical-win-x64.scr --install`).
   - *Verification & Integrity:* Every release binary is compiled on GitHub-hosted runners with SHA-256 sidecars and cryptographic **GitHub SLSA Build Provenance** — see [**SECURITY.md**](SECURITY.md#verifying-release-binary-authenticity) and [**CODE_SIGNING.md**](CODE_SIGNING.md).

### macOS (`Apple Silicon arm64` & `Intel x64`)
```bash
# Option A: One-line per-user bootstrapper (SHA-256 verified, installs ~/Applications + ~/.local/bin):
curl -fsSL https://nonlinearsugar.github.io/MatrixCalmonical/install.sh | bash

# Option B: Install via Homebrew Cask (/Applications/MatrixCalmonical.app + matrixcalmonical CLI):
brew install --cask --no-quarantine \
  https://raw.githubusercontent.com/nonlinearsugar/MatrixCalmonical/main/packaging/homebrew/Casks/matrixcalmonical.rb

# Option B: Direct tarball install into ~/Applications + ~/.local/bin/matrixcalmonical:
tar -xzf MatrixCalmonical-macos-arm64.tar.gz
xattr -dr com.apple.quarantine MatrixCalmonical.app matrixcalmonical 2>/dev/null || true
./matrixcalmonical --install

# Launch Settings Studio / 7-Step Wizard, Fullscreen Screensaver, or optional 10m Idle LaunchAgent:
open -a MatrixCalmonical
matrixcalmonical --screensaver
matrixcalmonical --install-idle 10
```

### Linux (`x64` & `ARM64` — Wayland & X11)
Natively probes Hyprland (`hyprctl`), Sway (`swaymsg`), `wlr-randr`, `xrandr`, and `/sys/class/drm/card*-*/edid` with `GTK3 + WebKit2GTK` (`libwebkit2gtk-4.1-0`) or automatic Chromium/Brave/Edge `--ozone-platform-hint=auto` kiosk fallback (see [`packaging/linux/README.md`](packaging/linux/README.md) for `hypridle`, `swayidle`, and `xss-lock` snippets):
```bash
# SHA-256 & SLSA-verifying per-user installer (zero sudo required) + optional 10m systemd --user idle timer:
curl -fsSL https://raw.githubusercontent.com/nonlinearsugar/MatrixCalmonical/main/packaging/linux/install-linux.sh -o install-linux.sh
bash install-linux.sh --idle 10

# Open Settings Studio, 7-Step Wizard, or Fullscreen Multi-Monitor Screensaver:
~/.local/bin/matrixcalmonical --config
~/.local/bin/matrixcalmonical --wizard
~/.local/bin/matrixcalmonical --screensaver
```

### Android (`MatrixCalmonical-android.apk` — Phones, Tablets, OLED Foldables & Android TV)
1. Download **`MatrixCalmonical-android.apk`** (universal `arm64-v8a` + `x86_64`, v2/v3 signed & SLSA-attested) from [**GitHub Releases**](https://github.com/nonlinearsugar/MatrixCalmonical/releases/latest) and open it on your device (or run `adb install MatrixCalmonical-android.apk`).
2. **Use as Native OS Screensaver:** Open **Android Settings → Display → Screen saver** (or **Android TV Ambient Mode**) and select **MatrixCalmonical** (tap ⚙️ for the 7-Step Wizard, **`📁 Device Music`**, or zero-permission **`🎵 Import Tracks`** SAF picker).
3. **Or Launch Directly:** Open **MatrixCalmonical** for 120Hz/144Hz immersive digital rain — tap the screen anytime to reveal the auto-hiding touch bar (`⟳ Next World`, `✦ Wizard`, `⚙ Studio`, `🔊 Audio`).

### iOS & iPadOS (`MatrixCalmonical-ios-arm64.ipa` — iPhone & iPad)
1. Add the official source feed **`https://nonlinearsugar.github.io/MatrixCalmonical/altstore.json`** directly in [**AltStore**](https://altstore.io/), [**SideStore**](https://sidestore.io/), or **Feather** — or download **`MatrixCalmonical-ios-arm64.ipa`** from [**GitHub Releases**](https://github.com/nonlinearsugar/MatrixCalmonical/releases/latest) and sideload via **Sideloadly** or **Xcode**.
2. Drop local music albums into **Files.app → On My iPhone / iPad → MatrixCalmonical** (or tap **`🎵 Import Tracks`** in Studio/Wizard to pick tracks via the native iOS document picker).
3. Launch **MatrixCalmonical** for 120Hz ProMotion `highp` Metal digital rain with Super Retina OLED protection, lossless Ogg/FLAC/MP3/M4A/WAV playback, and `AVAudioSession` ambient audio guard.

---

## Guided Interactive Demo Wizard & Live GPU Settings Studio

On first launch — or anytime via the prominent **`✦ Demo & Wizard`** buttons in Settings or `MatrixCalmonical.scr --wizard` — you can dial in your setup interactively without touching raw shader numbers:

![MatrixCalmonical Interactive Demo & Setup Wizard](docs/images/wizard-demo.png)

- **First-Launch Choice (Non-Mandatory):** Asks how you want to proceed on day one — launch the **Guided Demo & Setup Wizard**, apply **Full Recommended Defaults** immediately, or jump straight to **Full Manual** controls. Inside the wizard, **Use Full Defaults** and **Cancel → Full Manual** remain one click away at the top of every step.
- **7-Step Live GPU Turntable:** Automatically cycles options every `3.6s` on the live GPU preview (`1 · Pacing & Energy` → `2 · Film & Animatrix World` → `3 · Scale, Density & Glow` → `4 · Color Signature & Alphabet` → `5 · OLED Protection, Power & Sleep` → `6 · Local Audio, Library Tags & Beat-Sync` → `7 · Summary & Registration`). Clicking any option card locks your choice on that step while keeping previous steps composed live.

Prefer full granular control? The **Full Manual Settings Studio** gives you instant sliders, per-mode local library Album/Artist/Genre/Playlist overrides, live `🔊 Audition`, per-monitor panel controls, and the top-level **Calm vs. Canonical** switch:

![MatrixCalmonical Settings UI](docs/images/settings-ui.png)

- **Calm Ambient (Default):** Tuned for relaxed ambient viewing — gentler fall and glyph-mutation speeds, ~50% stream sparsity, softer bloom, and smooth `sin²` wave ripples.
- **Canonical (1:1 Film / Upstream):** One click restores exact `Rezmason/matrix` film pacing, full `1.0` rain density, crisp `0.75` step ripples, and authentic CRT phosphor bloom (while still keeping OLED luminance/orbit protection active on OLED monitors).
- **Instant Live Tuning, Portable Profiles & Keyboard Shortcuts:** Uniforms, custom HSL color tinting, and OLED orbit sliders update in `0 ms` on the GPU; switching presets or era filter pills (`All`, `Films`, `Animatrix`, `3D`, `Lore`) hot-swaps the WebGL pipeline in `~20 ms` with zero page reload. Export or import zero-PII `.json` profiles across Windows, macOS, Linux, Android, and iOS, and drive Studio via keyboard (`Ctrl+S` Save, `F5` / `Ctrl+T` Test Fullscreen, `Esc` Cancel/Rollback, `◀` / `▶` Wizard options).

---

## 100% Local Audio, Tag-Indexed Music Library & Beat-Reactive Rain (`v1.8.0`)

Audio is **Off (Muted) by default**, runs **only on your primary monitor**, **stops immediately alongside GPU rendering whenever the OS puts your screens to sleep** (Win32 `GUID_CONSOLE_DISPLAY_STATE`, macOS `CGDisplayIsAsleep`, Linux `/sys/class/drm/*/dpms`), and checks native OS audio state (Windows Core Audio `mmdevapi.dll`, macOS `CoreAudio.framework`, Linux ALSA `/proc/asound` + PulseAudio/PipeWire `pactl`) to stay completely silent if another app, call, or media player is already outputting sound.

- **Fast Header-Only Local Music Library Indexer (`LocalMusicLibraryIndexer`):**
  - Parses embedded metadata headers (`Title`, `Artist`, `AlbumArtist`, `Album`, `Composer`, `Genre`, `Year`, `TrackNumber`, `DiscNumber`, `Duration`) while skipping multi-MB cover-art blocks and audio payloads across **`.flac`**, **`.mp3`** (`ID3v2.2`/`2.3`/`2.4` + `ID3v1`), **`.m4a`/`.mp4`/`.aac`** (`ALAC` & `AAC` `ilst` atoms), **`.ogg`/`.opus`**, **`.wav`** (`RIFF INFO` + `ID3`), **`.wma`** (`ASF`), and **`.m3u`/`.m3u8`** playlists.
  - Maintains an incremental `(Path, FileLength, LastWriteUtcTicks)` cache in `%LOCALAPPDATA%\MatrixCalmonical\music-index-v1.json` so warm screensaver launches validate `10,000+` tracks in milliseconds without re-reading unchanged files.
  - **Automatic Per-Mode Pairing + Library Overrides:** Multi-field tag scoring automatically discovers *Matrix* and *Animatrix* soundtrack tracks in your collection (even on files named `01.flac`) and pairs them to each of the **16 visual modes** (or falls back to mood-matched genres in non-soundtrack libraries), with per-mode **Album**, **Artist / Composer**, **Genre**, and **`.m3u8` Playlist / Folder** overrides in Settings.
- **Built-In Zero-Setup Offline Layers:**
  - **Bundled 5-Track `CC0 1.0` Matrix Suite:** Five gapless stereo Ogg loops (*1999 Lobby Big-Beat*, *Reloaded Cyber-Techno*, *Dark Symphonic Brass & Timpani*, *Animatrix Floating Ambient*, and *Watanabe Cyber-Noir Trip-Hop*) matched automatically to each mode.
  - **Procedural Matrix Mainframe Synth (`0 KB`):** Real-time Web Audio generative CRT hum, E-Phrygian drone, data-stream ticks, and *Nightmare* procedural thunder.
- **OLED-Safe `WASAPI Loopback` Beat-Sync & Orbiting CRT HUD:** Optional 30 Hz `AUDCLNT_STREAMFLAGS_LOOPBACK` envelope pulses `rippleIntensity`, `bloomStrength` (clamped to `<= 0.22` / `<= 0.30` on OLED displays), and `cycleSpeed` to local or already-playing desktop music, alongside an optional Lissajous-orbiting `"NOW PLAYING"` tag ticker (strictly read-only SMTC for external players) and hardware Volume/Media key passthrough.

---

## Visual Presets Gallery (All 16 Modes — Ordered by Popularity · Defaults to Calmonical)

> **▶ Hover-to-Play `15s` 120fps AV1 Video in Both Calmonical (Default) & 1:1 Canonical Speeds:** GitHub disables `<video>` hover scripts inside Markdown READMEs — open the [**Interactive Visual Presets Gallery (`nonlinearsugar.github.io/MatrixCalmonical/#presets`)**](https://nonlinearsugar.github.io/MatrixCalmonical/#presets) to play **15 seconds of live 120fps 10-bit AV1 GPU video on mouseover** (defaulting to **Calmonical** with one-click global or per-card **`Calmonical ↔ 1:1 Canonical`** speed comparison), or click any Calmonical preview card below!

| `#1` *The Matrix* (1999) — `operator` | `#2` *The Matrix Reloaded* (2003) — `classic` |
| :---: | :---: |
| [![Operator 1999 — Click for 15s 60fps Video](docs/images/preview-operator.png)](https://nonlinearsugar.github.io/MatrixCalmonical/#preset-operator) | [![Reloaded Classic — Click for 15s 60fps Video](docs/images/preview-classic.png)](https://nonlinearsugar.github.io/MatrixCalmonical/#preset-classic) |
| **`#3` *The Matrix Reloaded* (2003) — `3d`** | **`#4` *The Matrix Resurrections* (2021) — `resurrections`** |
| [![Reloaded 3D — Click for 15s 60fps Video](docs/images/preview-3d.png)](https://nonlinearsugar.github.io/MatrixCalmonical/#preset-3d) | [![Resurrections 2021 — Click for 15s 60fps Video](docs/images/preview-resurrections.png)](https://nonlinearsugar.github.io/MatrixCalmonical/#preset-resurrections) |
| **`#5` *The Matrix Revolutions* (2003) — `megacity`** | **`#6` *The Animatrix* — *Beyond* (`beyond`)** |
| [![Revolutions Megacity — Click for 15s 60fps Video](docs/images/preview-megacity.png)](https://nonlinearsugar.github.io/MatrixCalmonical/#preset-megacity) | [![Animatrix Beyond — Click for 15s 60fps Video](docs/images/preview-beyond.png)](https://nonlinearsugar.github.io/MatrixCalmonical/#preset-beyond) |
| **`#7` *The Animatrix* — *Second Renaissance* (`second_renaissance`)** | **`#8` *The Animatrix* — *A Detective Story* (`detective_noir`)** |
| [![Second Renaissance — Click for 15s 60fps Video](docs/images/preview-second_renaissance.png)](https://nonlinearsugar.github.io/MatrixCalmonical/#preset-second_renaissance) | [![Detective Noir — Click for 15s 60fps Video](docs/images/preview-detective_noir.png)](https://nonlinearsugar.github.io/MatrixCalmonical/#preset-detective_noir) |
| **`#9` *Resurrections* 3D — `trinity`** | **`#10` *Resurrections* 3D — `morpheus`** |
| [![Trinity 3D — Click for 15s 60fps Video](docs/images/preview-trinity.png)](https://nonlinearsugar.github.io/MatrixCalmonical/#preset-trinity) | [![Morpheus 3D — Click for 15s 60fps Video](docs/images/preview-morpheus.png)](https://nonlinearsugar.github.io/MatrixCalmonical/#preset-morpheus) |
| **`#11` *Resurrections* 3D — `bugs`** | **`#12` Architect's Lore — `nightmare`** |
| [![Bugs 3D — Click for 15s 60fps Video](docs/images/preview-bugs.png)](https://nonlinearsugar.github.io/MatrixCalmonical/#preset-bugs) | [![Nightmare Matrix — Click for 15s 60fps Video](docs/images/preview-nightmare.png)](https://nonlinearsugar.github.io/MatrixCalmonical/#preset-nightmare) |
| **`#13` Architect's Lore — `paradise`** | **`#14` Upstream Variant — `twilight`** |
| [![Paradise Matrix — Click for 15s 60fps Video](docs/images/preview-paradise.png)](https://nonlinearsugar.github.io/MatrixCalmonical/#preset-paradise) | [![Twilight — Click for 15s 60fps Video](docs/images/preview-twilight.png)](https://nonlinearsugar.github.io/MatrixCalmonical/#preset-twilight) |
| **`#15` Upstream Variant — `palimpsest` (*Furious Angels*)** | **`#16` Upstream Variant — `neomatrixology`** |
| [![Palimpsest — Click for 15s 60fps Video](docs/images/preview-palimpsest.png)](https://nonlinearsugar.github.io/MatrixCalmonical/#preset-palimpsest) | [![NeoMatrixology — Click for 15s 60fps Video](docs/images/preview-neomatrixology.png)](https://nonlinearsugar.github.io/MatrixCalmonical/#preset-neomatrixology) |

---

## Frequently Asked Questions

<details>
<summary><strong>How do I uninstall MatrixCalmonical completely?</strong></summary>

Run `.\MatrixCalmonical-win-x64.scr --uninstall` in PowerShell (or pick **None** / another screensaver in Windows Screen Saver Settings). Because there is no background service or system driver, deleting the `.scr` file plus optional user folders `%APPDATA%\MatrixCalmonical` (settings) and `%LOCALAPPDATA%\MatrixCalmonical` (cached shader bundle & WebView2 profile) leaves zero trace on your PC.
</details>

<details>
<summary><strong>What happens on a mixed multi-monitor setup (e.g., one OLED + two IPS/VA/Mini-LED displays)?</strong></summary>

`MatrixCalmonical` probes every connected monitor independently. Your LCD and Mini-LED displays run at full uncapped brightness (`LcdCanonical`), while your OLED display simultaneously runs pixel-orbiting (on 2D presets) or volumetric camera drift (on 3D presets) with calibrated SDR/HDR luminance and bloom caps. Every monitor can also be manually set to `Auto (Hardware)`, `Force OLED`, or `Force IPS-VA` in Settings.
</details>

<details>
<summary><strong>How does local music collection indexing work on large FLAC/MP3/M4A libraries?</strong></summary>

`LocalMusicLibraryIndexer` reads only the binary tag headers (`FLAC` Vorbis Comments, `ID3v2.2`/`2.3`/`2.4`, `M4A`/`ALAC` `ilst` atoms, `OGG`/`Opus`, `WAV` `RIFF INFO`, `WMA` `ASF`, and `.m3u8` playlists), skipping cover-art blocks and audio frames via `Seek`, and caches file `(Length, LastWriteTimeUtc)` fingerprints in `%LOCALAPPDATA%\MatrixCalmonical\music-index-v1.json`. Subsequent launches validate `10,000+` tracks in single-digit milliseconds without re-reading unchanged files, and audio + GPU shaders shut off automatically the moment Windows puts your monitors to sleep.
</details>

<details>
<summary><strong>Why does Windows SmartScreen appear, and how do I verify the download is genuine?</strong></summary>

Commercial Extended Validation (EV) code-signing certificates cost hundreds of dollars annually for free hobbyist open-source software. Instead, every official release binary is compiled directly from public source on GitHub-hosted runners with SHA-256 checksums and cryptographic **GitHub Artifact Attestations (SLSA provenance)** — see [Cryptographic Verification](#cryptographic-verification--security) below and [SECURITY.md](SECURITY.md).
</details>

<details>
<summary><strong>Does MatrixCalmonical need .NET or anything else installed?</strong></summary>

No `.NET` installation is needed — the `.scr` binary is 100% self-contained. It uses Windows 11's built-in **Microsoft Edge WebView2 Runtime** for Chromium D3D11/ANGLE GPU shader execution (pre-installed on Windows 11).
</details>

---

## Technical Architecture & Reference

### 1. Per-Monitor Hardware Panel Detection Waterfall (`PanelDetector`)

Each active `HMONITOR` is correlated across `EnumDisplayMonitors`, `QueryDisplayConfig` (`DISPLAYCONFIG_SDR_WHITE_LEVEL` + Windows 11 ACM `WideColorEnforced` disambiguation + Clone/Duplicate target aggregation), raw registry `EDID`, and `IDXGIOutput6::GetDesc1`:

1. **CLI / User Override:** `--simulate-oled` or per-monitor `Auto` / `Force OLED` / `Force IPS-VA` stored in `%APPDATA%\MatrixCalmonical\config.json`.
2. **DisplayID 2.x Hardware Technology Byte:** Extension block `0x70` → Data Block Tag `0x21` → payload byte 27 bits `[6:4]`.
3. **Bounded EDID `0xFC` & DisplayConfig Model Matching:** Evaluates Mini-LED/VA/IPS exclusions (`NEO G7/G8/G9`, `G95NC`, `342CQR`, `MINILED`, `PA32UCG`, `PG32UQX`, etc.) before bounded OLED model tokens (`OLED`, `QD-OLED`, `AW3423`, `PG32UCDM`, `321URX`, `G80SD`, `MEG 342C`, etc.).
4. **DXGI `IDXGIOutput6::GetDesc1` HDR ABL Heuristic:** Evaluated when true HDR is active (`MinLuminance <= 0.0005`, `MaxLuminance >= 450`, `MaxFullFrameLuminance <= 310`, `MaxLuminance / MaxFullFrameLuminance >= 1.75`).

| Detected Panel | Active Preset Type | Geometry & Motion | Luminance & Glow Safeguards |
| :--- | :--- | :--- | :--- |
| **LCD / IPS / VA / Mini-LED** | Any 2D or 3D preset | Canonical 2D/polar/slanted grid or 3D perspective | Uncapped brightness (`Gain 1.00`), anti-banding dither |
| **OLED** | `operator` (1999) | Canonical 2D grid + square ripples + irrational Lissajous pixel-orbit (`±28px` X / `±20px` Y / `180s`) | `75`-nit HDR cap (or `0.52` sRGB gain), `bloomStrength <= 0.22` (including WASAPI beat-sync) |
| **OLED** | Other 2D / Polar presets (`classic`, `megacity`, `resurrections`, *Animatrix*, `nightmare`, `paradise`, etc.) | Canonical 2D / polar / slanted geometry + Lissajous pixel-orbit (`±28px` X / `±20px` Y / `180s`) | `100`-nit HDR cap (or `0.68` sRGB gain), `bloomStrength <= 0.30` (including WASAPI beat-sync) |
| **OLED** | 3D Volumetric presets (`3d`, `trinity`, `morpheus`, `bugs`) | 3D volumetric perspective + irrational camera drift (`±2.4%` over `240s`) | `100`-nit HDR cap (or `0.68` sRGB gain), `bloomStrength <= 0.30` (including WASAPI beat-sync) |

### 2. Power Profiles, Multi-Monitor VSync & DPMS Sleep

- **Shared Per-Profile GPU Environment:** All monitor surfaces share a single `CoreWebView2Environment` with `--disable-renderer-backgrounding --disable-background-timer-throttling --disable-backgrounding-occluded-windows` so Windows/Chromium never throttles secondary 120Hz–240Hz monitors.
- **AC / Battery Power Modes:** `Auto` tracks `SystemEvents.PowerModeChanged` live (`Performance` on AC = high-perf dGPU, native Hz, `1.0x` scale; `Efficiency` on Battery = low-power iGPU, `min(45, Hz)` FPS cap, `0.60x` scale).
- **Hardware DPMS Timer:** Optional `BlankAfterMinutes` pauses audio, disposes active GPU contexts, and sends `SC_MONITORPOWER = 2` so monitors enter hardware sleep cleanly.

### 3. Command-Line Switches

| Command | Description |
| :--- | :--- |
| `MatrixCalmonical.scr /c` *(or double-click)* | Opens the live GPU Configuration & Preview studio (shows onboarding chooser on first run) |
| `MatrixCalmonical.scr --wizard` *(or `--demo`)* | Opens Settings directly into the 7-step auto-rotating Interactive Demo & Setup Wizard |
| `MatrixCalmonical.scr /s [--simulate-oled]` | Launches fullscreen multi-monitor screensaver mode |
| `MatrixCalmonical.scr /p <HWND>` | Embeds lightweight DPI-aware GDI+ preview inside `desk.cpl` |
| `MatrixCalmonical.scr --install` | Registers `.scr` in `HKCU\Control Panel\Desktop` (zero UAC) |
| `MatrixCalmonical.scr --uninstall` | Unregisters current-user Windows screensaver integration |
| `MatrixCalmonical.scr --update` | Opt-in check, SHA-256 verified download, and per-user upgrade to the latest GitHub Release (zero background polling) |
| `MatrixCalmonical.scr --check-updates` | Opt-in read-only check for newer GitHub Releases |
| `MatrixCalmonical.scr --version` *(or `-v`)* | Prints version string and exits (`0`) |
| `MatrixCalmonical.scr --self-test [--simulate-oled]` | Runs headless JSON diagnostics (bundle integrity, display probing, offscreen WebGL pixel readback, hot-swap, audio hooks & 7-step WPF UI checks) |

### 4. Cryptographic Verification & Security

See [**SECURITY.md**](SECURITY.md) for the full offline threat model and vulnerability reporting policy. Verify any release binary in PowerShell:

```powershell
# 1. Verify SHA-256 checksum
Get-FileHash .\MatrixCalmonical-win-x64.scr -Algorithm SHA256
Get-Content .\MatrixCalmonical-win-x64.scr.sha256

# 2. Verify GitHub Actions SLSA build provenance (GitHub CLI)
gh attestation verify .\MatrixCalmonical-win-x64.scr --repo nonlinearsugar/MatrixCalmonical
```

---

## Building from Source

Requires the **.NET 10 SDK** (Windows 11 `net10.0-windows10.0.19041.0`, macOS `net10.0`, or Linux `net10.0`):

```powershell
# 1. Clone Rezmason/matrix at the pinned audited commit
git clone https://github.com/Rezmason/matrix.git vendor/rezmason-matrix
git -C vendor/rezmason-matrix checkout 5ba90490453ceceb6812d6b1bc658a99a92411d0

# 2. Run unit & cross-platform compatibility test suite
dotnet test tests/MatrixCalmonical.Tests/MatrixCalmonical.Tests.csproj -c Release

# 3. Publish standalone single-file binary (win-x64, win-arm64, osx-arm64, osx-x64, linux-x64, or linux-arm64)
dotnet publish src/MatrixCalmonical/MatrixCalmonical.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -p:DebugType=none -p:DebugSymbols=false `
  -o publish-win-x64

New-Item -ItemType Directory -Force -Path dist | Out-Null
Copy-Item publish-win-x64\MatrixCalmonical.exe dist\MatrixCalmonical.scr -Force

# 4. Run headless WebGL pixel-readback & UI self-tests
$p = Start-Process .\dist\MatrixCalmonical.scr -ArgumentList '--self-test' -NoNewWindow -Wait -PassThru -RedirectStandardOutput self-test.json
Get-Content self-test.json
```

---

## License & Upstream Attribution

`MatrixCalmonical` is released under the [MIT License](LICENSE). The 5 bundled procedural Ogg Vorbis audio stems (`src/MatrixCalmonical/Assets/Cc0Audio/cc0_*.ogg`) are dedicated to the public domain under [**CC0 1.0 Universal**](https://creativecommons.org/publicdomain/zero/1.0/). See [CHANGELOG.md](CHANGELOG.md) for version history.

This project gratefully bundles and attributes the following MIT-licensed upstream software (full license texts in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) and inside Settings → **MIT Credits**):
- [**Rezmason/matrix**](https://github.com/Rezmason/matrix) — Jeremy Sachs (`Copyright (c) 2018 Rezmason`, MIT)
- [**regl**](https://github.com/regl-project/regl) — Mikola Lysenko & contributors (MIT)
- [**gl-matrix**](https://github.com/toji/gl-matrix) — Brandon Jones & Colin MacKenzie IV (MIT)
- [**NVorbis**](https://github.com/NVorbis/NVorbis) — Andrew Ward (MIT)
