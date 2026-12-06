#!/usr/bin/env python3
"""Writes 220-pillars-real-kit.json: each Celestial Pillar alone with the real 2026-12 kit, on the 81-pillar-* sky floor
(400 wide, stone, the pillar 70 tiles from the player, natural spawns on: the pillar's own enemies come in as in the real
event, downedMoonlord off so shields are 100), at instance 0's window. Nothing comes from the copy world's terrain.
Real kit: 500 life, Chlorophyte Helmet (ranged) / Plate Mail / Greaves, Hallowed Repeater + Chlorophyte / Unholy /
Wooden Arrows, Band of Regeneration, Hermes Boots, Cross Necklace, Cloud in a Bottle (Warding) + Harpy Wings
(Guarding), 15 Greater Healing Potions; Ironskin, Regeneration, Swiftness, Archery, Heart Lamp, Cozy Fire.
"L1" = a life from a full shield (100 kills); "L2" = a life with the shield already down (it stays down through a
death), the pillar at full life. Results: docs/bosses/lunar-pillars.md 'Real kit (2026-12)'.
Usage: python3 scripts/engine-test/gen-pillars-real-kit.py [scenarios-dir]   (PILLAR_REPEAT=10, PILLAR_ONLY="label|label")
Run one group with --filter, e.g. scripts/engine-test.sh -i 2 --filter "solar L1" .../220-pillars-real-kit.json"""
import json, os, sys

out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(__file__), "scenarios")

TERRAIN = [
    {"x1": -200, "y1": -90, "x2": 200, "y2": 6, "clear": True},
    {"x1": -200, "y1": 0, "x2": 200, "y2": 2, "tile": "Stone"},
    {"x1": -200, "y1": -40, "x2": -200, "y2": -1, "tile": "Stone"},
    {"x1": 200, "y1": -40, "x2": 200, "y2": -1, "tile": "Stone"},
]
ARMOUR = ["Chlorophyte Helmet", "Chlorophyte Plate Mail", "Chlorophyte Greaves"]
ACC = ["Band of Regeneration@Warding", "Hermes Boots@Warding", "Cross Necklace@Warding", "Cloud in a Bottle@Warding"]
WINGS = "Harpy Wings@Guarding"
WEAR = ARMOUR + [WINGS] + ACC
GROUND = ARMOUR + ACC                                  # Solar: wings off (Crawltipedes chase flyers only)
ITEMS = [{"name": "Hallowed Repeater"}, {"name": "Chlorophyte Arrow", "count": 999}, {"name": "Chlorophyte Arrow", "count": 999},
         {"name": "Unholy Arrow", "count": 999}, {"name": "Wooden Arrow", "count": 999},
         {"name": "Greater Healing Potion", "count": 15},
         {"name": "Megashark"}, {"name": "Chlorophyte Bullet", "count": 999}, {"name": "Chlorophyte Bullet", "count": 999}]  # upgrade variants
BUFFS = [{"name": b, "seconds": 1200} for b in ("Ironskin", "Regeneration", "Swiftness", "Archery", "Heart Lamp", "Cozy Fire")]
FISHED = [{"name": b, "seconds": 1200} for b in ("Endurance", "Wrath")]
REFLEXES = {"auto_defend": True, "quick_heal_threshold": 0.6, "emergency_item": ""}
BEETLE = ["Beetle Helmet", "Beetle Shell", "Beetle Leggings"] + WEAR[3:]  # upgrade: Turtle armour + 7 Beetle Husks
NPC = {"solar": "LunarTowerSolar", "vortex": "LunarTowerVortex", "nebula": "LunarTowerNebula", "stardust": "LunarTowerStardust"}


def attack(**extra):
    return {"target": "pillar", "radius": 40, "weapon": "Hallowed Repeater", "ammo": "Chlorophyte Arrow",
            "strategy": "auto", "heal_below": 0.6, "retreat_below": 0, "arena": {"x1": -190, "x2": 190}} | extra


