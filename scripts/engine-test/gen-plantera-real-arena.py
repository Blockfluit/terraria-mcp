#!/usr/bin/env python3
"""Writes 206-plantera-real-arena.json: Plantera on the shape the real player dug (instance 0, 2026-12): a 106x22 room
(stone floor, no platform rows, jungle around), its bulb ~170 tiles east and 23 rows lower, reached by a 3-tall tunnel
from the room's east end, a 13-wide shaft down and a tunnel east (simplified: no lake, no side caves). Real kit: 420
life, Titanium set, Harpy Wings, Hallowed Repeater + Cursed Arrows, Regeneration/Ironskin/Archery. Coordinates are
relative to the room's floor-left corner (real x5745, floor row y992). Results: docs/bosses/plantera.md.
Usage: python3 scripts/engine-test/gen-plantera-real-arena.py [scenarios-dir]"""
import json, os, sys

out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(__file__), "scenarios")
RW, RH = 106, 22            # room x 0..105, air rows -22..-1, stone floor row 0
TUN = (-17, -15)            # 3-tall tunnel east from the room (real y975-977)
SH_X = (148, 160)           # the shaft (real corridor x5893-5905)
LOW = (20, 24)              # bottom tunnel rows, jungle grass floor at 25
BULB = (274, 24)            # real (6019,1015) is its top-left: placed by its bottom row (vanilla), rows 23-24
END = 284


def box(x1, y1, x2, y2, **k):
    return dict({"x1": x1, "y1": y1, "x2": x2, "y2": y2}, **k)


