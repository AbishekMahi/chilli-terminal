#!/bin/bash
# Builds "Chilli Terminal.app" into dist/mac.noindex:  scripts/build-mac.sh [output folder]
# Needs Xcode and the .NET 10 SDK with "dotnet workload install macos". No Apple account: the app is signed "ad hoc".
# CHILLI_TEST_BUILD=1 adds the part that lets a test script look into a hidden window. Never give that build to anyone.
set -euo pipefail

start=$PWD
cd "$(dirname "$0")/.."
root=$PWD
out=${1:-$root/dist/mac.noindex}
case $out in /*) ;; *) out=$start/$out ;; esac
work=$root/app-mac/obj/bundle
built="$root/app-mac/bin.noindex/Release/net10.0-macos/osx-arm64/Chilli Terminal.app"
app="$out/Chilli Terminal.app"
new="$out/.new.app"   # put together here, so that a failed build leaves the last good app alone
resources="$new/Contents/Resources"
mkdir -p "$out" "$work"

# the manual inside chilli-cli has to match this version
if command -v node >/dev/null; then
  node scripts/gen-features.js >/dev/null
else
  echo "Node.js is not installed: the manual in chilli-cli is used as it is" >&2
fi

app-mac/native/build.sh "$work"
# the build does not see by itself that Info.plist changed, and would keep the one of the last build
rm -f app-mac/obj/Release/*/*/AppManifest.plist
dotnet build app-mac/Chilli.Mac.csproj -c Release -nologo -v quiet -clp:ErrorsOnly ${CHILLI_TEST_BUILD:+-p:TestDrive=1}

rm -rf "${new:?}"
ditto "$built" "$new"
cp "$work/libchillipty.dylib" "$new/Contents/MonoBundle/"
mkdir -p "$resources/bin"
ditto web "$resources/web"
ditto licenses "$resources/licenses"
ditto app-mac/shell "$resources/shell"
install -m 755 app-mac/cli/chilli-cli "$resources/bin/"
cp chilli-status.js LICENSE THIRD-PARTY-NOTICES.md "$resources/"

icon=assets/branding/source/chilli-icon-master-cut.png
if [ ! -f "$work/Chilli.icns" ] || [ "$icon" -nt "$work/Chilli.icns" ]; then
  set=$work/Chilli.iconset
  mkdir -p "$set"
  for size in 16 32 128 256 512; do
    sips -z $size $size "$icon" --out "$set/icon_${size}x${size}.png" >/dev/null
    sips -z $((size * 2)) $((size * 2)) "$icon" --out "$set/icon_${size}x${size}@2x.png" >/dev/null
  done
  iconutil -c icns "$set" -o "$work/Chilli.icns"
fi
cp "$work/Chilli.icns" "$resources/"

find "$new" \( -name .DS_Store -o -name '*.pdb' \) -delete
xattr -cr "$new"
# the libraries first, the app last: "codesign --deep" does not reach the MonoBundle folder
# Microsoft's signature is removed first: replacing the one of libclrgc.dylib fails with "timestamps differ"
find "$new/Contents/MonoBundle" -name '*.dylib' -print0 | xargs -0 codesign --remove-signature
find "$new/Contents/MonoBundle" -name '*.dylib' -print0 | xargs -0 codesign -f -s -
# "runtime": other programs cannot put their code into this one through DYLD_ variables
codesign -f -s - -o runtime --entitlements app-mac/Chilli.entitlements "$new"
codesign --verify --strict "$new"

rm -rf "${app:?}"
mv "$new" "$app"
echo "$app ($(du -sh "$app" | cut -f1 | tr -d ' '))"

# macOS must not offer the build copies as apps of their own
lsregister=/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister
for copy in "$app" "$built"; do
  case $copy in /Applications/*) ;; *) "$lsregister" -u "$copy" >/dev/null 2>&1 || true ;; esac
done