def variant(pillar, life, label, wear=WEAR, buffs=BUFFS, **params):
    return {"label": f"{pillar} {life} {label}",
            "setup": {"wear": wear, "buffs": buffs, "spawn": [{"npc": NPC[pillar], "x": 70, "y": -1}],
                      "pillar_shields": {pillar: 100 if life == "L1" else 0}},
            "params": attack(**params)}


VARIANTS = []
for life in ("L1", "L2"):
    VARIANTS += [
        variant("solar", life, "ground Chlorophyte auto", wear=GROUND),
        variant("solar", life, "ground Unholy auto", wear=GROUND, ammo="Unholy Arrow"),
        variant("solar", life, "wings Chlorophyte auto"),
        variant("nebula", life, "Chlorophyte auto"),
        variant("nebula", life, "Chlorophyte fly_kite 24", strategy="fly_kite", keep_distance=24),
        variant("vortex", life, "Chlorophyte auto"),
        variant("vortex", life, "Chlorophyte kite 20", strategy="kite", keep_distance=20),
        variant("stardust", life, "Chlorophyte auto"),
        variant("stardust", life, "Chlorophyte kite 20", strategy="kite", keep_distance=20),
    ]
    VARIANTS += [variant(p, life, "Chlorophyte auto, arena pillar ±60", arena={"x1": 10, "x2": 130})
                 for p in NPC]  # wings on everywhere (Solar too: wings won more kills a life)
    VARIANTS += [variant(p, life, "upgrade Beetle armour, Chlorophyte auto", wear=BEETLE) for p in ("solar", "vortex")]
    VARIANTS += [variant(p, life, "upgrade Megashark + Chlorophyte Bullet auto", weapon="Megashark", ammo="Chlorophyte Bullet")
                 for p in ("solar", "vortex")]
    VARIANTS += [variant(p, life, "fished (Endurance, Wrath) Chlorophyte auto", buffs=BUFFS + FISHED,
                         **({"wear": GROUND} if p == "solar" else {})) for p in NPC]

# The kit of 2026-12-07 (second event): Beetle Helmet/Shell/Leggings, Hallowed Repeater + Unholy Arrows, wings on.
NOW = ["Beetle Helmet", "Beetle Shell", "Beetle Leggings"] + WEAR[3:]
for life in ("L1", "L2"):
    VARIANTS += [variant(p, life, "now Beetle Unholy auto", wear=NOW, ammo="Unholy Arrow") for p in NPC]
VARIANTS += [variant(p, "L2", "now Beetle Unholy enemies_first", wear=NOW, ammo="Unholy Arrow", target_part="enemies_first")
             for p in NPC]  # shield down: near enemies / near shooters before the pillar

only = os.environ.get("PILLAR_ONLY")  # "label|label"
if only:
    VARIANTS = [v for v in VARIANTS if v["label"] in only.split("|")]

scenario = {
    "name": "Celestial Pillars, real 2026-12 kit, sky floor, natural spawns, instance 0's window",
    "why": "Real-kit pillar plan (generated by scripts/engine-test/gen-pillars-real-kit.py); results: "
           "docs/bosses/lunar-pillars.md 'Real kit (2026-12)'.",
    "anchor": {"dx": -1500, "below_surface": -280},  # ~0.57 x worldSurface, as the Cultist mock: below the sky spawn line (Wyverns)
    "report": True,
    "terrain": TERRAIN,
    "setup": {"clear_hostiles": True, "clear_items": True, "lunar_event": False, "x": 0, "y": -1,
              "clear_inventory": True, "items": ITEMS, "life_max": 500, "life": 500, "clear_buffs": True,
              "time": "noon", "hardmode": True,
              "downed": {"skeletron": True, "golem": True, "plantera": True, "cultist": True, "moonlord": False},
              "no_spawns": False, "god": False, "screen": {"width": 1363, "height": 1360},
              "wear": WEAR, "buffs": BUFFS, "spawn": [{"npc": NPC["solar"], "x": 70, "y": -1}],
              "pillar_shields": {"solar": 100}},
    "settle_s": 0.5,
    "steps": [{"method": "set_reflexes", "params": REFLEXES},
              {"method": "attack", "params": attack(), "run_s": 900, "stop_when_done": True}],
    "expect": {"alive": True},
    "bench_items": ["Chlorophyte Arrow", "Unholy Arrow", "Greater Healing Potion"],
    "benchmark": {"repeat": int(os.environ.get("PILLAR_REPEAT", "10")), "variants": VARIANTS},
}
with open(os.path.join(out, "220-pillars-real-kit.json"), "w") as f:
    json.dump(scenario, f, indent=1)
    f.write("\n")
