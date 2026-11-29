# The Twins: plan and benchmarks

The second mechanical boss in the [hardmode plan](../hardmode-plan.md), after [the Destroyer](destroyer.md).
Measured in test instance 2 (throwaway world copy, `dev_setup hardmode`, drawing off, max time scale) with
`scripts/engine-test/scenarios/65-twins-flat-rows.json` (the file holds the last round's variants); the arena is
built in the sky. Only one loadout has won so far, and it needs gear the character doesn't have yet (wings).

## TL;DR

- On foot the Twins kill this character in ~50 s whatever the weapon or strategy: **Spazmatism's dashes** (and
  Retinazer's) are 13 px/tick, four times the run speed, from 5-15 tiles away; two thirds of all hits.
- **Wings change it**: Angel Wings + Lightning Boots doubled to tripled the time alive (90-300 s); one eye died in
  some runs. Then Spazmatism's phase-2 flamethrower (Eye Fire) is the main damage.
- **Winning so far**: Hallowed armour + wings + boots, 500 life, `strategy "kite", keep_distance 20,
  target_part "spazmatism_first"`: 3 wins, 2 deaths, 1 timeout (at 2%) in 6 runs, ~4-5 min per fight. Rough odds:
  coin flip. More defense, Life Fruit and a better gun are what would push it.
- Needed before trying it in instance 0: **wings** (Soul of Flight), Hallowed armour (Destroyer's bars), 500 life
  (Life Fruit after the first mechanical boss), Megashark + Crystal Bullets, Greater Healing Potions, all buffs.
- attack: `target "boss", weapon "Megashark", ammo "Crystal Bullet", target_part "spazmatism_first",
  strategy "kite", keep_distance 20, heal_below 0.6, retreat_below 0, arena` = a wide arena; after one eye dies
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
- Movement is the generic boss plan (kite along the arena, evasion against contact and projectiles); wings are used
  as far as holding jump uses them.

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

## Plan for instance 0 (once the gear is there)

1. After the Destroyer: Hallowed armour (Hallowed Helmet + Plate Mail + Greaves, 12/24/18 Hallowed Bars), Megashark
   (Souls of Might), Life Fruit to 500, **wings**, Lightning/Hermes Boots, Crystal Bullets (Crystal Shards), Greater
   Healing Potions, every buff.
2. Arena: a flat surface strip 300+ wide or the Destroyer's sky row widened, with 2 platform rows 8 apart.
3. At night: `use_item {item: "Mechanical Eye"}`, then as soon as `get_state` shows an eye with a position:

```json
attack {"target": "boss", "weapon": "Megashark", "ammo": "Crystal Bullet", "target_part": "spazmatism_first",
        "strategy": "kite", "keep_distance": 20, "heal_below": 0.6, "retreat_below": 0, "arena": {"x1": X1, "x2": X2}}
wait_for_task {"timeout_s": 300}
```

   A fight takes ~5 minutes: wait again while the task runs; summon right after dusk.

4. Re-test in a dev instance with the real character's gear first (`dev_setup wear`/`items`): only one loadout has
   won, half of its 6 runs.

## Gaps

- No dash dodge that beats a 13 px/tick charge on foot; flight is only what holding jump does (no hovering, no
  deliberate flying above the eyes). A wing-aware plan (fly up out of the dash line, as players do) is the next step.
- Retinazer's phase-2 lasers need line of sight: a roof or wall to break it was not tried.
- Dash accessories (Shield of Cthulhu is Expert only; Tabi / Master Ninja Gear) are not used by the mod.
