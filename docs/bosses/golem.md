# Golem: plan and benchmarks

Golem is the boss after [Plantera](plantera.md) in the [hardmode plan](../hardmode-plan.md). I measured it in test
instance 3, a throwaway world copy with `dev_setup hardmode, downed_plantera`, drawing off and max time scale. The
temple corridor tests are `scripts/engine-test/scenarios/78-temple-*.json` (pass/fail). The fight benchmarks are
`79-golem-*.json`. Every room and corridor was built from scratch out of Lihzahrd Brick, 300 tiles below the surface
layer. The room reads biome `jungle`, layer `cavern`. I looked at nothing of the copy's own terrain, so the real
temple's location is still unknown.

## TL;DR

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
