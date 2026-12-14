#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
work=$(mktemp -d "$PWD/build-mac.XXXXXX")
trap 'rm -rf "$work"' EXIT
stage="$work/image"
app="$stage/FrameGauge.app"
bin="$app/Contents/MacOS/FrameGauge"
dmg="$PWD/dist/FrameGauge-macOS-universal.dmg"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" dist
cp macOS/Info.plist "$app/Contents/"
plutil -lint "$app/Contents/Info.plist"
python3 scripts/icon.py "$work" --mac
iconutil -c icns "$work/FrameGauge.iconset" -o "$app/Contents/Resources/FrameGauge.icns"
for arch in arm64 x86_64; do
    echo "Compiling $arch"
    xcrun swiftc -parse-as-library -swift-version 5 -O -target "$arch-apple-macosx13.0" macOS/*.swift \
        -framework AppKit -framework SwiftUI -framework IOKit -framework ScreenCaptureKit \
        -framework CoreMedia -o "$work/FrameGauge-$arch"
done
lipo -create "$work/FrameGauge-arm64" "$work/FrameGauge-x86_64" -output "$bin"
lipo "$bin" -verify_arch arm64 x86_64
lipo -info "$bin"
codesign --force --sign - --timestamp=none "$app"
codesign -vv --strict --verify "$app"
"$bin" --self-test
if [[ "${1:-}" == "--smoke-test" ]]; then
    echo "Checking AppKit windows and top-left HUD"
    "$bin" --smoke-test
fi
ln -s /Applications "$stage/Applications"
hdiutil create -quiet -ov -srcfolder "$stage" -volname "FrameGauge" -fs HFS+ -format UDZO "$dmg"
hdiutil verify "$dmg"
mount="$work/verify"
mkdir "$mount"
hdiutil attach -readonly -nobrowse -mountpoint "$mount" "$dmg"
trap 'hdiutil detach "$mount" || true; rm -rf "$work"' EXIT
cmp "$bin" "$mount/FrameGauge.app/Contents/MacOS/FrameGauge"
codesign --verify --strict --verbose "$mount/FrameGauge.app"
test "$(readlink "$mount/Applications")" = "/Applications"
hdiutil detach "$mount"
trap 'rm -rf "$work"' EXIT
shasum -a 256 "$dmg"
