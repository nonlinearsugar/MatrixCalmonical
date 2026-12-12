# MatrixCalmonical — Linux Desktop, Wayland & Idle Integration Guide

MatrixCalmonical ships as a **self-contained single-file native binary** for Linux `x64` and `arm64` requiring **zero `sudo` privileges** and **zero background daemon** by default.

## 1. Runtime Dependencies

MatrixCalmonical renders natively via **GTK 3 + WebKit2GTK (`libwebkit2gtk-4.1` or `4.0`)** and falls back automatically to an app-mode Chromium/Brave/Firefox kiosk surface (`--ozone-platform-hint=auto`) if WebKit2GTK is absent:

- **Ubuntu 24.04+ / Debian 12+:** `sudo apt install libwebkit2gtk-4.1-0`
- **Fedora 40+:** `sudo dnf install webkit2gtk4.1`
- **Arch Linux:** `sudo pacman -S webkit2gtk-4.1`

## 2. Per-User Installation (No `sudo` Required)

Run the SHA-256 & SLSA-aware installer script (or extract the release tarball manually and run `./matrixcalmonical --install`):

```bash
curl -fsSL https://raw.githubusercontent.com/nonlinearsugar/MatrixCalmonical/main/packaging/linux/install-linux.sh -o install-linux.sh
bash install-linux.sh --idle 10
```

`--install` places the binary at `~/.local/bin/matrixcalmonical` and creates two Freedesktop launcher entries in `~/.local/share/applications/`:
- `matrixcalmonical.desktop` (*MatrixCalmonical Settings* → `matrixcalmonical --config`)
- `matrixcalmonical-screensaver.desktop` (*MatrixCalmonical (Start Screensaver)* → `matrixcalmonical --screensaver`)

## 3. Compositor & Idle Activation Recipes

### Option A: Built-In `systemd --user` Idle Timer (GNOME, KDE Plasma & X11)
MatrixCalmonical queries GNOME Mutter (`org.gnome.Mutter.IdleMonitor`), KDE/Freedesktop (`org.freedesktop.ScreenSaver`), and X11 (`xprintidle`) while suppressing audio when PipeWire (`pw-dump`), PulseAudio, or ALSA reports active playback:

```bash
# Enable 10-minute idle activation:
matrixcalmonical --install-idle 10

# Inspect timer status:
systemctl --user status matrixcalmonical-idle.timer

# Remove anytime:
matrixcalmonical --uninstall-idle
```

### Option B: Hyprland (`~/.config/hypr/hypridle.conf`)
MatrixCalmonical natively parses `hyprctl monitors -j` for fractional HiDPI scales (`1.25×` / `1.50×` / `1.75×`), millihertz refresh rates (`240 Hz`), HDR state, DRM EDID correlation (`/sys/class/drm/card*-*/edid`), and `hyprctl dispatch dpms off` standby:

```ini
listener {
    timeout = 600
    on-timeout = ~/.local/bin/matrixcalmonical --screensaver
}
```

### Option C: Sway / wlroots (`swayidle`)
MatrixCalmonical natively parses `swaymsg -t get_outputs` and `wlr-randr`:

```bash
swayidle -w \
  timeout 600 '~/.local/bin/matrixcalmonical --screensaver'
```

### Option D: X11 (`xss-lock` + `xset`)

```bash
xset s 600 600
xss-lock -- ~/.local/bin/matrixcalmonical --screensaver &
```

## 4. Verify SLSA Build Provenance

```bash
sha256sum -c MatrixCalmonical-linux-x64.tar.gz.sha256
gh attestation verify MatrixCalmonical-linux-x64.tar.gz --repo nonlinearsugar/MatrixCalmonical
```
