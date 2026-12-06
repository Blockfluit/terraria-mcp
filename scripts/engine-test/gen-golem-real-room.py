#!/usr/bin/env python3
"""Writes 218-golem-real-room.json: Golem end to end in a copy of the real altar room as seen fairly in instance 0
(x6406-6480 -> columns 0..74, floor row y1168 -> row 0, ceiling ~y1122, altar x6441 on the floor, a Cactus Platform
row at y1140 = 28 up across the room, a ladder of 4-wide platforms x6406-6409 every 4 rows at the west wall, pressure
plates at (6414,1165) (on a 2-tile brick step: it is 2 rows above the floor), (6425,1167), (6430,1167) and a plate pit
x6432-6440 y1168-1170 beside the altar, all wired to a dart trap in the west wall so a stepped plate shows as a dart
hit; Wooden Spike clumps on the floor x6456-6480), temple corridors so Lihzahrds / Flying Snakes spawn naturally,
and the real 2026-12-03 kit: 500 life, Chlorophyte ranged set, Harpy Wings, Hermes Boots, Cloud in a Bottle, Cross
Necklace, Band of Regeneration, Dual Hook, Hallowed Repeater + Wooden / Unholy Arrows, 12 Greater + 100 Healing
Potions; the buffs are drunk with use_item (Ironskin, Regeneration, Swiftness, Archery) as the player will.
The steps are the exact call sequence for the player (x + 6406, y + 1168).
Results: docs/bosses/golem.md 'Real room, real kit (2026-12-03)'.
Usage: python3 scripts/engine-test/gen-golem-real-room.py [scenarios-dir]"""
import json, os, sys

out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(__file__), "scenarios")
W, H = 75, 45          # columns 0..74 (x6406-6480), air rows -45..-1 (y1123-1167), brick floor row 0 (y1168)
ALTAR_X = 36           # x6442 (6441 fails: the tile is placed by its middle column, and 6440 is the plate pit)
ROW = 28               # y1140
PLATES = [(8, -3), (19, -1), (24, -1)] + [(x, 2) for x in range(26, 35)]

TERRAIN = [
    {"x1": -110, "y1": -110, "x2": W + 110, "y2": 55, "clear": True},
    {"x1": -110, "y1": -110, "x2": W + 110, "y2": 55, "tile": "LihzahrdBrick"},
    {"x1": -110, "y1": -110, "x2": W + 110, "y2": 55, "wall": "LihzahrdBrickUnsafe"},
    {"x1": 0, "y1": -H, "x2": W - 1, "y2": -1, "clear": True},
    {"x1": 26, "y1": 0, "x2": 34, "y2": 2, "clear": True},                      # the plate pit
    {"x1": -100, "y1": -24, "x2": -1, "y2": -19, "clear": True},                # side corridors (temple spawns)
    {"x1": W, "y1": -24, "x2": W + 100, "y2": -19, "clear": True},
    {"x1": 0, "y1": -H, "x2": W - 1, "y2": 2, "wall": "LihzahrdBrickUnsafe"},
    {"x1": -100, "y1": -24, "x2": -1, "y2": -19, "wall": "LihzahrdBrickUnsafe"},
    {"x1": W, "y1": -24, "x2": W + 100, "y2": -19, "wall": "LihzahrdBrickUnsafe"},
    {"x1": 8, "y1": -2, "x2": 8, "y2": -1, "tile": "LihzahrdBrick"},            # the step under plate (6414,1165)
    {"x1": ALTAR_X, "y1": -1, "tile": "LihzahrdAltar"},
] + [{"x1": x, "y1": y, "tile": "PressurePlates", "style": 6, "wire": True} for x, y in PLATES] \
  + [{"x1": x, "y1": min(y + 1, 1), "x2": x, "y2": 1, "wire": True} for x, y in PLATES if y < 1] \
  + [{"x1": -1, "y1": 1, "x2": 34, "y2": 1, "wire": True},
     {"x1": -1, "y1": -2, "x2": -1, "y2": 1, "wire": True},
     {"x1": -1, "y1": -2, "tile": "Traps", "style": 0, "dir": "right", "wire": True}] \
  + [{"x1": a, "y1": -1, "x2": b, "y2": -1, "tile": "WoodenSpikes"} for a, b in ((50, 53), (58, 61), (66, 69), (72, 74))] \
  + [{"x1": 1, "y1": -ROW, "x2": W - 2, "y2": -ROW, "tile": "Platforms"}] \
  + [{"x1": 0, "y1": -y, "x2": 3, "y2": -y, "tile": "Platforms"} for y in range(4, ROW, 4)] \
  + [{"x1": x, "y1": -H, "tile": "Torches"} for x in range(2, W - 1, 6)] \
  + [{"x1": x, "y1": -24, "tile": "Torches"} for x in range(-98, 0, 8)] \
  + [{"x1": x, "y1": -24, "tile": "Torches"} for x in range(W + 2, W + 100, 8)]

