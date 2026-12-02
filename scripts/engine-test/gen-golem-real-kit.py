#!/usr/bin/env python3
"""Writes 207-golem-real-kit.json: Golem with the real character's kit (420 life, Titanium set, Harpy Wings, Hermes
Boots, Cloud in a Bottle, Cross Necklace, Band of Regeneration, Hallowed Repeater + Cursed / Unholy Arrows, Healing +
Greater Healing Potions, Regeneration + Ironskin + Archery) in an altar room of the size vanilla generates
(WorldGen.makeTemple: the last room is 88-104 x 60-67 tiles of brick with a 3-7 tile ragged rim, so ~74-98 wide and
~46-61 tall inside; the altar sits on its floor near the middle), with temple corridors on both sides so Lihzahrds and
Flying Snakes spawn naturally, at instance 0's window. Floor vs a platform row 28 up reached by a platform ladder.
Results: docs/bosses/golem.md 'Plan with the real kit (2026-12)'.
Usage: python3 scripts/engine-test/gen-golem-real-kit.py [scenarios-dir]"""
import json, os, sys

out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(__file__), "scenarios")
W, H = 84, 50          # room columns 0..W-1, air rows -H..-1, brick floor row 0
ALTAR_X = 40           # the altar's left column (3 wide), on the floor
ROW = 28               # platform row height above the floor
LADDER = (27, 30)      # ladder columns, west of the altar

