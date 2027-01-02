#!/usr/bin/env bash
# Build the Pixeller .deb package.
#
# Usage: build-deb.sh <version> <publish-dir> <output-deb>
#
# Layout:
#   usr/lib/pixeller/                 self-contained publish output
#   usr/bin/pixeller -> /usr/lib/pixeller/Pixeller
#   usr/share/applications/pixeller.desktop
#   usr/share/mime/packages/pixeller.xml
#   usr/share/icons/hicolor/256x256/apps/pixeller.png
#
# pixeller.png is generated once from Pixeller.Desktop/logo.ico (256x256 entry).
set -euo pipefail

if [ "$#" -ne 3 ]; then
    echo "Usage: $0 <version> <publish-dir> <output-deb>" >&2
    exit 1
fi

VERSION="${1#v}"
PUBLISH_DIR="$2"
OUTPUT_DEB="$3"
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

WORK_DIR="$(mktemp -d)"
trap 'rm -rf "$WORK_DIR"' EXIT
PKG_DIR="$WORK_DIR/pkg"

mkdir -p \
    "$PKG_DIR/DEBIAN" \
    "$PKG_DIR/usr/lib/pixeller" \
    "$PKG_DIR/usr/bin" \
    "$PKG_DIR/usr/share/applications" \
    "$PKG_DIR/usr/share/mime/packages" \
    "$PKG_DIR/usr/share/icons/hicolor/256x256/apps"

cp -a "$PUBLISH_DIR"/. "$PKG_DIR/usr/lib/pixeller/"
chmod +x "$PKG_DIR/usr/lib/pixeller/Pixeller"
# Settings are resolved relative to the process working directory, not the install
# directory; do not package a settings.json that upgrades/uninstalls would own.
rm -f "$PKG_DIR/usr/lib/pixeller/settings.json"

ln -s /usr/lib/pixeller/Pixeller "$PKG_DIR/usr/bin/pixeller"

install -m 0644 "$SCRIPT_DIR/pixeller.desktop" "$PKG_DIR/usr/share/applications/pixeller.desktop"
install -m 0644 "$SCRIPT_DIR/pixeller-mime.xml" "$PKG_DIR/usr/share/mime/packages/pixeller.xml"
install -m 0644 "$SCRIPT_DIR/pixeller.png" "$PKG_DIR/usr/share/icons/hicolor/256x256/apps/pixeller.png"

INSTALLED_SIZE_KB="$(du -sk "$PKG_DIR/usr" | cut -f1)"

cat > "$PKG_DIR/DEBIAN/control" <<EOF
Package: pixeller
Version: ${VERSION}
Section: graphics
Priority: optional
Architecture: amd64
Maintainer: Pixeller
Installed-Size: ${INSTALLED_SIZE_KB}
Description: Pixel-focused image editor for game textures and technical graphics
 Pixeller is a pixel-focused image editor for game textures and technical
 graphics.
EOF

mkdir -p "$(dirname "$OUTPUT_DEB")"
dpkg-deb --root-owner-group --build "$PKG_DIR" "$OUTPUT_DEB"
echo "Built $OUTPUT_DEB"
