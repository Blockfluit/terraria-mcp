#!/usr/bin/env bash
# Tunnel/walk in DIR at the current depth until BIOME is reached; then look for a Bee Hive (Larva / Hive blocks)
# with explore_caves legs. Bounded; stops below 60 life.
J="$(cd "$(dirname "$0")" && pwd)"; C="node $J/call.mjs"; DIR=${DIR:-right}
. "$J/guard.sh"
st() { $C get_state '{}' | head -1; }
hive() { for n in Larva Hive; do h=$($C find "{\"category\":\"block\",\"name\":\"$n\",\"radius\":120}" | head -1 | grep -o '"x":[0-9]*,"y":[0-9]*' | head -1); [ -n "$h" ] && { echo "FOUND $n at $h"; return 0; }; done; return 1; }
for i in $(seq 1 ${LEGS:-25}); do
  guard
  hive && exit 0
  s=$(st)
  if echo "$s" | grep -q "\"biome\":\"${BIOME:-jungle}\""; then
    out=$($C explore_caves '{"radius":120,"max_seconds":120,"stop_on":["life_crystal","life_fruit"]}' 260 | grep -E "DONE|TIMEOUT|code")
  else
    out=$($C explore "{\"direction\":\"$DIR\",\"distance\":60}" 500 | grep -E "DONE|TIMEOUT|code")
  fi
  s=$(st); echo "leg $i: $(echo "$out" | grep -o '"name":"[a-z_]*"\|"reason":"[^"]*"\|"stoppedBecause":"[^"]*"' | head -2 | tr '\n' ' ' | cut -c1-150) $(echo "$s" | grep -o '"x":[0-9]*,"y":[0-9]*\|"biome":"[^"]*"\|"life":[0-9]*\|"timeOfDay":"[^"]*"' | head -4 | tr '\n' ' ')"
  if echo "$out" | grep -q 'found a Life'; then xy=$(echo "$out" | grep -o '"stoppedAt":{[^}]*}' | grep -o '"x":[0-9]*,"y":[0-9]*'); x=$(echo "$xy" | grep -o '"x":[0-9]*' | cut -d: -f2); y=$(echo "$xy" | grep -o '"y":[0-9]*' | cut -d: -f2)
    $C mine "{\"x\":$x,\"y\":$y}" 200 >/dev/null; $C pick_up_items '{"radius":10}' 60 >/dev/null; $C use_item '{"item":"Life Crystal"}' 20 | grep -o '"status":"[a-z]*"' | sed 's/^/  crystal: /'; fi
  l=$(echo "$s" | grep -o '"life":[0-9]*' | head -1 | cut -d: -f2); [ "${l:-0}" -lt 60 ] && { echo "low life: stop"; exit 1; }
done
