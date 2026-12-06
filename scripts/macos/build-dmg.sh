#!/usr/bin/env bash
# Builds ServerPicker+ as a macOS .app bundle and packages it into a .dmg.
# Must run on macOS (needs sips, iconutil, hdiutil, codesign).
#
# Usage: scripts/macos/build-dmg.sh [arm64|x64]     (default: native architecture)
# Output: dist/ServerPickerPlus-<version>-macos-<arch>.dmg
set -euo pipefail

ARCH="${1:-}"
if [[ -z "$ARCH" ]]; then
  [[ "$(uname -m)" == "arm64" ]] && ARCH="arm64" || ARCH="x64"
fi
case "$ARCH" in arm64|x64) ;; *) echo "arch must be arm64 or x64" >&2; exit 1 ;; esac

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
RID="osx-$ARCH"
APP_NAME="ServerPicker+"
EXE_NAME="ServerPickerPlus"
VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$ROOT/ServerPickerX/ServerPickerX.csproj" | head -1)"
VERSION="${VERSION:-1.0.0}"
# CFBundleVersion must be numeric-ish; keep the pre-release suffix only in the file name.
PLIST_VERSION="${VERSION%%-*}"

WORK="$ROOT/dist/work-$ARCH"
PUBLISH="$WORK/publish"
BUNDLE="$WORK/$APP_NAME.app"
STAGE="$WORK/dmg"
DMG="$ROOT/dist/ServerPickerPlus-$VERSION-macos-$ARCH.dmg"

rm -rf "$WORK"; mkdir -p "$PUBLISH" "$STAGE" "$ROOT/dist"

echo "==> 1/5 Publishing ($RID)"
# A normal (non single-file) publish keeps native libs as real files inside the bundle, which codesign prefers.
dotnet publish "$ROOT/ServerPickerX/ServerPickerX.csproj" \
  -c Release -r "$RID" --self-contained true \
  -p:PublishSingleFile=false -p:EnableCompressionInSingleFile=false \
  -o "$PUBLISH"

echo "==> 2/5 Creating app bundle"
mkdir -p "$BUNDLE/Contents/MacOS" "$BUNDLE/Contents/Resources"
cp -R "$PUBLISH/." "$BUNDLE/Contents/MacOS/"
chmod +x "$BUNDLE/Contents/MacOS/$EXE_NAME"
sed "s/__VERSION__/$PLIST_VERSION/g" "$ROOT/scripts/macos/Info.plist.template" > "$BUNDLE/Contents/Info.plist"

echo "==> 3/5 Building icon"
ICONSET="$WORK/AppIcon.iconset"; mkdir -p "$ICONSET"
SRC="$ROOT/ServerPickerX/Assets/branding/app-icon.png"   # 512x512
for s in 16 32 128 256 512; do
  sips -z $s $s "$SRC" --out "$ICONSET/icon_${s}x${s}.png" >/dev/null
  d=$((s*2)); [[ $d -le 512 ]] && sips -z $d $d "$SRC" --out "$ICONSET/icon_${s}x${s}@2x.png" >/dev/null
done
cp "$SRC" "$ICONSET/icon_256x256@2x.png"; cp "$SRC" "$ICONSET/icon_512x512.png"
iconutil -c icns "$ICONSET" -o "$BUNDLE/Contents/Resources/AppIcon.icns"

echo "==> 4/5 Ad-hoc code signing (no Apple Developer ID needed)"
codesign --force --deep --sign - "$BUNDLE"

echo "==> 5/5 Creating DMG"
cp -R "$BUNDLE" "$STAGE/"
ln -s /Applications "$STAGE/Applications"
rm -f "$DMG"
hdiutil create -volname "$APP_NAME" -srcfolder "$STAGE" -ov -format UDZO "$DMG" >/dev/null

echo "Done: $DMG"
