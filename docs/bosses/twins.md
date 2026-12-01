# The Twins: plan and benchmarks

The second mechanical boss in the [hardmode plan](../hardmode-plan.md), after [the Destroyer](destroyer.md).
Measured in test instance 2 (throwaway world copy, `dev_setup hardmode`, drawing off, max time scale) with
`scripts/engine-test/scenarios/65-twins-flat-rows.json` (the file holds the last round's variants); the arena is
built in the sky. Only one loadout has won so far, and it needs gear the character doesn't have yet (wings).

## The real kit (2026-12): not yet

Quick check at instance 0's window (1363x1360) with the real character (400 life, Cobalt Helmet + Titanium
Breastplate/Leggings, Hermes Boots + Cloud in a Bottle, no wings, all five potion buffs), this arena, `kite 28,
spazmatism_first`, 3 runs each (`scripts/engine-test/scenarios/170-twins-real-kit.json`): Cobalt Repeater + Unholy
0 of 3 (dead after 124-153 s, Spazmatism at ~35%), Laser Rifle 0 of 3 (101-118 s, ~30%). Spazmatism's dashes did most
of it. Wings first, as below; see [destroyer.md](destroyer.md) for the first mechanical boss with this kit.

## TL;DR

- On foot the Twins kill this character in ~50 s whatever the weapon or strategy: **Spazmatism's dashes** (and
  Retinazer's) are 13 px/tick, four times the run speed, from 5-15 tiles away; two thirds of all hits.
- **Wings change it**: Angel Wings + Lightning Boots doubled to tripled the time alive (90-300 s); one eye died in
  some runs. Then Spazmatism's phase-2 flamethrower (Eye Fire) is the main damage.
- **Winning now** (flight model, [flight.md](../flight.md)): Hallowed armour + Angel Wings + Lightning Boots, 500
  life, `strategy "kite", keep_distance 28, target_part "spazmatism_first"`: **7 wins in 9 runs**, ~3.5-5 min per
  fight (was 3 in 6 at keep 20 with the old code). The dodges fly, the eyes' dashes are anticipated, the player
  breaks out past an eye that pins it at an arena end, and the guns reach the kite band.
- The deaths that remain all come when Spazmatism turns to phase 2 (~2 min in) with both eyes alive: 11-16 Eye Fire
  hits in ~20 s.
