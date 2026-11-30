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
- With Obsidian Skin it still prefers dry stands and falls back to wet ones, wading the lava (walks read lava as air)
  while the buff has 45 s + 2 s per row of depth left; at 30 s left a reflex takes it out of the lava and the task
  stops (`LavaDive`; scenario `118-lava-dive-obsidian-skin-60s`).
- Without fire-block immunity (Obsidian Skull / Obsidian Skin) Hellstone itself is never a stand and never touched
  (`HotRisk`, the instance-0 death "Burnt to a crisp"): tiles with no cold stand in reach are skipped as `hot`; see
  [playbooks/underworld-arrival.md](playbooks/underworld-arrival.md), "Hellstone, Meteorite and lava: the rules".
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

### C. Down to the Underworld (verified: scenario 60)

Pack before going down (home, instance 0): 20+ Lesser Healing Potions, Ironskin (and Regeneration / Archery if any),
the bow + 999 Wooden Arrows + Jester's / Flaming, the Musket + balls, **150+ Wood Platforms** (the descent and bridges
use them), 100+ Stone/Dirt Blocks, 50+ Torches, **10-12 Water Buckets + 2 Empty Buckets** (filled at a pond:
`use_item {item: "Empty Bucket", x, y}` on a water tile, queued back to back), 2 Bottled Water + 2 Waterleaf + a Bottle
(Obsidian Skin brew down there), an Iron Anvil if the Molten pieces should be made on the spot.

```
set_reflexes {auto_defend: true, quick_heal_threshold: 0.4, weapon: "Platinum Bow", ammo: "Jester's Arrow"}
use_item {item: "Ironskin Potion"}
explore {direction: "down", distance: 500}   # repeat until get_state.layer == "underworld" (the cap is 500 per call)
```

What `explore down` does on the way (all fair vision, real swings):
- a 2-wide shaft; lava/water in or beside it: another column within 20 tiles it can walk to; **deep in rock (no
  column to walk to) it digs a 3-tall sidestep tunnel 2-10 columns through dry rock and goes on there** (it used to
  stop with "no shaft column within 20 tiles works ... can't walk there" at the first lava pocket); with cheap blocks
  in the inventory (Stone from the shaft itself is enough) it **walls water off**: blocks placed from the dry stand into
  the water tiles beside the shaft or the stand (max 60 per call; never into the shaft's own columns: a block only hides
  water, mining it lets it out again; never lava); in a pocket with water deep under its own column only it digs the
  safe rows first and sidesteps from lower down (engine `37-shaft-wet-cavern-*`: caverns full of small pools);
- **the Underworld's roof** (the next row would open a drop longer than a safe fall): it swaps the 2 tiles under the
  feet for platforms (needs 2), then goes down one platform at a time (a platform under the one it stands on, drop
  through) until ground comes into view, then walks to dry ground. Over a lava lake with no ground in view it stops
  ~3 rows above the lava: `"descended from a breakthrough at (x,y) to (x,y): lava at (x,y) a few rows below and no dry
  ground in view (stand on the platforms; explore left/right or build_platforms toward ground)"`. The platform column
  stays: it is the ladder back up (`move_to` the shaft top).

| Scenario 60 (stone column 150 deep, lava pocket beside the shaft at row 40, lava under it at row 95, ash roof, an open cavern 36 deep, lava basin under the shaft) | Before | Now |
|---|---|---|
| result | failed at row 33 (lava beside the shaft, "can't walk there") | 4 runs: reached the cavern floor, 186 rows, 0 damage, 26 platforms, ~168 game s |
| over an all-lava floor (first version of the scene) | - | stopped on its platform column 3 rows above the lava, unhurt |

