#!/usr/bin/env python3
"""Writes 221-moon-lord-real-kit.json (Moon Lord against the real 2026-12 kit and its cheap upgrades, one life per run)
and 221-pillar-fragment-drop.json (how many fragments a destroyed pillar drops). Sky floor built from scratch (400 wide,
stone or platforms), natural spawns off, instance 0's window. Nothing comes from the copy world's terrain.
Real kit (docs/bosses/lunar-pillars.md 'Real kit (2026-12)'): 500 life, Chlorophyte Helmet (ranged) / Plate Mail /
Greaves, Hallowed Repeater + Chlorophyte Arrows, Band of Regeneration, Hermes Boots, Cross Necklace, Cloud in a Bottle
(all Warding), Harpy Wings (Guarding), 80 Healing + 3 Greater Healing Potions, no buffs.
The Moon Lord despawns when the player dies, so a run is one life and "how much of it died" is damage dealt / 145000.
Results: docs/bosses/moon-lord.md 'Real kit (2026-12)'.
Usage: python3 scripts/engine-test/gen-moonlord-real-kit.py [scenarios-dir]   (ML_REPEAT=10, ML_ONLY="label|label")
ML_ONLY regenerates the file with just those rows."""
import json, os, sys

out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(__file__), "scenarios")


def floor(tile):
    return [{"x1": -200, "y1": -90, "x2": 200, "y2": 6, "clear": True},
            {"x1": -200, "y1": 0, "x2": 200, "y2": 0 if tile == "Platforms" else 2, "tile": tile}]


ARMOUR = ["Chlorophyte Helmet", "Chlorophyte Plate Mail", "Chlorophyte Greaves"]
WEAR = ARMOUR + ["Harpy Wings@Guarding", "Band of Regeneration@Warding", "Hermes Boots@Warding",
                 "Cross Necklace@Warding", "Cloud in a Bottle@Warding"]
REAL_POTIONS = [{"name": "Healing Potion", "count": 80}, {"name": "Greater Healing Potion", "count": 3}]
GUNS = [{"name": "Hallowed Repeater"}, {"name": "Chlorophyte Arrow", "count": 999}, {"name": "Chlorophyte Arrow", "count": 999},
        {"name": "Vortex Beater"}, {"name": "Phantasm"},
        {"name": "Chlorophyte Bullet", "count": 999}, {"name": "Chlorophyte Bullet", "count": 999}]
FULL_BUFFS = [{"name": b, "seconds": 1200} for b in ("Ironskin", "Regeneration", "Swiftness", "Archery", "Endurance",
                                                       "Lifeforce", "Wrath", "Rage", "Heart Lamp", "Cozy Fire")]
GREATER = [{"name": "Healing Potion", "count": 80}, {"name": "Greater Healing Potion", "count": 20}]
SUPER = [{"name": "Healing Potion", "count": 80}, {"name": "Super Healing Potion", "count": 20}]
CHEAP_BUFFS = [b for b in FULL_BUFFS if b["name"] in ("Ironskin", "Regeneration", "Swiftness", "Heart Lamp", "Cozy Fire")]
HONEY = [{"name": "Honey", "seconds": 1200}]  # shortcut: the buff all fight long; a real pool gives it only after a dip
REFLEXES = {"auto_defend": True, "quick_heal_threshold": 0.6, "emergency_item": ""}
VB = {"weapon": "Vortex Beater", "ammo": "Chlorophyte Bullet"}
PH = {"weapon": "Phantasm", "ammo": "Chlorophyte Arrow"}


def attack(**extra):
    return {"target": "boss", "weapon": "Hallowed Repeater", "ammo": "Chlorophyte Arrow", "strategy": "kite",
            "keep_distance": 24, "target_part": "hands_first", "heal_below": 0.6, "retreat_below": 0,
            "arena": {"x1": -190, "x2": 190}} | extra


BEETLE = ["Beetle Helmet", "Beetle Shell", "Beetle Leggings"] + WEAR[3:]  # Turtle armour + Beetle Husks (Golem)
SCALE = ["Beetle Helmet", "Beetle Scale Mail", "Beetle Leggings"] + WEAR[3:]  # what instance 0 crafted (Beetle Might: melee)
SCALE_CH = ["Chlorophyte Helmet", "Beetle Scale Mail", "Beetle Leggings"] + WEAR[3:]  # no set bonus either way
TURTLE = ["Turtle Helmet", "Turtle Scale Mail", "Turtle Leggings"] + WEAR[3:]


