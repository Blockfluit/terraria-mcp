#!/usr/bin/env python3
"""Writes 219-cultist-real-kit.json: the Lunatic Cultist with the real 2026-12 kit at a generic Dungeon-entrance mock
in the sky (a 400-wide grass/dirt ground, a hollow 41x40 Blue Dungeon Brick entrance building east of the ritual,
as vanilla generates it: open doorway west, platform stairs inside). Nothing here comes from the copy world's Dungeon.
Ritual at (100,-1) in front of the doorway, the player 140 tiles west; by day, natural spawns on, instance 0's window.
Real kit: 500 life, Chlorophyte ranged set (Leaf Crystal), Harpy Wings, Hermes Boots, Cloud in a Bottle, Band of
Regeneration, Cross Necklace, Dual Hook, Hallowed Repeater + Wooden / Unholy Arrows, 8 Greater + 117 Healing Potions;
Ironskin / Regeneration / Archery / Swiftness drunk with use_item. The steps are the player's exact calls.
Results: docs/bosses/lunatic-cultist.md 'Plan with the real kit (2026-12)'.
Usage: python3 scripts/engine-test/gen-cultist-real-kit.py [scenarios-dir]   (CULTIST_REPEAT=5, CULTIST_ONLY=A,B)"""
import json, os, sys

out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(__file__), "scenarios")
RIT = 100                       # ritual x on the ground (feet row -1)
BX1, BX2, BTOP = 110, 150, -40  # entrance building

TERRAIN = [
    {"x1": -200, "y1": -110, "x2": 200, "y2": 8, "clear": True},
    {"x1": -200, "y1": 1, "x2": 200, "y2": 6, "tile": "Dirt"},
    {"x1": -200, "y1": 0, "x2": 200, "y2": 0, "tile": "Grass"},
    {"x1": BX1, "y1": BTOP, "x2": BX2, "y2": 0, "tile": "BlueDungeonBrick"},
    {"x1": BX1 + 2, "y1": BTOP + 2, "x2": BX2 - 2, "y2": -1, "clear": True},
    {"x1": BX1, "y1": -4, "x2": BX1 + 1, "y2": -1, "clear": True},            # doorway west
    {"x1": BX1 + 2, "y1": BTOP + 2, "x2": BX2 - 2, "y2": -1, "wall": "BlueDungeonUnsafe"},
] + [{"x1": BX1 + 2 + (i % 2) * 20, "y1": -4 - 4 * i, "x2": BX1 + 18 + (i % 2) * 20, "y2": -4 - 4 * i,
      "tile": "Platforms"} for i in range(8)]

# The real entrance has a flat 106-long platform row 13-16 above the ground 65-170 tiles to one side (fair scouting in
# instance 0); flying there after the devotees died took >20 s (auto-defend paused the walk vs the Cultist), so this
# is that row extended with build_platforms to 12 tiles from the ritual (mirrored to the ritual's west).
XROW_Y, XROW_X1, XROW_X2 = -14, RIT - 171, RIT - 12
XROW_TERRAIN = TERRAIN + [{"x1": XROW_X1, "y1": XROW_Y, "x2": XROW_X2, "y2": XROW_Y, "tile": "Platforms"}]

WEAR = ["Chlorophyte Helmet", "Chlorophyte Plate Mail", "Chlorophyte Greaves", "Harpy Wings", "Hermes Boots",
        "Cloud in a Bottle", "Cross Necklace", "Band of Regeneration"]
ITEMS = [{"name": "Hallowed Repeater"}, {"name": "Golem Fist"}, {"name": "Wooden Arrow", "count": 2800},
         {"name": "Unholy Arrow", "count": 1100}, {"name": "Greater Healing Potion", "count": 8},
         {"name": "Healing Potion", "count": 117}, {"name": "Ironskin Potion", "count": 2},
         {"name": "Regeneration Potion", "count": 2}, {"name": "Swiftness Potion", "count": 2},
         {"name": "Archery Potion", "count": 2}, {"name": "Magic Mirror"}, {"name": "Pickaxe Axe"}]
