#!/usr/bin/env bash
# Explore the Dungeon (after Skeletron) chest by chest: explore_caves stops at a newly seen chest, loot it,
# continue. Bounded: LEGS legs of at most 120 s each; stops below 60 life or when nothing new is found twice.
J="$(cd "$(dirname "$0")" && pwd)"; C="node $J/call.mjs"
. "$J/guard.sh"
empty=0
for i in $(seq 1 ${LEGS:-15}); do
  guard
  out=$($C explore_caves '{"radius":150,"max_seconds":120,"stop_on":["chest","life_crystal","life_fruit"],"collect_pots":true}' 260 | grep -E "DONE|TIMEOUT|code")
  reason=$(echo "$out" | grep -o '"reason":"[^"]*"' | head -1)
  echo "leg $i: $reason $(echo "$out" | grep -o '"revealedTiles":[0-9]*\|"potsBroken":[0-9]*' | tr '\n' ' ')"
  xy=$(echo "$out" | grep -o '"stoppedAt":{[^}]*}' | grep -o '"x":[0-9]*,"y":[0-9]*')
  if echo "$reason" | grep -qi "chest" && [ -n "$xy" ]; then
    x=$(echo "$xy" | grep -o '"x":[0-9]*' | cut -d: -f2); y=$(echo "$xy" | grep -o '"y":[0-9]*' | cut -d: -f2)
    r=$($C loot_chest "{\"x\":$x,\"y\":$y}" 200 | grep -E "DONE|code" | grep -o '"status":"[a-z]*"\|"reason":"[^"]*"\|"message":"[^"]*"\|"moved":\[[^]]*\]' | tr '\n' ' ')
    echo "  chest ($x,$y): $r" | cut -c1-400; empty=0
  elif echo "$reason" | grep -qi "crystal\|fruit" && [ -n "$xy" ]; then
    echo "  LIFE ITEM at $xy"; break
  else empty=$((empty+1)); [ $empty -ge 2 ] && { echo "nothing new twice: stop"; break; }; fi
  s=$($C get_state '{}' | head -1); l=$(echo "$s" | grep -o '"life":[0-9]*' | head -1 | cut -d: -f2)
  echo "  $(echo "$s" | grep -o '"x":[0-9]*,"y":[0-9]*\|"life":[0-9]*\|"timeOfDay":"[^"]*"' | head -3 | tr '\n' ' ') free=$($C get_inventory '{}' | head -1 | grep -o '"freeSlots":[0-9]*')"
  [ "${l:-0}" -lt 60 ] && { echo "low life: stop"; break; }
done
