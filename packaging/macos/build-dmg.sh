#!/usr/bin/env bash
# Build the Pixeller macOS .dmg.
#
# Usage: build-dmg.sh <version> <publish-dir> <output-dmg>
#
# The app bundle contains the self-contained publish output in Contents/MacOS,
# the application icon in Contents/Resources/logo.icns, and Info.plist with the
# com.pixeller.pixeller bundle identifier and the .pxd placeholder document type.
#
# logo.icns is generated once from Pixeller.Desktop/logo.ico with Pillow:
#   Image.open("Pixeller.Desktop/logo.ico").save("packaging/macos/logo.icns")
set -euo pipefail

if [ "$#" -ne 3 ]; then
    echo "Usage: $0 <version> <publish-dir> <output-dmg>" >&2
    exit 1
fi

VERSION="${1#v}"
PUBLISH_DIR="$2"
OUTPUT_DMG="$3"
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

APP_DIR="$WORK_DIR/Pixeller.app"
CONTENTS_DIR="$APP_DIR/Contents"
MACOS_DIR="$CONTENTS_DIR/MacOS"
RESOURCES_DIR="$CONTENTS_DIR/Resources"
mkdir -p "$MACOS_DIR" "$RESOURCES_DIR"

cp -a "$PUBLISH_DIR"/. "$MACOS_DIR/"
chmod +x "$MACOS_DIR/Pixeller"
# Settings are resolved relative to the process working directory, not the bundle;
# do not ship a settings.json that replacing the app would overwrite or remove.
rm -f "$MACOS_DIR/settings.json"
cp "$SCRIPT_DIR/logo.icns" "$RESOURCES_DIR/logo.icns"
sed "s/__VERSION__/${VERSION}/g" "$SCRIPT_DIR/Info.plist" > "$CONTENTS_DIR/Info.plist"
plutil -lint "$CONTENTS_DIR/Info.plist"

DMG_STAGE="$WORK_DIR/dmg"
mkdir -p "$DMG_STAGE"
cp -R "$APP_DIR" "$DMG_STAGE/Pixeller.app"
ln -s /Applications "$DMG_STAGE/Applications"

mkdir -p "$(dirname "$OUTPUT_DMG")"
rm -f "$OUTPUT_DMG"
hdiutil create -volname "Pixeller" -srcfolder "$DMG_STAGE" -ov -format UDZO "$OUTPUT_DMG"
echo "Built $OUTPUT_DMG"
