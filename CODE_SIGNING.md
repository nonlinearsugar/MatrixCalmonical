# Code Signing & Privacy Policy (`MatrixCalmonical`)

Free code signing provided by [SignPath.io](https://signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

---

## 1. Purpose & Scope

`MatrixCalmonical` distributes official open-source Windows 11 builds (`x64` and `ARM64`) in two verified formats:

1. **Per-User Windows Installer (`MatrixCalmonical-win-x64.msi` & `MatrixCalmonical-win-arm64.msi`):** Built with WiX Toolset v5 (`Scope="perUser"`, zero UAC elevation) and `IncludeNativeLibrariesForSelfExtract=false` so `MatrixCalmonical.scr` and its native runtime libraries (`WebView2Loader.dll`, `wpfgfx_cor3.dll`, etc.) reside directly under `%LOCALAPPDATA%\Programs\MatrixCalmonical\` with **zero `%TEMP%` native DLL extraction** (compatible with strict ThreatLocker, WDAC, and AppLocker endpoint policies).
2. **Standalone Single-File Portable Screensaver (`MatrixCalmonical-win-x64.scr` & `MatrixCalmonical-win-arm64.scr`):** Zero-install single-file portable screensaver binary.

All official binaries are compiled exclusively from public tagged source code in [`nonlinearsugar/MatrixCalmonical`](https://github.com/nonlinearsugar/MatrixCalmonical) on ephemeral GitHub-hosted `windows-latest` runners via [`.github/workflows/release.yml`](.github/workflows/release.yml), signed via SignPath's Hardware Security Module (HSM) pipeline, and accompanied by SHA-256 digests and GitHub SLSA Build Provenance Attestations (`actions/attest@v4`).

---

## 2. Team Roles & Access Governance

- **Committers, Reviewers & Approvers:** [`@nonlinearsugar`](https://github.com/nonlinearsugar) (sole project maintainer; two-factor authentication enforced on GitHub and SignPath).
- **Build & Signing Isolation:**
  - Private signing keys reside exclusively inside SignPath Foundation's cloud HSM and are never exportable to developer workstations or CI logs.
  - Only tagged releases (`refs/tags/v*`, using the `release-signing` policy) and maintainer-dispatched CI verification runs (`workflow_dispatch`, using the `test-signing` policy) from this repository's default workflow may submit signing requests via `signpath/github-action-submit-signing-request`.
  - Pull requests from external forks never have access to `SIGNPATH_API_TOKEN`.

---

## 3. Privacy & Zero-Network Guarantee

**This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.**

Specifically, `MatrixCalmonical` operates as a **100% offline, air-gapped local screensaver** (see [`SECURITY.md`](SECURITY.md)):
- **Zero Telemetry / Zero Analytics / Zero Auto-Updater:** The application makes zero outbound internet connections, collects zero usage metrics, and embeds no remote scripts, fonts, or cloud APIs.
- **100% Embedded Assets & Local-Only Audio:** All GLSL/WGSL shaders, MSDF font atlases, textures (`Rezmason/matrix`, MIT), and `CC0 1.0` audio stems are compiled directly into the binary (`EngineBundle.zip`), and local music tag indexing runs strictly on local user-selected files.

---

## 4. Verifying Signed Releases

Users and enterprise administrators can verify any Windows release via:

```powershell
# 1. Verify X.509 Authenticode digital signature & RFC 3161 timestamp
Get-AuthenticodeSignature .\MatrixCalmonical-win-x64.msi | Format-List Status, SignerCertificate, TimeStamperCertificate
Get-AuthenticodeSignature .\MatrixCalmonical-win-x64.scr | Format-List Status, SignerCertificate, TimeStamperCertificate

# 2. Verify GitHub Actions SLSA build provenance attestation
gh attestation verify .\MatrixCalmonical-win-x64.msi --repo nonlinearsugar/MatrixCalmonical
gh attestation verify .\MatrixCalmonical-win-x64.scr --repo nonlinearsugar/MatrixCalmonical
```
