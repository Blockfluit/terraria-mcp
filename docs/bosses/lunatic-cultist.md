# Lunatic Cultist: plan and benchmarks

The Lunatic Cultist is the boss after [Golem](golem.md) in the [hardmode plan](../hardmode-plan.md). I measured it in
test instance 3, a throwaway world copy with `dev_setup hardmode, downed {skeletron, golem, plantera}`, drawing off
and max time scale. The benchmarks are `scripts/engine-test/scenarios/80-cultist-*.json`. The arena is built from
scratch in the sky (a 320-wide stone floor, 0.45 × the surface depth, open sky). The ritual is started there by
`dev_setup cultist_ritual` (vanilla's own `CultistRitual.TrySpawning` at that spot). The copy's own Dungeon entrance
was never looked at: the world's own ritual is removed with `despawn` before each run, and nothing about where it was
is written down.

## TL;DR

- **Real 2026-12 kit (Hallowed Repeater, Chlorophyte, 500 life): see [Plan with the real kit](#plan-with-the-real-kit-2026-12).**
  **Plan: the reachable kit (+ Wrath, Endurance, Heart Lantern, Campfire) with all 5 accessories reforged to Warding
  (wings too): 19 of 20** (round 3). The kit without Warding wins 14 of 20; the bare kit 7 of 19. The rest of this
  TL;DR is the older Shroomite / Venus Magnum kit.
- **No wall inside the arena** (instance 0: 3 deaths with a Heart Lantern pillar on the row inside it). The mod now ends
  the arena at a wall on the player's wider side ([round 4](#round-4-2026-12-07-a-wall-inside-the-arena-beetle-vs-chlorophyte)).
  Without Wrath and Endurance, Beetle armour wins more than Chlorophyte (8 of 10 vs 4 of 10).
- **Kill the devotees, then fight on open flat ground.** The Cultist rises from the tablet when the last Lunatic
  Devotee dies. Every run here was won on a plain 320-wide floor in the open sky, no platforms.
- **Best kit: 3 of 3 kills in ~115 s, 0-1 potion.**
  - **Weapon:** Venus Magnum + **Crystal Bullets** (not homing Chlorophyte: those lost a run and took 50% longer).
    Megashark + Crystal Bullets also won 6 of 6, in ~210 s with ~3 potions.
  - **Strategy:** `auto` (or `kite` 24: same result with the Megashark).
  - **Kit:** Shroomite armour, Angel Wings + Lightning Boots, 500 life, Ranger Emblem, Cross Necklace, Philosopher's
    Stone; Ironskin, Regeneration, Endurance, Swiftness, Wrath, Lifeforce, Rage; Heart Lantern + Campfire.
  - **Without** the accessories and Wrath/Rage/Lifeforce/Heart Lamp/Campfire: 0 of 5 (Megashark), died at 150-320 s.
- **What the mod does:** `attack target "boss"` shoots only the real Cultist, never a decoy; it shoots out to 50
  tiles (the usual 20 let a Megashark fire ~8% of the fight); during the **ritual** it goes to the far side of the
  real one and shoots it, which breaks the ritual before it summons anything; when the Cultist teleported out of
  sight it flies up toward the last sighting.
- attack: `{"target": "boss", "weapon": "Venus Magnum", "ammo": "Crystal Bullet", "strategy": "auto",
  "heal_below": 0.6, "retreat_below": 0, "arena": {"x1": X1, "x2": X2}}`.
- **Its death starts the Lunar Events at once** ([lunar-pillars.md](lunar-pillars.md)).

## Plan with the real kit (2026-12)

**Verdict: the real kit as it is loses (2 of 15). With Wrath, Endurance and Lifeforce potions plus a Heart Lantern and
a Campfire it wins 23 of 37 (62%), in ~140 s, with ~1.6 Greater Healing Potions. No single cheap item gets there.**
Measured 2026-12-04/05 in test instance 3 with `scripts/engine-test/gen-cultist-real-kit.py` → `219-cultist-real-kit.json`.

**The scene:** a Dungeon-entrance mock in the sky at 0.57 × the surface depth (the first try at 0.45 had Harpies and
Wyverns: that height counts as the sky for spawns). It has a 400-wide grass and dirt ground and a hollow 41×40 Blue
Dungeon Brick tower, with an open doorway and platform stairs inside, east of the ritual. The tablet and devotees
stand on the ground 10 tiles west of the doorway. The fight is by day with natural spawns on (slimes, a Corruptor, a
Martian Probe) at instance 0's window (1363×1360, 75 tiles across). Nothing comes from the copy world's Dungeon.

**The kit in every run:** 500 life; Chlorophyte Helmet, Plate Mail and Greaves (Leaf Crystal); Harpy Wings, Hermes
Boots, Cloud in a Bottle, Cross Necklace, Band of Regeneration; Dual Hook; Hallowed Repeater with 2800 Wooden and 1100
Unholy Arrows; Golem Fist; 8 Greater and 117 Healing Potions. Ironskin, Regeneration, Swiftness and Archery are drunk
with `use_item`. Reflexes: `quick_heal_threshold 0.6`, auto-defend on.

**The flow (the player's calls, see below):** the ritual is started 140 tiles away, then the player waits 20 s and
walks to 60 tiles short of the tablet. It turns auto-defend off and drinks, walks to 30 tiles short, and runs `attack
{target: "all"}` on the devotees and archers. Then it sets the fight reflexes, waits for the boss and attacks it.

| Variant (5 runs unless noted) | Runs | Kills | Kill s | Greater potions | Hits | Boss left % (losses) |
|---|---|---|---|---|---|---|
| (A) real kit, Unholy, `auto`, ground, emergency item cleared (two rounds) | 10 | 1 | 126 | 1.4 | 21 | 7-61 |
| (R) A on a platform row 14 up | 5 | 1 | 129 | 1.6 | 19 | 27 |
| (B) A with the Magic Mirror at 0.3 kept | 5 | 0 (5 Mirror escapes) | - | 1.0 | 14 | 52 |
| (C) Wooden Arrows / (D) `kite` 24 | 5 / 5 | 0 / 0 | - | 2.0 / 1.6 | 23 / 21 | 28 / 29 |
| (F) Cursed / (G) Holy / (H) Chlorophyte Arrows | 5 / 5 / 5 | 0 / 1 / 0 | 124 | 1.4 | 18-20 | 37 / 20 / 38 |
| (E) Heart Lantern + Campfire | 5 | 0 | - | 1.6 | 20 | 28 |
| (I) E + Cursed Arrows (I, I2, I3, S on the row) | 20 | 4 | 135 | 1.3 | 19 | 9-42 |
| (J) E + Holy Arrows | 4 | 0 | - | 1.5 | 20 | 50 |
| (N1/N2/N3) A + Lifeforce / Endurance / Wrath alone | 5 / 5 / 5 | 1 / 2 / 1 | 128-153 | 1.2-1.6 | 19-22 | 25 / 12 / 33 |
| (N4, L) A + all three fished potions, no lantern (Unholy / Cursed) | 10 | 5 | 113 | 1.5 | 22 | 15-17 |
| **(M, M2, M3) all three + Heart Lantern + Campfire, Unholy, ground** | **14** | **9** | **145** | **1.6** | **22** | 7-15 |
| (K, K2, K3) the same with Cursed Arrows | 14 | 8 | 140 | 1.6 | 22 | 4-14 |
| (Q, Q2) the same on a platform row 14 up from 12 tiles beside the ritual | 9 | 6 | 117 | 1.4 | 22 | 3-16 |

Reading it:

- **The fight is lost on life, not damage.** Every loss is a death at 60-120 s after ~900 damage taken in ~21 hits.
  The quick heal can only drink once a minute (Potion Sickness), so a fight uses 1-2 Greater Healing Potions. About
  70% of the hits are Lightning Orb Arcs (~8 a fight) and Fireballs (~7). Ice Mist adds ~4, and the Phantasm Dragon
  and Ancient Light ~1-2 each. Fireballs add On Fire! (the only debuff the Cultist inflicts, 4 life/s).
- **The three fished potions are the lever.** Lifeforce gives +20% max life, Endurance −10% damage taken, Wrath +10%
  damage. Each one alone wins 1-2 of 5; all three win 5 of 10; with the Heart Lantern and Campfire 23 of 37.
- **Arrows barely matter.** Cursed and Unholy do about the same (8 of 14 vs 9 of 14). Holy is no better.
  Chlorophyte homes, and the Cultist takes 75% from homing shots, so they curve into the decoys: don't use them
  here, even though the player has 5250.
- **Platform row vs ground: the same** (6 of 9 vs 17 of 28), *if* the row starts next to the ritual. A row that
  starts 65 tiles away (the real one) failed: the flight there after the devotees died took over 20 s, with
  auto-defend pausing `move_to` against the Cultist.
- **The Magic Mirror at 0.3 must be off.** It fired in all 5 runs (B), with the boss at ~50% (the close-to-death
  rule, see [golem.md](golem.md)).
- **Kite 24** is no better than `auto`.

### Round 2 (2026-12-05): the mod runs laps; the reachable kit

Lifeforce is out of reach: its Prismite needs Hallow water, and no Hallow was found. So the reachable kit is the real
kit + Wrath + Endurance + Heart Lantern + Campfire, with Unholy Arrows.

**Why the bolts hit:** `hitCtx` showed 11 of 12 Lightning Orb Arc hits found the player at 0-2 px/tick. The kite band
turned the player around every time the Cultist teleported to the other side, and each turn stops the player for
about 1 s. The bolts come in at ~35 px/tick (7 px per update, 5 updates a tick), often from the top of the screen,
which is too fast to dodge from a standstill. The player also ran into the slow Ice Mist (1 px/tick, 60×60): the
shot forecast assumed the player stood still.

**What changed (Core, tested):**
- `BossMoveInputs.RunOn` (the Cultist): the plan runs laps across the arena (`BossMovement.RunOnDir`). It keeps the
  direction it runs and turns only at an arena end; a stop becomes a run on. Evasion still overrides it, and the
  ritual goal still comes first.
- `ProjectileThreats.Select` with the player's velocity: a shot the player would run into counts too (Cultist only
  for now).
- `ThreatRules.Harmless`: auto-defend no longer engages a still hostile with no contact damage and no shots (the
  devotees). The walk-up with auto-defend on passed 3 of 3 (it stalled before). A moving one, such as a Martian
  Probe, is still fought.
- Counting the bolts' extra updates in the forecast was tried and doesn't help (with laps: W 6/10, A 5/10;
  without: the same). It stays off.

| Variant (Unholy, `auto`, ground, emergency item cleared) | Build | Runs | Kills | Kill s | Hits | Greater potions |
|---|---|---|---|---|---|---|
| (W) reachable kit | before | 10 | 3 | 142 | 20 | 1.4 |
| (A) real kit alone | before | 10 | 1 | 126 | 20 | 1.4 |
| **(W) reachable kit** | **laps** | **20** | **14 (70%)** | **160** | 22 | 2.0 |
| (A) real kit alone | laps | 19 | 7 (37%) | 166 | 21 | 1.9 |
| (W) / (A), bolts' extra updates counted too | laps | 10 / 10 | 6 / 5 | 155 / 169 | 21 | 1.9 |

Ice Mist hits fell from ~4.5 to ~1.5 a fight. Lightning Orb Arcs (~8-12) and Fireballs (~6-8, homing at 6-10
px/tick) are still most of the hits. The fight takes ~25 s longer: the shots land less often while the player runs.

**The goal of 80% is not reached.** The next levers are a real dodge for the arcs (they zigzag around the line from
the orb toward where the player was; a jump as one closes in), and for the homing Fireballs (a sharp turn when one is
close). Tactics stay the same as below. Expect about 1.4 tries with the reachable kit.

### Round 3 (2026-12-05): Warding; the arc dodge tried

**Warding** is +4 defense per accessory, reforged at the Goblin Tinkerer. Vanilla 1.4.4 lets wings take it too:
`Item.Prefix` accepted Warding Harpy Wings, and the defense went from 44 to 64 with all five. Classic has 5 accessory
slots, so the Titan Glove doesn't fit and stays off. Everything else is as in round 2: the reachable kit, Unholy
Arrows, `auto`, laps, emergency item cleared.

| Variant | Runs | Kills | Kill s | Damage taken | Hits | Greater potions |
|---|---|---|---|---|---|---|
| **(Y) reachable kit + Warding on all 5 accessories, wings too (+20 defense)** | **20** | **19 (95%)** | 163 | ~850 | 24 | 1.8 |
| (X) reachable kit + Warding on the 4 non-wing accessories (+16) | 17 | 15 (88%) | 162 | ~830 | 22 | 1.6 |
| (W) reachable kit, no Warding | 9 | 6 | 170 | ~1090 | 24 | 2.1 |
| (A) real kit alone | 10 | 4 | 177 | ~1030 | 21 | 2.0 |

Without the fished potions (bait is hard to get), measured on the build that ships:

| Variant (no Wrath, no Endurance) | Runs | Kills | Kill s | Damage taken | Hits | Greater potions |
|---|---|---|---|---|---|---|
| (Z) real kit + Warding on all 5 + Heart Lantern + Campfire | 10 | 7 (70%) | 182 | ~1065 | 26.5 | 2.0 |
| (Z3) the same with the wings Armored (+2) instead of Warding | 10 | 7 (70%) | 185 | ~1080 | 27 | 2.2 |

So Wrath + Endurance are worth ~25 points on top of Warding (95% vs 70%). Armored instead of Warding on the 5th
accessory made no measurable difference.

These rows pool two builds: one with the arc dodge below, and the shipped one without it. On the shipped build alone,
Y won 10 of 10 and X 8 of 9. The Warding kits take ~200 less damage a fight: 23 hits at ~9 less damage each.

**The arc dodge was tried and taken out.** It forecast each Lightning Orb Arc fairly, along its zigzag line: from the
visible orb, or from where the bolt was first seen, at its measured mean speed, with a 1.25-tile half-size. Homing
Fireballs within 12 tiles were forecast as coming straight at the player. Arc hits stayed at ~11-14 a fight and
Fireball hits at ~7-10, and the win rates matched the build without it (W 6 of 9, A 4 of 10). The bolts come too fast
to dodge with the controls the forecast can use (~1.5 tiles/tick). The code is not in the branch.

### Round 4 (2026-12-07): a wall inside the arena; Beetle vs Chlorophyte

**Instance 0:** 3 deaths with the arena x870-950 on the platform row y394. The Heart Lantern hung from a 5-tall mud
pillar the player had built on the row (x888). The Lightning Orb Arc hits came at x889-890 again and again: the laps
ran into the pillar and stood there. The 4th try, with the arena x893-960 east of the pillar, won in 118 s.

**Scenario:** `745-cultist-real-arena-lantern-pillar.json` (from `gen-cultist-real-arena.py`). It rebuilds that row
from the fair map crop: the pillar, the lantern, the campfire and the gap. It adds a ground 11 rows below on the
Dungeon side, where the ritual is. The kit is the one of those tries: Beetle armour, Warding accessories, Repeater +
Unholy Arrows, Ironskin, Regeneration and Archery, no Wrath or Endurance. The player kills the devotees, flies to the
row and attacks with the arena across the pillar.

**Fix (Core `ArenaFloor.WallClip`, glue in `AttackTask`):** the attack's arena now ends at the nearest wall on each
side of the stand. A wall is a column with a solid tile in body height that is no one-tile step. The kite and the laps
turn before it as at an arena end. The arena is not cut on the narrow side of a wall: a first version kept the player
on the 18 columns west of the pillar, and 4 of 10 runs died there.

| Arena x870-950 across the pillar, Beetle | Runs | Kills | Kill s | Damage | Hits | Arc hits | s at the pillar | s west of it |
|---|---|---|---|---|---|---|---|---|
| before (feat/v1 c15df0d) | 5 | 5 | 319 | 1521 | 75 | 27.4 | 29 (19-38) | 36 |
| first cut (both sides) | 10 | 6 | 291 | 1403 | 65 | 24.8 | 8 (5-13) | 40 |
| **shipped (no cut on the narrow side)** | **10** | **8** | 303 | 1505 | 69 | 25.8 | 15 (4-29) | 13 |

"At the pillar" counts every tick within 3 columns of it, including the lap turns at the new arena end. In this sky
copy the stall cost less than in the real fights: 5 of 5 won before the fix. The fix halves the time pinned there but
does not change the win rate measurably. **In instance 0, still give an arena with no wall in it** (the row east of the
pillar, as in the win).

**Beetle vs Chlorophyte** (the same scene, Chlorophyte Helmet, Plate Mail and Greaves, 10 runs on the first-cut build):
4 of 10 kills in ~123 s, ~1000 damage taken, 26 hits. Beetle wins 8 of 10 (above), but each fight takes ~300 s and
~70 hits. Chlorophyte's ranged bonus makes the Repeater kill 2.5× faster, but it takes ~8 damage a second against
Beetle's ~5. **Without Wrath and Endurance, wear Beetle**. With them, Chlorophyte + Warding won 19 of 20 (round 3).

### When the devotees appear (wiki, 1.4.4.9 `CheckRitual`)

Hardmode with Skeletron and Golem down, no boss alive and no event running (invasion, Blood Moon and the like), and
no tablet in the world. **No time-of-day rule.** **No player may be inside 144 × 81 tiles around the Dungeon point**
(the Old Man's spot), i.e. within ~72 tiles to either side or ~40 above or below. The tile 7 above that spot must be
free, and the tablet stands there. A lost try brings them back after the ritual's delay (the wiki says "12 in-game
hours", ambiguous); reopening the world resets it at once. **Standing at the entrance keeps them from ever
spawning:** go more than ~75 tiles away (and off screen), let a few in-game minutes pass, then come back. They show
on screen from ~37 tiles away. The mod's own `dev_setup cultist_ritual` has to reset `CultistRitual.delay`/`recheck`
for the same reason.

### The calls for instance 0

Before: **reforge all 5 accessories to Warding** at the Goblin Tinkerer (wings too; the Harpy Wings take it). Get the
fished potions (`fish`). Wrath needs an Ebonkoi (Corruption water) + Deathweed. Endurance needs
an Armored Cavefish (underground/cavern water) + Blinkroot. Lifeforce needs a Prismite (Hallow water) + Moonglow +
Shiverthorn. Craft a Heart Lantern (Life Crystal + Chain) and a Campfire. Life 500/500 by waiting, not by a potion.
Approach from >75 tiles away by day and check `get_entities` for the Mysterious Tablet and Lunatic Devotees from ~40
tiles out. Pick the side away from hazards (the real west side has cacti and thorns): stand on open ground on the
other side, or on a platform row that starts within ~12 tiles of the tablet (extend the existing row with
`build_platforms` first). Place the Heart Lantern and Campfire ~10-20 tiles from where you will fight, then:

```json
set_reflexes {"auto_defend": false, "quick_heal_threshold": 0.6, "emergency_item": ""}
use_item {"item": "Ironskin Potion"}   (also Regeneration, Swiftness, Archery, Wrath, Endurance; Lifeforce if you have it)
run_plan {"steps": [
  {"method": "move_to", "params": {"x": TABLET_X -/+ 30, "y": GROUND_Y}},
  {"method": "attack", "params": {"target": "all", "radius": 40, "weapon": "Hallowed Repeater", "ammo": "Unholy Arrow",
     "retreat_below": 0}},
  {"method": "set_reflexes", "params": {"auto_defend": true}},
  {"method": "attack", "params": {"target": "boss", "weapon": "Hallowed Repeater", "ammo": "Unholy Arrow",
     "strategy": "auto", "heal_below": 0.6, "retreat_below": 0, "arena": {"x1": X1, "x2": X2}}}]}
wait_for_task {"timeout_s": 240}
set_reflexes {"emergency_item": "Magic Mirror", "emergency_below": 0.3}
```

- **Auto-defend off for the walk-up:** a build before round 2 stalled `move_to` for 40 s+ ("paused: auto-defend vs
  Lunatic Devotee"). Round 2's builds leave the devotees alone, but turning it off costs nothing. `attack target
  "all"` kills devotees and archers in ~4 s.
- If the boss attack is refused (`no boss is alive`, it is still rising), repeat it after a second.
- Its death starts the Lunar Events at once ([lunar-pillars.md](lunar-pillars.md)). A loss is a death (softcore:
  coins drop there). The devotees return after the delay.
- Round 3: with Warding on all 5 accessories the reachable kit wins 19 of 20; without Warding 14 of 20. Warding
  without Wrath/Endurance: 7 of 10 (one Armored instead: also 7 of 10).

**Next lever (round 1's wording; see round 2):** the hits. Lightning Orb Arcs and Fireballs are ~15 of ~21 per fight, so a better
dodge of those (or a Core fix) would pay more than any arrow. The older measured kit (Shroomite, Venus Magnum or
Megashark with Crystal Bullets, Ranger Emblem, the full buff set) won 9 of 9; see below.

## The boss (Classic, 1.4.4)

Facts from the wiki ([Lunatic Cultist](https://terraria.wiki.gg/wiki/Lunatic_Cultist)) and the engine (`dev_npcs`
sampled every ~0.1 s wall during fights).

| NPC | Type | Life | Notes |
|---|---|---|---|
| Mysterious Tablet | 437 | 400 | Can't be hurt. The ritual's centre; the Cultist rises from it |
| Lunatic Devotee | 438 | 400 | Defense 0, no damage. Engine: 2 per ritual (the wiki says four cultists; here 2 devotees + up to 4 Cultist Archers) |
| Cultist Archer | 379 | 210 | Defense 14, arrows (45). Auto-defend shoots them |
| **Lunatic Cultist** | 439 | 32000 | Defense 42 (27 below half), contact 50, the boss |
| Ancient Cultist (decoy) | 440 | 10000 | A hit kills it and finishes the ritual. Can't be hurt in formation |
| Phantasm Dragon | 454-459 | 10000 | A worm, head contact 100, body 50 |
| Ancient Vision | 521 | 2000 | Slow flyer, contact 90 |
| Ancient Light | 522 | | Below half life: volleys of 5 that pass through blocks and explode |

- **The ritual spawn:** after Skeletron and Golem, `CultistRitual` puts the tablet and the devotees at the Dungeon
  entrance. Engine: nothing spawns with the player within ~50 tiles (it spawned with the player 146 and 446 tiles
  away), the devotees and archers come in over the next seconds, and only one ritual exists in the world at a time.
- **The fight starts** when every devotee is dead (auto-defend killed them in my first try: walking up to them with
  auto-defend on starts the fight). The Cultist can't be hurt while it rises (`dontTakeDamage`).
- **Its loop** (`ai[0]`): 0 hover, 1 teleport (can't be hurt), 2-4 and 6-7 attacks (Fireballs, Ice Mist, Lightning
  Orb, Ancient Light), **5 = the ritual**. It teleports ~25-40 tiles above the player, often just past the top of the
  screen (fair vision's screen is ±34 rows).
- **The ritual** (`ai[0]` 5, ~400 ticks ≈ 7 s): the real one stands still on a ring with the decoys; the decoys can
  be hurt then. Sampled: with the old behaviour the real one's life never changed during a ritual, so every ritual
  completed: by the end 6 decoys and up to 10 Ancient Visions were out. The decoys that survive fly with it in
  formation (can't be hurt) and shoot Shadow Fireballs.
- **Telling the real one from a decoy** is fair: it looks different (pointed eyes, a line on the hood, no light) and
  its hover shows its true life (decoys 10000/10000). The mod uses the NPC type for that visible difference.

## What the mod does for it

- **Targeting** (`CultistRules`, Core, tested; glue in `AttackTask`):
  - `target "boss"` finds the Cultist even while it can't be hurt (`LongBosses`, also used for Golem, Moon Lord's
    core and the pillars). A decoy is never the boss and never picked: an id of one maps to the real Cultist.
  - What gets shot: the real Cultist in sight and line of sight. With `kill_minions`, when it can't be shot: its
    summons (Ancient Light first, then a Vision, then the dragon). Decoys never, also not by the minion focus.
  - **Range:** the Cultist and Moon Lord's pieces are shot out to 50 tiles (`AttackTask.LongFireTiles`). Before, the
    20-tile limit of ordinary fights held fire most of the time: round 1 below, ~250 bullets in 300 s.
- **Movement** (`CultistRules.Goal` → `BossMoveInputs.Goal`, `BossMovement`):
  - **The ritual in sight:** head for the point 14 tiles out from the ring's centre beyond the real one (from there
    no decoy is between the gun and it), flying with wings.
  - **Out of sight for 0.5 s** (a teleport above the screen): toward the last sighting, flying up until 24 tiles
    below it; given up after 10 s.
  - Evasion still overrides both.
- **Progress:** `RITUAL (N decoys): shooting the real one breaks it ...`, `N decoys in formation`, `summons: Phantasm
  Dragon, 2 Ancient Visions, 5 Ancient Light`, `heading to (x,y)`.
- `get_boss_info {boss: "cultist"}`: `BossFacts.LunaticCultist`, defeated = `NPC.downedAncientCultist`.
- **Dev (test instances only):** `dev_setup cultist_ritual {x, y}` (the player must be ~100+ tiles away; it resets the
  ritual timers and any invasion), `downed {skeletron, plantera, golem, cultist, solar, vortex, nebula, stardust,
  moonlord}` (the runner resets the ones a scenario set), `lunar_event true|false`, `pillar_shields {...}`,
  `boss: "Moon Lord"` (the Celestial Sigil's countdown).

## Benchmarks

**Every run:** the real flow from the ritual: `dev_setup cultist_ritual` 140 tiles away, `wait` 20 s, two `move_to`
legs to the ritual, `attack target "all"` on the devotees and archers (Megashark + Chlorophyte), `await boss_visible`,
then the attack below (`heal_below 0.6`, `retreat_below 0`, arena = the floor, up to 420 game s). 500 life,
Shroomite Helmet + Breastplate + Leggings, Angel Wings, Lightning Boots, 20 Greater Healing Potions, Ironskin,
Regeneration, Endurance, Swiftness. No natural spawns. **"kit"** adds the Ranger Emblem, Cross Necklace and
Philosopher's Stone, plus Wrath, Lifeforce, Rage, Heart Lamp and Cozy Fire.

Round 1, before the fire range fix (20 tiles):

| Variant | Runs | Kills | Deaths | Damage | Hits | Potions | Left % |
|---|---|---|---|---|---|---|---|
| Megashark + Crystal, kite 24 | 3 | 0 | 3 | 1452 | 43 | 3.7 | 72 |
| Megashark + Chlorophyte, kite 24 | 2 | 0 | 2 | 1630 | 45 | 4.5 | 87 |
| kit, Megashark + Crystal, kite 24 | 3 | 0 | 1 (2 timeouts) | 2135 | 54 | 7.3 | 27 |
| kit, Megashark + Crystal, auto | 3 | 1 | 2 | 1960 | 47 | 5.7 | 18 |

Round 2, shooting out to 50 tiles (the shipped behaviour):

| Variant | Runs | Kills | Deaths | Kill s | Damage | Hits | Potions | Left % |
|---|---|---|---|---|---|---|---|---|
| Megashark + Crystal, kite 24 | 3 | 0 | 3 | died 194-325 | 1354 | 40 | 4.0 | 27 |
| Megashark + Chlorophyte, kite 24 | 2 | 0 | 2 | died 153-265 | 1202 | 38 | 3.0 | 71 |
| kit, Megashark + Crystal, kite 24 | 3 | **3** | 0 | 210 | 1104 | 27 | 2.7 | 0 |
| kit, Megashark + Crystal, auto | 3 | **3** | 0 | 219 | 1183 | 32 | 3.7 | 0 |
| **kit, Venus Magnum + Crystal, auto** | 3 | **3** | 0 | **117** | **434** | **13** | **0.7** | 0 |
| kit, Venus Magnum + Chlorophyte, auto | 3 | 2 | 1 | 182 | 864 | 22 | 1.3 | 3 |

(One Megashark + Chlorophyte run in each round failed before the fight: the boss didn't show within 30 s.)

God-mode probe before both fixes (one run each, 420 s, no kill): 277-477 hits, mostly the Phantasm Dragon and
Ancient Visions (~100 each), the boss lost 1-20%. With the goal and the range fix one god-mode run killed it.

**What the numbers say:**

- **Shooting range was the biggest lever.** At 20 tiles the gun was silent most of the fight (the Cultist hovers
  20-40 tiles away); at 50 the kit wins every time.
- **Breaking the ritual** keeps the summons away: in round 2 the hits are Fireballs, Lightning Orb Arcs and Ice Mist
  (~10 each), the dragon and visions are gone from the hit lists.
- **Damage per hit matters:** Venus Magnum (high damage per shot against defense 42) halves the fight against the
  Megashark and the hits with it.
- **Homing bullets are worse** (Chlorophyte: slower, one death): they curve into decoys and summons.
- **The kit is required:** without the accessories and the extra buffs every run died.

## Plan for instance 0

Play fair throughout. The Dungeon entrance is where the player found the Old Man; nothing here says where it is.

1. **After Golem.** `get_boss_info {boss: "cultist"}`: Golem `defeated` true.
2. **Gear.** Shroomite armour (Shroomite Bars: Chlorophyte Bar + Glowing Mushrooms at an Autohammer, from the
   Truffle) or Chlorophyte, wings + Lightning Boots, 500 life, **Venus Magnum** + 1000 **Crystal Bullets** (a fight
   used ~250-450), 15 Greater Healing Potions. Accessories: Ranger Emblem, Cross Necklace, Philosopher's Stone.
   Potions: Ironskin, Regeneration, Endurance, Swiftness, Wrath, Lifeforce, Rage; a Heart Lantern and a Campfire.
3. **Be ready for the Lunar Events before the kill:** they start the moment it dies (see
   [lunar-pillars.md](lunar-pillars.md)): more bullets, potions and buffs at home.
4. **At the Dungeon entrance** (walk there with `explore`/`move_to`): `get_entities` shows the Mysterious Tablet,
   the Lunatic Devotees and Cultist Archers. Look at the ground around it: flat and open is what was measured. Place
   the Heart Lantern and the Campfire a bit away from the tablet.
5. **Start it:** drink the potions with `use_item`, then

```json
attack {"target": "all", "radius": 40, "weapon": "Venus Magnum", "ammo": "Crystal Bullet"}
attack {"target": "boss", "weapon": "Venus Magnum", "ammo": "Crystal Bullet", "strategy": "auto",
        "heal_below": 0.6, "retreat_below": 0, "arena": {"x1": X1, "x2": X2}}
wait_for_task {"timeout_s": 240}
```

   The second call is refused while no Cultist is alive yet (`no boss is alive`): repeat it after a second. Once it
   is alive `attack` takes it even off screen and waits up to 20 s for it to come into view.
6. **After the kill:** pick up the Ancient Manipulator; the pillars' icons appear on the map (`get_state.lunar`).
7. **If it goes wrong:** the devotees come back ~12 in-game hours later. Before a retry: the full kit.

## Gaps

- **The arena** was an open sky floor. The real Dungeon entrance has the Dungeon's walls and spikes nearby and the
  surface's terrain around it; a walk-through of a cramped spot wasn't measured.
- **Natural spawns** were off. On the surface at night enemies would add to it (fight by day).
- **The ritual goal alone** wasn't measured separately from the range fix (both changed between the rounds).
- **Ancient Light** is only dodged; `kill_minions` would shoot it when the Cultist can't be shot (not benchmarked).