**With Rope (preferred, scenario 84):** carry 150+ Rope (the real character has 739). At the roof (or any 1-tile floor
over a deep cave, scenario 83: the instance-0 stall "digging on would drop 21 tiles") explore hangs a rope from the shaft
floor (held by the shaft wall), grabs it (Up), digs the floor out while hanging, then climbs down placing one rope tile
under the rope's end at a time, only into cells it sees or touches (in a dark cave the cell under the feet is known by
touch), and stops at the first floor. Lava / water within 3 rows below: it stops there; with 2+ platforms it places two
under the body from the rope, jumps off onto them and walks / bridges on (scenario 84: 186 rows, 0 damage, 41 Rope,
0 platforms). The rope stays: climbing back up a rope is not planned yet (move_to builds platforms to climb).

Fall facts (measured in the engine, instance 2, see `mod/Core/Nav/FallBreak.cs`): 25 rows fall free (26: 8 damage,
30: 38, 41: 158); damage = 10 × (rows − 25 − extraFall); the planners now take falls up to 24 rows (was 20). No fall
damage with the Lucky Horseshoe (35 rows: 0), wings, into liquid, or once a rope / hook catches the player. An extra jump
(Cloud in a Bottle …) pressed in mid-fall resets the fall: 41 rows with a Cloud jump ~15 rows above the floor took 0;
with one ready the planners take any drop onto a seen floor and a reflex presses the jump ~8 rows above it
(scenario 83-rope-cloud-drop).

**The roof (instance-0 deaths, fixed):** with lava at the bottom of the cavern under the shaft, the shaft choice read
"lava below" 8 rows above the roof and climbed out / sidestepped, and at the roof every column said "drop 25", so
dig_shaft and explore down never went in and the player stood at the roof for 15-30 minutes placing rope by hand while
Burning Spheres / Demon Sickles came through the roof (auto-defend had nothing in line of sight). Now a thin floor over
a drop whose landing isn't safe (too deep, out of sight, or lava near the Underworld) is roped through at once
(`DigPlanner.RoofOverDrop`), the shaft stays straight down to it (`ShaftSite` lavaRoofFromY), over lava the rope is hung
down to the feet and two platforms go beside it, and explore / dig_shaft stop there with "went down a rope ... and stand
on platforms: lava ... right below" (scenarios `101-underworld-roof-*`: 3/3, 0 damage). The arrival recipe (window,
attrition alert, numbers): `docs/playbooks/underworld-arrival.md`. Still open: water evaporates in the Underworld (buckets won't make a pool
there); a Rolling Cactus (underground desert) starts rolling when hit by a projectile or pickaxe or when the blocks under
it are mined (70 damage, knockback 10: it knocked the real bot into lava). The grid already marks it protected solid
(never dug); its supporting blocks and keeping distance are not handled yet. Falls longer than 24 rows that would only
cost a margin of life (10 per row) are not taken yet.

Time: ~1 game s per row in rock with torches (150 rows of stone + 36 of descent: 168 s). From the jungle base (y 608)
to y ~2200 that is roughly 25-30 game minutes in 4 calls; Bone Serpents may come through the walls near the bottom.

### D. In the Underworld (verified: scenarios 61-66)

Every coordinate below comes from `find` / `get_map` at that moment.

```
find {category: "plant"}                     # "Fireblossom (blooming)" on ash; plain "Fireblossom" = mature
mine {x, y}                                  # per herb; then pick_up_items {radius: 12}
find {category: "ore"}                       # Hellstone (glyph 'e')
find {category: "station"}                   # "Hellforge" once its house is on screen
find {category: "block", name: "Obsidian Brick"}   # ruined houses: Obsidian Brick walls, Hellstone Brick floors
```

Obsidian (1 per bar, 20 for the Skull): stand on the shore of a lava pool flush with the floor, pour within 3 tiles of
your body, then mine the crust with `mine_area` over the pool's rectangle (it only mines what is there; crust tiles out
of reach from the shore are skipped as `lava risk`, never mined from the crust itself):

