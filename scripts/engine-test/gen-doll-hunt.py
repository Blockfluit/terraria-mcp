# Generates scenarios/151-doll-hunt-*.json: python3 scripts/engine-test/gen-doll-hunt.py scripts/engine-test/scenarios
# Optional: minutes per run (30), repeats (3), "all" = every measured variant (default: the KEEP set that is checked in).
# Voodoo Demon / Guide Voodoo Doll hunt variants (docs/playbooks/guide-voodoo-doll.md): 30 game minutes each with
# natural Underworld spawns and the real kit, inside a Lihzahrd Brick shell (1000 x 130) at the Underworld's height.
# Read per run: enemies killed (spawn throughput), "seen->dead" Voodoo Demon counts and Guide Voodoo Dolls gained.
import json, sys
OUT = sys.argv[1]
MINUTES = int(sys.argv[2]) if len(sys.argv) > 2 else 30
REPEAT = int(sys.argv[3]) if len(sys.argv) > 3 else 3
ALL = len(sys.argv) > 4 and sys.argv[4] == "all"
KEEP = {"stand-bridge", "stand-clutter", "walk1000-clutter", "hop300-open", "hop300-clutter", "walk-clutter-battle",
        "battle-candle"}

XR = 700  # the shell's right inner edge: 1000 tiles inside; wide() makes it 1500 for a 1400-tile bridge

def wide(build):
    global XR
    XR = 1200
    t = build()
    XR = 700
    return t

def shell():
    return [{"x1": -304, "y1": -88, "x2": XR + 4, "y2": -86, "tile": "LihzahrdBrick"},
            {"x1": -304, "y1": 46, "x2": XR + 4, "y2": 48, "tile": "LihzahrdBrick"},
            {"x1": -304, "y1": -85, "x2": -301, "y2": 45, "tile": "LihzahrdBrick"},
            {"x1": XR + 1, "y1": -85, "x2": XR + 4, "y2": 45, "tile": "LihzahrdBrick"},
            {"x1": -300, "y1": -85, "x2": XR, "y2": 45, "clear": True}]

def lava_sea(bridge_tile="Stone", lava_top=22):
    # A lava sea (ash bed under it) with one bridge row at y 0 from wall to wall; lava_top = rows below the bridge.
    return shell() + [{"x1": -300, "y1": lava_top + 14, "x2": XR, "y2": 45, "tile": "Ash"},
                      {"x1": -300, "y1": lava_top, "x2": XR, "y2": lava_top + 13, "liquid": "lava"},
                      {"x1": -300, "y1": 0, "x2": XR, "y2": 0, "tile": bridge_tile}]

def ash_floor():
    # A flat natural floor: ash from the feet row down, no lava at all (a long flat killing floor).
    return shell() + [{"x1": -300, "y1": 0, "x2": XR, "y2": 45, "tile": "Ash"}]

def ash_cavern():
    # As the real Underworld away from the lava: an ash floor, an ash ceiling 30 rows up and ash islands in between
    # (more spawn surfaces, but broken lines of sight).
    t = ash_floor() + [{"x1": -300, "y1": -85, "x2": XR, "y2": -31, "tile": "Ash"}]
    for x in range(-280, XR - 10, 45):
        t.append({"x1": x, "y1": -17, "x2": x + 14, "y2": -14, "tile": "Ash"})
    return t

def cluttered_sea(pockets=True, islands=True):
    # The real bridge runs through natural rock: an ash ceiling 14 rows over the bridge, ash islands above and below
    # it (ledges where Lava Slimes sit out of reach, ash for Bone Serpents) and pillars that break the line of sight.
    t = lava_sea() + [{"x1": -300, "y1": -85, "x2": XR, "y2": -15, "tile": "Ash"}]
    for x in range(-290, XR - 10, 60):
        t.append({"x1": x, "y1": -15, "x2": x + 20, "y2": -6, "tile": "Ash"})       # hanging rock over the bridge
        if islands:
            t.append({"x1": x + 30, "y1": 6, "x2": x + 48, "y2": 21, "tile": "Ash"})     # island under the bridge
        if pockets:
            t.append({"x1": x + 30, "y1": -40, "x2": x + 48, "y2": -16, "clear": True})  # closed cave in the ceiling
    return t

def kit(weapon_ammo=3996):
    return {
        "x": 200, "y": -1, "clear_hostiles": True, "clear_items": True, "clear_inventory": True, "clear_buffs": True,
        "items": [{"name": "Musket"}, {"name": "Platinum Bow"}, {"name": "Bee Keeper"}, {"name": "Light's Bane"},
                  {"name": "Nightmare Pickaxe"}, {"name": "Musket Ball", "count": weapon_ammo},
                  {"name": "Hellfire Arrow", "count": weapon_ammo}, {"name": "Lesser Healing Potion", "count": 150},
                  {"name": "Stone Block", "count": 200}],
        "wear": ["Ancient Gold Helmet", "Ancient Shadow Scalemail", "Ancient Shadow Greaves", "Shackle",
                 "Hermes Boots", "Aglet"],
        "hook": "Grappling Hook", "life_max": 400, "life": 400, "god": False, "hardmode": False, "no_spawns": False,
        # The Guide lives (VoodooGuard holds fire over lava as in the real game) but stands 490 tiles away at the
        # shell's wall: a town NPC within 120 tiles would cut the spawn rate (wiki: Underworld, 1 NPC: 72%).
        "despawn": ["Guide", "Wall of Flesh"], "spawn": [{"npc": "Guide", "x": -290, "y": -1}],
    }

