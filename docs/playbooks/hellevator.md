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
  blocks along the shaft side (a caisson: blocks placed into the water from above, then the inside bailed with
  buckets), or drained by a channel into a cave below. Gills potions help.
- **Lava**: keep at least a 1-tile wall of rock between you and lava; lava next to the shaft is removed with a bucket or
  turned into obsidian with water (a Water Bucket poured onto it); Obsidian Skin for emergencies.
- **Sand / silt** only falls straight down: in a shaft dug top-down it is just mined on the way.

## The tools

| Tool | What it does |
|---|---|
| `dig_column {x, width, to_y, from_y?, liquid?, drops?, rope_bottom?, torches_every?, lava_margin?, max_drain_tiles?}` | Mines a strictly straight column x..x+width-1 (never sidesteps), descending inside it. With `liquid: "caisson"` it walls water out itself and with `drops: "rope"` it ropes across deep caves; otherwise (and for lava, protected tiles, missing gear) it **stops before anything that needs a decision** with `result.stopped {kind, x, y, detail, liquidTiles?, estimate?, floorY?, next}`. Call it again with the same x/width/to_y to resume. |
| `clear_column {x, width, from_y, to_y, keep_rope_bottom?}` | An old shaft made fallable again: removes the platforms, blocks and reachable rope pieces left inside it. |
| `drain {x, y, method?: auto\|channel\|bucket, column_x?, column_width?, max_tiles?, dump_x?, dump_y?}` | Removes a liquid body for good: **channel** (gravity, into a seen cave below it, away from the column) or **bucket** (Empty Buckets scoop it through rock; the way for **lava**). |
| `place` / `use_item` | A block, a rope, a torch by hand; Recall Potion / Magic Mirror back home. |
| `move_to` | From beside the column's mouth, or from a side tunnel that meets it, to its bottom: steps in, falls the whole column and grabs the bottom rope (no fall damage; ropes higher up are fallen past). It never builds platforms or blocks inside a known column. |

## The rule: ONE column

Never start a second shaft because of water, lava or a cave. Everything in the way is handled **in** the column:

