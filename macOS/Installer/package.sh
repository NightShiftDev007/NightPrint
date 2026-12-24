#!/bin/bash
# Package a built app without Finder automation or changes to the user's Finder settings.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
app="$1"
target="$2"
temp="$(mktemp -d)"
volume="$temp/NightPrint"
mounted=0
detach() {
    if [[ $mounted == 1 ]]; then
        hdiutil detach "$volume" || { sleep 2; hdiutil detach "$volume" || return 1; }
        mounted=0
    fi
}
cleanup() {
    detach || return
    rm -rf "$temp"
}
trap cleanup EXIT

python3 -m venv "$temp/env"
python="$temp/env/bin/python"
"$python" -m pip install --disable-pip-version-check --only-binary :all: --require-hashes -r "$here/requirements.txt"
xcrun swift "$here/Background.swift" "$temp" "$here/../../prototypes/Argus/Assets/NightPrint.png"
cp "$temp/Preview.png" "$(dirname "$target")/NightPrint-Install-Preview.png"
/usr/bin/tiffutil -cathidpicheck "$temp/Install.png" "$temp/Install@2x.png" -out "$temp/Install.tiff"

# Write the alias on the same volume that Finder will read after compression.
size=$(( $(du -sk "$app" | cut -f1) / 1024 + 48 ))
hdiutil create -size "${size}m" -fs HFS+ -volname NightPrint "$temp/volume.dmg"
hdiutil attach "$temp/volume.dmg" -nobrowse -mountpoint "$volume"
mounted=1
ditto "$app" "$volume/NightPrint.app"
ln -s /Applications "$volume/Applications"
mkdir "$volume/.background"
cp "$temp/Install.tiff" "$volume/.background/"
"$python" "$here/layout.py" configure "$volume"
detach
hdiutil convert "$temp/volume.dmg" -ov -format UDZO -o "$target"
hdiutil verify "$target"

# Remount the shipped DMG read-only. Check the actual Finder data, link and signed app.
hdiutil attach "$target" -readonly -nobrowse -mountpoint "$volume"
mounted=1
"$python" "$here/layout.py" verify "$volume"
cmp "$temp/Install.tiff" "$volume/.background/Install.tiff"
codesign --verify --strict --verbose "$volume/NightPrint.app"
cmp "$app/Contents/MacOS/NightPrint" "$volume/NightPrint.app/Contents/MacOS/NightPrint"
detach