def reflexes(weapon="Musket", ammo="Musket Ball"):
    return {"method": "set_reflexes", "params": {"auto_defend": True, "weapon": weapon, "ammo": ammo,
                                                 "quick_heal_threshold": 0.6}, "timeout_s": 2, "wait": False}

def stand():
    # timeout 240: a wait pauses while auto-defend fights, so with many enemies 60 s of waiting takes far longer.
    return [{"method": "wait", "params": {"seconds": 60}, "timeout_s": 240} for _ in range(MINUTES)]

def walk(x1=-200, x2=600):
    # 800-tile legs along the floor (the real sessions walked ~1000-tile legs), about 85 game s each: a leg ends when
    # it arrives (or after 120 s), so the run lasts about MINUTES; read the rates per game minute actually run.
    return [{"method": "move_to", "params": {"x": (x2 if i % 2 == 0 else x1), "y": -1, "tolerance": 3},
             "run_s": 120, "stop_when_done": True} for i in range(max(2, round(MINUTES * 60 / 85)))]

def hop(x1=-200, x2=600, stride=160, stand_s=45, start=None):
    # Stand stand_s, then move a stride on (out of the 120-tile box that keeps stuck enemies alive), there and back.
    xs = list(range(x1, x2 + 1, stride))
    xs = xs + xs[-2:0:-1]
    if start in xs:
        xs = xs[xs.index(start) + 1:] + xs[:xs.index(start) + 1]
    steps = []
    for i in range(max(2, round(MINUTES * 60 / (stand_s + 22)))):
        steps.append({"method": "move_to", "params": {"x": xs[i % len(xs)], "y": -1, "tolerance": 3},
                      "run_s": 60, "stop_when_done": True})
        steps.append({"method": "wait", "params": {"seconds": stand_s}, "timeout_s": 240})
    return steps

PICK = {"method": "pick_up_items", "params": {"items": ["Guide Voodoo Doll"]}, "timeout_s": 60, "may_fail": True}

def scenario(slug, name, why, terrain, steps, setup=None, weapon=("Musket", "Musket Ball"), above_bottom=110):
    s = kit()
    s.update(setup or {})
    sc = {"name": f"doll hunt: {name}, {MINUTES} game minutes", "why": why,
          "anchor": {"dx": 0, "above_bottom": above_bottom}, "terrain": terrain, "setup": s, "settle_s": 1,
          "steps": [reflexes(*weapon)] + steps + [PICK], "expect": {"alive": True}, "report": True,
          "bench_all_kills": True, "bench_items": ["Guide Voodoo Doll", "Musket Ball", "Hellfire Arrow",
                                                   "Lesser Healing Potion"],
          "benchmark": {"repeat": REPEAT, "variants": [{"label": slug}]}}
    if not ALL and slug not in KEEP:
        return
    with open(f"{OUT}/151-doll-hunt-{slug}.json", "w") as f:
        json.dump(sc, f, indent=1)
        f.write("\n")

BATTLE = {"buffs": [{"name": "Battle", "seconds": MINUTES * 60 + 120}]}
# A candle only stands on a table or platform: one bridge tile becomes a Wood Platform with the candle on it.
CANDLE = [{"x1": 203, "y1": 0, "x2": 203, "y2": 0, "tile": "Platforms"},
          {"x1": 203, "y1": -1, "x2": 203, "y2": -1, "tile": "WaterCandle"}]
BASE = "Natural spawns, 400 life, auto-defend; the Guide alive but 490 tiles away."

scenario("stand-bridge", "standing mid-bridge (stone, 22 over lava), Musket",
         "The baseline of the doll farm (scenario 138 without a Guide beside the player). " + BASE,
         lava_sea(), stand())
scenario("walk-bridge", "walking 800-tile legs along the stone bridge, Musket",
         "Does walking legs (the real sessions' method) see more Voodoo Demons than standing? " + BASE,
         lava_sea(), walk())
scenario("stand-ash", "standing on a flat ash floor (no lava), Musket",
         "A long flat natural killing floor instead of a bridge: every column is a spawn surface. " + BASE,
         ash_floor(), stand())
scenario("walk-ash", "walking 800-tile legs on a flat ash floor (no lava), Musket",
         "Walking the natural floor. " + BASE, ash_floor(), walk())
scenario("stand-cavern", "standing on an ash floor under an ash ceiling with islands, Musket",
         "Real Underworld land: more spawn surfaces, broken lines of sight. " + BASE, ash_cavern(), stand())
scenario("battle", "standing mid-bridge with a Battle Potion, Musket",
         "Battle Potion: wiki spawn rate x2, max spawns x2. " + BASE, lava_sea(), stand(), BATTLE)