| In the way | What happens | Needs |
|---|---|---|
| A film (1-2 cells of water) | Ignored: it falls down the column and joins the puddle at your feet. | nothing |
| Water in or beside the column, any size, also open-edged lakes | **Caisson** (`liquid: "caisson"`): from the stand above, a block goes into every wet cell of the next rows — the two side cells and the column's own cells — before any of them is opened. A block placed into water keeps the water inside it, so nothing ever flows. The column's blocks are scooped dry *through the block* with a bucket and mined again; the side blocks stay as the shaft wall (2 per row, plus one row of freeboard above the lake). The scooped water is evaporated at your feet (a bucket poured into a cell that is less than 4/5 full sets it full and loses what was there: ~4 bucket uses delete a tile). Costs ~4 game s per row of lake depth, whatever its width. | blocks (the dug stone does), **2 Empty Buckets** when the water crosses the column (none for a lake only beside it) |
| A small closed pocket within reach below you (up to `max_drain_tiles`, default 40) | Scooped away with the buckets instead of walled. | 2 Empty Buckets |
| A stalactite, pot or rubble in a wet cell | Broken first, then the block. | - |
| A dark lake (torches don't burn in water) | Blocks also go into the cells it cannot see; into rock the game refuses them at once. | - |
| A cave deeper than a safe fall | `drops: "rope"`: a rope hung in the column from the floor you stand on (no wall needed), climbed down; the column goes on below the cave. | rope for the cave's height |
| A cave with a lake on its floor | The rope stops above the water on two platforms; the caisson goes on from there; the platforms are mined again. | rope, **2 platforms** |
| Lava touching the column | **Stops** (`kind: "lava"`): blocks can't be placed into lava. `drain {x, y, method: "bucket"}` scoops it through the rock from above (one Empty Bucket per tile; keep the Lava Buckets or pour them far away), or a Water Bucket onto it (obsidian). | Empty Buckets |
| Lava 2 columns away behind rock | **Stops** once: call again with `lava_margin: 1`. | - |
| Sand / silt | Mined on the way (it only falls straight down). | - |

Never bulk-mine ahead of the column (`mine_area`, `mine` below your feet): unseen rock can hold a lake that then pours
in. `dig_column` looks ahead itself, a few rows at a time (torches; where none can be placed it feels for the floor
with a block).

## Procedure

0. **Prepare**: a pickaxe, ~99 torches, ~50 blocks (dirt/stone), 100-200 rope, **2+ Empty Buckets** (3 Iron/Lead Bars
   each at an Anvil; 6 if you expect lava), **2+ platforms**, Recall Potions or a Magic Mirror, healing potions. Note `x`.
1. **Pick x** on the surface, away from the Jungle, NPC houses and the spawn point, on flat ground. width 2 (3 if you
   want an evil-spread barrier).
2. `dig_column {x, width: 2, to_y: <Underworld top - 20>, liquid: "caisson", drops: "rope", rope_bottom: 12,
   torches_every: 25}` in ONE call; it runs until done or a stop. Then `wait_for_task` (long timeouts) and read `result`.
3. On `result.stopped`, do what `next` says, by `kind`:
   - **liquid**: only when something is missing or went wrong. `next` names it: no/one bucket (get 2 Empty Buckets),
     no blocks, no platforms for the stand over a cave lake, "still flows in" (look with get_map where; place a block
     there by hand). Without `liquid: "caisson"` the stop carries the numbers (`liquidTiles`, `liquidOpenEdge`,
     `estimate {rows, caissonBlocks, caissonSeconds, emptyBuckets, blocks}`): answer with `liquid: "caisson"`; use
     `drain ... column_x column_width` (channel) only when a cave below the water is in view and you want it gone.
   - **lava**: touching the column or in it: `drain {x, y, method: "bucket"}` from where you stand (above it, rock
     between), then resume; 2 columns away: resume with `lava_margin: 1`. Never stand next to lava.
   - **drop**: without `drops: "rope"`: pass it. With it: `next` says what the rope lacks (rope count for the known
     depth, a free cell, platforms over water).
   - **dark**: carry torches. **protected / too_hard / hazard**: only these mean another x (or a better pickaxe).
   - **inventory_full**: trash/deposit stone, then resume.
   Then call `dig_column` again with the same arguments.
4. At `to_y`: the last `rope_bottom` rows hold a rope. `result.leftInColumn` must be 0. Write down x, top and bottom.
   You may carry 1-2 Water Buckets now (the puddle): pour them out anywhere outside the column, or keep them for lava.
5. **Return**: `use_item {item: "Recall Potion"}` (or Magic Mirror). **Next trips**: stand beside the mouth (or in a
   side tunnel that meets the column) and `move_to {x, y: bottom}`: it falls the column and grabs the rope. Don't place
   platforms or blocks in the column afterwards: they stop the fall.

## An old shaft (platforms, plugs, several ropes in it)

`clear_column {x, width, from_y: <its top>, to_y: <its floor>}` goes down it and removes what stops a fall. A shaft
that is not straight (segments joined by tunnels) stays that way: dig a new straight column beside it with the
procedure above (the old segments it crosses are just caves to it).
Until it is cleared, `move_to` drops through a stack of platforms with Down held across them (while the whole drop is a
safe fall). Vanilla still lands on every platform for a tick even with Down held (measured), so a platform in every row
costs ~10 ticks a row: an old shaft with a rope beside the stack is ridden instead when it is quicker.

## Checks while digging

- The column's straightness: `result.bodyMinX..bodyMaxX` must stay inside x..x+width-1.
- `result.leftInColumn` must be 0; `result.wallBlocks` are the caisson's side blocks (never mine them: they hold lakes).
- `result.maxFallRows` > 20 with no rope or water below means the cave rule failed: report it.
- Hostiles falling in: the column gets a lid of two blocks over your head (a reflex); the next call digs through it.

## Measured (engine, `scripts/engine-test/flows/hellevator.mjs`, 3 runs each)

**Hard column** (`flows/hellevator-hard.json`, modelled on a real attempt that ended in seven shaft segments): 640 rows;
lakes of 192 and 406 tiles beside the column (the second running off out of sight), lakes of 230, 120 and 95 tiles
across it, a dark 51-row cave over a 1170-tile lake, caves of 13 and 36 rows, 6 films (one under a stalactite),
stalactites in a lake's top row, sand and silt, lava touching the column (4 tiles) and lava 2 columns away twice.
Kit: Nightmare Pickaxe, 99 torches, 200 rope, 60 stone, 6 Empty Buckets, 10 platforms.

| | this playbook: `dig_column {liquid: "caisson", drops: "rope", rope_bottom: 12, torches_every: 25}` |
|---|---|
| shaft segments / columns the body used outside x..x+1 | 1 / none (the lava drain is done from inside the column too) |
| calls (LLM decisions) | 4: dig_column, `drain method:bucket` (lava touching), dig_column, dig_column `lava_margin:1` |
| digging time | 657-662 game s for 640 rows (dry rock alone: ~1 row/s) |
| left inside the column | 0 tiles (dev scan of the finished column); 0-2 cells of thin water |
| damage | 0 |
| used | 139-141 rope (three cave crossings + 13 at the bottom), 20-21 torches, 4 buckets filled with lava, 0-2 with water, 0 platforms (the stand over the cave lake is mined again); +810 stone gained |
| later trip from beside the mouth (`move_to`) | 19.4-22.0 s, 0 damage, one fall onto the bottom rope |
| later trip from a side tunnel meeting the column 20 rows down | 19.9-22.2 s, 0 damage (walks to the column's edge, then the same fall) |

Single pieces (scenarios `86-dig-column-*`): a 341-tile lake across the column, 10 rows deep: 52 rows in 89 game s
(22 wall blocks stay, 22 tiles scooped with 82 bucket uses); a 30-row cave with a 10-row lake on its floor: 80 s.
`clear_column` on a 300-row shaft with 31 platforms, blocks and a rope piece left in it: 61 s, nothing left.

**Easy column** (`flows/hellevator-column.json`, the earlier version of this playbook: stops + drain / wall_liquid):
500-row column with a 13-row cave, a 6-tile and a 55-tile water pocket in the column (a lit cave below-left), a lake
beside it, a 41-row cave across it, lava 2 columns away and lava touching it, sand:

| | stops + drain (11 calls) | old dig_shaft (rope all the way) |
|---|---|---|
| columns the body used outside x..x+1 while digging | none | 40 (sidesteps to x+41; 2 rope segments) |
| digging time | ~505 game s, of it ~45 s draining (the 55-tile pocket: channel, 42 s) | ~623 game s |
| rope / torches | 60 rope / 22 torches | 358 rope / 36 torches |
| damage | 0 | 0 |
| later trip down (move_to from beside the mouth) | 15.8-17.1 s, 0 damage, one fall onto the bottom rope | rides the rope (~37 rows/s) |
