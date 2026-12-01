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
  # Bounded by a `timeout N` parent that hasn't run out yet: not stuck (seen: an agent's inner `until` loop under
  # `timeout 3300` was flagged and killed).
  bounded=0; a=$pid
  if [[ "$cmd" =~ ^timeout\ (-[^ ]+\ )*([0-9]+)s?\  ]] && (( etimes < BASH_REMATCH[2] )); then continue; fi
  for _ in 1 2 3 4 5 6; do
    a=$(ps -o ppid= -p "$a" 2>/dev/null | tr -d ' '); [[ -n "$a" && "$a" != 1 && "$a" != 0 ]] || break
    acmd=$(tr '\0' ' ' < "/proc/$a/cmdline" 2>/dev/null)
    if [[ "$acmd" =~ ^timeout\ (-[^ ]+\ )*([0-9]+)s?\  ]]; then
      aet=$(ps -o etimes= -p "$a" | tr -d ' ')
      (( aet < BASH_REMATCH[2] )) && bounded=1; break
    fi
  done
  (( bounded )) && continue
  found=1
  what=$(echo "$cmd" | grep -o 'until .\{0,160\}\|while .\{0,160\}\|engine-test[^ ]* [^<]\{0,120\}\|scripts/play/[^ ]*\|call.mjs [^ ]* [^ ]*\|[^ ]*\.sh' | head -1)
  echo "STUCK pid $pid, running $((etimes / 60)) min: ${what:-$(echo "$cmd" | cut -c1-160)}"
  if (( KILL )); then
    pkill -TERM -P "$pid" 2>/dev/null; kill -TERM "$pid" 2>/dev/null && echo "  killed $pid"
  fi
done < <(ps -eo pid=,etimes= --sort=-etimes)
(( found )) || echo "stuck-check: nothing running longer than $MAX_MIN min"
# The main game (instance 0): a Claude Code restart or a crash leaves it down while player agents wait on a dead bridge
# (seen twice: nothing ran for hours). Reported, never fatal: relaunch with scripts/dev-reload.sh.
if [[ "${STUCK_CHECK_GAME:-1}" == 1 ]]; then
  here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
  if ! timeout 15 node "$here/play/call.mjs" --read ping '{}' 5 2>/dev/null | head -1 | grep -q '^RESULT'; then
    echo "stuck-check: MAIN GAME DOWN (bridge 7878 not answering): relaunch with scripts/dev-reload.sh"
  fi
fi
exit $found
