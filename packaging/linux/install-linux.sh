#!/usr/bin/env bash
# MatrixCalmonical — Non-Elevated Per-User Linux Installer (Wayland & X11)
# Verifies SHA-256 (and optional GitHub SLSA provenance) before installing to ~/.local/bin/matrixcalmonical.
set -euo pipefail

REPO="nonlinearsugar/MatrixCalmonical"
TAG=""
IDLE_MINUTES=""
VERIFY_GPU=0

usage() {
  cat <<'EOF'
Usage: install-linux.sh [options]

Options:
  --version <vX.Y.Z>   Install a specific release tag (defaults to latest GitHub release)
  --idle <minutes>     Also enable the optional systemd --user idle timer (1..240 minutes)
  --verify-gpu         Run --self-test before installing
  -h, --help           Show this help message
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --version)
      TAG="${2:-}"
      shift 2
      ;;
    --idle)
      IDLE_MINUTES="${2:-}"
      shift 2
      ;;
    --verify-gpu)
      VERIFY_GPU=1
      shift
      ;;
    -h|--help)
      usage
      exit 0
      ;;
    *)
      echo "Unknown argument: $1" >&2
      usage >&2
      exit 1
      ;;
  esac
done

ARCH_RAW="$(uname -m)"
case "$ARCH_RAW" in
  x86_64|amd64)
    ARTIFACT="MatrixCalmonical-linux-x64.tar.gz"
    ;;
  aarch64|arm64)
    ARTIFACT="MatrixCalmonical-linux-arm64.tar.gz"
    ;;
  *)
    echo "Unsupported CPU architecture: $ARCH_RAW (expected x86_64 or aarch64)" >&2
    exit 1
    ;;
esac

if ! command -v curl >/dev/null 2>&1; then
  echo "Error: curl is required to download release artifacts." >&2
  exit 1
fi

if [[ -z "$TAG" ]]; then
  TAG="$(curl -fsSL "https://api.github.com/repos/${REPO}/releases/latest" \
    | grep -Eo '"tag_name"[[:space:]]*:[[:space:]]*"v[0-9]+\.[0-9]+\.[0-9]+"' \
    | head -n 1 \
    | sed -E 's/.*"([^"]+)"$/\1/')"
  if [[ -z "$TAG" ]]; then
    echo "Error: Unable to determine latest release tag from GitHub API. Pass --version vX.Y.Z explicitly." >&2
    exit 1
  fi
fi

if [[ "$TAG" != v* ]]; then
  TAG="v${TAG}"
fi

BASE_URL="https://github.com/${REPO}/releases/download/${TAG}"
TMP_DIR="$(mktemp -d)"
trap 'rm -rf "$TMP_DIR"' EXIT

echo "Downloading ${ARTIFACT} (${TAG})..."
curl -fL --retry 3 -o "${TMP_DIR}/${ARTIFACT}" "${BASE_URL}/${ARTIFACT}"
curl -fL --retry 3 -o "${TMP_DIR}/${ARTIFACT}.sha256" "${BASE_URL}/${ARTIFACT}.sha256"

echo "Verifying SHA-256 digest..."
(
  cd "$TMP_DIR"
  if command -v sha256sum >/dev/null 2>&1; then
    sha256sum -c "${ARTIFACT}.sha256"
  elif command -v shasum >/dev/null 2>&1; then
    shasum -a 256 -c "${ARTIFACT}.sha256"
  else
    echo "Error: Neither sha256sum nor shasum found to verify archive integrity." >&2
    exit 1
  fi
)

if command -v gh >/dev/null 2>&1 && gh auth status >/dev/null 2>&1; then
  echo "Verifying GitHub SLSA build provenance attestation..."
  gh attestation verify "${TMP_DIR}/${ARTIFACT}" --repo "$REPO"
fi

tar -C "$TMP_DIR" -xzf "${TMP_DIR}/${ARTIFACT}"
chmod 0755 "${TMP_DIR}/matrixcalmonical"
"${TMP_DIR}/matrixcalmonical" --version

if [[ "$VERIFY_GPU" -eq 1 ]]; then
  "${TMP_DIR}/matrixcalmonical" --self-test
fi

"${TMP_DIR}/matrixcalmonical" --install

if [[ -n "$IDLE_MINUTES" ]]; then
  "${HOME}/.local/bin/matrixcalmonical" --install-idle "$IDLE_MINUTES"
fi

echo "Done. Ensure ~/.local/bin is on your PATH, then run:"
echo "  matrixcalmonical --config        # Open Settings Studio & 7-Step Wizard"
echo "  matrixcalmonical --screensaver   # Launch fullscreen across all monitors"
