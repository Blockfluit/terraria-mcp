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
  the same without `kill_minions` 6 of 9, the bow never (0 of 15 over all rounds), a Wood Platform
  bridge 0 of 3.
- **The build is the riskier part**: 2 deaths in 6 runs of 200 tiles over lava (Demon sickles, Bone Serpents, knocked
  off the tip into lava). Build in short pieces, clear the enemies between pieces, Obsidian Skin on.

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
- **Voodoo Demon guard**: attack and auto-defend hold fire at a Voodoo Demon while the first thing under it is lava (or
  unknown) and the Guide lives (`VoodooGuard`): its doll would summon the wall with no bridge. Progress says
  `HOLDING FIRE`; kill it once it is over solid ground, then `pick_up_items`.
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
- `42-hellbridge-build-over-lava`: build_platforms Stone Block `clear_above 3`, 200 tiles from an ash shore out over
  lava, tunnelling a 9-wide ash hill (27 tiles mined), auto-defend with the Musket, 6 runs: 4 built all 191 tiles in 80-130
  game s, 2 died (one with Obsidian Skin to Demon sickles and Hellbats at 90 s, one without to the lava after a hit
  at the bridge's tip); damage taken 24-299 per run, mostly Bone Serpents, Hellbats and Demon sickles.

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
- A Wood Platform bridge lost every fight: lasers from below pass through it (a stone bridge blocks them).
- The bridge used was 1090-1190 tiles per kill, plus ~70 from the summon spot to where the fight settles: **build
  1400** for slack (a slower kill uses more).

## The plan for instance 0

Fair play throughout: the real character finds, digs and builds everything itself; nothing here says where anything
is in the real Underworld.

1. **Gear and potions** (before going down): the Musket with **500+ Musket Balls** (one fight used ~250-280; buy more
   from the Arms Dealer), **20+ Lesser + every Healing Potion**, **Ironskin**, and if possible **Regeneration**,
   **Obsidian Skin** (Fireblossom + Waterleaf + Obsidian + Bottled Water: lava immunity, no hellstone burns: without
   it two of two build tests ended in the lava after a knockback at the bridge's tip) and **Swiftness**. Better armor
   first if the Molten armor plan is done (hellstone is in the Underworld anyway). ~1500 Stone Block (1400 bridge +
   spare); a stack of torches is optional (the Underworld is lit by its lava).
2. **The Guide must be alive**: `check_housing` lists him as a resident. Don't summon at night if he is dead (he only
   respawns by day).
3. **Get down**: a hellevator near spawn (`explore {direction: "down"}` repeatedly, or mine a shaft), to the
   Underworld (`get_state.layer` = underworld, below y ≈ 2200 in this 2400-tall world). Note the world is 8400 wide;
   its middle is x = 4200.
4. **Which way**: the wall comes from the side nearer the world's edge and moves toward the middle. Summon at the
   end of the bridge nearer the edge; the bridge runs from there **toward the middle**. With the shaft near spawn
   (x ≈ 4196, just left of the middle), the simple choice is: summon end at the shaft's x minus ~100 (safely left of the
   middle), bridge running **right** to ~x + 1300. Any start works as long as the doll's x is on the same side of 4200
   as the summon end and the bridge has 1400 tiles toward the middle (it may cross the middle).
5. **Find the row**: low in the open Underworld air, a few tiles above the highest lava there (lava sea surface),
   where `get_map` shows open space. Lower is better: the mouth stays near the middle of the open space and the Hungry
   reach less far the farther the bridge is below it. Kill Voodoo Demons over ground when one comes (attack holds fire
   over lava); `pick_up_items` the Guide Voodoo Doll. Keep it in a normal slot (not favorited, `drop_item` refuses).
6. **Build** in pieces (200 tiles at most per call; 100 is safer over lava), standing on the last piece, y = the row
   under your feet. First `set_reflexes {auto_defend: true, weapon: "Musket", quick_heal_threshold: 0.5}`:

```json
build_platforms {"x1": X, "x2": X+199, "y": ROW, "item": "Stone Block", "clear_above": 3}
```

   then `wait_for_task {timeout_s: 300}`, check `get_state` (life, buffs) and the result (`skipped`: occupied tiles are
   terrain on the row, fine if flat; `protectedAbove`: something protected in the way). Between pieces, `attack
   {target: "all"}` the Demons and Fire Imps around, heal up, re-drink Obsidian Skin. Seven pieces for 1400. If a lava
   pocket is opened while tunnelling, stop, let it settle, and build over it.
7. **Fight**: go to the edge-side end. Drink Ironskin (and Regeneration, Swiftness). Stand on the last stone, facing the
   lava beyond the end, then:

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
- Hellstone is not a walk hazard for the pathfinder (only `clear_above` replaces it in the bridge row): walking over
  a hellstone hill without Obsidian Skin burnt the player to death in a build test.
- The bridge tip over lava is the most dangerous place while building (knockback into the lava).
- Hearts from killed Hungry aren't collected (they drop near the wall).
