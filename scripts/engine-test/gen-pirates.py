# Generates scenarios/19[0-3]-pirates-*.json: python3 scripts/engine-test/gen-pirates.py scripts/engine-test/scenarios
# A Hardmode Pirate Invasion that has already arrived over the world spawn (dev_setup invasion "pirates"), fought with
# the real character's kit (400 life, defense 41, Musket / Hel-Fire / Platinum Bow, potions; see docs/playbooks/invasions.md).
# The arena is a 400-wide stone floor in the sky above the spawn: invasion pirates spawn on solid ground near the player
# off screen and walk in, Parrots fly in. Every variant runs ROUNDS rounds of attack (60 s each, stop when done).
import json, copy, sys
OUT = sys.argv[1]
ROUNDS = 8

TERRAIN = [{"x1": -210, "y1": -60, "x2": 210, "y2": 10, "clear": True},
           {"x1": -200, "y1": 1, "x2": 200, "y2": 3, "tile": "Stone"}]

KIT = {
    "clear_hostiles": True, "clear_items": True, "no_spawns": False, "x": 0, "y": 0,
    "clear_inventory": True,
    "items": [{"name": "Musket"}, {"name": "Hel-Fire"}, {"name": "Platinum Bow"}, {"name": "Cobalt Pickaxe"},
              {"name": "Musket Ball", "count": 1800}, {"name": "Hellfire Arrow", "count": 152},
              {"name": "Jester's Arrow", "count": 40}, {"name": "Unholy Arrow", "count": 76},
              {"name": "Grenade", "count": 12}, {"name": "Bomb", "count": 36},
              {"name": "Healing Potion", "count": 7}, {"name": "Lesser Healing Potion", "count": 67},
              {"name": "Bottled Honey", "count": 15},
              {"name": "Stone Block", "count": 300}, {"name": "Wood Platform", "count": 60}, {"name": "Torch", "count": 30}],
    "wear": ["Cobalt Helmet", "Titanium Breastplate", "Titanium Leggings", "Hermes Boots", "Cloud in a Bottle",
             "Star Cloak", "Cross Necklace"],
    "hook": "Grappling Hook",
    "life_max": 400, "life": 400, "clear_buffs": True, "time": "8:00", "god": False, "hardmode": True,
    "invasion": "pirates",
}

def reflex(weapon="Musket", ammo="Musket Ball", extra=None):
    p = {"auto_defend": True, "quick_heal_threshold": 0.5, "weapon": weapon, "ammo": ammo, "emergency_item": ""}
    p.update(extra or {})
    return {"method": "set_reflexes", "params": p, "timeout_s": 5}

def rounds(attack, n=ROUNDS, gap=3):
    s = []
    for _ in range(n):
        s.append({"method": "attack", "params": dict(attack), "run_s": 60, "stop_when_done": True, "may_fail": True})
        s.append({"method": "wait", "params": {"seconds": gap}, "timeout_s": 60})
    return s

def scenario(name, why, setup_extra=None, pre=None, attack=None, reflex_step=None, variants=None, body=None):
    setup = copy.deepcopy(KIT)
    for k, v in (setup_extra or {}).items():
        if k == "place_tiles":
            setup.setdefault("place_tiles", []).extend(v)
        elif k == "items":
            setup["items"] = setup["items"] + v
        else:
            setup[k] = v
    sc = {"name": name, "why": why, "anchor": {"dx": 0}, "terrain": TERRAIN, "report": True,
          "bench_items": ["Musket Ball", "Unholy Arrow", "Lesser Healing Potion", "Healing Potion", "Bottled Honey"],
          "setup": setup, "settle_s": 1, "expect": {"alive": True},
          "steps": [reflex_step or reflex()] + (pre or []) + (body if body is not None else rounds(attack or KITE))}
    if variants:
        sc["benchmark"] = {"repeat": 3, "variants": variants}
    else:
        sc["benchmark"] = {"repeat": 3, "variants": [{"label": "default"}]}
    return sc

KITE = {"target": "all", "strategy": "kite", "weapon": "Musket", "ammo": "Musket Ball", "radius": 40,
        "heal_below": 0.5, "retreat_below": 0}
HOLD = {"target": "all", "strategy": "hold", "weapon": "Musket", "ammo": "Musket Ball", "radius": 40,
        "heal_below": 0.5, "retreat_below": 0}

def box(bx, fy, windows=("left", "right"), floor_hole=False, inner_w=2, pillar=True):
    """A stone box: interior columns bx..bx+inner_w-1, rows fy-2..fy (the body's 3 rows, feet on row fy), walls one tile
    thick, on a 1-wide stone pillar down to the arena floor. Windows: 1 tile in a side wall at the body's middle row
    (left/right), or at the feet row (left_low/right_low)."""
    x1, x2 = bx - 1, bx + inner_w
    t = [{"x1": x1, "y1": fy - 3, "x2": x2, "y2": fy + 1, "tile": "Stone"},
         {"x1": bx, "y1": fy - 2, "x2": bx + inner_w - 1, "y2": fy, "clear": True}]
    if pillar:
        t.append({"x1": bx, "y1": fy + 2, "x2": bx, "y2": 0, "tile": "Stone"})
    for w in windows:
        col = x1 if w.startswith("left") else x2
        row = fy if w.endswith("_low") else fy - 2 if w.endswith("_high") else fy - 1
        t.append({"x1": col, "y1": row, "x2": col, "y2": row, "clear": True})
    if floor_hole:
        t.append({"x1": bx, "y1": fy + 1, "x2": bx, "y2": fy + 1, "clear": True})
    return t

