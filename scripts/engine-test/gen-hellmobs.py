# Generates scenarios/145-hellmobs-*.json: python3 scripts/engine-test/gen-hellmobs.py scripts/engine-test/scenarios
import json, copy, sys
OUT = sys.argv[1]

def shell(bridge_from=-33):
    t = [{"x1": -64, "y1": -40, "x2": 64, "y2": 20, "tile": "LihzahrdBrick"},
         {"x1": -62, "y1": -38, "x2": 62, "y2": 18, "clear": True}]
    return t

# Clutter as in the real Underworld: stalactites, ash hills and a low overhang block the line of sight (Burning
# Spheres and Demon Sickles still come through).
def clutter(hill_x):
    return [{"x1": -18, "y1": -38, "x2": -16, "y2": -5, "tile": "Ash"},
            {"x1": 16, "y1": -38, "x2": 18, "y2": -5, "tile": "Ash"},
            {"x1": -8, "y1": -9, "x2": 8, "y2": -8, "tile": "Ash"},
            {"x1": -hill_x - 8, "y1": -6, "x2": -hill_x, "y2": 0, "tile": "Ash"},
            {"x1": hill_x, "y1": -6, "x2": hill_x + 8, "y2": 0, "tile": "Ash"}]

def open_floor():
    return shell() + [{"x1": -62, "y1": 1, "x2": 62, "y2": 18, "tile": "Ash"}] + clutter(36)

def bridge(bfrom=-33, bto=33):
    t = shell() + [{"x1": -62, "y1": 1, "x2": -34, "y2": 18, "tile": "Ash"},
                   {"x1": 34, "y1": 1, "x2": 62, "y2": 18, "tile": "Ash"},
                   {"x1": -33, "y1": 4, "x2": 33, "y2": 18, "liquid": "lava"}]
    t.append({"x1": bfrom, "y1": 1, "x2": bto, "y2": 1, "tile": "Stone"})
    return t + clutter(40)

KIT = {
    "clear_hostiles": True, "clear_items": True, "no_spawns": True,
    "clear_inventory": True,
    "items": [{"name": "Musket"}, {"name": "Bee Keeper"}, {"name": "Platinum Bow"}, {"name": "Nightmare Pickaxe"},
              {"name": "Musket Ball", "count": 600}, {"name": "Hellfire Arrow", "count": 300},
              {"name": "Lesser Healing Potion", "count": 15}, {"name": "Healing Potion", "count": 5},
              {"name": "Stone Block", "count": 400}, {"name": "Wood Platform", "count": 60},
              {"name": "Torch", "count": 50}, {"name": "Rope", "count": 100}],
    "wear": ["Gold Helmet", "Gold Chainmail", "Gold Greaves", "Hermes Boots", "Cloud in a Bottle"],
    "hook": "Grappling Hook",
    "life_max": 400, "life": 400, "clear_buffs": True, "time": "noon", "god": False,
}

REFLEX = {"method": "set_reflexes", "params": {"auto_defend": True, "quick_heal_threshold": 0.5, "weapon": "Musket",
          "ammo": "Musket Ball", "fallback_weapon": "Bee Keeper"}}

def S(*npcs):
    return [{"npc": n, "x": x, "y": y} for (n, x, y) in npcs]

# Waves at t = 0, 40, 80 s; the run lasts 130 s.
WAVES = {
    "imps": [S(("Fire Imp", -46, 0), ("Fire Imp", 46, 0)), S(("Fire Imp", -22, 0)), S(("Fire Imp", 46, 0), ("Fire Imp", -46, 0))],
    "demons": [S(("Demon", -26, -12)), S(("Demon", 26, -12), ("Voodoo Demon", -30, -16)), S(("Demon", -26, -12), ("Demon", 28, -10))],
    "hellbats": [S(("Hellbat", 20, -8), ("Hellbat", -20, -8)), S(("Hellbat", -22, -10), ("Hellbat", 22, -6)), S(("Hellbat", 20, -8), ("Hellbat", -12, -12))],
    "mixed": [S(("Hellbat", 20, -8), ("Demon", -26, -12), ("Fire Imp", 46, 0)),
              S(("Fire Imp", -46, 0), ("Demon", 26, -12), ("Hellbat", -20, -8)),
              S(("BoneSerpentHead", 10, -20), ("Fire Imp", 46, 0), ("Hellbat", 20, -8))],
}
# Imps: waves at 0/40/80 s, 130 s a run; the others 0/30/60 s, 90 s (test instances share the CPU: ~4x speed).
def timing(kind):
    return (40, 50) if kind == "imps" else (30, 30)

