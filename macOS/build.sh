#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
out="$PWD/artifacts/macOS"
app="$work/volume/NightPrint.app"
icon="prototypes/Argus/Assets/NightPrint.png"
mkdir -p "$out" "$app/Contents/MacOS" "$app/Contents/Resources" "$work/NightPrint.iconset"
cp macOS/Info.plist "$app/Contents/"
plutil -lint "$app/Contents/Info.plist"
cp LICENSE "$app/Contents/Resources/"
for size in 16 32 128 256 512; do
    sips -z "$size" "$size" "$icon" --out "$work/NightPrint.iconset/icon_${size}x${size}.png" >/dev/null
    sips -z "$((size * 2))" "$((size * 2))" "$icon" --out "$work/NightPrint.iconset/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$work/NightPrint.iconset" -o "$app/Contents/Resources/NightPrint.icns"
xcrun swiftc -swift-version 5 -D NIGHTPRINT_QA -parse-as-library macOS/Sources/*.swift macOS/Tests/*.swift -o "$work/check"
if [[ "${1:-}" == "--ci" && "${GITHUB_ACTIONS:-}" == "true" && ! -x /Applications/LibreOffice.app/Contents/MacOS/soffice ]]; then
    brew install --cask libreoffice || brew install --cask libreoffice-still
fi
"$work/check" "$icon"
for arch in arm64 x86_64; do
    xcrun swiftc -swift-version 5 -parse-as-library -O -target "${arch}-apple-macos13.0" macOS/Sources/*.swift -o "$work/$arch"
done
exe="$app/Contents/MacOS/NightPrint"
lipo -create "$work/arm64" "$work/x86_64" -output "$exe"
lipo "$exe" -verify_arch arm64 x86_64
codesign --force --sign - "$app"
codesign --verify --strict --verbose "$app"
ln -s /Applications "$work/volume/Applications"
dmg=NightPrint-macOS-Universal-Preview.dmg
hdiutil create -ov -volname "NightPrint Preview" -srcfolder "$work/volume" -format UDZO "$out/$dmg"
hdiutil verify "$out/$dmg"
cd "$out"
shasum -a 256 "$dmg" > SHA256SUMS.txt
shasum -a 256 -c SHA256SUMS.txt