# Reforged at the Goblin Tinkerer: "Name@Warding" (+4 defense each; vanilla lets wings have it too). Classic has 5 slots.
WARD4 = WEAR[:4] + [w + "@Warding" for w in WEAR[4:]]
WARD5 = WEAR[:3] + [w + "@Warding" for w in WEAR[3:]]
WARD4A = WEAR[:3] + ["Harpy Wings@Armored"] + WARD4[4:]
DRINK = ["Ironskin Potion", "Regeneration Potion", "Swiftness Potion", "Archery Potion"]
REAL = {"auto_defend": True, "quick_heal_threshold": 0.6, "emergency_item": "Magic Mirror", "emergency_below": 0.3}
FIGHT = REAL | {"emergency_item": ""}


def steps(arrow="Unholy Arrow", reflexes=FIGHT, weapon="Hallowed Repeater", stand=RIT - 30, row=None, row_y=None, **extra):
    attack = {"target": "boss", "weapon": weapon, "ammo": arrow, "strategy": "auto", "heal_below": 0.6,
              "retreat_below": 0, "arena": {"x1": -190, "x2": RIT + 5}} | extra
    return [{"method": "set_reflexes", "params": REAL}, {"method": "wait", "params": {"seconds": 20}, "timeout_s": 30},
            {"method": "move_to", "params": {"x": RIT - 60, "y": -1}, "timeout_s": 40, "may_fail": True},
            # auto-defend off for the walk-up: it engaged the harmless devotees at 24-36 tiles and held move_to 40 s+
            {"method": "set_reflexes", "params": {"auto_defend": False}}] + \
           [{"method": "use_item", "params": {"item": d}, "timeout_s": 5} for d in DRINK] + [
            {"method": "move_to", "params": {"x": stand, "y": -1}, "timeout_s": 40, "may_fail": True},
            {"method": "attack", "params": {"target": "all", "radius": 40, "weapon": weapon, "ammo": arrow,
                                            "retreat_below": 0}, "run_s": 60, "stop_when_done": True, "may_fail": True},
            ] + ([{"method": "move_to", "params": {"x": row, "y": row_y - 1}, "timeout_s": 20, "may_fail": True}] if row else []) + [
            {"method": "set_reflexes", "params": reflexes},
            {"await": "boss_visible", "timeout_s": 30},
            {"method": "attack", "params": attack, "run_s": 420, "stop_when_done": True}]


def wear(*extra, drop=()):
    return {"wear": [w for w in WEAR if w not in drop] + list(extra)}


LAMP = {"buffs": [{"name": "Heart Lamp", "seconds": 900}, {"name": "Cozy Fire", "seconds": 900}]}  # placed nearby


FISHED = [{"name": b, "seconds": 300} for b in ("Wrath", "Endurance", "Lifeforce")]  # need fishing (Ebonkoi, Armored Cavefish, Prismite)


def arrows(name):
    return {"items": ITEMS + [{"name": name, "count": 999}]}