def row(label, buffs=(), potions=REAL_POTIONS, tile="Stone", wear=WEAR, **params):
    v = {"label": label, "setup": {"buffs": list(buffs), "items": GUNS + potions, "wear": wear}, "params": params}
    if tile != "Stone":
        v["terrain"] = floor(tile)
    return v


ROWS = [
    row("a real kit, kite 24 hands_first"),
    row("a real kit, auto", strategy="auto"),
    row("b + full buffs + Greater Healing", FULL_BUFFS, GREATER),
    row("c1 b + Vortex Beater + Chlorophyte Bullets", FULL_BUFFS, GREATER, **VB),
    row("c2 b + Phantasm + Chlorophyte Arrows", FULL_BUFFS, GREATER, **PH),
    row("c3 c1 + Super Healing", FULL_BUFFS, SUPER, **VB),
    row("d c1 on a platform floor + Honey", FULL_BUFFS + HONEY, GREATER, tile="Platforms", **VB),
    row("e1 c1 + Honey (stone floor)", FULL_BUFFS + HONEY, GREATER, **VB),
    row("e2 c1 on a platform floor", FULL_BUFFS, GREATER, tile="Platforms", **VB),
    row("e3 c3 on a platform floor + Honey", FULL_BUFFS + HONEY, SUPER, tile="Platforms", **VB),
    row("e4 e3 with cheap buffs only (no Endurance, Lifeforce, Wrath, Rage, Archery)", CHEAP_BUFFS + HONEY, SUPER, tile="Platforms", **VB),
    row("e5 e3 in a 100-wide arena (Heart Lantern/Campfire range)", FULL_BUFFS + HONEY, SUPER, tile="Platforms",
        arena={"x1": -50, "x2": 50}, **VB),
    row("f1 e3 in Beetle armour (Shell)", FULL_BUFFS + HONEY, SUPER, tile="Platforms", wear=BEETLE, **VB),
    row("f2 f1 in a 100-wide arena", FULL_BUFFS + HONEY, SUPER, tile="Platforms", wear=BEETLE, arena={"x1": -50, "x2": 50}, **VB),
    row("f3 f1 with Beetle Scale Mail instead of the Shell", FULL_BUFFS + HONEY, SUPER, tile="Platforms", wear=SCALE, **VB),
    row("f4 f3 with the Chlorophyte Helmet (ranged)", FULL_BUFFS + HONEY, SUPER, tile="Platforms", wear=SCALE_CH, **VB),
    row("g1 a (real kit as is) in Beetle armour", wear=BEETLE),
    row("g2 b in Beetle armour (Repeater, no fragments)", FULL_BUFFS, GREATER, wear=BEETLE),
    row("g3 c1 in Beetle armour (stone, Greater Healing)", FULL_BUFFS, GREATER, wear=BEETLE, **VB),
    row("g4 c1 in Turtle armour (no Beetle Husks)", FULL_BUFFS, GREATER, wear=TURTLE, **VB),
    row("h1 g3 + Super Healing (stone, no Honey)", FULL_BUFFS, SUPER, wear=BEETLE, **VB),
    row("h2 g3 on a platform floor + Honey (Greater Healing)", FULL_BUFFS + HONEY, GREATER, tile="Platforms", wear=BEETLE, **VB),
    row("h3 f1 with cheap buffs only", CHEAP_BUFFS + HONEY, SUPER, tile="Platforms", wear=BEETLE, **VB),
    row("h4 g3 + Honey (stone, Greater Healing)", FULL_BUFFS + HONEY, GREATER, wear=BEETLE, **VB),
    row("h5 g3 on a platform floor (no Honey, Greater Healing)", FULL_BUFFS, GREATER, tile="Platforms", wear=BEETLE, **VB),
]
LADDER = floor("Platforms") + [{"x1": -200, "y1": -h, "x2": 200, "y2": -h, "tile": "Platforms"} for h in (5, 10, 15, 20, 25)]
# Strategy at fixed gear (docs/bosses/moon-lord.md 'Strategy at fixed gear (2026-12)'): e3's kit (no Beetle) and b's,
# only the attack call changes.
E3 = dict(buffs=FULL_BUFFS + HONEY, potions=SUPER, tile="Platforms")
B = dict(buffs=FULL_BUFFS, potions=GREATER)
STRATEGY = [
    row("S0 e3 kite 24 hands_first", **E3, **VB),
    row("S1 e3 kite 24 head first", **E3, **VB, target_part="head"),
    row("S2 e3 flee_and_shoot 24", **E3, **VB, strategy="flee_and_shoot"),
    row("S3 e3 fly_kite 24", **E3, **VB, strategy="fly_kite"),
    row("S4 e3 kite 16", **E3, **VB, keep_distance=16),
    row("S5 e3 kite 40", **E3, **VB, keep_distance=40),
    row("S6 e3 hold", **E3, **VB, strategy="hold"),
    row("S7 e3 kite 24, no projectile dodging", **E3, **VB, dodge_projectiles=False),
    # A platform ladder: rows 5 apart up to 25 above the floor (the attack climbs a row above when nothing threatens),
    # to fight high above the hands.
    row("H1 e3 kite 24 hands_first, platform rows up to 25 high", **E3, **VB) | {"terrain": LADDER},
    row("B0 b kite 24 hands_first", **B),
    row("B1 b kite 24 head first", **B, target_part="head"),
    row("B2 b fly_kite 24", **B, strategy="fly_kite"),
]
# Instance-0 kit (2026-12-07): the character's exact gear (Beetle Helmet/Shell/Leggings, Harpy Wings, Band of
# Regeneration, Hermes Boots, Cross Necklace, Cloud in a Bottle) and only the buffs it can make (no Lifeforce, Wrath,
# Rage); docs/bosses/moon-lord.md 'Instance-0 kit (2026-12-07)'. Two files so -i 2,3 runs them in parallel.
REAL_BUFFS = [{"name": b, "seconds": 1200} for b in ("Ironskin", "Regeneration", "Swiftness", "Endurance", "Archery",
                                                       "Well Fed", "Heart Lamp", "Cozy Fire")]
