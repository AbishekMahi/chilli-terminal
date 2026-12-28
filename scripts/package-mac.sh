#!/bin/bash
# Makes the Mac download: dist/mac.noindex/Chilli-<version>-mac-arm64.zip.
#   scripts/package-mac.sh            release.yml runs it; the files for Homebrew come from packaging/make-packages.js
set -euo pipefail
cd "$(dirname "$0")/.."; out=dist/mac.noindex
CHILLI_TEST_BUILD= scripts/build-mac.sh "$PWD/$out"; app="$out/Chilli Terminal.app"
v=$(/usr/libexec/PlistBuddy -c 'Print CFBundleShortVersionString' "$app/Contents/Info.plist"); zip="$out/Chilli-$v-mac-arm64.zip"
rm -f "$zip"; ditto -c -k --keepParent --norsrc "$app" "$zip"
echo "$zip"; shasum -a 256 "$zip" | cut -d' ' -f1
