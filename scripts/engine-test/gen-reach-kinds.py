# Generates scenarios/145-reach-*.json (docs/FAST-DEV.md). Usage: python3 scripts/engine-test/gen-reach-kinds.py scripts/engine-test/scenarios
import json, sys
out = sys.argv[1]
KINDS = [("wall-creeper", "Wall Creeper"), ("black-recluse", "Black Recluse"), ("blood-crawler", "Blood Crawler"),
         ("cave-bat", "Cave Bat"), ("blue-slime", "Blue Slime"), ("zombie", "Zombie")]
WHY = ("user report (again, after the first reachability fix): 'the bot still sometimes thinks it's being attacked even though "
       "the enemy can't reach him because of, for example, a wall' (real: auto-defend vs Wall Creeper, paused move_to, in a cavern): "
       "wall spiders climb background walls only, unseen rock is not open, the search never gives up into 'reachable'")

def scene(layout):
    t = [{"x1": -40, "y1": -30, "x2": 40, "y2": 20, "clear": True},
         {"x1": -32, "y1": -18, "x2": 32, "y2": 12, "tile": "Stone"},
         {"x1": -32, "y1": -18, "x2": 32, "y2": 12, "wall": "Stone"},
         # the player's room: columns 4-16, rows -5..0, floor row 1
         {"x1": 4, "y1": -5, "x2": 16, "y2": 0, "clear": True},
         {"x1": 4, "y1": -5, "x2": 16, "y2": 0, "wall": "Stone"},
         {"x1": 6, "y1": -3, "tile": "Torches"}, {"x1": 14, "y1": -3, "tile": "Torches"}]
    if layout in ("thick", "open"):
        # the hostile's pocket: columns -16..-4, rows -6..0; rock 7 thick between (columns -3..3)
        t += [{"x1": -16, "y1": -6, "x2": -4, "y2": 0, "clear": True}, {"x1": -16, "y1": -6, "x2": -4, "y2": 0, "wall": "Stone"},
              {"x1": -14, "y1": -4, "tile": "Torches"}, {"x1": -6, "y1": -4, "tile": "Torches"}]
        if layout == "open":
            t += [{"x1": -3, "y1": -2, "x2": 3, "y2": 0, "clear": True}, {"x1": -3, "y1": -2, "x2": 3, "y2": 0, "wall": "Stone"}]
    elif layout == "thin":
        # the pocket right next to the room, a 1-thick stone wall (column 3) between
        t += [{"x1": -9, "y1": -6, "x2": 2, "y2": 0, "clear": True}, {"x1": -9, "y1": -6, "x2": 2, "y2": 0, "wall": "Stone"},
              {"x1": -7, "y1": -4, "tile": "Torches"}, {"x1": 0, "y1": -4, "tile": "Torches"}]
    elif layout == "under":
        # a closed cave under the room's 2-thick floor (rows 3..8)
        t += [{"x1": -6, "y1": 3, "x2": 26, "y2": 8, "clear": True}, {"x1": -6, "y1": 3, "x2": 26, "y2": 8, "wall": "Stone"},
              {"x1": 0, "y1": 6, "tile": "Torches"}, {"x1": 10, "y1": 6, "tile": "Torches"}, {"x1": 20, "y1": 6, "tile": "Torches"}]
    return t

def spawns(layout, npc):
    if layout in ("thick", "open"): pos = [(-12, 0), (-8, 0)]
    elif layout == "thin": pos = [(-5, 0), (-1, 0)]
    else: pos = [(4, 8), (14, 8)]
    return [{"npc": npc, "x": x, "y": y} for x, y in pos]

def scenario(kind, npc, layout, action):
    control = layout == "open"
    steps = [{"method": "set_reflexes", "params": {"auto_defend": True, "weapon": "Light's Bane", "trash_when_full": [],
              "auto_pickup": {"enabled": False}}, "wait": False}]
    if action == "wait" and control:
        steps.append({"await": "time", "timeout_s": 15})
    elif action == "wait":
        steps.append({"method": "wait", "params": {"seconds": 15}, "timeout_s": 25})
    else:
        steps += [{"method": "wait", "params": {"seconds": 3}, "timeout_s": 10},
                  {"method": "move_to", "params": {"x": 14, "y": 0, "allow_dig": False, "allow_build": False}, "timeout_s": 20},
                  {"method": "move_to", "params": {"x": 6, "y": 0, "allow_dig": False, "allow_build": False}, "timeout_s": 20},
                  {"method": "move_to", "params": {"x": 14, "y": 0, "allow_dig": False, "allow_build": False}, "timeout_s": 20}]
    s = {"name": f"reach kinds: {npc} {'with an opening (control: must engage)' if control else {'thick': 'in a pocket behind 7 tiles of unlit rock', 'thin': 'behind a 1-thick stone wall', 'under': 'in a closed cave under the floor'}[layout]}, {action}",
         "why": WHY, "anchor": {"dx": 2900},
         "setup": {"place_tiles": scene(layout), "clear_hostiles": True, "clear_items": True, "no_spawns": True, "forget_map": True,
                   "x": 10, "y": 0, "clear_inventory": True, "items": [{"name": "Light's Bane"}, {"name": "Torch", "count": 50}],
                   "wear": ["Ancient Gold Helmet", "Ancient Shadow Scalemail", "Ancient Shadow Greaves"],
                   "life": 300, "life_max": 300, "clear_buffs": True, "time": "21:00", "god": control, "spawn": spawns(layout, npc)},
         "settle_s": 1, "report": True, "steps": steps}
    if control:
        s["expect"] = {"metrics": {"auto-defend.ticks": ">=30"}}
    else:
        s["expect"] = {"alive": True, "recent_excludes": ["auto-defend vs", "paused"], "metrics": {"auto-defend.ticks": "<=0"}}
    return s

