# Changelog

All notable changes to **MatrixCalmonical** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

---

## [1.8.2] - 2026-12-20

### Added
- **One-Line Per-User Web Bootstrappers (`docs/install.ps1`, `docs/install.sh`):**
  - Windows 11 (`x64` & `ARM64`): `irm https://nonlinearsugar.github.io/MatrixCalmonical/install.ps1 | iex` — auto-detects CPU architecture, downloads the latest zero-`%TEMP%` `.msi` (or portable `.scr` via `-PortableScr`), verifies its SHA-256 digest and optional GitHub SLSA attestation, and installs per-user with zero UAC.
  - macOS & Linux (`x64` & `ARM64`): `curl -fsSL https://nonlinearsugar.github.io/MatrixCalmonical/install.sh | bash` — verifies SHA-256 & optional SLSA provenance, strips macOS quarantine attributes, and runs `--install`.
- **Opt-In SHA-256 Verified In-App Updater (`AppUpdater.cs`, `Program.cs`, `UnixProgram.cs`, `ConfigWindow.xaml`):**
  - Added `--update` and `--check-updates` CLI switches on Windows, macOS, and Linux plus a **Check for Updates** button in the Windows Settings Studio footer.
  - Strictly user-triggered (zero background polling, zero scheduled tasks, 100% offline screensaver playback preserved) with mandatory SHA-256 verification before launching the per-user installer.

### Fixed
- **iOS CI SDK Stability (`MatrixCalmonical.iOS.csproj`, `.github/workflows/release.yml`):**
  - Pinned `<TargetFramework>net10.0-ios26.0</TargetFramework>` (preserving `<SupportedOSPlatformVersion>15.0</SupportedOSPlatformVersion>`) so upstream `.NET 10` workload updates never float against unreleased Xcode 27 SDKs on `macos-latest`.

---

## [1.8.1] - 2026-12-20

### Added
- **Per-User Zero-`%TEMP%` Windows Installer (`.msi`) & SignPath Foundation HSM Pipeline (`packaging/msi/`, `scripts/Build-WindowsMsi.ps1`, `CODE_SIGNING.md`, `.github/workflows/release.yml`):**
  - Added WiX Toolset v5 `Scope="perUser"` installers (`MatrixCalmonical-win-x64.msi` and `MatrixCalmonical-win-arm64.msi`, zero UAC) compiled with `IncludeNativeLibrariesForSelfExtract=false` so `MatrixCalmonical.scr` and its 6 Microsoft-signed native runtime DLLs reside directly under `%LOCALAPPDATA%\Programs\MatrixCalmonical\` with **`0` files extracted to `%TEMP%\.net`** (compatible with ThreatLocker, WDAC, and AppLocker).
  - Updated `ScreensaverInstaller` to register zero-`%TEMP%` MSI layouts in-place without stranding sibling DLLs, published the SignPath Foundation code-signing & zero-network privacy policy (`CODE_SIGNING.md`), validated `packaging/msi/signpath-artifact-config.xml` against the official production `https://app.signpath.io/Web/artifact-configuration/v1.xsd` deep-signing schema (`http://signpath.io/artifact-configuration/v1`), and extended GitHub SLSA Build Provenance Attestations (`actions/attest@v4`) across all **10** release binaries.
- **Dual-Speed (`Calmonical` Default + `1:1 Canonical`) 120fps 10-Bit `SVT-AV1` Showcase & Interactive Gallery (`docs/`, `README.md`):**
  - Rendered and published **34** `120.00 fps` 10-bit `yuv420p10le` `SVT-AV1` videos (`2 × 64.0s` `1280×720` 16-mode showcases + `32 × 15.0s` `960×540` preset hover clips), **32** posters, dual seamless `40fps` hero WebPs, and a live timestamp-preserving `Calmonical ↔ 1:1 Canonical` A/B speed switcher (`M` hotkey).

### Fixed
- **DisplayFusion & Windows 11 `Custom.theme` Screensaver Persistence Hardening (`ScreensaverInstaller.cs`, `ConfigWindow.xaml.cs`):**
  - Automatically neutralizes conflicting `HKCU\Software\Binary Fortress Software\DisplayFusion\ScreenSavers` overrides on `--install` (restarting `DisplayFusion.ui.exe` strictly within the current Windows session ID so its in-memory cache cannot overwrite `SCRNSAVE.EXE` back to legacy screensavers on logoff).
  - Synchronizes `[boot] SCRNSAVE.EXE` in `%LOCALAPPDATA%\Microsoft\Windows\Themes\Custom.theme` using `Encoding.Latin1` (preserving raw `0xA9` `©` bytes without UTF-8 corruption) on install and safely clears only `MatrixCalmonical` entries on uninstall.
  - Added deterministic `<Deterministic>true</Deterministic>` + `<PathMap>` build path normalization across Windows, Android, and iOS projects and wrapped `InitializePreviewWebViewAsync()` in `ConfigWindow_Loaded` with a fallback UI guard.

---

## [1.8.0] - 2026-12-12

### Added
- **Multi-Day `float32` Shader Clock & Mobile `highp` GPU Precision (`scripts/Pack-EngineBundle.ps1`, `ShaderProfileBuilder.cs`, `PATCH_REV=14`):**
  - Promoted `rainPass.vert.glsl`, `rainPass.frag.glsl`, and `palettePass.frag.glsl` from `lowp`/`mediump` (`FP16` on Apple Metal iOS/macOS and Qualcomm Adreno / ARM Mali Android GPUs, which quantized animation time after `17 min` and overflowed `65,504s` to `NaN` after `18.2h`) to `precision highp float;` (`FP32`).
  - Added a pause-aware `float64` shader clock wrapped smoothly modulo `8192.0s` (`float32` ULP `<= 0.000488s`, `8.5x` finer than a `240 Hz` frame indefinitely), wrapped glyph mutation `tick`/`frames` at `LCM(1..16) = 720,720` across WebGL2 and WebGPU so `mod(tick, cycleFrameSkip)` never stalls at `2^24` frames, bounded `screenPos + fract(simTime * 0.07341)` in GLSL & WGSL, and verified **48-hour (`172,800s` / `20,000,003` frame)** GPU uptime in `--self-test`.