```
move_to {x: <shore x>, y: <floor y - 1>}
use_item {item: "Water Bucket", x: <shore x + 2>, y: <lava top y - 1>}   # x3 at +2, +3, +4: they queue
wait {seconds: 3}
mine_area {x1: <pool x1>, y1: <lava top y - 1>, x2: <pool x2>, y2: <lava top y + 2>}
```

About 1.5 Obsidian per bucket (scenario 64: 10 pours, 14-16 Obsidian). "nothing a pickaxe can mine in that area": that
pour made none (it happens), pour again a tile further.

Obsidian Skin Potion (`list_recipes`: Bottled Water + Fireblossom + Waterleaf + Obsidian at a **Placed Bottle**). A
Bottle only stands on a platform or a table, not on a block: place a platform on the floor first.

```
place {item: "Wood Platform", x: <floor x>, y: <floor y - 1>}
place {item: "Bottle", x: <same x>, y: <floor y - 2>}
move_to {x: <within 3 tiles>, y}
craft {item: "Obsidian Skin Potion"}         # stations count within 4 tiles sideways, 3 up/down
use_item {item: "Obsidian Skin Potion"}      # 6 min: Hellstone and lava films don't burn, mine_vein uses wet stands too
mine_vein {x, y, max: 40}                    # Hellstone; result.skippedReasons "lava risk" without the potion
move_to {x: <inside the ruined house, beside the Hellforge>, y}
craft {item: "Hellstone Bar", count: N}      # 3 Hellstone + 1 Obsidian at the Hellforge (never broken: protected)
place {item: "Iron Anvil", x, y}; craft {item: "Molten Helmet"}   # or carry the bars home
```