TERRAIN = [
    box(-40, -45, END + 20, 45, tile="Mud"), box(-40, -45, END + 20, 45, wall="JungleUnsafe"),
    # room: jungle grass lining (the biome counts grass, not mud), stone floor, grass under it
    box(-1, -23, RW, 1, tile="JungleGrass"),
    box(0, -RH, RW - 1, -1, clear=True), box(0, 0, RW - 1, 0, tile="Stone"),
    # tunnel east, shaft down, tunnel to the bulb (grass floors and ceilings)
    box(RW, TUN[0] - 1, SH_X[0], TUN[1] + 1, tile="JungleGrass"), box(RW - 1, TUN[0], SH_X[0], TUN[1], clear=True),
    box(SH_X[0] - 1, TUN[0] - 1, SH_X[1] + 1, LOW[1] + 1, tile="JungleGrass"),
    box(SH_X[0], TUN[0], SH_X[1], LOW[1], clear=True),
    box(SH_X[1], LOW[0] - 1, END + 1, LOW[1] + 1, tile="JungleGrass"), box(SH_X[1], LOW[0], END, LOW[1], clear=True),
    # clearing takes the walls too: jungle walls back behind every dug space (torches hang on them)
    box(0, -RH, RW - 1, -1, wall="JungleUnsafe"), box(RW - 1, TUN[0], SH_X[0], TUN[1], wall="JungleUnsafe"),
    box(SH_X[0], TUN[0], SH_X[1], LOW[1], wall="JungleUnsafe"), box(SH_X[1], LOW[0], END, LOW[1], wall="JungleUnsafe"),
    box(BULB[0], BULB[1], BULB[0], BULB[1], tile="PlanteraBulb"),
] + [box(x, -1 if (x // 6) % 2 == 0 else -RH, x, -1 if (x // 6) % 2 == 0 else -RH, tile="Torches") for x in range(2, RW, 6)] \
  + [box(x, TUN[1], x, TUN[1], tile="Torches") for x in range(RW + 2, SH_X[0], 6)] \
  + [box(SH_X[0], y, SH_X[0], y, tile="Torches") for y in range(TUN[0] + 2, LOW[1], 5)] \
  + [box(x, LOW[1], x, LOW[1], tile="Torches") for x in range(SH_X[1] + 2, END, 6) if abs(x - BULB[0]) > 2]

ACC = ["Harpy Wings", "Hermes Boots", "Cloud in a Bottle", "Star Cloak", "Cross Necklace"]
ACC_BAND = ["Harpy Wings", "Hermes Boots", "Cloud in a Bottle", "Band of Regeneration", "Cross Necklace"]
BUFFS = [{"name": "Regeneration", "seconds": 480}, {"name": "Archery", "seconds": 240}, {"name": "Ironskin", "seconds": 480}]
ITEMS = [{"name": "Hallowed Repeater"}, {"name": "Cursed Arrow", "count": 750}, {"name": "Unholy Arrow", "count": 999},
         {"name": "Greater Healing Potion", "count": 22}, {"name": "Healing Potion", "count": 56}, {"name": "Pickaxe Axe"}]
ROOM_MID = (RW // 2, -1)


def attack(x1, x2, run_s=420):
    return {"method": "attack", "params": {"target": "boss", "weapon": "Hallowed Repeater", "ammo": "Cursed Arrow",
                                           "strategy": "kite", "keep_distance": 28, "heal_below": 0.6, "retreat_below": 0,
                                           "arena": {"x1": x1, "x2": x2}}, "run_s": run_s, "stop_when_done": True}


IN_ROOM = [{"await": "boss_visible", "timeout_s": 40}, attack(2, RW - 3)]
BREAK = {"method": "collect", "params": {"x": BULB[0], "y": BULB[1], "allow_boss_summon": True}, "timeout_s": 40,
         "stop_unless_succeeded": True}
RUN_BACK = [BREAK, {"method": "move_to", "params": {"x": ROOM_MID[0], "y": ROOM_MID[1]}, "timeout_s": 120},
            attack(2, RW - 3)]
AT_BULB = [BREAK, {"await": "boss_visible", "timeout_s": 40}, attack(SH_X[1] + 1, END - 1)]
AT_BULB_START = {"x": BULB[0] - 10, "y": LOW[1]}

# (d): a fresh 160x22 room dug right beside the bulb (the bulb on its floor 6 tiles from the east end), as the older
# end-to-end scenario 76: break it from inside the room, fight there.
NW = 160
NEAR = [box(-40, -45, NW + 40, 30, tile="Mud"), box(-40, -45, NW + 40, 30, wall="JungleUnsafe"),
        box(-1, -23, NW, 1, tile="JungleGrass"), box(0, -RH, NW - 1, -1, clear=True),
        box(0, -RH, NW - 1, -1, wall="JungleUnsafe"), box(NW - 6, -1, NW - 6, -1, tile="PlanteraBulb")] \
    + [box(x, -1 if (x // 6) % 2 == 0 else -RH, x, -1 if (x // 6) % 2 == 0 else -RH, tile="Torches")
       for x in range(2, NW, 6) if abs(x - (NW - 6)) > 2]
NEAR_STEPS = [{"method": "collect", "params": {"x": NW - 6, "y": -1, "allow_boss_summon": True}, "timeout_s": 40,
               "stop_unless_succeeded": True}, {"await": "boss_visible", "timeout_s": 40}, attack(2, NW - 3)]
NEAR_SETUP = {"x": NW - 21, "y": -1, "reveal_map": {"x1": -41, "y1": -46, "x2": NW + 41, "y2": 31}}

VARIANTS = [
    {"label": "(a) room 106 wide, Plantera summoned in it, Cursed Arrows", "setup": {"boss": "Plantera"}, "steps": IN_ROOM},
    {"label": "(a+) same, Band of Regeneration instead of Star Cloak", "setup": {"boss": "Plantera", "wear": [
        "Titanium Helmet", "Titanium Breastplate", "Titanium Leggings"] + ACC_BAND}, "steps": IN_ROOM},
    {"label": "(b) break the bulb 170 east, move_to the room, fight there", "setup": AT_BULB_START, "steps": RUN_BACK},
    {"label": "(c) break the bulb, fight in its 5-tall tunnel", "setup": AT_BULB_START, "steps": AT_BULB},
    {"label": "(d) new 160x22 room dug beside the bulb, break it from inside, fight there", "terrain": NEAR,
     "setup": NEAR_SETUP, "steps": NEAR_STEPS},
    {"label": "(d+) same, Band of Regeneration instead of Star Cloak", "terrain": NEAR, "setup": dict(NEAR_SETUP, wear=[
        "Titanium Helmet", "Titanium Breastplate", "Titanium Leggings"] + ACC_BAND), "steps": NEAR_STEPS},
]

scenario = {
    "name": "Plantera on the real dug shape: 106x22 room, bulb 170 east via tunnels (real kit, Cursed Arrows)",
    "why": "Re-measure of the real-kit Plantera plan on the arena the real player dug (generated by "
           "scripts/engine-test/gen-plantera-real-arena.py); results: docs/bosses/plantera.md.",
    "anchor": {"dx": -1100, "below_surface": 200},
    "terrain": TERRAIN,
    "report": True,
    "setup": {"clear_hostiles": True, "clear_items": True, "x": ROOM_MID[0], "y": ROOM_MID[1], "clear_inventory": True,
              "life_max": 420, "life": 420, "mana_max": 60, "mana": 60, "hook": "Dual Hook", "clear_buffs": True,
              "time": "noon", "hardmode": True, "god": False, "no_spawns": False,
              "screen": {"width": 1363, "height": 1360}, "items": ITEMS, "buffs": BUFFS,
              # the real player dug the room and walked the route: its map shows them
              "reveal_map": {"x1": -41, "y1": -46, "x2": END + 21, "y2": 46},
              "wear": ["Titanium Helmet", "Titanium Breastplate", "Titanium Leggings"] + ACC},
    "settle_s": 0.5,
    "steps": IN_ROOM,
    "expect": {"alive": True},
    "bench_items": ["Cursed Arrow", "Greater Healing Potion", "Healing Potion"],
    "benchmark": {"repeat": 5, "variants": VARIANTS},
}

with open(os.path.join(out, "206-plantera-real-arena.json"), "w") as f:
    json.dump(scenario, f, indent=1)
    f.write("\n")
print("wrote 206-plantera-real-arena.json")