- **Universal WebKit / iOS Lossless Ogg Vorbis → 16-Bit PCM WAV Fallback & De-Click Loop Envelopes (`OggVorbisWavTranscoder.cs`, `Assets/mcAudio.js`, `THIRD_PARTY_NOTICES.md`):**
  - Integrated pure-managed MIT `NVorbis` (`0.10.5`) across desktop Unix, Android, and iOS with `/api/cc0-wav/<stem>` and HTTP `206` byte-range `/api/audio-track/<idx>?transcode=wav` endpoints so older iOS and macOS `WKWebView` builds play all 5 `CC0` stems and user `.ogg` music files losslessly with zero duplicate archive bloat.
  - Added WebKit `"interrupted"` `AudioContext` auto-recovery, rising zero-crossing loop boundary snapping (`findZeroCrossLoopBounds`), and `45–50 ms` gain fade-in/fade-out de-click ramps across preset hot-swaps.
- **macOS `IOKit` Raw EDID / DisplayID 2.x Multi-Monitor Probing, Zero-TCC Idle `LaunchAgent` & Homebrew Cask (`UnixDisplayEnvironmentProbe.cs`, `MacAppKitHost.cs`, `UnixDesktopInstaller.cs`, `packaging/homebrew/`):**
  - Correlated raw 128/256-byte `ioreg` (`AppleCLCD2` & `IODisplayConnect`) EDID / DisplayID 2.x blocks per `NSScreen` via `CoreGraphics` `CGDisplayVendorNumber`/`CGDisplayModelNumber`/`CGDisplayIsBuiltin` so generically named external QD-OLED/WOLED monitors engage OLED protection while built-in MacBook Pro `Liquid Retina XDR` Mini-LED displays stay `LcdCanonical`.
  - Added zero-permission `CGEventSourceSecondsSinceLastEventType` idle probing, `--install-idle [minutes]` / `--uninstall-idle` user `LaunchAgent` management, and dual-architecture Homebrew Cask packaging (`packaging/homebrew/Casks/matrixcalmonical.rb`).
- **Linux Wayland Fractional HiDPI, D-Bus/PipeWire Telemetry, `systemd --user` Idle Timer & Verifying Installer (`UnixDisplayEnvironmentProbe.cs`, `LinuxDesktopHost.cs`, `UnixAudioAndPowerProbe.cs`, `packaging/linux/`):**
  - Added native Hyprland (`hyprctl monitors -j`) and Sway (`swaymsg -t get_outputs`) Wayland JSON probing (fractional `1.25x–1.75x` HiDPI scaling, millihertz `240 Hz` refresh rates, HDR detection, normalized DRM EDID connector correlation, and Wayland DPMS standby), GNOME Mutter & KDE Freedesktop D-Bus idle queries, pure PipeWire `pw-dump` active-audio detection, `--install-idle` `systemd --user` `.service`/`.timer` units, and `packaging/linux/install-linux.sh`.
- **Android 13+ `READ_MEDIA_AUDIO` / SAF Track Importer & iOS `Files.app` / `UIDocumentPicker` + AltStore Feed (`AndroidDisplayAndHost.cs`, `IosAppHost.cs`, `docs/altstore.json`):**
  - Added on-demand `📁 Device Music` (`READ_MEDIA_AUDIO` / `Files.app` `Documents`) and zero-permission `🎵 Import Tracks` multi-select document pickers (`ACTION_OPEN_DOCUMENT` on Android; `UIDocumentPickerViewController` on iOS/iPadOS), optional persistent `ANDROID_SIGNING_KEYSTORE_B64` CI APK signing support, `LoopbackOnlyWkNavigationDelegate` `127.0.0.1` isolation on iOS, and a live AltStore 2.x / SideStore / Feather source feed (`docs/altstore.json`).
- **1:1 7-Step Wizard Parity, Era Quick-Filter Pills, Zero-PII Portable Profile Export/Import & Studio Keyboard Shortcuts (`ConfigWindow`, `UnixStudioUiHtml.cs`, `SaverConfig.cs`):**
  - Brought Wizard Step 2 Era Quick-Filter Pills, Step 4 Typography Mix-and-Match, Step 5 DPMS Sleep quick-pills, Step 6 inline `🔊 Audition Sound`, Step 7 launch actions, and pre-Wizard `Cancel` snapshot rollback to 1:1 parity across Windows WPF, macOS, Linux, Android, and iOS.
  - Added Manual Studio Era Quick-Filter Pills (`All`, `Films`, `Animatrix`, `3D`, `Lore`), cross-OS **Export / Import Profile (`.json`)** (automatically stripping local filesystem paths and monitor hardware IDs on export while preserving destination host music paths & monitor overrides on import), and keyboard shortcuts (`Ctrl+S`/`Cmd+S` Save, `F5`/`Ctrl+T` Test Fullscreen, `Escape` rollback/close, `Left`/`Right` Wizard option stepping).

