#!/usr/bin/env bash
# Healing supply run from the town: by day walk east to the desert picking Mushrooms on the way, mine Sand, come back,
# craft Glass + Bottle at the Furnace and Lesser Healing Potions at the placed Bottle. Bounded, guarded.
J="$(cd "$(dirname "$0")" && pwd)"; C="node $J/call.mjs"
. "$J/guard.sh"
FURNACE=${FURNACE:-"4214,548"}; BOTTLE=${BOTTLE:-"4222,548"}; WANT=${WANT:-15}
mush() { $C get_inventory '{}' | head -1 | grep -o '"name":"Mushroom","stack":[0-9]*' | grep -o '[0-9]*$' | head -1; }
sand() { $C get_inventory '{}' | head -1 | grep -o '"name":"Sand Block","stack":[0-9]*' | grep -o '[0-9]*$' | head -1; }
pick_mushrooms() {
  for k in 1 2 3 4 5 6; do
    xy=$($C find '{"category":"plant","name":"Mushroom","radius":40}' | head -1 | grep -o '"name":"Mushroom","x":[0-9]*,"y":[0-9]*' | head -1 | grep -o '"x":[0-9]*,"y":[0-9]*')
    [ -z "$xy" ] && return
    x=$(echo "$xy" | grep -o '"x":[0-9]*' | cut -d: -f2); y=$(echo "$xy" | grep -o '"y":[0-9]*' | cut -d: -f2)
    $C mine "{\"x\":$x,\"y\":$y}" 60 >/dev/null
  done
}
for i in $(seq 1 20); do guard; $C get_state '{}' | head -1 | grep -q '"timeOfDay":"day' && break; $C wait '{"seconds":60}' 80 >/dev/null; done
for leg in $(seq 1 8); do
  guard; pick_mushrooms
  s=$($C get_state '{}' | head -1)
  echo "leg $leg: mushrooms $(mush) $(echo "$s" | grep -o '"x":[0-9]*,"y":[0-9]*\|"biome":"[^"]*"\|"life":[0-9]*' | head -3 | tr '\n' ' ')"
  echo "$s" | grep -q '"biome":"desert"' && break
  $C explore '{"direction":"right","distance":60,"surface":true}' 300 >/dev/null
done
for k in 1 2 3 4; do
  guard; n=$(sand); [ "${n:-0}" -ge 70 ] && break
  xy=$($C find '{"category":"block","name":"Sand Block","radius":30}' | head -1 | grep -o '"x":[0-9]*,"y":[0-9]*' | head -1)
  [ -z "$xy" ] && { $C explore '{"direction":"right","distance":30,"surface":true}' 200 >/dev/null; continue; }
  x=$(echo "$xy" | grep -o '"x":[0-9]*' | cut -d: -f2); y=$(echo "$xy" | grep -o '"y":[0-9]*' | cut -d: -f2)
  $C mine_vein "{\"x\":$x,\"y\":$y,\"max\":40}" 300 | grep DONE | grep -o '"status":"[a-z]*"\|"progress":"[^"]*"' | tr '\n' ' '; echo " sand now $(sand)"
done
guard; $C move_to "{\"x\":${FURNACE%,*},\"y\":${FURNACE#*,},\"tolerance\":2}" 900 | grep DONE | grep -o '"status":"[a-z]*"'
n=$(sand); g=$(( ${n:-0} / 2 )); m=$(mush); m=${m:-0}; b=$(( m * 2 )); [ $b -gt $g ] && b=$g
echo "sand ${n:-0} mushrooms $m -> glass $g, bottles $b"
$C craft "{\"item\":\"Glass\",\"items\":$g}" 60 | head -1 | grep -o '"produced":[0-9]*\|"message":"[^"]*"'
$C craft "{\"item\":\"Bottle\",\"items\":$b}" 60 | head -1 | grep -o '"produced":[0-9]*\|"message":"[^"]*"'
$C move_to "{\"x\":${BOTTLE%,*},\"y\":${BOTTLE#*,},\"tolerance\":2}" 120 >/dev/null
$C craft "{\"item\":\"Lesser Healing Potion\",\"items\":$((b))}" 60 | head -1 | grep -o '"produced":[0-9]*\|"message":"[^"]*"'
$C get_inventory '{}' | head -1 | grep -o '"name":"Lesser Healing Potion","stack":[0-9]*'
