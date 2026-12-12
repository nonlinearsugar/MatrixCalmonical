# MatrixCalmonical — macOS Homebrew Cask Packaging

Standalone, zero-daemon, 100% offline **120Hz ProMotion Metal / WebGL2** *Matrix* & *Animatrix* digital-rain screensaver for Apple Silicon (`arm64` M1–M4) and Intel (`x64`) Macs running macOS 13 Ventura or newer.

## Quick Install via Homebrew

```bash
brew install --cask --no-quarantine \
  https://raw.githubusercontent.com/nonlinearsugar/MatrixCalmonical/main/packaging/homebrew/Casks/matrixcalmonical.rb
```

This installs:
- **`/Applications/MatrixCalmonical.app`** — native `AppKit` + `WKWebView` bundle (double-click in Finder or Spotlight to open the two-column Settings Studio & 7-Step Auto-Rotating Demo Wizard).
- **`matrixcalmonical`** CLI on your Homebrew `PATH` (`/opt/homebrew/bin/matrixcalmonical` on Apple Silicon or `/usr/local/bin/matrixcalmonical` on Intel).

If installed without `--no-quarantine`, remove the macOS download quarantine attribute once:

```bash
xattr -cr /Applications/MatrixCalmonical.app
```

## Optional Automatic Idle Activation (Zero Persistent Daemon)

MatrixCalmonical ships with native `CoreGraphics` HID idle probing (`CGEventSourceSecondsSinceLastEventType` — **zero Accessibility / TCC permission prompts**) and can register an optional lightweight per-user `LaunchAgent` (`~/Library/LaunchAgents/io.github.nonlinearsugar.matrixcalmonical.idle.plist`):

```bash
# Launch fullscreen digital rain automatically after 10 minutes of user inactivity:
matrixcalmonical --install-idle 10

# Remove the idle LaunchAgent anytime:
matrixcalmonical --uninstall-idle
```

## Hardware Panel Detection & SLSA Provenance Verification

- **Apple Silicon (`AppleCLCD2`) & Intel (`IODisplayConnect`) Raw EDID / DisplayID 2.x Probing:** Correlates each `NSScreen` against `CGDisplayVendorNumber`, `CGDisplayModelNumber`, and `CGDisplayIsBuiltin` so external QD-OLED / WOLED monitors automatically engage pixel-orbit/3D drift and nit caps while built-in MacBook Pro `Liquid Retina XDR` Mini-LED displays run at full canonical range.
- **Verify GitHub SLSA Build Provenance:**
  ```bash
  gh attestation verify MatrixCalmonical-macos-arm64.tar.gz --repo nonlinearsugar/MatrixCalmonical
  ```