K = dict(potions=SUPER, tile="Platforms", wear=BEETLE, **VB)
CHARM = [w if not w.startswith("Band of Regeneration") else "Charm of Myths@Warding" for w in BEETLE]
TURTLE_SHELL = [w if not w.startswith("Cloud in a Bottle") else "Frozen Turtle Shell@Warding" for w in BEETLE]
KIT0 = [
    row("K0 instance-0 kit + Honey", REAL_BUFFS + HONEY, **K),
    row("K1 K0 without Honey", REAL_BUFFS, **K),
    row("K2 K0 with Greater Healing only", REAL_BUFFS + HONEY, **K | {"potions": GREATER}),
    row("K3 K0 with Charm of Myths (for the Band)", REAL_BUFFS + HONEY, **K | {"wear": CHARM}),
    row("K4 K0 with Frozen Turtle Shell (for the Cloud)", REAL_BUFFS + HONEY, **K | {"wear": TURTLE_SHELL}),
]
# A real Honey pool (9 wide, 2 deep, sunk under the platform row at the start spot) instead of the fight-long buff: the
# player starts in it (the dip before the Sigil) and gets Honey again only when the kite crosses it.
POOL = floor("Platforms") + [{"x1": -4, "y1": 0, "x2": 4, "y2": 2, "clear": True},
                             {"x1": -5, "y1": 3, "x2": 5, "y2": 3, "tile": "Stone"},
                             {"x1": -5, "y1": 1, "x2": -5, "y2": 2, "tile": "Stone"},
                             {"x1": 5, "y1": 1, "x2": 5, "y2": 2, "tile": "Stone"},
                             {"x1": -4, "y1": 1, "x2": 4, "y2": 2, "liquid": "honey"}]
