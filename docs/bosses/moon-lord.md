# Moon Lord: plan and benchmarks

Moon Lord is the last boss: it comes after the four [Celestial Pillars](lunar-pillars.md). I measured it in test
instance 3 (a throwaway world copy, drawing off, max time scale) with `scripts/engine-test/scenarios/82-moon-lord-*.json`:
a 600-wide stone sky bridge in the open sky, built from scratch, Moon Lord summoned with `dev_setup boss "Moon Lord"`
(the Celestial Sigil's call, `WorldGen.StartImpendingDoom`: the 12 s countdown, then it appears over the player).

**Real 2026-12 kit (Hallowed Repeater, Chlorophyte, 500 life): see [Real kit (2026-12)](#real-kit-2026-12).**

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

## Real kit (2026-12)

**Verdict: the real kit can't win (about 9% of the Moon Lord per life, and the fight must be won in one life: it
leaves when the player dies). The cheapest kit that won every time (10 of 10, twice) is Beetle armour + the Vortex
Beater (18 Vortex Fragments) + Super Healing Potions, on a platform floor with Honey and all the buffs. Each half alone
is not enough: the Vortex Beater without Beetle armour won 2 of 80, Beetle armour with the Hallowed Repeater 0 of 20.
The next try needs a Celestial Sigil (12 of each fragment), so one more Cultist → pillars cycle is needed in any case.
One cycle drops ~30 of each fragment, enough for the Vortex Beater and about two Sigils.**
Measured 2026-12-06 in test instance 3 with `scripts/engine-test/gen-moonlord-real-kit.py` →
`221-moon-lord-real-kit.json` and `221-pillar-fragment-drop.json`.

**The scene:** a 400-wide stone (or Wood Platform) floor at 0.57 × the surface depth, as in the pillar bench. Natural
spawns off, instance 0's window (1363×1360, 75 tiles across). Moon Lord summoned by `dev_setup boss` (the Sigil's
call). One life per run, up to 900 game s.

**The real kit (row a):** 500 life; Chlorophyte Helmet (ranged), Plate Mail, Greaves; Harpy Wings (Guarding); Band of
Regeneration, Hermes Boots, Cross Necklace, Cloud in a Bottle (all Warding); Hallowed Repeater + Chlorophyte Arrows;
80 Healing + 3 Greater Healing Potions; no buffs. Reflexes: quick heal 0.6, auto-defend on. Call:
`attack {target: "boss", weapon, ammo, strategy: "kite", keep_distance: 24, target_part: "hands_first",
heal_below: 0.6, retreat_below: 0, arena: the floor}`.
**Full buffs:** Ironskin, Regeneration, Swiftness, Archery, Endurance, Lifeforce, Wrath, Rage, Heart Lamp, Cozy Fire.
**Beetle armour:** Beetle Helmet, Shell, Leggings instead of Chlorophyte (accessories unchanged).

"Moon Lord dealt" = damage dealt to its parts / its 145000 life (the head 45000, hands 25000 each, core 50000), the
median over 10 runs. Clots that reach the mouth heal it, so it can pass 100% without a kill. "Eyes down" = runs that
opened the core.

