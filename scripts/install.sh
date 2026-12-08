#!/usr/bin/env bash
# Installs LEGDBComparer for the current user on Linux or macOS.
#
# From GitHub (downloads the source, builds, installs):
#   curl -fsSL https://raw.githubusercontent.com/legarza/legdbcomparer/main/scripts/install.sh | bash
#   curl -fsSL https://raw.githubusercontent.com/legarza/legdbcomparer/main/scripts/install.sh | bash -s -- --ref v1.0.0
# From a local clone:
#   ./scripts/install.sh [--ref <branch|tag>] [--uninstall]
#
# Options:
#   --ref <name>   branch or tag to install when downloading (default: main)
#   --uninstall    remove the app (saved connections are kept)
# Requires the .NET 10 SDK (https://dotnet.microsoft.com/download) and curl or git.
set -euo pipefail

APP="LEGDBComparer"
REPO="legarza/legdbcomparer"
REF="main"
UNINSTALL=0
while [ $# -gt 0 ]; do
  case "$1" in
    --uninstall) UNINSTALL=1 ;;
    --ref) shift; REF="${1:?--ref needs a branch or tag name}" ;;
    *) echo "Unknown option: $1" >&2; exit 1 ;;
  esac
  shift
done

# When run from a clone, BASH_SOURCE points inside it; when piped from curl it does not.
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]:-$0}")" 2>/dev/null && pwd || true)"
ROOT=""
if [ -n "$SCRIPT_DIR" ] && [ -f "$SCRIPT_DIR/../LEGDBComparer/LEGDBComparer.csproj" ]; then
  ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
fi
OS="$(uname -s)"
ARCH="$(uname -m)"

case "$OS" in
  Linux)  case "$ARCH" in x86_64) RID=linux-x64;; aarch64|arm64) RID=linux-arm64;; *) echo "Unsupported architecture: $ARCH" >&2; exit 1;; esac ;;
  Darwin) case "$ARCH" in x86_64) RID=osx-x64;; arm64) RID=osx-arm64;; *) echo "Unsupported architecture: $ARCH" >&2; exit 1;; esac ;;
  *) echo "Unsupported OS: $OS (use scripts/install.ps1 on Windows)" >&2; exit 1 ;;
esac

if [ "$OS" = "Linux" ]; then
  INSTALL_DIR="$HOME/.local/opt/$APP"
  BIN_LINK="$HOME/.local/bin/legdbcomparer"
  DESKTOP_FILE="${XDG_DATA_HOME:-$HOME/.local/share}/applications/legdbcomparer.desktop"
  ICON_DIR="${XDG_DATA_HOME:-$HOME/.local/share}/icons/hicolor/512x512/apps"
else
  APP_BUNDLE="$HOME/Applications/$APP.app"
fi

if [ "$UNINSTALL" = 1 ]; then
  if [ "$OS" = "Linux" ]; then
    rm -rf "$INSTALL_DIR" "$BIN_LINK" "$DESKTOP_FILE" "$ICON_DIR/legdbcomparer.png"
    command -v update-desktop-database >/dev/null && update-desktop-database "$(dirname "$DESKTOP_FILE")" 2>/dev/null || true
  else
    rm -rf "$APP_BUNDLE"
  fi
  echo "$APP uninstalled. Saved connections were kept."
  exit 0
fi

if ! command -v dotnet >/dev/null 2>&1; then
  echo "The .NET SDK was not found. Install .NET 10 SDK from https://dotnet.microsoft.com/download and run this script again." >&2
  exit 1
fi
SDK_MAJOR="$(dotnet --version | cut -d. -f1)"
if [ "$SDK_MAJOR" -lt 10 ]; then
  echo "The .NET SDK $(dotnet --version) is too old. .NET 10 or later is required." >&2
  exit 1
fi

STAGE="$(mktemp -d)"
trap 'rm -rf "$STAGE"' EXIT

if [ -z "$ROOT" ]; then
  echo "Downloading $REPO ($REF) from GitHub..."
  mkdir -p "$STAGE/src"
  if command -v curl >/dev/null 2>&1 && command -v tar >/dev/null 2>&1; then
    curl -fsSL "https://github.com/$REPO/archive/$REF.tar.gz" | tar -xz -C "$STAGE/src" --strip-components=1
  elif command -v git >/dev/null 2>&1; then
    git clone --quiet --depth 1 --branch "$REF" "https://github.com/$REPO.git" "$STAGE/src"
  else
    echo "Need curl and tar, or git, to download the source." >&2
    exit 1
  fi
  ROOT="$STAGE/src"
fi
PROJECT="$ROOT/LEGDBComparer/LEGDBComparer.csproj"
if [ ! -f "$PROJECT" ]; then
  echo "Project file not found in the downloaded source ($REF)." >&2
  exit 1
fi

echo "Publishing $APP ($RID)..."
dotnet publish "$PROJECT" -c Release -r "$RID" --self-contained true -o "$STAGE/publish" --nologo -v quiet

if [ "$OS" = "Linux" ]; then
  rm -rf "$INSTALL_DIR"
  mkdir -p "$INSTALL_DIR" "$(dirname "$BIN_LINK")" "$(dirname "$DESKTOP_FILE")" "$ICON_DIR"
  cp -R "$STAGE/publish/." "$INSTALL_DIR/"
  chmod +x "$INSTALL_DIR/$APP"
  ln -sf "$INSTALL_DIR/$APP" "$BIN_LINK"
  cp "$ROOT/packaging/linux/legdbcomparer.png" "$ICON_DIR/legdbcomparer.png"
  cat > "$DESKTOP_FILE" <<DESKTOP
[Desktop Entry]
Type=Application
Name=LEGDBComparer
Comment=Compare and sync SQL Server schema and data
Exec=$INSTALL_DIR/$APP
Icon=legdbcomparer
Terminal=false
Categories=Development;Database;
StartupWMClass=$APP
DESKTOP
  command -v update-desktop-database >/dev/null && update-desktop-database "$(dirname "$DESKTOP_FILE")" 2>/dev/null || true
  echo "Installed to $INSTALL_DIR"
  echo "Launch from your applications menu or run: legdbcomparer"
  case ":$PATH:" in *":$HOME/.local/bin:"*) ;; *) echo "Note: add \$HOME/.local/bin to your PATH to use the 'legdbcomparer' command." ;; esac
else
  rm -rf "$APP_BUNDLE"
  mkdir -p "$APP_BUNDLE/Contents/MacOS" "$APP_BUNDLE/Contents/Resources"
  cp -R "$STAGE/publish/." "$APP_BUNDLE/Contents/MacOS/"
  chmod +x "$APP_BUNDLE/Contents/MacOS/$APP"
  cp "$ROOT/packaging/macos/app.icns" "$APP_BUNDLE/Contents/Resources/app.icns"
  cat > "$APP_BUNDLE/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>$APP</string>
  <key>CFBundleDisplayName</key><string>$APP</string>
  <key>CFBundleIdentifier</key><string>com.legdbcomparer.app</string>
  <key>CFBundleExecutable</key><string>$APP</string>
  <key>CFBundleIconFile</key><string>app</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>1.0</string>
  <key>CFBundleVersion</key><string>1</string>
  <key>LSMinimumSystemVersion</key><string>11.0</string>
  <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST
  # The app is unsigned: remove the download quarantine flag so Gatekeeper does not block a local build.
  xattr -dr com.apple.quarantine "$APP_BUNDLE" 2>/dev/null || true
  echo "Installed to $APP_BUNDLE"
  echo "Open it from Launchpad / Finder (~/Applications) or run: open \"$APP_BUNDLE\""
fi