KIT0_POOL = [
    row("K5 K0 with a real Honey pool (no buff)", REAL_BUFFS, **K) | {"terrain": POOL},
    row("K6 K5 with Greater Healing only", REAL_BUFFS, **K | {"potions": GREATER}) | {"terrain": POOL},
    row("K7 K5 with Charm of Myths (for the Band)", REAL_BUFFS, **K | {"wear": CHARM}) | {"terrain": POOL},
    row("K8 K5 with Frozen Turtle Shell (for the Cloud)", REAL_BUFFS, **K | {"wear": TURTLE_SHELL}) | {"terrain": POOL},
    row("K9 K5 + Lifeforce", REAL_BUFFS + [{"name": "Lifeforce", "seconds": 1200}], **K) | {"terrain": POOL},
    row("K10 K7 + Frozen Turtle Shell (for the Cloud)", REAL_BUFFS,
        **K | {"wear": [w if not w.startswith("Cloud in a Bottle") else "Frozen Turtle Shell@Warding" for w in CHARM]}) | {"terrain": POOL},
    row("K11 K7 with Greater Healing only", REAL_BUFFS, **K | {"wear": CHARM, "potions": GREATER}) | {"terrain": POOL},
]

# No Honey (2026-12-07): instance 0 found no honey. The real arena: one platform row 200 wide, Hallow ground 13 below,
# the real buffs (no Endurance, no Archery), 19 Super + 53 Healing. docs/bosses/moon-lord.md 'No Honey'.
NB = [b for b in REAL_BUFFS if b["name"] not in ("Endurance", "Archery")]
NP = [{"name": "Healing Potion", "count": 53}, {"name": "Super Healing Potion", "count": 19}]


def arena(half=100, rows=(0,)):
    return ([{"x1": -210, "y1": -90, "x2": 210, "y2": 16, "clear": True},
             {"x1": -210, "y1": 13, "x2": 210, "y2": 15, "tile": "Pearlstone"}] +
            [{"x1": -half, "y1": -h, "x2": half - 1, "y2": -h, "tile": "Platforms"} for h in rows])


def n(label, terrain=None, buffs=NB, wear=BEETLE, **params):
    return row(label, buffs, NP, wear=wear, **VB | {"arena": {"x1": -95, "x2": 95}} | params) | {"terrain": terrain or arena()}


NOHONEY = [
    n("N0 real arena 200 wide, real buffs (no Endurance), no Honey"),
    n("N1 N0 + Charm of Myths (for the Band)", wear=CHARM),
    n("N2 N0 + Frozen Turtle Shell (for the Cloud)", wear=TURTLE_SHELL),
    n("N3 N0 + Charm of Myths + Frozen Turtle Shell",
      wear=[w if not w.startswith("Cloud in a Bottle") else "Frozen Turtle Shell@Warding" for w in CHARM]),
    n("N4 N0 + Endurance", buffs=NB + [{"name": "Endurance", "seconds": 1200}]),
    n("N5 N0 on a 400-wide row", arena(200), arena={"x1": -190, "x2": 190}),
    n("N6 N0 + a second row 8 above", arena(100, (0, 8))),
    n("N7 N0 kite 20", keep_distance=20),
    n("N8 N0 kite 28", keep_distance=28),
    n("N9 N0 kite 32", keep_distance=32),
    n("N10 N0 head first", target_part="head"),
    n("N11 N0 flee_and_shoot", strategy="flee_and_shoot"),
    n("N15 N1 + Endurance", wear=CHARM, buffs=NB + [{"name": "Endurance", "seconds": 1200}]),
    n("N16 N2 + Endurance", wear=TURTLE_SHELL, buffs=NB + [{"name": "Endurance", "seconds": 1200}]),
    n("N17 N1 head first", wear=CHARM, target_part="head"),
    n("N18 N4 head first", buffs=NB + [{"name": "Endurance", "seconds": 1200}], target_part="head"),
    n("N19 N18 heal_below 0.7", buffs=NB + [{"name": "Endurance", "seconds": 1200}], target_part="head", heal_below=0.7),
    # Endurance lasts 4 min: drunk ~15 s before the Sigil's countdown ends, it runs out ~225 s into the fight.
    n("N20 N18, Endurance runs out at 225 s (not re-drunk)", buffs=NB + [{"name": "Endurance", "seconds": 225}], target_part="head"),
    n("N13 N0 heal_below 0.7", heal_below=0.7),
    n("N14 N0 heal_below 0.8", heal_below=0.8),
    # Vanilla spawns nothing within 281 tiles of the Moon Lord's Core: spawns only matter before the summon.
    n("N12 N0 with natural spawns (Hallow floor, noon)") | {"setup": n("x")["setup"] | {"no_spawns": False}},
]

