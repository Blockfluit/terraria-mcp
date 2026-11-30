# Plantera: plan and benchmarks

The boss after the three mechanical ones in the [hardmode plan](../hardmode-plan.md) ([the Destroyer](destroyer.md),
[the Twins](twins.md), [Skeletron Prime](skeletron-prime.md)). Measured in test instance 1 (throwaway world copy,
`dev_setup hardmode`, drawing off, max time scale) with `scripts/engine-test/scenarios/73-plantera-jungle-tunnel.json`
(benchmark), `74-plantera-bulb-collect.json` (pass/fail: the bulb) and `75-plantera-arena-dig.json` (digging the
arena). Every arena is built from scratch inside a mud box 200 tiles under the surface layer (jungle grass floor and
ceiling, jungle walls, torches): nothing of the copy's terrain was looked at.

## TL;DR

- **The arena decides it.** In the classic 14-tall jungle tunnel the post-mech kit lost 20 of 21 fights whatever
  the weapon or strategy (seeds, ~15 px/tick, did ~half the hits). Dug **22-30 tall** (160 wide) with **no platform
  rows**, `strategy "kite", keep_distance 28` won **every fight: 9 of 9** (160x22: 3/3, 160x30: 3/3, end to end
  with the real bulb and tools: 3/3), ~2.5-3.5 min, ~400-800 damage taken, 1-2 Greater Healing Potions.
- **Platform rows hurt**: the same 30-tall room with two full-width rows took 24 hits a fight instead of 15.
- **kite, not auto**: auto lost 1 of 3 in the 30-tall room (it stands to shoot; seeds come in faster).
- **Gear**: Hallowed armour, Angel Wings + Lightning Boots, 500 life, Megashark + Crystal Bullets (or Hallowed
  Repeater + Chlorophyte Arrows: the same), Greater Healing Potions, Ironskin/Regeneration/Endurance/Archery. Adding a
  **Ranger Emblem, Cross Necklace, Philosopher's Stone** and a **Heart Lantern + Campfire** (+ Wrath) halves the damage
  taken and makes it a ~2-minute fight (6 of 6, 0-1 potions); with those even the 14-tall tunnel won 3 of 3.
  At 400 life (no Life Fruit) 2 of 3.
- **Summon**: find the bulb fairly (`explore_caves stop_on ["plantera_bulb"]` in the Underground Jungle), dig the room
  next to it, drink the potions, `collect {x, y, allow_boss_summon: true}`, then attack at once.
- **Stay in the Underground Jungle**: outside it she enrages (double damage); attack's progress says
  `PLANTERA ENRAGED` then. Mud doesn't count for the biome, jungle grass does: check `get_state` biome in the room.
- **Risk before the fight**: hardmode jungle spawns. In 1 of 3 end-to-end runs Moss Hornets' stingers killed the
  character (500 → 0 in ~3 s) before the bulb was broken. Clear the room (`attack target "all"`) and break the bulb
  right after drinking.
- attack: `{"target": "boss", "weapon": "Megashark", "ammo": "Crystal Bullet", "strategy": "kite",
  "keep_distance": 28, "heal_below": 0.6, "retreat_below": 0, "arena": {"x1": X1, "x2": X2}}`.

## The boss (Classic, 1.4.4)

