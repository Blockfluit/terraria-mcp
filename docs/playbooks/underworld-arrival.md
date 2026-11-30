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
  (Demon Sickles: stopped by blocks, a Demon doesn't fire while blocked), **Fire Imps** (teleport near you, Burning
  Spheres through blocks), **Voodoo Demons** (never kill one over lava: its doll summons the Wall of Flesh), Bone
  Serpents (through blocks). Details and what auto-defend does about each: "The Underworld's hostiles" below.
- Players either make a small shelter with a window and shoot what comes, or go down fast on a rope / platforms and
  fight on open ground with a ranged weapon. Obsidian Skin before touching lava; a Grappling Hook for knock-offs.

## The tools

| Step | Tool |
|---|---|
| Down through the roof, any depth, on a rope | `explore {direction: "down", distance: N}` (Rope in the inventory, 12+; 1 per row) |
| A sealed spot with a window (heal up; side windows in the open) | `shelter {mode: "box", window: "down" \| "left" \| "right"}` |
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
3. **Fight in the open** with auto-defend (or `attack {target: "all"}` once several are on screen); against the mixed
   crowd the Platinum Bow with Hellfire Arrows takes a quarter of the Musket's damage (Bone Serpents die 3x faster,
   "The Underworld's hostiles" below). Fire Imps are shot first; Voodoo Demons only over solid ground.
4. **Note** the shaft's x and the rope column (the result's `note`); `move_to` the shaft bottom later rides the rope up.

### If you must wait at the roof (e.g. low life, no rope)

