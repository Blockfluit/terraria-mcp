# Generates scenarios/140-lava-bridge-*.json (docs/FAST-DEV.md). Usage: python3 scripts/engine-test/gen-lava-bridge.py scripts/engine-test/scenarios
import json, sys
out = sys.argv[1]
KIT_ITEMS = [{"name": "Musket"}, {"name": "Nightmare Pickaxe"}, {"name": "Musket Ball", "count": 999},
             {"name": "Lesser Healing Potion", "count": 30}, {"name": "Stone Block", "count": 999}]
WEAR = ["Ancient Gold Helmet", "Ancient Shadow Scalemail", "Ancient Shadow Greaves", "Shackle", "Hermes Boots", "Aglet", "Cloud in a Bottle"]

def terrain(shore, shallow=False):
    t = [
        {"x1": -64, "y1": -42, "x2": 124, "y2": -40, "tile": "LihzahrdBrick"},
        {"x1": -64, "y1": 44, "x2": 124, "y2": 46, "tile": "LihzahrdBrick"},
        {"x1": -64, "y1": -39, "x2": -62, "y2": 43, "tile": "LihzahrdBrick"},
        {"x1": 122, "y1": -39, "x2": 124, "y2": 43, "tile": "LihzahrdBrick"},
        {"x1": -61, "y1": -39, "x2": 121, "y2": 43, "clear": True},
        {"x1": -61, "y1": 36, "x2": 121, "y2": 43, "tile": "Ash"},
        {"x1": -61, "y1": 16, "x2": 121, "y2": 35, "liquid": "lava"} if not shallow else {"x1": -61, "y1": 16, "x2": 121, "y2": 22, "liquid": "lava"},
        # east bank (start) and west bank: sheer walls from the bridge row down into the lava
        {"x1": 90, "y1": 0, "x2": 121, "y2": 35, "tile": "Ash"},
        {"x1": -61, "y1": 0, "x2": -30, "y2": 35, "tile": "Ash"},
        # the bridge already built from the east bank to x 30 (1 row of stone)
        {"x1": 30, "y1": 0, "x2": 89, "y2": 0, "tile": "Stone"},
    ]
    if shallow:
        t.insert(6, {"x1": -61, "y1": 23, "x2": 121, "y2": 35, "tile": "Ash"})
    if shore:
        # a low ash shore in the pit, 8 tiles west of the fall: top at row 15 (one row over the lava surface)
        t.append({"x1": -6, "y1": 15, "x2": 8, "y2": 35, "tile": "Ash"})
    return t

def base(name, why, shore=False, shallow=False):
    return {
        "name": name, "why": why,
        "anchor": {"dx": 0, "above_bottom": 110},
        "terrain": terrain(shore, shallow),
        "setup": {
            "clear_hostiles": True, "clear_items": True, "no_spawns": True, "forget_map": True,
            "x": 32, "y": -1, "clear_inventory": True, "items": KIT_ITEMS, "wear": WEAR, "hook": "Grappling Hook",
            "life_max": 400, "life": 400, "clear_buffs": True, "god": False, "hardmode": False,
            "despawn": ["Guide", "Wall of Flesh"],
        },
        "settle_s": 1,
    }

REFLEX = {"method": "set_reflexes", "params": {"auto_defend": True, "weapon": "Musket", "ammo": "Musket Ball",
          "quick_heal_threshold": 0.75, "auto_pickup": {"enabled": False}}, "wait": False}
BUILD = {"method": "build_platforms", "params": {"x1": -29, "x2": 29, "y": 0, "item": "Stone Block", "clear_above": 3}, "wait": False}

# 1. forced fall off the bridge tip into the lava pit while build_platforms runs (teleport 4 tiles past the tip)
def fall(label_shore):
    s = base("lava pit 16 rows under a 1-row stone bridge: knocked off the tip while building (teleported into the air past the tip) - the grapple rescue / lava escape must get out, no death",
             "instance-0 death 'Bot likes to play in magma': knocked off the WoF bridge into a lava pool ~16 rows below, 5 lava touches of 71 without getting out (400 life, no Obsidian Skin)",
             shore=label_shore)
    s["report"] = True
    s["steps"] = [REFLEX, BUILD, {"await": "time", "timeout_s": 1},
                  {"method": "dev_setup", "params": {"x": 16, "y": -2}, "wait": False},
                  {"method": "wait", "params": {"seconds": 15}, "timeout_s": 25}]
    s["expect"] = {"alive": True}
    vs = [{"label": "hook"}, {"label": "no hook", "setup": {"hook": "none"}}]
    s["benchmark"] = {"repeat": 5, "variants": vs}
    return s