### Fixed
- **Audio Tag Parser, Loopback Server & Windows Sleep / Lifecycle Hardening (`LocalMusicLibraryIndexer.cs`, `UnixLoopbackServer.cs`, `InputExitHook.cs`, `ScreensaverRunner.cs`, `SaverForm.cs`, `WebViewEnvironmentHost.cs`):**
  - Added sample-accurate Ogg Vorbis (`0x01vorbis`) and Opus (`OpusHead` `48 kHz` + `pre_skip`) tail `granule_position` duration extraction, stripped trailing UTF-16 BOMs in dual-BOM ID3v2.3 `TXXX` frames, and hardened 64-bit `WalkIsoBoxes` / `ParseAsfWma` container bounds.
  - Upgraded `UnixLoopbackServer` to a 4 KB `ArrayPool<byte>` chunked HTTP request parser with RFC 9110 suffix byte-range (`Range: bytes=-N`) and `416 Range Not Satisfiable` responses, fixed mobile `/api/cycle-preset` local-audio preservation, and added non-clobbering `/api/apply-preset` transitions.
  - Fixed a `ManualResetEventSlim` handle leak in `InputExitHook.Install()`, cleared pooled `SaverForm` closures on warm-pool exit, locked down `SaverForm` GPU process-failure / context-loss recovery when `_osDisplayCurrentlyOff == true` during DisplayPort HPD link-down monitor sleep, quarantined corrupt `config.json` files (`config.json.corrupt`) with atomic self-healing, and swept dead-PID `%TEMP%` WebView2 fallback folders.

---

## [1.7.0] - 2026-12-11

### Added
- **Native macOS (`osx-arm64`, `osx-x64`), Linux (`linux-x64`, `linux-arm64`), Android (`.apk`), and iOS / iPadOS (`.ipa`) Releases (`Unix/`, `MatrixCalmonical.Android/`, `MatrixCalmonical.iOS/`, `.github/workflows/release.yml`):**
  - **macOS (`MatrixCalmonical.app` + `matrixcalmonical` CLI):** Native `.NET 10` single-file builds with typed `arm64`/`x86_64` Objective-C bindings (`MacAppKitHost.cs`) to `AppKit.framework` & `WebKit.framework` (`NSScreenSaverWindowLevel` per-monitor borderless `WKWebView` windows, ProMotion `120Hz+` / `240Hz` refresh detection, `SPDisplaysDataType` OLED probing, `CoreAudio.framework` `kAudioDevicePropertyDeviceIsRunningSomewhere` active-sound guard, `CoreGraphics.framework` `CGDisplayIsAsleep` monitor-sleep audio/GPU shutoff, dark Aqua Settings Studio & 7-Step Wizard, and `~/Applications/MatrixCalmonical.app` `--install`).
  - **Linux (`matrixcalmonical` for Wayland & X11):** Native `.NET 10` single-file builds (`LinuxDesktopHost.cs`) dynamically binding `libgtk-3.so.0` + `libwebkit2gtk-4.1.so.0` / `4.0.so.37` for per-monitor fullscreen windows with automatic isolated Chromium/Chrome/Brave/Edge `--app` / `--kiosk` / `--headless=new` fallback, kernel `/sys/class/drm/card*-*/edid` DisplayID 2.x & EDID OLED detection (`xrandr` / `wlr-randr`), `/proc/asound` + `pactl` active-audio guard, DRM `dpms` display-sleep shutoff, read-only `playerctl` MPRIS ticker, and `~/.local/bin` + Freedesktop `.desktop` `--install`.
  - **Android (`MatrixCalmonical-android.apk` — Universal `arm64-v8a` & `x86_64`):** Native `.NET 10 for Android` app + OS **`DreamService` Screen Saver / Daydream** (`Settings -> Display -> Screen saver` & Android TV Ambient Screensaver) with 120Hz/144Hz LTPO high-refresh display mode selection, AMOLED burn-in protection, `AudioManager.IsMusicActive` external-audio guard, immediate `OnDreamingStopped` / `OnPause` audio & GPU shutoff, `@xml/network_security_config` + `LoopbackOnlyWebViewClient` air-gap firewall, and responsive touch Studio + 7-Step Wizard.
  - **iOS & iPadOS (`MatrixCalmonical-ios-arm64.ipa`):** Native `.NET 10 for iOS` universal iPhone/iPad package (sideloadable via AltStore, SideStore, Sideloadly, Feather, or Xcode) with `120Hz` ProMotion (`CADisableMinimumFrameDurationOnPhone`), Super Retina OLED burn-in protection, `AVAudioSessionCategory.Ambient` (`OtherAudioPlaying` guard), `IdleTimerDisabled` dock/StandBy mode, and immediate `WillResignActive` / screen-lock audio & GPU shutoff.
  - **Per-Session Capability-Token Loopback Studio, Wizard & Audio Streamer (`UnixLoopbackServer.cs`, `UnixStudioUiHtml.cs`, `Assets/mcAudio.js`):** Ephemeral `127.0.0.1:0` server gated by a per-launch 256-bit capability token and strict `Content-Security-Policy: default-src 'self'` header providing the full 16-preset Settings Studio, 7-Step Auto-Rotating Demo Wizard, touch HUD drawer, HTTP `206 Partial Content` local audio streaming, Web Audio 3-band (`Bass`, `Mid`, `Onset`) `AnalyserNode` FFT beat-reactivity, and cryptographic **SLSA Build Provenance Attestations** across all **8 release binaries**.

### Fixed
- **Codebase Audit Fixes (`LocalByoaPlayer.cs`, `ConfigWindow.xaml.cs`, `LocalMusicLibraryIndexer.cs`, `EngineExtractor.cs`, `Pack-EngineBundle.ps1`):**
  - Prevented synchronous recursion / infinite `OnMediaFailed` retry loops in `LocalByoaPlayer` when every track in a playlist is offline or unreadable (`_consecutiveFailures` circuit breaker).
  - Fixed `ConfigWindow` live volume slider dragging restarting Track `0` from `0:00` on every slider tick during local music audition (`SetVolume` / `__mcSetAudioVolume` applied in-place).
  - Raised `LocalMusicLibraryIndexer` Ogg Vorbis / Opus page scanning from `12` pages (~48 KB) to `512` pages (`4 MB` cap) with partial-packet comment recovery so `.ogg`/`.opus` tracks embedding large `METADATA_BLOCK_PICTURE` cover art retain all metadata tags.
  - Added MPEG `Xing`/`Info` VBR, Fraunhofer `VBRI`, and CBR frame-header duration computation plus `TXXX`/`TXX` user text frames (`ALBUMARTIST`, `COMPOSER`) to `LocalMusicLibraryIndexer` so `.mp3` files without ID3 `TLEN` report accurate track durations while reading `< 4 KB`.
  - Made `LocalMusicLibraryIndexer` cache dictionary keys and `EngineExtractor` Zip-Slip / mutex guards OS-aware (`StringComparer.Ordinal` on case-sensitive Linux filesystems; Unix-safe mutex naming) and normalized path separators in `scripts/Pack-EngineBundle.ps1` (`PATCH_REV=12`).

