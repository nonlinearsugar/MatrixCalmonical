# MatrixCanonical

[![License: MIT](https://img.shields.io/badge/License-MIT-00E676.svg)](LICENSE)
[![Windows 10/11](https://img.shields.io/badge/Windows-10%20%7C%2011%20(x64%20%2F%20ARM64)-0078D6.svg)](https://github.com/nonlinearsugar/MatrixCanonical/releases)
[![.NET 10 LTS Single-File](https://img.shields.io/badge/.NET%2010%20LTS-Zero--Daemon%20.scr-512BD4.svg)](src/MatrixCanonical/MatrixCanonical.csproj)
[![100% Offline](https://img.shields.io/badge/Network-100%25%20Offline%20%2F%20Zero%20Telemetry-19241E.svg)](#zero-telemetry--100-offline)
[![Changelog](https://img.shields.io/badge/Changelog-Keep%20a%20Changelog-2E7D32.svg)](CHANGELOG.md)

Zero-daemon, 100% offline, standalone single-file Windows 10/11 GPU screensaver powered by Jeremy Sachs' canonical [`Rezmason/matrix`](https://github.com/Rezmason/matrix) shader & digital-rain engine — engineered with 120Hz+ multi-monitor VSync locking, DisplayID/EDID/DXGI per-monitor OLED burn-in protection, DPI-calibrated symbol sizing, and an instant-hot-swap dark Settings UI.

![MatrixCanonical Settings UI](docs/images/settings-ui.png)

---

## Why MatrixCanonical?

Most desktop Matrix screensavers are either abandoned 32-bit GDI ports that stutter above 60Hz, Electron/wallpaper daemons burning background RAM, or overly bright WebGL loops that risk burning static lines into modern QD-OLED and WOLED monitors.

**MatrixCanonical** packages the faithful `Rezmason/matrix` GLSL/WebGPU shader pipeline directly inside **one portable `.scr` executable**:
- **Zero background service:** Only runs while the screensaver or `/c` settings dialog is open.
- **Built for 120Hz+ & mixed-DPI ultrawides:** One physical-pixel `PerMonitorV2` WinForms WebView2 surface per display (`AutoScaleMode.None`), keeping secondary displays unlocked (`--disable-renderer-backgrounding`, `--disable-background-timer-throttling`, `--disable-backgrounding-occluded-windows`).
- **True per-monitor OLED protection:** Automatically distinguishes Mini-LED/IPS/VA LCDs from OLED panels via DisplayID 2.x, EDID, and DXGI HDR ABL probing — keeping preset geometry identical across mixed OLED + LCD setups while applying irrational 2D Lissajous pixel-orbiting on 2D presets, 3D volumetric drift on `3d`, and calibrated SDR/HDR luminance caps.
- **Zero telemetry & 100% air-gapped:** All 194 shaders, MSDF font atlases, and JS libraries are embedded inside `.scr`, extracted once by SHA-256 stamp to `%LOCALAPPDATA%\MatrixCanonical\engine`, and served over a local virtual host with `--no-proxy-server --disable-background-networking --disable-component-update --disable-sync`.

---

## Canonical Presets Gallery

| *The Matrix* (1999) — `operator` | *Reloaded* (2003) — `3d` |
| :---: | :---: |
| ![Operator 1999](docs/images/preview-operator.png) | ![Reloaded 3D](docs/images/preview-3d.png) |
| ***Resurrections* (2021) — `resurrections`** | **Lore Extra — `paradise`** |
| ![Resurrections 2021](docs/images/preview-resurrections.png) | ![Paradise](docs/images/preview-paradise.png) |

Also included: `classic` (*Reloaded* 2D), `megacity` (*Revolutions*), and `nightmare` (Gothic lightning).

---

## Key Capabilities

- **Calm, Ambient Defaults & DPI-Calibrated Grid:** Tuned for peaceful screensaver viewing out of the box (`operator` default: `9.0 px` symbol size, `0.30` fall speed, `0.005` cycle speed, `sin^2` organic ripple envelopes, and `rainDensity` duty-cycle sparsity). Physical glyph size tracks `max(dipW, dipH) / SymbolSizeDip` in 2D (and height-proportional with an O(N²) quad budget guard in 3D) so characters look uniform across 16:9 laptops, 21:9 ultrawides, and 32:9 super-ultrawides.
- **3-Tier Live Settings Preview (`/c`):**
  - **Tier 1 (0 ms):** Uniforms, bloom strength, speed, dither, custom HSL palette (`__mcUpdatePaletteFromQuery`), and OLED orbit sliders update live on GPU without rebuilding shaders.
  - **Tier 2 (~20 ms):** Preset switches, font overrides, and bloom radius/symbol size changes perform in-place WebGL pipeline hot-swaps (`__mcBeginHotSwap`) against pre-cached MSDF textures and GLSL shaders.
  - **Pre-Warmed Fullscreen Test:** Clicking **Test Fullscreen (/s)** activates standby pre-warmed monitor surfaces cleanly without tearing down WebView2 GPU state.
- **Power Profile & DPMS Sleep Integration:** `Auto` tracks Win32 AC/Battery state via `SystemEvents.PowerModeChanged`; `Performance` enforces `--force_high_performance_gpu`, native monitor Hz, and `1.0x` scale; `Efficiency` enforces `--force_low_power_gpu`, `min(45, Hz)` FPS, and `0.60x` scale; optional `BlankAfterMinutes` disposes GPU contexts and triggers hardware DPMS sleep (`SC_MONITORPOWER = 2`).
- **Low-Latency Wake Hooks:** Uses in-process `WH_KEYBOARD_LL` + `WH_MOUSE_LL` Win32 hooks after a `1500 ms` grace period, exiting cleanly on key press, click, scroll wheel, or `> 18 px` cursor delta.

### Automatic Per-Monitor Panel Protection Waterfall (`PanelDetector`)

1. **CLI / User Override:** `--simulate-oled` or per-monitor `Auto` / `Force OLED` / `Force IPS-VA` saved in `%APPDATA%\MatrixCanonical\config.json`.
2. **DisplayID 2.x Hardware Field:** Extension block `0x70` -> Data Block Tag `0x21` -> payload byte 27 bits `[6:4]`.
3. **EDID `0xFC` & DisplayConfig Name:** Evaluates Mini-LED VA/IPS exclusions (`NEO G7/G8/G9`, `G95NC`, `MINILED`, `PA32UCG`, `PG32UQX`, etc.) before OLED signatures (`OLED`, `QD-OLED`, `AW3423`, `PG32UCDM`, `321URX`, `G80SD`, etc.).
4. **DXGI `IDXGIOutput6::GetDesc1` HDR ABL Fallback:** Only when HDR is active (`MinLuminance <= 0.0005`, `MaxLuminance >= 450`, `MaxFullFrameLuminance <= 310`, `MaxLuminance / MaxFullFrameLuminance >= 1.75`).

| Detected Panel | Preset | Geometry & Motion | Luminance & Glow |
| :--- | :--- | :--- | :--- |
| **LCD / IPS / VA / Mini-LED** | Canonical (`operator`, `classic`, `megacity`, `resurrections`, `nightmare`, `paradise`) / `3d` | Canonical 2D grid (or 3D if `3d` chosen) | Uncapped brightness, `ditherMagnitude >= 0.08` anti-banding |
| **OLED** | `operator` (1999) | Canonical 2D grid + square ripples + Lissajous pixel-orbit (`±28px` X / `±20px` Y / `180s`) | `75`-nit HDR cap (or `0.52` sRGB gain), `bloomStrength <= 0.22` |
| **OLED** | Other 2D presets (`classic`, `megacity`, `resurrections`, `nightmare`, `paradise`) | Preserves canonical 2D / polar / slanted geometry + Lissajous pixel-orbit (`±28px` X / `±20px` Y / `180s`) | `100`-nit HDR cap (or `0.68` sRGB gain), `bloomStrength <= 0.30` |
| **OLED** | `3d` | 3D volumetric camera drift (`±2.4%` over `240s`) | `100`-nit HDR cap (or `0.68` sRGB gain), `bloomStrength <= 0.30` |

---

## Installation & Usage

1. Download **`MatrixCanonical-win-x64.scr`** (or `MatrixCanonical-win-arm64.scr`) and its `.sha256` checksum from [**GitHub Releases**](https://github.com/nonlinearsugar/MatrixCanonical/releases).
2. Verify the SHA-256 checksum before installing:
   ```powershell
   Get-FileHash .\MatrixCanonical-win-x64.scr -Algorithm SHA256
   Get-Content .\MatrixCanonical-win-x64.scr.sha256

   # Optional: verify GitHub Artifact Attestation (SLSA build provenance, v1.1.1+ / CI builds)
   gh attestation verify .\MatrixCanonical-win-x64.scr --repo nonlinearsugar/MatrixCanonical
   ```
3. Right-click the `.scr` file -> **Install** (or copy it to `C:\Windows\System32\MatrixCanonical.scr` and choose **MatrixCanonical** in Windows Screen Saver Settings).

> **Windows SmartScreen Note:** `MatrixCanonical.scr` is an unsigned open-source binary compiled directly from this repository in [GitHub Actions](.github/workflows/release.yml) with reproducible `.sha256` checksums. On first launch Windows SmartScreen may show *"Windows protected your PC"* — click **More info** -> **Run anyway**, or verify the hash and build from source below.

### Command-Line Modes
- `MatrixCanonical.scr /c` *(or double-click)* — Opens the Configuration & Live Preview UI.
- `MatrixCanonical.scr /s` — Launches multi-monitor fullscreen screensaver mode (`--simulate-oled` supported).
- `MatrixCanonical.scr /p <HWND>` — Renders lightweight GDI+ preview inside Windows Screen Saver Settings (`desk.cpl`).
- `MatrixCanonical.scr --install` — Registers the `.scr` in `HKCU\Control Panel\Desktop` without UAC/Admin rights (ideal after `winget install`).
- `MatrixCanonical.scr --uninstall` — Unregisters current-user Screen Saver integration.
- `MatrixCanonical.scr --version` *(or `-v`)* — Prints the binary version and exits.
- `MatrixCanonical.scr --self-test [--simulate-oled]` — Headless JSON diagnostics verifying asset extraction, display probing, `--capture-previews` / WebGL frame pixel readback, live uniform hot-swap, and WPF UI rendering.

---

## Building from Source

Requires the **.NET 10 SDK** (`net10.0-windows`) on Windows:

```powershell
# Clone Rezmason/matrix at pinned audited commit
git clone https://github.com/Rezmason/matrix.git vendor/rezmason-matrix
git -C vendor/rezmason-matrix checkout 5ba90490453ceceb6812d6b1bc658a99a92411d0

# Publish standalone single-file .scr
dotnet publish src/MatrixCanonical/MatrixCanonical.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -p:DebugType=none `
  -p:DebugSymbols=false `
  -o publish-win-x64

New-Item -ItemType Directory -Force -Path dist | Out-Null
Move-Item publish-win-x64\MatrixCanonical.exe dist\MatrixCanonical.scr -Force

# Verify headlessly (returns ExitCode 0 + pixel readback telemetry)
.\dist\MatrixCanonical.scr --self-test
.\dist\MatrixCanonical.scr --self-test --simulate-oled
```

---

## License & Upstream Attribution

`MatrixCanonical` is released under the [MIT License](LICENSE).

This project bundles and attributes the following MIT-licensed upstream software (see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)):
- [**Rezmason/matrix**](https://github.com/Rezmason/matrix) — Jeremy Sachs (`Copyright (c) 2018 Rezmason`, MIT)
- [**regl**](https://github.com/regl-project/regl) — Mikola Lysenko & contributors (MIT)
- [**gl-matrix**](https://github.com/toji/gl-matrix) — Brandon Jones & Colin MacKenzie IV (MIT)