names = []
for kind, npc in KINDS:
    for layout, action in [("thick", "wait"), ("thick", "move"), ("thin", "wait"), ("under", "wait"), ("under", "move"), ("open", "wait")]:
        f = f"145-reach-{kind}-{layout}-{action}.json"
        json.dump(scenario(kind, npc, layout, action), open(f"{out}/{f}", "w"), indent=1)
        names.append(f)
# a worm under the floor digs through: must engage
w = scenario("giant-worm", "Giant Worm", "under", "wait")
w["name"] = "reach kinds: Giant Worm in the closed cave under the floor (digs through tiles: control, must engage), wait"
w["expect"] = {"metrics": {"auto-defend.ticks": ">=30"}}
json.dump(w, open(f"{out}/145-reach-giant-worm-under-control.json", "w"), indent=1)
print(len(names) + 1)

import os
if os.path.exists(f"{out}/145-reach-giant-worm-under-control.json"): os.remove(f"{out}/145-reach-giant-worm-under-control.json")

def chasm_scene(walls_everywhere):
    t = [{"x1": -40, "y1": -30, "x2": 40, "y2": 20, "clear": True},
         {"x1": -34, "y1": -20, "x2": 34, "y2": 14, "tile": "Stone"},
         {"x1": -30, "y1": -16, "x2": 30, "y2": 0, "clear": True},
         {"x1": 0, "y1": 1, "x2": 8, "y2": 12, "clear": True},
         {"x1": -30, "y1": -16, "x2": -1, "y2": 0, "wall": "Stone"},
         {"x1": -12, "y1": 0, "tile": "Torches"}, {"x1": -4, "y1": 0, "tile": "Torches"},
         {"x1": 14, "y1": 0, "tile": "Torches"}, {"x1": 24, "y1": 0, "tile": "Torches"}]
    if walls_everywhere:
        t.append({"x1": 0, "y1": -16, "x2": 30, "y2": 12, "wall": "Stone"})
    return t

def chasm(kind, npc, control):
    s = {"name": f"reach kinds: {npc} on the far side of a 9-wide chasm, LOS to the player, Musket"
                 + (" - background walls over the chasm too (control: crawls across, must engage)" if control else " - background walls only on its side (wall spiders can't cross wall-less air; the dark chasm is no bridge): no engagement"),
         "why": WHY, "anchor": {"dx": 3000},
         "setup": {"place_tiles": chasm_scene(control), "clear_hostiles": True, "clear_items": True, "no_spawns": True, "forget_map": True,
                   "x": 16, "y": 0, "clear_inventory": True, "items": [{"name": "Musket"}, {"name": "Musket Ball", "count": 500}, {"name": "Torch", "count": 50}],
                   "wear": ["Ancient Gold Helmet", "Ancient Shadow Scalemail", "Ancient Shadow Greaves"],
                   "life": 300, "life_max": 300, "clear_buffs": True, "time": "21:00", "god": control,
                   "spawn": [{"npc": npc, "x": -8, "y": 0}, {"npc": npc, "x": -14, "y": 0}]},
         "settle_s": 1, "report": True,
         "steps": [{"method": "set_reflexes", "params": {"auto_defend": True, "weapon": "Musket", "ammo": "Musket Ball", "trash_when_full": [],
                    "auto_pickup": {"enabled": False}}, "wait": False},
                   ] + ([{"await": "time", "timeout_s": 20}] if control else [
                   {"method": "wait", "params": {"seconds": 4}, "timeout_s": 10},
                   {"method": "move_to", "params": {"x": 26, "y": 0, "allow_dig": False, "allow_build": False}, "timeout_s": 20},
                   {"method": "move_to", "params": {"x": 12, "y": 0, "allow_dig": False, "allow_build": False}, "timeout_s": 20},
                   {"method": "wait", "params": {"seconds": 10}, "timeout_s": 20}])}
    s["expect"] = {"metrics": {"auto-defend.ticks": ">=30"}} if control else \
        {"alive": True, "recent_excludes": ["auto-defend vs", "paused"], "metrics": {"auto-defend.ticks": "<=0"}}
    return s

for kind, npc in [("wall-creeper", "Wall Creeper"), ("black-recluse", "Black Recluse"), ("blood-crawler", "Blood Crawler"), ("zombie", "Zombie")]:
    json.dump(chasm(kind, npc, False), open(f"{out}/145-reach-{kind}-chasm-nowall.json", "w"), indent=1)
for kind, npc in [("wall-creeper", "Wall Creeper"), ("black-recluse", "Black Recluse")]:
    json.dump(chasm(kind, npc, True), open(f"{out}/145-reach-{kind}-chasm-walls-control.json", "w"), indent=1)