| Scenario 64, end to end in a fake Underworld (natural spawns on, 260 life, ~16 defense, Ironskin, bow auto-defend): 3 Fireblossoms, 10 Water Buckets on 2 pools, Obsidian Skin, 36 Hellstone, 10 bars at a ruined house's Hellforge, Molten Helmet | Runs | Molten Helmet | Deaths | Game time | Damage taken |
|---|---|---|---|---|---|
| before the lava fixes | 4 | 4 | 0 | 91-98 s | 48-128; lava 2 x 64 in 3 of 4 runs |
| with the crust / drops-in-lava fixes | 7 | 6 | 0 | 103-128 s | 0-76, no lava hit |
| final build (+ no building beside lava, merged feat/v1) | 4 | 3 | 1 (Fire Imp spheres, then knocked into the pool's lava, 2 hits of 64 in 2 more runs) | 93-121 s | 0-171 |

Between those builds the walk from the Hellstone vein to the Hellforge across a just-mined pool also stalled 4 times in
5 ("stuck at BuildPlatform (x,y) (repeatedly)": the game refused the climbing platform while Obsidian Skin was on; not
understood, see the open items). Read every walk's result; `build_platforms` over the pool or a detour does it.

Fixed on the way (each was a lava hit or death in these runs):
- the pick-up sweep after `mine_area` / `mine_vein` walked after an Obsidian drop lying in the pool and died in it (1 run
  in 3, scenario 66): drops in lava are now only taken from a dry stand within grab range;
- the miner stood on the Obsidian crust over the pool to reach far crust tiles, and was left on its last tile; the next
  walk stepped into the lava (64: 2 x 64 damage in 3 of 4 runs): a stand whose floor has the lava's way right under it
  is never used (`LavaRisk`);
- bridges were laid into the just-mined crust row next to the lava, which then flowed under the platform (66: 72
  damage): no tile is placed into an empty cell with visible lava beside it;
- with Obsidian Skin a thin lava film reads as walkable, and a bridge planned into it was refused by the game every
  time (the walk stalled 20 s, 64): nothing is planned into lava.

Underworld mobs vs the real loadout, auto-defend on (scenario 61, idle 60 s; 62, while `mine_vein` of 21 Hellstone;
`no_spawns` with the listed enemies, or natural spawns; 2 runs per row; no deaths anywhere except the melee rows):

| Enemies (61, idle 60 s) | Bow + Jester's: damage / hits | Musket: damage / hits | Light's Bane |
|---|---|---|---|
| 2 Fire Imps | 0 / 0 | 0 / 0 | |
| 2 Demons | 53 / 2 (sickles) | 67 / 2 | |
| 1 Bone Serpent | 39 / 3.5 | 44 / 3 | 185 / 9.5 |
| 3 Lava Bats | 78 / 2 | 52 / 1.5 | |
| 3 Hellbats | 0 / 0 | 0 / 0 | |
| mixed (Imp, Demon, Hellbat, Bone Serpent) | 186 / 7.5, 1 potion | 90 / 5 | **2 of 2 died** |
| natural spawns | 35 / 2.5 | 0 / 0 | |

| Enemies (62, while mining 21 Hellstone; bow + Jester's) | Damage / hits | Mined |
|---|---|---|
| Fire Imps / Demons / Bone Serpent / Lava Bats / Hellbats | 0 / 101 / 23 / 75 / 9 | 21/21 |
| mixed | 103 / 6 | 21/21 |
| natural spawns | 30 / 1.5 | 21/21 |

So: auto-defend with a ranged weapon (bow + Jester's, or the Musket: a little less damage taken in the mixed group)
keeps the trip safe; never a sword down there (Bone Serpents come through blocks, the sword trades hits). Demons' sickles
hit through armour (25-36 a hit; they are stopped by blocks, measured later in the hellmobs benchmarks, see
playbooks/underworld-arrival.md) and are the main damage, Bone Serpents the most hits.

Voodoo Demons (scenario 63, an ash island 13 wide in a lava lake, the Guide alive): attack and auto-defend hold fire on
one while lava is under it (feat/v1's VoodooGuard). Holding fire on the centre column alone, auto-defend still brought
the Wall of Flesh in 3 of 5 runs (the player died each time); now the guard also covers 3 columns either side and
auto-defend never makes such a demon its target: the Wall came in 1 of 5, and 1 more run lost the player to a Demon's
knockback into the lava. **In instance 0: when a Voodoo Demon is on screen, walk away from lava edges onto
wide ground (or into a tunnel) before fighting it, and never fight anything on a narrow strip between lava.** With
`attack target: "all"` the island runs also lost the player to knockback into the lava twice in 7: prefer
`strategy: "hold"` beside lava.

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
Musket Balls. Needs coins: from chests, pots and enemies, plus `sell` (spare gems, bars, duplicate chest weapons and accessories).

## Still to explore (fair: nothing about the real Underworld is known)

- Where the shaft comes out, where Hellstone veins and ruined houses (Hellforge) are: found by exploring in instance 0.
- The WoF hellbridge and fight: [bosses/wall-of-flesh.md](bosses/wall-of-flesh.md) (a Stone Block bridge, the doll
  thrown with `drop_item direction` from its end).
- 1 run in ~8 of scenario 54 (immune miner in a flooded corridor) stalls on one tile and is cancelled by the watchdog
  after 20 s ("stuck"); the LLM can call `mine_vein` again.
- Voodoo Demon kills over lava are not fully prevented (see D): the safe answer is the player's position.
- Knockback (Fire Imp spheres, Demon sickles, Bone Serpents) is what still puts the player into lava pools it works
  beside (scenario 64: 1 death in the final 4 runs). Work pools from their shore with the body 2+ tiles from the edge
  where possible, and clear the mobs (`attack target: "all"`, `strategy: "hold"`) before pouring and mining.
- The climbing platform refused next to a just-mined pool with Obsidian Skin on (scenario 64, intermediate build): the
  same placement worked in a clean scene with the buff and in the same spot once the buff was gone. A clean repro
  scene is the next step.
- A Guide Voodoo Doll from a demon killed near the player was always pulled into the inventory in the tests (never fell
  into the lava); the dolls that did summon the wall came from kills further away.
