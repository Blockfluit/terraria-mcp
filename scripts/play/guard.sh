#!/usr/bin/env bash
# Shared guard for the play loops (source it after setting C="node .../call.mjs"):
#   guard   — call before every leg. If the bridge doesn't answer, the game is reloaded once with dev-reload.sh
#             (which also recovers a crashed, hung game) and the reflex settings are restored; if it still doesn't
#             answer, the loop exits 3 ("BRIDGE DOWN"), so the main session is notified at once instead of a loop
#             spinning against a dead game. Also exits 4 once the loop ran longer than MAX_MIN minutes (default 30)
#             and 5 after STUCK_LEGS legs (default 3) in a row at the same position.
# Seen: the game crashed (FNA/SDL "Main engine crash") and a loop kept calling the dead bridge for ~15+ minutes.
GUARD_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
GUARD_REPO="$(cd "$GUARD_DIR/../.." && pwd)"
GUARD_START=$SECONDS
GUARD_LASTPOS=""; GUARD_SAME=0
REFLEXES=${REFLEXES:-'{"auto_defend":true,"quick_heal_threshold":0.5,"weapon":"Platinum Bow","ammo":"Wooden Arrow","reserve_ammo":["Flaming Arrow","Jester\u0027s Arrow"],"platform_reserve":20,"trash_when_full":["Dirt Block","Ebonstone Block","Sand Block","Mud Block","Silt Block","Snow Block","Ice Block","Ebonsand Block","Acorn","Cactus","Worm Tooth","Rotten Chunk","Cobweb","Vine","Jungle Grass Seeds","Blinkroot Seeds"]}'}

guard_state() { timeout 40 node "$GUARD_DIR/call.mjs" get_state '{}' 15 2>/dev/null | head -1; }

guard() {
  if (( SECONDS - GUARD_START > ${MAX_MIN:-30} * 60 )); then echo "GUARD: time limit ${MAX_MIN:-30} min reached: stop"; exit 4; fi
  local s; s="$(guard_state)"
  if [[ "$s" != RESULT* ]]; then
    echo "GUARD: bridge not answering ($(echo "$s" | cut -c1-80)); reloading the game"
    timeout 900 "$GUARD_REPO/scripts/dev-reload.sh" 2>&1 | grep -E "crashed|ERROR|request_control" | sed 's/^/GUARD: /'
    s="$(guard_state)"
    [[ "$s" == RESULT* ]] || { echo "GUARD: BRIDGE DOWN after a reload: stop"; exit 3; }
    timeout 40 node "$GUARD_DIR/call.mjs" set_reflexes "$REFLEXES" >/dev/null 2>&1
    timeout 40 node "$GUARD_DIR/call.mjs" set_nameplate '{"text":"Claude Opus 5.5"}' >/dev/null 2>&1
    echo "GUARD: game back at $(echo "$s" | grep -o '"x":[0-9]*,"y":[0-9]*' | head -1)"
  fi
  local pos; pos="$(echo "$s" | grep -o '"x":[0-9]*,"y":[0-9]*' | head -1)"
  if [[ -n "$pos" && "$pos" == "$GUARD_LASTPOS" ]]; then GUARD_SAME=$((GUARD_SAME + 1)); else GUARD_SAME=0; fi
  GUARD_LASTPOS="$pos"
  if (( GUARD_SAME >= ${STUCK_LEGS:-3} )); then echo "GUARD: no movement for $GUARD_SAME legs at $pos: stop"; exit 5; fi
}