- `strategy "fly_kite"` (hovering in the air) lost all 14 runs: don't use it here.
- Needed before trying it in instance 0: **wings** (Soul of Flight), Hallowed armour (Destroyer's bars), 500 life
  (Life Fruit after the first mechanical boss), Megashark + Crystal Bullets, Greater Healing Potions, all buffs.
- attack: `target "boss", weapon "Megashark", ammo "Crystal Bullet", target_part "spazmatism_first",
  strategy "kite", keep_distance 28, heal_below 0.6, retreat_below 0, arena` = a wide arena; after one eye dies
  attack goes on with the other.

## The boss (Classic, 1.4.4)

Wiki ([The Twins](https://terraria.wiki.gg/wiki/The_Twins)) and the engine (`dev_npcs`):

- **Retinazer** 20000 life, defense 10 (20 in phase 2), contact 45/67; Eye Laser 40, phase 2 Death Laser 50 (rapid
  fire 36), only with a clear line to you. **Spazmatism** 23000 life, defense 10 (28), contact 50/75; Cursed Flames 50,
  phase 2 Eye Fire (a flamethrower, 60) and fast chasing charges. Each eye turns into phase 2 below 40% life.
- Engine: right after the summon both dash at the player again and again (`ai1 = 2`): 0.77-0.8 tiles/tick
  (~13 px/tick) for ~10 ticks, then slowing, from 5-15 tiles away. Hits through Titanium + Ironskin: 22-31.
- Summon: **Mechanical Eye** (3 Lens + 5 Iron/Lead Bar + 6 Soul of Light, Mythril/Orichalcum Anvil) at night. They
  leave at dawn. Loot only when both are dead: 25-40 Soul of Sight, 15-30 Hallowed Bar.

## What the mod does for it

- `attack target "boss"` takes the nearer eye; **when it dies the task goes on with the other one** (the fight is won
  when both are dead; `result.bossKilled` only then).
- **The other eye is always watched by evasion** (it used to be ignored beyond 16 tiles, and its dashes cover that in a
  few ticks).
- `target_part: "spazmatism_first"`: Spazmatism while it is alive and in sight, then Retinazer.
- `target_part: "retinazer_first"`: the other way round (Spazmatism stays in its milder phase 1 until it is alone).
- Movement is the generic boss plan (kite along the arena, evasion against contact and projectiles). **With wings**
  ([flight.md](../flight.md)) the dodges fly (climb, hover, let go, sideways), the eyes' dashes are anticipated (each
  eye within 20 tiles is treated as if it dashed right now: a 13 px/tick dash can't be dodged once it started), plain
  jumps no longer turn into 50-70-tile wing climbs, and a boss that pins the player at an arena end is flown past
  (over it, or under it when it is high: `Breakout`). Ranged fire reaches the kite band (keep 28 fires to ~36 tiles;
  it used to stop at 25).
- `strategy "fly_kite"`: kite in the air (hover 7-13 tiles up, drop to refill, early turns). Measured worse than kite
  with flight dodges (below): don't use it for the Twins.

## Benchmarks

All: 400 life (500 where noted), Ironskin + Regeneration + Endurance + Archery, 20 Greater Healing Potions,
`heal_below 0.6`, `retreat_below 0`, Megashark + Crystal Bullets unless noted; arena: stone floor 320 wide with walls
at both ends, platform rows 8 and 16 above, `arena` 2..298. 3 runs per row, up to 300 game s. "Left %" = both eyes'
life left together (of 43000) per run, "eyes" = eyes killed per run; damage and hits are means.

Round 1 (before the other-eye fix):

| Variant | Runs | Wins | Deaths | Time alive s | Damage | Hits | Left % | Eyes |
|---|---|---|---|---|---|---|---|---|
| Titanium, Megashark + Crystal Bullets | 3 | 0 | 3 | 53 | 601 | 37 | 65, 54, 67 | 0 |
| Titanium, Megashark + Musket Balls | 3 | 0 | 3 | 52 | 610 | 36 | 71, 69, 63 | 0 |
| Titanium, Titanium Repeater + Jester's | 3 | 0 | 3 | 54 | 619 | 37 | 76, 69, 75 | 0 |
| Titanium, Daedalus Stormbow + Unholy | 3 | 0 | 3 | 53 | 618 | 37 | 74, 77, 67 | 0 |
| Hallowed, Megashark + Crystal Bullets | 3 | 0 | 3 | 46 | 588 | 26 | 68, 63, 66 | 0 |

Round 2 (other eye watched by evasion), strategies:

| Variant | Runs | Wins | Deaths | Time alive s | Damage | Hits | Left % | Eyes |
|---|---|---|---|---|---|---|---|---|
| Titanium, auto | 3 | 0 | 3 | 63 | 639 | 38 | 55, 60, 55 | 0 |
| Titanium, kite | 3 | 0 | 3 | 56 | 612 | 39 | 51, 65, 58 | 0 |
| Titanium, flee_and_shoot | 3 | 0 | 3 | 58 | 625 | 37 | 61, 55, 56 | 0 |
| Titanium, hold | 3 | 0 | 3 | 55 | 622 | 36 | 56, 58, 56 | 0 |
| Hallowed, auto | 3 | 0 | 3 | 47 | 577 | 26 | 63, 70, 70 | 0 |

Round 3, mobility:

| Variant | Runs | Wins | Deaths | Time alive s | Damage | Hits | Left % | Eyes |
|---|---|---|---|---|---|---|---|---|
| Titanium + Lightning Boots | 3 | 0 | 3 | 70 | 636 | 35 | 54, 55, 55 | 0, 0, 0 |
| Titanium + Lightning Boots + Angel Wings | 3 | 0 | 3 | 151 | 791 | 28 | 42, 49, 1 | 0, 0, 1 |
| Hallowed + boots + wings, 500 life | 3 | 0 | 2 | 187 | 982 | 27 | 45, 5, 1 | 0, 1, 1 |
| Hallowed + boots + wings, 500 life, kite | 3 | 0 | 2 | 187 | 1000 | 32 | 35, 9, 52 | 0, 1, 0 |

(The run that didn't die in each of the last two rows ran out of the 300 s with one eye left at 5% / 9%.)

Round 4, Hallowed + Lightning Boots + Angel Wings, 500 life, `target_part "spazmatism_first"`:

| Variant | Runs | Wins | Deaths | Time s | Damage | Hits | Left % | Eyes |
|---|---|---|---|---|---|---|---|---|
| auto (kite 12) | 3 | 0 | 3 | 131 | 809 | 23 | 42, 46, 46 | 0, 0, 0 |
| **kite, keep_distance 20** | 3 | **2** | **0** | 290 | 1176 | 43 | 0, 0, 2 | 2, 2, 1 |
| flee_and_shoot, keep_distance 20 | 3 | 0 | 2 | 180 | 925 | 29 | 39, 50, 7 | 0, 0, 1 |

(The third kite run ran out of the 300 s with Retinazer at 2%.) With wings, staying 20 tiles away while always moving
kept Spazmatism's flamethrower (short range) off the player: Eye Fire hits fell from ~10 to ~7 per fight and the deaths
went away; Retinazer's phase-2 lasers (Death Laser) became the main damage.

Round 5 (repeat of the best row, a longer keep, and on foot; up to 420 s):

| Variant | Runs | Wins | Deaths | Time s | Damage | Hits | Left % | Eyes |
|---|---|---|---|---|---|---|---|---|
| Hallowed + wings, 500 life, kite 20, spazmatism_first | 3 | 1 | 2 | 218 | 1180 | 39 | 0, 49, 2 | 2, 0, 1 |
| Hallowed + wings, 500 life, kite 28, spazmatism_first | 3 | 0 | 3 | 149 | 824 | 22 | 36, 38, 44 | 0 |
| Titanium on foot, kite 20, spazmatism_first | 3 | 0 | 3 | 88 | 649 | 24 | 46, 52, 46 | 0 |

**Pooled, the best setup (Hallowed + wings + boots, 500 life, kite 20, spazmatism_first): 6 runs, 3 wins, 2 deaths,
1 timeout at 2%.** Keeping 28 tiles was worse (the shots fall off and the eyes still close in); on foot the same plan
lasted 88 s instead of ~55 s but never killed an eye.

Reading it:

- Weapon and strategy hardly matter on foot: the eyes' dashes decide, and they can't be outrun or jumped over without
  flight. Lightning Boots alone help a little; wings are the step change.
- With wings the fight lasts long enough to kill one eye; the second, already in phase 2, finishes the player.

### With the flight model (rounds 6-12)

Test instance 3, `scripts/engine-test/scenarios/70-twins-fly-kite.json` (the same 300-wide arena, cleared to 120
tiles up) and `72-twins-wide-fly-kite.json` (600 wide). All: Hallowed armour + Angel Wings + Lightning Boots, 500
life, Ironskin + Regeneration + Endurance + Archery, 20 Greater Healing Potions, Megashark + Crystal Bullets,
`heal_below 0.6`, up to 420 s. Each round changed the code, so rounds aren't directly comparable.

Round 6 (flight dodges, fly_kite without early turns):

| Variant | Runs | Wins | Deaths | Time s | Damage | Hits | Left % | Eyes |
|---|---|---|---|---|---|---|---|---|
| fly_kite 20 spazmatism_first | 3 | 0 | 3 | 79 | 816 | 24 | 53, 55, 38 | 0, 0, 0 |
| kite 20 spazmatism_first | 3 | 2 | 1 | 245 | 1081 | 38 | 40, 0, 0 | 0, 2, 2 |

Round 7 (dash anticipation in every flight dodge, fly_kite turns early):

| Variant | Runs | Wins | Deaths | Time s | Damage | Hits | Left % | Eyes |
|---|---|---|---|---|---|---|---|---|
| fly_kite 20 spazmatism_first | 3 | 0 | 3 | 122 | 931 | 31 | 39, 40, 52 | 0, 0, 0 |
| kite 20 spazmatism_first | 4 | 1 | 3 | 158 | 928 | 29 | 44, 44, 37, 0 | 0, 0, 0, 2 |

A god-mode trace of kite then showed two bugs: holding jump while a plain jump rose flew the player 70-80 tiles up
(also the old code: "wings as far as holding jump uses them"), and in the air every step counted as unsafe (nothing
underfoot), so at an arena end the player hovered in place for ~20 s. Fixed for round 8; same arena and 600 wide:

| Variant | Runs | Wins | Deaths | Time s | Damage | Hits | Left % | Eyes |
|---|---|---|---|---|---|---|---|---|
| fly_kite 20 spazmatism_first | 2 | 0 | 2 | 166 | 1062 | 40 | 55, 1 | 0, 1 |
| kite 20 spazmatism_first | 4 | 2 | 2 | 249 | 1047 | 38 | 41, 0, 50, 0 | 0, 2, 0, 2 |
| 600 wide, fly_kite 20 spazmatism_first | 3 | 0 | 3 | 171 | 1086 | 34 | 38, 31, 53 | 1, 1, 0 |
| 600 wide, kite 20 spazmatism_first | 3 | 2 | 1 | 294 | 1095 | 39 | 0, 0, 51 | 2, 2, 0 |

(Two fly_kite runs didn't start: the eyes of the previous run were still there.) A second trace (god mode) logged
every hit: phase-2 Spazmatism only follows at ~4 px/tick (the player flies/sprints 6.75) and switches to 14 px/tick
dashes when left behind; the Eye Fire bursts came when it pinned the player at an arena end, 10-15 tiles off, six hits
in 4 s with knockback into the wall. Round 9 added the breakout (fly past it, over or under), rounds 10-11 repeated:

| Variant | Runs | Wins | Deaths | Time s | Damage | Hits | Left % | Eyes |
|---|---|---|---|---|---|---|---|---|
| R9 fly_kite 20 spazmatism_first | 4 | 0 | 4 | 101 | 863 | 33 | 14, 54, 45, 48 | 1, 0, 0, 0 |
| R9 kite 20 spazmatism_first | 3 | 3 | 0 | 358 | 1330 | 50 | 0, 0, 0 | 2, 2, 2 |
| R10 kite 20 spazmatism_first | 6 | 3 | 3 | 243 | 1016 | 37 | 0, 43, 0, 44, 0, 39 | 2, 0, 2, 0, 2, 0 |
| R11 kite 20 retinazer_first | 6 | 4 | 2 | 298 | 1128 | 42 | 0, 0, 0, 9, 0, 49 | 2, 2, 2, 1, 2, 0 |

Round 12: ranged fire at a boss now reaches the kite band (it stopped at 25 tiles, so keep 28 hardly shot in round 5),
and keep_distance 28; round 13 repeated the best row:

| Variant | Runs | Wins | Deaths | Time s | Damage | Hits | Left % | Eyes |
|---|---|---|---|---|---|---|---|---|
| R12 kite 28 spazmatism_first | 3 | 3 | 0 | 228 | 823 | 34 | 0, 0, 0 | 2, 2, 2 |
| R12 kite 28 retinazer_first | 3 | 2 | 1 | 185 | 805 | 28 | 41, 0, 0 | 0, 2, 2 |
| R13 kite 28 spazmatism_first | 6 | 4 | 2 | 210 | 867 | 32 | 0, 34, 0, 0, 0, 38 | 2, 0, 2, 2, 2, 0 |

**Pooled, the best setup now (kite 28, spazmatism_first, wings + Lightning Boots, Hallowed, 500 life): 9 runs, 7 wins,
2 deaths; a win takes 200-325 s and ~800 damage.** Keeping 28 tiles cut the time to a kill by a third (~230 s vs
300-360 s at keep 20) and the damage taken by a quarter.

Reading it:

- **fly_kite lost all 14 runs** (Spazmatism's contact and Eye Fire, often within 60-120 s): hovering at a steady
  height across the arena is easier to hit than sprinting on the floor and jumping/flying only to dodge. Its parts that
  work (flight dodges, dash anticipation, breakout, early turns) are now in every strategy.
- **kite + flight dodges** with the breakout: 10 wins in 15 runs at keep 20 (rounds 9-11, both target orders), 9 in
  12 at keep 28 (rounds 12-13); before (rounds 3-5, old code) 3 in 6. The deaths are nearly all the same moment: Spazmatism turning to phase 2 at ~110-170 s with
  both eyes still up (combined life left ~40-50%), 11-16 Eye Fire hits in ~20 s. A run that gets past that wins
  (~5-6 minutes).
- The fights are long: ~160-200 DPS on the eyes. More damage per second shortens the dangerous window most; the goal
  of 5 in 6 is not reached yet (7 in 9).

## Plan for instance 0 (once the gear is there)

1. After the Destroyer: Hallowed armour (Hallowed Helmet + Plate Mail + Greaves, 12/24/18 Hallowed Bars), Megashark
   (Souls of Might), Life Fruit to 500, **wings**, Lightning/Hermes Boots, Crystal Bullets (Crystal Shards), Greater
   Healing Potions, every buff.
2. Arena: a flat strip 300+ wide (600 wasn't better) or the Destroyer's sky row widened, with 2 platform rows 8
   apart, and **clear sky above it**: the flight dodges and the breakout climb 10-20 tiles (the benchmark box is
   cleared 120 tiles up; nothing there is hit).
3. At night: `use_item {item: "Mechanical Eye"}`, then as soon as `get_state` shows an eye with a position:

```json
attack {"target": "boss", "weapon": "Megashark", "ammo": "Crystal Bullet", "target_part": "spazmatism_first",
        "strategy": "kite", "keep_distance": 28, "heal_below": 0.6, "retreat_below": 0, "arena": {"x1": X1, "x2": X2}}
wait_for_task {"timeout_s": 300}
```

   A fight takes ~4 minutes: wait again while the task runs; summon right after dusk.

4. Re-test in a dev instance with the real character's gear first (`dev_setup wear`/`items`, scenario 70): the best
   loadout wins ~3 in 4. If it dies, it is at Spazmatism's phase 2: retry the next night.

## Gaps

- Spazmatism's phase-2 onset is still where 2 in 9 runs die: nothing reacts to the transformation itself (e.g.
  putting maximum distance in before it, or switching to Retinazer for a while).
- fly_kite (a hovering kite) is worse than kite; the flight model itself matches the engine, so the gap is the plan.
- Retinazer's phase-2 lasers need line of sight: a roof or wall to break it was not tried.
- Dash accessories (Shield of Cthulhu is Expert only; Tabi / Master Ninja Gear) are not used by the mod.
