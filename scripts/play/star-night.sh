#!/usr/bin/env bash
# Collect Fallen Stars on the surface at night (fair: only stars on screen; they fall visibly). Stops at dawn.
J="$(cd "$(dirname "$0")" && pwd)"; C="node $J/call.mjs"
. "$J/guard.sh"
STUCK_LEGS=${STUCK_LEGS:-1000}
stars() { $C get_inventory '{}' | head -1 | grep -o '"name":"Fallen Star","stack":[0-9]*' | grep -o '[0-9]*$' | head -1; }
HOME_X=${HOME_X:-5784}; HOME_Y=${HOME_Y:-607}
for i in $(seq 1 ${LEGS:-80}); do
  guard
  $C get_state '{}' | head -1 | grep -q '"timeOfDay":"day' && { echo "dawn: stop"; break; }
  xy=$($C find '{"category":"item","name":"Fallen Star","radius":90}' | head -1 | grep -o '"x":[0-9]*,"y":[0-9]*' | head -1)
  if [ -n "$xy" ]; then
    x=$(echo "$xy" | grep -o '"x":[0-9]*' | cut -d: -f2); y=$(echo "$xy" | grep -o '"y":[0-9]*' | cut -d: -f2)
    $C move_to "{\"x\":$x,\"y\":$y,\"tolerance\":1}" 120 >/dev/null; $C pick_up_items '{"radius":6}' 30 >/dev/null
    echo "star at $x,$y -> stars $(stars)"
  else
    $C move_to "{\"x\":$HOME_X,\"y\":$HOME_Y,\"tolerance\":4}" 60 >/dev/null; $C wait '{"seconds":15}' 30 >/dev/null
  fi
done
echo "stars $(stars)"
