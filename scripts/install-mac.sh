#!/bin/bash
# Builds Chilli Terminal and puts it into Applications:  scripts/install-mac.sh
#   scripts/install-mac.sh --wait    builds now, waits until you quit Chilli yourself, installs and opens it again
# Your settings and sessions in ~/Library/Application Support/Chilli are not touched.
set -euo pipefail
cd "$(dirname "$0")/.."

name="Chilli Terminal.app"
to=/Applications
if [ ! -w "$to" ]; then
  to=$HOME/Applications
  mkdir -p "$to"
fi
new="$to/.chilli-new.app"
trap 'rm -rf "${new:?}"' EXIT

# -a: also the Chilli this script was started from, which pgrep leaves out otherwise
running() { pgrep -a -f "^$to/$name/Contents/MacOS/Chilli" >/dev/null; }
stop() { echo "$1 Nothing was changed." >&2; exit 1; }

case ${1:-} in
  "") if running; then stop "Chilli is running and its sessions would be lost. Choose \"Quit and end all sessions\" in Chilli and run this again, or use --wait."; fi ;;
  --wait) ;;
  *) stop "Unknown option $1." ;;
esac

CHILLI_TEST_BUILD= scripts/build-mac.sh "$PWD/dist/mac.noindex"
rm -rf "${new:?}"
ditto "dist/mac.noindex/$name" "$new"
codesign --verify --strict "$new"

reopen=""
if running; then
  reopen=1
  echo "Ready. Waiting until you choose \"Quit and end all sessions\" in Chilli."
  while running; do sleep 1; done
fi

if [ -e "$to/$name" ]; then
  id=$(/usr/libexec/PlistBuddy -c 'Print CFBundleIdentifier' "$to/$name/Contents/Info.plist" 2>/dev/null || true)
  [ "$id" = io.github.abishekmahi.chilli ] || stop "$to/$name is another program."
  if running; then stop "Chilli was opened again."; fi
  rm -rf "${to:?}/$name"
fi
mv "$new" "$to/$name"
touch "$to/$name"   # lets Finder show the new icon
/System/Library/CoreServices/pbs -update 2>/dev/null || true   # lets Finder see "Open with Chilli" now
echo "Installed: $to/$name"
if [ -n "$reopen" ]; then open "$to/$name"; fi
