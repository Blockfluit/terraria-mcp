# Gear plan: ready for the Wall of Flesh and early Hardmode

Target character (instance 0, Classic 1.4.4): 200 max life, ~15 defense (Wood Helmet, Ancient Shadow Scalemail +
Greaves, Shackle; 4 accessory slots empty), Platinum Bow, Musket, Light's Bane, Rally, Nightmare Pickaxe (65), Copper
Axe, Wooden Hammer; 8 Demonite, 8+ Iron, 6 Platinum Bars, a Golden Key. Eye, EoW, King Slime, Skeletron dead; Queen Bee
next. Homes: town x~4200, jungle base with the spawn bed at (5781,608). Large world (8400 x 2400): the Underworld starts
at y ~2200.

Recipes below are the game's own (`list_recipes {name, craftable_only: false}` in a test instance); boss and item facts
from terraria.wiki.gg. Everything marked **verified** ran against the real engine in test instance 3
(`scripts/engine-test/scenarios/5[0-6]-*.json`).

## TL;DR, in order

| # | What | Cost | Why |
|---|---|---|---|
| 1 | **Life Crystals** to 400 life | `explore_caves` time (each stops on a crystal) | +20 life each; the single biggest survival boost, all tools exist |
| 2 | **Queen Bee** (planned: [bosses/queen-bee.md](bosses/queen-bee.md)) | potions, a 90-wide room | Bee's Knees (1 in 3; strong bow) / Bee Gun / Bee Keeper, Bee Wax |
| 3 | **4-6 Empty Buckets** | 2 Iron Bars each, at an anvil | the only way to move liquid: Obsidian (Hellstone Bars, Skull, Obsidian Skin) |
| 4 | **Obsidian Skull** (accessory) | 20 Obsidian at a Furnace | Hellstone/Meteorite touch no longer burns: needed for the Underworld |
| 5 | **Underworld trip: Hellstone** | ~195 Hellstone + ~65 Obsidian, Hellforge found there | Molten armour (25 def), Hellfire Arrows, Molten Fury / Imp Staff |
| 6 | **Molten armour** | 45 Hellstone Bars (Helmet 10, Breastplate 20, Greaves 15) at an anvil | 15 → ~26 defense; fire-block immunity |
| 7 | **Hellfire Arrows** | 1 Hellstone Bar + 100 Wooden Arrows → 100 | explode on hit; the ranged WoF answer with any bow |
| 8 | **Golden Key → Dungeon Locked Gold Chest** (754,818) | a walk west; Dungeon Guardian risk above the safe depth | one of Muramasa / Cobalt Shield / Handgun / Aqua Scepter / ... |
| 9 | **Minishark** (Arms Dealer, 35 gold) | coins | fast gun for the Musket's ammo; the bot's `buy` exists |
| 10 | Accessories from cave chests on the way (Hermes Boots, Cloud in a Bottle, Band of Regeneration, Lucky Horseshoe) | loot_chest | the 4 empty slots; Obsidian Shield = Cobalt Shield + Obsidian Skull at a Tinkerer's Workshop |

