# Playbook: hellevator (a straight shaft to the Underworld)

How players build one, and how you build one with the tools. `get_playbook {name: "hellevator"}` returns this file;
the MCP prompt `playbook-hellevator` does the same.

## How real players do it

Sources: terraria.wiki.gg [Guide:Practical tips](https://terraria.wiki.gg/wiki/Guide:Practical_tips) (Hellevator),
[The Underworld](https://terraria.wiki.gg/wiki/The_Underworld), Steam community threads on hellevators.

- **One straight shaft**, 2-3 tiles wide (3 wide also stops Corruption/Crimson/Hallow spreading across it), from the
  surface down to just above the Underworld. Never next to the Jungle (the Lihzahrd Temple can't be mined before
  Plantera) and away from your NPC houses' spawn area.
- **You fall down it.** Climbing a 1000-row rope both ways is slow; players fall and come back with a **Magic Mirror /
  Recall Potion** (faster than a mirror, consumable).
- **Landing**: fall damage is cancelled by landing in liquid (a few tiles of water in a pool just above the
  Underworld, where it doesn't evaporate; honey too), by **grabbing a rope** (a short segment at the bottom is enough),
  cobwebs, a hook, a Cloud in a Bottle jump, Featherfall, or a Lucky Horseshoe / wings.
- **Caves** are crossed by continuing straight: the shaft just passes through the cave's air. A cave deeper than a safe
  fall (~20 rows) needs something to break the fall the first time down (a rope down the column), afterwards the whole
  shaft is one fall to the bottom rope.
- **Water** met on the way is drained or kept out: small pockets just drain down, big ones are walled off with a row of
  blocks along the shaft side, or drained by a channel into a cave below. Gills potions help.
- **Lava**: keep at least a 1-tile wall of rock between you and lava; lava next to the shaft is removed with a bucket or
  turned into obsidian with water (a Water Bucket poured onto it); Obsidian Skin for emergencies.
- **Sand / silt** only falls straight down: in a shaft dug top-down it is just mined on the way.

## The tools

| Tool | What it does |
|---|---|
| `dig_column {x, width, to_y, from_y?, torches_every?, wall_liquid?, drops?, rope_bottom?, lava_margin?}` | Mines a strictly straight column x..x+width-1 (never sidesteps), descending inside it, and **stops before anything that needs a decision** with `result.stopped {kind, x, y, detail, liquidTiles?, floorY?, next}`. Call it again with the same x/width/to_y to resume. |
| `drain {x, y, method?: auto\|channel\|bucket, column_x?, column_width?, max_tiles?, dump_x?, dump_y?}` | Removes the liquid body holding (x,y): **channel** (gravity: a 1-wide channel from the body's low end into a seen open space below that holds it, away from the column) or **bucket** (Empty Buckets scoop it through rock; filled buckets stack and are carried or poured at dump). auto: lava → bucket, under 10 tiles → bucket, else channel. |
| `place` | Blocks to wall off a side, a rope, a torch by hand. |
| `use_item {item: "Recall Potion"}` / Magic Mirror | Back home from the bottom. |
| `move_to` | From beside the column's mouth (up to 3 columns aside, or on its edge) to its bottom: steps in, falls the whole column and grabs the bottom rope (no fall damage; ropes higher up, e.g. a cave crossing, are fallen past). Needs the column known (you dug it: it is on your map) and a rope of 3+ rows whose bottom is within a safe fall of the floor (or water at the bottom). |

## Procedure

0. **Prepare**: a pickaxe, ~99 torches, ~50 blocks (dirt/stone), ~20 rope, 5-10 Empty Buckets (2 Iron/Lead Bars each),
   Recall Potions or a Magic Mirror, healing potions. Note `x` in your notes.
1. **Pick x** on the surface, away from the Jungle, NPC houses and the spawn point, on flat ground. width 2 (3 if you
   want an evil-spread barrier).
2. `dig_column {x, width: 2, to_y: <Underworld top - 20>, rope_bottom: 12, torches_every: 25}` in one call; it runs
   until done or a stop. Then `wait_for_task` (long timeouts) and read `result`.
3. On `result.stopped`, decide by `kind`:
   - **liquid** (water/honey):
     - `liquidTiles` small (< ~10): `drain {x, y, method: "bucket"}` (or just `auto`).
     - big, and **outside the column** (a lake beside it): wall it: `dig_column ... wall_liquid: true` (blocks go into
       the side cells; the column stays dry), or `drain {x, y, column_x, column_width}` if a cave is in view below.
     - big and **in the column**: `drain {x, y, column_x: x, column_width: width}` (channel); if it says "no drain
       channel" (no seen space below), use buckets in a few rounds (pour them out with dump_x/dump_y somewhere dry far
       from the shaft, or keep them), or choose another x.
     - `liquidOpenEdge: true` = it runs on into unseen tiles (a lake): wall it, don't drain it.
   - **lava**: never stand next to it. `drain {x, y, method: "bucket"}` scoops it through the rock (keep the lava
     buckets or pour them into a pit far away); or pour a Water Bucket onto it (obsidian). Lava 2 columns away behind
     a 1-tile rock wall is fine: call again with `lava_margin: 1`.
   - **drop** (a cave deeper than a safe fall, floor at `floorY`): `dig_column ... drops: "rope"` hangs a rope down
     the column's left column and climbs down to the floor; the column then goes on straight below the cave. (One
     rope per cave crossing: the later fall is caught by the bottom rope.)
   - **dark**: get torches. **protected / too_hard / hazard**: choose another x (or a better pickaxe).
   - **inventory_full**: trash/deposit stone, then resume.
   Then call `dig_column` again with the same arguments.
4. At `to_y`: the last `rope_bottom` rows hold a rope (in column x). Write down x, top and bottom.
5. **Return**: `use_item {item: "Recall Potion"}` (or Magic Mirror). **Next trips**: stand beside the mouth and
   `move_to {x, y: bottom}`: it falls the column and grabs the rope (300 rows in ~10 s, no fall damage). Don't place
   platforms or blocks in the column afterwards: they stop the fall.

## Checks while digging

- The column's straightness: `result.bodyMinX..bodyMaxX` must stay inside x..x+width-1.
- `result.maxFallRows` > 20 with no rope or water below means the cave rule failed: report it.
- Hostiles falling in: the column gets a lid of two blocks over your head (a reflex); that lid is mined on the next
  trip down only by `move_to` (it digs), so prefer resuming right away.

## Measured (engine, `scripts/engine-test/flows/hellevator.mjs`, 3 runs each)

500-row column with a 13-row cave, a 6-tile and a 55-tile water pocket in the column (a lit cave below-left), a lake
beside it, a 41-row cave across it, lava 2 columns away and lava touching it, sand:

| | this playbook (dig_column + drain …) | old dig_shaft (rope all the way) |
|---|---|---|
| columns the body used outside x..x+1 while digging | none | 40 (sidesteps to x+41; 2 rope segments) |
| calls (LLM decisions) | 11 (6 stops: bucket drain, channel drain, wall_liquid, drops rope, lava_margin 1, bucket lava) | 1 |
| digging time | ~505 game s, of it ~45 s draining (the 55-tile pocket: channel, 42 s) | ~623 game s |
| rope / torches | 60 rope (46 for the cave crossing, 14 at the bottom) / 22 torches | 358 rope / 36 torches |
| damage | 0 | 0 |
| later trip down (move_to from beside the mouth) | 15.8-17.1 s, 0 damage, one fall onto the bottom rope | rides the rope (~37 rows/s) |