TERRAIN = [
    # brick past the natural spawn range (~84 tiles sideways, ~47 up/down of the player), so every spawn is a temple one
    {"x1": -110, "y1": -110, "x2": W + 110, "y2": 55, "clear": True},
    {"x1": -110, "y1": -110, "x2": W + 110, "y2": 55, "tile": "LihzahrdBrick"},
    {"x1": -110, "y1": -110, "x2": W + 110, "y2": 55, "wall": "LihzahrdBrickUnsafe"},
    {"x1": 0, "y1": -H, "x2": W - 1, "y2": -1, "clear": True},
    # corridors into the room's side walls half way up (temple spawns walk / fly in from there)
    {"x1": -100, "y1": -30, "x2": -1, "y2": -25, "clear": True},
    {"x1": W, "y1": -30, "x2": W + 100, "y2": -25, "clear": True},
    {"x1": 0, "y1": -H, "x2": W - 1, "y2": -1, "wall": "LihzahrdBrickUnsafe"},
    {"x1": -100, "y1": -30, "x2": -1, "y2": -25, "wall": "LihzahrdBrickUnsafe"},
    {"x1": W, "y1": -30, "x2": W + 100, "y2": -25, "wall": "LihzahrdBrickUnsafe"},
    {"x1": ALTAR_X, "y1": -1, "tile": "LihzahrdAltar"},
] + [{"x1": x, "y1": -1 if (x // 4) % 2 == 0 else -H, "tile": "Torches"} for x in range(2, W - 1, 4)] \
  + [{"x1": x, "y1": -30, "tile": "Torches"} for x in range(-98, 0, 8)] \
  + [{"x1": x, "y1": -30, "tile": "Torches"} for x in range(W + 2, W + 100, 8)]

def row_tiles(row, ladder=True):
    """A full-width platform row `row` above the floor and a ladder of 4-wide platforms every 4 rows up to it (ladder:
    True = at LADDER, a (x1, x2) pair = those columns, False = none)."""
    lad = LADDER if ladder is True else ladder
    return [{"x1": 1, "y1": -row, "x2": W - 2, "y2": -row, "tile": "Platforms"}] + [
        {"x1": lad[0], "y1": -y, "x2": lad[1], "y2": -y, "tile": "Platforms"} for y in range(4, row, 4) if ladder]

WEAR = ["Titanium Helmet", "Titanium Breastplate", "Titanium Leggings", "Harpy Wings", "Hermes Boots",
        "Cloud in a Bottle", "Cross Necklace", "Band of Regeneration"]
ITEMS = [{"name": "Hallowed Repeater"}, {"name": "Cursed Arrow", "count": 477}, {"name": "Unholy Arrow", "count": 999},
         {"name": "Unholy Arrow", "count": 721}, {"name": "Greater Healing Potion", "count": 32},
         {"name": "Healing Potion", "count": 63}, {"name": "Lihzahrd Power Cell", "count": 1},
         {"name": "Pickaxe Axe"}, {"name": "Wood Platform", "count": 200}]
BUFFS = [{"name": "Regeneration", "seconds": 480}, {"name": "Ironskin", "seconds": 480},
         {"name": "Archery", "seconds": 240}]


def attack(arrow, strategy, row, ladder=True, settle=0, **extra):
    a = {"target": "boss", "weapon": "Hallowed Repeater", "ammo": arrow, "strategy": strategy, "keep_distance": 28,
         "heal_below": 0.6, "retreat_below": 0, "arena": {"x1": 2, "x2": W - 3}} | extra
    lad = LADDER if ladder is True else ladder
    climb = [{"method": "set_reflexes", "params": {"auto_defend": False}},
             {"method": "move_to", "params": {"x": lad[0] + 1, "y": -row - 1}, "timeout_s": 25, "may_fail": True},
             {"method": "set_reflexes", "params": {"auto_defend": True}}] if row and ladder else \
        ([{"await": "time", "timeout_s": settle}] if settle else []) + \
        [{"method": "dev_setup", "params": {"x": LADDER[0] + 1, "y": -row - 1}}] if row else []
    return [{"method": "collect", "params": {"x": ALTAR_X, "y": -1, "allow_boss_summon": True}, "timeout_s": 20,
             "stop_unless_succeeded": True},
            {"await": "boss_visible", "timeout_s": 20}] + climb + [
            {"method": "attack", "params": a, "run_s": 600, "stop_when_done": True}]


OLD_KIT = {"wear": ["Chlorophyte Helmet", "Chlorophyte Plate Mail", "Chlorophyte Greaves", "Lightning Boots", "Angel Wings",
                    "Ranger Emblem", "Cross Necklace", "Philosopher's Stone"], "life_max": 500, "life": 500,
           "items": [{"name": "Venus Magnum"}, {"name": "Chlorophyte Bullet", "count": 999},
                     {"name": "Greater Healing Potion", "count": 20}, {"name": "Lihzahrd Power Cell", "count": 1},
                     {"name": "Wood Platform", "count": 200}]}
LAMP_FIRE = [{"name": "Heart Lamp", "seconds": 600}, {"name": "Cozy Fire", "seconds": 600}]
def MORE(*items):
    return {"items": ITEMS + list(items)}


GL = {"weapon": "Grenade Launcher", "ammo": "Rocket I"}
GL_ITEMS = MORE({"name": "Grenade Launcher"}, {"name": "Rocket I", "count": 999})
OLD_BUFFS = [{"name": n, "seconds": 480} for n in ("Ironskin", "Regeneration", "Endurance", "Swiftness", "Wrath",
                                                  "Heart Lamp", "Cozy Fire", "Lifeforce", "Rage")]
NO_FISH = [b for b in OLD_BUFFS if b["name"] not in ("Endurance", "Lifeforce", "Rage", "Wrath")]
GOD = {"god": True, "no_spawns": True}
NO_WINGS = {"wear": [w for w in WEAR if w != "Harpy Wings"]}
VM = {"weapon": "Venus Magnum", "ammo": "Chlorophyte Bullet"}

# (label, ammo, strategy, row height or 0 = the floor, extra attack params[, extra setup][, repeat])
ROUNDS = {
    "207-golem-real-kit.json": ("floor vs platform row 28", [
        ("(a1) floor, Cursed, kite 28", "Cursed Arrow", "kite", 0, {}),
        ("(a2) floor, Unholy, kite 28", "Unholy Arrow", "kite", 0, {}),
        ("(b1) row 28 via ladder, Cursed, auto hands_first", "Cursed Arrow", "auto", ROW, {"target_part": "hands_first"}),
        ("(b2) row 28 via ladder, Unholy, auto hands_first", "Unholy Arrow", "auto", ROW, {"target_part": "hands_first"}),
        ("(b3) row 28 via ladder, Cursed, kite 28", "Cursed Arrow", "kite", ROW, {}),
    ]),
    # The fists' punch turns back 700 px (~44 tiles) from their home beside the body: a higher row / a wider kite.
    "208-golem-real-kit-high-row.json": ("higher rows and wider kites", [
        ("(c1) row 28, Unholy, kite 44", "Unholy Arrow", "kite", ROW, {"keep_distance": 44}),
        ("(c2) row 40, Unholy, auto hands_first", "Unholy Arrow", "auto", 40, {"target_part": "hands_first"}),
        ("(c3) row 40, Unholy, kite 40", "Unholy Arrow", "kite", 40, {"keep_distance": 40}),
        ("(c4) row 44, Unholy, auto", "Unholy Arrow", "auto", 44, {}),
        ("(c5) row 44, Unholy, kite 44", "Unholy Arrow", "kite", 44, {"keep_distance": 44}),
    ]),
    # God mode, no spawns, 2 runs each: hits per fight by source, real kit vs the older plan's kit on this build.
    "209-golem-real-kit-god-probe.json": ("god-mode probes", [
        ("(g1) real kit, row 28, auto", "Unholy Arrow", "auto", ROW, {}, GOD),
        ("(g2) real kit, row 28, auto hands_first", "Unholy Arrow", "auto", ROW, {"target_part": "hands_first"}, GOD),
        ("(g3) older plan's kit (VM + Chloro), row 28, auto hands_first", "", "auto", ROW,
         VM | {"target_part": "hands_first"}, GOD | OLD_KIT),
        ("(g4) real kit, row 28, hold", "Unholy Arrow", "hold", ROW, {}, GOD),
    ], 2),
    # g4 (hold) took about half the damage per second of g1 (auto): mortal runs with hold.
    "210-golem-real-kit-hold.json": ("hold", [
        ("(h1) row 28, Unholy, hold", "Unholy Arrow", "hold", ROW, {}),
        ("(h2) row 28, Cursed, hold", "Cursed Arrow", "hold", ROW, {}),
        ("(h3) row 28, Unholy, hold, + Heart Lamp + Cozy Fire", "Unholy Arrow", "hold", ROW, {}, {"buffs": BUFFS + LAMP_FIRE}),
        ("(h4) floor, Unholy, hold", "Unholy Arrow", "hold", 0, {}),
        ("(h5) row 28, Chlorophyte Arrows (13 bars), hold", "Chlorophyte Arrow", "hold", ROW, {},
         {"items": ITEMS + [{"name": "Chlorophyte Arrow", "count": 1950}]}),
    ]),
    # God mode, no spawns: kill time per weapon with the real armour (the fight is a damage race).
    "212-golem-real-kit-weapons-god.json": ("weapon kill times, god mode", [
        ("(w1) Hallowed Repeater + Unholy", "Unholy Arrow", "hold", ROW, {}, GOD),
        ("(w2) Hallowed Repeater + Chlorophyte Arrow", "Chlorophyte Arrow", "hold", ROW, {}, GOD | MORE(
            {"name": "Chlorophyte Arrow", "count": 1950})),
        ("(w3) Chlorophyte Shotbow + Unholy (18 bars)", "", "hold", ROW, {"weapon": "Chlorophyte Shotbow", "ammo": "Unholy Arrow"},
         GOD | MORE({"name": "Chlorophyte Shotbow"})),
        ("(w4) Grenade Launcher + Rocket I (Cyborg)", "", "hold", ROW, {"weapon": "Grenade Launcher", "ammo": "Rocket I"},
         GOD | GL_ITEMS),
        ("(w5) Megashark + Chlorophyte Bullet", "", "hold", ROW, {"weapon": "Megashark", "ammo": "Chlorophyte Bullet"},
         GOD | MORE({"name": "Megashark"}, {"name": "Chlorophyte Bullet", "count": 999}, {"name": "Chlorophyte Bullet", "count": 999})),
        ("(w6) Venus Magnum + Chlorophyte Bullet", "", "hold", ROW, VM,
         GOD | MORE({"name": "Venus Magnum"}, {"name": "Chlorophyte Bullet", "count": 999})),
    ], 1),
    # Mortal: did the temple spawns (Flying Snakes, Lihzahrds) triple the fist hits? (god probes without spawns: 0.15/s)
    "213-golem-real-kit-no-spawns.json": ("temple spawns off vs on", [
        ("(s1) row 28, Unholy, hold, no spawns", "Unholy Arrow", "hold", ROW, {}, {"no_spawns": True}),
        ("(s2) row 28, Unholy, auto, no spawns", "Unholy Arrow", "auto", ROW, {}, {"no_spawns": True}),
        ("(s3) god, row 28, Unholy, hold, spawns on", "Unholy Arrow", "hold", ROW, {}, {"god": True}),
        ("(s4) row 28, Grenade Launcher + Rocket I, hold", "", "hold", ROW, GL, GL_ITEMS),
        ("(s5) row 28, Grenade Launcher + Rocket I, hold, no spawns", "", "hold", ROW, GL, GL_ITEMS | {"no_spawns": True}),
    ]),
    # No ladder: the player is put on the row by a test teleport right after the summon (Golem then lands on the row
    # too, see 215).
    "214-golem-real-kit-no-ladder.json": ("row 28 without a ladder", [
        ("(t1) row 28 no ladder, Unholy, hold", "Unholy Arrow", "hold", ROW, {"ladder": False}),
        ("(t2) row 28 no ladder, Grenade Launcher + Rocket I, hold", "", "hold", ROW, GL | {"ladder": False}, GL_ITEMS),
        ("(t3) row 28 no ladder, Grenade Launcher + Rocket I, auto", "", "auto", ROW, GL | {"ladder": False}, GL_ITEMS),
        ("(t4) row 28 no ladder, Unholy, auto", "Unholy Arrow", "auto", ROW, {"ladder": False}),
        ("(t5) row 28 no ladder, Unholy, kite 12", "Unholy Arrow", "kite", ROW, {"ladder": False, "keep_distance": 12}),
        ("(t6) row 28 no ladder, Unholy, fly_kite 20", "Unholy Arrow", "fly_kite", ROW, {"ladder": False, "keep_distance": 20}),
        ("(t7) row 28 no ladder, Unholy, flee_and_shoot", "Unholy Arrow", "flee_and_shoot", ROW, {"ladder": False}),
    ]),
    # The teleport rows (214) had Golem on the row: it spawns a third of the way down from the room's ceiling
    # (decompiled NPC.SpawnOnPlayer: 34 rows up in a 50-tall room, above the row) and falls through platforms only
    # while it is above the player, so with the player already on the row it lands there. (The ladder climb takes ~8 s:
    # Golem is on the floor by then.) Here the player stays on the floor until Golem has landed (4 s), then the teleport.
    "215-golem-real-kit-row-after-landing.json": ("row 28, Golem kept on the floor", [
        ("(v1) row 28, Golem on the floor, Unholy, hold", "Unholy Arrow", "hold", ROW, {"ladder": False, "settle": 4}),
        ("(v2) row 28, Golem on the floor, Unholy, auto", "Unholy Arrow", "auto", ROW, {"ladder": False, "settle": 4}),
        ("(v3) row 28, Golem on the floor, Unholy, kite 28", "Unholy Arrow", "kite", ROW, {"ladder": False, "settle": 4}),
        ("(v4) row 28, Golem on the floor, Cursed, auto", "Cursed Arrow", "auto", ROW, {"ladder": False, "settle": 4}),
        ("(v5) row 28, Golem on the floor, Unholy, auto hands_first", "Unholy Arrow", "auto", ROW,
         {"ladder": False, "settle": 4, "target_part": "hands_first"}),
    ]),
    # Which part of the older plan's kit makes the difference (same procedure: Golem kept on the floor, teleport).
    "216-golem-kit-split.json": ("kit split, row 28, Golem kept on the floor", [
        ("(k1) older plan's best kit: Chlorophyte + Angel Wings + Lightning Boots + emblem/stone, VM + Chloro, all buffs",
         "", "auto", ROW, VM | {"ladder": False, "settle": 4, "target_part": "hands_first"}, OLD_KIT | {"buffs": OLD_BUFFS}),
        ("(k2) real armour and accessories, Venus Magnum + Chlorophyte Bullets", "", "auto", ROW,
         VM | {"ladder": False, "settle": 4, "target_part": "hands_first"}, MORE({"name": "Venus Magnum"}, {"name": "Chlorophyte Bullet", "count": 999})),
        ("(k3) older plan's armour/accessories/buffs, Hallowed Repeater + Unholy", "Unholy Arrow", "auto", ROW,
         {"ladder": False, "settle": 4}, {"wear": OLD_KIT["wear"], "life_max": 500, "life": 500, "buffs": OLD_BUFFS}),
        ("(k4) real armour and accessories + all the older plan's buffs, VM + Chloro", "", "auto", ROW,
         VM | {"ladder": False, "settle": 4, "target_part": "hands_first"},
         MORE({"name": "Venus Magnum"}, {"name": "Chlorophyte Bullet", "count": 999}) | {"buffs": OLD_BUFFS}),
        ("(k5) older plan's kit without the fish potions (Endurance, Lifeforce, Rage, Wrath)", "", "auto", ROW,
         VM | {"ladder": False, "settle": 4, "target_part": "hands_first"}, OLD_KIT | {"buffs": NO_FISH}),
        ("(k6) as k5 at 420 life", "", "auto", ROW, VM | {"ladder": False, "settle": 4, "target_part": "hands_first"},
         OLD_KIT | {"buffs": NO_FISH, "life_max": 420, "life": 420}),
    ]),
    # Fist dodging (the real kit loses to the fists: ~15 punches a fight land, almost all while airborne and slow).
    "217-golem-fist-dodge.json": ("fist dodging, row 28, Golem kept on the floor", [
        ("(f1) real kit, auto", "Unholy Arrow", "auto", ROW, {"ladder": False, "settle": 4}),
        ("(f2) no wings, auto", "Unholy Arrow", "auto", ROW, {"ladder": False, "settle": 4}, NO_WINGS),
        ("(f3) no wings, kite 28", "Unholy Arrow", "kite", ROW, {"ladder": False, "settle": 4}, NO_WINGS),
        ("(f4) no wings, hold", "Unholy Arrow", "hold", ROW, {"ladder": False, "settle": 4}, NO_WINGS),
        ("(f5) real kit, auto hands_first", "Unholy Arrow", "auto", ROW, {"ladder": False, "settle": 4, "target_part": "hands_first"}),
        ("(f6) real kit, kite 28 hands_first", "Unholy Arrow", "kite", ROW, {"ladder": False, "settle": 4, "target_part": "hands_first"}),
        ("(f7) real kit, Cursed, auto hands_first", "Cursed Arrow", "auto", ROW, {"ladder": False, "settle": 4, "target_part": "hands_first"}),
        ("(f8) god, real kit, auto hands_first (kill time)", "Unholy Arrow", "auto", ROW,
         {"ladder": False, "settle": 4, "target_part": "hands_first"}, GOD),
        ("(f9) god, real kit, auto (kill time)", "Unholy Arrow", "auto", ROW, {"ladder": False, "settle": 4}, GOD),
        ("(f10) real kit, auto hands_first keep 20", "Unholy Arrow", "auto", ROW,
         {"ladder": False, "settle": 4, "target_part": "hands_first", "keep_distance": 20}),
        ("(f11) real kit, kite 40 hands_first", "Unholy Arrow", "kite", ROW,
         {"ladder": False, "settle": 4, "target_part": "hands_first", "keep_distance": 40}),
        # One kit piece at a time on top of the real kit (with the fist dodge).
        ("(m1) + Venus Magnum + Chlorophyte Bullets", "", "auto", ROW,
         VM | {"ladder": False, "settle": 4, "target_part": "hands_first"},
         MORE({"name": "Venus Magnum"}, {"name": "Chlorophyte Bullet", "count": 999}, {"name": "Chlorophyte Bullet", "count": 999})),
        ("(m4) + Venus Magnum + Chlorophyte Bullets, climbed the ladder (no teleport)", "", "auto", ROW,
         VM | {"target_part": "hands_first"},
         MORE({"name": "Venus Magnum"}, {"name": "Chlorophyte Bullet", "count": 999}, {"name": "Chlorophyte Bullet", "count": 999})),
        # The ladder by the altar let Golem hop up it onto the row under the player (m4: body hits, 1 of 5): a ladder
        # against the west wall, and the fight's arena kept 10 tiles clear of it.
        ("(m5) + Venus Magnum + Chlorophyte Bullets, ladder at the west wall, arena clear of it", "", "auto", ROW,
         VM | {"target_part": "hands_first", "ladder": (2, 5), "arena": {"x1": 15, "x2": W - 3}},
         MORE({"name": "Venus Magnum"}, {"name": "Chlorophyte Bullet", "count": 999}, {"name": "Chlorophyte Bullet", "count": 999})),
        ("(m2) + 500 life", "Unholy Arrow", "auto", ROW, {"ladder": False, "settle": 4, "target_part": "hands_first"},
         {"life_max": 500, "life": 500}),
        ("(m3) + Chlorophyte armour", "Unholy Arrow", "auto", ROW, {"ladder": False, "settle": 4, "target_part": "hands_first"},
         {"wear": OLD_KIT["wear"][:3] + WEAR[3:]}),
    ]),
}

for fname, (what, variants, *rep) in ROUNDS.items():
    first = variants[0]
    scenario = {
        "name": f"Golem with the real kit in a vanilla-sized {W}x{H} altar room ({what}), natural spawns",
        "why": "Real-kit Golem plan (generated by scripts/engine-test/gen-golem-real-kit.py); results: docs/bosses/golem.md "
               "'Plan with the real kit (2026-12)'.",
        "anchor": {"dx": -1500, "below_surface": 300},
        "terrain": TERRAIN,
        "report": True,
        "setup": {"clear_hostiles": True, "clear_items": True, "x": ALTAR_X - 6, "y": -1, "clear_inventory": True,
                  "life_max": 420, "life": 420, "mana_max": 60, "mana": 60, "hook": "Dual Hook", "clear_buffs": True,
                  "time": "noon", "hardmode": True, "downed_plantera": True, "god": False, "no_spawns": False,
                  "screen": {"width": 1363, "height": 1360}, "wear": WEAR, "items": ITEMS, "buffs": BUFFS,
                  "reveal_map": {"x1": -111, "y1": -111, "x2": W + 111, "y2": 56}},
        "settle_s": 0.5,
        "steps": attack(*first[1:4], **first[4]),
        "expect": {"alive": True},
        "bench_items": ["Cursed Arrow", "Unholy Arrow", "Chlorophyte Arrow", "Greater Healing Potion", "Healing Potion"],
        "benchmark": {"repeat": rep[0] if rep else 5, "variants": [
            {"label": v[0], "setup": ({"place_tiles": row_tiles(v[3], v[4].get("ladder", True))}
                                      if v[3] else {})
             | (v[5] if len(v) > 5 else {}),
             "steps": attack(*v[1:4], **v[4])} for v in variants]},
    }
    with open(os.path.join(out, fname), "w") as f:
        json.dump(scenario, f, indent=1)
        f.write("\n")
    print("wrote", fname)
