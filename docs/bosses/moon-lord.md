# Moon Lord: plan and benchmarks

Moon Lord is the last boss: it comes after the four [Celestial Pillars](lunar-pillars.md). I measured it in test
instance 3 (a throwaway world copy, drawing off, max time scale) with `scripts/engine-test/scenarios/82-moon-lord-*.json`:
a 600-wide stone sky bridge in the open sky, built from scratch, Moon Lord summoned with `dev_setup boss "Moon Lord"`
(the Celestial Sigil's call, `WorldGen.StartImpendingDoom`: the 12 s countdown, then it appears over the player).

## TL;DR

- **Won 3 of 3 in ~5 min** with a **defensive kit** and `kite` 24 + `target_part "hands_first"`:
  - **Armour:** Beetle Helmet + Shell + Leggings (defense, not damage).
  - **Accessories:** Angel Wings, Lightning Boots, Frozen Turtle Shell, Cross Necklace, **Charm of Myths**.
  - **Weapon:** Vortex Beater + Chlorophyte Bullets (18 Vortex Fragments at the Ancient Manipulator: the Vortex
    Pillar's drop). 20 Super Healing Potions (~6 a fight), 500 life, all the Cultist kit's buffs.
- **With the damage kit** (Shroomite + Ranger Emblem + Philosopher's Stone) **every run died** in 56-137 s (0 of 18):
  ~1000 damage taken before the eyes were half down. A Beetle kit without the Charm of Myths lived 210-270 s and got the
  core to 31-65% (0 of 3).
- **What the mod does:** `attack target "boss"` (= the core): shoots an open eye (head first by default, hands first
  with `hands_first`), then the core once all three eyes are down; never the invincible True Eyes; the **Phantasmal
  Deathray** is dodged as a sweeping beam (`BeamThreat`); shoots out to 50 tiles. Progress shows each eye's life,
  `core shut`/`CORE OPEN`, True Eyes and `DEATHRAY`.
- attack: `{"target": "boss", "weapon": "Vortex Beater", "ammo": "Chlorophyte Bullet", "strategy": "kite",
  "keep_distance": 24, "target_part": "hands_first", "heal_below": 0.6, "retreat_below": 0, "arena": {"x1": X1, "x2": X2}}`.

## The boss (Classic, 1.4.4)

From the wiki ([Moon Lord](https://terraria.wiki.gg/wiki/Moon_Lord)) and the engine (`dev_npcs`).

| Part | Type | Life | Defense | Notes |
|---|---|---|---|---|
| Core (the boss) | 398 | 50000 | 70 | Can be hurt only once the three eyes are down. Its death ends the fight |
| Head (eye) | 396 | 45000 | 50 | Hurt only while open (~12.5 s of a 20 s loop). Phantasmal Deathray, Phantasmal Bolts, Moon Leeches |
| Hand (eye) ×2 | 397 | 25000 | 40 | Hurt only while open (~8 of 10 s). Phantasmal Eyes (homing, explode), Spheres (through blocks), Bolts |
| True Eye of Cthulhu | 400 | | | A dead eye flies on: can't be hurt, bolts, spheres and its own thinner deathray |
| Moon Leech Clot | 401 | | | From the head; heals Moon Lord if it reaches the mouth |

- **Summon:** 60 s after the fourth pillar ("Impending doom approaches..."), or a Celestial Sigil (12 s). It
  appears over the player and follows slowly; the core stays ~8 tiles below the player's level.
- **The Phantasmal Deathray** (projectile 455; measured): a beam from the eye, `localAI[1]` its length (growing to
  2400 px = 150 tiles), `ai[0]` its sweep (±0.012 rad/tick: ~0.7° a tick, ~120° over its life), velocity its unit
  direction, width 36 px, 50 damage on the scaled projectile (150 in the wiki's table). At 40 tiles from the origin the
  beam's edge moves ~0.5 tiles/tick, faster than a run: staying close to the source makes it easier to step out of.
- **Engine hit lists** (god mode, a kill): Phantasmal Eyes ~40%, Bolts and Spheres ~20% each, the Deathray ~10-15%,
  True Eyes the rest.

## What the mod does for it

- **Targeting** (`MoonLordRules`, Core, tested; glue in `AttackTask`):
  - `target "boss"` finds the core even while it can't be hurt (`LongBosses`); an id of a head, hand or True Eye maps
    to the core.
  - What gets shot (`MoonLordRules.Pick`): an open eye in sight and line of sight, the head's first (it stops the
    Deathray and the leeches), the hands' with `hands_first` (least life first), the core once it can be hurt. True
    Eyes and closed eyes never.
  - Shots go out to 50 tiles (`LongFireTiles`, as for the Cultist).
- **The Deathray** (`BeamThreat`): every visible-range beam becomes up to 6 points along it within 30 tiles of the
  player, each moving with the sweep (ω·r, ω from the beam's `ai[0]`), half-width 2 tiles. The usual evasion then sees
  the beam coming and steps, jumps or flies out of it. Lasers are no longer treated as a box at their origin
  (`CombatKit.IsBeam`).
- **Progress:** `head eye 80%, 2 hand eyes left (42000 life), core shut (kill the eyes), 1 True Eye (can't be hurt),
  DEATHRAY`.
- `get_boss_info {boss: "moon lord"}`: `BossFacts.MoonLord`, defeated = `NPC.downedMoonlord`; `get_state.lunar.moonLordCountdownS`
  during the countdown.

## Benchmarks

**Every run:** `dev_setup boss "Moon Lord"` on the 600-wide bridge, `await boss_visible`, then `attack` with
`heal_below 0.6`, `retreat_below 0`, arena = the bridge, up to 900 game s. 500 life, 20 Super Healing Potions, buffs
Ironskin, Regeneration, Endurance, Swiftness, Wrath, Lifeforce, Rage, Heart Lamp, Cozy Fire, no natural spawns.

**Kits:**
- **damage:** Shroomite Helmet + Breastplate + Leggings, Angel Wings, Lightning Boots, Ranger Emblem, Cross Necklace,
  Philosopher's Stone.
- **tank:** Beetle Helmet + Shell + Leggings, Angel Wings, Lightning Boots, Paladin's Shield, Frozen Turtle Shell,
  Cross Necklace.
- **tank2:** Beetle Helmet + Shell + Leggings, Angel Wings, Lightning Boots, Frozen Turtle Shell, Cross Necklace,
  Charm of Myths.

"Core left" is the core's life at the end (100 = the eyes weren't all down).

| Variant (kit, weapon, strategy) | Runs | Kills | Deaths | Kill / lived s | Damage | Hits | Potions | Core left % |
|---|---|---|---|---|---|---|---|---|
| god: damage, Vortex Beater + Chloro, kite 24 | 1 | 1 | - | 184 | 2549 | 63 | - | 0 |
| god: damage, Phantasm + Holy Arrows, kite 24 | 1 | 1 | - | 810 | 10689 | 267 | - | 0 |
| god: damage, Megashark + Chloro, kite 24 | 1 | 0 | - | 900 (timeout) | 13475 | 340 | - | 92 |
| damage, VB, kite 24 | 3 | 0 | 3 | 86-100 | 1098 | 29 | 2.0 | 92 |
| damage, VB, auto | 3 | 0 | 3 | 67-92 | 891 | 24 | 1.3 | 96 |
| damage, VB, kite 32 | 3 | 0 | 3 | 79-97 | 967 | 29 | 2.0 | 89 |
| damage, VB, fly_kite 24 | 3 | 0 | 3 | 58-78 | 867 | 26 | 1.7 | 100 |
| damage, VB, kite 24, hands_first | 3 | 0 | 3 | 100-137 | 1205 | 33 | 2.3 | 73 |
| damage, VB, kite 40, hands_first | 3 | 0 | 3 | 56-102 | 835 | 25 | 1.3 | 97 |
| tank, VB, kite 24, hands_first | 3 | 0 | 3 | 212-267 | 1655 | 87 | 3.7 | 48 |
| **tank2, VB, kite 24, hands_first** | 3 | **3** | 0 | **309** | 2355 | 105 | 6.0 | 0 |
| tank2, VB, auto, hands_first | 3 | 1 | 2 | 299 | 2112 | 90 | 4.7 | 29 |
| tank2, VB, kite 24, head first | 3 | 2 | 1 | 308 | 2240 | 102 | 5.7 | 1 |

**What the numbers say:**

- **Defense beats damage here.** The damage kit takes ~35 per hit and dies after ~30 hits; the Beetle kits ~19 per
  hit and last 100+ hits. The fight is longer without Shroomite (~5 min against ~3 in god mode) but it is survived.
- **Charm of Myths** (Band of Regeneration + Philosopher's Stone: potions every 45 s) turned the tank kit's 0 of 3
  into 3 of 3: 6 potions a fight instead of 4.
- **hands_first** helps (3/3 vs 2/3 head first with tank2): the Phantasmal Eyes, the biggest hitter, stop sooner.
- **kite 24** beats auto and fly_kite; farther (kite 32/40) is no better.
- **The Vortex Beater** is the weapon: Phantasm (arrows) took 4x as long in god mode, the Megashark didn't get the
  eyes down in 15 min.

## Plan for instance 0

1. **After the pillars:** Moon Lord comes 60 s after the fourth ("Impending doom approaches...": `get_state.lunar.moonLordCountdownS`).
   Don't leave the world. If the first fight is lost: a Celestial Sigil (20 of each fragment at the Ancient
   Manipulator) summons it again (12 s countdown).
2. **Gear before the last pillar:** Beetle armour (Beetle Husks from Golem + Turtle armour, Autohammer/Mythril Anvil),
   Frozen Turtle Shell, Cross Necklace, Charm of Myths, wings + Lightning Boots; **Vortex Beater** (18 Vortex
   Fragments) + 3000 Chlorophyte Bullets (a fight used ~900); 20 Super Healing Potions (fragments + Greater Healing
   Potions); all the buffs; a Heart Lantern and a Campfire.
3. **Arena:** a long flat bridge (500+ tiles) in the open sky or on the surface, away from the pillars' zones (their
   enemies would join). Place the Heart Lantern and Campfire in the middle.
4. **The fight:**

```json
attack {"target": "boss", "weapon": "Vortex Beater", "ammo": "Chlorophyte Bullet", "strategy": "kite",
        "keep_distance": 24, "target_part": "hands_first", "heal_below": 0.6, "retreat_below": 0,
        "arena": {"x1": X1, "x2": X2}}
wait_for_task {"timeout_s": 300}
```

   Repeat the call if it is refused before Moon Lord is on screen.
5. **After the kill:** Luminite, two weapons (S.D.M.G. for this ranged character), the Portal Gun. The game is beaten.

## Gaps

- **The Deathray dodge** wasn't compared against no beam handling (no control run): it causes ~10-15% of the hits
  either way.
- **Natural spawns and the pillars' leftovers** were off; a real arena near a pillar zone would add enemies.
- **Platforms/honey arenas** (common in human play) weren't tried; one flat stone bridge only.
- **Gear realism:** the tank kit assumes Beetle armour and a Charm of Myths (Band of Regeneration + Philosopher's
  Stone at a Tinkerer's Workshop) are made before; neither is in the character's inventory yet.