---

## [1.6.0] - 2026-12-07

### Added
- **OS Display-Sleep Win32 Power Notification Hooks (`SaverForm.cs`, `ScreensaverRunner.cs`, `AudioSessionCoordinator.cs`, `NativeWin32.cs`):**
  - Subscribed active screensaver windows to Win32 `RegisterPowerSettingNotification` for `GUID_CONSOLE_DISPLAY_STATE`, `GUID_SESSION_DISPLAY_STATUS`, and `GUID_MONITOR_POWER_ON` (`WM_POWERBROADCAST` / `PBT_POWERSETTINGCHANGE`) plus `WM_SYSCOMMAND` (`SC_MONITORPOWER`).
  - The instant Windows or hardware DPMS powers down the monitors (`PowerMonitorOff == 0`), `MatrixCalmonical` immediately stops and mutes all screensaver audio, halts WASAPI loopback timers, and disposes WebView2 GPU contexts (`0` audio output and `0%` GPU load while screens sleep), exiting cleanly when displays wake back up.
- **High-Throughput Header-Only Local Music Metadata Indexer & Incremental Cache (`LocalMusicLibraryIndexer.cs`, `OfficialSoundtrackCatalog.cs`, `LocalByoaPlayer.cs`):**
  - Extracts embedded tags (`Title`, `Artist`, `AlbumArtist`, `Album`, `Composer`, `Genre`, `Year`, `TrackNumber`, `DiscNumber`, and `DurationSeconds`) directly from file headers while `Seek`-skipping multi-MB cover-art blocks and audio frames across **`.flac`**, **`.mp3`** (`ID3v2.2`/`2.3`/`2.4` + `ID3v1.1`), **`.m4a`/`.mp4`/`.aac`** (`ISO ilst`), **`.ogg`/`.opus`** (`Vorbis`/`OpusTags`), **`.wav`** (`RIFF INFO` + `ID3`), **`.wma`** (`ASF` descriptors), and **`.m3u`/`.m3u8`** playlists.
  - Persists an incremental `(FilePath, FileLength, LastWriteUtcTicks)` fingerprint cache at `%LOCALAPPDATA%\MatrixCalmonical\music-index-v1.json` for sub-20ms warm library validation across multi-thousand-track collections.
  - Multi-field tag scoring automatically recognizes *Matrix* and *Animatrix* albums/tracks (even on files named `01.flac`) and pairs them per visual mode, with per-mode **Album**, **Artist / Composer**, **Genre**, and **`.m3u8` Playlist / Folder** overrides in Settings (`/c`) and tag-formatted `Artist — Title [Album]` readouts on the OLED-orbiting CRT `"NOW PLAYING"` HUD.

### Changed
- **100% Local-Only Audio Architecture (`SmtcMediaBridge.cs`, `SaverConfig.cs`, `DemoWizardCatalog.cs`, `ConfigWindow`):**
  - Removed active cloud browser `--app` launching, Spotify/YouTube protocol handoff, and `SMTC TryPlayAsync()` calls so `MatrixCalmonical` remains strictly 100% offline and can never unpause pre-existing browser tabs.
  - Kept Windows `SMTC` strictly read-only (`TryReadNowPlayingLineAsync`) alongside passive `WASAPI Loopback` beat-reactivity when external desktop audio is already playing, and migrated legacy `v1.5.0` `config.json` audio enums transparently without losing saved visual settings.
- **Seamless Calm README Hero Preview & 120fps 10-Bit `SVT-AV1` Showcase (`docs/`):**
  - Re-rendered `docs/images/hero-operator.webp` as a seamless 40fps (`25 ms`/frame) crossfade-looped Calm Ambient preview (`DitherMagnitude = 0.0`, zero jump cuts) and upgraded `docs/video/matrixcalmonical-showcase-120fps-av1.mp4` (`64.0s`) and all 16 `docs/video/presets/preset-*.mp4` (`15.0s`) hover videos to `120.00 fps` 10-bit `yuv420p10le` `SVT-AV1` (`-preset 4`).

---

## [1.5.0] - 2026-12-07

