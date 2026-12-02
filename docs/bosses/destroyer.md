# The Destroyer: the plan for the real fight

The first mechanical boss. Everything below was measured in test instance 2 (a throwaway copy of the real world,
drawing off, max time scale, `dev_setup hardmode`) against the real engine; arenas are built from scratch in the sky,
nothing of the copy's terrain was looked at. **The current plan** (2026-12) is measured with the **real character's
kit at instance 0's real window (1363x1360 = 75 tiles across)**, natural spawns on, 5 runs per variant:
`scripts/engine-test/scenarios/166-destroyer-real-kit-probe.json` (60 s damage probes), `173-destroyer-real-arena-no-daybloom.json` (the real arena and kit without Daybloom), `167-destroyer-real-kit.json`
(whole fights), `169-destroyer-real-kit-arena.json` (arena height), `170`/`171` (the Twins / Skeletron Prime quick
check), `172-destroyer-low-arena-*.json` (the LOW ARENA warning). The older Titanium/Adamantite benchmarks (1920x1080
view) are kept further down under [Earlier benchmarks](#earlier-benchmarks-titaniumadamantite-kits-1920x1080-view).

## TL;DR (real kit, 2026-12)

- **Weapon: a Titanium Repeater** (13 Titanium Bars at the Mythril Anvil; we have 5: **8 more = 32 Titanium Ore**)
  **+ Unholy Arrows**, which the **Arms Dealer sells in Hardmode for 40 copper** (buy 1500 = 6 gold; ~1100 per kill).
  With all potion buffs, summoned at 7:30 PM: **5 of 5 kills, ~7.4 min, ~1000 damage taken, 0-1 Healing Potions, no
  death**. The Cobalt Repeater we could craft now (10 of the 13 Cobalt Bars) survives the whole night with the same
  buffs but leaves the worm at 10-25% at dawn (4 kills in 15 runs): not enough.
- **Potion buffs are required**: Ironskin + Regeneration + Endurance + Archery (Swiftness was in the set too). Without
  Regeneration every fight died (Ironskin alone, or + Titan + Swiftness: 0 of 20 survived, with every weapon).
  **Minimum measured** ([Plan with the real kit](#plan-with-the-real-kit-no-daybloom-yet-2026-12)): Regeneration +
  2 Archery (3 Daybloom), 3 platform rows, 2000+ arrows: 5 of 5. No Daybloom: no kill in 25 runs.
- **Arena: never close above the ground.** 3 rows of Wood Platforms, 360 wide, 8 apart, **50+ tiles above the ground
  with open air under them**. The worm flies freely through blocks and only arcs and falls through open air; with the
  ground ~13 tiles under the rows the bot ended up down there and died in all 5 fights (7-21 body hits each); at 43 or
  72 tiles up nobody died. `attack` now warns **LOW ARENA** when it sees ground fewer than 40 rows under the stand.
- **Too weak** with the real kit: the Musket, the Laser Rifle (60 mana; even with all buffs), the Hel-Fire yoyo, the
  Platinum Bow (all buffs: 58% left at dawn) and `weapon` omitted/"auto" (it picks the Hel-Fire). Tables below.
- **The Twins and Skeletron Prime can't be beaten on foot with this kit**: 0 of 6 each (dead in 1.5-3 min). Don't
  summon them before wings; if one spawns by itself at night, the fight costs the death (keep coins banked). With
  wings + the Hallowed Repeater (12 of the bars): Prime 28 of 30, the Twins 10 of 10 at 500 life + Ironskin +
  Swiftness: [skeletron-prime.md](skeletron-prime.md), [twins.md](twins.md).
- attack: `target "boss", weapon "Titanium Repeater", ammo "Unholy Arrow", kill_minions true, heal_below 0.6,
  retreat_below 0, arena {x1, x2}` (the rows' ends), right after `use_item Mechanical Worm` at 7:30 PM.

## Plan with the real kit (no Daybloom yet, 2026-12)

The real bot now has the Titanium Repeater, 1136 Unholy Arrows, 63 Lesser Healing (no Healing Potions), 3 Titan,
defense 41 and an arena: row 1 Platforms (260 wide), rows 2 and 3 **solid Stone** 8 and 16 above it (ladders only at
the ends), ~58 tiles of air down to the ground. No Daybloom (no Ironskin/Regeneration/Archery), no fish (no Endurance).
`scripts/engine-test/scenarios/173-destroyer-real-arena-no-daybloom.json`: that arena built in the sky (or 3 Platform
rows of the same size), the kit above, summoned at 7:30 PM, fought until the kill, a death or dawn (~545 s), the attack
from the TL;DR, 5 runs per variant. "comfort" = 2 Campfires on row 1 + 2 Heart Lanterns hung under row 2 (Cozy Fire +
Heart Lamp held all fight) + 20 Bottled Honey (Honey buff when it heals) + Titan. Regeneration = 1 potion (480 s),
1 Archery = 240 s, 2 Archery = 480 s. Damage = life lost; dealt = all damage done (the worm has 80000).

| Arena | Buffs (Daybloom) | Kills | Deaths | Kill s | Damage | Potions | Boss left % | Dealt | Uptime % |
|---|---|---|---|---|---|---|---|---|---|
| real (stone rows 2-3) | none (0) | 0 | 2 | - | 948 | 4.8 | 37 | 63k | 82 |
| real | comfort (0) | 0 | 1 | - | 1223 | 1.8 | 24 | 74k | 93 |
| real | Regeneration (1), 10 runs | 3 | 0 | 504 | 1235 | 1.6 | 14 | 82k | 88 |
| real | Regeneration + comfort (1) | 0 | 0 | - | 1317 | 0.4 | 24 | 72k | 88 |
| real | Regeneration + 1 Ironskin (2) | 2 | 0 | 431 | 1207 | 2.0 | 24 | 75k | 81 |
| 3 platform rows | none (0) | 0 | **5** | - | 974 | 4.6 | 41 | 64k | 94 |
| 3 platform rows | comfort (0) | 1 | 0 | 499 | 1730 | 4.0 | 7 | 100k | 93 |
| 3 platform rows | Regeneration (1), 10 runs | 6 | 2 | 499 | 1646 | 3.3 | 5 | 100k | 95 |
| 3 platform rows | Regeneration + comfort (1) | 1 | 1 | 538 | 1691 | 0.8 | 12 | 93k | 93 |
| 3 platform rows | Regeneration + 1 Archery (2) | 4 | 0 | 485 | 1598 | 3.0 | 0 (one at 1%) | 104k | 93 |
| **3 platform rows** | **Regeneration + 2 Archery (3)** | **5** | **0** | **474** | 1309 | 0.6 | **0** | 103k | 92 |

With the real 1136 arrows (first 3 runs of "real, none"): **the arrows ran out** (4-5 left at dawn, worm at 9-15%).
A fight that kills uses 1150-1300 Unholy Arrows.

Reading it:

- **Without Daybloom it doesn't die before dawn**: no kill in 15 runs without Regeneration on the real arena (worm at
  7-70%), and on platform rows without buffs every fight died. Campfire + Heart Lantern + Honey + Titan help survival
  a little but are no substitute for Regeneration + Archery; they added nothing on top of Regeneration.
- **The solid stone rows cost ~20% of the damage**: they block the shots at segments above and below (uptime 82-88% vs
  93-95%, ~80k dealt vs ~100k); in the weakest run (43% left) the bot climbed a ladder and spent half the fight in the
  closed gap between rows 2 and 3. The stone also blocks lasers (fewer hits: ~1240 vs ~1650 damage, 0 deaths with
  Regeneration), but the kill needs the damage. **Replace rows 2-3 with platforms** (or tear them down and lay
  platforms); 3 platform rows is the measured arena.
- **Archery decides the kill** (+10% arrow damage, faster arrows): Regeneration alone 6 of 10 (2 deaths), + 1 Archery
  4 of 5 (one at 1%), + 2 Archery 5 of 5 with fewer hits and potions. Kills land at 425-535 s of a ~545 s night:
  summon at 7:30 PM sharp.

**Cheapest winning recipe for the real bot**: 3 Daybloom (+ Mushroom, 2 Lens, 3 Bottled Water) → 1 Regeneration +
2 Archery Potions; **buy ~1000 more Unholy Arrows** (Arms Dealer, 40 copper: ~4 gold; carry 2000+); **rows 2-3 as
platforms**. At 7:30 PM on row 1: drink Regeneration + Archery, `use_item Mechanical Worm`, `attack` (TL;DR
parameters, `arena {x1: 3891, x2: 4150}`), `wait_for_task {timeout_s: 230}`, drink the second Archery when it runs
out, `attack` again. With only 2 Daybloom (Regeneration + 1 Archery) it is 4 of 5; Ironskin is worth less than Archery.

## The real kit at the real screen (2026-12)

Kit (as instance 0's character): 400 life, Cobalt Helmet + Titanium Breastplate + Titanium Leggings (no set bonus;
defense 40 in the engine, 41 in instance 0), Star Cloak, Cloud in a Bottle, Hermes Boots, Cross Necklace, Sorcerer Emblem,
Dual Hook, 60 mana; 21 Healing / 67 Lesser Healing Potions / 15 Bottled Honey. Natural spawns on (Wraiths, Possessed
Armor, Werewolves, Pixies join in), summoned at 7:45 PM with `NPC.SpawnOnPlayer` (as the Mechanical Worm does), run
until death, kill or 500 game s (dawn is at ~525 s). `heal_below 0.6, retreat_below 0, kill_minions true`.

### Research (terraria.wiki.gg)

- [The Destroyer](https://terraria.wiki.gg/wiki/The_Destroyer): 80000 life over 82 segments (head defense 0, body 30,
  tail 35), body segments fire Death Lasers, hit segments release Probes (Pink Lasers), immune to debuffs; it moves
  freely inside blocks and falls through open air (wiki strategy: "off-screen air counts as solid", "avoid it by going
  up, not down: being under its body traps you").
- [Strategies](https://terraria.wiki.gg/wiki/Guide:The_Destroyer_strategies): piercing weapons (Daedalus Stormbow +
  Unholy/Jester's, repeaters + Jester's, Onyx Blaster), sky box ~150 up (only Probes reach you), long platform runs,
  high defense; Probes spawn per hit, so damage per hit beats attack speed.
- [Repeaters](https://terraria.wiki.gg/wiki/Repeaters): Cobalt 35 dmg / use time 23 (10 Cobalt Bar, Anvil),
  Palladium 37/22 (12), Mythril 39/20 (10, Mythril Anvil), Orichalcum 40/19 (12), Adamantite 42/18 (12), Titanium 43/17
  (13), Hallowed 53/16 (12). [Arms Dealer](https://terraria.wiki.gg/wiki/Arms_Dealer) in Hardmode: **Unholy Arrow 40
  copper**, Shotgun 25 gold, Empty Bullet, Ammo Box 10 gold; Minishark 35 gold, Illegal Gun Parts 20 gold (night).
  [Daedalus Stormbow](https://terraria.wiki.gg/wiki/Daedalus_Stormbow): 1 in 5 from a Hallowed Mimic (Key of Light).
  [Laser Rifle](https://terraria.wiki.gg/wiki/Laser_Rifle): 29 magic dmg, use time 12, 8 mana, pierces 3+.
- [Titanium armor](https://terraria.wiki.gg/wiki/Titanium_armor): **the ranged head is the Titanium Helmet** (+16%
  ranged damage, +7% crit); the Titanium Mask is melee (most defense), the Headgear magic. The 1.4.4 set bonus (any
  head) is Titanium Barrier (shards on attacking). Cobalt: Mask = ranged, Helmet = melee, Hat = magic. The real
  character wears a melee Cobalt Helmet with the Titanium body: no set bonus at all.
- Magic/summon options from the guide (Crystal Vile Shard, Nimbus Rod, Golden Shower, Optic/Sanguine Staff, whips) are
  out of reach now or not used by `attack` (it doesn't use staves or whips).

### 60 s damage probe (god mode, rows ~13 above the ground, 2 runs each)

Boss life taken in 60 s (higher = better; the old view's runs in the earlier section are not comparable):

| Weapon + ammo | % / min | | Weapon + ammo | % / min |
|---|---|---|---|---|
| Musket + Musket Ball | 6 | | Cobalt Repeater + Hellfire | 12 |
| Hel-Fire (yoyo) | 7.5 | | **Cobalt Repeater + Unholy** | **17.5** |
| weapon "auto" (picked the Hel-Fire) | 8.5 | | Cobalt Repeater + Jester's | 17 |
| Bee Keeper | 9 | | **Titanium Repeater + Hellfire** | **23.5** |
| Platinum Bow + Hellfire | 11.5 | | Shotgun + Musket Ball | 13.5 |
| Laser Rifle (60 mana) | 15.5 | | | |

### Whole fights, 3 platform rows 72 tiles above the ground (167, 5 runs each)

Open air under the rows down to the ground (the scenario clears it). "all buffs" = Ironskin, Regeneration, Endurance,
Archery, Swiftness (given for the whole fight). Summoned at 7:45 PM, cut at 500 s (dawn is at ~525 s) except the "(n)"
rows: summoned at 7:30 PM and fought until the worm left at dawn (534-545 s). Damage = life lost (healing not
subtracted).

| Variant | Kills | Deaths | Kill time s | Damage | Hits | Potions | Boss life left % |
|---|---|---|---|---|---|---|---|
| (a) Musket, Ironskin | 0 | 5 | - | 598 | 28 | 2.0 | 90 |
| (a) Laser Rifle, Ironskin | 0 | 5 | - | 555 | 27 | 1.4 | 87 |
| (a) Laser Rifle, all buffs | 0 | 5 | - | 1116 | 60 | 2.6 | 70 |
| (b) Platinum Bow + Unholy, all buffs | 0 | 2 | - | 1899 | 97 | 5.2 | 58 |
| (b) Cobalt Repeater + Unholy, Ironskin | 0 | 5 | - | 769 | 35 | 2.4 | 72 |
| (b) Titanium Repeater + Unholy, Ironskin | 0 | 5 | - | 965 | 46 | 3.6 | 43 |
| (c) Cobalt Repeater + Unholy, Ironskin + Titan + Swiftness | 0 | 5 | - | 715 | 33 | 2.2 | 75 |
| (c) Cobalt Repeater + Unholy, Ironskin + Regeneration | 0 | 1 | - | 1972 | 91 | 5.6 | 23 |
| (c) Cobalt Repeater + Unholy, Ironskin + Regeneration + Endurance | 0 | 0 | - | 1858 | 100 | 4.8 | 19 |
| (c) Cobalt Repeater + Unholy, all buffs | 0 | 0 | - | 1674 | 88 | 2.8 | 12 (7-20) |
| (c) the same, first round (169) | 4 | 0 | 421 | 1734 | 90 | 4.0 | 1 (one at 5%) |
| (n) Cobalt Repeater + Unholy, all buffs, 7:30 PM to dawn | 0 | 0 | - | 1306 | 72 | 0.4 | 19 (14-25) |
| (c) Titanium Repeater + Unholy, all buffs | 4 | 0 | 436 | 1227 | 66 | 0.8 | 0 (one at ~1%) |
| **(n) Titanium Repeater + Unholy, all buffs, 7:30 PM to dawn** | **5** | **0** | **443** | 1018 | 55 | 0.4 | **0** |

Ammo used: ~1100 Unholy Arrows per Titanium kill, ~1000 a night with the Cobalt Repeater (~140 a game minute).

### Arena height (169: Cobalt Repeater + Unholy, all buffs, 5 runs each)

| Arena | Kills | Deaths | Damage | Hits | Potions | Boss life left % |
|---|---|---|---|---|---|---|
| 3 rows ~13 above the ground (the bot ends up on the ground under them) | 0 | **5** | 953 | 44 | 1.8 | 57 |
| 3 rows ~43 above the ground | 0 | 0 | 1535 | 84 | 2.0 | 21 |
| 3 rows 72 above the ground (two rounds) | 4 of 10 | 0 | ~1700 | ~89 | ~3.4 | 1 / 12 |
| stone floor (360 wide, solid) + 2 rows above it | 0 | 0 | 1526 | 66 | 3.4 | 43 |

On the ~13-row arena every variant died: Ironskin only, + Titan + Swiftness, all buffs (5 of 5 each). The **old dev
screen** (1920x1080) there died the same way (Titanium Repeater + Ironskin: 0 of 5, 69% left vs 66% at the real
size): the window didn't cause it, the ground did. (By accident a flat stone floor stayed 60 rows under the 72-row
arena for 10 runs: no death, no kill, 9-47% left.)

Reading it:

- **Near the ground the worm's body is the killer**: 7-21 contact hits a fight (35-48 each) on the low rows. High up
  it falls past the rows; what is left is Death Lasers (60-80% of all hits) and Pink Lasers.
- **Regeneration is what makes 7-9 minutes survivable** (~1000-2000 damage against 400 life with 1-5 Healing
  Potions); without it every fight died in 1.5-6 minutes. Endurance helps (1 death in 5 without it).
- **Damage decides the kill**: the Titanium Repeater (43 damage, use time 17) kills in ~7.4 min; the Cobalt Repeater
  (35, 23) gets ~80-90% of the worm in a night. Unholy pierces several segments; Hellfire explodes (60 s probe: about
  as good); Jester's pierces too, but Unholy is the one you can buy.
- Hel-Fire / weapon "auto": the yoyo closes in like a melee weapon and its uptime was 4-40%; never let `auto` pick the
  weapon here.

### The Twins and Skeletron Prime with this kit (170 / 171, 3 runs each)

Their arena (stone floor 320 wide, walls, 2 platform rows), all buffs, `strategy "kite", keep_distance 28`,
`target_part "spazmatism_first"` / `"hands_first"`:

| Boss / weapon | Kills | Deaths | Alive s | Damage | Potions | Life left % (target) | Hit by |
|---|---|---|---|---|---|---|---|
| Twins, Cobalt Repeater + Unholy | 0 | 3 | 124-153 | 823 | 2.0 | Spazmatism 35 | Spazmatism contact, Retinazer, Eye Lasers |
| Twins, Laser Rifle | 0 | 3 | 101-118 | 702 | 1.3 | Spazmatism 30 | the same |
| Skeletron Prime, Cobalt Repeater + Unholy | 0 | 3 | 80-177 | 820 | 2.0 | head 89 | Prime Saw, Prime Vice, Death Lasers |
| Skeletron Prime, Laser Rifle | 0 | 3 | 98-181 | 858 | 2.0 | head 84 | the same |

As in [twins.md](twins.md) and [skeletron-prime.md](skeletron-prime.md): on foot their dashes, saw and vice can't be
outrun. Both need wings + Hallowed armour (the Destroyer's bars) first. If one spawns by itself at night ("This is
going to be a terrible night..." / "The air is getting colder around you..."), the fight costs the death and the coins
carried: keep money in the Piggy Bank/Safe and don't spend potions on it.

## The plan for instance 0

Fair play throughout: the real character finds, mines and crafts everything itself.

1. **Titanium Repeater**: mine 32 Titanium Ore (pick power 150) → 8 bars at the Adamantite/Titanium Forge (4 ore a
   bar) → with the 5 we have, `craft {item: "Titanium Repeater"}` at the Mythril Anvil (13 bars). Until then the
   Cobalt Repeater (10 Cobalt Bars, Anvil) is the best weapon we have, but not enough for a kill.
2. **Buy ~1500 Unholy Arrows** from the Arms Dealer (40 copper each, ~6 gold): `buy {name: "Arms Dealer", item:
   "Unholy Arrow", count: 999}` twice (check the price with `talk_to_npc` first).
3. **Brew the buffs** at a Bottle (recipes from the game): Regeneration = Bottled Water + Daybloom + Mushroom; Ironskin
   = Bottled Water + Daybloom + Iron Ore; Archery = Bottled Water + Daybloom + Lens; Endurance = Bottled Water +
   Blinkroot + Armored Cavefish; Swiftness = Bottled Water + Blinkroot + Cactus. Regeneration/Swiftness last 8 min,
   Ironskin/Archery/Endurance 4: **two of each 4-minute one** per fight → 2 Ironskin, 2 Archery, 2 Endurance, 1
   Regeneration = **5 Daybloom**. Daybloom is the bottleneck: plant Daybloom Seeds now.
4. **Mechanical Worm**: 6 Rotten Chunk (or Vertebra) + 5 Iron/Lead Bar + 6 Soul of Night at the Mythril Anvil (we have
   7 Souls of Night).
5. **Arena**: 50-75 tiles above the ground in open sky, away from town and below the sky layer (harpies, wyverns): 3
   rows of Wood Platforms 300-360 wide, 8 apart (~1100 platforms = 550 Wood), nothing but air under them. Get up by
   building (`build_platforms` rows with a support column, or pillar up). If `attack` reports LOW ARENA, go higher.
6. Before 7:30 PM, on the middle row: drink Ironskin, Regeneration, Endurance, Archery, Swiftness; at 7:30 PM:

```json
use_item {"item": "Mechanical Worm"}
attack {"target": "boss", "weapon": "Titanium Repeater", "ammo": "Unholy Arrow", "kill_minions": true,
        "heal_below": 0.6, "retreat_below": 0, "arena": {"x1": X1, "x2": X2}}
wait_for_task {"timeout_s": 230}
```

   then re-drink Ironskin/Archery/Endurance (`get_state` buffs) and `attack` again with the same parameters (it takes
   the boss at once, on screen or not). Expect ~7.5 minutes, ~1100 arrows, 0-2 Healing Potions.
7. After the kill: `pick_up_items` at `result.dropsAt` (25-40 Soul of Might, 15-30 Hallowed Bars, 5-15 Greater Healing
   Potions). Hallowed armour + Repeater and wings (Souls of Flight) before the Twins and Prime.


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
- **LOW ARENA** (`WormArena`, Core, unit-tested; engine `172-destroyer-low-arena-*`): at the fight's start attack
  looks down from the stand (fair vision / map) and, with solid ground fewer than 40 rows under it, adds a recent event
  and the progress prefix "LOW ARENA (ground close below: build higher)!".
- `get_boss_info {boss: "destroyer"}`: facts and the plan in short.
- Dev (test instances only): `dev_setup {hardmode: true, wear: [...]}`, `dev_npcs` lists the player's own
  projectiles and the cursor.

## Earlier benchmarks (Titanium/Adamantite kits, 1920x1080 view)

Measured before the real window size was used (dev instances then saw 120 tiles across, not 75) and with arenas at
`below_surface -250` (70+ tiles of air below, which is why these open-arena fights were winnable). Scenario files
`6[0-4]-destroyer-*.json`, `68-destroyer-god-probe-alternatives.json`, `69-destroyer-no-stormbow.json`. Gear named
"Titanium Mask" there is the melee head (most defense); the ranged one is the Titanium Helmet.

### Earlier TL;DR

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

### Benchmarks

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

### Without a Stormbow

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

### The earlier plan (Stormbow box / Adamantite Repeater)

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

- Real kit: the potion buffs were given by `dev_setup` for 600 s (in the real fight Archery/Endurance/Ironskin last 4
  minutes: drink them again); Daybloom supply for 2 sets is the real constraint.
- The arena-height threshold: ~13 rows was fatal every time, 43 and 72 never; 40 (the warning) is a judgement between
  them. One platform row instead of three was not re-measured with the real kit; nor a Titanium Helmet (ranged head)
  with the Cobalt Repeater.
- Cobalt Repeater + all buffs: 4 kills in the first round of 5, none in the next 10 (7-25% left): variance between
  rounds is large; the Titanium Repeater won 9 of 10.
- The Hel-Fire yoyo's low uptime (4-40%) in boss fights was not investigated (it isn't a Destroyer weapon anyway).
- Twins/Prime with the real kit: 3 runs each, only two weapons; a sky box or other tricks were not tried.
- The Stormbow volley's start point is learnt from its arrows (`SkyVolley`), assumed ~600 px above the player before
  the first are seen; its spread is not modelled.
- Hearts dropped by Probes (50%) are not collected from inside the box.
- The box was built on a stone row in open sky; built against terrain (a hillside) the worm may surround it more.
- Where the kill drops land was not checked (the runner clears items): look with `get_entities`/`find` after the
  kill and `pick_up_items` what is visible.
- Probes in contact with the box can't be hurt from inside with the Stormbow (its arrows hit the roof); they were
  every hit taken in the box. A second weapon for them (a sword swings through the wall) would be the next step:
  an attack parameter such as `minion_weapon`, not built yet.
