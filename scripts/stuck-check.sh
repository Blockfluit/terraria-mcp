#!/usr/bin/env bash
# Find (and optionally kill) stuck background work: wait loops (`until …; do sleep`), engine-test runs, bridge calls
# and play scripts that have been running longer than a limit. Seen twice: agents left unbounded
# `until grep -q … log; do sleep 15; done` loops polling a log that would never complete; they ran for 9+ hours.
# Usage: scripts/stuck-check.sh [--max-min N] [--kill]
#   --max-min N  older than N minutes counts as stuck (default 120; engine tests and play scripts are bounded far below)
#   --kill       terminate the stuck processes and their children
# Exit 0 = nothing stuck, 1 = stuck processes found (and killed with --kill).
MAX_MIN=120; KILL=0
while [ $# -gt 0 ]; do
  case "$1" in
    --max-min) MAX_MIN="$2"; shift 2 ;;
    --kill) KILL=1; shift ;;
    *) echo "unknown argument: $1" >&2; exit 2 ;;
  esac
done
limit=$((MAX_MIN * 60))
found=0
# shells whose command is a wait loop, plus engine tests, bridge calls and the play scripts
while read -r pid etimes; do
  [ -r "/proc/$pid/cmdline" ] || continue
  cmd=$(tr '\0' ' ' < "/proc/$pid/cmdline")
  case "$cmd" in
    *"until "*"sleep"*|*"while "*"sleep"*|*engine-test.sh*|*engine-test/run.mjs*|*scripts/play/*|*call.mjs*|*hellevator.sh*|*tmp/*.sh*) ;;
    *) continue ;;
  esac
  case "$cmd" in *stuck-check.sh*) continue ;; esac
  (( etimes > limit )) || continue
  found=1
  what=$(echo "$cmd" | grep -o 'until .\{0,160\}\|while .\{0,160\}\|engine-test[^ ]* [^<]\{0,120\}\|scripts/play/[^ ]*\|call.mjs [^ ]* [^ ]*\|[^ ]*\.sh' | head -1)
  echo "STUCK pid $pid, running $((etimes / 60)) min: ${what:-$(echo "$cmd" | cut -c1-160)}"
  if (( KILL )); then
    pkill -TERM -P "$pid" 2>/dev/null; kill -TERM "$pid" 2>/dev/null && echo "  killed $pid"
  fi
done < <(ps -eo pid=,etimes= --sort=-etimes)
(( found )) || echo "stuck-check: nothing running longer than $MAX_MIN min"
exit $found