Wiki ([Plantera](https://terraria.wiki.gg/wiki/Plantera), [Plantera's Bulb](https://terraria.wiki.gg/wiki/Plantera%27s_Bulb),
[strategies](https://terraria.wiki.gg/wiki/Guide:Plantera_strategies)) and the engine (`dev_npcs`, sampled once a second
during a fight):

| Part | Life | Defense | Contact | Notes |
|---|---|---|---|---|
| Plantera (262), phase 1 | 30000 | 36 | 50 | 5.4 x 5.4 tiles; moved at 0.04-0.15 tiles/tick (≤ 2.4 px/tick: slower than the player runs) |
| Plantera, phase 2 (below 50%) | | 10 | 70 | faster; no more seeds |
| Plantera's Hook (263) x3 | (invincible) | 24 | 60 | grab blocks (phase 2 also walls); a hook jumps to a new spot at ~0.37-0.57 tiles/tick |
| Plantera's Tentacle (264) x8, phase 2 | 1000 | 20 | 60 | on leashes around her body; don't regrow in Classic |
| Spore (265), phase 2 | 1 | 0 | 70 | drift at ~0.3 tiles/tick, pass through blocks |

- **Phase 1 projectiles**, only with a clear line to the player (they don't pass blocks in Classic): **Seed** (275,
  44 damage) flies at **0.94 tiles/tick (15 px/tick)** straight at the player; below 80% life also **Poison Seed**
  (276, 54, poisons) at the same speed and **Thorn Ball** (277, 62) at ~0.75 tiles/tick that bounces off blocks. The
  fire rate rises as her life drops (seeds every 1.35 s at full life, every 0.28 s at 50-59%).
- **Phase 2** (below 15000): defense falls to 10 (the kill goes ~2x faster), 8 tentacles snap at the player, Spores
  drift in. In the engine probes phase 2 took ~30-40% of the fight time.
- **Enrage** outside the Underground Jungle (not in the Jungle biome, or above the surface layer's bottom, or in the
  Underworld): double damage and defense (quadruple in phase 2), faster. The Jungle biome needs ~140 jungle tiles (Jungle
  Grass, jungle plants, Hive, Lihzahrd Brick) on screen: mud doesn't count. `attack`'s progress says
  `PLANTERA ENRAGED` while the player stands outside it.
- **Plantera's Bulb** (tile 238, 2x2, pink glow): grows on Jungle Grass below the surface once all three mechanical
  bosses are dead ("The jungle grows restless..."), one every ~half day, at least 150 tiles apart; one appears right
  after the third mechanical boss dies. Breaking it (any pickaxe; also explosives, lava) summons Plantera when a player
  is within 25 tiles (a rhombus), usually off screen. No summon item exists.
- **Leaves** only when every player is dead or far away (very long hallways, ~200 tiles, have made her despawn).
- **Drops** (Classic): Temple Key (Jungle Temple, Golem), one of Grenade Launcher (first kill) / Venus Magnum / Nettle
  Burst / Leaf Blower / Flower Pow / Wasp Gun / Seedler / Vulgar Display of Flower, Pygmy Staff 25%, Thorn Hook 10%,
  The Axe 2%, Seedling 5%, 5-15 Greater Healing Potions.

## What the mod does for her

- **The bulb** (`Valuables.PlanteraBulb`, Core, unit-tested): `find {category: "valuable"}` lists a visible bulb as
  "Plantera's Bulb (breaking it summons Plantera)" (top-left tile; it glows, so it is seen in a dark cave), and
  `explore_caves` can stop on it (`stop_on: ["plantera_bulb"]`). It is protected by type like the Bee Larva: `mine`,
  `mine_area`, `blast`, `explore` and walks never break it; `collect {x, y}` refuses ("pass allow_boss_summon ...");
  `collect {x, y, allow_boss_summon: true}` walks within reach and breaks it with the best pickaxe, and she comes
  (scenario 74: pass).
- **Targeting**: `attack target "boss"` = her body (the `boss` NPC). Her three **hooks** are invincible
  (`dontTakeDamage`, contact 60): they used to be left out of the boss fight's view entirely (only attackable NPCs
  were looked at); now every visible invincible NPC that hurts on contact is dodged like any hostile and never shot
  (generic: `TargetRules.IsUntouchableHazard`, as auto-defend already did for Tortured Souls). **Tentacles** and
  **Spores** are ordinary minions: dodged; shot first when about to reach the player with `kill_minions: true`.
- **Seeds, poison seeds, thorn balls** are hostile projectiles: `ProjectileThreats` hands the ones passing within ~3
  tiles in the next 36 ticks to `Evasion` (as for Queen Bee's stingers); with wings the dodges fly
  ([flight.md](../flight.md)).
- **Enrage warning** (`PlanteraRules.Enraged`, Core, unit-tested): while the player stands outside the Underground
  Jungle (not `ZoneJungle`, above the surface layer's bottom, or in the Underworld), attack's progress adds
  `PLANTERA ENRAGED: you are outside the Underground Jungle ...` (the player knows its own biome: fair).
- **Movement** is the generic boss plan: `strategy "kite"` runs back and forth along the arena keeping
  `keep_distance` (she is slower than the player in phase 1: ≤ 2.4 px/tick vs 6.75 with Lightning Boots), evasion
  overrides it for seeds and contact. She flies through blocks on her hooks: no wall stops her, so the arena only needs
  room, not walls.
- `get_boss_info {boss: "plantera"}` (`BossFacts.Plantera`, defeated flag `NPC.downedPlantBoss`).
- Dev: `dev_npcs` now reports `dontTakeDamage`; `dev_setup` places `PlanteraBulb` tiles (`place_tiles`) and summons
  her (`boss: "Plantera"`, `NPC.SpawnOnPlayer`, as the bulb does).

## Benchmarks

All runs: Hallowed Helmet + Plate Mail + Greaves, Angel Wings, Lightning Boots, 500 life, 20 Greater Healing Potions,
Ironskin (drunk) + Regeneration + Endurance + Archery, Megashark + Crystal Bullets unless noted, `heal_below 0.6`,
`retreat_below 0`, `arena` = the room's columns 2..158, natural jungle spawns on, up to 400 game s. The room is 160
wide in a mud box 200 tiles below the surface layer; "14" = the tunnel with one platform row 7 up; "22"/"30" = dug that
tall; "+ rows" = full-width platform rows (7 and 14, or 14 and 21 up); "np" = no platform rows. "kit" = + Ranger
Emblem, Cross Necklace, Philosopher's Stone; "arena buffs" = + Heart Lamp, Cozy Fire (Heart Lantern and Campfire) and
Wrath. Damage = life lost (healing not subtracted), hits = hits taken, "left %" = Plantera's life left (mean).

Round 1 (before the hooks were dodged: they were invisible to the boss fight's evasion):

| Variant | Runs | Kills | Deaths | Kill time s | Damage | Hits | Potions | Left % |
|---|---|---|---|---|---|---|---|---|
| 14, auto | 3 | 0 | 3 | - | 945 | 43 | 1.7 | 51 |
| 14, kite 20 | 3 | 0 | 3 | - | 905 | 37 | 1.3 | 55 |
| 14, kite 28 | 3 | 0 | 3 | - | 965 | 38 | 1.7 | 37 |
| 14, Chlorophyte Bullets, auto | 3 | 0 | 3 | - | 851 | 36 | 1.3 | 58 |
| 14, Hallowed Repeater + Holy Arrows, auto | 3 | 0 | 3 | - | 808 | 34 | 1.3 | 49 |
| 14, Hallowed Repeater + Chlorophyte Arrows, auto | 3 | 0 | 3 | - | 846 | 35 | 1.3 | 51 |
| 30 + rows, auto | 3 | 1 | 2 | 191 | 875 | 36 | 1.7 | 37 |
| 30 + rows, kite 28 | 3 | **3** | 0 | 187 | 700 | 27 | 1.3 | 0 |

Rounds 2-4 (hooks dodged):

| Variant | Runs | Kills | Deaths | Kill time s | Damage | Hits | Potions | Left % |
|---|---|---|---|---|---|---|---|---|
| 14, kite 28 | 3 | 1 | 2 | 176 | 827 | 34 | 1.3 | 35 |
| 22 + row, kite 28 | 3 | 3 | 0 | 165 | 743 | 28 | 1.7 | 0 |
| 30 + rows, kite 28 | 3 | 3 | 0 | 194 | 694 | 24 | 1.3 | 0 |
| 30 + rows, kite 36 | 3 | 3 | 0 | 192 | 561 | 21 | 1.3 | 0 |
| **22 np, kite 28** | 3 | **3** | 0 | 167 | 724 | 26 | 1.7 | 0 |
| **30 np, kite 28** | 3 | **3** | 0 | 160 | 422 | 15 | 1.0 | 0 |
| 30 np, auto | 3 | 2 | 1 | 235 | 740 | 27 | 1.7 | 15 |
| 30 np, kite 28, kill_minions | 3 | 3 | 0 | 190 | 393 | 13 | 1.0 | 0 |
| 30 np, Hallowed Repeater + Chlorophyte Arrows, kite 28 | 3 | 3 | 0 | 163 | 412 | 15 | 1.0 | 0 |
| 22 np, Hallowed Repeater + Chlorophyte Arrows, kite 28 | 3 | 3 | 0 | 167 | 653 | 24 | 2.0 | 0 |
| 22 np, kite 28, **400 life** | 3 | 2 | 1 | 172 | 650 | 23 | 1.3 | 18 |
| 30 np, kit, kite 28 | 3 | 3 | 0 | 122 | 379 | 12 | 0.7 | 0 |
| 14, kit + arena buffs, kite 28 | 3 | 3 | 0 | 129 | 454 | 18 | 1.0 | 0 |
| 22 np, kit + arena buffs, kite 28 | 3 | 3 | 0 | 121 | 375 | 13 | 0.3 | 0 |
| 30 + rows, kit + arena buffs, kite 28 | 3 | 3 | 0 | 122 | 270 | 10 | 0.0 | 0 |

**End to end** (`76-plantera-end-to-end.json`: 160x22 np, a Plantera's Bulb on the floor 6 tiles from the right end,
the player 14 tiles from it; drink Ironskin/Regeneration/Endurance/Archery with `use_item`, `collect allow_boss_summon`,
attack kite 28 as soon as she is in sight; time counts from the first potion):

| Variant | Runs | Kills | Deaths | Time s | Damage | Hits | Potions |
|---|---|---|---|---|---|---|---|
| no natural spawns | 3 | 3 | 0 | 205 | 695 | 23 | 2.0 |
| natural spawns | 3 | 1 | 1 | 210 | 894 | 29 | 1 |

(natural spawns: one run died to Moss Hornet stingers while walking to the bulb, before she was summoned; one stopped
because auto-defend held the potion step for 20 s against a Moss Hornet; the one fight won.)

Reading it:

- **Room height is the big lever.** Seeds fly straight at the player at 15 px/tick and only with a clear line; in a
  14-tall tunnel she sits level with the player most of the time, so every seed comes horizontally and running doesn't
  dodge it (the wings' climbs are cut by the ceiling). With 22-30 rows of air the flight dodges have room and she is
  more often above or below: seed hits fell from ~19 to 6-10 a fight.
- **Platform rows cost hits** here (24 vs 15 in the 30-tall room): the plan climbs onto them and the dodges have less
  room under a row. Leave the room open (mine_area's own ladder platforms are a few tiles each; not measured).
- **kite 28** beats auto (auto stands to shoot) and kite 20; keep 36 was no better. kill_minions doesn't matter much
  (phase 2 is short: she has defense 10 then).
- **Weapons**: Megashark + Crystal Bullets and the Hallowed Repeater + Chlorophyte Arrows are equal; Chlorophyte
  Bullets/Holy Arrows weren't better in the tunnel. The Ranger Emblem (+15%) and Wrath (+10%) cut the fight from ~165
  to ~120 s; the Cross Necklace (longer immunity after a hit) and Philosopher's Stone (potions every 45 s instead of 60)
  roughly halve the damage that counts.
- Fights are 2-4 minutes: one or two Greater Healing Potions, buffs last long enough (Endurance/Archery 4 min).

Digging the room (`75-plantera-arena-dig.json`, pass): `mine_area` slices of 9x22 (198 tiles) beside a lit pocket in
jungle mud, Pickaxe Axe: each slice mined completely (the mud behind the lit face comes into view as it is dug), **~31-39
game s per slice**, ~17 platforms per slice for its own climbing ladders. A 160x22 room is ~18 slices: ~10-12 minutes,
~300 Wood Platforms, ~3500 Mud Blocks into the inventory (one stack). Without platforms or blocks to climb on the first
slice failed ("can't reach (x, top row)").

## Plan for instance 0

Fair play throughout: the bulb, the jungle caves and the arena site are found with fair vision; nothing here says
where anything is in the real world.

1. **After all three mechanical bosses** (`get_boss_info {boss: "plantera"}`: the three `defeated` flags of the
   Destroyer, the Twins and Skeletron Prime true; the game says "The jungle grows restless..."). Bulbs grow from then on.
2. **Gear** (most of it the Twins' kit): Hallowed armour, Angel/Demon Wings + Lightning Boots, **500 life** (Life
   Fruit: Underground Jungle, after the first mechanical boss), Megashark + **1000+ Crystal Bullets** (a fight used
   ~450 of 2000; Megashark saves half) or a Hallowed Repeater + Chlorophyte/Holy Arrows, 15+ Greater Healing
   Potions, Ironskin + Regeneration + Endurance + Archery (Wrath too if there are Ebonkoi). If they dropped: Ranger
   Emblem, Cross Necklace, Philosopher's Stone (`equip`). A **Pickaxe Axe/Drax** or any pick for mud, ~300 Wood
   Platforms, ~50 torches; a Heart Lantern and a Campfire to `place` in the room.
3. **Find a bulb** in the Underground Jungle (below the surface layer: `get_state` layer underground/cavern and
   biome jungle):

```json
explore_caves {"stop_on": ["plantera_bulb"], "max_seconds": 120}
find {"category": "valuable", "name": "Plantera"}
```

4. **Dig the room** next to it: ~160 wide, 22 tall (30 is better if time allows), the bulb at or just past one end so
   `collect` can reach it from inside; floor flat; no platform rows. From a lit face, one slice per call (9 wide x 22
   tall = 198 tiles, the cap is 200), working along: `mine_area {"x1": X, "y1": FLOOR-22, "x2": X+8, "y2": FLOOR-1}`,
   `wait_for_task {"timeout_s": 120}`, then X += 9. Torches every ~8 tiles along the floor (mine_area lights its walk;
   `place {item: "Torch"}` for the rest), the Heart Lantern and Campfire near the middle. Don't go much past ~170 wide
   (long hallways of ~200 have made her despawn).
5. **Check the biome** standing in the middle: `get_state` → biome `jungle`, layer below the surface. If it isn't
   (too much grass dug away: mud doesn't count), move the room or leave more jungle grass around it; outside the
   Underground Jungle she enrages.
6. **Clear the room** (`attack {"target": "all", "radius": 40}`), then right away: `use_item` Ironskin, Regeneration,
   Endurance, Archery (and Wrath), stand ~15 tiles from the bulb inside the room, and:

```json
collect {"x": BX, "y": BY, "allow_boss_summon": true}
attack {"target": "boss", "weapon": "Megashark", "ammo": "Crystal Bullet", "strategy": "kite", "keep_distance": 28,
        "heal_below": 0.6, "retreat_below": 0, "arena": {"x1": X1, "x2": X2}}
wait_for_task {"timeout_s": 300}
```

   (`attack` takes her as soon as `get_state` lists her, on screen or not: she spawns off screen and comes through the
   mud within a few seconds; it stands ready and waits up to 20 s for her to come into view.) Wait again while it runs (2-4 minutes); progress shows her life, dodges and potions,
   and `PLANTERA ENRAGED` if the player has left the Underground Jungle.
7. After the kill: `pick_up_items` the drops (Temple Key, the weapon, Greater Healing Potions).
8. **If it goes wrong**: dying ends the fight (she despawns; the bulb is spent, the next grows in ~half a day
   elsewhere). Before a retry: a taller room, the kit accessories, the arena buffs.

## Gaps

- The jungle-biome count after digging was not measured in a real jungle (the test rooms have a jungle-grass floor
  and ceiling); check `get_state` biome in the room before breaking the bulb.
- Hardmode jungle spawns (Moss Hornets, Jungle Creepers) are a danger before the fight (one end-to-end death); a
  Calming Potion or a Peace Candle (fewer spawns) was not tried. While a boss is alive they hardly came.
- `get_entities` doesn't list Plantera's hooks (they are invincible); attack dodges them anyway.
- mine_area leaves its climbing ladders (short platform pieces) in the room; mining them out makes it build new ones.
  They were not measured in a fight.
- Expert/Master mode (seeds through blocks, regrowing tentacles) is not covered: the world is Classic.
