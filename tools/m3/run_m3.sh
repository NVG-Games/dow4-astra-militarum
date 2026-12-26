#!/usr/bin/env bash
# Plays one match list of plan m3 (or m4) until every id has a result: config, game through Steam, copy, again.
#   run_m3.sh <series dir> <list> [Mode] [matches per session] ["Key = Value" ...]
#   run_m3.sh D:/runs/m3a control Vanilla ; run_m3.sh D:/runs/m3a cover ; run_m3.sh D:/runs/m3a det1 AstraMilitarum 1
# A series dir belongs to one plugin build (its hash is kept in build.txt): <dir>/m3 is what judge.py reads, <dir>/logs has both logs of
# every session. Finished ids are skipped, so a broken series goes on with the same command. The lists "vanilla" and "vanilla2" have the same
# ids: give each mode its own series dir. The config is put back on every exit; after a hard kill the next start puts it back first (copy:
# <config>.before-m3). Only the process started here is ever closed.
# M3_WATCH=1 starts watch.ps1 beside each session: it closes the game when the PC is in trouble. M3_PAUSE=60: seconds between two sessions.
# M3_BEFORE="bash wait-until-quiet.sh": a command before each session, for a PC that others use, too; when it fails the series ends.
# Exit: 0 all played, 1 not started, 2 two sessions without a new result or duel, 3 the game was already running, 4 the watch stopped the series, 5 M3_BEFORE failed.
set -u
HERE=$(cd "$(dirname "$0")" && pwd)
OUT=${1:?series dir}; LIST=${2:?list}; MODE=${3:-AstraMilitarum}; PER=${4:-10}; shift $(( $# < 4 ? $# : 4 ))
B=${M3_BEPINEX:-${DOW4_GAME_DIR:-D:/SteamLibrary/steamapps/common/DawnOfWar4/DawnOfWar4}/BepInEx}   # DOW4_GAME_DIR as in the project file
PL=${M3_PLAYERLOG:-$USERPROFILE/AppData/LocalLow/KingArt GmbH/DawnOfWar4/Player.log}
POLL=${M3_POLL:-10}; MATCHMIN=${M3_MATCH_MINUTES:-18}
CFG="$B/config/nvg.dow4.astramilitarum.cfg"; DLL="$B/plugins/AstraMilitarum/AstraMilitarum.dll"; TSV="$HERE/lists/$LIST.tsv"
say() { echo "$(date +%H:%M:%S) $LIST: $*"; }
gamepid() { tasklist //FI "IMAGENAME eq DawnOfWar4.exe" //FO CSV //NH 2>/dev/null | sed -n 's/^"DawnOfWar4\.exe","\([0-9][0-9]*\)".*/\1/p' | head -1; }   # empty: not running
running() { [ -n "$(gamepid)" ]; }
ids() { grep -v '^#' "$TSV" | cut -f1 | grep .; }
left() { ids | while read -r i; do grep -q "^$i," "$OUT/m3/results.csv" 2>/dev/null || echo "$i"; done; }
lines() { cat "$OUT/m3/results.csv" "$OUT/m3/duels.csv" 2>/dev/null | grep -vc '^id,\|^match,'; }   # results and duels so far, without the headers
for f in "$TSV" "$CFG" "$DLL"; do [ -f "$f" ] || { say "missing: $f"; exit 1; }; done
case $MODE in AstraMilitarum|Vanilla) ;; *) say "Mode is AstraMilitarum or Vanilla, not $MODE"; exit 1;; esac
running && { say "the game is already running; not starting"; exit 3; }

mkdir -p "$OUT/m3/sums" "$OUT/logs"
hash=$(sha256sum "$DLL" | cut -c1-16)
[ -f "$OUT/build.txt" ] || echo "$hash" > "$OUT/build.txt"
[ "$(cat "$OUT/build.txt")" = "$hash" ] || { say "this series was played with another plugin build; use a new series dir"; exit 1; }

KEEP="$CFG.before-m3"   # one copy beside the config, never overwritten while the config is in test state (a killed run leaves it there)
if grep -q "^Plan = m3" "$CFG"; then
  if [ -f "$KEEP" ] && ! grep -q "^Plan = m3" "$KEEP"; then cp "$KEEP" "$CFG" || exit 1; say "config put back after a broken run"
  else say "the config is in test state (Plan = m3) and there is no clean copy; put it right by hand"; exit 1; fi
fi
cp "$CFG" "$KEEP" || exit 1
restore() { cp "$KEEP" "$CFG" && say "config restored"; }
trap restore EXIT
trap 'exit 130' INT TERM
setkey() {   # a key the plugin has not written yet goes under its section
  if grep -q "^$2 = " "$CFG"; then sed -i "s|^$2 = .*|$2 = $3|" "$CFG"; else sed -i "s|^\[$1\].*|&\n$2 = $3|" "$CFG"; fi
  grep -q "^$2 = $3" "$CFG" || { say "could not set $2"; exit 1; }
}

session() {
  local no=$1 n=$2 pid= now start el over= limit
  setkey General Mode "$MODE"
  for kv in "Plan = m3" "M3List = matches.tsv" "M3SessionMatches = $PER" "QuitAfterScreenshots = true" "AutoStartScenario = " "ScreenshotDelays = " "${EXTRA[@]}"; do
    setkey Test "${kv%% = *}" "${kv#* = }"
  done
  rm -rf "$B/m3" && cp -r "$OUT/m3" "$B/m3" && cp "$TSV" "$B/m3/matches.tsv" && cp -r "$HERE/duels" "$B/m3/duels" && : > "$B/m3/go" || return 1   # go: the runner plays only when this script started the game
  [ -f "$B/LogOutput.log" ] && mv "$B/LogOutput.log" "$B/LogOutput.pre-m3.log"
  limit=$(( ((n < PER ? n : PER) * MATCHMIN + 10) * 60 ))
  say "session $no: $n left, at most $((limit / 60)) min"
  powershell.exe -NoProfile -Command "Start-Process 'steam://rungameid/2272360'"
  start=$(date +%s)
  while :; do
    el=$(( $(date +%s) - start ))
    now=$(gamepid)
    if [ -n "$now" ] && [ -z "$pid" ]; then
      pid=$now; say "game pid $pid"
      [ -n "${M3_WATCH:-}" ] && powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$HERE/watch.ps1" -Id "$pid" -Out "$OUT" >/dev/null 2>&1 &
    elif [ -n "$now" ] && [ "$now" != "$pid" ]; then say "our game is gone and another one runs (pid $now); leaving that one alone"; break
    elif [ -n "$now" ]; then :
    elif [ -n "$pid" ]; then say "game closed after ${el}s"; break
    elif [ $el -gt 240 ]; then say "the game never started"; break; fi
    # the runner quits by itself when its session is over; a crash window can keep the process alive. Not in the first minute: until Unity
    # starts a new Player.log the file is the one of the session before
    [ -z "$over" ] && [ $el -gt 60 ] && grep -q "\[M3\] session over\|out of memory" "$B/LogOutput.log" "$PL" 2>/dev/null && [ -n "$pid" ] && over=$el
    if [ -n "$pid" ] && { [ $el -gt $limit ] || { [ -n "$over" ] && [ $((el - over)) -gt 120 ]; }; }; then
      say "still running after ${el}s; closing our game"; taskkill //F //PID "$pid" >/dev/null 2>&1; sleep "$POLL"; break
    fi
    sleep "$POLL"
  done
  sleep "$POLL"
  cp "$B/LogOutput.log" "$OUT/logs/$LIST.$MODE.$no.LogOutput.log" 2>/dev/null; cp "$PL" "$OUT/logs/$LIST.$MODE.$no.Player.log" 2>/dev/null
  cp -r "$B/m3/." "$OUT/m3/" && rm -rf "$OUT/m3/matches.tsv" "$OUT/m3/go" "$OUT/m3/duels"
  grep -h "\[M3\] FAILED\|\[Error *: *Astra" "$OUT/logs/$LIST.$MODE.$no.LogOutput.log" 2>/dev/null | cut -c1-220 | head -5
}

EXTRA=("$@"); no=$(ls "$OUT/logs" 2>/dev/null | grep -c "^$LIST\.$MODE\..*LogOutput"); idle=0
while :; do
  n=$(left | wc -l)
  [ -f "$OUT/stop" ] && { say "stopped by the watch: $(tr -d '\r\n' < "$OUT/stop"); $n left"; exit 4; }   # first: trouble with the PC is news even when all is played
  [ "$n" = 0 ] && { say "all played; $(ls "$OUT/logs" | grep -c LogOutput) sessions in $OUT/logs"; exit 0; }
  [ $idle -ge 2 ] && { say "two sessions without a new result or duel; left: $(left | tr '\n' ' ')"; exit 2; }
  [ $no -gt 0 ] && [ -n "${M3_PAUSE:-}" ] && sleep "$M3_PAUSE"
  [ -z "${M3_BEFORE:-}" ] || bash -c "$M3_BEFORE" || { say "'$M3_BEFORE' failed; left: $(left | tr '\n' ' ')"; exit 5; }
  running && { say "the game is running, somebody plays; stopping, left: $(left | tr '\n' ' ')"; exit 3; }
  no=$((no + 1)); had=$(lines); session $no "$n" || exit 1
  if [ "$(lines)" -gt "$had" ]; then idle=0; else idle=$((idle + 1)); fi   # a long list of duels goes on in the next session without a result yet
done