VARIANTS = [
    ("A", "(A) Unholy, auto, ground, emergency item cleared", steps(), None),
    ("A2", "(A2) A again", steps(), None),
    ("W", "(W) reachable kit: A + Wrath + Endurance + Heart Lantern + Campfire (no Lifeforce: no Hallow water)", steps(),
     {"buffs": LAMP["buffs"] + FISHED[:2]}),
    ("W2", "(W2) W again", steps(), {"buffs": LAMP["buffs"] + FISHED[:2]}),
    ("X", "(X) W + Warding on the 4 non-wing accessories (+16 defense)", steps(),
     {"buffs": LAMP["buffs"] + FISHED[:2], "wear": WARD4}),
    ("X2", "(X2) X again", steps(), {"buffs": LAMP["buffs"] + FISHED[:2], "wear": WARD4}),
    ("X3", "(X3) X again", steps(), {"buffs": LAMP["buffs"] + FISHED[:2], "wear": WARD4}),
    ("Y", "(Y) W + Warding on all 5 accessories, wings too (+20)", steps(), {"buffs": LAMP["buffs"] + FISHED[:2], "wear": WARD5}),
    ("Y2", "(Y2) Y again", steps(), {"buffs": LAMP["buffs"] + FISHED[:2], "wear": WARD5}),
    ("Z", "(Z) real kit + Warding on all 5 + Heart Lantern + Campfire, no fished potions", steps(), {"buffs": LAMP["buffs"], "wear": WARD5}),
    ("Z2", "(Z2) Z again", steps(), {"buffs": LAMP["buffs"], "wear": WARD5}),
    ("Z3", "(Z3) Z with the wings Armored (+2) instead of Warding", steps(), {"buffs": LAMP["buffs"], "wear": WARD4A}),
    ("Z4", "(Z4) Z3 again", steps(), {"buffs": LAMP["buffs"], "wear": WARD4A}),
    ("B", "(B) A with the Magic Mirror at 0.3 kept", steps(reflexes=REAL), None),
    ("C", "(C) Wooden Arrows", steps(arrow="Wooden Arrow"), None),
    ("D", "(D) A, kite keep_distance 24", steps(strategy="kite", keep_distance=24), None),
    ("E", "(E) A + Heart Lantern and Campfire placed (Heart Lamp, Cozy Fire)", steps(), LAMP),
    ("F", "(F) Cursed Arrows (upgrade)", steps(arrow="Cursed Arrow"), arrows("Cursed Arrow")),
    ("G", "(G) Holy Arrows (upgrade)", steps(arrow="Holy Arrow"), arrows("Holy Arrow")),
    ("H", "(H) Chlorophyte Arrows (upgrade)", steps(arrow="Chlorophyte Arrow"), arrows("Chlorophyte Arrow")),
    ("I", "(I) E + Cursed Arrows", steps(arrow="Cursed Arrow"), LAMP | arrows("Cursed Arrow")),
    ("I2", "(I2) I again (10 more runs)", steps(arrow="Cursed Arrow"), LAMP | arrows("Cursed Arrow")),
    ("I3", "(I3) I again", steps(arrow="Cursed Arrow"), LAMP | arrows("Cursed Arrow")),
    ("J", "(J) E + Holy Arrows", steps(arrow="Holy Arrow"), LAMP | arrows("Holy Arrow")),
    ("K", "(K) I + Wrath, Endurance, Lifeforce (fished potions)", steps(arrow="Cursed Arrow"),
     {"buffs": LAMP["buffs"] + FISHED} | arrows("Cursed Arrow")),
    ("K2", "(K2) K again", steps(arrow="Cursed Arrow"), {"buffs": LAMP["buffs"] + FISHED} | arrows("Cursed Arrow")),
    ("K3", "(K3) K again", steps(arrow="Cursed Arrow"), {"buffs": LAMP["buffs"] + FISHED} | arrows("Cursed Arrow")),
    ("L", "(L) K without the Heart Lantern / Campfire", steps(arrow="Cursed Arrow"), {"buffs": FISHED} | arrows("Cursed Arrow")),
    ("M", "(M) K with Unholy Arrows (no Cursed)", steps(), {"buffs": LAMP["buffs"] + FISHED}),
    ("M2", "(M2) M again", steps(), {"buffs": LAMP["buffs"] + FISHED}),
    ("M3", "(M3) M again", steps(), {"buffs": LAMP["buffs"] + FISHED}),
    ("Q2", "(Q2) Q again with Unholy Arrows", steps(row=RIT - 40, row_y=XROW_Y, arena={"x1": XROW_X1 + 1, "x2": XROW_X2}),
     {"buffs": LAMP["buffs"] + FISHED}, XROW_TERRAIN),
    ("N1", "(N1) A + Lifeforce only", steps(), {"buffs": [FISHED[2]]}),
    ("N2", "(N2) A + Endurance only", steps(), {"buffs": [FISHED[1]]}),
    ("N3", "(N3) A + Wrath only", steps(), {"buffs": [FISHED[0]]}),
    ("N4", "(N4) A + all three fished potions (= M without the lamp)", steps(), {"buffs": FISHED}),
    ("Q", "(Q) K on a row 14 up extended to the entrance", steps(arrow="Cursed Arrow", row=RIT - 40, row_y=XROW_Y,
     arena={"x1": XROW_X1 + 1, "x2": XROW_X2}), {"buffs": LAMP["buffs"] + FISHED} | arrows("Cursed Arrow"), XROW_TERRAIN),
    ("R", "(R) A (real kit, Unholy) on the row 14 up", steps(row=RIT - 40, row_y=XROW_Y,
     arena={"x1": XROW_X1 + 1, "x2": XROW_X2}), None, XROW_TERRAIN),
    ("S", "(S) I (lamp + Cursed) on the row 14 up", steps(arrow="Cursed Arrow", row=RIT - 40, row_y=XROW_Y,
     arena={"x1": XROW_X1 + 1, "x2": XROW_X2}), LAMP | arrows("Cursed Arrow"), XROW_TERRAIN),
]
only = os.environ.get("CULTIST_ONLY")
if only:
    VARIANTS = [v for v in VARIANTS if v[0] in only.split(",")]