### Added
- **Mode-Matched Official *Matrix* & *Animatrix* Soundtracks + 4-Tier Audio Engine (`OfficialSoundtrackCatalog.cs`, `AudioSessionCoordinator.cs`, `CoreAudioController.cs`, `SmtcMediaBridge.cs`, `LocalByoaPlayer.cs`, `Assets/mcAudio.js`, `PATCH_REV=11`):**
  - **Off (Muted) by Default & Primary Monitor Only:** `CoreWebView2.IsMuted = true` is strictly enforced across all secondary monitors and on the primary display whenever WebView audio is disabled.
  - **Windows Core Audio Active-Sound Guard (`mmdevapi.dll`):** Probes `IAudioMeterInformation::GetPeakValue` before starting audio (`RespectExistingAudio = true`) so the screensaver stays automatically silent if another app, call, or video is already playing audio.
  - **Official Cloud Soundtracks (Spotify & YouTube Music Out of the Box):** Pairs all **16 visual modes** (plus *Calm* vs. *Canonical* on `operator`) with live `oEmbed`-verified official *Matrix* trilogy, *Resurrections*, and *The Animatrix* releases on **Spotify Desktop** (`spotify:album:` / `spotify:track:`) and **YouTube Music** (`https://music.youtube.com/watch?...`, launched in a lowered background `--app` window using the user's signed-in browser profile and closed cleanly via `HWND`-diff tracking + `SMTC TryPauseAsync()` on wake), with per-mode custom overrides (`PresetMusicOverrides`), global lock, and automatic 4.0-second offline fallback (`Local BYOA -> Mode-Matched CC0 Stem`).
  - **Bundled 5-Track `CC0 1.0 Universal` Offline Suite (`Assets/Cc0Audio/`):** Ships 5 gapless stereo Ogg Vorbis loops (`cc0_lobby_breakbeat.ogg`, `cc0_chateau_techno.ogg`, `cc0_architect_orchestral.ogg`, `cc0_animatrix_ambient.ogg`, `cc0_detective_glitch.ogg`) dedicated to the public domain (`CC0 1.0`) and auto-matched to each visual preset.
  - **Procedural Matrix Mainframe Synth (`0 KB`) & Local BYOA Folder/File Player:** Adds 5 preset-coupled real-time Web Audio voices (*Mainframe*, *Meditative*, *Volumetric*, *Zion Archive*, *Sentinel Storm* with procedural thunder) plus a `.flac`/`.mp3`/`.wav`/`.ogg`/`.m4a`/`.wma` local player with cosine fade-in and mode-matched filename prioritization.
  - **OLED-Clamped `WASAPI Loopback` Audio-Reactive Rain & Orbiting `"NOW PLAYING"` HUD:** Optional 30 Hz `AUDCLNT_STREAMFLAGS_LOOPBACK` beat/bass/mid envelope modulates `rippleIntensity`, `bloomStrength` (hard-clamped to `<= 0.22` on OLED `operator` and `<= 0.30` on other OLED modes), and `cycleSpeed`, paired with an optional Lissajous-orbiting `#__mc_now_playing` CRT ticker and dynamic hardware Media/Volume key (`0xAD`–`0xB3`) passthrough (`InputExitHook.cs`).
- **7-Step Guided Demo Wizard & Live Preview Audition:** Added Step 6 (**Audio, Official Soundtracks & Beat-Sync**) to the Interactive Demo & Setup Wizard (`TotalSteps = 7`), a **`🔊 Audition`** toggle in the live preview card, and the full per-mode pairing/override studio in `/c` Settings.
- **64-Second 16-Mode 60fps Showcase & Interactive 15-Second Hover-Video Gallery (`docs/index.html`):**
  - Re-rendered `docs/video/matrixcalmonical-showcase-60fps.mp4` (`64.0s @ 60fps`) covering **all 16 modes** at an exact `4.0s` per mode ordered by popularity, hosted on GitHub Pages for instant full-resolution click-to-play playback from `README.md`.
  - Added sixteen `15.0s @ 60fps` mode clips (`docs/video/presets/preset-*.mp4`) to the interactive **Visual Presets Gallery**, playing 15 seconds of live 60fps video when any preset screenshot is moused over.

---

## [1.4.0] - 2026-12-06

### Added
- **Non-Mandatory First-Launch Onboarding Chooser:** On first interactive `/c` launch (`!FirstRunCompleted`), `ConfigWindow` presents three clear workflows alongside the live GPU preview:
  1. **Launch Interactive Demo & Setup Wizard *(Recommended)*** — guided auto-rotating showcase.
  2. **Use Full Recommended Defaults** — applies and saves **Calm Ambient** *Operator* defaults with smart hardware OLED auto-detection in one click.
  3. **Go Full Manual** — opens all granular shader, HSL palette, and per-monitor controls immediately.
- **6-Step Auto-Rotating Interactive Demo & Setup Wizard (`DemoWizardCatalog.cs`, `ConfigWindow`):**
  - Cycles options live every `3.6s` on the warm WebView2 GPU preview (`⟳ Auto-Rotate Demo: ON`, countdown progress banner, `◀ Prev` / `Next ▶` turntable controls, and automatic lock-on-click per step) across **1 · Pacing & Energy** (4 modes including *Calm Ambient*, *Zen Stillness*, *Canonical Film 1:1*, and *Overclocked Surge*), **2 · Film & Animatrix World** (all 16 presets with category filters), **3 · Scale, Density & Glow**, **4 · Color Signature & Alphabet** (7 phosphor palettes + font/mirror overrides), **5 · OLED Protection, Power & Sleep** (hardware auto-detect, force-all OLED care, 120Hz+ performance, whisper eco, and 0/15/30/60m DPMS sleep buttons), and **6 · Profile Summary & One-Click Screensaver Registration**.
  - Prominent **`✦ Demo & Wizard`** / **`✦ Guided Demo & Setup Wizard`** buttons in the Settings studio plus **`--wizard`** and **`--demo`** CLI flags allow re-launching the guided showcase anytime, while **`Use Full Defaults`** and **`Cancel → Full Manual`** (with full pre-wizard snapshot rollback) remain accessible on every wizard step.
- **Expanded Self-Test & Unit Test Coverage:** Extended `--self-test` (`RunOffscreenConfigUiCheck`) to verify Welcome Chooser, all 6 Interactive Wizard steps, and Manual Studio surface transitions headlessly, and expanded `MatrixCalmonical.Tests` to `115` passing xUnit tests.

---

## [1.3.0] - 2026-12-06

### Changed
- **Rebrand to `MatrixCalmonical`:** Renamed the project, single-file binary (`MatrixCalmonical.scr` / `MatrixCalmonical-win-x64.scr` / `MatrixCalmonical-win-arm64.scr`), C# namespaces (`MatrixCalmonical`), user paths (`%APPDATA%\MatrixCalmonical` & `%LOCALAPPDATA%\MatrixCalmonical`), and WinGet package identifier (`nonlinearsugar.MatrixCalmonical`) to reflect the dual **Calm Ambient (Default)** + **1:1 Canonical** design philosophy.
- **Seamless Upgrade Migration:** Added automatic first-launch migration from legacy `%APPDATA%\MatrixCanonical\config.json` (`SaverConfig.LoadWithLegacyFallback`) so existing users retain saved presets, custom palettes, and per-monitor panel overrides without reconfiguration, and taught `--uninstall` to clean up legacy `MatrixCanonical` `HKCU` registrations cleanly.

---

## [1.2.0] - 2026-12-06

### Added
- **Prominent Calm vs. Canonical Behavior Mode Toggle:** Added a top-level segmented mode selector in `/c` Settings (`SaverBehaviorMode` in `SaverConfig.cs`, `ConfigWindow.xaml`, `ShaderProfileBuilder.cs`):
  - **Calm Ambient (Default):** Selected out of the box for relaxed screensaver viewing with slower fall/cycle rates, ~50% stream sparsity, softer CRT bloom, and smooth `sin²` distance-faded ripple waves.
  - **Canonical (1:1 Film / Upstream):** Restores authentic `Rezmason/matrix` film speeds, full `1.0` rain density, crisp `0.75` step-ripple envelopes (`canonicalRipple=1` in GLSL & WGSL, `PATCH_REV=10`), and full CRT bloom while preserving automatic OLED luminance/orbit safeguards on OLED displays.
- **The Animatrix (2003) Preset Collection:** Added 3 curated *Animatrix*-inspired presets built directly on the embedded MSDF/surface-texture shader pipeline:
  - `second_renaissance` (*The Second Renaissance* — radial Coptic `isPolar` Zion Archive mandala with `metal` glyph texture and burnt amber-gold grading).
  - `beyond` (*Beyond* — Koji Morimoto's haunted-house gravity anomaly with slow floating `huberfishD` glyphs, lavender/cyan/sunlit-white gradient, and spatial `circle` glitch ripples).
  - `detective_noir` (*A Detective Story* — Shinichiro Watanabe's high-contrast silver-ink monochrome noir with `12°` slanted mirrored katakana and `pixels` grain).
- **Full Upstream `Rezmason/matrix` Variant Lineup (16 Presets Total):** Exposed all remaining bundled upstream presets (`trinity`, `morpheus`, `bugs`, `palimpsest`, `twilight`, `neomatrixology`) with GPU surface-texture preloading (`sand`, `pixel_grid`, `mesh`, `metal`) for instant ~20 ms hot-swaps, volumetric 3D OLED drift support on `trinity`/`morpheus`/`bugs`, and matching `/p` `desk.cpl` mini-preview palettes.

---

## [1.1.6] - 2026-12-06

### Added
- **Settings UI Build Metadata Stamp:** Embedded exact UTC compile timestamps into assembly metadata (`[AssemblyMetadata("BuildTimestampUtc", ...)]`) via MSBuild so build dates and times survive `PublishSingleFile` bundling and file copies (`BuildInfo.cs`).
- **Header Version Badge & Timestamp Line:** Added a monospace version/commit badge (`vX.Y.Z (shortSha)`), local build date/time with UTC offset (`Build: YYYY-MM-DD · HH:MM:SS (±HH:MM)`), full UTC/local hover tooltip, and versioned window title in `/c` Settings (`ConfigWindow.xaml`, `ConfigWindow.xaml.cs`).
- **Automated Stamp Verification:** Extended `--self-test` (`ConfigUiVerificationResult`) and `Win11CompatibilityMatrixTests` (`106` total xUnit tests) to verify embedded build metadata and rendered UI stamp text in CI.

---

## [1.1.5] - 2026-12-06

### Changed
- **O(1) Frame Catch-Up & Shader Clamping (`PATCH_REV=9`):** Replaced linear `while` frame catch-up loops in WebGL (`js/regl/main.js`) and WebGPU (`js/webgpu/main.js`) with O(1) modular arithmetic to prevent post-sleep stalls; clamped sub-pixel canvas, FBO mip pyramids, and WebGPU `dispatchWorkgroups` counts to `>= 1`, and clamped WGSL `gridCoord` indices within storage buffer bounds.
- **Strict Compiler Warning Gate:** Enabled `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` directly in `MatrixCalmonical.csproj`, `release.yml`, and `Run-SemiannualRefresh.ps1`, and switched CI process runners to concurrent async `StandardOutput`/`StandardError` pipe draining before `WaitForExit()`.

### Fixed
- **Windows 11 Display, DXGI & Auto Color Management (ACM) Edge Cases:**
  - Distinguished Windows 11 ACM (`WideColorEnforced` SDR) from true BT.2020 PQ HDR when DXGI output matching falls back (`PanelDetector.cs`).
  - Handled Clone/Duplicate multi-target GDI topologies safely by applying OLED protection whenever any cloned target on the shared source is OLED.
  - Deduplicated multi-adapter `HMONITOR` entries deterministically and sanitized `NaN`, `Infinity`, negative, or out-of-range luminance floats reported by buggy GPU/monitor firmware (`DxgiProbe.cs`).
  - Filtered zero-area virtual/ghost monitors and truncated EDID `0xFC` monitor names cleanly at `\0`, `\r`, or `\n`.
- **WebGL / WebGPU Context & Device Loss Recovery:**
  - Fixed WebGPU background preloader paths (`bloomBlur.wgsl` and `bloomCombine.wgsl` instead of non-existent `bloomPass.wgsl`) and null-guarded `navigator.gpu`, `requestAdapter()`, `requestDevice()`, and `isRunningSwiftShader()`.
  - Added `webglcontextlost`/`webglcontextrestored` and WebGPU `device.lost` recovery hooks paired with a 60-second sliding-window recovery budget (`TryConsumePreviewRecoveryBudget`) in `/c` and `/s`.
- **Lifecycle, Concurrency & File-Lock Resilience:**
  - Rewrote `ScreensaverRunner.TryAcquireActiveSaverMutex` (`ActiveSaverLease`) with an in-process non-reentrant dictionary + dedicated background mutex-owner thread so async continuations (`Test Fullscreen` and low-core ThreadPool work-stealing) never hit same-thread Win32 `Mutex` re-entrancy or cross-thread `ReleaseMutex` failures.
  - Added monotonic generation guards across async WebView2 attach and warm-pool activation (`CanRevealAfterWarmActivation`), suppressed false exits on DPMS `SC_MONITORPOWER` `DisplaySettingsChanged` events, and hooked `PowerModes.Suspend` + `SessionEnding` for deterministic teardown.
  - Added 24-file `CoreSentinelFiles` bundle integrity verification with Windows Defender directory-lock retries (`EngineExtractor.cs`), `NaN`-safe config clamping (`ClampFinite`), temp `UserDataFolder` fallback (`WebViewEnvironmentHost.cs`), and DPI-scaled glyph cells in `/p` (`MiniPreviewHost.cs`).

### Added
- **Windows 11 Compatibility Matrix Suite:** Added 51 simulated hardware/software compatibility and regression tests in `Win11CompatibilityMatrixTests.cs` (`105` total tests in `v1.1.5`).

---

## [1.1.4] - 2026-12-06

### Changed
- **Unified 2D OLED Protection Across All 2D Presets:** Updated `ShaderProfileBuilder` so all six 2D presets (`operator`, `classic`, `megacity`, `resurrections`, `nightmare`, `paradise`) preserve canonical 2D shader coordinates on OLED displays via irrational 2D Lissajous pixel-orbiting (`Oled2dLissajousOrbit`) plus SDR/HDR luminance and bloom caps, reserving 3D volumetric camera drift (`Oled3dVolumetricDrift`) exclusively for the `3d` preset. Mixed OLED + IPS/VA multi-monitor setups now always render matching preset geometry.

### Fixed
- **Paradise Polar & Nightmare Slanted Geometry on OLED:** Fixed an issue where forcing `volumetric=true` on OLED bypassed `isPolar` (`paradise` radial sunburst dome) and `slant` (`nightmare` 22.5° diagonal rain) in `rainPass.frag.glsl` / `rainPass.wgsl`, causing unexpected 3D zoom-in fly-through.
- **EDID Prefix Collision on MSI Curved VA Monitors:** Replaced short substring OLED tokens (such as `"342C"` and `"AW2725"`, which false-positived on `MSI MAG 342CQR` / `MAG 342CQR E2` VA LCDs and `AW2725QF` IPS) with exact model codes (`"MEG 342C"`, `"AW2725DF"`, `"AW2725Q"`, etc.) enforced by alphanumeric token-boundary matching (`ContainsBoundedModelToken`), added explicit VA/IPS exclusions (`342CQR`, `342CQPV`, `AW2725QF`, `AW2725DM`), and tightened the DXGI HDR ABL heuristic (`MaxLuminance >= 450` nits and peak/full-frame ratio `>= 1.75x`).
- **`desk.cpl` Cross-Process Owner Deadlock:** Removed cross-process `GWLP_HWNDPARENT` owner assignment in `ConfigWindow.OnSourceInitialized` when launched via `desk.cpl` (`/c:<HWND>`), centering over the launcher rectangle instead so closing Settings never deadlocks against `desk.cpl`'s blocked `WaitForSingleObject` UI thread; hardened `/p` child teardown (`WS_EX_NOPARENTNOTIFY` + `WM_CLOSE`/`WM_DESTROY` exit).

---

## [1.1.3] - 2026-12-06

### Fixed
- **Bounded WebView2 Crash-Recovery Budget:** Fixed `SaverForm.AttachWebViewAsync` resetting `_processRecoveryAttempts` on recovery re-attaches, enforcing a strict 2-recovery-per-60s budget (`ClassifyProcessFailure`: `Ignore` for utility/plugin exits, `Reload` for renderer/GPU resets, `RecreateWebView` for browser process exits).
- **Settings Preview Browser Crash Recovery:** Replaced the dead WPF `WebView2` control (`RecreatePreviewWebView`) before re-initializing with a new `CoreWebView2Environment` after a browser process crash, and guarded `WebViewEnvironmentHost.InvalidateEnvironment` by instance reference so sibling screens cannot evict an already-recreated environment.
- **Non-Committing Fullscreen Test (`/c`):** Changed **Test Fullscreen (/s)** to run against an in-memory `SaverConfig.Clone()` snapshot (`SaverForm.SessionConfig`) rather than saving to `config.json`, preserving **Cancel** semantics.
- **Single Cancelable `requestAnimationFrame` Loops (`PATCH_REV=8`):** Replaced boolean flags with cancelable `requestAnimationFrame` handles in both the OLED Lissajous orbit script and WebGPU `renderLoop` so rapid pause/resume cycles can never fork duplicate render loops.
- **Resilient Config, Installer & Extractor Operations:** Made config version migration saves best-effort, added transient sharing-violation retries in `SaverConfig.Save()`, added `ERROR_INSUFFICIENT_BUFFER` retry loops around `QueryDisplayConfig`, staged installer `.scr` copies atomically with rollback, ordered extractor stamp writes last, swept orphaned staging directories, and added silent cursor-restoring crash guards in `/s`.

---

## [1.1.2] - 2026-12-06

### Added
- **Zero-UAC Per-User Screensaver Installer (`ScreensaverInstaller.cs`):** Added `--install` and `--uninstall` CLI flags plus a **Set as Screensaver** button in `/c` Settings to copy and register `MatrixCalmonical.scr` under `HKCU\Control Panel\Desktop` (with 8.3 short/long path resolution for `%USERPROFILE%` paths containing spaces) without requiring Administrator privileges.
- **Version Flag & Unit Test Suite:** Added `--version` (`-v`) CLI output and introduced the `MatrixCalmonical.Tests` xUnit test project (`CoreUnitTests.cs`), wired into GitHub Actions CI.

### Fixed
- **Crash, Sleep & Session Lifecycle Hardening:** Added `CoreWebView2.ProcessFailed` recovery, `SystemEvents.DisplaySettingsChanged` and `SessionSwitch` teardown hooks, WebView pause before `SC_MONITORPOWER` DPMS blanking, Evergreen WebView2 Runtime availability checks, and atomic single-fire `WH_KEYBOARD_LL`/`WH_MOUSE_LL` exit dispatch.
- **GPU & GDI Resource Hygiene (`PATCH_REV=7`):** Halted `tickOrbit` `requestAnimationFrame` callbacks while standby/paused, evicted failed texture/shader promises from cache instead of poison-caching, reused `drawToScreen` across hot-swaps, cached GDI+ brushes/glyph strings in `/p` (`MiniPreviewHost`), added cross-process `Local\MatrixCalmonical_EngineExtract` mutex + Zip-Slip path validation, and SHA-pinned third-party GitHub Actions.

---

## [1.1.1] - 2026-12-06

### Security & Provenance
- **SLSA Build Provenance Attestations:** Integrated `actions/attest@v4` into `.github/workflows/release.yml` (`id-token: write`, `attestations: write`) to generate cryptographic Sigstore/GitHub Artifact Attestations for both `MatrixCalmonical-win-x64.scr` and `MatrixCalmonical-win-arm64.scr`, verifiable offline/CLI via `gh attestation verify`.

---

## [1.1.0] - 2026-12-05

### Changed
- **.NET 10 LTS Runtime Upgrade:** Migrated target framework to `net10.0-windows` (`.NET 10 LTS`) and updated `Microsoft.Web.WebView2` to `1.0.4370.26`.

### Added
- **Automated Semiannual Maintenance Workflow:** Added `VENDOR_PIN.json`, `scripts/Run-SemiannualRefresh.ps1`, and `.github/workflows/semiannual-update.yml` to audit `.NET 10 SDK`, `Microsoft.Web.WebView2`, upstream `Rezmason/matrix`, and GitHub Actions drift twice yearly, run full `win-x64`/`win-arm64` builds and headless WebGL self-tests, and open a verified maintenance PR.

---

## [1.0.0] - 2026-12-05

### Added
- **Initial Release of MatrixCalmonical:** Standalone, zero-daemon, 100% offline single-file Windows `.scr` screensaver (`win-x64` & `win-arm64`) powered by Jeremy Sachs' MIT-licensed [`Rezmason/matrix`](https://github.com/Rezmason/matrix) shader engine.
- **120Hz+ Multi-Monitor VSync & PerMonitorV2 DPI Calibration:** Borderless physical-pixel WinForms WebView2 hosts sharing one GPU environment per power profile, unlocked against background frame throttling, with uniform physical glyph sizing across 16:9, 21:9, and 32:9 displays.
- **Hardware-Probed Per-Monitor OLED Burn-In Protection:** 4-tier detection waterfall (User/CLI override -> DisplayID 2.x `Tag 0x21` -> EDID `0xFC` & DisplayConfig names with Mini-LED exclusions -> DXGI `IDXGIOutput6::GetDesc1` HDR ABL heuristic) applying irrational Lissajous pixel-orbiting, 3D volumetric drift, bloom caps, and calibrated SDR/HDR luminance limits.
- **Instant 3-Tier `/c` Settings UI & `/p` Preview:** Dark WPF configuration dialog with 0 ms uniform/palette updates, ~20 ms in-place REGL pipeline hot-swaps against preloaded MSDF font atlases/GLSL shaders, pre-warmed fullscreen test pool, battery-aware power profiles (`Auto` / `Performance` / `Efficiency`), optional DPMS monitor sleep, and lightweight GDI+ `/p` `desk.cpl` mini-preview.
- **Headless `--self-test` Diagnostics:** Built-in WebGL pixel-readback and offscreen WPF UI verification mode running in CI.

[1.8.2]: https://github.com/nonlinearsugar/MatrixCalmonical/compare/v1.8.1...v1.8.2
[1.8.1]: https://github.com/nonlinearsugar/MatrixCalmonical/compare/v1.8.0...v1.8.1
[1.8.0]: https://github.com/nonlinearsugar/MatrixCalmonical/compare/v1.7.0...v1.8.0
[1.7.0]: https://github.com/nonlinearsugar/MatrixCalmonical/compare/v1.6.0...v1.7.0
[1.6.0]: https://github.com/nonlinearsugar/MatrixCalmonical/compare/v1.5.0...v1.6.0
[1.5.0]: https://github.com/nonlinearsugar/MatrixCalmonical/compare/v1.4.0...v1.5.0
[1.4.0]: https://github.com/nonlinearsugar/MatrixCalmonical/compare/v1.3.0...v1.4.0
[1.3.0]: https://github.com/nonlinearsugar/MatrixCalmonical/compare/v1.2.0...v1.3.0
[1.2.0]: https://github.com/nonlinearsugar/MatrixCalmonical/compare/v1.1.6...v1.2.0
[1.1.6]: https://github.com/nonlinearsugar/MatrixCalmonical/compare/v1.1.5...v1.1.6
[1.1.5]: https://github.com/nonlinearsugar/MatrixCalmonical/compare/v1.1.4...v1.1.5
[1.1.4]: https://github.com/nonlinearsugar/MatrixCalmonical/compare/v1.1.3...v1.1.4
[1.1.3]: https://github.com/nonlinearsugar/MatrixCalmonical/compare/v1.1.2...v1.1.3
[1.1.2]: https://github.com/nonlinearsugar/MatrixCalmonical/compare/v1.1.1...v1.1.2
[1.1.1]: https://github.com/nonlinearsugar/MatrixCalmonical/compare/v1.1.0...v1.1.1
[1.1.0]: https://github.com/nonlinearsugar/MatrixCalmonical/compare/v1.0.0...v1.1.0
[1.0.0]: https://github.com/nonlinearsugar/MatrixCalmonical/releases/tag/v1.0.0