# LLM steering (2026-12-07): N18 / N20 with a simulated LLM re-issuing the attack between wait_for_task wakes (run.mjs
# "steer": wakes every 20-30 game s, thinks 3-8 s while the attack runs on). docs/bosses/moon-lord.md 'LLM steering'.
END = [{"name": "Endurance", "seconds": 1200}]
END_OUT = [{"name": "Endurance", "seconds": 225}]  # drunk ~15 s before the Sigil's countdown ends
LLM = {"every_s": [20, 30], "think_s": [3, 8]}
DRINK = {"endurance_at": 200}
PHASE = {"phase": {"head_down": {"target_part": "hands_first"}, "core_open": {"keep_distance": 20}}}
EVADE = {"evade": {"life_below": 0.45, "params": {"keep_distance": 32}}}


def s(label, buffs=END, steer=None, reflexes=None, **params):
    v = n(label, buffs=NB + buffs, target_part="head", **params)
    v["setup"]["items"] = v["setup"]["items"] + [{"name": "Endurance Potion", "count": 3}]
    # keep_buffs lives on in the instance's memory: every row sets it ([] = off).
    v["steps"] = [{"method": "set_reflexes", "params": REFLEXES | {"keep_buffs": []} | (reflexes or {})},
                  {"await": "boss_visible", "timeout_s": 40},
                  {"method": "attack", "params": attack(**VB) | v.pop("params"), "run_s": 900, "stop_when_done": True}
                  | ({"steer": LLM | steer} if steer is not None else {})]
    return v


STEER = [
    s("S0 N18 pure code (Endurance all fight)"),
    s("S1 N20 pure code (Endurance runs out at 225 s)", END_OUT),
    s("S2 N18 + the same attack re-issued at every wake (restart cost)", steer={"reissue": True}),
    s("S3 N20 + re-drink at 200 s, attack again next think cycle (3-8 s gap)", END_OUT, steer=DRINK | {"drink_gap": [3, 8]}),
    s("S4 N20 + re-drink at 200 s as run_plan [use_item, attack] (no gap)", END_OUT, steer=DRINK),
    s("S5 N18 + phase: hands_first once the head eye is down, kite 20 once the core opens", steer=PHASE),
    s("S6 N18 + evade: kite 32 while CORNERED or under 45% life with Potion Sickness", steer=EVADE),
    s("S7 N20 + S4 + S5 + S6", END_OUT, steer=DRINK | PHASE | EVADE),
    s("S8 N20 + Endurance refreshed at 200 s without touching the attack (dev_setup: a re-drink inside the task)", END_OUT, steer=DRINK | {"drink_free": True}),
    # set_reflexes keep_buffs (the mod drinks it again the moment it runs out, inside any task): no LLM steering at all.
    s("S9 N20 + set_reflexes keep_buffs [Endurance Potion] (pure code)", END_OUT, reflexes={"keep_buffs": ["Endurance Potion"]}),
    s("S10 N18 + set_reflexes keep_buffs [Endurance Potion] (pure code)", reflexes={"keep_buffs": ["Endurance Potion"]}),
]
# Ammo without Chlorophyte (2026-12-07): instance 0 ran out of Chlorophyte Ore. S9's exact setup (Endurance kept by
# keep_buffs, head first, kite 24, heal 0.6, the 200-wide row), only the bullet changes; the Chlorophyte Bullets in the
# pack are swapped for 3 stacks of the tested one. docs/bosses/moon-lord.md 'Ammo without Chlorophyte'.
BULLETS = ["Chlorophyte Bullet", "Musket Ball", "Endless Musket Pouch", "Crystal Bullet", "Cursed Bullet",
           "High Velocity Bullet", "Exploding Bullet", "Venom Bullet", "Silver Bullet"]


def a(label, bullet):
    v = s(label, END_OUT, reflexes={"keep_buffs": ["Endurance Potion"]}, ammo=bullet)
    v["setup"]["items"] = [i for i in v["setup"]["items"] if i["name"] != "Chlorophyte Bullet"] + \
        ([{"name": bullet, "count": 1}] if bullet.startswith("Endless") else [{"name": bullet, "count": 999}] * 3)
    return v


