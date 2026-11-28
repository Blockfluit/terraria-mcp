#!/usr/bin/env bash
# Walk the known western route by day, then explore further west until the Dungeon (Old Man / dungeon bricks) shows
# up. At dusk: shelter (box, else hole) with Light's Bane as the auto-defend weapon, wait for morning, mine the
# shelter roof (re-shelter is the task's own job next time), switch back to the bow. Bounded loops only.
J="$(cd "$(dirname "$0")" && pwd)"; C="node $J/call.mjs"
. "$J/guard.sh"
state() { $C get_state '{}' | head -1; }
tod() { state | grep -o '"timeOfDay":"[^"]*"'; }
night_shelter() {
  $C set_reflexes "{\"weapon\":\"Light's Bane\"}" >/dev/null
  ok=""
  # Seen in game: shelter refused "no floor under the feet" (mid-jump) and the bot died at night. Retry after
  # landing, then after a short step, box first then hole.
  for try in 1 2 3 4; do
    for mode in box hole; do
      r=$($C shelter "{\"mode\":\"$mode\"}" 120 | grep -E "DONE|code")
      echo "  shelter $mode #$try: $(echo "$r" | grep -o '"status":"[a-z]*"\|"reason":"[^"]*"\|"message":"[^"]*"' | tr '\n' ' ' | cut -c1-140)"
      echo "$r" | grep -q '"status":"succeeded"' && { ok=1; break 2; }
    done
    $C wait '{"seconds":2}' 20 >/dev/null
    [ $try -ge 2 ] && $C explore "{\"direction\":\"$([ $try = 2 ] && echo right || echo left)\",\"distance\":6,\"surface\":true}" 120 >/dev/null
  done
  [ -z "$ok" ] && echo "  NO SHELTER: fighting the night out"
  for i in $(seq 1 20); do tod | grep -q '"day [0-9]*:[0-9]* AM\|"day 1[01]:[0-9]* AM\|"day 12:[0-9]* PM' && break; $C wait '{"seconds":60}' 80 >/dev/null; done
  # leave: mine whatever blocks sit in the 2x3 body's rows above/beside (a fresh move/explore digs the rest)
  $C set_reflexes '{"weapon":"Platinum Bow"}' >/dev/null
  echo "  morning: $(state | grep -o '"life":[0-9]*\|"timeOfDay":"[^"]*"' | tr '\n' ' ')"
}
DEFAULT_WP="3503,504 3384,504 3156,521 3044,521 2249,468 2211,489 1893,473 1792,480 1648,480"
DIR=${DIR:-left}
[ "$DIR" = right ] && DEFAULT_WP=""
for g in ${WAYPOINTS-$DEFAULT_WP}; do
  guard
  x=${g%,*} y=${g#*,}
  r=$($C move_to "{\"x\":$x,\"y\":$y}" 1200 | grep DONE | grep -o '"status":"[a-z]*"\|"reason":"[^"]*"' | cut -c1-80 | tr '\n' ' ')
  echo "$g: $r $(state | grep -o '"x":[0-9]*,"y":[0-9]*\|"life":[0-9]*\|"timeOfDay":"[^"]*"' | head -3 | tr '\n' ' ')"
  tod | grep -q 'night\|day [67]:[0-9][0-9] PM' && night_shelter
done
last=""; stuck=0
for i in $(seq 1 ${LEGS:-30}); do
  guard
  tod | grep -q 'night\|day [567]:[0-9][0-9] PM' && night_shelter
  out=$($C explore "{\"direction\":\"$DIR\",\"distance\":80,\"surface\":true}" 500)
  st=$(echo "$out" | grep -E "DONE|TIMEOUT" | grep -o '"status":"[a-z]*"\|"stoppedBecause":"[^"]*"\|"progress":"[^"]*"' | tr '\n' ' ' | cut -c1-140)
  s=$(state); echo "$st $(echo "$s" | grep -o '"x":[0-9]*,"y":[0-9]*\|"life":[0-9]*\|"biome":"[^"]*"\|"timeOfDay":"[^"]*"' | head -4 | tr '\n' ' ')"
  echo "$st" | grep -q 'failed\|TIMEOUT' && $C explore "{\"direction\":\"$DIR\",\"distance\":60}" 500 | grep -E "DONE" | grep -o '"status":"[a-z]*"\|"stoppedBecause":"[^"]*"' | tr '\n' ' ' | sed 's/^/  tunnel: /'
  x=$(state | grep -o '"x":[0-9]*' | head -1); if [ "$x" = "$last" ]; then stuck=$((stuck+1)); else stuck=0; fi; last=$x
  [ $stuck -ge 3 ] && { echo "stuck 3x"; break; }
  if [ -n "$STOP_BIOME" ] && echo "$s" | grep -q "\"biome\":\"$STOP_BIOME\""; then echo "REACHED $STOP_BIOME"; exit 0; fi
  if [ -n "$WOOD" ] && echo "$s" | grep -q '"biome":"forest"'; then
    w=$($C get_inventory '{}' | head -1 | grep -o '"name":"Wood","stack":[0-9]*' | grep -o '[0-9]*$'); w=${w:-0}
    for k in 1 2 3 4; do [ "$w" -ge "$WOOD" ] && break; $C chop_tree '{}' 200 >/dev/null; w=$($C get_inventory '{}' | head -1 | grep -o '"name":"Wood","stack":[0-9]*' | grep -o '[0-9]*$'); w=${w:-0}; done
    echo "  wood $w"
  fi
  [ -n "$STOP_BIOME" ] && continue
  d=$($C find '{"category":"npc","radius":100,"name":"Old Man"}' | head -1 | grep -o '"x":[0-9]*,"y":[0-9]*'); [ -n "$d" ] && { echo "OLD MAN $d"; break; }
  for b in "Blue Brick" "Green Brick" "Pink Brick"; do
    br=$($C find "{\"category\":\"block\",\"name\":\"$b\",\"radius\":100}" | head -1 | grep -o '"x":[0-9]*,"y":[0-9]*' | head -1)
    [ -n "$br" ] && { echo "DUNGEON BRICK $b $br"; exit 0; }
  done
  tod | grep -q 'night\|day [67]:[0-9][0-9] PM' && night_shelter
done
