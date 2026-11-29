# Wall of Flesh: the plan for the real fight

Prepared in test instance 1 (a throwaway copy of the real world, drawing off, max time scale) so the real playthrough
(instance 0) can do it right after Queen Bee. Everything below was measured against the real engine with the real
character's loadout; the scenario files are `scripts/engine-test/scenarios/4[0-2]-*.json`. The test terrain is built
from scratch at the bottom of the Underworld (a cleared box, a lava sea, one bridge row); nothing of the real world's
Underworld was looked at.

## TL;DR

- **Hellbridge**: one straight row of **Stone Block**, **~1400 tiles long**, running from the summon spot **toward
  the world's middle**, low over the Underworld floor, 3+ free rows above it. Every killing fight used 1090-1190 tiles
  of bridge. Build it with `build_platforms {item: "Stone Block", clear_above: 3}` in 200-tile pieces.
- **Summon** from the bridge's edge-side end: `drop_item {item: "Guide Voodoo Doll", direction: <toward the edge>}`
  into the lava below it (the Guide must be alive). The wall appears ~70 tiles beyond, on the edge side.
- **attack**: `target "boss"`, **Musket + Musket Ball**, strategy `auto`, **`kill_minions: true`**,
  **`heal_below 0.75`**, `retreat_below 0`, `keep_distance 44` (the default now), `arena` = the bridge's ends.
  ~155 s per kill, ~250 Musket Balls.
- With the current gear (200 life, 15 defense + Ironskin) that won **11 of 12** engine fights taking ~150 damage;
  the same without `kill_minions` 6 of 9; a Wood Platform bridge 4 of 6 (more lasers from below, slower, ~200 more
  tiles used: build it of Stone Block).
- **Weapons**: the bow needs Hellfire Arrows (Platinum Bow + Hellfire 2/3, Jester's/Wooden 0/15); **Molten Fury +
  Hellfire Arrows** won 3/3 in **94 s using ~680 tiles** of bridge; Musket + Meteor Shot 3/3 in 132 s. With the
  Hellstone trip done, take the Molten Fury + Hellfire Arrows and build ~1000 tiles.
- **End to end** (engine: build 1400 tiles in 7 pieces from the middle side toward the edge over a lava sea, summon at
  the end, fight): **with a Calming Potion each piece 26 of 38 won** (6 of 6 before the feat/v1 merge, 5 of 8 after,
  then 4, 6, 4 and **5 of 8** in the knock-off rounds below; with a **Grappling Hook** equipped no run ended in the lava
  in 16, and in the pre-Hardmode round every build completed, the 3 losses were in the fight;
  build ~770-840 s, 360-810 damage, 1-8 potions; fight ~154 s, ~117 damage, ~1150 tiles). The 3 losses: **knocked
  off the bridge's tip into the lava** by Demon sickles hitting several times in a row (Obsidian Skin kept the player
  alive, but it stayed at the bottom of the lava sea; build_platforms now fails "the row is cut off ... knocked off the
  bridge?" and the doll is never thrown). The last two knock-offs were Tortured Souls' contact knockback. Without Calm 3 of 6 (all 3 deaths during the build; every finished bridge
  was a kill). ~600 Musket Balls for build + fight (auto-defend shoots a lot: carry 1000+).
- **Building**: build from the shaft (middle side) toward the edge so you end at the summon spot (walking 1400 tiles
  back died to Bone Serpents). Over lava the build never stands on the newest tile; auto-defend shoots Demons first and
  dodges sickles. **Obsidian Skin + Ironskin + a Calming Potion** for every piece, quick heal 0.75: with Obsidian Skin
  0 deaths in 12 single-piece runs; Calm cut a piece's damage from ~250 to ~66 and its time by a third.

## The boss (Classic, 1.4.4)

