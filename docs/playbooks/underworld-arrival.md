# Playbook: underworld-arrival (from the shaft's end into the Underworld)

What to do when your shaft (dig_shaft, dig_column, explore down) reaches the Underworld: the last ~20 rows above the
cavern, its roof, and the first minutes down there. `get_playbook {name: "underworld-arrival"}` returns this file.
Do it in one go: **standing still at the roof is what kills** (see "Why").

## How real players do it

Sources: terraria.wiki.gg [The Underworld](https://terraria.wiki.gg/wiki/The_Underworld),
[Guide:Practical tips](https://terraria.wiki.gg/wiki/Guide:Practical_tips) (Hellevator),
[Hellbat](https://terraria.wiki.gg/wiki/Hellbat), [Demon](https://terraria.wiki.gg/wiki/Demon),
[Fire Imp](https://terraria.wiki.gg/wiki/Fire_Imp).

- Stop the shaft ~15-20 rows above the Underworld (dig_shaft's default `to_y`), not in its roof.
- The Underworld's top layer is a big open cavern lit by lava: the last rows of the shaft break into its roof, and
  the floor is 25-100 rows below, often with lava pools or a lava sea. Never just fall in.
- Flyers come at once: **Hellbats** (fast, erratic, contact only, can't pass blocks or a 1-tile gap), **Demons**
  (Demon Sickles fly through blocks), **Fire Imps** (teleport near you, Burning Spheres through blocks),
  **Voodoo Demons** (never kill one over lava: its doll summons the Wall of Flesh), Bone Serpents (through blocks).
- Players either make a small shelter with a window and shoot what comes, or go down fast on a rope / platforms and
  fight on open ground with a ranged weapon. Obsidian Skin before touching lava; a Grappling Hook for knock-offs.

## The tools

| Step | Tool |
|---|---|
| Down through the roof, any depth, on a rope | `explore {direction: "down", distance: N}` (Rope in the inventory, 12+; 1 per row) |
| A window to shoot through from the shaft's end | `shelter {mode: "box", window: "down"}` |
| Fighting while you do it | `set_reflexes {auto_defend: true, weapon: "Musket", ammo: "Musket Ball", quick_heal_threshold: 0.5}` |
| On the lava | the rope stops 3 rows above it; with 2+ platforms it stands on two, then `build_platforms` / `explore left/right` |

## Procedure

0. **Before the roof** (dig_shaft stops 20 rows above it by default): `use_item` Ironskin (and Obsidian Skin if you
   have it), check `get_inventory`: 50+ Rope, 20+ platforms, 50+ blocks, potions, 300+ bullets/arrows. Set the
   auto-defend weapon to a **ranged** one (Musket or bow; a sword can't reach Demons). Not at night in a weak spot.
1. **Go through the roof in one call**: `explore {direction: "down", distance: 60}` from the shaft's end. At the roof
   it hangs a rope from the shaft floor (held by the shaft wall), grabs it, digs the floor out, and climbs down placing
   one rope tile at a time (only into cells it sees or touches); it stops at the first floor, or 3 rows above lava or
   water (with 2+ platforms it places two under you and steps onto them). This also works when the roof is a
   thin floor over a deep cavern whose bottom is lava or out of sight: before, explore saw "lava below" there and
   climbed back up the shaft, or failed with "drop 25" (dig_shaft too). Auto-defend shoots while you hang on the rope
   and never dodges off it.
2. **Read the result.** `rope descent ... stopped at (x,y): lava ...` = you stand on 2 platforms over lava: look at
   `get_map`, then `explore left/right` or `build_platforms` toward the nearest dry ground (never fight on the
   platforms: knockback into lava). `succeeded` = on the cavern floor: step away from lava edges onto wide ground.
3. **Fight in the open** with auto-defend (or `attack {target: "all"}` once several are on screen). Kill Demons first
   (their sickles are most of the damage); Voodoo Demons only over solid ground.
4. **Note** the shaft's x and the rope column (the result's `note`); `move_to` the shaft bottom later rides the rope up.

### If you must wait at the roof (e.g. low life, no rope)

`shelter {mode: "box", window: "down"}` at the shaft's bottom: blocks above your head and around you, then the floor
tile under your **left** column is mined out (you stand on the right one). Hellbats and bigger flyers can't come
through a 1-tile gap; your bullets can go out, so auto-defend shoots whatever crosses the window. Demon Sickles and
Burning Spheres still pass blocks: heal up, then go down (step 1). Leave: mine a wall/roof block, or explore down
(the rope goes down the open column).

### Signs you are under attrition

A sticky recent event `attrition: N hits in a few minutes at (x,y) with nothing hit back (...)` means hits keep coming
through blocks or from out of sight while auto-defend can't answer. Don't keep placing/mining there: go down (step 1),
open a window, or leave.

## Why (measured in the engine, test instances, natural spawns off)

Scenario `100-underworld-waves-*` (300 life, 18 defense, Lesser Healing Potions, waves of a Hellbat + a Demon every
60 s, Fire Imps and a Voodoo Demon, 5 game minutes, 3 runs each):

RESULTS_TABLE

- **Roof** = standing at the bottom of a roped shaft whose floor is the cavern's roof (where the real player died
  three times during place/mine tasks): nothing can be shot (no line of sight), Burning Spheres come through the roof,
  0 kills with any weapon. Over 15-30 minutes that is death.
- **Open** = on the cavern floor: the Musket kills nearly everything; Demon Sickles are most of the damage.