VARIANTS = [v if len(v) == 5 else v + (None,) for v in VARIANTS]

scenario = {
    "name": "Lunatic Cultist at a Dungeon-entrance mock, real 2026-12 kit, natural spawns, instance 0's window",
    "why": "Real-kit Cultist plan (generated by scripts/engine-test/gen-cultist-real-kit.py); results: "
           "docs/bosses/lunatic-cultist.md 'Plan with the real kit (2026-12)'.",
    "anchor": {"dx": -1500, "below_surface": -280},  # ~0.57 x worldSurface: below the sky spawn line (0.45), no Harpies/Wyverns
    "terrain": TERRAIN,
    "report": True,
    "setup": {"clear_hostiles": True, "clear_items": True,
              "despawn": ["CultistTablet", "CultistDevote", "CultistBoss", "CultistArcherBlue", "CultistBossClone"],
              "x": RIT - 140, "y": -1, "clear_inventory": True, "life_max": 500, "life": 500, "mana_max": 60,
              "mana": 60, "hook": "Dual Hook", "clear_buffs": True, "time": "8:30", "hardmode": True,
              "downed": {"skeletron": True, "golem": True, "plantera": True, "cultist": False},
              "god": False, "no_spawns": False, "lunar_event": False, "screen": {"width": 1363, "height": 1360},
              "wear": WEAR, "items": ITEMS, "cultist_ritual": {"x": RIT, "y": -1},
              "reveal_map": {"x1": -201, "y1": -111, "x2": 201, "y2": 9}},
    "settle_s": 0.5,
    "steps": VARIANTS[0][2],  # pass/fail run: the first variant
    "expect": {"alive": True},
    "bench_items": ["Wooden Arrow", "Unholy Arrow", "Greater Healing Potion", "Healing Potion"],
    "benchmark": {"repeat": int(os.environ.get("CULTIST_REPEAT", "5")),
                  "variants": [{"label": l, "steps": s} | ({"setup": u} if u else {}) | ({"terrain": t} if t else {})
                               for _, l, s, u, t in VARIANTS]},
}
with open(os.path.join(out, "219-cultist-real-kit.json"), "w") as f:
    json.dump(scenario, f, indent=1)
    f.write("\n")
print(f"wrote 219-cultist-real-kit.json ({len(VARIANTS)} variants)")