WEAR = ["Chlorophyte Helmet", "Chlorophyte Plate Mail", "Chlorophyte Greaves", "Harpy Wings", "Hermes Boots",
        "Cloud in a Bottle", "Cross Necklace", "Band of Regeneration"]
ITEMS = [{"name": "Hallowed Repeater"}, {"name": "Wooden Arrow", "count": 3100}, {"name": "Unholy Arrow", "count": 1500},
         {"name": "Greater Healing Potion", "count": 12}, {"name": "Healing Potion", "count": 100},
         {"name": "Ironskin Potion", "count": 2}, {"name": "Regeneration Potion", "count": 2},
         {"name": "Swiftness Potion", "count": 2}, {"name": "Archery Potion", "count": 2},
         {"name": "Lihzahrd Power Cell", "count": 1}, {"name": "Magic Mirror"}, {"name": "Pickaxe Axe"}]
DRINK = ["Ironskin Potion", "Regeneration Potion", "Swiftness Potion", "Archery Potion"]


def steps(arrow="Unholy Arrow", strategy="auto", climb=(1, -ROW - 1), via=None, reflexes=None, settle=0, **extra):
    a = {"target": "boss", "weapon": "Hallowed Repeater", "ammo": arrow, "strategy": strategy,
         "target_part": "hands_first", "keep_distance": 28, "heal_below": 0.6, "retreat_below": 0,
         "arena": {"x1": 14, "x2": W - 3}} | extra
    walk = ([{"method": "move_to", "params": {"x": via[0], "y": via[1]}, "timeout_s": 15, "may_fail": True}] if via else []) \
        + [{"method": "move_to", "params": {"x": climb[0], "y": climb[1]}, "timeout_s": 25, "may_fail": True}]
    pre = [{"method": "set_reflexes", "params": reflexes}] if reflexes else []
    wait = [{"await": "time", "timeout_s": settle}] if settle else []
    return pre + [{"method": "use_item", "params": {"item": d}, "timeout_s": 5} for d in DRINK] + [
        {"method": "collect", "params": {"x": ALTAR_X, "y": -1, "allow_boss_summon": True}, "timeout_s": 20,
         "stop_unless_succeeded": True},
        {"await": "boss_visible", "timeout_s": 20}] + wait + [
        {"method": "set_reflexes", "params": {"auto_defend": False}}] + walk + [
        {"method": "set_reflexes", "params": {"auto_defend": True}},
        {"method": "attack", "params": a, "run_s": 600, "stop_when_done": True}]


def plan_steps():
    """R2 as one run_plan (no thinking pause on the floor between the summon and the climb)."""
    s = steps(climb=(48, -ROW - 1), reflexes=FIGHT, arena={"x1": 22, "x2": W - 3})
    pre, rest = s[:5], s[5:]                       # set_reflexes + 4 drinks | collect ... attack
    plan = [{"method": st["method"], "params": st["params"]} for st in rest if "method" in st]
    plan.insert(1, {"method": "wait", "params": {"seconds": 2}})
    return pre + [{"method": "run_plan", "params": {"steps": plan}, "run_s": 600, "stop_when_done": True}]


def reset_plan_steps():
    """R5 + twice the on-row reset (attack ends when Golem stands on the row: floor, 2 s, back up, attack again)."""
    s = plan_steps()
    plan = s[-1]["params"]["steps"]
    attack = plan[-1] | {"on_fail": "skip"}
    reset = [{"method": "set_reflexes", "params": {"auto_defend": False}}, {"method": "move_to", "params": {"x": 44, "y": -1}},
             {"method": "wait", "params": {"seconds": 2}}, {"method": "move_to", "params": {"x": 48, "y": -ROW - 1}},
             {"method": "set_reflexes", "params": {"auto_defend": True}}]
    s[-1]["params"]["steps"] = plan[:-1] + [attack] + reset + [attack] + reset + [plan[-1]]
    return s


