#!/usr/bin/env bash
# Underground Jungle: go down, then explore caves leg by leg until a Bee Hive (Hive blocks / Larva) is in view.
J="$(cd "$(dirname "$0")" && pwd)"; C="node $J/call.mjs"
. "$J/guard.sh"
st() { $C get_state '{}' | head -1; }
s=$(st); echo "start $(echo "$s" | grep -o '"x":[0-9]*,"y":[0-9]*\|"layer":"[^"]*"\|"biome":"[^"]*"' | head -3 | tr '\n' ' ')"
if echo "$s" | grep -q '"layer":"surface"'; then
  r=$($C explore '{"direction":"down","distance":120}' 500 | grep -E "DONE|TIMEOUT" | grep -o '"status":"[a-z]*"\|"stoppedBecause":"[^"]*"' | tr '\n' ' ')
  echo "down: $r $(st | grep -o '"x":[0-9]*,"y":[0-9]*\|"layer":"[^"]*"\|"biome":"[^"]*"\|"life":[0-9]*' | head -4 | tr '\n' ' ')"
fi
for i in $(seq 1 ${LEGS:-15}); do
  guard
  for n in Larva Hive; do
    h=$($C find "{\"category\":\"block\",\"name\":\"$n\",\"radius\":120}" | head -1 | grep -o '"x":[0-9]*,"y":[0-9]*' | head -1)
    [ -n "$h" ] && { echo "FOUND $n at $h"; exit 0; }
  done
  out=$($C explore_caves "{\"radius\":150,\"max_seconds\":${CAVE_S:-120},\"stop_on\":[\"life_crystal\",\"life_fruit\",\"larva\"]${STEER:+,$STEER}}" 260 | grep -E "DONE|TIMEOUT|code")
  s=$(st); echo "leg $i: $(echo "$out" | grep -o '"reason":"[^"]*"' | head -1 | cut -c1-120) $(echo "$s" | grep -o '"x":[0-9]*,"y":[0-9]*\|"layer":"[^"]*"\|"biome":"[^"]*"\|"life":[0-9]*\|"timeOfDay":"[^"]*"' | head -5 | tr '\n' ' ')"
  echo "$out" | grep -q 'found a Life' && { xy=$(echo "$out" | grep -o '"stoppedAt":{[^}]*}' | grep -o '"x":[0-9]*,"y":[0-9]*'); echo "  LIFE item $xy"; x=$(echo "$xy" | grep -o '"x":[0-9]*' | cut -d: -f2); y=$(echo "$xy" | grep -o '"y":[0-9]*' | cut -d: -f2); $C mine "{\"x\":$x,\"y\":$y}" 200 | grep DONE | grep -o '"status":"[a-z]*"' | sed 's/^/  collect: /'; }
  if echo "$out" | grep -q "couldn't get underground"; then
    echo "  moving 30 east on the surface"; $C explore '{"direction":"right","distance":30,"surface":true}' 300 >/dev/null
    $C explore '{"direction":"down","distance":120}' 500 | grep -E "DONE|TIMEOUT" | grep -o '"status":"[a-z]*"\|"stoppedBecause":"[^"]*"' | tr '\n' ' ' | sed 's/^/  down: /'; echo
  fi
  l=$(echo "$s" | grep -o '"life":[0-9]*' | head -1 | cut -d: -f2); [ "${l:-0}" -lt ${LOW:-60} ] && { echo "low life: stop"; exit 1; }
done