scenario("candle", "standing mid-bridge beside a placed Water Candle, Musket",
         "Water Candle: wiki spawn rate x1.33, max spawns x1.5. " + BASE, lava_sea() + CANDLE, stand())
scenario("battle-candle", "standing mid-bridge with a Battle Potion beside a Water Candle, Musket",
         "Both stack (caps: rate 1/60, max spawns 15). " + BASE, lava_sea() + CANDLE, stand(), BATTLE)
scenario("walk-battle-candle", "walking legs past a Water Candle with a Battle Potion, Musket",
         "Both, walking 800-tile legs (the candle only counts near it). " + BASE, lava_sea() + CANDLE, walk(), BATTLE)
scenario("bow", "standing mid-bridge, Platinum Bow + Hellfire Arrows",
         "Kill speed: do faster/slower kills change the throughput (the mob cap frees sooner)? " + BASE,
         lava_sea(), stand(), weapon=("Platinum Bow", "Hellfire Arrow"))
scenario("platform-bridge", "standing mid-bridge made of Wood Platforms, Musket",
         "Do enemies spawn on a platform bridge (wiki: platforms copy the solid block found below them)? " + BASE,
         lava_sea("Platforms"), stand())
scenario("low-bridge", "standing mid-bridge 5 rows over the lava, Musket",
         "Bridge height: lava within 3 rows above a spawn tile blocks it; a low bridge keeps Lava Slimes in reach. "
         + BASE, lava_sea(lava_top=6), stand())
scenario("guide-near", "standing mid-bridge with the Guide 20 tiles away, Musket",
         "Scenario 138's set-up: a town NPC within 120 tiles (wiki: Underworld spawn rate x0.72). " + BASE,
         lava_sea(), stand(), {"spawn": [{"npc": "Guide", "x": 220, "y": -1}]})
scenario("stand-clutter", "standing on the bridge through cluttered rock (ceiling, islands), Musket",
         "The real bridge's surroundings: enemies spawn on ledges out of reach and fill the mob cap. " + BASE,
         cluttered_sea(), stand())
scenario("walk-clutter", "walking 800-tile legs on the bridge through cluttered rock, Musket",
         "Walking leaves stuck enemies behind (they despawn 12.5 s after leaving the 120x75 box). " + BASE,
         cluttered_sea(), walk())
scenario("no-guide", "standing mid-bridge with the Guide dead, Musket",
         "Do Voodoo Demons still spawn while the Guide is dead (no VoodooGuard hold either)? " + BASE,
         lava_sea(), stand(), {"spawn": []})
scenario("deep-148", "standing mid-bridge 148 rows above the world's bottom, Musket",
         "The real bridge's depth (38 rows higher than the other scenes, still inside the Underworld spawn band). "
         + BASE, lava_sea(), stand(), above_bottom=148)
scenario("walk-clutter-battle", "walking 800-tile legs through cluttered rock with a Battle Potion, Musket",
         "Does the Battle Potion still pay where stuck enemies fill the mob cap? " + BASE,
         cluttered_sea(), walk(), BATTLE)
scenario("hop-clutter", "cluttered rock: stand 45 s, move 160 tiles on, repeat, Musket",
         "Standing lets enemies come to the bridge; moving on drops the stuck ones (despawn after 12.5 s out of "
         "their 120x75 box). " + BASE, cluttered_sea(), hop())
scenario("stand-clutter-no-caves", "standing on the bridge under hanging rock without closed caves, Musket",
         "Which part of the clutter hurts: here the ceiling has no closed caves (islands and hanging rock stay). "
         + BASE, cluttered_sea(pockets=False), stand())
scenario("stand-clutter-caves-only", "standing on the bridge under a ceiling with closed caves, no islands, Musket",
         "Only the closed caves in the ceiling (no islands under the bridge). " + BASE,
         cluttered_sea(islands=False), stand())

# The whole 1400-tile bridge (a 1500-wide shell): hops of 300 tiles with 45 s stops, end to end and back, against
# walking 1000-tile legs without stopping, in the open and through cluttered rock.
for slug, what, build in (("open", "over an open lava sea", lava_sea), ("clutter", "through cluttered rock", cluttered_sea)):
    scenario(f"hop300-{slug}", f"1400-tile bridge {what}: move 300 tiles, stand 45 s, repeat end to end, Musket",
             "The whole bridge in hops: auto-defend clears what spawned at each stop, the move leaves stuck enemies "
             "behind. " + BASE, wide(build), hop(-150, 1050, 300, 45, start=450), {"x": 450})
    scenario(f"walk1000-{slug}", f"1400-tile bridge {what}: walking 1000-tile legs without stopping, Musket",
             "The earlier real sessions' method (legs over ~1000 tiles). " + BASE,
             wide(build), walk(-50, 950), {"x": 350})
scenario("stand-wide-clutter", "1400-tile bridge through cluttered rock: standing in one spot, Musket",
         "Standing in one spot in the same wide scene. " + BASE, wide(cluttered_sea), stand(), {"x": 350})
