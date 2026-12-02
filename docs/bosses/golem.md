# Golem: plan and benchmarks

Golem is the boss after [Plantera](plantera.md) in the [hardmode plan](../hardmode-plan.md). I measured it in test
instance 3, a throwaway world copy with `dev_setup hardmode, downed_plantera`, drawing off and max time scale. The
temple corridor tests are `scripts/engine-test/scenarios/78-temple-*.json` (pass/fail). The fight benchmarks are
`79-golem-*.json`. Every room and corridor was built from scratch out of Lihzahrd Brick, 300 tiles below the surface
layer. The room reads biome `jungle`, layer `cavern`. I looked at nothing of the copy's own terrain, so the real
temple's location is still unknown.

## Plan with the real kit (2026-12)

**Verdict (after the fist dodge, 2026-12-02): one more kit piece wins it. The real kit + Venus Magnum + Chlorophyte
Bullets won 13 of 15 (~200 s; 5 of 5 end to end with a ladder climb), the real kit + Chlorophyte armour (still the Hallowed
Repeater) 5 of 5. The real kit as it is still loses: it now lives ~4.5 minutes, but the Repeater needs ~5.5-7 to kill
Golem.** See [Fist dodge](#fist-dodge-2026-12-02). Before the dodge: 0 of 155 mortal fights were won, in every arena
and with every strategy and arrow; the best lasted ~70 s of a ~4-minute fight (table below).

### Fist dodge (2026-12-02)

Why the fists hit (engine, a hit's context logged): **all but a few punches landed on a player on the row moving at
0-2 px/tick**. The decompiled AIs: a fist charges 60 ticks at home, winds up 30 (it sits still), then punches in a
straight line at the player's centre at launch (12-20 px/tick, through blocks), past the player to the ceiling or 700 px
out, and flies home along nearly the same line. The head's Fireballs (8 px/tick) and Eye Beams (11 px/tick **with an
extra update: 22 px/tick in effect**) are aimed at the centre the same way. None of them leads the target, so a player
that keeps moving is never where they were aimed. Two things made the bot stand: Golem's body counts as a jumper, and
the jumper plan replaced the old punch anticipation (the earlier attempt never reached the movement), and on the row
the jumper stance stands still.

`FistDodge` (Core, unit-tested; wired in the jumper branch of `BossMovement`, Golem only, every strategy but `hold`):

- While the head is in sight (it can shoot any moment) or a fist winds up, **never stand**: sweep back and forth
  over the body, out to 0.45 x keep_distance either side (12.6 tiles at 28, inside the 25-tile fire range from a row
  28 up). A band on one side of the body turned every ~50 ticks and the turns got hit (Hermes Boots pass 3 px/tick
  only slowly); running to the arena's ends halved the damage dealt.
- No turning round while a fist winds up and the turn could put the player back where the punch is aimed (every
  launch tick of the wind-up is checked); it turns once the punch flies.
- Every punch on its way, fist flying home and head shot is followed tick by tick: the direction whose path it misses.
  A fist that punched up past the row keeps that column clear (it comes back down there: half the fist hits were on the
  way home before this).
- These threats go only to the dodge (evasion's own dodge of them overrode it and turned back into a punch's line).
  Golem's shots are forecast with their extra updates (only Golem: other bosses' forecasts were tuned without it).

Results (row 28, Golem left on the floor 4 s then the test teleport, temple spawns, 5 runs each,
`217-golem-fist-dodge.json`; "fist/min" = fist hits per minute alive):

