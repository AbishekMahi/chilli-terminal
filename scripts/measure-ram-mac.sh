#!/bin/bash
# Shows the memory of one Chilli on a Mac: the window, the WebKit processes of its page and the session host. Programs inside
# the sessions are listed apart and not counted. Read-only: no process is stopped, trimmed or changed.
#   scripts/measure-ram-mac.sh [path of "Chilli Terminal.app"] [--json file]
# Without a path: the app in Applications. "Private" is the memory a process really owns (as in Activity Monitor), "resident"
# also counts shared pages. To compare two settings, open the same tabs, leave the window alone for 60 s (after heavy output:
# 2 minutes), and run this once for each. On Windows: scripts/measure-ram.ps1.
set -euo pipefail
export LC_ALL=C

app="/Applications/Chilli Terminal.app"
json=""
while [ $# -gt 0 ]; do
  case $1 in
    --json) json=${2:?--json needs a file name}; shift 2 ;;
    *) app=${1%/}; shift ;;
  esac
done
[ -d "$app" ] && app=$(cd "$app" && pwd -P)
exe="$app/Contents/MacOS/Chilli"

tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT

ps -axww -o pid=,ppid=,rss=,command= >"$tmp/ps"
# the window and the session host are this program itself; chilli-cli is one too, but it belongs to the session it runs in
awk -v exe="$exe" '{
  pid = $1; line = $0; sub(/^ *[0-9]+ +[0-9]+ +[0-9]+ /, "", line)
  if (line != exe && index(line, exe " ") != 1) next
  rest = substr(line, length(exe) + 1) " "
  if (index(rest, " --cli ")) next
  print pid "\t" (index(rest, " --daemon ") ? "Session host" : "Window")
}' "$tmp/ps" >"$tmp/own"
if [ ! -s "$tmp/own" ]; then
  echo "No Chilli running from $app"
  exit 1
fi

# WebKit runs the page in processes of its own, which are not children of the window: launchd knows whose they are
while IFS=$'\t' read -r pid part; do
  [ "$part" = Window ] || continue
  launchctl print "pid/$pid" 2>/dev/null | awk '
    /^[[:space:]]*services = \{/ { on = 1; next }
    on && /\}/ { exit }
    on && $1 > 0 && $NF ~ /^com\.apple\.WebKit\./ {
      name = $NF; sub(/^com\.apple\.WebKit\./, "", name); sub(/\..*/, "", name)
      print $1 "\tWebKit " name
    }' >>"$tmp/web" || true
done <"$tmp/own"
[ -f "$tmp/web" ] && cat "$tmp/web" >>"$tmp/own"

top -l 1 -stats pid,mem >"$tmp/top"

awk -F'\t' -v json="$json" -v app="$app" -v at="$(date +%Y-%m-%dT%H:%M:%S)" '
  function mb(text,   unit, n) {
    sub(/[+-]$/, "", text); unit = substr(text, length(text)); n = substr(text, 1, length(text) - 1) + 0
    return unit == "G" ? n * 1024 : unit == "M" ? n : unit == "K" ? n / 1024 : n / 1048576
  }
  function quote(s) { gsub(/\\/, "\\\\", s); gsub(/"/, "\\\"", s); gsub(/[[:cntrl:]]/, " ", s); return "\"" s "\"" }
  function row(pid, part) {
    return sprintf("{\"part\": %s, \"pid\": %d, \"privateMB\": %.1f, \"residentMB\": %.1f}", quote(part), pid, own[pid], res[pid])
  }
  FILENAME == ARGV[1] {
    split($0, f, " "); pid = f[1]; res[pid] = f[3] / 1024; kids[f[2]] = kids[f[2]] " " pid
    line = $0; sub(/^ *[0-9]+ +[0-9]+ +[0-9]+ /, "", line); sub(/ .*/, "", line); sub(/.*\//, "", line); sub(/^-/, "", line); name[pid] = line
    next
  }
  FILENAME == ARGV[2] { split($0, f, " "); if (f[1] ~ /^[0-9]+$/) own[f[1]] = mb(f[2]); next }
  { part[$1] = $2; order[++n] = $1 }
  END {
    printf "Chilli: %s\n\n%-24s %8s %10s %11s\n", app, "Part", "PID", "PrivateMB", "ResidentMB"
    for (i = 1; i <= n; i++) {
      pid = order[i]; printf "%-24s %8d %10.1f %11.1f\n", part[pid], pid, own[pid], res[pid]
      total += own[pid]; resident += res[pid]; parts = parts (i > 1 ? ", " : "") row(pid, part[pid])
    }
    printf "\nCHILLI TOTAL: %.1f MB private, %.1f MB resident, %d processes\n", total, resident, n
    # everything that the window and the session host started, and what that started
    tail = 0
    for (i = 1; i <= n; i++) queue[++tail] = order[i]
    for (i = 1; i <= tail; i++) {
      count = split(kids[queue[i]], c, " ")
      for (k = 1; k <= count; k++) {
        pid = c[k]
        if (pid in part || pid in seen || name[pid] == "top" || name[pid] == "ps") continue
        seen[pid] = 1; queue[++tail] = pid; programs++; used += own[pid]
        sessions = sessions (programs > 1 ? ", " : "") row(pid, "session: " name[pid])
      }
    }
    if (programs) printf "Sessions (not counted): %d processes, %.1f MB private\n", programs, used
    if (json != "")
      printf "{\"app\": %s, \"at\": \"%s\", \"totalPrivateMB\": %.1f, \"totalResidentMB\": %.1f,\n \"parts\": [%s],\n \"sessions\": [%s]}\n", quote(app), at, total, resident, parts, sessions > json
  }
' "$tmp/ps" "$tmp/top" "$tmp/own"
