# The Destroyer: the plan for the real fight

Prepared in test instance 2 (a throwaway copy of the real world, drawing off, max time scale, `dev_setup hardmode`)
so the real playthrough (instance 0) can take it as the first mechanical boss. Everything below was measured against
the real engine with early-hardmode ranged loadouts; the scenario files are
`scripts/engine-test/scenarios/6[0-4]-destroyer-*.json`, `68-destroyer-god-probe-alternatives.json` and
`69-destroyer-no-stormbow.json`. The arenas are built from scratch in the sky; nothing of the
copy's terrain was looked at.

## TL;DR

- **Weapon: the Daedalus Stormbow + Unholy Arrows** if one dropped: ~3 min kills, and it works from the stone box.
- **No Stormbow (the likely case): Adamantite Repeater + Unholy or Hellfire Arrows, all four potion buffs, open
  platform arena: 3 of 3 kills** in the engine (Titanium or Adamantite armour, Regeneration + Endurance + Archery +
  Ironskin, Greater Healing Potions; 4.5-7 min, ~1100-1500 damage taken, 1-3 potions). The buffs are not optional:
  the same fight with Ironskin only lost 3 of 3. See [Without a Stormbow](#without-a-stormbow).
- **`kill_minions: true`** (Probes first). Probes did half the damage; shooting them first turned 0 of 3 into 2 of 3
  (open arena, Titanium), and 82% → 33% boss life left (box, Cobalt).
- **Fight from a sky box**: stand on a short stone row in the sky, `shelter {mode: "box", item: "Stone Block"}`, and
  shoot the Stormbow from inside (its arrows come down from above the target, so no line of sight is needed). The
  blocks stop every Death Laser and Probe laser: only Probes touching the box hurt. Titanium: **3 of 3 kills, ~390
  damage taken, 0-1 potions**; the open platform arena with the same gear took 650-1000 damage and needed buffs and
  Greater Healing Potions to win.
- **Armour matters most**: Titanium (49 defense) won 9 of 9 (box, or open with buffs); Adamantite (36) 2 of 3 in the
  box without buffs, 3 of 3 open with buffs; Cobalt (23) lost every fight without buffs and won 2 of 3 in the box with
  buffs + Greater Healing; Molten (pre-hardmode) 1 of 3 so. Get the Adamantite/Titanium tier (ranged mask) first.
- attack: `target "boss", weapon "Daedalus Stormbow", ammo "Unholy Arrow", kill_minions true, heal_below 0.6,
  retreat_below 0, strategy "hold"` (in the box), `arena` = the stone row. ~3 min per kill, ~1000-1500 arrows.
- Without a Stormbow: `target "boss", weapon "Adamantite Repeater", ammo "Unholy Arrow", kill_minions true,
  heal_below 0.6, retreat_below 0` (strategy auto) on 3 platform rows 360 wide, 8 apart. ~120 arrows a minute.

## The boss (Classic, 1.4.4)

Wiki ([The Destroyer](https://terraria.wiki.gg/wiki/The_Destroyer),
[strategies](https://terraria.wiki.gg/wiki/Guide:The_Destroyer_strategies)) and what the engine showed (`dev_npcs`):

- **80000 life** shared by 82 segments (`realLife` = the head): head (type 134, `boss` flag, **defense 0**, contact
  70), 80 body segments (135, **defense 30**, contact 55), tail (136, defense 35, contact 40); each ~3x3 tiles,
  the worm ~240 tiles long. Immune to debuffs.
- **Body segments report no velocity**: the game moves them along behind the head (engine: velocity 0 while they
  travel). Only the head has one: 0.33-0.6 tiles/tick (20-36 tiles/s), much faster than the player runs.
- Flies through blocks; in open air it steers poorly on screen (falls through its arcs), off screen it moves freely.
- **Death Lasers** (44) from body segments that have a clear line to the player; dimmed segments still fire.
  **Probes**: a hit body segment releases one with 1 in 25 (once per segment): they hover around the player at
  range, fire **Pink Lasers** and ram; they fly through blocks. A Stormbow hits many segments per second, so Probes
  come fast (20-50 killed per fight).
- **Summon**: Mechanical Worm at night (7:30 PM - 4:30 AM), any biome; recipe (game): 6 Rotten Chunk (or Vertebra)
  + 5 Iron/Lead Bar + 6 Soul of Night at a Mythril/Orichalcum Anvil. It spawns off screen and comes at you.
- **Leaves** at dawn (4:30 AM) or when you die. Drops 25-40 Soul of Might, 15-30 Hallowed Bar, 5-15 Greater
  Healing Potions.

## What the mod does for it

- **attack, target "boss"** recognises the Destroyer: the head is the target; it counts as seen while any segment
  is on screen (`target "boss"` works with the head off screen).
- **Segment targeting** (`WormTarget`, Core, unit-tested): every shot goes at the visible segment worth most:
  effective damage (shot damage minus half its defense) x (1 + segments within 4 tiles: piercing arrows and
  Stormbow volleys hit the neighbours) / (1 + distance / 20), within 45 tiles, in line of sight (not needed for a
  weapon that shoots from the sky).
- **Segment motion** (`SegmentTracker`): each seen segment's velocity from its positions tick to tick (smoothed),
  used to lead the shot and in evasion.
- **Daedalus Stormbow aim** (`SkyVolley`, any fight): the volley starts high above the cursor, so the lead is
  computed over that flight (learnt from the arrows seen leaving; default 600 px above the player).
- **Probes** (`ProbeFocus`): with `kill_minions` the nearest Probe in sight within 30 tiles is shot first and kept
  until it dies or goes beyond 36 tiles (with the Stormbow: line of sight not needed).
- Evasion now looks at the **nearest** hostiles (it used to take the first 8 by slot, which the worm's 80 segments
  filled) and the segments' seen motion.
- `get_boss_info {boss: "destroyer"}`: facts and the plan in short.
- Dev (test instances only): `dev_setup {hardmode: true, wear: [...]}`, `dev_npcs` lists the player's own
  projectiles and the cursor.

## Benchmarks

Every run: 400 max life, Ironskin drunk, 20 Healing Potions (or Greater Healing Potions where marked), Daedalus
Stormbow + 999 Unholy Arrows unless noted, `heal_below 0.6`, `retreat_below 0`, up to 300 game s, night, hardmode on,
natural spawns on (Possessed Armor, Wraiths, zombies join in). Summoned with `NPC.SpawnOnPlayer` (as the Mechanical
Worm does). Armour defense in the engine with the set bonus: Cobalt 23, Adamantite 36, Titanium 49 (+8 Ironskin).
"buffs" = Regeneration, Endurance, Archery. Damage = life lost (healing not subtracted); hits = hits taken.

**Open arena** (`60-destroyer-sky-rows.json`): 3 rows of Wood Platforms 361 wide, 8 apart, ~65 tiles below the
sky layer (an earlier arena at the sky layer's edge drew Harpies and Wyverns); strategy auto (kites along the rows).

| Variant | Runs | Kills | Deaths | Kill time s | Damage | Hits | Potions | Boss life left % |
|---|---|---|---|---|---|---|---|---|
| Cobalt, Stormbow (round 1, before Probe focus) | 3 | 0 | 3 | - | 521 | ~30 | 1.0 | 73 |
| Cobalt, Stormbow, kill_minions (round 1) | 3 | 0 | 3 | - | 478 | ~30 | 1.0 | 78 |
| Cobalt, Cobalt Repeater + Jester's (round 1) | 3 | 0 | 3 | - | 483 | - | 1.0 | 94 |
| Cobalt, Musket (round 1) | 3 | 0 | 3 | - | 452 | - | 1.0 | 98 |
| Titanium, Stormbow | 3 | 0 | 3 | - | 654 | 39 | 1.0 | 59 |
| Titanium, Stormbow, kill_minions (Probe focus) | 3 | 2 | 1 | 207 | 923 | 58 | 2.7 | 13 |
| **Titanium, kill_minions + buffs + Greater Healing** | 3 | **3** | 0 | 155 | 828 | 56 | 1.7 | 0 |
| **Adamantite, kill_minions + buffs + Greater Healing** | 3 | **3** | 0 | 117 | 803 | 39 | 1.7 | 0 |
| Cobalt, kill_minions + buffs + Greater Healing | 3 | 0 | 3 | - | 554 | 20 | 0.7 | 77 |

(Round 1 = scenario before the Probe focus and with the arena at the sky layer's edge; its hit counts were
cumulative, so only approximate.) In the open, damage came from Death Lasers and Pink Lasers about equally, Probes
ramming a little, the worm's body hardly at all (evasion keeps clear of it).

**Sky box** (`64-destroyer-sky-box.json`): a 21-tile Stone row in the sky; the first step is the real tool
`shelter {mode: "box", item: "Stone Block"}` (stone around the 2x3 body, sealed under the feet too); strategy hold.

| Variant | Runs | Kills | Deaths | Kill time s | Damage | Hits | Potions | Boss life left % |
|---|---|---|---|---|---|---|---|---|
| **Titanium, kill_minions** | 3 | **3** | 0 | 185 | 389 | 19 | 0.3 | 0 |
| Adamantite, kill_minions | 3 | 2 | 1 | 138 | 481 | 19 | 1.7 | 13 |
| Cobalt, kill_minions | 3 | 0 | 3 | - | 584 | 19 | 1.7 | 33 |
| Cobalt, kill_minions + buffs + Greater Healing | 3 | 2 | 1 | 148 | 773 | 26 | 1.7 | 1 |
| Molten (pre-hardmode, ~25 def), kill_minions + buffs + Greater Healing | 3 | 1 | 2 | 206 | 869 | 31 | 2.0 | 33 |
| Cobalt, no kill_minions | 3 | 0 | 3 | - | 447 | 15 | 1.0 | 82 |
| Cobalt, Jester's Arrows, kill_minions | 3 | 0 | 3 | - | 471 | 16 | 1.0 | 83 |

In the box every hit was a **Probe ramming** (they fly through blocks): no Death Laser and almost no Pink Laser got
through. Probes in contact can't be shot from inside (the Stormbow's arrows hit the roof); the ones around the box
can, which is why kill_minions matters here too.

60 s god-mode probes (`61-63`, damage dealt per loadout, 2 runs each, boss life left after 60 s): Stormbow + Unholy
57-71%, + Jester's 79%, + Holy Arrows 83%; strategy auto 71%, kite 67%, hold 68% (similar damage taken); one platform
row instead of three: the same. The box dealt as much damage as the open arena (60-63% left).

Reading it:

- **The Stormbow is the fight.** Its volleys hit 2-4 segments at a time from above; a repeater's single arrows and
  the Musket barely scratch 80000 life before the lasers win. Unholy Arrows beat Jester's and Holy here.
- **Probes**: shoot them (kill_minions). They are released by the Stormbow's own hits, so they keep coming.
- **The box removes the lasers**, which were 80% of the damage in the open. What is left is Probes ramming through
  the walls; defense decides whether that is survivable for ~3 minutes.
- **Defense**: lasers and Probes hit 30-50 before defense; Cobalt's 23 (+8) lets ~30 through per hit, Titanium's
  49 (+8) ~15. That halves everything.

## Without a Stormbow

The Stormbow is a 1-in-5 drop of a rare Hallowed Mimic, so the main plan must work without one. Candidates the
character can get before any mechanical boss (recipes from the game, [hardmode-plan.md](../hardmode-plan.md)):
Adamantite/Titanium Repeater (crafted) with Unholy (Worm Tooth), Jester's (Fallen Star), Holy (Pixie Dust + Unicorn
Horn), Cursed (Cursed Flame) or Hellfire (Hellstone Bar) Arrows; Onyx Blaster (Shotgun from the Arms Dealer + 2 Dark
Shard + 10 Soul of Night); Shotgun; Minishark (Arms Dealer); Clockwork Assault Rifle (WoF drop); Star Cannon
(Minishark + 20 Meteorite Bar + 5 Fallen Star); bullets: Musket Ball, Crystal (Crystal Shard), Cursed (Cursed Flame),
Exploding (Explosive Powder). Not tried: summon staves (one minion slot: a single Spider does almost nothing against
defense 30, and attack doesn't use staves), magic tomes (Cursed Flames, Crystal Storm: 20 max mana), Dart Rifle
(Corrupt Mimic: as rare as the Stormbow).

**60 s god-mode probes** (`68-destroyer-god-probe-alternatives.json`: 3 platform rows, Titanium, kill_minions, 2 runs
each; "kit" = + Ranger Emblem and Archery). Boss life left after 60 s (lower = better):

| Weapon + ammo | Left % | | Weapon + ammo | Left % |
|---|---|---|---|---|
| Daedalus Stormbow + Unholy (reference) | 70 | | kit: Daedalus Stormbow + Unholy | 54 |
| **Star Cannon + Fallen Star** | **68** | | **kit: Adamantite Repeater + Unholy** | **84** |
| Adamantite Repeater + Unholy | 88 | | kit: Adamantite Repeater + Hellfire | 84-86 |
| Adamantite Repeater + Jester's | 90 | | kit: Adamantite Repeater + Unholy, no kill_minions | 80 |
| Adamantite Repeater + Holy / Cursed | 94 / 94 | | kit: Onyx Blaster + Exploding | 90-91 |
| Adamantite Repeater + Hellfire | 93 | | Onyx Blaster + Crystal / Musket Ball / Exploding | 91 / 94 / 93 |
| Shotgun + Crystal | 97 | | Clockwork Assault Rifle + Crystal / Exploding | 98 / 95 |
| Minishark + Crystal / Cursed / Exploding | 100 / 100 / 98 | | | |

**Whole fights** (`69-destroyer-no-stormbow.json`: mortal, 400 life, 3 platform rows 360 wide, strategy auto, up to
500 game s = most of a night, Greater Healing Potions; "kit" = Ranger Emblem; "buffs" = Regeneration, Endurance,
Archery (+ Ironskin drunk in the run)):

| Variant | Runs | Kills | Deaths | Kill time s | Damage | Hits | Potions | Boss life left % |
|---|---|---|---|---|---|---|---|---|
| **Titanium + kit + buffs, Adamantite Repeater + Unholy, kill_minions** | 3 | **3** | 0 | 343 | 1128 | 83 | 0.7 | 0 |
| Titanium + kit + buffs, Adamantite Repeater + Unholy, no kill_minions | 3 | **3** | 0 | 286 | 1435 | 98 | 2.7 | 0 |
| **Titanium + kit + buffs, Adamantite Repeater + Hellfire, kill_minions** | 3 | **3** | 0 | 391 | 1343 | 99 | 2.0 | 0 |
| **Adamantite + kit + buffs, Adamantite Repeater + Unholy, kill_minions** | 3 | **3** | 0 | 272 | 1324 | 69 | 3.3 | 0 |
| Titanium + buffs (no emblem), Adamantite Repeater + Unholy, kill_minions | 3 | **3** | 0 | 420 | 1537 | 112 | 2.3 | 0 |
| Titanium + kit, Ironskin only, Adamantite Repeater + Unholy, kill_minions | 3 | 0 | 3 | - | 942 | 64 | 2.7 | 48 |
| Titanium + kit + buffs, Adamantite Repeater + Wooden Arrow | 3 | 0 | 0 | - | 1720 | 127 | 2.3 | 48 (timed out) |
| Titanium + kit + buffs, Onyx Blaster + Exploding Bullet | 3 | 0 | 0 | - | 2079 | 152 | 4.7 | 14 (timed out) |
| Titanium + kit + buffs, Star Cannon + Fallen Star | 3 | 3 | 0 | 151 | 612 | 41 | 0.7 | 0 |

Reading it:

- **The Adamantite Repeater with piercing or exploding arrows is enough**, given time: a kill takes 4.5-7 minutes,
  so summon right at dusk (the night has ~9). Every kill came with 0-4 potions: Regeneration + Titanium's/Adamantite's
  defense outheal most of the laser damage. Without the potion buffs the same setup died 3 of 3 (life regeneration
  and Endurance are the difference over 5+ minutes).
- **Ammo**: ~120 arrows a game minute (measured: 122 in 60 s) → 600-900 per kill. Unholy needs a Worm Tooth per 5
  (≈150 teeth); **Hellfire Arrows** (100 per Hellstone Bar + 100 Wooden Arrows, Anvil) are the cheap bulk ammo and
  won 3 of 3 too, ~50 s slower. Plain Wooden Arrows (no pierce) only got it to half.
- The **Star Cannon** kills in 2.5 min (as good as the Stormbow), but it fires a Fallen Star per shot: ~230 stars a
  minute, ~600 per kill: not realistic to farm. Onyx Blaster, Shotgun, Minishark, Clockwork Assault Rifle: too weak.
- Ranger Emblem: ~20% faster kills, not required. kill_minions: fewer hits and potions, ~60 s slower.
- Not measured: Titanium/Mythril/Cobalt Repeaters (Titanium ≈ Adamantite; Mythril/Cobalt are 20-35% weaker: expect
  fights that don't finish before dawn), Magic Quiver (+10% arrow damage, Skeleton Archers).

## The plan for instance 0

Fair play throughout: the real character finds, mines and crafts everything itself; nothing here says where anything
is in the real world.

1. **Gear first** ([hardmode-plan.md](../hardmode-plan.md)): **Adamantite or Titanium ranged armour** (Mask +
   Breastplate + Leggings), 400 life, **an Adamantite or Titanium Repeater** (or a Daedalus Stormbow if a Hallowed
   Mimic dropped one), **1000+ piercing arrows**: Unholy (5 Wooden Arrows + 1 Worm Tooth, Anvil) and/or Hellfire
   (100 Wooden Arrows + 1 Hellstone Bar, Anvil), **Greater Healing Potions** (or 20+ Healing Potions), and
   **Ironskin, Regeneration, Endurance, Archery** (required without a Stormbow), Ranger Emblem if it dropped.
   ~40 Stone Blocks for the Stormbow box; for the repeater ~1100 Wood Platforms (or fewer, shorter rows) for the
   open arena.
2. **Mechanical Worm**: 6 Rotten Chunk + 5 Iron Bar + 6 Soul of Night at the Mythril/Orichalcum Anvil
   (`craft {item: "Mechanical Worm"}`).
3. **Arena**: a short row of Stone Block in the open sky, far from town (Probes and lasers), well below the sky
   layer (harpies, wyverns) and with nothing above it: e.g. 50-80 tiles above the surface. Get up there by
   building (`build_platforms` with rows and a support column, or pillar up), then lay ~20 stone:
   `build_platforms {x1: X-10, x2: X+10, y: ROW, item: "Stone Block"}`.
4. At night (after 7:30 PM), standing on the middle of the row: drink Ironskin, Regeneration, Endurance, Archery
   (`use_item`), then wall yourself in:

```json
shelter {"mode": "box", "item": "Stone Block"}
use_item {"item": "Mechanical Worm"}
```

5. As soon as `get_state` lists The Destroyer with a position (it comes from off screen in a few seconds):

```json
attack {"target": "boss", "weapon": "Daedalus Stormbow", "ammo": "Unholy Arrow", "kill_minions": true,
        "heal_below": 0.6, "retreat_below": 0, "strategy": "hold", "arena": {"x1": X-10, "x2": X+10}}
wait_for_task {"timeout_s": 300}
```

   Check `get_state` between waits (life, potions, boss life). Progress shows the segment shot at and how many are in
   sight.
6. After the kill: mine out of the box (`shelter`'s `leave` hint), find and `pick_up_items` the Souls of Might, Hallowed
   Bars and Greater Healing Potions.
7. **If it goes wrong** (life falling below ~40% with potion sickness on): there is no escape from a worm that flies
   through blocks; dying just ends the fight (it despawns, the Mechanical Worm is spent). Before a retry: better armour
   or Greater Healing Potions.
8. Open arena alternative (no stone, or the box fails): 3 platform rows 300+ wide, 8 apart, `strategy "auto"` (no
   `hold`); it won 6 of 6 with Adamantite/Titanium only with all four buffs and Greater Healing Potions.
9. **No Stormbow (the default)**: the open arena of 8, at dusk, with the Adamantite/Titanium Repeater and all four
   buffs drunk right before the summon (Regeneration lasts 8 min, Archery/Endurance 4: drink them again with
   `use_item` between waits when `get_state` no longer lists them):

```json
attack {"target": "boss", "weapon": "Adamantite Repeater", "ammo": "Unholy Arrow", "kill_minions": true,
        "heal_below": 0.6, "retreat_below": 0, "arena": {"x1": X-180, "x2": X+180}}
wait_for_task {"timeout_s": 300}
```

   Expect 5-7 minutes. If the boss is still above ~50% at 2 AM, it won't die before dawn: survive until it leaves.

## Not verified / gaps

- The Stormbow volley's start point is learnt from its arrows (`SkyVolley`), assumed ~600 px above the player before
  the first are seen; its spread is not modelled.
- Hearts dropped by Probes (50%) are not collected from inside the box.
- The box was built on a stone row in open sky; built against terrain (a hillside) the worm may surround it more.
- Where the kill drops land was not checked (the runner clears items): look with `get_entities`/`find` after the
  kill and `pick_up_items` what is visible.
- Probes in contact with the box can't be hurt from inside with the Stormbow (its arrows hit the roof); they were
  every hit taken in the box. A second weapon for them (a sword swings through the wall) would be the next step:
  an attack parameter such as `minion_weapon`, not built yet.
