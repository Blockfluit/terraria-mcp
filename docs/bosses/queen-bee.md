# Queen Bee: the plan for the real fight

Prepared in test instance 2 (a throwaway copy of the real world, drawing off, max time scale) so the real
playthrough (instance 0) doesn't have to experiment. Everything below was measured against the real engine with the
real character's loadout; the scenario files are `scripts/engine-test/scenarios/1[0-7]-queen-bee-*.json`.

## TL;DR

- **Fight in the Underground Jungle.** On the surface (sky or surface jungle) she is enraged and the 160-life
  character died in 17 of 18 runs, within 23-50 s (the 18th ran out of time with her at ~50%). Underground, it won every fight with a wide enough room.
- **Room at least ~90 tiles wide**, 24+ tall, lit by torches every ~6 tiles, flat floor without holes. Width is what
  matters: 60-wide rooms (24 or 45 tall) gave 18 deaths in 24 fights; 90-wide rooms (24 tall up to 58 tall) none in ~50.
  Two extra platform rows (5 and 10 above the floor) lowered the damage taken a little more.
- **attack**: `target "boss"`, Platinum Bow + Jester's Arrow, `strategy "hold"`, `heal_below 0.5`,
  `retreat_below 0`, `arena` = the room's columns; `dodge_projectiles` on (default), `kill_minions` off (default).
  ~2-2.5 min, ~90-155 damage taken, usually no potion needed (Ironskin + Regeneration + Archery active).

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

## The plan for instance 0

Preparation (fair play: the real character crafts, digs and builds everything itself):

1. Crafting: Abeemination = 5 Honey Block + 1 Stinger + 5 Hive + 1 Bottled Honey, by hand. Hive blocks and honey
   come from a Bee Hive in the Underground Jungle (mine the Hive walls; honey + water makes Honey Blocks; a Bottle
   filled at honey is Bottled Honey); Stingers drop from Hornets. Alternative: break a Larva inside a hive (then the
   fight starts in the hive: cramped, honey slows you; only if the hive interior is ~90 wide, which it rarely is).
2. Potions: Ironskin, Regeneration and Archery (craftable now); 10+ Lesser Healing Potions (27 carried).
3. Torches: ~20 (one every 6 tiles along the floor, more on the rows).
4. Arena in the Underground Jungle (below the surface layer, `get_state.layer` underground/cavern and
   `biome` jungle): a natural cave or a dug room **>= 90 wide and >= 24 tall** (mine_area), flat floor (fill holes),
   no lava/water inside. Optional and helpful: 2 platform rows 5 and 10 tiles above the floor across the whole width
   (build_platforms rows 2 spacing 5). Torches every ~6 tiles. Stand near the middle.
5. Check `get_state`: biome jungle, layer underground (not surface). Drink the three buff potions, then use the
   Abeemination there (use_item; it only works in the jungle).

The attack (replace x1/x2 with the room's inner columns, 1 tile inside each wall):

```json
attack {"target": "boss", "weapon": "Platinum Bow", "ammo": "Jester's Arrow", "strategy": "hold",
        "heal_below": 0.5, "retreat_below": 0, "arena": {"x1": X1, "x2": X2}}
```

Then `wait_for_task` with a long timeout (fights took 2-2.5 game minutes) and check `get_state` between waits.
When the chosen arrows run out, the next arrows in the ammo slots fire automatically (fallback on): carry Unholy
and Flaming arrows as the backup. If the room ends up narrower than ~90 tiles, prefer `strategy "kite",
keep_distance 12` there, and expect potions to be needed.