def wave_steps(kind, keep_task):
    steps = []
    WAVE_GAP, TAIL = timing(kind)
    for i, w in enumerate(WAVES[kind]):
        p = {"spawn": w}
        if keep_task: p["keep_task"] = True
        steps.append({"method": "dev_setup", "params": p, "wait": False})
        dur = WAVE_GAP if i < len(WAVES[kind]) - 1 else TAIL
        if keep_task:
            steps.append({"await": "time", "timeout_s": dur})
        else:
            steps.append({"method": "wait", "params": {"seconds": dur}, "timeout_s": dur + 10})
    return steps

BOW = {"method": "set_reflexes", "params": {"auto_defend": True, "quick_heal_threshold": 0.5, "weapon": "Platinum Bow",
       "ammo": "Hellfire Arrow", "fallback_weapon": "Musket"}}

def scenario(kind, where, doing, weapon="musket"):
    if where == "open":
        terrain, x = open_floor(), -1
    elif doing == "build":
        terrain, x = bridge(-33, -6), -10
    else:
        terrain, x = bridge(), -1
    setup = dict(copy.deepcopy(KIT), x=x, y=0)
    steps = [BOW if weapon == "bow" else REFLEX]
    if doing == "build":
        steps.append({"method": "build_platforms", "params": {"x1": -5, "x2": 33, "y": 1, "item": "Stone Block"}, "wait": False})
        steps += wave_steps(kind, True)
    else:
        steps += wave_steps(kind, False)
    label = f"{kind} {where} {doing}" + (" hellfire bow" if weapon == "bow" else "")
    return {
        "name": f"Underworld hostiles: {label} (real kit: 400 life, 18 def, Musket auto-defend, Hermes + Cloud, hook; waves at {timing(kind)[0] * 0}/{timing(kind)[0]}/{2 * timing(kind)[0]} s, {2 * timing(kind)[0] + timing(kind)[1]} s)",
        "why": "user: 'the bot still has a hard time with the hostile mobs in hell (Fire Imp fireballs reach it a lot; Demons too)'; real death: Burning Sphere + Fire Imp hits on a stone bridge, then lava. Hits by source, shots hit/near, seen→dead per kind, lava entries.",
        "anchor": {"above_bottom": 150},
        "terrain": terrain,
        "setup": setup,
        "settle_s": 1,
        "report": True,
        "bench_all_kills": True,
        "benchmark": {"repeat": 5, "variants": [{"label": label}]},
        "steps": steps,
        "expect": {"alive": True},
    }

for kind in WAVES:
    for where, doing in [("open", "idle"), ("bridge", "idle"), ("bridge", "build")]:
        sc = scenario(kind, where, doing)
        fn = f"{OUT}/145-hellmobs-{kind}-{where}-{doing}.json"
        json.dump(sc, open(fn, "w"), indent=1)
        print(fn)
# The Platinum Bow with Hellfire Arrows (their blast hits several Bone Serpent segments) against the mixed waves.
sc = scenario("mixed", "open", "idle", "bow")
sc["name"] = sc["name"].replace("Musket auto-defend", "Platinum Bow + Hellfire Arrow auto-defend")
fn = f"{OUT}/145-hellmobs-mixed-open-idle-hellfire-bow.json"
json.dump(sc, open(fn, "w"), indent=1)
print(fn)