def write(fname, sc):
    with open(f"{OUT}/{fname}", "w") as f:
        json.dump(sc, f, indent=1)
        f.write("\n")

GRENADE_KITE = {k: v for k, v in KITE.items() if k not in ("weapon", "ammo")}
GRENADE_KITE["weapons"] = [{"weapon": "Grenade"}, {"weapon": "Musket", "ammo": "Musket Ball"}]

# (a) the approach that failed in the real town: attack all, kite on open ground.
write("190-pirates-open-kite.json", scenario(
    "Pirate Invasion, real kit, open floor: attack all (kite / hold / auto weapon)",
    "benchmark (a): the real character's kit against a Hardmode Pirate Invasion on open ground, 8 rounds of attack all "
    "(60 s each). In instance 0 the open-roof kite lost 440 life in 53 s to Deadeye volleys, Parrots and Crossbowers. "
    "Read deaths, invasion left %, damage taken.",
    variants=[{"label": "kite Musket"},
              {"label": "hold Musket", "params": {"strategy": "hold"}},
              {"label": "kite auto weapon", "params": {"weapon": "auto", "ammo": "auto"}},
              # (d) grenades on clumps first (never within 10 tiles), then the Musket.
              {"label": "kite Grenades then Musket", "steps": [reflex()] + rounds(GRENADE_KITE)}]))

# (b-pre) a stone box prebuilt by dev_setup: does a bunker work at all, and which windows? The 2x3 body box (as shelter
# builds it), 1-tile windows in both side walls. Ground: walkers come up to the wall at the window's height; raised:
# walkers can't reach, the low windows look down at the floor.
def turret(n=40, s=30):
    """Stand inside and let auto-defend shoot whatever it can hit (one wait per 30 s: cheap for the LLM)."""
    return [{"method": "wait", "params": {"seconds": s}, "timeout_s": s + 600} for _ in range(n)]

BOXES = [("ground box, windows mid", 0, box(0, 0, pillar=False)),
         ("ground box, windows low", 0, box(0, 0, windows=("left_low", "right_low"), pillar=False)),
         ("raised 3, windows low", -3, box(0, -3, windows=("left_low", "right_low"))),
         ("raised 13, windows low", -13, box(0, -13, windows=("left_low", "right_low")))]
VARS = [{"label": l, "setup": {"y": fy, "place_tiles": t}} for (l, fy, t) in BOXES]
write("191-pirates-bunker-prebuilt.json", scenario(
    "Pirate Invasion, real kit, prebuilt stone box: attack all hold rounds",
    "benchmark (b, prebuilt): a 2x3 stone box (the shelter box), 1-tile windows in both side walls; attack all hold "
    "(Musket) rounds from inside. Variants: on the ground (windows at the body's middle / feet row), raised on a "
    "1-wide pillar 3 or 13 up (feet-row windows).",
    attack=HOLD, body=rounds(HOLD, n=10, gap=20), variants=VARS))
write("192-pirates-bunker-turret.json", scenario(
    "Pirate Invasion, real kit, prebuilt stone box: wait with auto-defend (turret)",
    "benchmark (b, prebuilt): as 191 but the bot only waits (40 x 30 s) and auto-defend shoots what it can hit through "
    "the windows.", body=turret(), variants=VARS))

# (b) the bunker built by the bot itself on open ground: shelter box with window "sides" (1-tile windows left and right at
# the body's middle row), then turret waits. (c) the same with the regen buffs a Campfire and a Heart Lantern
# give (Cozy Fire, Heart Lamp: set by dev_setup here; in play, place them next to the box) and Bottled Honey.
BUILD = [{"method": "shelter", "params": {"mode": "box", "window": "sides", "item": "Stone Block"}, "timeout_s": 60}]
sc163 = scenario(
    "Pirate Invasion, real kit: the bot builds a 2x3 stone box with two windows, then waits as a turret",
    "benchmark (b/c): shelter box window sides (1-tile windows left and right at the body's middle row) on the open "
    "floor while the pirates arrive, then 40 x 30 s waits (20 game minutes) with auto-defend. Variants: Musket, the bow with Unholy Arrows "
    "(they pierce), Musket with the Campfire + Heart Lantern buffs (Cozy Fire, Heart Lamp).",
    pre=BUILD, body=turret(),
    variants=[{"label": "Musket"},
              {"label": "bow Unholy", "steps": [reflex("Platinum Bow", "Unholy Arrow")] + BUILD + turret()},
              {"label": "Musket + campfire/heart lantern",
               "setup": {"buffs": [{"name": "Campfire", "seconds": 1200}, {"name": "Heart Lamp", "seconds": 1200}]}}])
write("193-pirates-bunker-bot-built.json", sc163)

# Pass/fail: shelter window "sides" while a Pirate Invasion arrives on open ground (the bunker the playbook builds):
# a closed 2x3 stone box with 1-tile windows left and right of the body's middle row, about 8 blocks.
sc = scenario("shelter window sides: the invasion bunker on open ground",
              "pass/fail: shelter {mode: box, window: sides, item: Stone Block} on the 190 arena with a Pirate Invasion "
              "arriving: both windows open at the body's middle row (report.result.window.side sides, depth 1), at most 10 "
              "blocks; the runner's game seconds are the build time the playbook quotes.",
              body=[])
sc.pop("benchmark"); sc["report"] = False; sc.pop("bench_items")
sc["steps"] = [reflex(), BUILD[0]]
sc["print_result"] = True
sc["expect"] = {"alive": True, "task": "succeeded", "result": {"window.side": "sides", "window.depth": 1, "blocksUsed": "<=10"}}
write("194-pirates-shelter-sides.json", sc)
