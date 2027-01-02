#!/usr/bin/env bash
# Build the Pixeller AppImage.
#
# Usage: build-appimage.sh <version> <publish-dir> <output-appimage>
#
# The AppDir layout matches the AppImage specification:
#   AppRun -> usr/bin/Pixeller
#   usr/bin/Pixeller                 self-contained publish output (plus siblings)
#   pixeller.desktop                 AppImage variant (Exec=Pixeller %F)
#   pixeller.png
#   .DirIcon -> pixeller.png
#
# linuxdeploy and linuxdeploy-plugin-appimage are pinned to fixed releases and
# verified against SHA-256. They run with APPIMAGE_EXTRACT_AND_RUN=1 because CI
# runners have no FUSE.
set -euo pipefail

if [ "$#" -ne 3 ]; then
    echo "Usage: $0 <version> <publish-dir> <output-appimage>" >&2
    exit 1
fi

VERSION="${1#v}"
PUBLISH_DIR="$2"
OUTPUT_APPIMAGE="$3"
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

case "$VERSION" in
    ""|*" "*|*"/"*)
        echo "error: invalid version: $VERSION" >&2
        exit 1
        ;;
esac

if [ ! -d "$PUBLISH_DIR" ]; then
    echo "error: publish directory not found: $PUBLISH_DIR" >&2
    exit 1
fi

if [ ! -f "$PUBLISH_DIR/Pixeller" ]; then
    echo "error: Pixeller executable not found in: $PUBLISH_DIR" >&2
    exit 1
fi

LINUXDEPLOY_VERSION="1-alpha-20251107-1"
LINUXDEPLOY_SHA256="c20cd71e3a4e3b80c3483cef793cda3f4e990aca14014d23c544ca3ce1270b4d"
LINUXDEPLOY_URL="https://github.com/linuxdeploy/linuxdeploy/releases/download/${LINUXDEPLOY_VERSION}/linuxdeploy-x86_64.AppImage"

LINUXDEPLOY_PLUGIN_APPIMAGE_VERSION="1-alpha-20250213-1"
LINUXDEPLOY_PLUGIN_APPIMAGE_SHA256="992d502a248e14ab185448ddf6f6e7d25558cb84d4623c354c3af350c25fccb3"
LINUXDEPLOY_PLUGIN_APPIMAGE_URL="https://github.com/linuxdeploy/linuxdeploy-plugin-appimage/releases/download/${LINUXDEPLOY_PLUGIN_APPIMAGE_VERSION}/linuxdeploy-plugin-appimage-x86_64.AppImage"

WORK_DIR="$(mktemp -d)"
trap 'rm -rf "$WORK_DIR"' EXIT
TOOLS_DIR="$WORK_DIR/tools"
APPDIR="$WORK_DIR/AppDir"
mkdir -p "$TOOLS_DIR" "$APPDIR/usr/bin"

fetch_tool() {
    local url="$1"
    local sha256="$2"
    local dst="$3"

    curl -fsSL --retry 3 -o "$dst.part" "$url"
    if ! echo "${sha256}  ${dst}.part" | sha256sum --check --status; then
        echo "error: checksum mismatch for $url" >&2
        rm -f "$dst.part"
        exit 1
    fi
    mv "$dst.part" "$dst"
    chmod +x "$dst"
}

fetch_tool "$LINUXDEPLOY_URL" "$LINUXDEPLOY_SHA256" "$TOOLS_DIR/linuxdeploy-x86_64.AppImage"
fetch_tool "$LINUXDEPLOY_PLUGIN_APPIMAGE_URL" "$LINUXDEPLOY_PLUGIN_APPIMAGE_SHA256" "$TOOLS_DIR/linuxdeploy-plugin-appimage-x86_64.AppImage"

cp -a "$PUBLISH_DIR"/. "$APPDIR/usr/bin/"
chmod +x "$APPDIR/usr/bin/Pixeller"
# Settings are resolved relative to the process working directory, not the AppDir;
# do not package a settings.json inside the read-only AppImage payload.
rm -f "$APPDIR/usr/bin/settings.json"
ln -s usr/bin/Pixeller "$APPDIR/AppRun"

sed 's|^Exec=/usr/bin/pixeller|Exec=Pixeller|' "$SCRIPT_DIR/pixeller.desktop" > "$APPDIR/pixeller.desktop"
cp "$SCRIPT_DIR/pixeller.png" "$APPDIR/pixeller.png"
ln -s pixeller.png "$APPDIR/.DirIcon"

OUTPUT_NAME="$(basename "$OUTPUT_APPIMAGE")"
mkdir -p "$(dirname "$OUTPUT_APPIMAGE")"

(
    cd "$WORK_DIR"
    APPIMAGE_EXTRACT_AND_RUN=1 \
    ARCH=x86_64 \
    PATH="$TOOLS_DIR:$PATH" \
    OUTPUT="$WORK_DIR/$OUTPUT_NAME" \
    "$TOOLS_DIR/linuxdeploy-x86_64.AppImage" \
        --appdir "$APPDIR" \
        --desktop-file "$APPDIR/pixeller.desktop" \
        --icon-file "$APPDIR/pixeller.png" \
        --output appimage
)

if [ ! -f "$WORK_DIR/$OUTPUT_NAME" ]; then
    echo "error: linuxdeploy did not produce $OUTPUT_NAME" >&2
    exit 1
fi

mv "$WORK_DIR/$OUTPUT_NAME" "$OUTPUT_APPIMAGE"
chmod +x "$OUTPUT_APPIMAGE"
echo "Built $OUTPUT_APPIMAGE"
