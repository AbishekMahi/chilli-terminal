#!/bin/bash
# Makes the download for Homebrew: dist/mac.noindex/Chilli-<version>-mac-arm64.zip and the matching cask file.
#   scripts/package-mac.sh            then put both online as packaging/homebrew/README.md says (the owner does that)
set -euo pipefail
cd "$(dirname "$0")/.."; out=dist/mac.noindex
CHILLI_TEST_BUILD= scripts/build-mac.sh "$PWD/$out"; app="$out/Chilli Terminal.app"
v=$(/usr/libexec/PlistBuddy -c 'Print CFBundleShortVersionString' "$app/Contents/Info.plist"); zip="$out/Chilli-$v-mac-arm64.zip"
rm -f "$zip"; ditto -c -k --keepParent --norsrc "$app" "$zip"; sum=$(shasum -a 256 "$zip" | cut -d' ' -f1)
sed -e "s/@VERSION@/$v/" -e "s/@SHA256@/$sum/" packaging/homebrew/chilli-terminal.rb.in > "$out/chilli-terminal.rb"
echo "$zip"; echo "$sum"
