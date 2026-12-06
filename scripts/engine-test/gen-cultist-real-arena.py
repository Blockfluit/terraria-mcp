#!/usr/bin/env python3
"""Writes 745-cultist-real-arena-lantern-pillar.json: the Lunatic Cultist on instance 0's real fight row (fair map crop
x855-960 y375-410, 2026-12-07), rebuilt in the sky. x 0 = real x888 (the 1-wide mud pillar the player put up to hang
the Heart Lantern), y 0 = real row y394 (a platform row over open air). The pillar stands ON the row inside the real
attack arena x870-950: all 3 real deaths had their Lightning Orb Arc hits at x889-890, the player stuck against it.
The ritual is set on a ground floor west of and 11 rows below the row (real: inside the Dungeon hall); the player kills
the devotees there, then flies to the row (real move_to (905,392)) and fights. Kit = the real one at those tries:
Beetle armour, Warding accessories (Guarding wings), Hallowed Repeater + Unholy, 500 life, Ironskin/Regen/Archery.
Usage: python3 scripts/engine-test/gen-cultist-real-arena.py [scenarios-dir]   (CULTIST_REPEAT=5, CULTIST_ONLY=A,B)"""
import json, os, sys

out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(__file__), "scenarios")
RIT_X, FLOOR_Y = -60, 11

TERRAIN = [
    {"x1": -130, "y1": -60, "x2": 100, "y2": 46, "clear": True},
    {"x1": -33, "y1": 0, "x2": 80, "y2": 0, "tile": "Platforms"},          # the row (real x855-968)
    {"x1": -25, "y1": 0, "x2": -25, "y2": 0, "clear": True},               # 1-tile gap (real x863)
    {"x1": -29, "y1": 0, "x2": -28, "y2": 0, "tile": "Mud"},
    {"x1": 0, "y1": -5, "x2": 0, "y2": -1, "tile": "Mud"},                 # the pillar (real x888 y389-393)
    {"x1": 1, "y1": -5, "x2": 1, "y2": -5, "tile": "Mud"},                 # its cap the lantern hangs from
    {"x1": 1, "y1": -4, "x2": 1, "y2": -4, "tile": "HangingLanterns", "style": 9},  # Heart Lantern (889,390)
    {"x1": 5, "y1": -1, "x2": 5, "y2": -1, "tile": "Campfire"},            # Campfire (893,393)
    {"x1": -130, "y1": FLOOR_Y, "x2": -17, "y2": FLOOR_Y + 5, "tile": "Stone"},  # the Dungeon side, 11 under the row
    {"x1": -16, "y1": 40, "x2": 100, "y2": 44, "tile": "Stone"},  # under the row: seen air 16+ rows down, then ground
]

WEAR = ["Beetle Helmet", "Beetle Shell", "Beetle Leggings", "Harpy Wings@Guarding", "Hermes Boots@Warding",
        "Cloud in a Bottle@Warding", "Cross Necklace@Warding", "Band of Regeneration@Warding"]
CHLORO = ["Chlorophyte Helmet", "Chlorophyte Plate Mail", "Chlorophyte Greaves"] + WEAR[3:]
ITEMS = [{"name": "Hallowed Repeater"}, {"name": "Unholy Arrow", "count": 1500},
         {"name": "Greater Healing Potion", "count": 9}, {"name": "Healing Potion", "count": 100},
         {"name": "Ironskin Potion", "count": 2}, {"name": "Regeneration Potion", "count": 2},
         {"name": "Archery Potion", "count": 2}, {"name": "Magic Mirror"}]
DRINK = ["Ironskin Potion", "Regeneration Potion", "Archery Potion"]
REAL = {"auto_defend": True, "quick_heal_threshold": 0.6, "emergency_item": "Magic Mirror", "emergency_below": 0.3}
FIGHT = REAL | {"emergency_item": ""}
ARENA_REAL, ARENA_EAST = {"x1": -18, "x2": 62}, {"x1": 5, "x2": 72}   # real x870-950 (deaths) / x893-960 (the win)


