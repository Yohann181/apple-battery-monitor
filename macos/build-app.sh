#!/usr/bin/env bash
# Builds "Apple Battery Monitor.app" for macOS 13+ with the Command Line Tools alone (no Xcode).
#
#   ./build-app.sh            tests, universal app (Apple Silicon + Intel), .zip and .dmg in build/
#   ./build-app.sh --previews also renders every screen with sample data into build/previews
#   ./build-app.sh --run      builds, then launches the app
#
# Swift Package Manager, with the Command Line Tools only, cannot load Swift macros (SwiftUI's
# @State, Swift Testing's @Test) when the project path contains spaces. The sources are
# therefore mirrored into a temporary folder without spaces before compiling.
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
out="$here/build"
work="${TMPDIR:-/tmp}"
work="${work%/}/apple-battery-monitor-macos"
src="$work/src"
app_name="Apple Battery Monitor"
executable="AppleBatteryMonitor"
version="1.0.0"

previews=0
run=0
for arg in "$@"; do
  case "$arg" in
    --previews) previews=1 ;;
    --run) run=1 ;;
    *) echo "Option inconnue : $arg" >&2; exit 2 ;;
  esac
done

echo "== Sources → $src"
mkdir -p "$src"
rsync -a --delete --exclude .build --exclude build "$here/" "$src/"
cd "$src"

echo "== Tests"
swift test --scratch-path "$work/build" > "$work/tests.log" 2>&1 || { cat "$work/tests.log" >&2; echo "Tests en échec" >&2; exit 1; }
grep -E "Test run with" "$work/tests.log" || true

echo "== Compilation (arm64 + x86_64)"
for arch in arm64 x86_64; do
  swift build -c release --scratch-path "$work/build-$arch" --triple "$arch-apple-macosx13.0" > "$work/build-$arch.log" 2>&1 \
    || { cat "$work/build-$arch.log" >&2; exit 1; }
done

rm -rf "$out"
mkdir -p "$out"
bundle="$out/$app_name.app"
mkdir -p "$bundle/Contents/MacOS" "$bundle/Contents/Resources"
lipo -create -output "$bundle/Contents/MacOS/$executable" \
  "$work/build-arm64/release/$executable" \
  "$work/build-x86_64/release/$executable"

sed "s/__VERSION__/$version/g" "$here/Resources/Info.plist" > "$bundle/Contents/Info.plist"
cp "$here/Resources/AppIcon.icns" "$bundle/Contents/Resources/AppIcon.icns"
plutil -lint "$bundle/Contents/Info.plist" >/dev/null

# Ad-hoc signature: required on Apple Silicon. Not notarized (needs a paid Apple Developer account).
codesign --force --deep --options runtime --sign - "$bundle"
codesign --verify --strict "$bundle"

echo "== Archives"
(cd "$out" && ditto -c -k --keepParent "$app_name.app" "AppleBatteryMonitor-$version-macOS.zip")
staging="$work/dmg"
rm -rf "$staging" && mkdir -p "$staging"
cp -R "$bundle" "$staging/"
ln -s /Applications "$staging/Applications"
hdiutil create -quiet -volname "$app_name" -srcfolder "$staging" -ov -format UDZO "$out/AppleBatteryMonitor-$version-macOS.dmg"
(cd "$out" && shasum -a 256 ./*.zip ./*.dmg > SHA256SUMS.txt)

if [[ $previews == 1 ]]; then
  echo "== Aperçus"
  "$bundle/Contents/MacOS/$executable" --render-previews "$out/previews"
fi

echo "== Terminé"
ls -lh "$out"
lipo -archs "$bundle/Contents/MacOS/$executable"

if [[ $run == 1 ]]; then
  open "$bundle"
fi