# 2. natural fight while building: Fire Imps + Bone Serpent + Underworld spawns
def fight():
    s = base("building a stone bridge 16 rows over a lava pit with Fire Imps and a Bone Serpent about (natural Underworld spawns): no knock-off into the lava, no death",
             "instance-0 death 'Bot likes to play in magma': hits by a Bone Serpent, a Burning Sphere and a Fire Imp, then 5 lava touches")
    s["setup"]["no_spawns"] = False
    s["setup"]["spawn"] = [{"npc": "Fire Imp", "x": 10, "y": -8}, {"npc": "Fire Imp", "x": 50, "y": -10},
                           {"npc": "BoneSerpentHead", "x": 20, "y": 25}]
    s["report"] = True
    b = dict(BUILD); b = {"method": "build_platforms", "params": BUILD["params"], "timeout_s": 150}
    s["steps"] = [REFLEX, b, {"method": "wait", "params": {"seconds": 10}, "timeout_s": 20}]
    s["expect"] = {"alive": True}
    s["benchmark"] = {"repeat": 5, "variants": [{"label": "hook"}, {"label": "no hook", "setup": {"hook": "none"}}]}
    return s

def shallow():
    s = base("a 7-row lava pool 16 rows under a 1-row stone bridge, no grappling hook: knocked off the tip while building - jump off the pool's bottom and stand on a placed block (no shore) / walk to the shore, no death",
             "instance-0 death 'Bot likes to play in magma': the body jumped between rows 2271 and 2278 of a pool for 5 lava touches without getting out (no swimming in vanilla: a body sinks and only jumps off the bottom)",
             shore=False, shallow=True)
    s["setup"]["hook"] = "none"
    s["report"] = True
    s["steps"] = [REFLEX, BUILD, {"await": "time", "timeout_s": 1},
                  {"method": "dev_setup", "params": {"x": 16, "y": -2}, "wait": False},
                  {"method": "wait", "params": {"seconds": 15}, "timeout_s": 25}]
    s["expect"] = {"alive": True}
    shore_tiles = [{"x1": -6, "y1": 15, "x2": 8, "y2": 22, "tile": "Ash"}]
    s["benchmark"] = {"repeat": 5, "variants": [{"label": "no shore"}, {"label": "shore 8 tiles away", "setup": {"place_tiles": shore_tiles}}]}
    return s

def pit19():
    s = fall(False)
    s["name"] = ("lava pool 19 rows under a 1-row stone bridge (the real geometry: bridge y2252, death at y2271-2278), a low ash bank level with "
                 "the lava's surface 8 tiles away: knocked off the tip while building - the grapple rescue hooks the bridge (or a wall above the "
                 "lava), never the bank at the surface; no death")
    s["why"] = ("instance-0 death 'Bot likes to play in magma': knocked off near the tip by a Fire Imp / Burning Sphere, fell ~19 rows into "
                "lava; 'grappling the bridge at (3957,2271)' aimed at a tile at the lava's surface (inLava), 5 lava touches of 71")
    t = s["terrain"]
    for e in t:
        if e.get("liquid") == "lava": e["y1"] = 19
    t.append({"x1": -6, "y1": 19, "x2": 8, "y2": 35, "tile": "Ash"})
    s["benchmark"] = {"repeat": 5, "variants": [{"label": "hook"}]}
    return s

files = {
    "140-lava-bridge-fall-pit-19.json": pit19(),
    "140-lava-bridge-fall-shallow.json": shallow(),
    "140-lava-bridge-fall-pit.json": fall(False),
    "140-lava-bridge-build-imps-serpent.json": fight(),
}
for f, s in files.items():
    json.dump(s, open(f"{out}/{f}", "w"), indent=1)
    print(f)