| Variant | Kills | Lived s | Fist/min | Hits/run (fist, Eye Beam, Fireball) |
|---|---|---|---|---|
| before: real kit, auto | 0 | 60 | 14.5 | 15, -, 2 |
| before: no wings, hold | 0 | 40 | 23.0 | 15, -, 1 |
| dodge v1 (run during wind-ups, path check): auto | 0 | 126 | 5.9 | 12, 6, 3 |
| + flying home fists, keep the run's way: auto | 0 | 243 | 3.5 | 14, 13, 6 |
| same, auto hands_first | 0 | 357 | 4.4 | 26, 11, 12 |
| + head shots to the dodge: auto hands_first | 0 | 431 | 3.5 | 25, 17, 8 |
| + band beside the body (fire range), shots with extra updates, keep moving while the head is in sight, sweep over the body: **real kit, auto hands_first** | 0 | 272 | 4.3 | 20, 8, 5 |
| same, real kit, auto (head first) | 0 | 138 | 5.1 | 12, 8, 2 |
| hold (not dodged) | 0 | 34-40 | 23-27 | 15, -, 1 |
| **(m1) + Venus Magnum + Chlorophyte Bullets** (two rounds of 5) | **5, 3** | 202 / 184 | 2.2 / 2.5 | 7, 20, 3 |
| **(m5) m1, end to end: ladder at the west wall, attack arena 10 tiles clear of it** | **5** | 199 (kill) | 2.3 | 8, 22, 3 |
| (m4) m1, ladder beside the altar | 1 | 79 | 9.0 | 12 + 3 body hits |
| **(m3) + Chlorophyte armour (Repeater)** | **5** | 204 (kill) | 3.1 | 11, 3, 2 |
| (m2) + 500 life | 0 | 290 | 3.2 | 16, 16, 4 |
| god, real kit, auto hands_first: kill time | 5 | 408 | 2.3 | 15, 46, 4 |
| god, real kit, auto: kill time | 5 | 323 | 2.6 | 14, 50, 4 |

Reading it: the dodge cut fist hits ~4x and tripled-to-quadrupled the time alive; with the real kit the fight is now a
damage race the Hallowed Repeater loses (alive ~4.5 minutes, needs ~5.5-7). One damage piece is enough: the Venus
Magnum (fists dead in ~55-80 s, kill ~200 s) or Chlorophyte armour. 500 life alone isn't. With the Venus Magnum the
Eye Beams are the main damage left (~20 hits a fight, mostly while turning). The ladder must not be under the fight:
Golem hopped up a ladder beside the altar onto the row (m4). The two lost m1 fights died to Eye Beams at ~150 and
~180 s (Golem at 6%): it is a win with little margin, so drink every buff and keep `heal_below 0.6`.

Older measurements (before the dodge):

Measured in test instance 2 at instance 0's window (1363x1360) with natural temple spawns (Lihzahrds, Flying
Snakes), in an altar room of the size vanilla makes: **84 wide x 50 tall**, Lihzahrd Brick and wall, the altar on the
floor in the middle, a corridor into each side wall, brick out past the spawn range so every spawn is a temple one.
Golem summoned with the real `collect`. Generated by `scripts/engine-test/gen-golem-real-kit.py` (scenarios
`207`-`216-golem-*.json`). Kit: **420 life**, Titanium set, Harpy Wings, Hermes Boots, Cloud in a Bottle, Cross
Necklace, Band of Regeneration, Dual Hook, **Hallowed Repeater** + 477 Cursed / 1720 Unholy Arrows, 32 Greater + 63
Healing Potions, Regeneration + Ironskin + Archery; `heal_below 0.6, retreat_below 0`, 5 runs each. Rows a-c ran
with a smaller brick shell, so a few non-temple spawns (Ice Tortoises, Icy Mermen) got in; later rounds had none.

| Arena, ammo, strategy | Runs | Kills | Lived s (range) | Fist hits | Body hits |
|---|---|---|---|---|---|
| (a) floor, Cursed / Unholy, kite 28 | 10 | 0 | 27 (25-34) | 11 | 3 |
| (a) floor, Unholy, hold | 5 | 0 | 27 | 10 | 3 |
| (b) row 28 via the ladder, Cursed / Unholy, auto hands_first | 10 | 0 | 43 (28-57) | 16 | 0 |
| (b) row 28 via the ladder, Cursed, kite 28 | 5 | 0 | 42 (17-58) | 14 | 0 |
| (b) row 28 via the ladder, hold (Unholy, Cursed, + Heart Lamp/Cozy Fire, Chlorophyte Arrows) | 20 | 0 | 27 (5-37) | 11-14 | 0-1 |
| (c) row 28, kite 44 / row 40 auto hands_first / row 40 kite 40 / row 44 auto / row 44 kite 44 | 25 | 0 | 19-50 | 7-17 | 0-1 |
| (d) row 28 teleported onto right after the summon (hold, auto, kite 12, fly_kite 20, flee_and_shoot) | 25 | 0 | 27-32 | 10-13 | 3-5 |
| **(e) row 28, Golem left to land on the floor first (4 s), then onto the row**: auto / kite 28 / Cursed auto / auto hands_first / hold | 25 | 0 | **56-75** (hold 34) | 16-17 | 0 |
| Grenade Launcher + Rocket I, row 28, hold / auto (with and without spawns) | 20 | 0 | 17-26 | 8-14 | 1 |
| row 28 via the ladder, no temple spawns: hold / auto | 10 | 0 | 29 / 66 | 17 / 20 | 0 |