`shelter {mode: "box", window: "down"}` at the shaft's bottom: blocks above your head and around you, then the floor
tile under your **left** column is mined out, up to 3 deep until it opens onto air (you stand on the right one).
Hellbats and bigger flyers can't come through a 1-tile gap, but the line of sight through it is a thin vertical cone:
in the engine it shot nothing in 5 minutes, and Burning Spheres still pass blocks (Demon Sickles don't). Use it to heal
up, then go down (step 1). A side window (`left` / `right`) in an open cell sees a wider cone (not measured yet). Leave: mine a wall/roof block, or explore down
(the rope goes down the open column).

### Hellstone, Meteorite and lava: the rules

Wiki facts ([Burning](https://terraria.wiki.gg/wiki/Burning), [Hellstone](https://terraria.wiki.gg/wiki/Hellstone),
[On Fire!](https://terraria.wiki.gg/wiki/On_Fire!), [Lava](https://terraria.wiki.gg/wiki/Lava),
[Obsidian Skin Potion](https://terraria.wiki.gg/wiki/Obsidian_Skin_Potion),
[Breath meter](https://terraria.wiki.gg/wiki/Breath_meter)):

- **Touching** Hellstone, Hellstone Brick or Meteorite (standing on it, pressing against it, bumping it from below)
  gives **Burning**: 30 life a second for as long as the contact lasts, and slowed movement. Immune: an **Obsidian
  Skull** (or an upgrade of it) or the **Obsidian Skin** buff (6 min). `get_state` → `fireImmunity.hotBlocks`.
- **Mining** Hellstone in the Underworld leaves **half a tile of lava** per tile. Lava: 80 damage a touch, then
  On Fire! (4 life a second for 7 s; water puts it out). Immune: the Obsidian Skin buff (`fireImmunity.lava`,
  `lavaImmune.secondsLeft`). Lava never takes breath, and nothing can be placed into lava.
- Which tiles burn (checked in the engine, 1.4.4): **Hellstone, Hellstone Brick, Ancient Hellstone Brick, Meteorite**
  (the game's own list; Obsidian Brick, Ash and the rest of a Ruined House don't). The Underworld's ruined towers are
  largely Hellstone Brick: never fight or stand on one without the immunity (a second real death, "reduced to
  charcoal" on a tower's top: Hellbat + Demon + Burning, 400 life in ~15 s). Walks, work stands and the fight's own
  steps (kite, dodge, retreat) keep off them.
- The real death this section comes from ("Burnt to a crisp", 400 life in ~25 s): `mine_vein` on a Hellstone pit worked
  from stands on and against the vein, in the lava it released, with Potion Sickness on and a Demon about.

What the tools do with that:

| You have | mine / mine_vein / mine_area on Hellstone | Walks (move_to, …) |
|---|---|---|
| nothing | only from a **cold** stand within reach, out of the released lava's way; other tiles are skipped as `hot` / `lava risk` (`result.hint` names the remedy); a vein with no such stand fails with the reason | never onto, against or low over hot blocks; bridged over on platforms when building is allowed, else refused with the remedy |
| Obsidian Skull | stands on the Hellstone are fine; the released lava still counts (`lava risk`) | hot blocks are plain rock |
| Obsidian Skin (≥ 45 s left, + 2 s per row of lava over the head) | from in the lava too: the walks wade along the bottom (measured: 47 of 48 tiles of a pit vein, 27 of 52 on a lake floor with 60 s left) | as above; lava itself is still never a walk's way |
| Obsidian Skin about to end | new work in lava is skipped as `lava immunity ending`; at **30 s left** (+ 2 s a row) a reflex takes you out of the lava (wading, jumping, digging a stair through the bank, or the hook) and stops the task with that reason | - |

Lava lakes with Obsidian Skin: a stand in or over lava is used only when dry ground lies within 20 tiles and 14 rows
of where the body would end up (its floor); tiles of a vein over a deep, steep lake are skipped as `lava risk`
("deep lava with no dry ground …": build a platform row over the lake with `build_platforms` and mine from it). If you
end up in lava anyway, the lava escape wades, jumps or **digs a stair** up the bank (digging works in lava, building
doesn't); after three tries with no way it says so once and waits 15 s between tries.

If you burn anyway (a knockback onto Hellstone, a jump that fell short): the **burn reflex** walks to the nearest safe
stand at once, whatever task runs (a reflex event of kind "burn escape", measured: off a Hellstone floor in ~0.6 s, 17-40 life lost
instead of 240 in 8 s); a task that goes back three times in 20 s is stopped. It gives up after three walks that found no
way (sticky event "BURNING … no safe stand"): then place blocks, drink Obsidian Skin, or leave. **In a fight** (attack,
or auto-defend with a target it can hit) it only steps off when a cold stand is within 4 tiles; otherwise the fight
keeps the controls (measured: taking them away for a platform hop under fire cost more hits than the fire) and you get
"BURNING in a fight …": end it fast or `move_to` off the hot blocks; it steps off by itself once the fight is over.

**Low life with no heal** (Potion Sickness, no potions): `attack`'s retreat walks to the safest stand within 14
tiles and fails with what to do next. Set your own way out before going down:
`set_reflexes {emergency_item: "Recall Potion", emergency_below: 0.12}` uses it by itself below 12 % life (once per
emergency, never while Horrified or with Queen Bee alive, and it cancels the task and plan). It is the last resort,
not the way out: the walk-out reflexes (burn escape, lava escape, the retreat) come first and cost nothing; the item is
only spent at the life threshold. Recall Potions are few: check `inInventory` in the reply.

### The Underworld's hostiles (what they do, what auto-defend does, what you choose)

Wiki facts ([Fire Imp](https://terraria.wiki.gg/wiki/Fire_Imp), [Burning Sphere](https://terraria.wiki.gg/wiki/Burning_Sphere),
[Demon](https://terraria.wiki.gg/wiki/Demon), [Demon Sickle](https://terraria.wiki.gg/wiki/Demon_Sickle),
[Hellbat](https://terraria.wiki.gg/wiki/Hellbat), [Bone Serpent](https://terraria.wiki.gg/wiki/Bone_Serpent)), checked
in the engine where it matters:

| Hostile | Life / defense | How it hurts | Notes |
|---|---|---|---|
| **Fire Imp** | 70 / 16 | 3 Burning Spheres a volley (2 s wind-up, then every 1.67 s), contact 30 | Teleports every ~11 s onto a solid tile with 3x4 free above, 5-20 tiles from you; **a hit stops its volley** until the next teleport. The Burning Sphere is an NPC, not a projectile: 16 px, a straight line at 5 px/tick, **through blocks**, 20-26 a hit, On Fire! 1 in 3; any weapon destroys one. |
| **Demon** / Voodoo Demon | 120 / 8 | Demon Sickles (42 base, 25-40 through 18 defense), contact 32 | Swoops at you and away (bat AI). A sickle is big (43 px), flies a straight line and speeds up ×1.06 a tick from 0.2 to ~12 px/tick; **it is stopped by blocks** and a Demon doesn't fire while blocked (a shelter works against Demons). Voodoo Demon: never kill it over lava (its doll summons the Wall of Flesh); over the bridge or ground it is shot. |
| **Hellbat** | 46 / 8 | contact 35 | Fast, erratic; a Musket ball nearly kills one (2 hits). |
| **Bone Serpent** | 300 (shared by 14-20 segments) / head 12, body 18 | contact 13-36 | Digs through blocks and flies. A weapon that hits several segments at once kills it fastest (wiki): Hellfire Arrows' blast. |

What auto-defend does about them (engine, `145-hellmobs-*`): Burning Spheres are dodged as shots (before, the dodge
read only projectiles and saw them only within 6 tiles); every shot is forecast as it really flies (a sickle's
speed-up, not mistaken for a fall), the dodge hop is timed for when the shot arrives and held to its full height; no
dodge hops within 5 tiles of a fatal drop (a hit mid-hop at a bridge's tip was a knock-off into the lava); Fire Imps
are shot first (a hit stops the volley); a dodge step from a standstill no longer starts with a hop.

Measured (real kit: 400 life, 18 defense, Hermes Boots, Cloud in a Bottle, Grappling Hook, Musket auto-defend; a
Lihzahrd arena at Underworld depth with stalactites, ash hills and an overhang; waves at 0/30/60 s, 90 s a run, imps
0/40/80 s, 130 s; 5 runs each; before = feat/v1 b436b38):

| Scene | Damage / hits a run, before → after | Hits by source (a run), before → after |
|---|---|---|
| 2-3 Fire Imps, standing on a 1-row bridge over lava | 35 / 1.6 → **4 / 0.2** | Burning Sphere 1.6 → 0.2 (1 of 24 near the body hit) |
| Fire Imps, building the bridge (`build_platforms`) | 31 / 1.4 → **14 / 0.6** | Burning Sphere 1.4 → 0.6 |
| Demons + a Voodoo Demon, open floor | 49 / 1.4 → 56 / 1.6 | Demon Sickle 1.4 → 1.6 (unchanged) |
| Demons + a Voodoo Demon, building the bridge | 175 / 5.4 → **18 / 0.6** | Demon Sickle 4.2 → 0.6 (hit / came near: 88 % → 20 %), Demon 1.0 → 0 |
| Hellbats, bridge | 60 / 2.2 → **0 / 0** | Hellbat 2.2 → 0 |
| Mixed (Imps, Demons, Hellbats, a Bone Serpent), open floor | 175 / 7.0 → 138 / 5.8 | Burning Sphere 2.4 → **0**, Hellbat 1.4 → 0.2, Bone Serpent 2.8 → 3.6, Demon 0 → 1.4 |
| Mixed, bridge | 141 / 5.8 → 113 / 4.0 | Burning Sphere 1.8 → 0, Bone Serpent 2.2 → 3.0, Demon 0.2 → 1.0 |
| Mixed, building the bridge | 211 / 8.4 → 167 / 5.6 | Bone Serpent 3.0 → 2.2, Burning Sphere 2.2 → 1.0, Demon Sickle 2.0 → 0.6, Hellbat 1.0 → 1.0 |
| Mixed, open floor, **Platinum Bow + Hellfire Arrow** (after) | **36 / 1.4** | Bone Serpent 0.8 (dead in 8.9 s instead of 23 s with the Musket) |

No deaths before or after; one knock-off into the lava in 25 bridge runs after (the grapple took the player back).
Voodoo Demon over a lava lake (scenario 63, an ash island 13 wide, 6 runs each): the Wall of Flesh came in 4 of 6 runs
on feat/v1 and in 1 of 6 after (blind fire no longer shoots toward a Voodoo Demon held over lava); in the hellmobs
scenes every Voodoo Demon over the bridge or the floor was shot (5 of 5 a scene) and none brought the wall. Still: over
lava, take it to solid ground or leave it.
A Fire Imp lives 5.6-8.6 s from first seen (before 8.3-13.2 s). Kills: all of each wave in every scene (~6 a minute).

So:
- **Against the mixed Underworld crowd, set auto-defend to the Platinum Bow with Hellfire Arrows** (fallback the
  Musket): a quarter of the damage the Musket takes, because the Bone Serpent (now most of what still hits) dies in a
  third of the time (measured on the mixed waves only). Keep 300+ Hellfire Arrows.
- What still hits is contact: the Bone Serpent and swooping Demons. Building a bridge tip-first over lava is where
  knock-offs happen: with Fire Imps or Demons about, clear them before extending the bridge, keep the Grappling Hook
  equipped, and don't stand at the tip to fight.
- A Demon behind a block can't hurt you; a Fire Imp behind one can (its spheres pass): kill Imps first, and a box with
  a window doesn't keep Burning Spheres out.

### Signs you are under attrition

A sticky recent event `attrition: N hits in a few minutes at (x,y) with nothing hit back (...)` means hits keep coming
through blocks or from out of sight while auto-defend can't answer. Don't keep placing/mining there: go down (step 1),
open a window, or leave.

## Why (measured in the engine, test instances, natural spawns off)

Scenario `100-underworld-waves-*` (300 life, 18 defense, Lesser Healing Potions, waves of a Hellbat + a Demon every
60 s, Fire Imps and a Voodoo Demon, 5 game minutes, 3 runs each):

| Where / doing what | Weapon | Deaths | Damage taken / 5 min | Hits | Kills (of ~14) | Potions |
|---|---|---|---|---|---|---|
| roof, idle | Musket / bow / Light's Bane | 0 / 0 / 0 | 126 / 113 / 137 | 5.7 / 5.3 / 6 | **0 / 0 / 0** | 0 |
| roof, place tasks | Musket | 0 | 124 | 5.7 | 0 | 0 |
| roof, mining beside the shaft | Musket | 0 | 65 | 3 | 1 | 0 |
| roof, shelter box + window down, idle | Musket | 0 | 134 | 6 | **0** (the cone through a 1-tile hole sees nothing) | 0 |
| **through the roof on the rope (explore down), then the cavern floor** | Musket | **0** | 392-587 | 12-20 | **14** | 0-1 |
| open floor, idle | Musket / bow / Light's Bane | 0 / 0 / **3 of 3** | 304 / 540 / 530 | 9 / 18.7 / 16.3 | 14.3 / 14.7 / 6 | 0 / 0.3 / 1.3 |
| open floor, mining | Musket / bow / Light's Bane | 0 / 0 / **3 of 3** | 332 / 657 / 434 | 10.7 / 23.7 / 14.3 | 14.7 / 14.7 / 6.7 | 0 / 1.3 / 1 |
| open floor, place tasks | Musket / bow | 0 / 0 | 339 / 612 | 10.7 / 21.7 | 14 / 14.3 | 0.3 / 1 |
| open floor, 5 enemies a minute (harsh), idle | Musket / bow / Light's Bane | 1 / **3** / **3** of 3 | ~780 | ~28 | 21 / 2 / 7 | 2.7 |

- **Roof** = standing at the bottom of a roped shaft whose floor is the cavern's roof (where the real player died
  three times during place/mine tasks): nothing can be shot (no line of sight from inside the rock), Burning Spheres
  come through the roof, **0 kills with any weapon**, ~25 damage a minute that never ends (the enemies stay). Over
  15-30 minutes that is the real deaths. Auto-defend was not blocked by the tasks: it had nothing it could hit.
- **Down on the rope, then the open floor**: more damage in the 5 minutes, but every enemy dies and it stops; the
  Musket (one shot kills a Hellbat) is the defence weapon here: the bow with Wooden Arrows takes twice the hits, Light's
  Bane can't reach Demons and died in every run. Demon Sickles are most of the damage: kill Demons first.
- A window down at the roof didn't help (0 kills): the line of sight through a 1-tile hole is a thin vertical cone.
  Use it only to heal up out of the Hellbats' reach.
