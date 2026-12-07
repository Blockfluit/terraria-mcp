# Lunar Events (the four Celestial Pillars): plan and benchmarks

The Lunar Events start the moment the [Lunatic Cultist](lunatic-cultist.md) dies; [Moon Lord](moon-lord.md) comes after
the fourth pillar. I measured each pillar alone in test instance 3 (a throwaway world copy, drawing off, max time
scale) with `scripts/engine-test/scenarios/81-pillar-*.json`: a 400-wide stone floor in the open sky, the pillar
spawned 70 tiles from the player (`dev_setup spawn LunarTower*`), its shield at 100 (`pillar_shields`), **natural
spawns on** (the pillar's own enemies come in as in the real event). Nothing in the copy's terrain was used; where the
real pillars stand is only known in instance 0 from their map icons.

**Real 2026-12 kit (Hallowed Repeater, Chlorophyte, 500 life): see [Real kit (2026-12)](#real-kit-2026-12). Round 3 (2026-12-07: research, Beetle + Unholy Arrows, the walk-in): see [Round 3](#round-3-2026-12-07-research-the-2026-12-07-kit-selenians-walk-in); Nebula shots and the dodge: [Nebula](#nebula-what-shoots-and-the-dodge-2026-12-07); Solar leaps and rolls: [Solar](#solar-selenian-leaps-sroller-rolls-2026-12-07); Vortex shots and Distorted: [Vortex](#vortex-what-shoots-distorted-and-the-dodge-2026-12-07).**

## TL;DR

- **Loading the world resets every live pillar's shield to 100** (vanilla `WorldFile` load sets `ShieldStrengthTower* = ShieldStrengthTowerMax`;
  real play lost a Nebula shield at ~30 left to a redeploy). Finish a pillar's shield in one game session: no `dev-reload.sh`,
  no quitting while a shield is part-way down. Deaths and recalls keep the count.
- **A pillar falls mortal over two lives; not yet in one.** The shield count stays when the player dies (the pillar
  stays too, and in the second-life test it started at full life), so this is a real route, not a test shortcut (only the walk back is skipped in the engine).
  - **Solar Pillar, life 1:** grounded (no wings, so Crawltipedes leave the player alone), Venus Magnum + Crystal
    Bullets, strategy auto, never shooting through a Selenian. A life is worth 24-100 of the 100 shield kills (median
    ~64); 2 of 12 lives broke the whole shield.
  - **Solar Pillar, life 2 (shield already down):** **2 of 3 destroyed the pillar in ~50 s**, the third left it at 6%.
  - Vortex and Nebula second lives take the pillar down to 29-79% before dying; Stardust's shield is the slowest
    (5-45 kills a life).
- **Solar (2026-12-07): Selenian leaps and Sroller rolls are forecast** (they leap/roll at 16 px/tick at the head;
  the dodge must start before): Selenian damage a life 444 → 248, the pillar 67% → 86% a life with the shield down,
  walk-ins 43-67% → 75-84%. Crawltipedes (dive only at a player with no ground within 15 tiles below) are the open gap.
- **Vortex (2026-12-07):** Storm Diver volleys are forecast from their 30-tick charge, Alien Goop on its real arc, a
  Distorted player floating: shield-down lives 24 → 38 s and 15% → 32% of the pillar a life; shield-up unchanged
  (~12 kills a life). The Divers' lasers are still ~70% of the damage.
- **What the research said, and what held up in the engine** (round 2 below):
  - Selenians reflect bullets: real (half the Solar hits). Shooting only when no Selenian is near the line of fire
    halved that.
  - "Rockets are safe": only half true. Rocket I is reflected now and then, and Rocket I and grenades hurt the player
    at every pillar (`projectile Rocket` in the hit lists, even with no Selenian around).
  - Stay on the ground at Solar: helps.
  - Nano Bullets (Confused) at Vortex/Nebula: more kills per life (up to ~75).
  - A corridor, the edge of the zone, retreating to heal: no help here.
  - A defensive kit (Beetle armour, Frozen Turtle Shell, Cross Necklace, Charm of Myths) beats the Shroomite damage kit.
- **Bug fixed on the way:** a pillar off screen was "carried along its last motion" like a boss out of sight. The
  kite then ran 200+ tiles away from it, and the pillar was barely shot after its shield fell. Now the pillar's place
  is always known (it is on the map and never moves).
- **What the mod does:** `attack target "pillar"` (the nearest pillar; their map icons show where they are):
  - The pillar anchors the fight: kite around it inside the arena, evasion against everything near.
  - While the shield holds, the shots go at its enemies: shooters first (Flow Invaders, Twinkle Poppers and Alien
    Queens count), then the nearest; never a spinning Selenian and never with one near the line of fire (a walking
    Selenian is shot).
  - Once the shield is down, the shots go at the pillar out to 50 tiles. At Solar, while a Selenian blocks the line,
    an enemy is shot instead.
  - Progress, `result.shieldKillsLeft` and `get_state.lunar` show each shield's kills left.

## The event (Classic, 1.4.4)

From the wiki ([Lunar Events](https://terraria.wiki.gg/wiki/Lunar_Events),
[Celestial Pillars](https://terraria.wiki.gg/wiki/Celestial_Pillars)) and the engine.

- **Start:** the Cultist's death. Four pillars rise in four sections of the world (the nearest two ~1/5 of the map
  from the centre, the farthest ~3/5). Their icons show on the map; get_state lists them under `lunar.pillars`
  (name, alive, shieldKillsLeft, x, y), and the boss list gives their positions (map icons are fair).
- **Pillars** (Solar 517, Vortex 422, Nebula 507, Stardust 493): 20000 life, defense 20, no contact damage, boss
  health bars (shield over life). Shield: 100 kills of the pillar's own enemies in its zone (~250 tiles around it;
  50 after the first Moon Lord kill). Engine: at 300+ tiles from the pillar nothing spawned and the count didn't move;
  at 150-230 the zone still held.
- **Own attacks:** Solar throws fragments that fall and explode; Vortex opens portals with lightning or Alien Hornets;
  Stardust draws constellations that spawn its enemies; Nebula none.
- **Enemies that hurt most** (engine hit lists, mortal and god mode):

| Pillar | Hits by (most first) | Dies in (mortal) |
|---|---|---|
| Solar | own bullets reflected (Selenian, Crawltipede: ~half the hits), Solar Flare, Crawltipede, Sroller | 85-150 s |
| Vortex | Vortex Laser (Storm Diver) nearly all, Alien Goop (Alien Queen), Vortex Lightning | 25-60 s |
| Nebula | Nebula Laser and Piercer (Floater, Predictor), Evolution Beast, Brain Suckler | 22-125 s |
| Stardust | Milkyway Weaver, Star Cells, Twinkles, Flow Invader, Stardust Laser (Stargazer) | 40-110 s |

- **Drops:** each pillar its fragments (Solar/Vortex/Nebula/Stardust). After the fourth: "Impending doom
  approaches...", Moon Lord 60 s later (leaving the world then cancels it).

## What the mod does for it

- **`attack target "pillar"`** (`PillarRules`, Core, tested; glue in `AttackTask`, `CombatCommands`):
  - Picks the nearest living pillar (map icons: any distance).
  - The pillar is the boss of the fight from the start: `BossMovement` kites around it inside `arena`, evasion
    watches every hostile and projectile near, wings fly the dodges.
  - **Shield up:** aims at its enemies (`PillarRules.PickEnemy`): a shooter in line of sight within 50 tiles first
    (Storm Diver, Vortexian, Nebula Floater, Predictor, Evolution Beast, Stargazer, Drakomire and rider), else the
    nearest; never a Selenian that is spinning or about to before the shot lands (only the spin reflects;
    `PillarRules.SelenianReflects`). Flow Invader, Twinkle Popper and Alien Queen count as shooters.
  - **Shield down:** the pillar itself (a recent event says so). Succeeds with `destroyed the X Pillar`.
    The kite then stays within 30 tiles of the pillar's column (`PillarRules.FightArena`): on screen and in range.
  - Progress starts with `X Pillar shield: N kills left` / `shield down: life/max`.
- **`get_state.lunar`:** `{pillars: [{name, alive, shieldKillsLeft, x, y}], moonLordCountdownS}` while the event is
  up; pillars count as seen in the boss list (their positions).
- `get_boss_info {boss: "pillars"}`: `BossFacts.LunarEvents`.
- **Dev:** `dev_setup lunar_event`, `pillar_shields`, `spawn LunarTowerSolar|Vortex|Nebula|Stardust`.

## Benchmarks

**Every run:** the player at x 0, the pillar 70 tiles away, 400-wide floor, natural spawns on, noon, `attack
{"target": "pillar", "weapon": "Megashark", "ammo": ..., "strategy": "kite", "keep_distance": 20, "heal_below": 0.6,
"retreat_below": 0, "arena": the floor}` for up to 900 game s. Kit: Shroomite Helmet + Breastplate + Leggings, Angel
Wings, Lightning Boots, Ranger Emblem, Cross Necklace, Philosopher's Stone, 500 life, 30 Greater Healing Potions,
Ironskin, Regeneration, Endurance, Swiftness, Wrath, Lifeforce, Rage, Heart Lamp, Cozy Fire.

God-mode probes (one run each, the player never dies):

| Pillar | Result | Time s | Hits | Shield kills seen |
|---|---|---|---|---|
| Solar | destroyed | 586 | 154 | 71 tracked |
| Vortex | destroyed | 540 | 169 | 89 tracked |
| Nebula | destroyed | 494 | 132 | 87 tracked |
| Stardust | destroyed | 453 | 186 | 95 tracked |

(Before the pillar became the fight's anchor the first probes stalled: the all-mode chase walked off the floor or
froze next to a Brain Suckler; 3 of 4 were stopped by the 20 s watchdog.)

Mortal runs (3 each; "tank2" = Beetle Helmet + Shell + Leggings, Angel Wings, Lightning Boots, Frozen Turtle Shell,
Cross Necklace, Charm of Myths, as for [Moon Lord](moon-lord.md)):

| Pillar | Variant | Deaths | Lived s | Damage | Hits | Kills tracked |
|---|---|---|---|---|---|---|
| Solar | Megashark + Crystal | 3 | 53-124 | 883 | 27 | 14 |
| Solar | Megashark + Chlorophyte | 3 | 111-148 | 1050 | 42 | 26 |
| Solar | Chlorophyte, shooters first | 3 | 86-114 | 924 | 37 | 15 |
| Vortex | Megashark + Crystal | 3 | 29-32 | 594 | 8 | 7 |
| Vortex | Megashark + Chlorophyte | 3 | 29-35 | 580 | 8 | 10 |
| Vortex | Beetle tank, Chlorophyte | 3 | 42-95 | 764 | 16 | 7 |
| Vortex | Chlorophyte, keep 32 | 3 | 25-45 | 570 | 7 | 9 |
| Vortex | Chlorophyte, fly_kite 24 | 3 | 22-38 | 555 | 8 | 11 |
| Vortex | Chlorophyte, shooters first | 3 | 28-41 | 548 | 7 | 7 |
| Vortex | stone box + Daedalus Stormbow, hold | 1 | 43 | 686 | 19 | 0 |
| Nebula | Megashark + Crystal | 3 | 28-57 | 609 | 11 | 10 |
| Nebula | Megashark + Chlorophyte | 3 | 22-102 | 815 | 12 | 22 |
| Nebula | Beetle tank, Chlorophyte | 3 | 69-103 | 847 | 23 | 15 |
| Nebula | Chlorophyte, keep 32 | 3 | 35-79 | 694 | 11 | 18 |
| Nebula | Chlorophyte, fly_kite 24 | 3 | 37-46 | 616 | 10 | 13 |
| Nebula | Chlorophyte, shooters first | 3 | 46-125 | 994 | 15 | 19 |
| Nebula | stone box + Daedalus Stormbow, hold | 1 | 23 | 644 | 17 | 0 |
| Stardust | Megashark + Crystal | 3 | 41-109 | 770 | 15 | 19 |
| Stardust | Megashark + Chlorophyte | 3 | 61-96 | 836 | 15 | 37 |
| Stardust | Chlorophyte, shooters first | 3 | 51-78 | 796 | 14 | 16 |
| Solar | tank2, Chlorophyte (*) | 3 | 129-589 | 2341 | 99 | 21 |
| Vortex | tank2, Chlorophyte (*) | 3 | 45-61 | 741 | 15 | 3 |
| Nebula | tank2, Chlorophyte (*) | 3 | 43-149 | 1029 | 25 | 10 |
| Stardust | tank2, Chlorophyte (*) | 3 | 94-154 | 1157 | 36 | 17 |

(*) These runs came after the Moon Lord benchmarks had set the copy's `downedMoonlord`, which caps every shield at 50:
the one "broken" Solar shield was a 50-kill shield. Round 2 sets `downed.moonlord: false`.

"Kills tracked" counts the enemies the attack aimed at and saw die (it undercounts: homing bullets kill others too).
Vortex god-mode by distance (240 s each): 70 tiles 71 hits / 88 kills, 150-230 tiles 58 / 85, 300+ tiles outside
the zone 0 / 9.

**What the numbers say:**

- **A life is worth ~5-35 shield kills.** The shield needs 100: 3-15 lives per pillar with this kit.
- **Vortex is the hardest:** Storm Diver lasers decide it in half a minute whatever the strategy.
- **Chlorophyte Bullets** kill more per life than Crystal (homing into the swarm), except where it doesn't matter.
- **Solar:** half the hits are the player's own reflected bullets. Rolling Selenians are skipped as targets, but
  shots at other enemies still hit Selenians and Crawltipedes in the way.

## Round 2: how players beat the pillars, tried in the engine

**Research** ([Celestial Pillars](https://terraria.wiki.gg/wiki/Celestial_Pillars) tips,
[Guide:Lunar Events strategies](https://terraria.wiki.gg/wiki/Lunar_Events_strategies)):
- **Gear:** ranged players use Shroomite, often with a sturdier chest, and Xenopopper / Chain Gun + Crystal or
  Chlorophyte Bullets, Tsunami, Snowman Cannon. **Nano Bullets** confuse Storm Divers. Charm of Myths for potions,
  wings required.
- **Solar:** stay on the ground (Crawltipedes chase only flyers). Selenians reflect bullets and arrows; "rockets are
  safe". Kill Corites first.
- **Vortex:** cover works (its enemies and lasers don't pass blocks); a 2x4 tunnel under the pillar; kill Storm Divers
  first; fly in tall waves.
- **Nebula:** stay airborne (Evolution Beasts charge grounded players); a sky box; kill Brain Sucklers at once.
- **Stardust:** keep away from the pillar (it spawns enemies above itself); 2-block walls stop all but Milkyway
  Weavers; Star Cells split.
- **General:** stand near the edge of the zone and retreat to heal when low, come back. The shield count stays.

**What changed in the mod:**
- `result.shieldKillsLeft`, plus a "shields broken / shield kills left" bench column (Core `AttackStats`, `lib.mjs`).
- Rocket launchers are allowed with tile-safe rockets (Rocket I/III, Cluster Rocket I, Mini Nuke I).
- The Selenian line-of-fire guard (`PillarRules.InLineOfFire`, 4 tiles, also where it rolls in 15 ticks).
- Pillars are always located.
- Runner: `stop_if_succeeded`, `bench_from_attack`; a death during a `run_s` step ends a benchmark run.

**Results** (3 runs each unless noted, full 100-kill shields; "kills/life" = 100 minus the shield left at death):

| Pillar | Setup | Lives | Kills/life | Shields broken | Pillar |
|---|---|---|---|---|---|
| Solar | grounded (no wings, + Ranger Emblem), Megashark + Chlorophyte | 3 | 21-100 | 1 | died on it at 100% |
| Solar | grounded, Grenade Launcher + Rocket I | 3 | 55-61 | 0 | grenades hit the player |
| Solar | grounded, Rocket Launcher + Rocket I (kite / auto, also with the guard) | 9 | 11-64 | 0 | rockets hit the player |
| Solar | grounded + guard, Megashark + Crystal | 4 | 12-45 | 0 | |
| **Solar** | **grounded + guard, Venus Magnum + Crystal, auto** | 12 | **24-100 (median ~64)** | **2** | **91% at best (before the pillar fix)** |
| Solar | same, arena ±45 around the pillar | 3 | 24-59 | 0 | |
| **Solar, 2nd life** | **shield already down, same kit** | 3 | - | - | **2 destroyed (~50 s), 1 left at 6%** |
| Vortex | tank2, Nano Bullets, kite 20 | 6 | 4-74 | 0 | |
| Vortex | tank2, Nano Bullets, fly_kite 24 | 3 | 8-30 | 0 | |
| Vortex | tank2, Rocket Launcher | 3 | 6-22 | 0 | |
| Vortex, 2nd life | shield down, tank2 Nano kite 20 | 6 | - | - | 29-100% left |
| Nebula | tank2, Nano Bullets, fly_kite 24 | 6 | 16-72 | 0 | |
| Nebula | tank2, Rocket Launcher, fly_kite 24 | 3 | 19-32 | 0 | |
| Nebula, 2nd life | shield down, tank2 Nano fly_kite 24 | 6 | - | - | 48-100% left |
| Stardust | tank2, Chlorophyte, kite 20 | 3 | 11-21 | 0 | |
| Stardust | tank2, Nano Bullets, fly_kite 24 (also ±45) | 6 | 8-51 | 0 | |
| any | retreat at 35% out of the zone (`explore` away, `wait`, back) | 12 | 4-36 | 0 | died while retreating: the enemies follow |

Earlier round-2 runs with a stone corridor (roof over the floor) and the fight right next to the pillar: no better.
Probe: Rocket I at six Selenians came back once in ~7 shots; Crystal Bullets 5 of 6.

## Real kit (2026-12)

**Verdict: no pillar falls in one life with the real kit (0 of 40 first lives). Die and retry works, because the shield
count and the pillar's damage both stay through a death. Expected lives: Solar ~6, Nebula ~7, Stardust ~9, Vortex
~11, ~34 in all. That needs a fix that ships with this: once the shield was down, the bot used to run laps far from
the pillar and hardly shot it.** Measured 2026-12-06 in test instance 2 with
`scripts/engine-test/gen-pillars-real-kit.py` → `220-pillars-real-kit.json`.

**The scene:** the 81-pillar floor (400-wide stone, the pillar 70 tiles from the player) at 0.57 × the surface depth.
The first try in the open sky had Wyverns. Natural spawns on, `downedMoonlord` off (100-kill shields), instance 0's
window (1363×1360, 75 tiles across). Every run is one life: "L1" starts from a full shield, "L2" with the shield
already down and the pillar at full life.

**The kit:** 500 life; Chlorophyte Helmet (ranged), Plate Mail, Greaves; Band of Regeneration, Hermes Boots, Cross
Necklace, Cloud in a Bottle (Warding) + Harpy Wings (Guarding); Hallowed Repeater + Chlorophyte Arrows; 15 Greater
Healing; Ironskin, Regeneration, Swiftness, Archery, Heart Lamp, Cozy Fire. Reflexes: quick heal 0.6, auto-defend on,
no emergency item. Call: `attack {target: "pillar", weapon: "Hallowed Repeater", ammo: "Chlorophyte Arrow", strategy:
"auto", heal_below: 0.6, retreat_below: 0, arena: the floor}`.

**The fix (Core `PillarRules.FightArena`, tested):** once the shield is down, the kite's arena is clipped to the
pillar's column ±30 tiles. Before, `auto` ran laps over the whole 380-wide arena, 70-260 tiles from the pillar. It
was off screen (37 tiles to each side) and out of range, so it got shot in 4 of 50 lives (pillar damage per life: 0%
in 46 lives, at most 50%). With the fix every life damages it (table below). While the shield holds, nothing
changes: a ±60 arena around the pillar made L1 no better (below).

| Pillar | Life | Setup (10 runs each) | Kills per life (shield) | Pillar damage per life | Destroyed | Life s |
|---|---|---|---|---|---|---|
| Solar | L1 | **wings on**, auto | 14-47, median 31 | - | 0 | 77 |
| Solar | L1 | wings off (grounded), auto | 7-21, median 16 | - | 0 | 40 |
| Solar | L1 | wings off, Unholy Arrows (2 runs) | 15, 36 | - | 0 | 50 |
| Solar | L1 | wings, arena pillar ±60 | 18-51, median 31 | - | 0 | 653 (7 of 10 lived 900 s) |
| Solar | L2 | **wings on**, auto | - | 51-100%, median 68% | **3** | 49 |
| Solar | L2 | wings off | - | 22-54%, median 37% | 0 | 34 |
| Nebula | L1 | auto | 16-38, median 22 | - | 0 | 49 |
| Nebula | L1 | + Endurance, Wrath | 11-42, median 22 | - | 0 | 50 |
| Nebula | L1 | fly_kite 24 (2 runs) | 13, 16 | - | 0 | 35 |
| Nebula | L2 | auto | - | 36-66%, median 42% | 0 | 29 |
| Vortex | L1 | auto | 6-19, median 15 | - | 0 | 37 |
| Vortex | L1 | + Endurance, Wrath | 5-29, median 15 | - | 0 | 45 |
| Vortex | L1 | kite 20 (2 runs) | 8, 12 | - | 0 | 30 |
| Vortex | L2 | auto | - | 11-64%, median 27% | 0 | 22 |
| Stardust | L1 | auto | 9-71, median 37 | - | 0 | 57 |
| Stardust | L1 | arena pillar ±60 | 6-28, median 16 | - | 0 | 27 |
| Stardust | L2 | auto | - | 10-27%, median 18% | 0 | 25 |
| Solar | L1 | upgrade: Beetle Helmet/Shell/Leggings instead of Chlorophyte | 4-20, median 10 | - | 0 | 83 |
| Solar | L1 | upgrade: Megashark + Chlorophyte Bullets | 20-53, median 36 | - | 0 | 81 |
| Vortex | L1 | upgrade: Beetle armour | 1-6, median 4 | - | 0 | 32 |
| Vortex | L1 | upgrade: Megashark + Chlorophyte Bullets | 3-18, median 10 | - | 0 | 30 |

**Upgrades:** Beetle armour is far worse: it drops the ranged Chlorophyte set (its damage and the Leaf Crystal) for
melee defense. The Megashark is about even (a little better at Solar, worse at Vortex). Neither is worth the trip. Martian
Madness loot wasn't measured: the Saucer can't be farmed with this kit ([martian-saucer.md](martian-saucer.md)).

**Die and retry** (a Monte Carlo over the measured lives: L1 lives until the shield is down, then L2 lives until the
pillar dies). The pillar keeps its damage: in the 1.4.4 source its +200/s heal while the player is over 125 tiles
away never fires, because its counter is reset every tick it doesn't reach 60. Each life drinks one Greater Healing
Potion (Potion Sickness).

| Pillar | Lives: mean (median, 90%) | Fight time (no walks) | Greater Healing |
|---|---|---|---|
| Solar (wings on) | 5.6 (6, 7) | ~6.5 min | ~6 |
| Nebula | 7.2 (7, 8) | ~5 min | ~7 |
| Stardust | 9.4 (9, 11) | ~5.5 min | ~9 |
| Vortex | 11.4 (11, 13) | ~6 min | ~11 |

Each death adds the respawn plus the walk from the bed to the pillar, which takes minutes.
Endurance + Wrath save ~1 life at Vortex and nothing elsewhere.

**What the hits are:** Solar: Solar Flares, Selenians, Corites, Srollers, Drakomires, now and then a reflected
Chlorophyte Arrow. Nebula: Nebula Lasers, Piercers, Spheres. Vortex: Storm Diver lasers (most), Alien Goop, Vortex
Lightning. Stardust: Twinkles, Star Cells, Milkyway Weavers, Flow Invaders.

### Plan for instance 0 (real kit)

1. **Order:** Solar (fewest lives, and its fragments come first) → Nebula → Stardust → Vortex. Before each one, put
   a bed (spawn point) at the nearest safe spot you have: every death walks from there.
2. **Arena:** the flattest open ground within ~60 tiles of the pillar, a ~100-200 tile stretch, from the map. No roof
   is needed. Keep the wings on everywhere, Solar too (grounded did worse here).
3. **Each life:**
   - `set_reflexes {auto_defend: true, quick_heal_threshold: 0.6, emergency_item: ""}`
   - drink Ironskin, Regeneration, Swiftness, Archery (+ Endurance, Wrath if you have them)
   - place the Heart Lantern + Campfire at the arena's edge on the first trip
   - walk to within ~60 tiles of the pillar, then call:

```json
attack {"target": "pillar", "weapon": "Hallowed Repeater", "ammo": "Chlorophyte Arrow", "strategy": "auto",
        "heal_below": 0.6, "retreat_below": 0, "arena": {"x1": X1, "x2": X2}}
wait_for_task {"timeout_s": 300}
```

4. **After a death:** respawn, re-buff, walk back and send the same call. `get_state.lunar` shows the shield kills
   left. With the shield down the same call goes at the pillar and keeps within 30 tiles of it.
5. **Ammo:** 30-290 Chlorophyte Arrows a life (median ~100), ~3500-4000 for all four: 5000 is enough. **Potions:** ~35 Greater Healing for
   the whole event; brew or buy more before the Cultist.
6. **After the fourth:** Moon Lord in 60 s ([moon-lord.md](moon-lord.md)).

## Round 3 (2026-12-07): research, the 2026-12-07 kit, Selenians, walk-in

Real play that day: 14 deaths, 10 at Stardust (Star Cells, Flow Invaders, Milkyway Weavers, Twinkles: life 290 → 37 in
~10 s with Potion Sickness up), most of the later ones on the **walk-in** (before the attack or within 17 s of it), one
walking the surface through the Vortex zone (Storm Diver lasers, Alien Hornets).

### What strong players do (1.4.4)

Sources: [Celestial Pillars](https://terraria.wiki.gg/wiki/Celestial_Pillars) (tips),
[Guide:Lunar Events strategies](https://terraria.wiki.gg/wiki/Lunar_Events_strategies),
[Star Cell](https://terraria.wiki.gg/wiki/Star_Cell), [Flow Invader](https://terraria.wiki.gg/wiki/Flow_Invader),
[Selenian](https://terraria.wiki.gg/wiki/Selenian), [Stardust Pillar](https://terraria.wiki.gg/wiki/Stardust_Pillar),
[practicalgameguide: mostly surviving the pillars](https://practicalgameguide.blogspot.com/2018/03/terraria-mostly-surviving-lunar-pillars.html),
and the 1.4.4.9 source (tModLoader's `NPC.AI`, decompiled) for the mechanics marked "source".

- **General:** wings, defense potions (Ironskin, Endurance, Lifeforce), Heart Lantern + Campfire, Archery/Wrath; fight
  near the zone's edge and pull back to heal (the shield count stays); weapons from the first pillar help with the
  rest; a fragment trail from a kill to the pillar shows the kill counted.
- **Solar:** stay on the ground (Crawltipedes go for flyers); kill Corites first; Selenians reflect bullets, arrows and
  darts **only while they spin** (source, `AI_003` type 419: `reflectsProjectiles` is set only in the spin; after
  landing a Selenian walks ~60 ticks before it can wind up for 6 ticks and lunge at the player's head at 16 px/tick).
  Rockets are never reflected. A spinning Selenian takes triple damage from what it can't reflect.
- **Vortex:** Storm Divers first (Nano Bullets confuse them); Alien Queens' goop gives Distorted, which leaves you
  open to the Divers; kill Larvae before they grow; weave up and down; on the ground the Hornets and Divers reach you
  less; its enemies and lasers don't pass blocks, so cover works (slowly); a 2×4 tunnel under the pillar.
- **Nebula:** Brain Sucklers at once (they blind); Evolution Beasts hit grounded players, so stay airborne; Floaters
  teleport when hit, don't fly straight lines near them; a small sky room blocks the Floater lasers.
- **Stardust:** keep away from the pillar (its enemies come above it); Star Cells split into 1-4 Mini Star Cells
  (fewer while many are alive) that grow back; the minis don't count, the regrown ones do (a farm: pop one away from
  the pillar and let it regrow); splash weapons clear a split; Star Cells **charge only with a clear line to the
  player** (source: they fall back to wandering without one), so blocks stop them; Flow Invaders hover ~15 tiles
  above the player, fire their orbiting minions (120 damage each, ~1 every 1.2 s) and throw all left when they die:
  kill them soon after they come and be ready to dodge their death; Stargazers need a line of sight; 2-block walls
  stop all but Milkyway Weavers (only their head can be hurt).

### What the engine says with the 2026-12-07 kit

Kit: Beetle Helmet/Shell/Leggings, Harpy Wings (Guarding), Band of Regeneration, Hermes Boots, Cross Necklace, Cloud in
a Bottle (Warding), Hallowed Repeater + **Unholy Arrows**, 15 Greater Healing, Ironskin/Regeneration/Swiftness/Archery,
Heart Lamp, Cozy Fire; `attack {target: "pillar", strategy: "auto", heal_below: 0.6}` on the 220 sky floor (variants
`now Beetle Unholy …` in `gen-pillars-real-kit.py`). 6 lives each; "kills" = shield kills in the life (L1, from a full
shield), "pillar %" = the pillar's life taken in the life (L2, shield down).

| Pillar | Shield kills a life (L1): mean, median | Pillar life taken a life (L2): mean, median | Life s (L1 / L2) | Lives for the pillar (die and retry) |
|---|---|---|---|---|
| Solar | 16, 15 (n 18) | 62%, 62% (n 12; 2 destroyed in one life) | 80 / 74 | ~6 + 2 |
| Vortex | 10, 10 (n 12) | 20%, 21% (n 18) | 40 / 26 | ~10 + 5 |
| Nebula | 16, 16 (n 12) | 36%, 30% (n 12) | 60 / 40 | ~6 + 3 |
| Stardust | 38, 33 (n 12) | 13%, 12% (n 18) | 64 / 35 | ~3 + 8 |

(The 18-run rows pool three 6-run batches on the same code: single 6-run means moved by up to ±12, so only big
differences count.)

**Every life drinks exactly one Greater Healing**: lives last 26-93 s and Potion Sickness lasts 60 s, so a life is
~500 + 150 life and ends at ~650-900 damage taken. What takes it (hits a life, most first):

| Pillar | Shield up (L1) | Shield down (L2) |
|---|---|---|
| Solar | **Selenian contact 7-17** (it was never shot), own Unholy Arrows reflected 3-15, Sroller, Corite, Solar Flare | Sroller, Solar Flare, Drakomire (+ rider), Selenian |
| Vortex | Storm Diver lasers (6-11, ~450-650 damage), Alien Goop / Queen | Storm Diver lasers (320-730 damage in **15-30 s lives**) |
| Nebula | Nebula Laser, Piercer, Evolution Beast, Brain Suckler | Nebula Laser, Piercer, Evolution Beast, Sphere |
| Stardust | Milkyway Weaver, Star Cell, Twinkle, Flow Invader minions | Milkyway Weaver, Star Cell, Stargazer, Flow Invader (lives 25-53 s, the pillar loses only ~14%) |

### What was tried, and what changed

| Change (pillar) | Before | After | Verdict |
|---|---|---|---|
| **Walk-in: `move_to defend:true` through the zone** (Stardust, Vortex; 330-tile walk, shield down; `225-pillars-walk-in.json`) | died on the walk 11 of 12 (auto-defend stopped the walk for every enemy), pillar 1% a life | **0 of 12 died on the walk**, pillar 18% (Stardust) / 15% (Vortex) a life | **kept:** in a pillar zone auto-defend no longer pauses move_to (`PillarRules.WalkUninterruptible`, the game's tower-zone flag); passing fire still shoots |
| Walk-in: `move_to defend:false` (Stardust, Vortex) | | 1 of 12 died on the walk; pillar 18% / 16% a life | the old recipe, fine |
| **Walk-in: `attack target "pillar"` started at the zone edge** (arena = the whole walk, Stardust, Vortex) | | 0 of 12 died on the walk; **pillar 21% / 23% a life, lives 55 / 40 s** | best on open ground: the kite walks in fighting |
| Selenians: only a spinning one (or one whose cooldown ends before the arrow lands) counts as reflecting; walking ones are shot and no longer block the line (Solar, 12 lives each) | L1 16 kills (median 15); L2 62%, 2 of 12 destroyed in one life | L1 18 (median 17); L2 68%, 4 of 12 destroyed in one life | kept (source-exact; the gain is inside the noise; Selenian contact hits stayed ~12 a life) |
| Near enemies (≤10 tiles) before shooters while the shield holds (all four, 6 lives) | Stardust 46, Solar 20 | Stardust 31, Solar 14 | dropped |
| Shield down: near enemies / shooters within 25 tiles before the pillar ("enemies_first"; Stardust, Vortex, 6 lives) | 14% / 25% a life | 4% / 4% a life, lives no longer | dropped: the pillar is the fastest way to end it |
| Kill-first list (wiki): Flow Invader, Twinkle Popper and Alien Queen join the shooters shot first while the shield holds | | (in every "after" run above) | kept |

**Why the deaths come so fast and what does not fix them:** every life is one Greater Healing (Potion Sickness 60 s,
lives 26-93 s). At Vortex and Stardust with the shield down a life is 25-35 s whatever the target choice: the lasers and
Milkyway Weavers decide it. Shooting the threats instead of the pillar only lost pillar damage. The lever that works
is not dying on the way in and spending each life's ~30 s on the pillar.

**Not done (gaps):** floating fragments (they ignore gravity, ~25 tiles up after the kill) can't be reached by
`pick_up_items` / `move_to` ("goal_not_standable"); build a platform row up to them (`build_platforms`) until pickup
can fly. A roofed or walled arena (Star Cells charge only with a clear line; Vortex lasers stop at blocks) and the
Star Cell regrow farm weren't measured with this kit.

### Nebula: what shoots and the dodge (2026-12-07)

Real play: deaths to Nebula shots on the walk-in (4 hits of 69-83 in under 10 s from Floaters off screen, the walk going
straight on) and at the zone edge (445 damage in a 122 s attack).

**The shots (1.4.4.9 source, `Projectile.AI` / `NPC.AI` decompiled; Classic damage from the wiki):**

| Shot | From | Motion | Blocks | When |
|---|---|---|---|---|
| Nebula Laser (576), 130 | Nebula Floater (420)'s 3 Nebula Eyes (574, orbiting it) | straight, 8 px/tick × 3 updates a tick = **24 px/tick**, ±50 px aim noise × 0.8-1.2, 300 tiles | stopped | each eye every 3 s (~1 laser/s a Floater), **only with a clear line from the eye**, no range limit; the Floater keeps within 25 tiles, teleports every 8 s (1/6 when hit) to a spot 12-20 tiles from you |
| Nebula Piercer (573) | Predictor (424): 4 at once | hangs by it 90 ticks, then flies at **20 px/tick** at you (±50 px noise) | stopped | its ranged attack |
| Nebula Sphere (575), 100 | Evolution Beast (423) | **homes**: 5 px/tick, v = (9v + 5·dir)/10 each tick (turns in ~10 ticks), stops turning within 40 px; 7 s | **passes** | standing on the ground within 31 tiles, 500-780 ticks apart, 30-tick wind-up |

So Floaters out of sight still hit (any distance, one clear line from an eye is enough), blocks between you and the
Floater stop the lasers, and a sphere can't be sidestepped or blocked, only outrun (Hermes Boots + Swiftness ~7 px/tick
beat its 5) until its 7 s end.

**What was wrong in the dodge:** shots were forecast at their per-update velocity, so the Floater lasers (and the
Vortex Storm Divers' lasers, also 3 updates a tick) looked 3 times slower than they are and the dodge started too late;
the homing sphere was forecast as a straight shot, so a sidestep looked clear while it turned after the player.

**Changes:** in a pillar zone (the game's tower-zone flags) every shot is forecast at its real speed (velocity × (1 +
extraUpdates); before only Golem's fight); a Nebula Sphere is forecast homing (`EnemyMotion.Homing`, used by
`ContactPredictor` and `ProjectileThreats`), so the dodge runs away from it. Engine, 220/225 Nebula variants, Beetle +
Hallowed Repeater + Unholy Arrows, 12 lives before / 18 after (6 after for the walk):

| Variant | Before | After |
|---|---|---|
| L1 (shield up): shield kills a life | 14 (15, 13) | **22** (21, 24, 21) |
| L2 (shield down): pillar taken a life | 27% (32, 23) | **34%** (31, 34, 36) |
| Walk-in, `attack` from the zone edge: pillar a life | 25% (23, 28) | **41%** (49, 30, 43; 1 of 18 lived) |
| Walk-in, `move_to defend:true` then attack: pillar a life | 23% (24, 22) | 32% (6 runs) |
| Nebula Laser hit / passed near (L1) | 41% (86/210) | 25% (92/369) |
| Nebula Sphere hit / near (all attack variants) | 29% (59/206) | 20% (50/256) |

Nebula Piercer hits went up in L1 (~210 → ~450 damage a life; L2 down 246 → 199): the bot now lives longer among more
Predictors; their bolts are forecast only once they fly (20 px/tick, ~16 ticks from 20 tiles). Not fixed.
Regression (code paths outside pillar zones unchanged): Golem 218 R4 1 run alive (100% left, the Mirror); Moon Lord
223 S0 1 run, died at 74% left (doc range 78-108%).

**Tried and dropped: a dodge during the pillar-zone walk** (move_to in a zone never stops to fight; the shot dodge took
the controls when a shot was coming). Nebula walk-in, 6 runs each try: the lasers hit far less (2.8 a life vs 7) but the
walk stalled dodging (or, kept to the walk's direction, still stopped once the run speed fell to 0), Brain Sucklers
caught up and latched on (14-26 hits a life vs 3), and the pillar took 14-32% a life. The walk-in fix that works is to
start the attack at the zone edge.

### Solar: Selenian leaps, Sroller rolls (2026-12-07)

Real play (Beetle def 91, Hallowed Repeater + Unholy Arrows, 500 life, wings): 5 deaths in ~10 min (Selenian ×3,
Crawltipede, Sroller); a move_to walk-in took 21 hits, 19 of them contact.

**What they do (1.4.4.9 source, `NPC.AI` decompiled):**

| Enemy | Motion | Telegraph | Counter in the mod |
|---|---|---|---|
| Selenian (419, AI_003) | walks at up to 6 px/tick; leaps at **16 px/tick** at a point 30 px over the player's head, gravity 0.3 (+0.15 after 10 ticks), reflects shots and takes ×3 damage while spinning; landed: a 60-tick walk (ai[2] cooldown), then 6 ticks of wind-up | leaps whenever the cooldown is over, it faces the player and has a **clear line** (any range) | the leap is forecast (below) |
| Sroller (417, AI_039) | walks 1-1.5 px/tick; after a timer (faster from >12 tiles with sight) curls 30 ticks, then rolls at **16 px/tick** at the player's head + 0.2 × dx higher (a lob), damage ×1.8, bounces off tiles with 0.9 of its speed 2-4 times; brakes while on top of the player (so it hits again) | the 30-tick curl | the roll is forecast from the curl; a rolling one is forecast bouncing |
| Crawltipede (412, AI_006 worm) | 10 px/tick: aims at a spot **50 tiles over the floor** (and 600 px aside) while there is a solid tile within 15 rows under the player's centre (±2 columns); with none it dives at the player at 14 px/tick | none | (gap) |

A leap from the ground can't be dodged once it starts within ~12 tiles (sim: standing, running either way, jumping
all get hit); from ~15+ tiles gravity brings it to the floor short of the player. So the dodge has to start before
the leap.

**Change:** `EnemyMotion.Lunge` (`ContactPredictor`): the enemy walks on as seen, then on tick N leaps at the
player's head *as the forecast has the player then* (a dodge started before the leap changes its aim, as in the
game), falls, and brakes on landing. `PillarRules.SelenianLungeIn` reads N from ai[2] (cooldown + wind-up), only
with a clear line; `SrollerRollIn` from the curl (ai[0] = 1, ai[1]); a rolling Sroller gets `Bounce` 0.9. Attack
and auto-defend get it through `CombatKit.Motion`, so the evasion picks the maneuvers (mostly: keep away, don't hop
into the arc). The dev hit list now tells a Selenian's state (walk / windup / spin) and a Sroller's (roll), ground or air.

Engine, Solar variants of 220 (`now Beetle Unholy auto`) and the new Solar walk-ins of 225, 6 lives before / 12 after
(two batches of 6 agreed):

| Variant | Before | After |
|---|---|---|
| L1: Selenian damage / hits a life | 444 / 13.0 | **248 / 7.4** |
| L1: life, shield kills a life (mean, median) | 96 s; 22, 20 | **131 s**; 26, 22 |
| L2: pillar taken a life (destroyed in one life) | 67% (2 of 6) | **86% (8 of 12)** |
| Walk-in, `move_to defend:true` then attack: pillar a life (died) | 43% (5 of 6) | **75% (5 of 12)** |
| Walk-in, `attack` from the zone edge: pillar a life (died) | 67% (5 of 6) | **84% (7 of 12)** |

What still hurts a life, after: L1 Sroller ~400, Crawltipede ~290 (it was 88: the lives are longer and the flying
dodges go high), Selenian ~250, Solar Flare ~150; L2 Solar Flare ~310, Sroller ~260, Crawltipede ~130. Selenians'
leaps hit mostly while the player is in the air (the hop/flight dodges); reflected Unholy Arrows do 1 damage each.

**Tried and dropped:** a 10-tile cap on climbing flight dodges at Solar (Crawltipede): its hits still came at 12-34
tiles over the floor (the height comes from elsewhere: knockback, jumps), and L2 / walk-ins measured no better.
Regression: Nebula L1 3 lives 26-37 kills (doc after: 22); Golem 218 R4 alive at 100% left (as before); Moon Lord 223 S0
died at 73% left (before: 74%).

### Vortex: what shoots, Distorted, and the dodge (2026-12-07)

Real play (Beetle def 91, Hallowed Repeater + Unholy Arrows, wings, 500 life; the attack that walks to a far pillar):
4 deaths in 4 trips 150-400 tiles from the Vortex Pillar, all to Alien Goop, 3-5 shield kills a trip; one life stood
~40 s taking a goop every ~3 s.

**What shoots (1.4.4.9 source, `NPC.AI` / `Projectile.AI` / `Player` decompiled; Classic damage from the wiki):**

| Shot | From | Motion | When |
|---|---|---|---|
| Alien Goop (581, `VortexAcid`), 120 | Alien Queen (426, fighter AI that fires in the air) | 7 px/tick, straight for 15 ticks, then falls at 0.1 px/tick²; **aimed with the player's velocity led and the fall built in** (`GetChaseResults` + `FactorAcceleration`) at a random point of the hitbox | every 60 ticks while the player is within 700 px (~44 tiles) **with a clear line**; a hit on the Queen resets her timer to 30 ticks (`justHit`), so steady fire on her stops her shots |
| Vortex Laser (577) ×4, 75 each (wiki 150 on the hit list) | Storm Diver (425) | 10 px/update × 3 updates = **30 px/tick**, ±5° spread, leads only ¼ of the player's speed | charges 30 ticks (ai[3] +1 a tick) while the player is within 800 px, **at most 45° above/below it** (\|dy\| ≤ \|dx\|) and in a clear line (−1 a tick otherwise), then fires and cools down 180 ticks. Divers fly (jetpack) to ~300 px beside the player at its feet' height, so they are almost always level |
| Vortex Lightning (580), 50 | the pillar itself, through a portal (578) over the player's head | zig-zags down | only while the pillar has **no clear line** to the player (within 3240 px), every 1-3 s; when its 14-enemy cap isn't reached the portal (579) drops 2 Alien Hornets instead |

Growth: Alien Larva (428) → Alien Hornet (427) after 300 ticks, Hornet → **Alien Queen** after ~1200 ticks (faster while
it moves): Hornets left alive become Queens.

**Distorted (buff 164, Classic: half the goop hits, 6-12 s):** gravity 0, and each tick the vertical speed is pulled a
fifth of the way to 5 px/tick × cos(2π × (centre x mod 120 px)/120): the player bobs as it runs, and standing still
floats up or sinks at up to 5 px/tick by where it stands. A jump still pushes; wings barely lift (the pull eats them).
No gravity flip: the controls stay the same, so nothing in the mod breaks, but every forecast that assumed falling and
flying was wrong.

**Engine, damage by source a life (`247-vortex-bench.json`, 6 lives a variant, before):** Vortex Laser 365-557
(4-7.5 hits), Alien Goop 110-185 (2.2-3 hits), Queen contact 40-85, Hornets ~55, lightning 10-35. A quarter of the
laser and goop hits land while the player is Distorted; most land while it hangs in the air nearly still (horizontal
speed 0-2 px/tick).

**Changes:** (1) the goop is forecast on its real arc (`PillarRules.GoopForecast`: a virtual launch 15 − ai[0] ticks
back, so the straight first ticks no longer look like a miss over the head); (2) a charging Storm Diver's volley is
forecast before it fires (`PillarRules.StormDiverFireIn` from ai[3] and the aim conditions, `StormDiverLaser` = a
`Lunge` from the muzzle at 30 px/tick; `CombatKit.ChargingLasers`, picked up by every `HostileShots` caller: attack and
auto-defend); (3) a Distorted player is forecast floating (`PlayerPhysics.Distorted` / `DistortedPull`, `Evasion.Distorted`,
no flight maneuvers). Engine, 6 lives each (after 1 = (1)+(2), after 2 = all three):

| Variant | Before | After 1 | After 2 |
|---|---|---|---|
| L1 (shield up): shield kills a life, life | 12, 52 s | 10, 43 s | 12, 49 s |
| L2 (shield down): pillar taken a life, life | 15%, 24 s | **31%, 37 s** | **33%, 38 s** |
| Walk-in, `attack` from the zone edge: pillar a life, life | 20%, 39 s | 20%, 39 s | 24%, 41 s |
| 320 tiles away, shield up (246-style): shield kills a life, life | 15, 67 s | 12, 54 s | 7, 48 s |
| Vortex Laser hits a life (L1 / L2 / walk-in / far) | 7.0 / 4.0 / 5.3 / 7.5 | 5.0 / 5.5 / 5.7 / 5.7 | 6.8 / 6.7 / 6.3 / 5.3 |
| Alien Goop hits a life (same order) | 2.5 / 3.0 / 2.7 / 2.2 | 1.5 / 2.8 / 2.2 / 1.8 | 2.2 / 2.3 / 2.0 / 3.2 |

Verdict: shield-down lives last half as long again and take twice the pillar (both batches); the shot counts per life
moved inside the run-to-run spread (the far variant's before had two 87-130 s lives), and Distorted hits stayed ~25%.
The forecasts are source-exact and kept. What still decides a Vortex life: the Divers' level volleys while the bot
hangs in the air; the next lever is staying out of their 45° cone (fight from the ground under them or well above),
not a better sidestep. Real play: fight Queens first and keep shooting them (a hit stops her goop for 0.5 s); kill
Hornets before they grow; keep a clear line to the pillar (out of its sight it drops lightning and Hornets on you).
Regression (1 run each): Nebula L1 36 shield kills (doc after: 22), Solar L1 18 (doc 26), Golem 218 R4 alive at
100% left (as before), Moon Lord 223 S0 died at 70% left (before 73-81%).

**Cover at the Vortex Pillar, shield down** (`248-vortex-cover.json`, 4 lives each, strategy hold unless said):

| Spot | Life | Pillar taken a life | What hits |
|---|---|---|---|
| Open ground, auto / hold | 21-36 s | 15% / 13% | lasers, goop, Queens, Hornets |
| **2-wide shaft, 25 deep, right under the pillar's centre** (shooting straight up) | **84-190 s (mean 132)** | **62% (40-87%)** | Storm Divers dropping into the shaft (contact, ~30 hits); lasers and goop almost none |
| 2-wide shaft 12 tiles beside the pillar | 40-103 s | 0% (no line to the pillar) | Divers' contact, pillar lightning (it drops lightning when it can't see you) |
| Roof 3 rows over the head, 13 tiles from the pillar | ~38 s | 2% | Hornets and Vortexians walk in under it |

The shaft under the pillar works because Storm Divers fire only within 45° of level and goop needs a clear line: from
the bottom of a vertical shaft only the pillar (straight up) is in view, and the pillar sees the player (no lightning).

**Shield down, attack started far away:** the kite never pathfinds; instance 0 stood "stuck: no progress for 20 s"
100+ tiles from the Vortex Pillar. Now with the shield down too the attack walks in (pathfinding move_to, passing fire)
while the pillar is over 110 tiles away, to 45 (`PillarRules.Approach`, `DownApproachStopTiles`). Engine, 6 lives each:
start 320 tiles out, shield down: 26% of the pillar a life (15-38%), none stuck; 225 walk-in from 330 tiles (now the
walk, then the fight): 20% a life (7-30%), as before (20-24%).

### Walking to a pillar: passing fire, and an attack started far away (2026-12-07)

Real play (Nebula, Hallowed Repeater + Unholy Arrows, ~1300 tiles of Jungle surface from the bed): "move_to: 117 hits
taken while not fighting (93 contact, 1499 damage)", "attack uptime 0% (hittable 15287 ticks, weapon used 0)", from the
moment the Unholy Arrows went into `reserve_ammo` (auto-defend had 60-140 s a window before, 0 after). Reserved ammo is
never fired by auto-defend, and passing fire uses auto-defend's weapon: with the reserved stack as the Repeater's only
arrows nothing shot on any walk. Engine `245-jungle-walk-passing-fire.json` (300 tiles, 13 Derplings / Spiked Jungle
Slimes / Giant Flying Foxes, Beetle kit, 3 runs each):

| Config | Kills | Damage taken | Walk time | Arrows |
|---|---|---|---|---|
| Unholy reserved (only arrows), `defend:false` | 0 | 101-257 (10-14 hits) | 15-19 s | 0 |
| Unholy not reserved, `defend:false` | 10-11 | 35-54 (3-6 hits) | 15-20 s | 34-43 |
| Unholy not reserved, `defend:true` | 9-10 | 0 | 27-31 s | 43-48 |
| Unholy reserved + Wooden Arrows, `defend:false` | 7-10 | 63-117 | 18-20 s | 46-59 Wooden |

Change: set_reflexes' reply and get_state `autoDefend` carry `noWeapon` (with the reason and the reserved stack carried)
whenever auto-defend has no weapon it may fire; the playbook says never to reserve the walk weapon's only ammo.

Attack target "pillar" started far away (instance 0: from 234 tiles it stood at the zone's edge; ~285 s on jungle
Derplings while no Nebula enemy came): the fight's kite never pathfinds and keeps to ±50 tiles around its start, and
while the shield held every visible hostile was a target. Now, shield up, the pillar over 110 tiles away and none of its
enemies in range (`PillarRules.Approach`), the attack walks toward the pillar with a pathfinding move_to, shooting its
weapon at whatever is hittable on the way, to 90 tiles or until one of its enemies is in range; strays (non-Celestial
enemies) are shot only within 12 tiles. Engine `246-pillar-far-shield-up.json` (Nebula shield 100, 150 s):

| Variant | Before | After |
|---|---|---|
| Start 320 tiles away (outside the zone), Derplings near | 0 shield kills (22-26 sky critters killed, no damage, stood still) | **16-41 shield kills a life** (mean 25, 6 runs; 4 died, as lives in the zone do) |
| Start 235 tiles away (inside the zone's edge) | 79 / 86 left (no arena / arena at start) | 83 / 86 left: unchanged, its enemies come to the edge anyway |

Shield down nothing changed (the arena is clipped around the pillar and the kite walks in): 225 Nebula/Solar variants
(3 runs each, before → after twice) moved within their run-to-run spread (e.g. Solar `move_to defend:true` 0 → 3 kills
of 3 between two identical after-runs). Regression (1 run each, code paths outside pillar fights unchanged): Golem 218 (A) killed in 196 s; Moon Lord 223 S0 died at 81 s (no before run).

## Plan for instance 0 (older kit: Beetle armour, Venus Magnum, Megashark)

Play fair: the pillars' places come from their map icons (`get_state.lunar`). Prepare **before** killing the
Cultist (the event starts at once).

1. **Gear:**
   - The defensive kit: Beetle Helmet, Shell and Leggings, Frozen Turtle Shell, Cross Necklace, Charm of Myths,
     Lightning Boots. Wings, except at Solar (see 3).
   - **Venus Magnum + 2000 Crystal Bullets** (Solar), **Nano Bullets** (Vortex/Nebula, Cyborg), Chlorophyte Bullets.
   - 30+ Greater Healing Potions and the Cultist kit's buffs.
2. **Order:** Solar first (the only pillar destroyed in the engine), then Nebula and Vortex, then Stardust. Each
   pillar's fragments make better gear; Super Healing Potions need all four kinds.
3. **Solar:** take the wings off (`unequip`; the Ranger Emblem goes in their slot). Stand within ~70 tiles of the
   pillar, then:

```json
attack {"target": "pillar", "weapon": "Venus Magnum", "ammo": "Crystal Bullet", "strategy": "auto",
        "heal_below": 0.6, "retreat_below": 0, "arena": {"x1": X1, "x2": X2}}
wait_for_task {"timeout_s": 300}
```

4. **After a death:** the shield count stays. Re-buff, walk back from the spawn, repeat the
   same call; with the shield down it goes at the pillar (~50 s with this kit).
5. **Vortex / Nebula:** tank2 with wings, Megashark + Nano Bullets (kite 20 / fly_kite 24). Expect 2-4 lives for the
   shield and 2 for the pillar. Stardust has the fewest kills per life: last.
6. **After the fourth:** Moon Lord in 60 s ([moon-lord.md](moon-lord.md)).

## Gaps

- **One life per pillar isn't reached.** Every route needs several lives (real kit: ~6-11 a pillar). Death, respawn and
  the walk back weren't run in the engine: an L2 life starts with the shield already down, as the game keeps it, and
  the die-and-retry estimate adds up measured single lives.
- **Selenians** still hit hard by contact (we never shoot them). When does one reflect? Not measured; a state check
  could let the AI shoot them while they stand.
- **Survival is the gap.** Projectile dodging against several shooters at once (Storm Divers' bursts, Nebula lasers)
  doesn't keep up. Ideas not tried: retreat to the zone's edge when life is low and come back, minions/sentries,
  hoik or teleporter tricks, a roofed arena that blocks lasers but not the player's shots.
- **Solar reflection:** shots at other enemies still hit Selenians in the line of fire; a line-of-fire check against
  Selenians and Crawltipedes would help.
- **Shield kills per life** aren't in the bench table (only tracked kills); add the shield count to the attack result.
- **Several pillars and travel** weren't measured: each run had one pillar on a flat floor next to the player.