Reading it:

- **The fists kill.** Every death had 10-20 fist punches in it (~30 damage each through 46 defense), about one hit
  every 3-4 s whatever the arena or strategy. With 420 life, one potion a minute and Band + Regeneration that is a
  loss within ~1 minute. Golem needs ~25 000 (head) + 15 000 (body) damage: the Hallowed Repeater does ~220 a
  second, so the fight would take 3-4 minutes.
- **`hold` is the worst** on the row (~27-34 s): it barely dodges the punches (1 dodge a fight without spawns).
  `auto` and `kite 28` live twice as long. Cursed vs Unholy: no difference.
- **Golem must not reach the row.** It spawns over the altar a third of the way down from the first solid tile above
  it (decompiled `NPC.SpawnOnPlayer`: ~34 rows up in a 50-tall room, *above* a row 28 up; platforms don't count), and
  it falls through platforms only while it is above the player. So if the player is already on the row when it
  spawns, it lands on the row (rows d: body hits, deaths at ~27 s). Summoned from the floor and climbed after it has
  landed (the ladder climb takes ~8 s: rows b; or rows e), it stays below: no body hits.
- **Higher rows don't help** (c): the fists punch out to ~700 px (~44 tiles) from their place beside the body
  (decompiled AI), the body jumps ~15 rows, and a row 44 up in a 50-tall room left the player no room to dodge.
- **More damage alone doesn't help either** (god-mode kill times, row 28, hold, one run each: Hallowed Repeater +
  Unholy 269 s, + Chlorophyte Arrows 275 s, Chlorophyte Shotbow 274 s, **Grenade Launcher + Rocket I 168 s**,
  Megashark + Chlorophyte Bullets 221 s, Venus Magnum + Chlorophyte Bullets 156 s). The Grenade Launcher's grenades
  bounce back off the floor and **hurt the player** (2-5 hits a fight): don't use it here.
- **Temple spawns** cost ~20 s of life (row 28 via the ladder: `auto` without spawns 66 s, `auto hands_first` with
  spawns 46 s).

### What the older plan's kit does in the same room (Golem kept on the floor, row 28, `auto`, `hands_first`)

| Kit | Runs | Kills | Kill s / lived s | Damage | Hits | Potions |
|---|---|---|---|---|---|---|
| **(k1) older best kit**: Chlorophyte armour, Angel Wings, Lightning Boots, Ranger Emblem, Cross Necklace, Philosopher's Stone, 500 life, Venus Magnum + Chlorophyte Bullets, Ironskin, Regeneration, Endurance, Swiftness, Wrath, Lifeforce, Rage, Heart Lamp, Cozy Fire | 5 | **5** | 107 | 775 | 32 | 2.4 |
| (k2) the real armour and accessories (420 life), real buffs, Venus Magnum + Chlorophyte Bullets | 5 | 0 | lived 43-111 | 679 | 21 | 1.2 |
| (k3) the older armour, accessories and buffs, Hallowed Repeater + Unholy | 5 | 0 | lived 83-124 | 953 | 37 | 2.2 |
| (k4) the real armour and accessories + all of k1's buffs (incl. the fish potions), Venus Magnum | 5 | 0 | lived 116-131 | 1015 | 37 | 2.0 |
| **(k5) k1 without the fish potions** (no Endurance, Lifeforce, Rage, Wrath) | 5 | **5** | 128 | 990 | 37 | 2.8 |
| (k6) k5 at 420 life | 5 | 2 | 124 (deaths at 90-106) | 848 | 31 | 2.6 |

So it needs **both** the damage (Venus Magnum or better: the fists die early and the fight is ~2 minutes) **and** the
survival kit: the real armour lost even with every buff and the Venus Magnum (k4, close: deaths after ~2 minutes),
and the older armour lost with the Hallowed Repeater (k3). The fish potions are **not** needed (k5: 5 of 5 without
them); 500 life is (k6: 2 of 5 at 420). Not split further: which of Chlorophyte armour, Angel Wings, Lightning
Boots, Ranger Emblem and Philosopher's Stone carries it.

### What to do (instance 0)

