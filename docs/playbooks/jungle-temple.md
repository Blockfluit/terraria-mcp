# Playbook: jungle-temple (from the Temple Key to Golem's altar)

How to get from "Plantera is dead, the Temple Key is in the bag" to standing in the altar room with a Lihzahrd Power
Cell. `get_playbook {name: "jungle-temple"}` returns this file. The fight itself, and whether the kit is ready for it,
is in [docs/bosses/golem.md](../bosses/golem.md). Play fair: everything below is found with what the player sees.

## What the temple is (1.4.4)

Sources: terraria.wiki.gg [Jungle Temple](https://terraria.wiki.gg/wiki/Jungle_Temple),
[Lihzahrd Chest](https://terraria.wiki.gg/wiki/Lihzahrd_Chest),
[Lihzahrd Power Cell](https://terraria.wiki.gg/wiki/Lihzahrd_Power_Cell), and the decompiled 1.4.4 code
(`WorldGen.makeTemple`, `Chest.IsLocked`, `NPC.SpawnOnPlayer`, Golem's AI).

- **Where:** in the Underground Jungle (below the jungle's surface, usually well into the cavern layer), a big closed
  block of **Lihzahrd Brick** (orange-brown) with Lihzahrd Brick Wall behind every room and corridor. In rare worlds it
  sticks out of the jungle into the next biome.
- **The only way in is the door.** Lihzahrd Brick needs pick power 210 (the Picksaw, Golem's own drop; the Pickaxe
  Axe has 200) and explosives don't hurt it. The **locked Lihzahrd Door** sits at one of the two **top corners**.
- **Inside:** 10-15 rooms in a small world (15-24 medium, 20-32 large) joined by winding corridors, dark. The rooms go down in a zigzag and the
  **last one, the altar room, is at the bottom**.
- **Traps:** Lihzahrd Pressure Plates (only a player sets them off) wired to Dart, Super Dart, Flame, Spiky Ball and
  Spear Traps, and Wooden Spikes (they hurt on touch). The wires can't be seen or cut before Golem.
- **Enemies:** Lihzahrds, Flying Snakes (and in 1.4.4 a rare Lizard King). Each Lihzahrd and Flying Snake drops a
  power cell 1 time in 50.
- **Lihzahrd Chests open without a key** (style 16 is never locked: `Chest.IsLocked`; engine
  `211-temple-lihzahrd-chest-no-key.json`). **Each holds one Lihzahrd Power Cell** (100%), plus a Lihzahrd Furnace
  and Solar Tablet Fragments. The Temple Key is only for the door.
- **The altar room** (generator: a 88-104 x 60-67 tile block hollowed with a ragged 3-7 tile rim) is about **74-98
  wide and 46-61 tall** inside. The Lihzahrd Altar sits **on its floor, within ~10 tiles of the middle**. Wooden
  Spike clumps may stand in rooms, never right by the altar.
- **Golem spawns over the altar**, a third of the way down from the first solid tile above it (platforms don't count).
- **Enrage:** Golem and its fists get twice as aggressive while the player's centre has **no Lihzahrd Brick Wall
  behind it and isn't in the Jungle**, or is above the surface. Inside the altar room you are always fine.

## The tools

| Step | Tool |
|---|---|
| Look for brick in the Underground Jungle | `explore_caves` / `explore` there; `get_map` (Lihzahrd Brick shows as its own tile); `inspect {x, y}` on a brick |
| Open the door (uses the Temple Key) | `door {x, y, action: "open"}` on the Lihzahrd Door (refused without the key or before Plantera) |
| See plates and traps in the dark | `use_item {item: "Dangersense Potion"}` (4 min) |
| Walk the corridors | `explore {direction, distance}` (lights with torches) or `move_to` to a visible spot; walks never step on a plate, never touch spikes, never dig Lihzahrd Brick |
| Temple enemies | `set_reflexes {auto_defend: true}` or `attack` |
| Chests | `loot_chest {x, y}` (no key needed); `pick_up_items` for dropped cells |
| Find the altar | `find {category: "valuable"}` / `inspect`; `get_map` to see the room |
| Summon | stand by the altar, `collect {x, y, allow_boss_summon: true}` (uses one cell) |

## Procedure

0. **Before you go** (in town): the fight kit from [golem.md](../bosses/golem.md) (read its verdict first: with the
   2026-12 kit the fight is lost), 2 Dangersense Potions, 150+ torches, 300 Wood Platforms, 20+ Healing Potions for the
   corridors, Regeneration + Ironskin for the walk in.
1. **Find the temple.** `explore_caves` through the Underground Jungle, deeper than the jungle's surface. Look at
   `get_map` for Lihzahrd Brick; once a brick face shows, follow its outline upward to a **top corner**: the door is
   in the brick there (`inspect` the door tile: "Lihzahrd Door", locked). Note the door's x,y in the journal.
2. **Open it:** `door {"x": DX, "y": DY, "action": "open"}` (the key is used up; the door stays unlocked).
3. **Walk in.** Drink Dangersense, auto-defend on, then `explore {direction: "down" | "left" | "right", distance: 40}`
   step by step, following the corridors downward. Read the result's events: darts or flames mean a plate was hit
   (shouldn't happen) or a trap fires along a corridor you stand in: move on. `loot_chest` every Lihzahrd Chest you
   see (one cell each; one cell is enough, two let you retry).
4. **The altar room:** the big room at the bottom with the altar near the middle of its floor. Clear it of Lihzahrds
   and Flying Snakes, then `get_map` it: note its floor row, its width (x1..x2) and its height above the altar.
5. **Prepare the arena** as golem.md says, then summon with `collect {x, y, allow_boss_summon: true}`.

## Measured in the engine

- Corridor with plates wired to dart traps and a spike pit (`78-temple-*`, 2026-12-02 on feat/v1): `move_to` lit,
  `explore` dark, `explore` with Dangersense all pass without a hit; the control (holding "right") gets darted; the
  locked door opens with the key and the key is used up.
- A Lihzahrd Chest opens with no key in the bag (`211-temple-lihzahrd-chest-no-key.json`).
- Not tested: finding a real temple (only fair play can do that), Flame / Spear / Spiky Ball traps (same wiring,
  other projectiles), a whole temple's spawns over a long walk.