AMMO = [a(f"A{i} S9 with {b}", b) for i, b in enumerate(BULLETS)]
# The potions instance 0 has left (5 Super, 16 Greater, 57 Healing; no Stardust for more Super), and what it carries now:
# 900 Crystal Bullets (9 Shards) in the first ammo slot, then ~2000 Musket Balls, fired in vanilla order (ammo "auto").
MIX = [{"name": "Healing Potion", "count": 57}, {"name": "Greater Healing Potion", "count": 16},
       {"name": "Super Healing Potion", "count": 5}]


def pmix(label, bullet, carry=None):
    v = a(label, bullet)
    v["setup"]["items"] = [i for i in v["setup"]["items"] if "Healing" not in i["name"] and i["name"] != bullet] + MIX + \
        (carry or [{"name": bullet, "count": 999}] * 3)
    return v


POTMIX = [pmix("P0 A0 (Chlorophyte) with 5 Super + 16 Greater + 57 Healing", "Chlorophyte Bullet"),
          pmix("P1 A4 (Cursed) with 5 Super + 16 Greater + 57 Healing", "Cursed Bullet"),
          pmix("P2 900 Crystal then 1998 Musket (ammo auto) with 5 Super + 16 Greater + 57 Healing", "auto",
               [{"name": "Crystal Bullet", "count": 900}, {"name": "Musket Ball", "count": 999}, {"name": "Musket Ball", "count": 999}])]
only = os.environ.get("ML_ONLY")
if only:
    ROWS = [v for v in ROWS if v["label"] in only.split("|")]
    STRATEGY = [v for v in STRATEGY if v["label"] in only.split("|")] or STRATEGY
    KIT0 = [v for v in KIT0 if v["label"] in only.split("|")] or KIT0
    KIT0_POOL = [v for v in KIT0_POOL if v["label"] in only.split("|")] or KIT0_POOL
    NOHONEY = [v for v in NOHONEY if v["label"].split()[0] in only.split("|")] or NOHONEY
if only:
    STEER = [v for v in STEER if v["label"].split()[0] in only.split("|")] or STEER
    AMMO = [v for v in AMMO if v["label"].split()[0] in only.split("|")] or AMMO
    POTMIX = [v for v in POTMIX if v["label"].split()[0] in only.split("|")] or POTMIX

BASE_SETUP = {"clear_hostiles": True, "clear_items": True, "lunar_event": False, "x": 0, "y": -1,
              "clear_inventory": True, "items": GUNS + REAL_POTIONS, "life_max": 500, "life": 500, "clear_buffs": True,
              "time": "noon", "hardmode": True,
              "downed": {"skeletron": True, "golem": True, "plantera": True, "cultist": True},
              "no_spawns": True, "god": False, "screen": {"width": 1363, "height": 1360}, "wear": WEAR}
ANCHOR = {"dx": -1500, "below_surface": -280}  # as 220-pillars-real-kit: below the Wyvern line

moon = {
    "name": "Moon Lord, real 2026-12 kit and cheap upgrades, 400-wide sky floor, instance 0's window",
    "why": "Real-kit Moon Lord plan (generated by scripts/engine-test/gen-moonlord-real-kit.py); results: "
           "docs/bosses/moon-lord.md 'Real kit (2026-12)'.",
    "anchor": ANCHOR, "report": True, "terrain": floor("Stone"),
    "setup": BASE_SETUP | {"boss": "Moon Lord"},
    "settle_s": 0.5,
    "steps": [{"method": "set_reflexes", "params": REFLEXES},
              {"await": "boss_visible", "timeout_s": 40},
              {"method": "attack", "params": attack(), "run_s": 900, "stop_when_done": True}],
    "expect": {"alive": True},
    "bench_items": ["Chlorophyte Arrow", "Chlorophyte Bullet", "Healing Potion", "Greater Healing Potion", "Super Healing Potion"],
    "benchmark": {"repeat": int(os.environ.get("ML_REPEAT", "10")), "step": 2, "variants": ROWS},
}