| Row | Kit (10 runs each) | Kills | Moon Lord dealt / life (median, range) | Eyes down | Life s (median) | Potions |
|---|---|---|---|---|---|---|
| a | real kit, kite 24 hands_first | 0 | 9% (7-10) | 0 | 52 | 1.0 |
| a | real kit, auto | 0 | 9% (7-11) | 0 | 56 | 1.0 |
| b | + full buffs + 20 Greater Healing | 0 | 18% (14-30) | 0 | 89 | 1.5 |
| c1 | b + **Vortex Beater** + Chlorophyte Bullets | 0 | 66% (52-77) | 5 | 87 | 1.3 |
| c2 | b + Phantasm + Chlorophyte Arrows | 0 | 48% (40-55) | 0 | 86 | 1.4 |
| c3 | c1 + 20 Super Healing | 0 | 72% (65-83) | 8 | 100 | 1.5 |
| d | c1 on a platform floor + Honey | 1 | 80% (59-100) | 6 | 103 | 1.5 |
| e1 | c1 + Honey (stone) | 0 | 71% (61-85) | 6 | 101 | 1.3 |
| e2 | c1 on a platform floor | 0 | 66% (55-91) | 5 | 82 | 1.3 |
| e3 | c3 on a platform floor + Honey | 1 | 74% (62-100) | 7 | 94 | 1.3 |
| e4 | e3 with cheap buffs only (Ironskin, Regeneration, Swiftness, Heart Lamp, Cozy Fire) | 0 | 57% (51-75) | 3 | 82 | 1.4 |
| e5 | e3 in a 100-wide arena | 0 | 81% (62-96) | 8 | 103 | 1.3 |
| **f1** | **e3 in Beetle armour** | **10** | kill | 10 | **244 (kill)** | 2.9 |
| f2 | f1 in a 100-wide arena | **10** | kill | 10 | 244 (kill) | 3.0 |
| g1 | a (real kit as is) in Beetle armour | 0 | 5% (3-6) | 0 | 118 | 2.0 |
| g2 | b in Beetle armour (Repeater, no fragments) | 0 | ~100% (18-100, clots heal) | 4 | 729 | 10.5 |
| g3 | c1 in Beetle armour (stone, Greater Healing, no Honey) | 1 | 84% (71-100) | 8 | 248 | 3.0 |
| g4 | c1 in Turtle armour (no Beetle Husks) | 0 | 80% (72-91) | 9 | 206 | 3.0 |
| h1 | g3 + Super Healing (stone) | 4 | 94% (74-100) | 8 | 288 | 3.5 |
| h4 | g3 + Honey (stone) | 7 | kill (83-100) | 7 | 308 | 3.0 |
| h5 | g3 on a platform floor | 5 | 99% (88-100) | 9 | 238 | 3.0 |
| h2 | g3 on a platform floor + Honey | 9 | kill (89-100) | 10 | 252 | 2.5 |
| h3 | f1 with cheap buffs only | 3 | 94% (74-100) | 10 | 278 | 3.5 |

**What the numbers say:**

- **Damage per life is the Vortex Beater** (18 Vortex Fragments): 66% against 18% for the Hallowed Repeater with the
  same buffs. The Phantasm (also 18 Vortex) did 48%. Both keep the ammo the bot has: Phantasm uses the Chlorophyte
  Arrows, the Vortex Beater needs Chlorophyte Bullets (~900 a won fight, 66% saved by the gun).
- **Survival is Beetle armour.** Without it every kit died in 80-105 s: ~34 damage per hit, ~30 hits, and only one
  potion fits in a life (Potion Sickness 60 s). In Beetle armour a hit costs ~20 and the bot took 84 hits in a 244 s
  kill. Beetle armour costs the Chlorophyte set's ranged damage (g1: 5% a life with the Repeater), so it only pays
  with the Vortex Beater.
- **Honey, a platform floor and Super Healing** are each small without Beetle armour (+5-14 points a life), but with
  Beetle + Vortex Beater each one adds wins: 1 of 10 bare (g3), Super Healing 4, platforms 5, Honey 7, platforms +
  Honey 9, all three 10 (f1, f2). Turtle armour (no Beetle Husks yet) is close to Beetle on stone (80% against 84%
  a life) but didn't win.
- **The fished buffs** (Endurance, Lifeforce, Wrath, Rage) and Archery matter: without them e3 dropped from 74% to
  57% a life and f1 from 10 wins to 3 (h3).
- **Arena width:** 100 wide (Heart Lantern and Campfire range) is as good as 400 (f2 = f1).
- **kite 24 vs auto:** the same with the real kit.

**Fragments** (`221-pillar-fragment-drop.json`, 3 kills a pillar, Classic single player): a destroyed pillar drops
24-39 fragments (Solar 33-39, Vortex 27-37, Nebula 26-30, Stardust 24-32; the wiki: 12-20 stacks of 1-3). They float
up to ~17 tiles above the floor where the pillar stood and despawn if left (instance 0 lost its Nebula and Stardust
ones): collect them right after each kill, with wings or a block tower. Recipes checked in the engine:

