# Queen Bee: the plan for the real fight

Prepared in test instance 2 (a throwaway copy of the real world, drawing off, max time scale) so the real
playthrough (instance 0) doesn't have to experiment. Everything below was measured against the real engine with the
real character's loadout; the scenario files are `scripts/engine-test/scenarios/1[0-7]-queen-bee-*.json`.

## TL;DR

- **Losses 2 and 3 in instance 0 (400 life, 18 defense, Musket, no buff potions; Queen contact 286 of 421 damage) were
  the fight SPOT: a low nook at the lake edge under the hive, below the room's platform floor.** Her charges run level
  with you and need a 4+ tile jump; under a low ceiling none can be dodged. Engine with that exact kit
  ([scenarios 126-130](#the-400-life-kit-and-the-nook-scenarios-126-130)): a 4-tall pocket lost 3 of 10; the open
  90 x 24 room right beside it lost none of 40 `hold` runs, with no potion drunk and no extra prep. **Stand on the open
  room floor (free air above), Platinum Bow + Hellfire Arrow `hold`, then the Musket if the 200 Hellfire run out.**
  attack's progress now starts with `CRAMPED` under a low ceiling (and a recent event says so).
- **Start the attack at once after the Abeemination, and stand on an unbroken floor.** The real fights took their first
  hits while waiting 5-9 s for her to come on screen (`attack` refused a boss not in view); attack now takes her as
  soon as she is alive and waits for her itself. Attempt 2 fell through a hole in the platform floor into the nook
  below: attack now warns `HOLES in the arena floor at x...` and keeps to the unbroken stretch around you
  ([fight start and floor holes](#fight-start-and-floor-holes-scenarios-131-132)).
- **The instance-0 loss (300 life, ~15 defense, Platinum Bow + Wooden Arrows, Ironskin; dead after 67 s with her at
  82%) was most likely her ENRAGE, not the arrows.** Engine (scenario 75, same character and loadout): a 90x24 room
  dug in plain mud with a platform floor over water reads `get_state.biome` **caverns** (mining turns jungle grass
  into mud), and so does nothing else make her enraged: there 3/3 died within 80-108 s with ~73% of her life left, and
  a jungle room reaching above the surface layer line 3/3 died too (82-260 s); the same room with jungle grass floor
  and ceiling won. **Before summoning, `get_state` must say biome `jungle` and layer underground/caverns at the fight
  spot** (keep jungle grass around: leave the grass ceiling/walls, or place Jungle Grass Seeds on mud).
  attack's progress now starts with `ENRAGED` (and a recent event says why) when she is.
- **The whole arena must count as jungle, not just its middle** ([what the game counts](#what-makes-a-room-count-as-jungle-verified)):
  140 jungle tiles (Jungle Grass, jungle plants, vines, Hive, Lihzahrd Brick; **not Mud**) in a 169 x 124 box around
  the player. `check_biome {x1, x2}` shows it; stand at each end to read the game's own count there. Scenario 78: a mud
  room that reads jungle in the middle but not at its west end: fighting from the west end she was enraged in 3/3 runs
  (1 death in 3, 290 damage, 2 potions); after `plant` put 50 Jungle Grass Seeds on the west wall and the mud under the
  water, 3/3 kills, never enraged, 160 damage, 0.3 potions. Steps for the real room: [The existing room](#3b-the-existing-room-x-5963-6052-y-1120-1143).
- **Loadout (real character, jungle room, scenario 73, 3 runs each, all hold unless noted):** every bow arrow and the
  Musket won 3/3 with `hold`; Wooden Arrows only slowly (~250 s, ~420 damage, 2.7 potions; 1 death in 3 more control
  runs). **Cheapest that wins comfortably: Flaming Arrows** (10 Wooden Arrows + 1 Torch, no Fallen Stars; ~170 s,
  ~220 damage, 0 potions, ~290 arrows) or **Musket + Musket Balls** (buyable; fastest, ~107 s, ~160 damage, ~150
  balls). Unholy (~120 s, 66 damage) and Jester's (~125-140 s) are best but cost Worm Teeth / Fallen Stars.
  Regeneration + Archery helped little (Jester's 153 -> 90 damage). `kite 12` was always slower and took more damage
  than `hold` (Wooden kite: 0/3 kills in 300 s). Light's Bane (melee): 0/3, she kept 82%.
- Keep boss ammo away from auto-defend: it now fires the cheapest arrows first by default, and
  `set_reflexes reserve_ammo ["Jester's Arrow", "Unholy Arrow"]` keeps those for `attack ... ammo`.

- **Summon chain verified** (engine): Honey Blocks only from honey meeting water (1-2 per bucket; pour honey then water into
  a 2x3 pit in dry floor), Hive from mining Hive blocks (~2 in 3 drop, they release honey), Bottled Honey crafted near
  honey, Abeemination by hand, used in the jungle. Exact tool calls: [The plan for instance 0](#the-plan-for-instance-0).

- **Fight in the Underground Jungle.** On the surface (sky or surface jungle) she is enraged and the 160-life
  character died in 17 of 18 runs, within 23-50 s (the 18th ran out of time with her at ~50%). Underground, it won every fight with a wide enough room.
- **Room at least ~90 tiles wide**, 24+ tall, lit by torches every ~6 tiles, flat floor without holes. Width is what
  matters: 60-wide rooms (24 or 45 tall) gave 18 deaths in 24 fights; 90-wide rooms (24 tall up to 58 tall) none in ~50.
  Two extra platform rows (5 and 10 above the floor) lowered the damage taken a little more.
- **attack**: `target "boss"`, Platinum Bow + Jester's Arrow (or Flaming Arrows / Musket + Musket Balls, see above), `strategy "hold"`, `heal_below 0.5`,
  `retreat_below 0`, `arena` = the room's columns; `dodge_projectiles` on (default), `kill_minions` off (default).
  ~2-2.5 min, ~90-155 damage taken, usually no potion needed (Ironskin + Regeneration + Archery active).

## What makes a room count as jungle (verified)

Measured in test instance 2 (sky and underground test boxes built with `dev_setup`, read with `check_biome`, whose
`here.jungleTiles` is the game's own scene-metrics count `Main.SceneMetrics.JungleTileCount`):

| Rule | Engine result |
|---|---|
| Scan area | `Main.buffScanAreaWidth x Height` = **169 x 124 tiles**, centred on the player's centre tile: a column of grass 84 columns left or right of the centre counted, 85 didn't; rows centre-62 .. centre+61 counted. |
| Threshold | `SceneMetrics.JungleTileThreshold` = **140**: 139 jungle tiles read "forest", 140 read "jungle" (ZoneJungle). |
| Tiles that count | Jungle Grass, Jungle Plants (short and tall), Jungle Vines, Hive, Lihzahrd Brick: 200 placed = 200 counted (grass with plants on top or vines below: both count). |
| Tiles that don't | Mud, Jungle Thorns, Mushroom Grass, Living Mahogany (wood and leaves), jungle walls (200 each: 0). |
| Underground | Queen Bee also enrages while the player's top edge is above `Main.worldSurface * 16`: `check_biome.surfaceLine.minFeetRow` is the highest feet row that is still below it (`safeFloorRow` adds 8 rows for jumps). |
| Seen vs real | Away from the player only seen tiles are counted (fair): the scenario-78 room's west end read 106 seen vs 108 real; a natural jungle with grass inside unseen caves reads lower. |

How to add jungle tiles, measured:

- **Jungle Grass Seeds** (`plant`, or `use_item`/`place` aimed at a Mud tile): each turns one Mud tile into Jungle
  Grass, also Mud under water (the player walks into the water under a platform floor to reach it) and buried Mud.
  Reach: ~5 tiles beside the body, 3 rows below the feet (4 failed), a few above the head: **a 24-tall room's ceiling is
  out of reach from the floor** (plant skips it and says so). 50 seeds planted = +51 tiles.
- **Spreading is too slow to count on**: 24 seeds on an underground wall and floor became 31 grass tiles after 10 game
  minutes; 3 seeds on a sky ceiling became 17 (the surface spreads faster).
- **Seeds are rare**: cutting 400 jungle plants (mine_area over them) dropped 5 seeds (~1 in 80). The Dryad (pre-Hardmode,
  standing in a jungle) sells Grass Seeds but not Jungle Grass Seeds.
- **Hive blocks can't be placed by hand**: the Hive item has no tile to place (`place "Hive"` says it can't be
  placed); placing needs the Hive Wand. The Hive blocks of a nearby hive count where they are.
- **The arena itself**: a room's tiles count for every spot within 84 columns, so moving the arena (digging on) toward
  the side that reads jungle is free; check_biome's `countsForAll` is the box whose tiles count for the whole arena.
- Digging: mining Jungle Grass leaves Mud, so a room dug out of mud has only Mud faces; a room dug from a natural jungle
  cave keeps the cave's grass walls.

## The boss (Classic, 1.4.4)

- 3400 life, 8 defense, contact 30, stingers 22 (1 in 3 poisons for 10 s). Knockback-immune; flies through blocks.
- Summon: **Abeemination** = 5 Honey Block + 1 Stinger + 5 Hive + 1 Bottled Honey, crafted by hand (checked with
  `list_recipes` in the game). Only usable in the Jungle. Or break a Larva inside a Bee Hive (Underground Jungle).
- She never despawns because you are far away: she follows you anywhere, and only leaves when every player dies.
- **Enrage**: outside the Underground Jungle (above the surface layer, or not in a jungle biome) she is enraged:
  faster stingers, more aggressive movement. The surface jungle is a milder enrage than elsewhere, but still deadly
  for this character (see the table).

What the engine showed (positions and velocities sampled every few ticks at time scale 1, player standing still):

- She always starts with **3 charges**. Each one runs exactly level with the player's centre (her centre y = the
  player's), horizontally, at ~0.75 tiles/tick (12 px/tick, 4x the player's top speed), overshoots ~40 tiles past
  the player (off-screen), pauses ~50 ticks, then charges back. Standing still, every charge hits (-22 with 9 defense).
  Running can't outpace it: **going up or down by 4+ tiles is the only dodge** (her hitbox is ~4 tiles tall, centred
  on yours), i.e. a jump at the right moment, or dropping through a platform.
- **Stinger phase**: she hovers ~10-20 tiles above, swooping side to side, firing stingers aimed at the player at
  ~0.5 tiles/tick that start falling after ~10 ticks (~0.1 px/tick²).
- **Bees**: she spawns a handful of Bees that home in; they did ~10-15% of the damage taken.

## What changed in the mod for her

- **Projectile dodging** (`ProjectileThreats`, new, Core, unit-tested): attack now hands the visible hostile
  projectiles that will pass within ~3 tiles of the player in the next 36 ticks to `Evasion` as extra hostiles, so the
  same contact forecast that dodges a charge also steps or jumps out of a stinger's path. Each projectile's fall is
  estimated from its vertical speed over the last two ticks (generic: stingers fall, arrows fall, lasers don't).
  `attack` param `dodge_projectiles` (default true) switches it off for comparisons.
- The charges are dodged by the existing `Evasion` (a horizontal dash makes vertical moves free: it jumps or drops
  through a platform); the new `QueenBeeSim` (Core.Tests/Sim) checks it against level 12 px/tick charges and
  falling stinger volleys.
- `get_boss_info` knows Queen Bee (`BossFacts.QueenBee`, defeated flag `NPC.downedQueenBee`).
- Test tooling: benchmark mode for engine scenarios (variants x repeats, a per-variant table), anchors below the
  surface (`anchor.below_surface`) for underground biomes, `dev_setup` can place grass (JungleGrass for a jungle
  biome), the runner waits for a respawn and reconnects if the bridge connection drops.

## Benchmarks

Every run: the real loadout (Platinum Bow, Musket, Jester's/Flaming/Unholy arrows, Musket Balls, 27 Lesser Healing
Potions), the real armor (9 defense), 160 life, Ironskin + Archery + Regeneration drunk (use_item) before she is
spawned 40 tiles to the side; `attack target "boss", heal_below 0.5, retreat_below 0, arena`; up to 240 game s.
3 runs per row unless noted (dodge_projectiles on unless "no shot dodge"). Time = mean time to kill (killed runs);
damage = mean life lost (healing not subtracted).

Where she was not enraged (Underground Jungle, below the surface layer, jungle grass floor and ceiling):

| Arena | Variant | Kills | Deaths | Time to kill (s) | Damage | Potions |
|---|---|---|---|---|---|---|
| flat 91 wide, 58 tall | kite bow Jester k12 | 3/3 | 0 | 150 | 208 | 0 |
| flat 91 wide | kite bow Jester k20 | 3/3 | 0 | 156 | 196 | 0 |
| flat 91 wide | flee_and_shoot bow Jester k12 | 3/3 | 0 | 195 | 292 | 0 |
| flat 91 wide | **hold bow Jester** (6 runs) | 6/6 | 0 | 131 | 145 | 0 |
| flat 91 wide | hold bow Unholy | 3/3 | 0 | 124 | 135 | 0 |
| flat 91 wide | hold bow Jester, kill_minions | 3/3 | 0 | 181 | 145 | 0 |
| flat 91 wide | kite Musket k15 | 2/3 (1 runner timeout) | 0 | 144 | 177 | 0 |
| flat 91 wide | kite bow Jester k12, **no shot dodge** | 3/3 | 0 | 161 | 386 | 1 |
| floor + 2 platform rows | kite bow Jester k12 | 3/3 | 0 | 159 | 106 | 0 |
| floor + 2 rows | kite bow Jester k20 | 3/3 | 0 | 147 | 175 | 0 |
| floor + 2 rows | flee_and_shoot k12 | 3/3 | 0 | 204 | 254 | 0 |
| floor + 2 rows | **hold bow Jester** (6 runs, last 3 with the final build) | 6/6 | 0 | 129 | 113 | 0 |
| floor + 2 rows | kite Musket k15 | 3/3 | 0 | 143 | 170 | 0.3 |
| floor + 2 rows | kite bow Jester k12, no shot dodge | 3/3 | 0 | 150 | 256 | 0.7 |
| room 90 x 24 | kite bow Jester k12 | 3/3 | 0 | 167 | 178 | 0 |
| room 90 x 24 | hold bow Jester | 3/3 | 0 | 148 | 226 | 0.3 |
| room 60 x 24 | kite bow Jester k12 / k20 | 4/6 | 2 | 166-189 | 533-541 | 1.7-2 |
| room 60 x 24 | hold bow Jester | 1/3 | 2 | 173 | 522 | 2 |
| room 60 x 24 | flee k12 / kite Musket / no shot dodge | 0/9 | 9 | - | 352-455 | 1-1.7 |
| room 60 x 45 | kite bow Jester k12 | 1/3 | 2 | 170 | 532 | 1.7 |
| room 60 x 45 | hold bow Jester | 0/3 | 3 | - | 247 | 1 |

Enraged (not in the Underground Jungle), flat 91-wide floor:

| Where | Variant | Kills | Deaths | Died after (s) | Boss life left |
|---|---|---|---|---|---|
| sky (no jungle) | kite k12 / flee k12 / kite k12 no shot dodge | 0/9 | 9 | 23-49 | 74-85% |
| surface jungle | kite k12 / flee k12 / kite k12 no shot dodge | 0/9 | 8 | ~25-50 | 57-81% |

Reading it:

- Underground vs surface decides the fight. Nothing the movement does survives the enraged stingers with 160 life.
- Room width decides the rest: in a 60-wide room the damage roughly triples (most likely because her charges
  start and end inside the dark walls, out of fair vision, leaving little time to see them coming). 90 wide is enough even at 24 tall.
- hold kills fastest (standing still, more arrows land) and took the least damage; kite k12 is as safe.
- Dodging stingers (new) roughly halves the damage (386 -> 208 flat, 256 -> 106 with rows, same strategy).
- kill_minions only slowed the kill; Bees did ~10-15% of the damage. Musket is no better than the bow.
- The QueenBeeSim (Core.Tests/Sim/QueenBeeSimTests) agrees on the mechanics: standing still takes all 13 charges and
  20 of 48 stingers in a minute (830 damage); the boss movement takes 0-1 charges and, with stinger dodging, no
  stingers (without it: 5).

## The real character's loadouts (scenarios 73 and 75)

Scenario 73: room 90 x 24 in the Underground Jungle (jungle grass floor and ceiling, torches every 6 tiles on the
floor only), natural spawns on, Abeemination summon, the real character: 300 life, Wood Helmet + Ancient Shadow
Scalemail + Greaves, Shackle, Hermes Boots, 14 Lesser Healing Potions, 999 of the ammo; `attack target boss,
heal_below 0.5, retreat_below 0, arena 1..89`, up to 300 game s. I = Ironskin only, IRA = Ironskin + Regeneration +
Archery. Ammo used = 999 minus ammo left (mean).

| Variant | Kills | Deaths | Kill time (s) | Damage | Potions | Ammo used |
|---|---|---|---|---|---|---|
| hold bow Wooden, I (the instance-0 loadout) | 3/3 | 0 | 248 | 416 | 2.7 | ~400 |
| kite 12 bow Wooden, I | 0/3 (300 s, 21% left) | 0 | - | 382 | 0.7 | ~420 |
| hold bow Wooden, IRA | 3/3 | 0 | 220 | 367 | 0 | ~360 |
| hold bow Wooden, I, platform floor over water | 3/3 | 0 | 208 | 249 | 0.7 | ~350 |
| hold bow Wooden, I, torches also at 12 and 20 tiles up | 3/3 | 0 | 227 | 268 | 0 | ~370 |
| **hold bow Flaming, I** | 3/3 | 0 | 168 | 217 | 0 | ~290 |
| hold bow Flaming, IRA | 3/3 | 0 | 165 | 232 | 0 | ~270 |
| kite 12 bow Flaming, I | 2/3 (1 at 3% left) | 0 | 254 | 257 | 0.3 | ~360 |
| hold bow Unholy, I | 3/3 | 0 | 120 | 66 | 0 | ~190 |
| hold bow Jester's, I | 3/3 | 0 | 138 | 153 | 0 | ~230 |
| kite 12 bow Jester's, I | 3/3 | 0 | 239 | 298 | 1 | ~330 |
| hold bow Jester's, IRA | 3/3 | 0 | 126 | 90 | 0 | ~210 |
| **hold Musket + Musket Ball, I** | 3/3 | 0 | 107 | 160 | 0.3 | ~150 |
| kite 12 Musket, I | 3/3 | 0 | 196 | 224 | 0.7 | ~210 |
| auto Light's Bane, I | 0/3 (82% left) | 0 | - | 427 | 1.7 | - |

Scenario 75: the same character, bow + Wooden Arrows, hold, Ironskin, boss spawned by dev_setup (an Abeemination
can't be used outside the jungle biome):

| Room | Kills | Deaths | Died after (s) | Boss life left | Damage |
|---|---|---|---|---|---|
| jungle grass floor and ceiling (control) | 2/3 | 1 | 218 | 17% (the death) | 349 |
| plain mud, platform floor over water (`biome` caverns) | 0/3 | 3 | 81-108 | 72-75% | 415 |
| jungle room straddling the surface layer line | 0/3 | 3 | 82-260 | 32-80% | 540 |

Reading it:

- Wooden Arrows are enough in a real Underground Jungle room, but only just: half the damage per arrow of Flaming,
  so the fight lasts ~4 min and takes 2-3 potions (Lesser Healing has a 60 s potion sickness: at most ~1 per minute).
- The instance-0 death (67 s, 82% left, 279 damage) matches the enraged rows, not any jungle row: no jungle run
  died before 200 s. The lighting (torches on the floor only) made no difference (lit high: same kill time).
- Bees did most of the damage in every jungle run (~70-80% of the hits); stingers dominate when enraged.

Scenario 78 (`78-queen-bee-jungle-zone-seeds.json`): a 90 x 24 room dug in Mud, platform floor over water, a jungle
grass ceiling over columns 10-90 and buried jungle grass above it and east of the room (the "nearby jungle"): the
middle reads 231 (jungle), the west end 108 (caverns). The steps check exactly that (`expect_reply`), plant 50 Jungle
Grass Seeds in columns -1..40 (west wall, Mud under the water), check again (west end 159: jungle; every arena sample
157+), summon with the Abeemination at x 30, walk to x 4 and fight there: Platinum Bow + Flaming Arrows, hold,
Ironskin, the real character (300 life, 15 defense), up to 300 game s:

| Variant | Kills | Deaths | Kill time (s) | Damage | Potions | Enraged runs |
|---|---|---|---|---|---|---|
| 50 seeds planted at the west end | 3/3 | 0 | 157 | 160 | 0.3 | 0 |
| not planted (control) | 2/3 | 1 | 148 | 289 | 2.0 | 3/3 (21-46 s each) |

A first planted set (summoned at x 45) also won 3/3 (168 s, 205 damage, 0 potions, never enraged). Reading it: with
hold the player stays near where the fight starts, so the enraged share of a fight depends on how long it spends
in the short end; the real death at the west end matches the control.

## The 400-life kit and the nook (scenarios 126-130)

Test instance 1, the real character as of the third attempt: 400 life, 18 defense (Ancient Gold Helmet, Ancient Shadow
Scalemail and Greaves), Shackle, Hermes Boots, Aglet, Grappling Hook; Musket + 336 Musket Balls, Platinum Bow + 200
Hellfire / 63 Flaming / 217 Wooden Arrows, 62 Lesser Healing + 4 Healing Potions; **no buff potion** unless the row
says so. Room 90 x 24 in Mud, a platform floor over 2 tiles of water, a Hive wall east of it, jungle grass ceiling;
natural spawns off, she is summoned by dev_setup (`NPC.SpawnOnPlayer`, as the Abeemination does);
`attack target boss, heal_below 0.5, retreat_below 0, arena 1..89`, up to 300 game s, **5 runs per row**. Damage = mean
life lost; potions = mean healing potions drunk.

| Arena / spot | Variant | Kills | Deaths | Kill time (s) | Damage | Potions | Queen contact hits / run |
|---|---|---|---|---|---|---|---|
| room, east end beside the hive (126) | Musket hold | 5/5 | 0 | 109 | 260 | 0.4 | 2-7 |
| room, east end | **bow Hellfire hold** | 5/5 | 0 | 107 | 114 | 0 | 2-7 |
| room, east end | Musket kite 12 | 5/5 | 0 | 198 | 452 | 1.4 | (enraged in 5/5: it ran out of the jungle end) |
| room, east end | Musket hold, heal_below 0.7 | 5/5 | 0 | 131 | 372 | 1.8 | |
| room, middle (127) | Musket hold | 5/5 | 0 | 105 | 205 | 0.4 | 1-5 |
| room, middle | **bow Hellfire hold** | 5/5 | 0 | 100 | 52 | 0 | 0-2 |
| room, middle | Musket hold + Titan | 5/5 | 0 | 113 | 246 | 0.6 | |
| room, middle | Musket hold + Honey buff | 5/5 | 0 | 117 | 299 | 0.2 | |
| room, middle | Musket hold + Ironskin | 5/5 | 0 | 123 | 175 | 0 | |
| room, middle | bow Hellfire kite 12 | 1/5 (4 x Hellfire ran out at 5-13% left) | 0 | 161 | 147 | 0 | |
| room, solid jungle grass floor (128) | Musket hold | 5/5 | 0 | 107 | 186 | 0.4 | |
| room, solid floor | bow Hellfire hold | 5/5 | 0 | 108 | 90 | 0 | |
| room + 2 platform rows 5 and 10 up (129) | Musket hold | 5/5 | 0 | 116 | 182 | 0 | |
| room + 2 rows | bow Hellfire hold | 4/5 (1 x ran out at 4% left) | 0 | 126 | 105 | 0 | |
| shelf 3 below the platform floor at the lake edge, platforms overhead (130) | Musket hold | 5/5 | 0 | 121 | 283 | 0.6 | 3-8 |
| **4-tall pocket under the hive, east of the room's end** (130) | Musket hold | 3/5 | 2 (35 s and 84 s) | 132 | 472 | 1.6 | 12-22 |
| 4-tall pocket | bow Hellfire hold | 4/5 | 1 | 144 | 501 | 2.2 | 14-26 |
| 4-tall pocket, after the BodySpace fix (below) | Musket / Hellfire hold | 8/10 | 2 | 120-125 | 347-400 | 1.4-1.6 | 7-24 |

Reading it:

- **The spot decides, not the kit.** In the open room every `hold` variant won (40 runs, no death) without Ironskin or
  Regeneration; in the pocket Queen Bee's contact hits go from 0-8 to 12-26 a run (the real fights: 286 of 421 damage
  from her contact) and potion sickness can't keep up. The real death record (hits of 17-25 from her, "20 of 44 dodges
  still ended in a hit", standing still 45% of the ticks) is this: `hold` stands by design, and its dodge of a level
  charge is a jump, which a low ceiling stops.
- **Hellfire Arrows** take a third of the Musket's damage (their blast kills the Bees: 4-9 hits a run instead of
  20-30) but a kill costs 155-175 arrows: with 200 it ran out once in 20 hold runs (and in 4 of 5 kite runs). attack
  then ends ("ammo was named, so attack doesn't switch"): start the Musket attack at once.
- Musket + Musket Ball `hold`: 20/20, ~145 balls, 180-260 damage, at most 1 potion. The safe choice when ammo matters.
- `kite 12` is worse on every count here; `heal_below 0.7` is no better than 0.5 (with a 60 s sickness the early
  potion is gone when it is needed); Titan and the Honey buff change nothing measurable; Ironskin ~-15% damage.
  A solid floor, a platform floor over water and extra platform rows are all the same within noise: no arena work needed.
- Not measured again: the open surface (enraged there: 17 deaths in 18 above), Campfire, Bottled Honey.

Mod changes from this: boss fights now hand the ceiling and walls around the body to the dodge forecast
(`BodySpace` in `BossMovement.Tick`: a jump under a low ceiling is no longer counted as a way out), and
`BossFacts.CrampedSpot` warns in attack's progress (`CRAMPED ...`) and once in the recent events when a boss (first Queen Bee only, now any ground boss fight) is
fought with fewer than 5 free rows above the head and no platform to drop through. It can't make a nook winnable
(pocket after the fix: still 2 deaths in 10); the fix is to stand elsewhere.

### Attempt 3: the setup

1. Stand ON the room's platform floor (feet row ~1143, open air up to the 24-tall ceiling), a few tiles in from the
   east end (x ~6040-6046), not in the nook at (6051,1146), not under the hive. `check_biome`: `here.jungleTiles`
   155+ there, and note the westmost column that still reads 155+ (W).
2. `use_item "Abeemination"`, then
   `attack {"target": "boss", "weapon": "Platinum Bow", "ammo": "Hellfire Arrow", "strategy": "hold", "heal_below": 0.5, "retreat_below": 0, "arena": {"x1": W, "x2": 6051}}`.
3. If that attack ends while she lives (Hellfire ran out): at once the same call with `"weapon": "Musket", "ammo":
   "Musket Ball"`. Progress starting with `CRAMPED` or `ENRAGED`: cancel, `move_to` the open floor nearer the hive,
   attack again.

## Fight start and floor holes (scenarios 131-132)

Instance 3, the 400-life kit of scenarios 126-130, 5 runs per row; before = feat/v1 c6a003d.

**Fight start** (`131-queen-bee-summon-*`: Abeemination in a 90x24 jungle room, then attack). The real fights:
"she arrived while I waited 5-9 s after use_item (attack said not_visible) and hit me twice before the attack
started". `attack {target: "boss"}` only took a boss on screen. It now takes any living boss (the boss health bar /
get_state's list): the reply has `waiting`, the fight stands ready (hold, dodging hostiles and shots in view, no
knowledge of where she is) and starts when she comes into view; after 20 s without her it fails. So `use_item` and
`attack` follow each other directly (two calls or one `run_plan`).

| Flow | Hits taken in the first 7 s after the summon | Kills | Damage (Musket hold / Hellfire hold) |
|---|---|---|---|
| use_item, 7 s of waiting, attack (old) | 2-3 in 10 of 10 runs | 10/10 | 249 / 75 |
| use_item, attack at once (new) | 0 in 10 of 10 runs | 10/10 | 280 / 118 |

The whole-fight damage is the same within noise (Bees are most of it); what is gone are the hits before the first shot.

**Floor holes** (`132-queen-bee-arena-floor-holes`: the room of 126 with holes at 56-58 and 66-72 in the platform
floor, the player between them; under the holes dry pits 2 deep, or the lake). Attempt 2 stood like that (holes at
x6036-38 and x6046-52) and died below the floor. A 2-3 tile drop onto solid ground is a "safe step" for
`StepSafety`, and a dodge jump isn't checked against the floor at all. `ArenaFloor` now finds the holes (gaps 2-12
wide in the floor's level whose landing is no open floor: a pit, water, the dark), cuts the fight's arena down to the
unbroken stretch around the player, moves off a stretch under 16 columns to the widest one, never drops through a
platform into a pit, walks back up after a fall, and warns (`HOLES in the arena floor at x...`, progress and a recent
event). Time below the floor from the runner's position trace (`ENGINE_TRACE`, share of the fight):

| Variant | Time below the floor before → after | Deaths | Damage before → after |
|---|---|---|---|
| pits, Musket hold | 16.6% → 2.3% | 0 → 0 | 266 → 231 |
| pits, Hellfire hold | 15.4% → 1.3% | 0 → 0 | 89 → 96 |
| pits, Musket kite 12 | 3.8% → 0.9% | 0 → 0 | 298 → 369 |
| lake, Musket hold | 12.4% → 9.8% | 0 → 0 | 320 → 274 |
| lake, Hellfire hold | 8.8% → 5.9% | 0 → 0 | 111 → 71 |
| lake, Musket kite 12 | 15.1% → 3.5% | 0 → 1 | 405 → 535 |

(The lake "before" rows are from a darker version of the scene, torches 20 tiles apart around the holes.) This scene
killed nobody before either: the real nook was worse than these models. Knockback (25-45 Bee hits a fight) still
throws the player into a hole now and then; with only 7 columns between the holes it happened so often (24% of a
lake fight in the water) that the fight now leaves such a stretch. **Fill the holes or stand on unbroken floor.**
The 126-130 rows were rerun on the new build (126, 127, 129, 130; 5 runs each): all `hold` runs in the open room
won (126: 248 / 119 damage, 127: 267 / 144, 129: 271 / 59), the 4-tall pocket lost 4 of 10 as before (it warns CRAMPED).

## The summon, verified in the engine

Checked in test instance 2 on sky- and underground-built test terrain (Hive blocks, honey and water pools, a Larva,
all placed by `dev_setup`), with the mod's real tools. Scenario files: `41-queen-bee-craft-abeemination.json`
(the whole recipe chain from one standing spot, PASS 3/3 at the end), `42`-`45` (the fights, below).

| Step | Verified in the engine |
|---|---|
| Recipes (`list_recipes craftable_only false`) | Abeemination = 5 Honey Block + 1 Stinger + 5 Hive + 1 Bottled Honey, by hand. Bottled Honey = 1 Bottle, "Near honey". Bottle (x2) = 1 Glass at a Furnace. Honey Block = 2 Honey Platform (the only recipe: no Honey Dispenser recipe, nothing from liquids). Empty Bucket = 2 Iron/Lead Bars at an Anvil. |
| Hive | Any pickaxe (pick power 0) mines Hive blocks; about 2 in 3 dropped a Hive (5 mined → 3, 9 → 6, 120 → 84 picked up), and **mining Hive releases honey** (a stone box of 50 Hive blocks left a 20-tile honey pool). Mine Hive last when you want dry ground. |
| Honey Block | Forms where honey meets water (a solid "HoneyBlock" tile, pick power 0). 1-3 per bucket of liquid, never more in any layout tried (thin honey on a floor + water: 2; water onto a honey pool: 2-3; honey onto a water pool: 1). Blocks that form on a honey pool's surface drop into the honey when mined and sink where `pick_up_items` can't reach them (half were lost). **What works:** dig a 2-wide, 3-deep pit in dry floor, pour a Honey Bucket into it, then a Water Bucket on top: 1-2 blocks at the pit bottom, mine them, the drops land dry. 5 rounds gave >= 5 every time. |
| Buckets | `use_item "Empty Bucket" x y` aimed at honey or water within reach fills it (Honey / Water Bucket), also through a hive wall (vanilla doesn't check line of sight); `use_item "Honey Bucket" x y` aimed at an empty tile pours it. A tile holding another liquid (or a full one of the same) refuses the pour. Fixed in the mod: use_item let go of "use" before the bucket acted. |
| Bottled Honey | `craft "Bottled Honey"` works standing within ~4 tiles beside / 3 above or below honey (also through a wall); farther away it fails with `missing_station` and now names the nearest visible honey pool. |
| Abeemination | `use_item "Abeemination"` works only with `get_state.biome` = jungle (enough jungle grass / hive around you); in the sky it did nothing (use_item now says why). It summons her off screen, she arrives within seconds. |
| Larva | 3x3, placeable in tests only on a floor. Protected like furniture (mine_area / explore never break it). `collect x y allow_boss_summon true` walks there and breaks it with the pickaxe (one hit): Queen Bee spawns at once, also outside the jungle. `find category valuable` lists it as "Larva (breaking it summons Queen Bee)"; `explore_caves stop_on ["larva"]` stops when one comes into view. |
| Digging the room | `mine_area` of an 8x24 slice of solid mud beside a lit cave: before the fix only 40 of 192 tiles were visible and mined; now the hidden ones are mined as the digging reveals them (186/192 in ~40 game s, 6 were already dug by its walks). Jungle Grass took two hits (first → Mud); mine_area used to count it done after the first. |

## The plan for instance 0

Fair play throughout: only what the player sees, real tools, no dev commands. Replace every x/y with real
coordinates from `get_map` / `find`.

### 1. Ingredients (before or at the hive)

- **Stinger**: kill Hornets in the Underground Jungle (`attack`), `pick_up_items`.
- **2 Empty Buckets**: `craft "Empty Bucket" count 2` at an Anvil (4 Iron or Lead Bars).
- **Bottle**: `craft "Bottle"` at a Furnace (1 Glass; Glass = Sand at a Furnace, `with_intermediates true`).
- Platinum Bow + Jester's Arrows (plus Unholy/Flaming as backup), 10+ Lesser Healing Potions, Ironskin, Regeneration,
  Archery, ~30 torches, a pickaxe.

### 2. At the hive (found at X,Y)

1. `find category liquid name honey` → the honey pool nearest you ("Honey (52 tiles)" at hx,hy);
   `find category liquid name water` → a water pool (wx,wy). `find category block name "Honey Block"`: natural Honey
   Blocks near hives can be mined directly (`mine_vein`), which saves the bucket rounds.
2. Pick a stand on dry floor where you reach honey (and ideally water) within ~4 tiles. Dig the pit next to you:
   `mine_area x1=px+2 y1=py+1 x2=px+3 y2=py+3` (2 wide, 3 deep, in the floor right beside your body, px..px+1, not under it).
3. Round, repeat until 5 Honey Blocks (each round 1-2):
   `use_item "Empty Bucket" x=hx y=hy` (honey) → `use_item "Empty Bucket" x=wx y=wy` (water; walk there first if it
   is out of reach: the reply says `out_of_reach`) → back at the pit: `use_item "Honey Bucket"` at the pit's top
   tile → `wait 1` → `use_item "Water Bucket"` at the same tile → `wait 1` → `mine_area` the pit → `pick_up_items
   radius 6`. Check `get_inventory`.
4. Hive: `mine_vein x y max 9` on Hive blocks (or `mine_area`), `pick_up_items`: ~2 in 3 drop, so mine 8-9 for 5.
   Do it last and away from your pit: it releases honey.
5. Standing within ~4 tiles of honey: `craft "Bottled Honey"`, then `craft "Abeemination"`.

Dangers seen: Bees and Hornets keep spawning around Hive blocks (keep auto-defend on with the bow: unarmed, their
knockback pushed the player out of reach); walks across the hive go through its honey (slow, breath); honey from mined
Hive fills holes.

### 3. The room

Dig it next to the hive, underground (`get_state.layer` underground/caverns, `biome` jungle): **90 wide, 24 tall**,
flat floor. From the side of a lit opening: `mine_area` slices 8 wide x 24 tall (192 tiles, one call each, ~11
calls; each slice must touch the dug or lit part so its first tiles are visible), torches every ~6 tiles on the floor
(`place "Torch" x y`), fill holes in the floor (`place` a block). A 12-tall room lost every fight in the engine: dig
the full 24. Then **check the whole width** (next section): a room dug out of mud loses its jungle tiles.

### 3b. The existing room (x 5963-6052, y 1120-1143)

The room dug in instance 0 (90 x 24, mostly out of Mud, a platform floor over shallow water, a small Bee Hive near its
middle) read `jungle` in the middle, but the player died at its west end, most likely to the enrage. Before the next
summon (F = the feet row standing on the platform floor, `get_state.y` there, ~1143):

1. Stand in the middle and run `check_biome {"x1": 5964, "x2": 6051}`: `here.jungleTiles` (game count) and the
   seen-tile samples along the room. `surfaceLine.minFeetRow` must be far above F (it is: the room is deep).
2. `move_to {"x": 5965, "y": F}` (west end), `check_biome {}` → W = `here.jungleTiles`; then
   `move_to {"x": 6049, "y": F}` (east end) → E. Need: both at least **155** (140 + a margin, the count moves with
   the player and with every mined/planted tile). If both are, go to the fight.
3. Short at an end by D tiles (D = 155 - W): plant there. Seeds: `get_inventory` (Jungle Grass Seeds); more from
   cutting jungle plants (`mine_area` over plants on Jungle Grass, `pick_up_items`; ~1 seed per 80 plants).
   From the west end: `plant {"item": "Jungle Grass Seeds", "x1": 5961, "y1": 1118, "x2": 6000, "y2": 1148}` (the
   west wall's lower rows and the Mud under the water; tiles within 84 columns of the end count for it, so anything up
   to ~x 6047 helps the west end and the middle alike). Then repeat step 2.
4. Not enough seeds: move the arena instead. Dig on beyond the end that reads jungle (e.g. east: `mine_area` slices 8
   wide x 24 tall from x 6053 on, torches every ~6 tiles) and fight in the 90 columns where both ends read 155+
   (check them as in step 2), or combine: a few seeds plus a few dug columns.
5. Fight as below from the middle, `arena` = the checked columns. The attack's progress must never start with
   `ENRAGED`; its result has `enragedS` (seconds enraged) when it did: if so, cancel, walk back toward the middle, and
   fix that end before the next try.

### 4. The fight

1. Stand in the middle of the room. `get_state`: biome jungle, layer not surface; `check_biome` with the arena: both
   ends checked as in 3b.
2. `use_item "Ironskin Potion"`, `use_item "Regeneration Potion"`, `use_item "Archery Potion"` (queued), then
   `use_item "Abeemination"`.
3. The attack, AT ONCE after the Abeemination (don't wait for her to show up: attack takes a living boss that is not
   on screen yet and waits for it; as one `run_plan` the two calls follow each other without a pause)
   (x1/x2 = the room's inner columns, 1 tile inside each wall):

```json
attack {"target": "boss", "weapon": "Platinum Bow", "ammo": "Jester's Arrow", "strategy": "hold",
        "heal_below": 0.5, "retreat_below": 0, "arena": {"x1": X1, "x2": X2}}
```

Then `wait_for_task` with a long timeout (fights took 2-2.5 game minutes) and check `get_state` between waits.
When the chosen arrows run out, the next arrows in the ammo slots fire automatically (fallback on): carry Unholy
and Flaming arrows as the backup. If the room ends up narrower than ~90 tiles, prefer `strategy "kite",
keep_distance 12` there, and expect potions to be needed.

**Larva route** (no crafting): only if the Larva sits at the edge of (or inside) your dug 90x24 room. Drink the
potions, `collect x y allow_boss_summon true` on the Larva, then at once `move_to` the room's middle and attack as
above. Breaking it and fighting from the room's end wall was worse (below).

### Fight benchmarks of the summon routes

Same loadout and potions as above, 3 runs each, room in the Underground Jungle, summoned for real (Abeemination
used with use_item, or the Larva broken with collect), not spawned by dev_setup:

| Scenario | Variant | Kills | Deaths | Time to kill (s) | Damage | Potions |
|---|---|---|---|---|---|---|
| 42: Abeemination, room 90 x 24, from the middle | **hold bow Jester** | 3/3 | 0 | 142 | 232 | 0 |
| 42: Abeemination, room 90 x 24 | kite bow Jester k12 | 3/3 | 0 | 179 | 157 | 0 |
| 43: Abeemination, room 90 x 12 | hold bow Jester | 0/3 (timeout 240 s) | 1 | - | 550 | 1.7 |
| 43: Abeemination, room 90 x 12 | kite bow Jester k12 | 0/3 (timeout 240 s) | 0 | - | 489 | 1.7 |
| 44: Larva at the room's end, fight from there | hold bow Jester | 2/3 | 1 | 166 | 321 | 1 |
| 44: Larva at the room's end, fight from there | kite bow Jester k12 | 3/3 | 0 | 210 | 337 | 0.3 |
| 45: Larva at the room's end, then `move_to` the middle | **hold bow Jester** | 3/3 | 0 | 135 | 239 | 0.3 |
| 45: Larva at the room's end, then `move_to` the middle | kite bow Jester k12 | 3/3 | 0 | 180 | 265 | 0 |

Reading it: the real Abeemination summon in a 90x24 room matches the dev-spawn benchmarks above (hold: 3/3, ~2.4
min). Height matters as much as width: at 12 tall she was never killed within 4 minutes and took 2-3x the damage
(stingers from just above, no room to dodge vertically). The Larva route is as good as the Abeemination once the
player walks back to the middle before attacking; fighting from the end wall cost a death in 3 hold runs. Damage
here is a little higher than in the dev-spawn rows because natural jungle spawns (Giant Worms, slimes, Hornets) join in.