print(f"wrote 220-pillars-real-kit.json ({len(VARIANTS)} variants)")

# 225: the walk-in (instance 0, 2026-12-07: most Stardust deaths came on the walk from the spawn, before or within 17 s of
# the attack). The player starts 330 tiles from the pillar (outside its zone), walks to 60 tiles from it, then attacks.
# Shield already down (the real state then): the bench is the pillar damage per life, and deaths before the attack.
WALK_PILLAR_X, WALK_START, WALK_STOP = 140, -190, 80
WALK_TERRAIN = [{"x1": -200, "y1": -90, "x2": 200, "y2": 6, "clear": True},
                {"x1": -200, "y1": 0, "x2": 200, "y2": 2, "tile": "Stone"}]


def walk_attack(**extra):
    return attack(arena={"x1": -190, "x2": 190}) | extra


def walk_variant(pillar, label, steps):
    return {"label": f"{pillar} walk-in {label}",
            "setup": {"wear": NOW, "buffs": BUFFS, "spawn": [{"npc": NPC[pillar], "x": WALK_PILLAR_X, "y": -1}],
                      "pillar_shields": {pillar: 0}},
            "steps": steps}


def walk_steps(defend, ammo="Unholy Arrow"):
    return [{"method": "set_reflexes", "params": REFLEXES},
            {"method": "move_to", "params": {"x": WALK_STOP, "y": -1, "defend": defend}, "timeout_s": 120},
            {"method": "attack", "params": walk_attack(ammo=ammo), "run_s": 300, "stop_when_done": True}]


WALK = []
for p in ("stardust", "vortex"):
    WALK += [walk_variant(p, "move_to defend:false", walk_steps(False)),
             walk_variant(p, "move_to defend:true", walk_steps(True)),
             walk_variant(p, "attack from the zone edge",
                          [{"method": "set_reflexes", "params": REFLEXES},
                           {"method": "attack", "params": walk_attack(ammo="Unholy Arrow"), "run_s": 300, "stop_when_done": True}])]
walk = scenario | {"name": "Celestial Pillar walk-in, 2026-12-07 kit, shield down, sky floor, natural spawns",
                   "why": "The walk from the spawn into a pillar zone (generated by gen-pillars-real-kit.py); results: "
                          "docs/bosses/lunar-pillars.md 'Round 3'.",
                   "terrain": WALK_TERRAIN,
                   "setup": scenario["setup"] | {"x": WALK_START, "wear": NOW,
                                                 "spawn": [{"npc": NPC["stardust"], "x": WALK_PILLAR_X, "y": -1}],
                                                 "pillar_shields": {"stardust": 0}},
                   "steps": walk_steps(False),
                   "benchmark": {"repeat": int(os.environ.get("PILLAR_REPEAT", "10")), "variants": WALK}}
with open(os.path.join(out, "225-pillars-walk-in.json"), "w") as f:
    json.dump(walk, f, indent=1)
    f.write("\n")
print(f"wrote 225-pillars-walk-in.json ({len(WALK)} variants)")