| Item | Cost | Station |
|---|---|---|
| Celestial Sigil | 12 Solar + 12 Vortex + 12 Nebula + 12 Stardust | Ancient Manipulator |
| Vortex Beater | 18 Vortex | Ancient Manipulator |
| Super Healing Potion ×4 | 4 Greater Healing + 1 of each fragment | Bottle / Alchemy Table |
| Beetle Helmet / Shell / Leggings | Turtle Helmet + 4 / Turtle Scale Mail + 8 / Turtle Leggings + 6 Beetle Husks (18; Golem drops them) | Mythril Anvil |
| Turtle Helmet / Scale Mail / Leggings | 12 / 24 / 18 Chlorophyte Bars + 1 Turtle Shell each (Giant Tortoise drop) | Mythril Anvil |

One cycle (~30 of each) + the 31 Solar and 14 Vortex the character holds: Vortex Beater 18 + Sigil 12 + 5 for 20
Super Healing = 35 Vortex; ~30 Nebula/Stardust make 2 Sigils or 1 Sigil + 20-ish Super Healing. Enough for two tries.

### Plan for instance 0 (real kit)

1. **Before the next Cultist** (the pillars start at once when it dies):
   - Beetle armour: 3 Turtle Shells (Giant Tortoises, Underground Jungle) + 54 Chlorophyte Bars → Turtle armour; 18
     Beetle Husks (Golem: summon it again with a Lihzahrd Power Cell) → Beetle Helmet, Shell, Leggings.
   - 3000 Chlorophyte Bullets (~900 a fight; Musket Balls + Chlorophyte Bars), 30+ Greater Healing Potions, the buff potions (Endurance, Lifeforce, Wrath, Rage need fishing/herbs), a Heart Lantern, a
     Campfire, a Honey source (Honey Bucket from a hive pool).
2. **Pillar cycle:** as in [lunar-pillars.md](lunar-pillars.md). Pick up every fragment stack right after each pillar
   dies. Don't fight the Moon Lord that comes 60 s after the fourth pillar: go home and let it come and leave (or
   fight it only with the full kit).
3. **Craft:** Vortex Beater (18 Vortex), Celestial Sigil (12 each), Super Healing Potions (4 Greater + 1 each → 4).
4. **Arena:** a 100-tile Wood Platform row (one layer) with a small Honey pool, the Heart Lantern and the Campfire in
   the middle, away from town (no NPCs to lose) and on open sky or flat surface.
5. **The fight:** wear the Beetle armour, drink all the buffs, dip in the honey, use the Sigil (12 s), then:

```json
attack {"target": "boss", "weapon": "Vortex Beater", "ammo": "Chlorophyte Bullet", "strategy": "kite",
        "keep_distance": 24, "target_part": "hands_first", "heal_below": 0.6, "retreat_below": 0,
        "arena": {"x1": X1, "x2": X2}}
wait_for_task {"timeout_s": 300}
```

   Expect ~4 min and ~3 Super Healing Potions.

**Fixed on the way:** progress counted a killed eye as an eye left: a dead head or hand stays active at full life
with `ai[0] = -2`, so it read "2 hand eyes left (27802 life)" with one hand already dead (`MoonLordRules.IsDeadEye`).

**Gaps:** Honey was a 20-minute buff here; a real pool gives it only after a dip (it lasts ~30 s once you leave), so
the honey share of the gain is optimistic. Minions (Stardust Dragon Staff, 18 Stardust) and the Nurse (town only, a
kite over 100 tiles can't reach her) weren't measured. The first Moon Lord of instance 0 came in town and is not
in the bench (spawns off here).

## Plan for instance 0

1. **After the pillars:** Moon Lord comes 60 s after the fourth ("Impending doom approaches...": `get_state.lunar.moonLordCountdownS`).
   Don't leave the world. If the first fight is lost: a Celestial Sigil (12 of each fragment at the Ancient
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
