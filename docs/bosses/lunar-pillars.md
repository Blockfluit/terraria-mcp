# Lunar Events (the four Celestial Pillars): plan and benchmarks

The Lunar Events start the moment the [Lunatic Cultist](lunatic-cultist.md) dies; [Moon Lord](moon-lord.md) comes after
the fourth pillar. I measured each pillar alone in test instance 3 (a throwaway world copy, drawing off, max time
scale) with `scripts/engine-test/scenarios/81-pillar-*.json`: a 400-wide stone floor in the open sky, the pillar
spawned 70 tiles from the player (`dev_setup spawn LunarTower*`), its shield at 100 (`pillar_shields`), **natural
spawns on** (the pillar's own enemies come in as in the real event). Nothing in the copy's terrain was used; where the
real pillars stand is only known in instance 0 from their map icons.

## TL;DR

- **A pillar falls mortal over two lives; not yet in one.** The shield count stays when the player dies (the pillar
  stays too, and in the second-life test it started at full life), so this is a real route, not a test shortcut (only the walk back is skipped in the engine).
  - **Solar Pillar, life 1:** grounded (no wings, so Crawltipedes leave the player alone), Venus Magnum + Crystal
    Bullets, strategy auto, never shooting through a Selenian. A life is worth 24-100 of the 100 shield kills (median
    ~64); 2 of 12 lives broke the whole shield.
  - **Solar Pillar, life 2 (shield already down):** **2 of 3 destroyed the pillar in ~50 s**, the third left it at 6%.
  - Vortex and Nebula second lives take the pillar down to 29-79% before dying; Stardust's shield is the slowest
    (5-45 kills a life).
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
  - While the shield holds, the shots go at its enemies: shooters first, then the nearest; never a Selenian and
    never with a Selenian near the line of fire.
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
    nearest; never a Selenian that is rolling (it reflects shots).
  - **Shield down:** the pillar itself (a recent event says so). Succeeds with `destroyed the X Pillar`.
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

## Plan for instance 0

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

- **One life per pillar isn't reached.** Every route needs several lives. Death, respawn and the walk back weren't
  run in the engine: the second life starts with the shield already down, as the game keeps it.
- **Selenians** still hit hard by contact (we never shoot them). When does one reflect? Not measured; a state check
  could let the AI shoot them while they stand.
- **Survival is the gap.** Projectile dodging against several shooters at once (Storm Divers' bursts, Nebula lasers)
  doesn't keep up. Ideas not tried: retreat to the zone's edge when life is low and come back, minions/sentries,
  hoik or teleporter tricks, a roofed arena that blocks lasers but not the player's shots.
- **Solar reflection:** shots at other enemies still hit Selenians in the line of fire; a line-of-fire check against
  Selenians and Crawltipedes would help.
- **Shield kills per life** aren't in the bench table (only tracked kills); add the shield count to the attack result.
- **Several pillars and travel** weren't measured: each run had one pillar on a flat floor next to the player.