def steps(arena):
    return [{"method": "set_reflexes", "params": REAL}, {"method": "wait", "params": {"seconds": 20}, "timeout_s": 30},
            {"method": "set_reflexes", "params": {"auto_defend": False}}] + \
           [{"method": "use_item", "params": {"item": d}, "timeout_s": 5} for d in DRINK] + [
            {"method": "move_to", "params": {"x": RIT_X + 25, "y": FLOOR_Y - 1}, "timeout_s": 40, "may_fail": True,
             "print_reply": True},
            {"method": "attack", "params": {"target": "all", "radius": 40, "weapon": "Hallowed Repeater",
                                            "ammo": "Unholy Arrow", "retreat_below": 0}, "run_s": 60,
             "stop_when_done": True, "may_fail": True, "print_reply": True},
            {"method": "move_to", "params": {"x": 17, "y": -1}, "timeout_s": 20, "may_fail": True},
            {"method": "set_reflexes", "params": FIGHT},
            {"method": "wait", "params": {"seconds": 6}, "timeout_s": 9},  # it rises 77 tiles off, as the real one did
            {"method": "attack", "params": {"target": "boss", "weapon": "Hallowed Repeater", "ammo": "Unholy Arrow",
                                            "strategy": "auto", "heal_below": 0.6, "retreat_below": 0, "arena": arena},
             "run_s": 420, "stop_when_done": True}]


VARIANTS = [
    ("P", "(P) real arena x870-950 across the lantern pillar, Beetle", steps(ARENA_REAL), None),
    ("E", "(E) arena east of the pillar x893-960 (the real win), Beetle", steps(ARENA_EAST), None),
    ("C", "(C) P in Chlorophyte armour", steps(ARENA_REAL), {"wear": CHLORO}),
]
only = os.environ.get("CULTIST_ONLY")
if only:
    VARIANTS = [v for v in VARIANTS if v[0] in only.split(",")]

scenario = {
    "name": "Lunatic Cultist on the real row with the Heart Lantern pillar inside the arena, real kit",
    "why": "instance 0, 2026-12-07: 3 deaths with the Lightning Orb Arc hits at x889-890, the kite stuck at the mud "
           "pillar x888 the Heart Lantern hangs from (arena x870-950 spanned it); arena x893-960 won. Generated by "
           "scripts/engine-test/gen-cultist-real-arena.py; results: docs/bosses/lunatic-cultist.md.",
    "anchor": {"dx": -1500, "below_surface": -280},
    "terrain": TERRAIN,
    "report": True,
    "setup": {"clear_hostiles": True, "clear_items": True,
              "despawn": ["CultistTablet", "CultistDevote", "CultistBoss", "CultistArcherBlue", "CultistBossClone"],
              "x": 45, "y": -1, "clear_inventory": True, "life_max": 500, "life": 500, "mana_max": 60, "mana": 60,
              "hook": "Dual Hook", "clear_buffs": True, "time": "8:30", "hardmode": True,
              "downed": {"skeletron": True, "golem": True, "plantera": True, "cultist": False},
              "god": False, "no_spawns": False, "lunar_event": False, "screen": {"width": 1363, "height": 1360},
              "wear": WEAR, "items": ITEMS, "cultist_ritual": {"x": RIT_X, "y": FLOOR_Y - 1},
              "reveal_map": {"x1": -131, "y1": -61, "x2": 101, "y2": 47}},
    "settle_s": 0.5,
    "steps": VARIANTS[0][2],
    "expect": {"alive": True},
    "bench_items": ["Unholy Arrow", "Greater Healing Potion", "Healing Potion"],
    "benchmark": {"repeat": int(os.environ.get("CULTIST_REPEAT", "5")),
                  "variants": [{"label": l, "steps": s} | ({"setup": u} if u else {}) for _, l, s, u in VARIANTS]},
}
with open(os.path.join(out, "745-cultist-real-arena-lantern-pillar.json"), "w") as f:
    json.dump(scenario, f, indent=1)
    f.write("\n")
print(f"wrote 745-cultist-real-arena-lantern-pillar.json ({len(VARIANTS)} variants)")
