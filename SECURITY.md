# Security Policy

## Supported Versions

| Version | Supported | Target Platform |
| :--- | :---: | :--- |
| `1.8.x` | Yes | Windows 11 (`x64` & `ARM64`), macOS (`Apple Silicon` & `Intel`), Linux (`x64` & `ARM64`), Android (`8.0+`), iOS / iPadOS (`15.0+`) |
| `< 1.8.0` | Upgrade recommended | Windows 11, macOS, Linux, Android, iOS |

---

## Security & Privacy Architecture

`MatrixCalmonical` is engineered to run as a zero-daemon, 100% offline Windows `.scr` executable with minimal attack surface:

1. **100% Air-Gapped Runtime (Zero Network / Zero Telemetry):**
   - No HTTP requests, analytics beacons, update pings, or remote scripts are ever loaded at runtime.
   - All 194 shader files, MSDF font atlases, surface textures, and JavaScript libraries (`Rezmason/matrix`, `regl`, `gl-matrix`) are compiled into the single-file `.scr` binary (`MatrixCalmonical.Assets.EngineBundle.zip`).
   - On Windows, WebView2 maps the reserved RFC 2606 virtual host `https://matrix.app.example` strictly to the local extracted bundle directory and launches Chromium with `--no-proxy-server --disable-background-networking --disable-component-update --disable-sync --disable-domain-reliability`.
   - On macOS (`WKWebView`), Linux (`WebKit2GTK` / isolated `--app` host), Android (`WebView` + `@xml/network_security_config` + `LoopbackOnlyWebViewClient`), and iOS (`WKWebView` + `NSAllowsLocalNetworking` + `LoopbackOnlyWkNavigationDelegate`), `UnixLoopbackServer` binds strictly to `127.0.0.1` on an ephemeral OS port (`0`) gated by a per-launch 256-bit cryptographic capability token (`RandomNumberGenerator.GetHexString`) and `Content-Security-Policy: default-src 'self'`.
   - Portable `.json` profile exports (`SaverConfig.ExportPortableProfileJson`) strip all machine-local filesystem paths and monitor hardware serial/key overrides automatically before writing to disk.

2. **Deterministic Asset Integrity & Zip-Slip Protection:**
   - On launch, `EngineExtractor` verifies the SHA-256 stamp (`.bundle.sha256`) and 24 core sentinel files under `%LOCALAPPDATA%\MatrixCalmonical\engine` before mounting the virtual host, repairing tampered or missing files automatically.
   - Archive extraction enforces canonical path-prefix validation (`IsSafeExtractionPath`) to block directory traversal (`..`) and sibling-prefix attacks.

3. **Zero-Elevation User-Scope Execution:**
   - Screen saver registration (`--install` / `--uninstall` / **Set as Screensaver**) writes strictly to `HKCU\Control Panel\Desktop` and `%LOCALAPPDATA%\MatrixCalmonical` — administrator / UAC privileges are never requested or required.

4. **100% Local-Only Audio, Read-Only SMTC & Zero Network Access (`v1.6.0+`):**
   - Audio is **Off (Muted) by default**, restricted to the primary display (`CoreWebView2.IsMuted = true` across all secondary monitors), and halts immediately when Windows powers down the displays (`GUID_CONSOLE_DISPLAY_STATE` / `GUID_SESSION_DISPLAY_STATUS`).
   - All screensaver audio sources are **100% local and offline** (header-indexed local music collection, 5 bundled `CC0 1.0` Ogg stems, and `0 KB` Web Audio procedural synth) — zero cloud browser windows, zero protocol launchers, zero OAuth tokens, and zero `SMTC` playback commands (`SmtcMediaBridge` is strictly read-only for optional `"NOW PLAYING"` display).
   - `LocalMusicLibraryIndexer` parses binary audio tag headers (`FLAC`, `MP3`, `M4A`, `OGG/Opus`, `WAV`, `WMA`, `M3U8`) in-process using bounded stream reads and stores its fingerprint cache strictly under `%LOCALAPPDATA%\MatrixCalmonical\music-index-v1.json`.
   - Optional `WASAPI Loopback` (`AUDCLNT_STREAMFLAGS_LOOPBACK`) beat-reactivity computes transient RMS bass/mid envelopes strictly in volatile RAM and never records, buffers to disk, or transmits audio samples.

---

## Verifying Release Binary Authenticity

Official Windows (`.msi` & `.scr`), macOS, Linux, Android, and iOS binaries are built exclusively from source on GitHub-hosted runners via [`.github/workflows/release.yml`](.github/workflows/release.yml), accompanied by `.sha256` checksums, cryptographic **SLSA Build Provenance Attestations** (Sigstore), and Windows Authenticode signing governed by [**CODE_SIGNING.md**](CODE_SIGNING.md) (free code signing provided by [SignPath.io](https://signpath.io/), certificate by [SignPath Foundation](https://signpath.org/)).

Before running a downloaded `.scr` binary, you can verify both its checksum and its cryptographic GitHub Actions provenance in PowerShell:

```powershell
# 1. Verify SHA-256 hash matches the published .sha256 file
Get-FileHash .\MatrixCalmonical-win-x64.scr -Algorithm SHA256
Get-Content .\MatrixCalmonical-win-x64.scr.sha256

# 2. Cryptographically verify the binary was compiled by GitHub Actions from nonlinearsugar/MatrixCalmonical
gh attestation verify .\MatrixCalmonical-win-x64.scr --repo nonlinearsugar/MatrixCalmonical
```

> **Endpoint Controls (ThreatLocker / WDAC / SmartScreen):**
> Enterprise endpoints with ThreatLocker Ringfencing or WDAC policies blocking `%TEMP%` native DLL self-extraction should install **`MatrixCalmonical-win-x64.msi`** (or `win-arm64.msi`), which places `MatrixCalmonical.scr` and its Microsoft-signed native runtime `.dll`s directly in `%LOCALAPPDATA%\Programs\MatrixCalmonical\` (`0` files extracted to `%TEMP%\.net`). See [**CODE_SIGNING.md**](CODE_SIGNING.md) for SignPath Foundation HSM Authenticode signing details and SLSA provenance verification.

---

## Reporting a Vulnerability

If you discover a security vulnerability in `MatrixCalmonical`:

- **Private Reporting (Preferred):** Use [**GitHub Private Vulnerability Reporting**](https://github.com/nonlinearsugar/MatrixCalmonical/security/advisories/new) on this repository so details can be triaged before public disclosure.
- **Public Non-Sensitive Hardening Suggestions:** Open a standard issue on [GitHub Issues](https://github.com/nonlinearsugar/MatrixCalmonical/issues).

Please include the `MatrixCalmonical` version (`MatrixCalmonical.scr --version`), Windows 11 build number, and minimal reproduction steps.