REAL = {"auto_defend": True, "quick_heal_threshold": 0.6, "emergency_item": "Magic Mirror", "emergency_below": 0.3}
FIGHT = REAL | {"emergency_item": ""}
VARIANTS = [
    ("(A) Unholy, auto hands_first, keep 28, straight move_to the ladder top", steps()),
    ("(B) Wooden, auto hands_first, keep 28", steps("Wooden Arrow")),
    ("(C) Unholy, walk the floor to the ladder foot (x6410) first, then move_to the ladder top", steps(via=(4, -1))),
    # Golem's body reached the row in phase 2 when the fight was cornered at x1 = 14 (it hops the ladder's platforms).
    ("(D) as C, arena x1 = 22 (x6428), farther from the ladder", steps(via=(4, -1), arena={"x1": 22, "x2": W - 3})),
    # 2026-12-03 instance 0 lost the floor window (~260 life, Golem landed on the bot) and Mirrored out at 139 life:
    # the real reflexes (Magic Mirror at 0.3 + the "2 biggest hits" rule) and openings that leave the floor at once.
    ("(R0) D with the real reflexes (quick heal 0.6, Magic Mirror at 0.3)", steps(via=(4, -1), reflexes=REAL,
                                                                                  arena={"x1": 22, "x2": W - 3})),
    ("(R1) fly straight up east of the altar onto the row (x6454), emergency item cleared", steps(
        climb=(48, -ROW - 1), reflexes=FIGHT, arena={"x1": 22, "x2": W - 3})),
    ("(R2) R1 with Golem left 2 s to land first", steps(climb=(48, -ROW - 1), reflexes=FIGHT, settle=2,
                                                       arena={"x1": 22, "x2": W - 3})),
    ("(R4) R2 with the Magic Mirror at 0.3 kept", steps(climb=(48, -ROW - 1), reflexes=REAL, settle=2,
                                                       arena={"x1": 22, "x2": W - 3})),
    ("(R5) R2 sent as the player will: one run_plan from the summon to the attack", plan_steps()),
    # 2026-12-06 instance 0 lost 3 of 4 with Golem up on the row (body hits); attack now ends then (GolemRules.OnRowTicks).
    ("(R6) R5 + the on-row reset twice (floor, 2 s, back up, attack again)", reset_plan_steps()),
    ("(R3) R1 with the Magic Mirror at 0.3 kept", steps(climb=(48, -ROW - 1), reflexes=REAL, arena={"x1": 22, "x2": W - 3})),
]

scenario = {
    "name": "Golem end to end in a copy of the real 75x45 altar room, real kit, natural spawns",
    "why": "Real-room Golem plan (generated by scripts/engine-test/gen-golem-real-room.py); results: docs/bosses/golem.md "
           "'Real room, real kit (2026-12-03)'.",
    "anchor": {"dx": -1500, "below_surface": 300},
    "terrain": TERRAIN,
    "report": True,
    "setup": {"clear_hostiles": True, "clear_items": True, "x": ALTAR_X + 5, "y": -1, "clear_inventory": True,
              "life_max": 500, "life": 500, "mana_max": 60, "mana": 60, "hook": "Dual Hook", "clear_buffs": True,
              "time": "noon", "hardmode": True, "downed_plantera": True, "god": False, "no_spawns": False,
              "screen": {"width": 1363, "height": 1360}, "wear": WEAR, "items": ITEMS,
              "reveal_map": {"x1": -111, "y1": -111, "x2": W + 111, "y2": 56}},
    "settle_s": 0.5,
    "steps": VARIANTS[0][1],
    "expect": {"alive": True},
    "bench_items": ["Wooden Arrow", "Unholy Arrow", "Greater Healing Potion", "Healing Potion"],
    "benchmark": {"repeat": int(os.environ.get("GOLEM_REPEAT", "5")),
                  "variants": [{"label": l, "steps": s} for l, s in VARIANTS]},
}
with open(os.path.join(out, "218-golem-real-room.json"), "w") as f:
    json.dump(scenario, f, indent=1)
    f.write("\n")
print("wrote 218-golem-real-room.json")
