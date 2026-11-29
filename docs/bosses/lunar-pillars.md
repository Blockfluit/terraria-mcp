# Lunar Events (the four Celestial Pillars): plan and benchmarks

The Lunar Events start the moment the [Lunatic Cultist](lunatic-cultist.md) dies; [Moon Lord](moon-lord.md) comes after
the fourth pillar. I measured each pillar alone in test instance 3 (a throwaway world copy, drawing off, max time
scale) with `scripts/engine-test/scenarios/81-pillar-*.json`: a 400-wide stone floor in the open sky, the pillar
spawned 70 tiles from the player (`dev_setup spawn LunarTower*`), its shield at 100 (`pillar_shields`), **natural
spawns on** (the pillar's own enemies come in as in the real event). Nothing in the copy's terrain was used; where the
real pillars stand is only known in instance 0 from their map icons.

## TL;DR

- **Not won yet in one life.** In god mode `attack target "pillar"` clears each shield and destroys
  each pillar in 450-590 s. Mortal, every run died before the pillar did: **0 of 68 runs** over the four pillars
  and eight variants (one Solar run got the shield down and the pillar to 47%). A life lasted 25-150 s (one 589 s) and was worth ~5-35 shield kills.
- **Why:** the pillars' enemies shoot hard and from all sides: Storm Diver lasers (Vortex, ~80 per hit, a death in
  ~7 hits), Nebula Floater/Predictor lasers and piercers, Star Cells and Milkyway Weavers (Stardust), and at Solar the
  player's **own bullets reflected** by Selenians and Crawltipedes. God mode counted 58-71 hits in 4 minutes at the
  Vortex Pillar.
- **The best lever was defense:** the Moon Lord kit (Beetle armour, Frozen Turtle Shell, Cross Necklace, Charm of
  Myths: "tank2") lived 1.5-2x longer at Stardust, Nebula and Solar; one Solar run lasted 589 s, broke the shield and
  got the pillar to 47%. Vortex stayed at ~50 s.
- **What changed nothing measurable:** keep_distance 32, fly_kite, fighting 150-230 tiles from the pillar (still inside its zone: barely fewer hits;
  300+ tiles is outside it: no enemies and no shield progress), a stone box with the Daedalus Stormbow (Alien Hornets,
  Vortex Lightning and Nebula Floaters reach inside), shooters first.
- **The game's own mercy:** the shield count and the pillars stay when the player dies. A death costs the walk back,
  not the shield progress. Until the fight is better, a pillar is cleared over several lives.
- **What the mod does:** `attack target "pillar"` (the nearest pillar; their map icons show where they are): the
  pillar is the fight's anchor (kite around it inside the arena, evasion against everything near), the shots go at
  its enemies (shooters first, nearest first, never a rolling Selenian) while the shield holds, then at the pillar.
  Progress and `get_state.lunar` show each shield's kills left.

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
| Solar | tank2, Chlorophyte | 3 | 129-589 | 2341 | 99 | 21 |
| Vortex | tank2, Chlorophyte | 3 | 45-61 | 741 | 15 | 3 |
| Nebula | tank2, Chlorophyte | 3 | 43-149 | 1029 | 25 | 10 |
| Stardust | tank2, Chlorophyte | 3 | 94-154 | 1157 | 36 | 17 |

"Kills tracked" counts the enemies the attack aimed at and saw die (it undercounts: homing bullets kill others too).
Vortex god-mode by distance (240 s each): 70 tiles 71 hits / 88 kills, 150-230 tiles 58 / 85, 300+ tiles outside
the zone 0 / 9.

**What the numbers say:**

- **A life is worth ~5-35 shield kills.** The shield needs 100: 3-15 lives per pillar with this kit.
- **Vortex is the hardest:** Storm Diver lasers decide it in half a minute whatever the strategy.
- **Chlorophyte Bullets** kill more per life than Crystal (homing into the swarm), except where it doesn't matter.
- **Solar:** half the hits are the player's own reflected bullets. Rolling Selenians are skipped as targets, but
  shots at other enemies still hit Selenians and Crawltipedes in the way.

## Plan for instance 0

Play fair: the pillars' places come from their map icons (`get_state.lunar`). Prepare **before** killing the
Cultist (the event starts at once).

1. **Gear up for defense:** the Moon Lord kit ("tank2": Beetle armour, Frozen Turtle Shell, Cross Necklace, Charm of
   Myths, wings + Lightning Boots) lived longest; Warding reforges on accessories, 30+ Greater Healing Potions, every
   buff of the Cultist kit, **Chlorophyte Bullets** (3000+).
2. **Order:** Solar (the only shield broken in one life), Stardust, Nebula, Vortex last. Fragments from the first
   pillars make the next easier: Vortex Fragments → Vortex Beater / Phantasm (ranged), Super Healing Potions need all
   four fragment types.
3. **At a pillar:** get to within ~150 tiles of it on open, flat ground (a floor to kite on), then

```json
attack {"target": "pillar", "weapon": "Megashark", "ammo": "Chlorophyte Bullet", "strategy": "kite",
        "keep_distance": 20, "heal_below": 0.6, "retreat_below": 0, "arena": {"x1": X1, "x2": X2}}
wait_for_task {"timeout_s": 300}
```

4. **After a death:** the shield count stays. Re-buff, walk back, repeat. Watch `get_state.lunar.pillars[].shieldKillsLeft`.
5. **When the shield is down** the same call attacks the pillar (20000 life, ~1-2 min).
6. **After the fourth:** Moon Lord in 60 s: stay in the world, get to the Moon Lord arena ([moon-lord.md](moon-lord.md)).

## Gaps

- **Survival is the gap.** Projectile dodging against several shooters at once (Storm Divers' bursts, Nebula lasers)
  doesn't keep up. Ideas not tried: retreat to the zone's edge when life is low and come back, minions/sentries,
  hoik or teleporter tricks, a roofed arena that blocks lasers but not the player's shots.
- **Solar reflection:** shots at other enemies still hit Selenians in the line of fire; a line-of-fire check against
  Selenians and Crawltipedes would help.
- **Shield kills per life** aren't in the bench table (only tracked kills); add the shield count to the attack result.
- **Several pillars and travel** weren't measured: each run had one pillar on a flat floor next to the player.