1. **Not Golem yet: one damage piece first** (measured with the fist dodge, round `217`): the **Venus Magnum** +
   **Chlorophyte Bullets** (Chlorophyte Bar + 70 Musket Balls) — Plantera drops the Magnum 1 time in 8 after the
   first kill — **or Chlorophyte armour** (54 bars) with the Repeater. Either won (13 of 15 / 5 of 5) with the rest of the real kit.
   500 life alone doesn't.
2. **The temple run can be done now** (it needs no fight kit): [jungle-temple playbook](../playbooks/jungle-temple.md):
   find the temple, open the door (the key is used), loot Lihzahrd Chests for power cells (no key needed), find and
   measure the altar room, and leave. Nothing there despawns.
3. **The fight, once the kit is there** (k1's procedure in a vanilla-sized room):
   - Build a full-width platform row **28 above the floor** and a ladder of 3-4-wide platforms every 4 rows **against a
     side wall** (`build_platforms`), and give `attack` an arena that starts ~10 tiles from the ladder. Golem jumps ~15
     rows: it can't reach the row from the floor, but it hopped up a ladder beside the altar (m4).
   - Stand on the **floor** by the altar, `collect {x, y, allow_boss_summon: true}`, then **climb the ladder at once**
     (`set_reflexes {auto_defend: false}`, `move_to` the ladder's top, `set_reflexes {auto_defend: true}`). Never be on
     the row when it spawns: it would land on the row.
   - `attack {"target": "boss", "weapon": "Venus Magnum", "ammo": "Chlorophyte Bullet", "strategy": "auto",
     "target_part": "hands_first", "keep_distance": 28, "heal_below": 0.6, "retreat_below": 0, "arena": {"x1": X1, "x2": X2}}`.

### Tools checked for the temple run (2026-12-02, feat/v1)

- `78-temple-*` all pass: plates and the spike pit are walked past lit, dark and with Dangersense; the held-right
  control is darted; `door open` unlocks the Lihzahrd Door with the Temple Key (used up).
- **Lihzahrd Chests need no key** (1.4.4 `Chest.IsLocked` is false for style 16): `211-temple-lihzahrd-chest-no-key`
  passes. `ChestAccess.KeyFor` no longer maps them to the Temple Key (dead code, but it said the wrong thing).
- The real altar room (decompiled `WorldGen.makeTemple`): the last room is an 88-104 x 60-67 block hollowed with a
  ragged 3-7 tile rim, so **~74-98 wide and ~46-61 tall inside**, the altar on its floor within ~10 tiles of the
  middle. A row 28 up always fits.

### Gaps

- **Eye Beams** are the main damage once the fists miss (~20 hits a fight with the Venus Magnum), mostly while the
  sweep turns. `hold` still doesn't dodge (by design).
- The climb to the row was measured with the ladder (rows b) or a test teleport after landing (rows e and k).
- Eye Beams (the head below half life) and the free head were barely reached with the real kit.

## TL;DR (older plan: Chlorophyte armour, Venus Magnum, 500 life, default view)

- **The arena decides it.** On the floor of the altar room every fight was lost: 0 of 33 mortal runs over
  eleven variants, with every weapon and strategy and the full kit. The fists punch along the floor from across the room
  and the body lands on you.
- **Fight from a platform row.** Build a full-width platform row about **28 tiles above the floor** (Golem can't
  jump that high) and a platform ladder beside the altar to climb it. With the best kit this won **6 of 7** fights
  when the player was put on the row, and **2 of 3 end to end** with the real climb. A fight takes about 1.5-2
  minutes and 1-3 Greater Healing Potions.
- **What to shoot, and with what:**
  - **Weapon:** Venus Magnum (Plantera's drop) with **Chlorophyte Bullets**, which home in. Crystal Bullets and the
    Megashark were worse.
  - **Strategy:** `auto`.
  - **Target:** `target_part "hands_first"`, so the fists die first. That halved the fist hits and made the fight
    faster.
- **Kit:**
  - Chlorophyte (ranged) armour, Angel Wings + Lightning Boots, 500 life.
  - Ranger Emblem, Cross Necklace, Philosopher's Stone.
  - Potions: Ironskin, Regeneration, Endurance, Swiftness, Wrath, Rage, Lifeforce.
  - A Heart Lantern and a Campfire (Heart Lamp / Cozy Fire).
- **Getting in:**
  - `door {x, y, action: "open"}` unlocks the Lihzahrd Door with the Temple Key.
  - Walks never step on pressure plates. `explore` lights the dark corridors with torches. A Dangersense buff shows
    plates in the dark.
- **Summon:** stand by the Lihzahrd Altar, then `collect {x, y, allow_boss_summon: true}`. It uses one Lihzahrd Power
  Cell, and Golem appears over the altar.
- attack: `{"target": "boss", "weapon": "Venus Magnum", "ammo": "Chlorophyte Bullet", "strategy": "auto",
  "target_part": "hands_first", "keep_distance": 28, "heal_below": 0.6, "retreat_below": 0, "arena": {"x1": X1, "x2": X2}}`.

## The boss (Classic, 1.4.4)

The facts come from the wiki ([Golem](https://terraria.wiki.gg/wiki/Golem),
[strategies](https://terraria.wiki.gg/wiki/Guide:Golem_strategies)) and from the engine (`dev_npcs`, sampled during
fights).

| Part | Type | Life | Defense | Contact | Notes |
|---|---|---|---|---|---|
| Golem (body, the boss) | 245 | 15000 | 26 | 72 | `dontTakeDamage` while the head is on. It hops at the player at ~0.28 tiles/tick sideways, up to ~20 tiles high. Without a line of sight it leaps through blocks |
| Golem Head | 246 | 25000 | 20 | 64 | Fireballs (258), bouncing, 36 (48 below half life), may set you on fire. Eye Beams (259) from half life, 56, through blocks |
| Golem Fist (×2) | 247/248 | 10000 | 28 | 59 | Wind-up (`ai[0]` 1), then a straight punch (`ai[0]` 2) at ~0.9-1.5 tiles/tick, measured 30-47 tiles out from the body, through blocks. They fire more often as their life drops |
| Golem Head (free) | 249 | 16000 | 32 | 80 | When the head's life runs out it flies free. It can't be hurt and fires Eye Beams in pairs. It dies with the body |

- **Spawn:** the Lihzahrd Altar's right-click works in Hardmode after Plantera, with no Golem alive. It uses one
  Lihzahrd Power Cell from anywhere in the inventory. Golem appears over the altar, about a third of the way down from
  the ceiling. In the engine it spawned with the player 8 tiles from the altar, but not from 30-50 tiles: stand by
  the altar.
- **Enrage:** Golem enrages outside the Underground Jungle (the wiki says it then jumps faster and fires Eye Beams
  faster). Lihzahrd Brick counts as jungle, so the test altar room reads biome `jungle` and Golem isn't enraged there.
  In my sky-room probes (biome not jungle) defense and damage didn't change. I didn't measure the speed.
- **Drops:** Picksaw (pick power 210: Lihzahrd Bricks) or one weapon (Stynger, Possessed Hatchet, Sun Stone, Eye of
  the Golem, Heat Ray, Staff of Earth, Golem Fist), Beetle Husks and Greater Healing Potions.
- **Temple traps:**
  - Lihzahrd Pressure Plates (`PressurePlates`, style 6, only players trigger them) are wired to Dart, Super Dart,
    Flame, Spiky Ball and Spear Traps (`Traps`, frameY style 0-4).
  - Wooden Spikes (`WoodenSpikes`) hurt on touch.
  - Lihzahrd Brick and the altar need pick power 210. The only such pick is Golem's Picksaw.

## What the mod does for it

- **Temple navigation (scenarios 78, all pass):**
  - Pressure plates are hazards (`GameTileGrid`: never stepped on or broken), and so are spikes (touch damage). Lit,
    `move_to` jumps over the plates and the 3-wide wooden spike pit without a hit.
  - Dark, `explore right` places torches and passes. With a Dangersense buff (vanilla shows dangerous tiles in the
    dark) it passes too, about 2x faster.
  - The control run (held "right") steps on the plates and takes Poison Darts. That proves the wired traps fire.
  - Lihzahrd Bricks are never dug, even with a Picksaw in the bag: the walks only go around.
  - `move_to` can't target an unseen goal in a dark corridor (`goal_not_standable`). Use `explore`, or light the way.
- **The Lihzahrd Door:**
  - A locked door is solid to the pathfinder, so walks never spend the key.
  - `door {x, y, action: "open"}` on it unlocks it with a Temple Key, then opens it. This works only after Plantera
    and uses up the key, as vanilla does (`DoorActions.TryUnlock`). Scenario `78-temple-door-temple-key`: unlocked,
    walked through, key used up.
  - Without the key or before Plantera the call is refused with the reason.
- **The altar:**
  - `collect {x, y, allow_boss_summon: true}` on the Lihzahrd Altar starts `LihzahrdAltarTask`. It walks within
    interaction reach and does the right-click (`AltarAccess.TrySummon`): one cell used, `NPC.SpawnOnPlayer`. The
    result is `{summoned: "Golem", altarX, altarY, powerCellsLeft}`.
  - It is refused without `allow_boss_summon`, before Hardmode or Plantera, while Golem lives, or without a cell
    (`GolemSummon.Refusal`, Core, tested).
- **The fight** (`GolemRules`, Core, tested; glue in `AttackTask`):
  - **Targeting:** `target "boss"` finds the body even though it can't be hurt, and any piece maps to the body. The
    body is the fight's target and its death ends the fight.
  - **What gets shot:** the head while the body can't be hurt, then the body. With `hands_first`, a visible fist
    first (least life first, within 30 tiles). The free head can't be hurt and is only dodged.
  - **Progress:** shows `head N% (body can't be hurt until the head is down)` or `head down, body N%`, and
    `GOLEM ENRAGED` while the player is outside the Underground Jungle (with a recent event).
  - **Dodging the fists:** they are anticipated like the Twins' dashes (`BossMoveInputs.Punchers`,
    `DashThreat.Punch*`: 1.2 tiles/tick, 50 tiles, 45 ticks; with wings). Any non-boss NPC moving at 0.75+ tiles/tick
    is watched like a projectile from beyond the usual 16-tile range. Neither change made a measurable difference on
    the floor (god-mode hits ~100 a fight before and after). The platform row is what changed the outcome.
- `get_boss_info {boss: "golem"}` uses `BossFacts.Golem` and the defeated flag `NPC.downedGolemBoss`.
- **Dev (test instances only):**
  - `dev_setup` `downed_plantera` / `downed_golem` (the runner resets them after a scenario).
  - place_tiles `wire: true`, alone or on any entry: red wire.
  - `Traps` / `PressurePlates` take `style` in frameY, and traps take `dir: left|right`.
  - `ClosedDoor` with a style is set by frame (style 11 = the locked Lihzahrd Door, which vanilla won't place).
  - `expect.life_below` for control scenarios.

## Benchmarks

**Every run, unless a row says otherwise:**
- **Setup:** Golem summoned with the real tool (`collect allow_boss_summon` on the altar, one Lihzahrd Power Cell).
  The room has Lihzahrd Brick walls and floor, torches, and biome jungle. No natural spawns.
- **Gear:** Chlorophyte Helmet + Plate Mail + Greaves, Angel Wings, Lightning Boots, 500 life, 20 Greater Healing
  Potions.
- **Buffs:** Ironskin, Regeneration, Endurance, Swiftness.
- **Attack:** `heal_below 0.6`, `retreat_below 0`, `arena` = the room's columns 2..W-2, up to 400 game s.

**Labels:**
- **"kit":** adds the Ranger Emblem, Cross Necklace and Philosopher's Stone, plus Wrath, Heart Lamp and Cozy Fire.
- **"+L/R":** adds Lifeforce and Rage.
- **"row 28":** a full-width platform row 28 above the floor of a 40-tall room. In the "row 28" rows the player is put
  on it right after the summon (`dev_setup` teleport, a test shortcut). The end-to-end row climbs a platform ladder
  instead.

Damage is life lost (healing not subtracted). Times are the kill time or, when every run died, how long the player
lived.

| Variant (room, weapon + ammo, strategy) | Runs | Kills | Deaths | Time s | Damage | Hits | Potions | Left % |
|---|---|---|---|---|---|---|---|---|
| 80x24 floor, Megashark + Chloro, kite 20 | 3 | 0 | 3 | died 34-46 | 664 | 27 | 1 | 100 |
| 80x24 floor, kite 28 | 3 | 0 | 3 | died 25-37 | 629 | 23 | 1 | 100 |
| 80x24 floor, auto | 3 | 0 | 3 | died 36-41 | 637 | 25 | 1 | 100 |
| 80x24 floor, fly_kite 20 | 3 | 0 | 3 | died 31-42 | 645 | 25 | 1 | 100 |
| 80x24 floor, kite 20, hands_first | 3 | 0 | 3 | died 34-41 | 668 | 25 | 1 | 100 |
| 80x24 floor, kite 28 / kit kite 28 / kit kite 20 (fist anticipation on) | 9 | 0 | 9 | died | - | - | - | 100 |
| 120x30 floor, kit kite 28 | 3 | 0 | 3 | died | - | - | - | 100 |
| row 28, Megashark + Chloro, kit, auto | 3 | 0 | 3 | died 118-120 | 989 | 37 | 2 | 90-100 |
| row 28, Megashark + Chloro, kit, kite 28 | 3 | 0 | 3 | died 115-134 | 982 | 37 | 2 | 62-100 |
| row 28, Venus Magnum + Crystal, kit, auto | 3 | 0 | 3 | died 72-98 | 777 | 30 | 1 | 100 |
| row 28, Megashark + Crystal, kit, auto | 3 | 0 | 3 | died 95-116 | 899 | 33 | 1.7 | 100 |
| row 28, Venus Magnum + Chloro, kit, auto | 3 | 1 | 2 | 125 | 973 | 40 | 2 | 46 |
| row 28, VM + Chloro, kit, auto, hands_first | 3 | 2 | 1 | 116 | 898 | 35 | 1.7 | 3 |
| row 28, VM + Chloro, kit +L/R, auto | 3 | 2 | 1 | 128 | 1049 | 40 | 2.7 | 33 |
| **row 28, VM + Chloro, kit +L/R, auto, hands_first** | 7 | **6** | 1 | 111 | 887 | 36 | 2 | 2 |
| **end to end: ladder climb, same** | 3 | **2** | 1 | 94 | 847 | 38 | 2.3 | 33 |
| controls: 80x40 floor (no row), same best kit | 3 | 0 | 3 | died 36-71 | 755 | 26 | 1.3 | 100 |
| controls: 80x24 floor, same best kit | 3 | 0 | 3 | died 39-75 | 816 | 28 | 1.7 | 100 |

The best row combines 3 runs (`79-golem-altar-room-tall-row-fists.json`) and 4 runs
(`79-golem-altar-room-tall-row-best.json`, 4 of 4).

**God-mode probes** (one run each; the player never dies, so these count hits per whole fight):

| Variant | Kill s | Hits | By fists / Eye Beams / Fireballs / body |
|---|---|---|---|
| 80x24 floor, kite 20 | 166-177 | 98-99 | 33-35 / 30-33 / 19-22 / 11-14 |
| 80x24 floor, kite 36 | 172-186 | 91-115 | 34-37 / 30-34 / 18-27 / 9-20 |
| 80x24 floor, fly_kite 28 | 176-179 | 112-131 | 35-38 / 30-41 / 22-25 / 22-30 |
| 80x24, rows 8 and 16, kite 28 | 180-191 | 105-126 | 35-40 / 29-34 / 21-26 / 18-31 |
| row 28, kite 28 | 184 | 88 | 21 / 40 / 14 / 12 |
| row 28, auto | 176 | 77 | 25 / 32 / 11 / 9 |
| row 28, hold | 182 | 122 | 28 / 44 / 24 / 25 |

**What the numbers say:**

- **On the floor the fists decide it.**
  - The fists punch along the floor at about one punch per second per fist, and running doesn't get out of the line.
    Mortal runs died in 25-75 s, before the head was half down. That was 0 of 33 with every strategy, room size and
    kit tried.
  - A taller room alone (80x40, no row) and low platform rows (8/16, which Golem jumps onto) didn't help.
- **The row 28 up is the big lever.**
  - Golem can't jump that high (the wiki's advice: 25-30). Fist hits fall from ~35 to ~11-21 per fight, and body hits
    nearly vanish.
  - The rest is Eye Beams, 16-23 a fight. They come from the head below half life and from the free head, and they
    pass through blocks.
- **Damage output is the second lever.**
  - Venus Magnum + Chlorophyte Bullets (homing) beat the Megashark and Crystal Bullets: the fight is ~115 s against
    ~180 s in god mode with the Megashark.
  - `hands_first` kills both fists early (10000 each, defense 28). The fight got no slower (~116 s), and the fist hits
    halved (to ~11).
- **`auto` beats kite and hold on the row:** it stands and shoots, and the dodges still fly.
- **Lifeforce/Rage:** no clear gain on their own (2 of 3). Together with `hands_first`: 6 of 7.
- **End to end** (`79-golem-end-to-end.json`):
  - The flow: summon from the floor, auto-defend off, `move_to` up the platform ladder (3-wide pieces every 4 rows
    beside the altar), auto-defend on, attack. It won 2 of 3 in ~94 s.
  - The loss died before the head was down.
  - Without auto-defend off, the climb stalled: `move_to` was paused by auto-defend against the fists for 15 s.

## Plan for instance 0

Play fair throughout. The temple, its corridors, the altar room and the power cells are found with fair vision.
Nothing here says where anything is in the real world.

1. **After Plantera.** `get_boss_info {boss: "golem"}`: Plantera `defeated` true, and the Temple Key in the inventory
   (Plantera's drop).
2. **Gear.** Chlorophyte armour (Chlorophyte Ore: Underground Jungle, after Plantera), wings + Lightning Boots, 500
   life, **Venus Magnum** (or the Megashark) + **1000+ Chlorophyte Bullets** (a fight used ~300), 15+ Greater Healing
   Potions. Accessories: Ranger Emblem, Cross Necklace, Philosopher's Stone. Potions: Ironskin, Regeneration,
   Endurance, Swiftness, Wrath, Rage, Lifeforce. A Heart Lantern and a Campfire. Also a Dangersense Potion, ~100
   torches and ~300 Wood Platforms.
3. **Find the temple** (Lihzahrd Brick, in the Underground Jungle) with `explore` / `explore_caves`. At the locked
   Lihzahrd Door (`inspect` shows it):

```json
door {"x": DX, "y": DY, "action": "open"}
```

4. **Walk the corridors.** Drink the Dangersense Potion (`use_item`) first. Use `explore {direction, distance}` with
   torches on, or `move_to` to visible spots. Walks never step on plates. Kill the Lihzahrds and Flying Snakes with
   `attack`, and collect the **Lihzahrd Power Cells** they drop (`pick_up_items`). Also `loot_chest` the Lihzahrd
   Chests, which hold cells; I haven't checked that unlocking works (see Gaps).
5. **The altar room.** Find the altar: `find {category: "valuable"}` or `inspect`. Then measure the room
   (`get_map`):
   - **Row:** a full-width platform row ~28 above the floor, using `build_platforms` on a ladder. If the room is
     lower, go as high as it allows, at least 25 rows if possible; lower than that hasn't been measured.
   - **Ladder:** 3-wide platform pieces every 4 rows beside the altar, from the floor up to the row.
   - **Buff stations:** `place` the Heart Lantern and the Campfire near the middle.
   - **Biome:** check `get_state` biome `jungle`, otherwise Golem enrages.
6. **Summon and climb.** Drink the potions with `use_item`, stand next to the altar, then:

```json
collect {"x": AX, "y": AY, "allow_boss_summon": true}
set_reflexes {"auto_defend": false}
move_to {"x": LADDER_X, "y": ROW_Y - 1}
set_reflexes {"auto_defend": true}
attack {"target": "boss", "weapon": "Venus Magnum", "ammo": "Chlorophyte Bullet", "strategy": "auto",
        "target_part": "hands_first", "keep_distance": 28, "heal_below": 0.6, "retreat_below": 0,
        "arena": {"x1": X1, "x2": X2}}
wait_for_task {"timeout_s": 240}
```

7. **After the kill.** `pick_up_items` the drops (Picksaw or a weapon, Beetle Husks).
8. **If it goes wrong.** Dying ends the fight and the power cell is spent. Before a retry: more potions, a higher row,
   and check the biome.

## Gaps

- **Room size:** the real altar room's size is unknown. All benchmarks used an 80-wide room, 24-40 tall. If the real
  room can't fit a row 25-30 up, I haven't measured what happens.
- **Fist dodging on the floor stays poor.** Neither the fist-punch anticipation nor watching fast movers from afar
  changed the hit counts. The platform row is the workaround, not a fix.
- **Eye Beams** pass through blocks and cause half the hits on the row. Nothing specific dodges them beyond the
  generic projectile dodge.
- **Lihzahrd Chests:** `ChestAccess` maps their style to the Temple Key, but in 1.4.4 they may open after Plantera
  without one. I didn't verify it: placing a style-16 chest with `dev_setup` failed. If a chest consumes the key,
  open the door first anyway (it always comes first).
- **Temple spawns** (Lihzahrds, Flying Snakes) during the fight weren't measured (`no_spawns` was on). The wiki
  recommends their banners.
- **Enrage speed** outside the jungle wasn't measured. Only defense and damage were compared, and they were the same.
- **Test shortcut:** 4 of the 7 best-kit runs started on the row by a `dev_setup` teleport. The end-to-end climb won 2
  of 3.
