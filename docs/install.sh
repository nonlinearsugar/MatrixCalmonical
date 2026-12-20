#!/usr/bin/env bash
# MatrixCalmonical — One-Line Per-User macOS & Linux Bootstrapper (x64 & ARM64)
# Usage:
#   curl -fsSL https://nonlinearsugar.github.io/MatrixCalmonical/install.sh | bash
set -euo pipefail

REPO="nonlinearsugar/MatrixCalmonical"
TAG="${MATRIXCALMONICAL_VERSION:-}"

OS_RAW="$(uname -s)"
ARCH_RAW="$(uname -m)"

case "$OS_RAW" in
  Darwin)
    case "$ARCH_RAW" in
      arm64|aarch64) ARTIFACT="MatrixCalmonical-macos-arm64.tar.gz" ;;
      x86_64|amd64)  ARTIFACT="MatrixCalmonical-macos-x64.tar.gz" ;;
      *) echo "Unsupported macOS architecture: $ARCH_RAW" >&2; exit 1 ;;
    esac
    ;;
  Linux)
    case "$ARCH_RAW" in
      x86_64|amd64)  ARTIFACT="MatrixCalmonical-linux-x64.tar.gz" ;;
      aarch64|arm64) ARTIFACT="MatrixCalmonical-linux-arm64.tar.gz" ;;
      *) echo "Unsupported Linux architecture: $ARCH_RAW" >&2; exit 1 ;;
    esac
    ;;
  *)
    echo "Unsupported OS: $OS_RAW (use install.ps1 on Windows)" >&2
    exit 1
    ;;
esac

if ! command -v curl >/dev/null 2>&1; then
  echo "Error: curl is required." >&2
  exit 1
fi

if [[ -z "$TAG" ]]; then
  echo "Checking latest MatrixCalmonical release on GitHub (${ARTIFACT})..."
  TAG="$(curl -fsSL -H "User-Agent: MatrixCalmonical-Bootstrapper/1.0" \
    "https://api.github.com/repos/${REPO}/releases/latest" \
    | grep -Eo '"tag_name"[[:space:]]*:[[:space:]]*"v[0-9]+\.[0-9]+\.[0-9]+"' \
    | head -n 1 \
    | sed -E 's/.*"([^"]+)"$/\1/')"
  if [[ -z "$TAG" ]]; then
    echo "Error: Could not resolve latest release tag from GitHub API." >&2
    exit 1
  fi
fi

[[ "$TAG" != v* ]] && TAG="v${TAG}"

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
    echo "Error: Neither sha256sum nor shasum found." >&2
    exit 1
  fi
)

if command -v gh >/dev/null 2>&1 && gh auth status >/dev/null 2>&1; then
  echo "Verifying GitHub SLSA build provenance attestation..."
  gh attestation verify "${TMP_DIR}/${ARTIFACT}" --repo "$REPO"
fi

tar -C "$TMP_DIR" -xzf "${TMP_DIR}/${ARTIFACT}"

if [[ "$OS_RAW" == "Darwin" ]]; then
  xattr -dr com.apple.quarantine "${TMP_DIR}/MatrixCalmonical.app" "${TMP_DIR}/matrixcalmonical" 2>/dev/null || true
fi

chmod 0755 "${TMP_DIR}/matrixcalmonical"
"${TMP_DIR}/matrixcalmonical" --version
"${TMP_DIR}/matrixcalmonical" --install

echo ""
echo "MatrixCalmonical ${TAG} installed successfully!"
echo "  Settings Studio: ~/.local/bin/matrixcalmonical --config"
echo "  Screensaver:     ~/.local/bin/matrixcalmonical --screensaver"
echo "  Check updates:   ~/.local/bin/matrixcalmonical --update"