# A destroyed pillar's drop: shield down, god mode, Vortex Beater; get_entities lists the fragment stacks it left.
NPC = {"Solar": "LunarTowerSolar", "Vortex": "LunarTowerVortex", "Nebula": "LunarTowerNebula", "Stardust": "LunarTowerStardust"}
drop = {
    "name": "Celestial Pillar fragment drop (god mode, shield down)",
    "why": "How many fragments one destroyed pillar drops (Classic, single player); docs/bosses/moon-lord.md 'Real kit (2026-12)'.",
    "anchor": ANCHOR, "report": True, "terrain": floor("Stone"),
    "setup": BASE_SETUP | {"god": True, "buffs": FULL_BUFFS, "spawn": [{"npc": NPC["Solar"], "x": 40, "y": -1}],
                           "pillar_shields": {"solar": 0}},
    "settle_s": 0.5,
    "steps": [{"method": "attack", "params": {"target": "pillar", "radius": 40, **VB, "strategy": "auto",
                                              "retreat_below": 0, "arena": {"x1": -190, "x2": 190}},
               "run_s": 600, "stop_when_done": True},
              {"method": "wait", "params": {"seconds": 3}, "run_s": 5},
              {"method": "get_entities", "params": {"radius": 40}, "print_reply": True}],
    "expect": {"alive": True},
    "benchmark": {"repeat": int(os.environ.get("DROP_REPEAT", "3")), "step": 0, "variants": [
        {"label": f"{p} drop", "setup": {"spawn": [{"npc": n, "x": 40, "y": -1}], "pillar_shields": {p.lower(): 0}}}
        for p, n in NPC.items()]},
}

strategy = moon | {"name": "Moon Lord, strategy at fixed gear (e3 / b kits), 400-wide sky floor, instance 0's window",
                   "why": "Is it only gear? The attack call varied at a fixed kit; docs/bosses/moon-lord.md "
                          "'Strategy at fixed gear (2026-12)'.",
                   "benchmark": moon["benchmark"] | {"variants": STRATEGY}}
def kit0(part, variants):
    return moon | {"name": f"Moon Lord, instance-0 kit 2026-12-07 ({part}), 400-wide platform floor, instance 0's window",
                   "why": "The real character's exact gear and buffs; docs/bosses/moon-lord.md 'Instance-0 kit (2026-12-07)'.",
                   "benchmark": moon["benchmark"] | {"variants": variants}}


for name, sc in (("221-moon-lord-real-kit.json", moon), ("221-pillar-fragment-drop.json", drop),
                 ("223-moon-lord-strategy.json", strategy),
                 ("249-moon-lord-instance0-kit-a.json", kit0("a", KIT0[0::2])),
                 ("249-moon-lord-instance0-kit-b.json", kit0("b", KIT0[1::2])),
                 ("249-moon-lord-instance0-kit-pool.json", kit0("Honey pool", KIT0_POOL[:2])),
                 ("249-moon-lord-instance0-kit-pool-upgrades.json", kit0("Honey pool, upgrades", KIT0_POOL[2:])),
                 ("250-moon-lord-no-honey.json", kit0("no Honey", NOHONEY) | {
                     "name": "Moon Lord, instance-0 kit without Honey, the real 200-wide platform row over Hallow ground"}),
                 ("251-moon-lord-steer.json", kit0("LLM steering", STEER) | {
                     "name": "Moon Lord, no Honey, simulated LLM steering between wait_for_task wakes"}),
                 *((f"252-moon-lord-ammo-{h}.json", kit0(f"ammo {h}", AMMO[k::2]) | {
                     "name": f"Moon Lord, S9 setup, bullets other than Chlorophyte ({h})",
                     "bench_items": BULLETS + ["Super Healing Potion", "Healing Potion"],
                     "benchmark": moon["benchmark"] | {"repeat": 20, "variants": AMMO[k::2]}}) for k, h in enumerate("ab")),
                 ("253-moon-lord-ammo-potion-mix.json", kit0("ammo, potion mix", POTMIX) | {
                     "name": "Moon Lord, S9 setup, instance 0's potions left (5 Super, 16 Greater, 57 Healing)",
                     "bench_items": BULLETS + ["Super Healing Potion", "Greater Healing Potion", "Healing Potion"],
                     "benchmark": moon["benchmark"] | {"repeat": 20, "variants": POTMIX}})):
    with open(os.path.join(out, name), "w") as f:
        json.dump(sc, f, indent=1)
        f.write("\n")
print(f"wrote 221-moon-lord-real-kit.json ({len(ROWS)} rows), 221-pillar-fragment-drop.json, 223-moon-lord-strategy.json ({len(STRATEGY)} rows)")