Night's Edge (Light's Bane + Muramasa + Blade of Grass + Volcano at a Demon Altar) is **not** on the list: it needs a
Muramasa (the key's one chest may not hold it), 20 more Hellstone Bars for the Volcano, 12 Stingers + 15 Jungle Spores +
3 Vines for the Blade of Grass, and it is a melee weapon for a character that fights with bows. Shadow armour (15
Demonite + 10 Shadow Scale per piece) is a sidegrade to the current Ancient Shadow pieces; Necro armour (Bone + Cobweb at
a Work Bench: 40+40, 60+50, 50+45) is ranged-flavoured but weaker than Molten (Molten 25 defense). Meteor armour needs a
meteorite landing. Molten Pickaxe (20 bars) only matters for Hardmode ores after the Pwnhammer: later.

## Which ranged upgrade beats the Wall of Flesh (engine benchmark)

`scripts/engine-test/scenarios/43-wall-of-flesh-weapons.json`: the scenario-40 fight (stone bridge 1520 long over a lava
sea, natural spawns, 200 life, 15 defense + Ironskin, heal_below 0.75, kill_minions), 3 runs each. Details in
[bosses/wall-of-flesh.md](bosses/wall-of-flesh.md#weapons).

| Weapon + ammo | Kills | Kill time s | Bridge used | Damage taken |
|---|---|---|---|---|
| Musket + Musket Ball (today's gear) | 3/3 | 161 | ~1200 | 136 |
| Musket + **Meteor Shot** | 3/3 | 132 | ~990 | 211 |
| Platinum Bow + **Hellfire Arrows** | 2/3 | 187 | ~1400 (the one death: out of bridge at 1%) | 195 |
| **Molten Fury + Hellfire Arrows** | **3/3** | **94** | **~680** | **78** |
| Molten Fury + Jester's Arrows | 1/3 | 89 (the kill) | 670-1400 | 285 |
| Platinum Bow + Jester's / Wooden (earlier rounds) | 0/15 | - | - | - |

So the bow needs **Hellfire Arrows** (1 Hellstone Bar per 100) to be viable at all, and the **Molten Fury** (15 Hellstone
Bars) with Hellfire Arrows halves the fight and the bridge (a 1000-tile bridge is plenty). Meteor Shot is a smaller gain
for the Musket (and needs a meteorite). With the Hellstone trip done, Molten Fury + Hellfire Arrows is the WoF weapon.

## Why this order

- WoF (Classic): 8000 life, contact 50, eye lasers 22-30, the Hungry 30-60; it speeds up from 8 to 17 mph as it loses
  life and must be fought in the Underworld, spawned by a Guide Voodoo Doll dropped into lava there (a Voodoo Demon
  drops the doll; **killing one over lava summons the Wall and kills the Guide**: `attack` must not be pointed at a
  Voodoo Demon over lava unless that is the plan). The wiki's arena: a bridge of ~1000 tiles (platforms let arrows
  through and allow dropping to dodge).
- Survival first: Life Crystals (+200 at 20) and Molten armour (+~11 defense) are worth more than any weapon. The
  Hellstone trip pays for armour, arrows and a weapon at once, and the same trip scouts the WoF arena.

## The Hellstone loop: what the tools do now (verified)

Facts (wiki + engine): Hellstone needs pick power 65 (the Nightmare Pickaxe has exactly 65). In the Underworld every
mined Hellstone tile leaves **half a tile of lava** (engine: confirmed at y 2290). Touching Hellstone burns (Burning)
unless the Obsidian Skull / Obsidian Skin. A Hellstone Bar = 3 Hellstone + 1 Obsidian at a **Hellforge**, which can't
be crafted: it stands in the Underworld's ruined houses. The bot never breaks stations (protected), so smelt there.

**Mining without lava immunity** (`mine_vein`, `mine`, `mine_area`) — new `LavaRisk` (Core):
- Lava gets loose when the tile releases some (Hellstone in the Underworld) or when lava touches it (8 neighbours: a
  wall holding a pool back). The flow region = everything reachable from the tile moving down or sideways through
  non-solid cells (a touching pool also levels up to its own surface), capped 10 tiles sideways (40 for a pool), 40
  down. Unknown cells count as open.
- The miner only swings from a stand whose 6 body cells are outside that region and whose floor isn't the tile, and
  only while standing on the ground (it used to come into reach mid-jump over the trench, swing, and land in the
  flood). No such stand in reach → the tile is skipped as `lava risk` (doesn't count toward "5 failures in a row").
- Walks (move_to, explore, the miner's approach) never dig Underworld Hellstone (`TileInfo.LavaSource`), unless
  lava-immune. Lava at any depth now counts as lava in the grid (a film burns); a lava-immune player wades films.
- With Obsidian Skin it still prefers dry stands and falls back to wet ones.
- Area mines end with a pick-up sweep of their own drops (ore that fell into the lava-filled pit): `result.sweptUp`.

| Scenario (engine, test instance 3) | Before | Now |
|---|---|---|
| 50 Hellstone vein (5x3) in an ash floor beside a lava pool, no immunity | died 2 of 3 runs | 15/15 mined, 0 damage, 8+ runs |
| 53 vein in a corridor's end wall at body height, pool behind it, no immunity | - | 17/20 mined, 2 skipped `lava risk`, never hurt |
| 54 same with Obsidian Skin | 10-14/20, stand unreachable in the flooded pit | 20/20 mined, 18+ collected (1 run in ~8 stalls on one tile: watchdog "stuck" after 20 s) |
| 55 4 water buckets poured side by side on a lava pool, then mine_area of the crust + stone beside it | died 3 of 3 (swung mid-jump, landed in the flood) | alive 3 of 3 with `no_spawns`; 5 Obsidian from 4 buckets (see the open item on slimes) |
| 51 bucket Obsidian (sky): scoop, pour on lava, mine | - | works; pouring a Lava Bucket at your feet refused |
| 56 the same in the Underworld | - | works: bucket water does **not** evaporate there, 3 Obsidian from one bucket |
| 57 auto-defend (bow) against slimes beside a lava pool, 40 s | - | alive, 0 hits (3 runs) |
| 52 Hellforge: 10 Hellstone Bars, Molten Helmet, Obsidian Skull, equip both | - | works (`place`, `craft`, `equip`; the Hellforge counts as a Furnace) |

Natural Underworld spawns are real: Bone Serpents (worms through blocks) killed the 160-life test miner in 2 of ~8 runs
before `no_spawns` isolated the terrain tests. Bring potions and fight them with `attack` (below).

## Tool sequences for instance 0

Coordinates in `<...>` come from the game at that moment (fair vision): never from a test instance.

### A. Life Crystals (any time, between other steps)

```
explore_caves {max_seconds: 300}             # stops with "found a Life Crystal at (x,y)"
collect {x, y}                               # breaks it, picks it up
use_item {item: "Life Crystal"}              # +20 max life (repeat per crystal; max 20 crystals = 400)
```

### B. Buckets and the Obsidian Skull (at home, before the Underworld)

```
find {category: "station"}                   # an anvil in range (town or base)
craft {item: "Empty Bucket", count: 5}       # 10 Iron Bars
# at any pond and a lava pool within ~4 tiles of each other (caverns), or carry Water Buckets down:
use_item {item: "Empty Bucket", x: <water x>, y: <water y>}    # queue 5 of these back to back (they queue)
use_item {item: "Water Bucket", x: <cell above lava x>, y: <lava top y - 1>}   # x5, one wait_for_task
wait_for_task
mine_vein {x: <obsidian x>, y: <obsidian y>}                  # 1-3 Obsidian per bucket; repeat
craft {item: "Obsidian Skull"}               # 20 Obsidian at a Furnace (or a Hellforge)
equip {item: "Obsidian Skull"}
```

Water Buckets work in the Underworld too (verified), so the obsidian can be made right next to the Hellforge with
water carried down. Pour each bucket on fresh lava a few tiles from the last (side-by-side pours made 5 from 4 buckets, a
single pour on open lava 3). Scoop lava there with an Empty Bucket only to pour it into water (never toward your stand: refused).

### C. Down to the Underworld

```
use_bed / get_state                          # spawn at the jungle base (5781,608)
explore {direction: "down", distance: 400}   # repeat; digs a 2-wide shaft, stops/relocates at lava and water
get_state                                    # layer "underworld" from y ~2200
```

Before going down: Ironskin, Regeneration, Archery, Swiftness potions as available, 20+ Lesser Healing Potions,
`set_reflexes {quick_heal_threshold: 0.4, auto_defend: true, weapon: "Platinum Bow", ammo: "Jester's Arrow"}`,
Obsidian Skull equipped, torches, 100+ cheap blocks for bridges.

### D. In the Underworld

```
get_map / find {category: "ore"}             # Hellstone glyph 'e'
mine_vein {x, y}                             # lava-safe as above; read result.skippedReasons ("lava risk")
find {category: "station"}                   # a Hellforge in a ruined house (Obsidian/Hellstone Brick buildings)
move_to {x: <beside it>, y}
craft {item: "Hellstone Bar", count: N}      # 3 Hellstone + 1 Obsidian each
find {category: "plant"} / mine {x, y}       # Fireblossom (blooming) for Obsidian Skin Potions
```

Skipped `lava risk` tiles: drink an Obsidian Skin Potion (Bottled Water + Fireblossom + Waterleaf + Obsidian at a
placed Bottle / Alchemy Table) and run `mine_vein` again on a remaining tile.

### E. Crafting at home (any anvil)

```
craft {item: "Molten Helmet"}; craft {item: "Molten Breastplate"}; craft {item: "Molten Greaves"}
equip {item: "Molten Helmet"}; equip {item: "Molten Breastplate"}; equip {item: "Molten Greaves"}
craft {item: "Wooden Arrow", items: 500}; craft {item: "Hellfire Arrow", count: 5}
craft {item: "Molten Fury"}                  # 15 bars, optional (31 dmg bow; Wooden Arrows become Flaming)
craft {item: "Imp Staff"}                    # 17 bars, optional minion (use_item it; needs mana)
```

Totals: Molten set 45 bars + 5 bars of Hellfire Arrows + Molten Fury 15 = 65 bars = 195 Hellstone + 65 Obsidian
(~25-45 bucket pours; 5 buckets per round). Minimum useful trip: 45 bars (135 Hellstone, 45 Obsidian).

### F. Golden Key chest (Dungeon, (754,818) far west)

`move_to` there over the surface, `open_chest {x: 754, y: 818}` (the key is used by the game), then `loot_chest`.
Cobalt Shield → Obsidian Shield at a Tinkerer's Workshop (the Goblin Tinkerer must live in town); Handgun → Phoenix
Blaster (10 Hellstone Bars); Muramasa → keep for Night's Edge later.

### G. Arms Dealer

`talk_to_npc {name: "Arms Dealer"}` (reads the shop), `buy {name: "Arms Dealer", item: "Minishark"}` (35 gold) and
Musket Balls. Needs coins: sell nothing (no sell tool), so coins come from chests, pots and enemies.

## Still to explore (fair: nothing about the real Underworld is known)

- Where the shaft comes out, where Hellstone veins and ruined houses (Hellforge) are: found by exploring in instance 0.
- Lava lakes in the Underworld are wide; a `build_platforms` bridge is the way across. A WoF hellbridge (~1000 tiles
  of platforms = 500 Wood) is a separate project after the gear.
- Combat with Underworld mobs (Bone Serpents, Fire Imps' Burning Spheres, Hellbats, Lava Slimes, Demons and Voodoo
  Demons) was not benchmarked here: the gear runs used `no_spawns`. A benchmark scenario with them is the next step if
  the real trip shows deaths.
- 1 run in ~8 of scenario 54 (immune miner in a flooded corridor) stalls on one tile and is cancelled by the watchdog
  after 20 s ("stuck"); the LLM can call `mine_vein` again.
- Hellstone that falls deep into lava is lost to the non-immune miner (the sweep only uses dry grab stands).
- Scenario 55 before `no_spawns`: with slimes spawning on the test floor and only a pickaxe, the player twice ended up in
  the lava pool during the pours/wait (auto-defend near a lava rim over a fresh Obsidian crust); not reproduced with a bow
  (57). Fight with a ranged weapon beside lava.
- Fireblossom harvesting, the Obsidian Skin brew and a placed Bottle were not run in the engine.