Wiki ([Wall of Flesh](https://terraria.wiki.gg/wiki/Wall_of_Flesh), [The Hungry](https://terraria.wiki.gg/wiki/The_Hungry),
[Guide Voodoo Doll](https://terraria.wiki.gg/wiki/Guide_Voodoo_Doll)) and what the engine showed (`dev_npcs` samples):

- **8000 life** shared by the mouth (defense 12, 7.5x7.5 tiles) and two eyes (**defense 0**, 7.5x7.5, 17.5 tiles
  above and below the mouth, `realLife` = the mouth). Only these can be hurt.
- **Summon**: a Guide Voodoo Doll destroyed by lava in the Underworld while the Guide lives (he dies). The doll drops
  100% from **Voodoo Demons** (Underworld). Killed over lava, its doll falls in and summons the wall at once. Verified
  in the engine: `drop_item` with `direction` from the end of the bridge put the doll in the lava, the wall spawned
  71 tiles further toward the world's edge, the Guide died.
- **Movement**: it spawns 70+ tiles from you on the side nearer the world's edge (the doll's x vs the world's middle;
  x = 4196 < 4200 here: it came from the left) and sweeps toward the middle. Measured 0.094 tiles/tick (5.6 tiles/s)
  at full life, 0.109 below 75%, 0.134 below 50% (the wiki's 8/9/11/14/17 mph: up to ~3.3 px/tick below 10%, faster
  than the player's 3 px/tick run). It never stops or turns; at the world's edge it despawns and kills you.
- **The wall itself** fills the Underworld top to bottom: touching it is 50 damage (38 through 23 defense) and knocks
  you ahead. 2.5 tiles behind it, or leaving the Underworld: **The Tongue** pulls you into the mouth (in a test the
  pull then dropped the player for 185 fall damage). There is no getting past it.
- Its **mouth stays at a fixed height** set by the Underworld around it (45 tiles below the Underworld's top in the
  test box, whatever the bridge height or a roof over the bridge).
- **The Hungry** (240 life, contact 30/45/60 as the wall loses life) hang on tethers along the wall. Their horizontal
  reach depends on how far the bridge is from the mouth's height: with the bridge 45 tiles below the mouth they
  reached ~24 tiles ahead of the front edge; with the bridge at the mouth's height ~40-50. Hurt ones detach (Hungry II,
  80 life) and fly at you. They did about a third of all damage.
- **Eye lasers** 22-30 (8-18 through the armor), aimed at you, faster and more frequent at low life: the other third.
  **Leeches** (worms from the mouth) a little.
- **Underworld spawns** keep coming during the fight and the build: Demons (sickles 28-40 through the armor, through
  blocks), Fire Imps (burning spheres), Hellbats, Lava Slimes, Bone Serpents, Voodoo Demons, Tortured Souls.
- A **roof** over the bridge (a stone row 6 above it) blocked everything: no laser hit the player, but no shot reached
  the wall either (0 damage dealt in 250 s): useless.

## What the mod does for it

- **attack, target "boss"** recognises the Wall of Flesh (`WallRunner`, Core, unit-tested + `WallOfFleshSim`):
  keep `keep_distance` (default **44**) tiles between the wall's front edge and the player's centre, plus a second of
  the wall's travel (so a faster wall is run from sooner); run away along the bridge when the gap is below that,
  stand and shoot once it is 8 tiles wider, run all the time once the wall is as fast as the player. `kite` walks back
  toward the wall instead of standing (never a standing target; benchmarked: no better). Evasion (Hungry, leeches,
  lasers, other hostiles) may jump or step away but never toward the wall, and while running a dodge never stops
  the run. `hold` never moves (the wall runs it over).
- **Aim**: an eye in line of sight (defense 0) before the mouth (`WallTarget`); the wall's motion is led over the whole
  flight (the eyes report no velocity of their own); fire range 80 tiles.
- **Fair vision**: the wall counts as seen while its columns are on screen (its flesh spans the Underworld top to
  bottom, so the mouth may be off screen above). Out of sight its last sighting is carried along its motion (it never
  stops). The default arena scans 1500 tiles each way; `arena` takes up to 3000 wide, `keep_distance` up to 60.
- **Ballistics** (Core, all fights): each own projectile type's launch speed and fall are learnt from its flight; the
  lead uses the real speed and the aim is raised by the drop over the flight. Wooden arrows went from 0 damage
  (every arrow fell short at 40+ tiles) to ~50% of the wall's life; bows are still much weaker than the Musket here.
- **Progress**: `wall 44 tiles behind, moving right, 812 tiles of bridge left, RUNNING ahead of it, shooting an eye`,
  `END OF THE BRIDGE`; result `travelledTiles`.
- **Summon**: `drop_item` takes `direction` (left/right): turns and throws like the throw key (4 px/tick ahead,
  2 up), so the doll lands a few tiles ahead, in the lava past the bridge's end.
- **Voodoo Demon guard**: attack and auto-defend hold fire at a Voodoo Demon while lava (or unknown) is the first
  thing under it or under any column within 4 tiles of it (the doll drops with some sideways speed; an end-to-end test
  shot one near the bridge's start and the wall came out of the lava mid-build) and the Guide lives (`VoodooGuard`).
  Progress says `HOLDING FIRE`; kill it once it is over wide solid ground, then `pick_up_items`.
- **Building over lava** (build_platforms, `BridgeTip`): over lava or a deadly drop the stand always keeps one finished
  tile between the body and the tile being placed: the player never stands on the bridge's newest tile (a knockback
  there went straight into the lava). Auto-defend pauses the build to shoot what comes in reach, **shoots shooters
  (Demons, Voodoo Demons, Fire Imps) first and from 40 tiles** (25 for the rest), **dodges incoming projectiles**
  (sickles, burning spheres: they now engage the defence too) and, near the tip, a coming shot backs the player off the
  edge like a nearby hostile does (`RimGuard`).
- **Hot blocks in walks** (Pathfinder): without fire immunity (`fireWalk`: Obsidian Skull, Obsidian Skin) every
  position touching Hellstone or Meteorite costs extra (`HotTouchPenalty`), so walks tunnel through ash or detour
  instead of walking a hellstone hill (engine scenario 58: 57 life burnt walking over before, 0 now).
- **build_platforms `clear_above N`** (`BridgeCorridor`, single row): before building each column it mines the known
  blocks in the N rows above the row (an ash hill becomes a tunnel instead of a climb) and replaces hot row tiles
  (hellstone, burns without fire immunity) with the item. Result `tunnelMined`, `protectedAbove`.
- `get_boss_info {boss: "wof"}` has the facts and the plan in short.
- Dev (test instances only): `dev_npcs` truth probe, `dev_setup life_max`, engine-test `anchor.above_bottom` and
  `terrain` (any size).

## Benchmarks

Every run: the real loadout (Musket + 560 Musket Balls, Platinum Bow + Jester's / Wooden Arrows, 22 Lesser + 4
Healing Potions, Wood Helmet, Ancient Shadow Scalemail + Greaves, Shackle: 15 defense), 200 max life, Ironskin drunk
(use_item), natural Underworld spawns on. The bridge: one row of Stone Block 1520 long, 1 tall, 22 tiles over a lava
sea (14 deep), at the bottom of the Underworld in a box cleared 107 rows high; the mouth ended up 45 tiles above the
bridge. The wall is summoned (dev_setup, the same `NPC.SpawnWOF` as the doll) at the bridge's left end, 120 tiles
from its start; `attack target "boss", retreat_below 0, arena {bridge}` once it is on screen, up to 420 s. 3 runs
per row. Time = mean kill time (kills), damage = mean life lost (healing not subtracted), travelled = bridge used.

Final rounds (v3/v4: current code; `kill_minions` = shoot Hungry II, Leeches, imps, bats about to reach you first):

| Variant | Runs | Kills | Deaths | Kill time s | Damage | Hits | Potions | Boss life left % |
|---|---|---|---|---|---|---|---|---|
| **musket auto k44 heal 0.75 kill_minions** (4 rows pooled) | 12 | **11** | 1 | 156 | 151 | 11 | 1.2 | 4 |
| musket auto k44 heal 0.75 (2 rows pooled) | 6 | 3 | 3 | 152 | 285 | 18 | 1.8 | 16 |
| musket auto k44 heal 0.75 + Regeneration | 3 | 2 | 1 | 150 | 273 | 18 | 1.0 | 13 |
| musket auto k36 heal 0.5 | 3 | 1 | 2 | 158 | 462 | 29 | 1.7 | 10 |
| bow Jester's auto k44 heal 0.75 + Archery | 3 | 0 | 3 | - | 372 | 23 | 2.0 | 25 |
| Wood Platform bridge, musket auto k44 heal 0.75 | 3 | 0 | 3 | - | 356 | 20 | 1.7 | 28 |

The kill_minions runs: damage 40-338 per fight, mostly eye lasers; the one death came at 91 s from Fire Imps'
burning spheres plus lasers. Travelled 1097-1230 tiles per kill.

Earlier rounds (same scene; v1 = before the ballistics and the 44 default; v2 = with them):

| Variant | Runs | Kills | Deaths | Kill time s | Damage | Potions | Boss life left % |
|---|---|---|---|---|---|---|---|
| v1 musket auto k36 heal 0.5 | 3 | 1 | 2 | 149 | 357 | 1.0 | 14 |
| v1 musket auto k28 heal 0.5 | 3 | 1 | 2 | 154 | 415 | 1.7 | 18 |
| v1 musket auto k44 heal 0.5 | 3 | 2 | 1 | 168 | 269 | 1.3 | 10 |
| v1 bow Jester's auto k36 | 3 | 0 | 3 | - | 272 | 1.0 | 46 |
| v1 bow Wooden auto k36 (no ballistics) | 3 | 0 | 3 | - | 270 | 1.0 | 100 |
| v2 musket auto k36 heal 0.5 | 3 | 2 | 1 | 156 | 313 | 1.7 | 21 |
| v2 musket kite k36 | 3 | 2 | 1 | 156 | 393 | 1.7 | 8 |
| v2 musket kite k44 | 3 | 1 | 2 | 148 | 336 | 1.3 | 30 |
| **v2 musket auto k44 heal 0.75** | 3 | **3** | 0 | 151 | 315 | 2.0 | 0 |
| v2 bow Wooden auto k36 (ballistics) | 3 | 0 | 3 | - | 435 | 2.0 | 47 |
| v2 bow Jester's kite k40 | 3 | 0 | 3 | - | 328 | 1.3 | 46 |

Other measurements:

- One-off probes (fight.mjs): bridge at the mouth's height, musket k44: died at 7% (15 Hungry hits: they reach much
  farther there). Roof 6 above the bridge: 0 damage either way.
- `42-hellbridge-build-over-lava` (before this round): build_platforms Stone Block `clear_above 3`, 200 tiles from an
  ash shore out over lava, tunnelling a 9-wide ash hill, auto-defend with the Musket, no armor/Ironskin in the scene,
  6 runs: 4 built it in 80-130 game s, 2 died (Demon sickles and Hellbats; one knocked off the bridge's tip into the
  lava).

<a id="weapons"></a>Weapons (`43-wall-of-flesh-weapons`, same scene as 40, kill_minions, heal 0.75, 3 runs each):

| Weapon + ammo | Kills | Deaths | Kill time s | Damage | Hits | Potions | Bridge used |
|---|---|---|---|---|---|---|---|
| Musket + Musket Ball (control) | 3 | 0 | 161 | 136 | 10 | 1.0 | 1187-1223 |
| Musket + Meteor Shot | 3 | 0 | 132 | 211 | 13 | 1.7 | 908-1057 |
| Platinum Bow + Hellfire Arrows | 2 | 1 | 187 | 195 | 13 | 1.0 | 1399-1446 (the death: off the end at 1%) |
| **Molten Fury + Hellfire Arrows** | **3** | 0 | **94** | **78** | 7 | 0.7 | **666-686** |
| Molten Fury + Jester's Arrows | 1 | 2 | 89 | 285 | 17 | 1.7 | 671-1401 |

Wood Platform bridge (`41`, this round, 3 runs each): musket heal 0.75: 2 kills, 1 death (151 s, 298 damage);
+ kill_minions: 2 kills, 1 death (175 s, 231 damage; 1329-1449 tiles used, the death ran off the 1400-tile end at 3%).
Eye lasers are the main source (10-16 hits vs 5-9 on stone): they come up through the platforms.

Building the bridge (`42-hellbridge-build-over-lava`, `47-hellbridge-build-buffs`, `48-hellbridge-build-molten`):
build_platforms Stone Block `clear_above 3`, 200 tiles from an ash shore out over a lava sea 21 rows below, through a
9-wide ash hill capped with Hellstone, natural spawns, the real loadout (200 life, 15 defense, Ironskin, 22 Lesser + 4
Healing, quick heal 0.75, auto-defend Musket). Current code (tip margin, shooters first from 40 tiles, shot dodging,
Voodoo Demons near lava never targeted), 3 runs a row unless noted:

| Variant | Runs | Deaths | Build time s | Damage | Hits | Potions |
|---|---|---|---|---|---|---|
| **plan: Obsidian Skin** (4 rows pooled) | 12 | **0** | 129-197 | 247 (67-389) | 12 | 2.0 |
| plan without Obsidian Skin (3 rows pooled) | 9 | 2 | 118-189 | 231 | 9 | 1.4 |
| **plan + Calm** (Calming Potion) | 3 | 0 | **98-118** | **66** | 2.3 | 1.0 |
| plan + Regeneration | 3 | 0 | 118-170 | 220 | 8.3 | 1.3 |
| plan in Molten armour | 3 | 0 | 104-160 | 174 | 10.3 | 1.7 |

Tried on the way: no margin (stand on the newest tile; before this round): 2 deaths in 6; a 2-tile margin: 2 in 6 and 50%
slower; holding back 10 tiles from the tip while anything was about: 5 of 5 died (2.5 times slower, the damage keeps
coming); before Voodoo Demons near lava were dropped as targets, the defence aimed at held-fire demons: 3 deaths in 6.
Calm cut the damage to a third and the build time by a third: the strongest single addition.

End to end (`46-wall-of-flesh-end-to-end`, 6 runs): an ash pillar on the middle side, 7 × build_platforms 200 Stone
Block toward the edge over a lava sea 22 rows below (Ironskin + Obsidian Skin drunk before each piece, auto-defend
Musket, quick heal 0.75), then the Guide (spawned) and the doll thrown off the bridge's end, attack boss Musket
kill_minions heal 0.75:

| Run | Build | Build damage | Heals | Fight |
|---|---|---|---|---|
| 1 | died in piece 3 (392 s) | 662 | 5 | - |
| 2 | died in piece 3 (355 s) | 604 | 6 | - |
| 3 | 7/7 (1066 s) | 1062 | 10 | **killed** in 149 s, 1136 tiles, 116 damage |
| 4 | 7/7 (1110 s) | 1275 | 11 | **killed** in 149 s, 1119 tiles, 72 damage |
| 5 | 7/7 (1069 s) | 955 | 10 | **killed** in 141 s, 1040 tiles, 76 damage |
| 6 | died after piece 1 (121 s, drinking between pieces) | 257 | 1 | - |

Then the same with a **Calming Potion** drunk before every piece (`plan + Calming`, 6 runs before the feat/v1 merge):
**6 kills, 0 deaths**. After the merge (same scenario, 8 runs): **5 kills**; the other 3 were knocked off the tip into
the lava mid-build (alive with Obsidian Skin, stuck at the sea's bottom), so 11 of 14 overall.

Knock-off rounds (8 runs each, plan + Calming; a run stops before the doll unless every piece and the walk to the
bridge's end succeeded):

| Code | Kills | Knocked off | Died | Notes |
|---|---|---|---|---|
| unattachable rows fail, UnderFire retreat never toward a rim, lava-escape walk | 4 | 3 | 1 | 2 of the 3 knock-offs right after UnderFire's blind fire took the controls at the tip |
| + `tip_guard` (a block above the newest tile) | 1 of 3 | 2 of 3 | 0 | stopped after 3: the build took ~2.3x as long (1750 s, ~1260 damage, 11-14 potions) and the knockback still carried over the 1-tile guard |
| **+ no UnderFire near a fatal drop** (rim back-off first) | **6** | 2 | **0** | both knock-offs by Tortured Souls (contact hits from an NPC that can't be hurt, through blocks) in piece 2 |

| + **Grappling Hook** equipped, grapple-rescue reflex (Hardmode test world, as all rounds above) | 4 | **0** | 3 + 1 | 1 summon failed (no wall after the throw; its doll then summoned the wall into the next run's build: that run died, fixed in the runner); 1 grapple rescue during a build worked; 2 deaths in the fight at 1-3% |
| same, **pre-Hardmode** world (`hardmode: false`, as the real fight) | 5 | **0** | 3 | every build completed (0 knock-offs, 0 build deaths); 3 deaths in the fight at 4%, 9%, 34% (The Hungry and eye lasers, then the wall) |

**The test world had been in Hardmode** since the first engine kill of the wall (killing it starts Hardmode in that
throwaway world), so every round above ran with Hardmode spawns: the **Tortured Soul** is a Hardmode-only Underworld
enemy (wiki: 400 life, 14 contact damage, killable; checked in the engine: attack killed one), the source of the last
knock-offs. The real fight is pre-Hardmode: the WoF scenarios now set `hardmode: false`.

So with the current code (Grappling Hook, pre-Hardmode) **5 of 8, none of them lost in the build**; overall 26 of 38.
The fight itself, over every round with Calm: 30 of 35 won (~86%, the original fight benchmark was 11 of 12). Climbing back out was tried and
can't work in a lava sea: **vanilla never places a block into lava** (checked: "the game refused"), so no pillar; the
lava-escape reflex only wades along the bottom and jumps out where a shore or ledge is in reach. A 2-high wall at the
tip would stop the knockback but would make the build ~3x slower (more time under fire): not tried.

| Run | Build damage | Heals | Fight |
|---|---|---|---|
| 1 | 660 | 7 | killed, 147 s, 1084 tiles, 123 damage |
| 2 | 571 | 6 | killed, 157 s, 1171 tiles, 132 damage |
| 3 | 358 | 1 | killed, 158 s, 1183 tiles, 149 damage |
| 4 | 808 | 7 | killed, 146 s, 1103 tiles, 106 damage |
| 5 | 483 | 4 | killed, 161 s, 1209 tiles, 111 damage |
| 6 | 755 | 8 | killed, 155 s, 1173 tiles, 79 damage |

Whole runs (build + summon + fight) took 916-995 game s; 570-680 Musket Balls used in all.

Earlier tries of the same: building from the edge side and walking the 1400 tiles back died to Bone Serpents on the
walk; 600 Musket Balls ran out before the fight (the build used ~650); a Voodoo Demon shot near the bridge's start
summoned the wall mid-build (now held: `VoodooGuard` spread).

Reading it:

- **kill_minions on.** Shooting what is about to reach you (Hungry II, Leeches, imps, bats) before the wall halved
  the damage and removed almost all deaths; the wall still died as fast.
- **Musket, not the bow.** The Musket (no drop, 38 damage, eyes at defense 0) killed in ~150 s; every bow run died
  with the wall at ~45-50%: arrows at 40-60 tiles are slow and (wooden) fall.
- **Healing is the limit.** Potion sickness allows one potion a minute; with heal_below 0.5 the first potion comes
  late and the fight gets 1-2. heal_below 0.75 drinks as soon as ~50 life is missing, so the clock restarts sooner:
  2-3 potions per fight, and the deaths went away in that variant.
- Damage taken is ~2-3 per second all fight: a third Hungry, a third lasers, the rest Underworld spawns. 200 life +
  ~300 healing barely covers 150 s. More defense helps every hit (Molten armor would add ~10 over the current set).
- Keeping 44 tiles beat 28 and 36 (fewer Hungry hits); kite (never standing) didn't help. Identical settings varied a
  lot between rounds (0/3 then 3/3): read rows of 3 as rough.
- A Wood Platform bridge is worse, not hopeless: 4 of 6 this round (0 of 3 before): eye lasers from below pass through
  it (a stone bridge blocks them), kills are ~25 s slower and use ~200 more tiles. attack's progress now says
  `ON PLATFORMS`. Build of Stone Block.
- The bridge used was 1090-1190 tiles per kill, plus ~70 from the summon spot to where the fight settles: **build
  1400** for slack (a slower kill uses more).

## The plan for instance 0

Fair play throughout: the real character finds, digs and builds everything itself; nothing here says where anything
is in the real Underworld.

1. **Gear and potions** (before going down): best is the **Molten Fury + Hellfire Arrows** (Hellstone trip, gear
   plan: 94 s kills, ~680 tiles of bridge); else the Musket with **1000+ Musket Balls** (1500 without Calm: the build's auto-defend used
   ~650, the fight ~250; buy from the Arms Dealer; Meteor Shot is faster if there is a meteorite). **20+ Lesser + every
   Healing Potion**, **Ironskin**, **Obsidian Skin** and a **Calming Potion** (fewer spawns: a third of the build's
   damage; check its recipe with `list_recipes`) for every 200-tile piece (7 of each for 1400 tiles: ~110-150 s a
   piece), **Regeneration** if possible, **Molten armour** first if the Hellstone is there (fewer hits per piece).
   ~1500 Stone Block (1400 bridge + spare); torches are optional (the Underworld is lit by its lava). A **Grappling
   Hook** (Hook + 3 Chain at an Anvil), equipped (`equip {item: "Grappling Hook"}`): the grapple reflex pulls you back
   onto the bridge when a knockback throws you off it.
2. **The Guide must be alive**: `check_housing` lists him as a resident. Don't summon at night if he is dead (he only
   respawns by day).
3. **Get down**: a hellevator near spawn (`explore {direction: "down"}` repeatedly, or mine a shaft), to the
   Underworld (`get_state.layer` = underworld, below y ≈ 2200 in this 2400-tall world). Note the world is 8400 wide;
   its middle is x = 4200.
4. **Which way**: the wall comes from the side nearer the world's edge and moves toward the middle. Summon at the
   end of the bridge nearer the edge; the bridge runs from there **toward the middle**. **Build it from the middle side
   toward the edge** (from the foot of the shaft), so the last piece ends at the summon spot: in the engine, building
   the other way and walking the 1400 tiles back died to Bone Serpents on the walk. With the shaft near spawn (x ≈
   4196, just left of the middle): start at the shaft's x + ~1300 or at the shaft itself and build **left**, ending
   ~100+ tiles left of the middle. The doll's x must be on the edge side of 4200, and the bridge must have 1400 tiles
   (1000 with the Molten Fury) toward the middle.
5. **Find the row**: low in the open Underworld air, a few tiles above the highest lava there (lava sea surface),
   where `get_map` shows open space. Lower is better: the mouth stays near the middle of the open space and the Hungry
   reach less far the farther the bridge is below it. Kill Voodoo Demons over ground when one comes (attack holds fire
   over lava); `pick_up_items` the Guide Voodoo Doll. Keep it in a normal slot (not favorited, `drop_item` refuses).
6. **Build** in pieces of 200, standing on the last piece, y = the row under your feet. First
   `set_reflexes {auto_defend: true, weapon: "Musket", quick_heal_threshold: 0.75}`, and before every piece drink
   Ironskin, Obsidian Skin and Calming (`use_item`):

```json
build_platforms {"x1": X-199, "x2": X, "y": ROW, "item": "Stone Block", "clear_above": 3}
```

   then `wait_for_task {timeout_s: 300}`, check `get_state` (life, buffs, potions left) and the result (`skipped`:
   occupied tiles are terrain on the row, fine if flat; `protectedAbove`: something protected in the way). Over lava it
   keeps one finished tile between you and the tile it places and auto-defend shoots Demons first: let it work. If life
   is low and potion sickness is on, wait it out on the bridge (`wait`) before the next piece rather than starting it.
   Seven pieces for 1400. If a lava pocket is opened while tunnelling, stop, let it settle, and build over it.
7. **Fight**: you are at the edge-side end. Drink Ironskin (and Regeneration, Swiftness). `move_to` the last stone
   (tolerance 0), facing the lava beyond the end. **Only throw the doll if every piece succeeded and the move_to did**
   (get_state: standing on the bridge's last tile, not in lava); thrown from anywhere else it lands on the bridge or
   nothing comes. Then:

```json
drop_item {"item": "Guide Voodoo Doll", "direction": "left"}
```

   (`"right"` if the bridge's start is on the right, i.e. you are right of the middle), and as soon as `get_state`
   lists the Wall of Flesh with a position (on screen, a few seconds later):

```json
attack {"target": "boss", "weapon": "Musket", "ammo": "Musket Ball", "strategy": "auto", "kill_minions": true,
        "heal_below": 0.75, "retreat_below": 0, "arena": {"x1": BRIDGE_LEFT, "x2": BRIDGE_RIGHT}}
wait_for_task {"timeout_s": 300}
```

   Check `get_state` between waits (life, potions, progress: gap, bridge left). The Musket falls back to the bow by
   itself if the balls run out. If progress says `END OF THE BRIDGE` there is nothing left to do but keep shooting.
8. **If it goes wrong**: dying ends the fight (the wall despawns, the Guide is dead until the next day, the doll is
   gone): kill another Voodoo Demon for a new doll, extend the bridge if it ran out.

## Not verified / gaps

- The real Underworld's shape (ash ceiling and floor heights, lava lakes, ruined houses, hellstone) is unknown here:
  where the mouth will sit relative to the bridge, and so how far the Hungry reach, can only be seen in the real fight.
  Over ash ground instead of a lava sea a knockback off the bridge isn't fatal: real terrain is likely kinder than the
  test's 1500-tile lava sea.
- **Knock-offs at the tip**: carry and equip a **Grappling Hook** (Hook + 3 Chain at an Anvil; `equip` puts it in the
  hook slot): the grapple reflex hooks the nearest bridge tile when a fall would end in lava or fatally (or from the
  lava if the bridge is within ~18 tiles), gets pulled up and jumps back onto it. With it no run ended in the lava (16
  runs). Without a hook a knock-off into a lava sea is the end of the attempt: no blocks can be placed into lava, so
  there is no climbing out; build_platforms then fails "the row is cut off ... knocked off the bridge?".
- **The build is the risk** without Calm: ~1 death in 8 per 200-tile piece over a lava sea (damage, not lava: the
  tip margin ended the knock-offs seen before); 3 of 6 end-to-end runs died building. With Calm 0 of 6 (42 pieces).
  Only Calm was benchmarked end to end; Molten armour / Regeneration only per piece.
- Waiting for the coast to clear before building (holding back 10 tiles from the tip while anything was about) was
  tried and dropped: the build took 2.5 times as long and every run died (the damage rate doesn't stop while waiting).
- Walking over Hellstone without fire immunity now costs the pathfinder (it tunnels or detours); with no other way it
  still crosses (~5 life a tile). Hopping along it burns as much as walking.
- Hearts from killed Hungry aren't collected (they drop near the wall).
