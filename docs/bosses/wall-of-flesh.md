# Wall of Flesh: the plan for the real fight

Prepared in test instance 1 (a throwaway copy of the real world, drawing off, max time scale) so the real playthrough
(instance 0) can do it right after Queen Bee. Everything below was measured against the real engine with the real
character's loadout; the scenario files are `scripts/engine-test/scenarios/4[0-2]-*.json`. The test terrain is built
from scratch at the bottom of the Underworld (a cleared box, a lava sea, one bridge row); nothing of the real world's
Underworld was looked at.

## TL;DR

**Current plan: [Plan now](#plan-now-replaces-step-5-below)** (one `attack` with `weapons: [Beenade, Grenade, Musket]`;
measured at instance 0's real window size, which earlier benchmarks were not: see
[the second real fight](#the-second-real-fight-the-wall-out-of-sight-2026-12-and-the-plan-since)). The points below
are the earlier 200-life measurements. **The first real fight was lost to the bridge itself** (a ruined house on the
row): read [The real bridge](#the-real-bridge-the-lost-fight-and-the-pre-fight-check) and run `check_bridge` first.

- **Hellbridge**: one straight row of **Stone Block**, **~1400 tiles long**, running from the summon spot **toward
  the world's middle**, low over the Underworld floor, 3+ free rows above it. Every killing fight used 1090-1190 tiles
  of bridge. Build it with `build_platforms {item: "Stone Block", clear_above: 3}` in 200-tile pieces.
- **Summon** from the bridge's edge-side end: `drop_item {item: "Guide Voodoo Doll", direction: <toward the edge>}`
  into the lava below it (the Guide must be alive). The wall appears ~70 tiles beyond, on the edge side.
- **attack**: `target "boss"`, **Musket + Musket Ball**, strategy `auto`, **`kill_minions: true`**,
  **`heal_below 0.75`**, `retreat_below 0`, `keep_distance 44` (the default now), `arena` = the bridge's ends.
  ~155 s per kill, ~250 Musket Balls.
- With the current gear (200 life, 15 defense + Ironskin) that won **11 of 12** engine fights taking ~150 damage;
  the same without `kill_minions` 6 of 9; a Wood Platform bridge 4 of 6 (more lasers from below, slower, ~200 more
  tiles used: build it of Stone Block).
- **Weapons**: the bow needs Hellfire Arrows (Platinum Bow + Hellfire 2/3, Jester's/Wooden 0/15); **Molten Fury +
  Hellfire Arrows** won 3/3 in **94 s using ~680 tiles** of bridge; Musket + Meteor Shot 3/3 in 132 s. With the
  Hellstone trip done, take the Molten Fury + Hellfire Arrows and build ~1000 tiles.
- **End to end** (engine: build 1400 tiles in 7 pieces from the middle side toward the edge over a lava sea, summon at
  the end, fight): **with a Calming Potion each piece 26 of 38 won** (6 of 6 before the feat/v1 merge, 5 of 8 after,
  then 4, 6, 4 and **5 of 8** in the knock-off rounds below; with a **Grappling Hook** equipped no run ended in the lava
  in 16, and in the pre-Hardmode round every build completed, the 3 losses were in the fight;
  build ~770-840 s, 360-810 damage, 1-8 potions; fight ~154 s, ~117 damage, ~1150 tiles). The 3 losses: **knocked
  off the bridge's tip into the lava** by Demon sickles hitting several times in a row (Obsidian Skin kept the player
  alive, but it stayed at the bottom of the lava sea; build_platforms now fails "the row is cut off ... knocked off the
  bridge?" and the doll is never thrown). The last two knock-offs were Tortured Souls' contact knockback. Without Calm 3 of 6 (all 3 deaths during the build; every finished bridge
  was a kill). ~600 Musket Balls for build + fight (auto-defend shoots a lot: carry 1000+).
- **Building**: build from the shaft (middle side) toward the edge so you end at the summon spot (walking 1400 tiles
  back died to Bone Serpents). Over lava the build never stands on the newest tile; auto-defend shoots Demons first and
  dodges sickles. **Obsidian Skin + Ironskin + a Calming Potion** for every piece, quick heal 0.75: with Obsidian Skin
  0 deaths in 12 single-piece runs; Calm cut a piece's damage from ~250 to ~66 and its time by a third.

## Plan with the real kit

### The second real fight: the wall out of sight (2026-12), and the plan since

Lost at 23% on the repaired bridge. **Root causes** (engine scenario `140-wof-real-bridge-real-screen`, the repaired
real bridge, natural spawns on):

1. **The engine never saw what instance 0 sees.** Instance 0's window is 1363x1360 (client.log "Device Created ...
   Width: 1363, Height: 1360"); vanilla forces zoom >= max(1, w/1920, h/1200) = 1.133 there, so the world view is ~1203
   px = **75 tiles across, ±37.6 from the player**. `scripts/instance.sh` meant to copy that size to the dev instances,
   but its config read was a Python syntax error, so **every dev instance ran at 1920x1080 = 120 tiles (±60)**, and
   fair vision ignored the zoom as well (±42.6 + 4 in instance 0). Every Wall benchmark before this one saw the wall at
   44-60 tiles; the real player didn't.
2. **The runner ran the wall off the screen**: keep_distance 44 + a second of the wall's travel + the band = it ran
   until the gap was ~58, far outside ±42; out of sight it kept running by the carried sighting. Real: ~80 s, 0 shots,
   ~450 tiles of bridge burnt. Old code at the real window size (5 runs, Musket only): **0/5, the wall at 93-99%,
   dead at the bridge's end after 1381-1421 tiles** (that is the real failure); Musket 20 s then Beenades: the second
   `attack` failed every time, see 3.
3. **Weapon switches failed "no boss is alive"**: `attack {target: "boss"}` only accepted a Wall of Flesh that was on
   screen, and it rarely was (2.). Retrying cost seconds per switch and ~6 s after the throw.
4. The bot was cornered at the arena's east end and The Tongue dragged it over lava: a consequence of 1-3 (with the
   wall at 23% after 1400 tiles there was no bridge left).

**Fixed**: fair vision is the window divided by the game zoom (`Visibility.Screen`, Core `ViewMath`; `dev_status.view`
shows it); instance.sh copies instance 0's size again (it logs `screen WxH`); `dev_setup screen {width, height}` pins it
for a scenario. The runner (`WallRunner.Plan` sight) caps the gap to what is on screen on the wall's side, stops
running before the slide would carry the wall off it, and while the wall is out of sight it waits for it (unless the
carried sighting is within 16 tiles). `attack` takes an unseen Wall of Flesh (stands ready until it shows; the last
sighting is shared between attacks). New `attack weapons: [{weapon, ammo?}, ...]`: each one until it is gone or out of
its ammo, then the next, no LLM call. Grenades are allowed as weapons (they don't break tiles). `set_reflexes
reserve_ammo` accepts thrown weapons (Beenade, Grenade): auto-defend never throws them. `result.outOfSightS` reports
the seconds the wall was out of view (now 0-9 s per fight, mostly the first seconds).

**Measured at the real window size** (5 runs a row, the repaired real bridge x2682-4087 = 1405 tiles, 1400 Musket
Balls, 400 life, no buff potion; bridge used counts from the tip):

| Flow | Kills | Kill time s | Bridge used | Damage taken | Potions | Musket Balls |
|---|---|---|---|---|---|---|
| OLD code, Musket only (the real failure) | **0/5** (93-99% left, dead at the end) | - | 1381-1421 | 290-606 | 1.4 | ~110 |
| (a) Musket 20 s, then 32 Beenades (two attacks) | 5/5 | ~126 | ~900-1040 * | 384 | 1.2 | 200 |
| (b) `weapon: "Beenade"` from the start (fallback) | 5/5 | 95 | 709-857 | 293 | 1.0 | 145 |
| **(c) `weapons: [Beenade, Musket]`, 32 Beenades** | **5/5** | **84** | **617-756** | **233** | 0.8 | 125 |
| (d) Musket only | 4/5 (1 dead at the bridge's end, 1% left) | 195 | 1310-1434 | 565 | 1.6 | 336 |
| (e) `weapons: [Platinum Bow + 152 Hellfire, Musket]` | 5/5 | 189 | 1297-1396 | 469 | 1.2 | 200 + 152 arrows |
| **(f) `weapons: [Beenade, Musket]`, 19 Beenades** | **5/5** | 110 | 846-985 | 408 | 1.2 | 180 |
| (f2) the same, 16 Beenades | 4/5 (1 dead at 2% left, 951 tiles) | 121 | 851-1054 | 497 | 1.6 | 199 |
| (g) `weapons: [Grenade, Musket]`, 40 Grenades | 5/5 | 141 | 1018-1095 | 430 | 1.8 | 191 |
| **(h) `weapons: [Beenade, Grenade, Musket]`, 19 + 40** | **5/5** | **98** | **747-947** | 347 | 1.0 | 106 |
| **No Beenades** (the Queen Bee rematch failed), Grenade guard on (below) | | | | | | |
| **(g) `weapons: [Grenade, Musket]`, 40 Grenades** | **5/5** (+5/5 before the guard) | 150 | 1032-1295 | 379 | 1.2 | ~190 |
| (g-IS) the same + Ironskin | 5/5 | 141 | 994-1178 | 330 | 0.8 | ~190 |
| (g-L) the same, only 72 Lesser Healing Potions | 5/5 | 138 | 1026-1080 | 347 | 1.4 | ~190 |
| (g-H) the same, only 20 Healing Potions | 5/5 | 143 | 1015-1218 | 383 | 1.0 | ~190 |
| (i) `weapons: [Grenade, Platinum Bow + Hellfire, Musket]` (before the guard) | 5/5 | 152 | 1097-1222 | 391 | 1.2 | + 152 arrows |
| (i-IS) the same + Ironskin (before the guard) | 5/5 | 158 | 1178-1247 | 365 | 1.0 | |
| (d-IS) Musket only + Ironskin | **2/5** (3 dead at the bridge's end, 1-4% left) | 199 | 1388-1469 | 568 | 1.6 | ~340 |

\* (a): the second attack's own travel was 803-922; the first 20 s add ~100.

- **Beenades first now**: the wall is no longer thrown at over the lava far beyond the tip (the run waits until it is
  in view, ~40 tiles), so the bees land; Beenades first beats Musket-first by ~20 s and ~150 tiles.
- **Without Beenades the bridge is too short**: Musket only needs 1310-1434 of the 1405 tiles (1 of 5 died at the
  end, as the real fight did); Hellfire Arrows first is no better. 40 Grenades alone win with ~300 tiles to spare.
- **No Beenades: `weapons: [Grenade, Musket]`** wins 15/15 with the guard (time ~140-150 s, up to **1295 of the 1405
  tiles**: the margin is ~100 tiles, so the bridge must not be shorter). Musket only (6/10 over (d) and (d-IS)) and the bow
  first (1297-1396 tiles) run out of bridge. Ironskin takes ~50 off the damage and changes nothing else; Healing vs Lesser
  Healing Potions makes no difference here (quick heal at 0.75 drinks 1-1.4 per fight either way).
- **Own Grenades hurt the player** (vanilla: a Grenade's blast hits its thrower; Beenades don't): 1-5 hits in 19 of 25
  fights, one death at 75%. attack no longer throws a Grenade at anything within 10 tiles; the list's next weapon (the
  Musket) takes that shot instead (holding fire instead let the Hungry kill the player in 11 of 14 fights): 4 self-hits in
  15 fights since.
- **How many Beenades**: 19 (one Queen Bee's Bee Wax) won 5/5 with 420+ tiles to spare; 16 won 4/5. **19 Beenades + the
  40 Grenades** is as good as 32 Beenades.

### The third real fight: the silent Musket (2026-12)

Lost at 10% with the plan below (21 Beenades, 40 Grenades, 1212 Musket Balls, Ironskin): the Beenades and Grenades took
the wall to 21% in 46 s over 281 tiles, then the list switched to the Musket and **it never fired** (ammo stayed 1212,
the wall at 19% for 100+ s, ~950 tiles run); a fresh `attack` with the Musket fired at once, too late.

**Root cause**: the held-item lease. The Beenades/Grenades sat in the main inventory; holding them swapped them into
the held hotbar slot and parked the (held) Musket in their main slot. When they ran out, the Musket was found at that
main slot, and `Hold(slot)` reads a slot as "the item that was there before our swap": it answered "held" for the empty
stack in hand, every tick. The same mix-up threw **Grenades** whenever the 10-tile rule handed a close shot to the
Musket (53 own-Grenade hits in the real fight). The engine benchmarks never saw it: their thrown stacks were in the
hotbar (no swap). Attack and auto-defend now hold the weapon item wherever it is (`HeldItemLease.HoldItem`). Engine
scenario `141-attack-weapons-list-every-entry-fires` (thrown stacks in the main inventory, the Musket held, reserve_ammo
as in instance 0): before the fix Musket Balls unchanged (FAIL), after it every entry fires. The low uptime (24%) and
the dodges without a shot were this bug: uptime is 91-94% now.

Re-measured as instance 0 plays it (scenario `140` rows `r0`/`r21`: pad stacks so the thrown weapons are in the main
inventory, the Musket selected, reserve_ammo, Ironskin; 5 runs each):

| Flow | Kills | Kill time s | Bridge used | Damage | Musket Balls fired |
|---|---|---|---|---|---|
| `[Grenade ×40, Musket]` (no Beenades) | **5/5** | 136 | 1004-1112 | 294 | 164-198 |
| `[Beenade ×21, Grenade ×40, Musket]` | **5/5** | 93 | 691-820 | 245 | 75-106 |

**The doll throw**: a rock rib under the tip (x2676-2680, rows 2257-2259) caught the first two dolls. `check_bridge
{x1, x2, doll: "left"}` now checks the 6 columns past that end down to the lava and lists rock there (`doll.rock`, clear
false).

### Plan now (replaces step 5 below)

```json
set_reflexes {"reserve_ammo": ["Beenade", "Grenade"]}
drop_item {"item": "Guide Voodoo Doll", "direction": "left"}
attack {"target": "boss", "weapons": [{"weapon": "Beenade"}, {"weapon": "Grenade"}, {"weapon": "Musket", "ammo": "Musket Ball"}],
        "strategy": "auto", "kill_minions": true, "heal_below": 0.75, "retreat_below": 0, "arena": {"x1": 2682, "x2": 4087}}
wait_for_task {"timeout_s": 300}
```

`attack` right after the throw (the wall needs 1-3 s to appear: a "no boss is alive" then means wait 1 s and attack
again; once it is listed, attack accepts it out of view and stands ready). No second attack, no keep_distance. Carry
whatever Beenades there are (19+), the 40 Grenades and 300+ Musket Balls. **With 0 Beenades**: `weapons: [{weapon:
"Grenade"}, {weapon: "Musket", ammo: "Musket Ball"}]`, reserve_ammo ["Grenade"], Ironskin if there is one; the whole
1405-tile bridge may be needed (up to 1295 used).

Measured in test instance 1 with the character as it is after Queen Bee: 400 life, 18 defense (Ancient Gold Helmet,
Ancient Shadow Scalemail + Greaves), Shackle, Hermes Boots, Aglet, Cloud in a Bottle, Grappling Hook; Musket,
Platinum Bow, Bee Keeper, 32 Beenades, 11 Healing + 72 Lesser Healing Potions + 6 Bottled Honey; **no buff potion
drunk**. Scenarios `135`-`138`; the scene is scenario 40's (stone bridge 22 rows over a lava sea) inside a Lihzahrd
Brick frame. This section replaces the TL;DR above and "The plan for instance 0" below wherever they differ (those
were measured at 200 life without boots).

### The plan

1. **Buy 1000 Musket Balls** (Arms Dealer, 60 silver; 1775 with the 775 in stock). Nothing else is needed: no
   Hellstone, no Grenades (the 32 Beenades are enough), no potions to brew. Put the gold in a chest before going down
   (a death drops coins). Optional, only because the ingredients are in stock: one Ironskin (Bottled Water + Daybloom +
   Iron Ore at the Bottle) and the one Obsidian Skin, both drunk just before the doll is thrown.
2. **Bridge**: one row of **Stone Block, 1400 tiles**, `build_platforms {item: "Stone Block", clear_above: 6}` (6
   rows: room to jump; where the row runs through a ruined house or rock, 3 leaves a tunnel: see
   [The real bridge](#the-real-bridge-the-lost-fight-and-the-pre-fight-check)) in 7
   pieces of 200, a few tiles above the highest lava in the open Underworld air (lower is better: the Hungry reach
   less far), 3 free rows above it. **Start at the arrival point (the shaft's foot) and build toward the NEARER
   world edge** (left if you are left of the world's middle, x 4200): the last piece then ends at the summon spot, and
   the fight runs back toward the shaft. Before it: `set_reflexes {auto_defend: true, weapon: "Musket", ammo:
   "Musket Ball", quick_heal_threshold: 0.75}`, Grappling Hook equipped. One piece takes ~50-60 game s through open lava air with a few
   enemies (it builds running: ~6 tiles/s with nothing about; was ~105-120 s stopping every 3 tiles), longer where
   ash has to be tunnelled (~4 tiles/s of mining with the Nightmare Pickaxe), the whole build ~7-10 game minutes; 1400 Stone Block, no platforms; ~250-470 Musket Balls and 1-10 potions. With the Magic
   Mirror the build can be split over trips (heal at the Nurse, restock): it need not be one session.
3. **Guide Voodoo Doll**: stand on the finished bridge at least 40 tiles from either end with auto-defend on and
   `wait {seconds: 60}` in a loop, where the bridge crosses open lava (no rock within ~85 tiles; in rock hop the bridge
   in 300-tile moves with 45 s stops: playbooks/guide-voodoo-doll.md). Voodoo Demons are rare; over the bridge only stone is under one, so auto-defend
   shoots it (over lava it holds fire) and the doll falls onto the stone. When a recent event says
   `killed Voodoo Demon`: `pick_up_items {items: ["Guide Voodoo Doll"]}`. Budget **~8 game minutes per doll in the open, 20-60 where
   rock surrounds the bridge**, ~300 Musket Balls per doll, 60 damage a minute in the open: go home with the Mirror when
   potions or balls run low and come back. A Voodoo Demon seen during the build counts too.
4. **Check before the throw**: `check_bridge {x1, x2}` over the whole bridge says `clear` (the first real fight was
   lost to a house standing on the row); the Guide alive (`check_housing`), life full and no Potion Sickness, ≥ 300 Musket
   Balls, the 32 Beenades, 10+ healing potions, you on the bridge's **very last tile at the edge-side end**
   (`move_to` tolerance 0), the doll in a normal (not favorited) slot.
5. **Summon and fight** (three calls, the second right after the wall shows in `get_state`):

```json
drop_item {"item": "Guide Voodoo Doll", "direction": "left"}
attack {"target": "boss", "weapon": "Musket", "ammo": "Musket Ball", "strategy": "auto", "kill_minions": true,
        "heal_below": 0.75, "retreat_below": 0, "arena": {"x1": BRIDGE_LEFT, "x2": BRIDGE_RIGHT}}
wait_for_task {"timeout_s": 20}
attack {"target": "boss", "weapon": "Beenade", "strategy": "auto", "kill_minions": true,
        "heal_below": 0.75, "retreat_below": 0, "arena": {"x1": BRIDGE_LEFT, "x2": BRIDGE_RIGHT}}
wait_for_task {"timeout_s": 300}
```

   (`"direction": "right"` when the edge-side end is the right one.) The second attack replaces the first without a
   gap; when the Beenades are gone it goes on with the Musket by itself. Leave `keep_distance` at its default.
   If no wall shows within ~10 s of the throw: the doll landed on the bridge (`pick_up_items`, step onto the last
   tile, throw again) or the Guide is dead.

Why the Beenades come second: thrown at once they land in the lava beyond the bridge's end, where the wall still
is, and a Beenade that explodes in lava releases no bees (13 thrown at the start took 3% of the wall's life). After
~20 s you have run 80+ tiles and the wall is over the stone.

### What to expect

| Flow (doll thrown from the bridge's end) | Runs | Kills | Kill time s | Bridge used | Damage taken | Potions | Ammo |
|---|---|---|---|---|---|---|---|
| **Musket 20 s, then 32 Beenades, then Musket** | 15 | **15** | ~118 | ~870-1100 | 137-343 | 1-2 | ~195 balls, 32 Beenades |
| Musket 20 s, then 13 Beenades, then Musket | 14 | 14 | ~127 | ~900-1175 | 143-336 | 0-2 | ~220 balls |
| Musket only | 5 | 5 | 157 | 1200-1291 | 199-314 | 1-2 | 277 balls |
| 13 Beenades from the first second (wasted in the lava; the first `137` round) | 3 | 3 | ~150 | 1134-1174 | 195-380 | 1-2 | - |

Times and bridge used include the first 20 s (~110 tiles). So **32 Beenades are enough**: they are a bonus (40 s
and ~250 tiles of bridge), the Musket wins by itself; 13 would do nearly as well. Fight-only
benchmark (`135`, the wall summoned by dev over a bridge that also runs behind the player, 5 runs a row, natural
spawns off unless noted; kit then: 13 Beenades, 60 Lesser + 6 Honey, no Cloud in a Bottle):

| Variant | Kills | Kill time s | Bridge used | Damage taken | Potions | Ammo used |
|---|---|---|---|---|---|---|
| Musket, keep_distance 44 (default), kill_minions, heal 0.75 | 5/5 | 160 | 1209-1307 | 277 | 1.0 | 282 balls |
| the same, natural spawns on | 5/5 | 159 | 1117-1307 | 254 | 1.2 | 279 |
| keep_distance 36 / with spawns | 5/5, 5/5 | 149 / 156 | 1088-1192 / 1088-1348 | 249 / 296 | 1.0 / 1.6 | 264 / 276 |
| keep_distance 28 | 5/5 | 157 | 1113-1234 | 206 | 1.2 | 277 |
| **keep_distance 52** | **3/5** | 222 | 1691-1743 | 503 | 2.0 | 305 |
| kill_minions off | 5/5 | 154 | 1158-1234 | 388 | 1.8 | 269 |
| heal_below 0.5 / 0.9 | 5/5, 5/5 | 157 / 160 | 1125-1302 | 320 / 328 | 0.6 / 2.0 | 276 / 281 |
| strategy kite | 5/5 | 154 | 1105-1248 | 343 | 1.6 | 272 |
| + Ironskin / with spawns | 5/5, 5/5 | 156 / 163 | 1117-1306 | 195 / 205 | 0.4 / 1.0 | 276 / 287 |
| Platinum Bow: 87 Hellfire, 40 Jester's, then Musket | 5/5 | 176 | 1299-1459 | 286 | 1.4 | 127 arrows + 205 balls |
| 13 Beenades, then Musket (4 rows, two with spawns) | 18/18 | 122 | 880-1091 | 265 | 1.1 | 210 balls |
| 32 Beenades, then Musket (2 rows, one with spawns) | 10/10 | 106 | 783-1014 | 231 | 1.1 | 170 |
| 50 / 100 / 200 Beenades, then Musket | 5/5 each | 99 / 87 / 61 | 771-882 / 691-779 / 458-467 | 250 / 207 / 100 | 1.0 / 1.0 / 0.6 | 150 / 104 / 9 balls |
| **Bee Keeper** (melee) | **0/5** | - | - | died, wall at 93-100% | - | - |

- **The fight is safe with this kit**: every one of 137 fights was won with the Musket, a bow or Beenades at keep_distance 28-44
  (damage 140-480 of 400 life + 1-2 potions). Ironskin takes a quarter off the damage; heal settings and kite change
  nothing; kill_minions on saves ~100 damage. There is no eyes-or-mouth option: attack always shoots a visible eye
  (defense 0) before the mouth.
- **Never raise keep_distance**: at 52 the wall is off screen most of the time (2 of 5 lost at the bridge's end
  after 1740 tiles). **Never melee** (Bee Keeper: nothing hit).
- The bow is slower than the Musket even with Hellfire Arrows; the 8 Hellstone Bars are better kept (Molten Fury
  needs 15). More Beenades than 32 would need more Queen Bee kills (Bee Wax): not worth it.
- **Lava under the bridge**: no fight touched it (0 lava ticks), so Obsidian Skin changes nothing in the fight; it
  matters for the build (see below).
- **Bug fixed here**: with Hermes Boots the runner counted the wall at 17 mph (below 10% life) as "as fast as the
  player" and ran without stopping: 350 tiles ahead, out of sight, never shooting, to the bridge's end, where it died
  with the wall at 4-5% (2 of 3 fights before the fix, 1900 tiles used). `WallRunner.Plan` now takes the real top
  speed.

End to end (`137`: build 1400 tiles in 7 pieces over a lava sea with natural spawns and **no buff potion**, the
doll, the fight as above):

| Round | Runs | Builds finished | Whole run s | Damage (build + fight) | Potions | Musket Balls | Fight |
|---|---|---|---|---|---|---|---|
| **1400 tiles, today's kit, Musket then 32 Beenades** (merged feat/v1) | 5 | **5** | 800-915 | 825-1652 | 1-9 Healing | 432-604 | **5 kills**, ~117 s, ~900-990 tiles |
| 1300 tiles, the kit before (13 Beenades thrown at once, 60 Lesser + 6 Honey) | 5 | 4 | 870-960 | 1247-1889 | 5-10 | 614-742 | 3 kills, ~150 s; 1 throw brought no wall |

So **9 of 10 builds finished without any buff potion** (the death: knocked off into the lava sea by a Bone Serpent
in piece 4, 101 ticks in lava) and every fight that started was won (8 of 8).

Doll farm (`138`: waiting on the middle of a 400-tile bridge, auto-defend Musket, natural spawns, the Guide alive):
no doll in 5 × 10 minutes (347 kills), then 1, 3 and 2 dolls in three 30-minute runs: **6 dolls in ~140 game
minutes**. Damage 40-110 a minute (Demon Sickles first), ~30 Musket Balls a minute; one 30-minute run died at minute
29 with its 999 balls gone, so leave before that. No doll ever fell into the lava and no wall came. A Voodoo Demon
spawned over the bridge: 6 of 6 killed by auto-defend with the doll left on the stone.

Doll hunt methods (`151-doll-hunt-*`, generator `scripts/engine-test/gen-doll-hunt.py`, 3 × 30 game minutes each,
the Guide alive but 490 tiles away; `138` has him 20 tiles away): 1 kill in 78 is a Voodoo Demon (236 in 18 331 kills),
so the kills per minute decide. Over an open lava sea ~10 kills a minute standing, walking or hopping (**8-9 minutes
per doll**, ~300 Musket Balls per doll); with rock around the bridge (ceiling, islands, closed caves: enemies spawn
where they can't reach the player and fill the mob cap) 0.6-1.7 standing, 3.6-3.9 walking, 4.4 hopping 300 tiles with
45 s stops (**18-130 minutes per doll**), 7.2 walking with a Battle Potion. Water Candle +30%, Battle Potion +75%,
both ×2.1 but every run with both died. The real hunts (30 Demons in 45 minutes, ~12 balls a minute) match the rock
numbers. Table and method: [playbooks/guide-voodoo-doll.md](../playbooks/guide-voodoo-doll.md).

### Risks

- **The fight can't be left**: Horrified within 120 tiles of the wall; leaving the Underworld or falling 2.5 tiles
  behind it means The Tongue (pulled into the mouth); a Magic Mirror or Recall Potion kills ("tried to escape") or
  is pulled back, and `use_item` refuses them. At the world's edge the wall despawns and kills every Horrified
  player: with 1400 tiles of bridge the fight is over long before.
- **The end of the bridge**: when it runs out the wall is on you within ~10 s (50 a touch plus the Hungry). 1400
  tiles leave 400+ in reserve with the Beenades and ~100 with the Musket alone.
- **Losing costs the doll**, i.e. another 30-60 minutes of waiting for a Voodoo Demon. The Guide dies at the summon
  whatever happens (not because you die) and comes back by day once the wall is gone; half the carried coins drop.
- **The build** is where deaths happen, and they are cheap (respawn, Mirror, walk back; the bridge stays, the doll
  isn't thrown yet): see the table. A knock-off into a lava sea is deadly without Obsidian Skin; the Grappling Hook
  reflex pulls back onto the bridge when it is within reach.
- **A throw that brings no wall**: 2 of ~45 scenario throws (both with natural spawns on; not reproduced in 16 more).
  Check `get_state` after the throw as in step 5.
- The real Underworld's shape is unknown: over ash instead of a lava sea the build is much safer than measured here.

## The real bridge: the lost fight and the pre-fight check

Instance 0's first attempt was lost in 42 s, and the reason was the bridge, not the kit. The fair-vision tiles of the
bridge's west end (x2670-2960) are the fixture `mod/Core.Tests/Fixtures/RealTerrain/wof_bridge_tip_real.txt`;
`scripts/engine-test/gen-wof-real-bridge.mjs` rebuilds it in a Lihzahrd Brick shell at the real depth (scenarios
`139-wof-real-bridge*`: the same doll throw at the tip (2683,2251), the same calls, the exact kit, natural spawns on).
Not in the fixture and so assumed: an ash ceiling 4 rows above the fixture's top row, a lava sea under and west of
it, a plain stone bridge east of x2960.

**What happened** (the engine run reproduces the real death hit for hit: The Hungry at (2839-2840,2251), the wall's
41, "environment" 41, lava 71 at (2854-2861,2260), dead under the bridge after ~42 s; 5 of 5 runs):

1. **A ruined house stands ON the bridge row at x2829-2853**: its roof is row 2248 (3 free rows under it: no jump),
   and at **x2842 a solid column fills rows 2249-2251** (protected: probably a door). The run stopped flush against
   it at x2840 with the wall 50 tiles behind; nothing in the runner knew a way round, and the wall arrived 9 s later.
   `move_to` had crossed the same spot over the roof on every earlier trip, so nobody noticed.
2. **The lava was The Tongue, not knockback**: once the wall passes you, The Tongue drags you through the blocks to
   its mouth, here under the bridge into the pool at x2854-2870 ("environment" hits are The Tongue's). The hook
   reflex pulled the player out twice; it cannot win against the wall.
3. **Almost no damage** (real: 7970/8000 after 40 s; engine: 91-95% left, and 100% for 25-35 s when the attack starts
   8 s late as it did in the real fight, where the first `attack` failed "no boss is alive"): the wall's mouth sits at
   the bridge row's height here (a low ceiling, the sea below), so the shots travel along the row, and **everything
   standing on the row hides the wall**: the first house's walls (x2757-2780), single blocks at x2788, 2844, 2862,
   2884, 2948. East of the fixture, on the plain bridge, the same runs dealt ~50 damage a second.
4. A dodge jump inside the first house went up through the platforms in its ceiling (x2761-2763) into the room above,
   closed doors either side: the run bounced there until the wall came (engine, some runs).

**Why the bridge was like that**: `build_platforms` cleared the corridor only in the columns it built past. Where the
row already existed (a house's floor, natural rock) there was nothing to build and nothing was cleared; a finished row
was even refused ("nothing to build"); protected tiles were only counted (`protectedAbove`), and `clear_above 3`
never reaches a roof 4 rows up.

**Fixed in the code**

- `check_bridge {x1, x2, y?}` (Core `BridgeCheck`): walls, single blocks, low ceilings (fewer than 6 free rows), gaps,
  platform floors, with `protected` / `object` marks, over the whole arena from the tiles seen so far. `attack` runs
  the same check at the fight's start (recent event `attack: BRIDGE row ...`).
- `attack` on the Wall of Flesh: something the run cannot pass within 30 tiles ahead is walked round at once, however
  far the wall still is (dug through or climbed over: progress `OBSTACLE on the bridge row`), and so is a run that
  makes no headway for 40 ticks; no dodge jump under a roof or under platforms.
- `build_platforms clear_above` goes up to **6** rows, accepts a row that already exists, makes one more pass over the
  whole span when the row is done, and reports what it could not clear (`result.corridorLeft`, reason `CORRIDOR NOT
  CLEAR: ... protected at x2842 (3)`). Engine (`139-wof-real-bridge-build-sweep`): one call pair over x2682-2960 with
  `clear_above: 6` took 56 game s and left `check_bridge` clear.

**Measured on the real shape** (5 runs a row, natural spawns on, no buff potion unless noted; arena x2682-4087):

| Bridge | Code | Flow | Kills | Kill time s | Bridge used | Damage taken |
|---|---|---|---|---|---|---|
| as it was | before | Musket at once (the real calls) | **0/5**, dead after 41-42 s at x2840 | - | 167-179 | 303-477 |
| as it was | fixed | Musket at once | 0/5: past the houses every time, but the bridge ends (9-15% left after 212-223 s) | - | 1431-1464 | 516-884 |
| as it was | fixed | **Musket 20 s, then 32 Beenades** | **4/5** (the loss: dead at 98 s, wall at 4%) | 118 | 854-987 | 226-384 |
| as it was | fixed | the same + Obsidian Skin | 5/5 | 115 | 706-1065 | 242-495 |
| as it was | fixed | the same, attack 8 s late | 5/5 | 107 | 703-968 | 223-311 |
| **repaired** | fixed | **Musket 20 s, then 32 Beenades** | **5/5** | 108 | 843-1019 | 355-588 |
| repaired | fixed | the same + Obsidian Skin | 5/5 | 101 | 764-959 | 222-431 |
| repaired | fixed | the same, attack 8 s late | 5/5 | 113 | 856-1088 | 237-621 |
| repaired | fixed | Musket at once, no Beenades | 1/5: the bridge ends at 3-9% left (before the fix 2/5) | 201 | 1405-1466 | 471-852 |

- **The Beenades are not optional on this bridge**: with the Musket alone a kill takes ~200 s here (157 s on the clean
  test bridge; probably the low ceiling: more shots go into The Hungry) and 1405 tiles are not enough. Musket 20 s, then
  Beenades: 29 of 30 with the fixed code, repaired or not.
- **Obsidian Skin: not worth brewing for the fight** (10/10 with, 9/10 without; damage the same). The lava only comes
  after the wall has caught you, and then The Tongue kills anyway. Drink it only if it is lying around.
- **The first 5 seconds**: throw at the tip, then `attack` the moment `get_state` lists the wall. Starting 40-60 tiles
  east is what the runner does by itself (it runs whenever the wall's front is under ~50 tiles away), and an attack
  that starts 8 s late lost nothing (10/10). A failed first call ("no boss is alive": the doll takes 1-3 s to reach
  the lava) just means: `wait {seconds: 1}`, attack again.
- With the repairs the fight is as good as on the clean bridge; without them the fixed runner gets through, but every
  second spent digging at x2842 is the wall's. **Repair first.**

**Pre-fight checklist** (before the doll is thrown)

1. Walk the bridge once end to end, then `check_bridge {x1: 2682, x2: 4087, y: 2251, doll: "left"}` until `clear` is true (`blocked`
   false is the minimum). Only seen tiles count (`unseenColumns`).
2. Repair what it lists. For this bridge (from the fixture; the east part was not in it, the check will list it):
   - the house on the row: `mine_area {x1: 2826, y1: 2244, x2: 2856, y2: 2251}` (roof row 2248, pillars at x2829 and
     x2842, the block at (2844,2251)); the column **x2842, y2249-2251 is protected**: `inspect {x: 2842, y: 2250}`; a
     door: `door {x: 2842, y: 2250, action: "open"}` and mine its frame blocks (2842,2248) and (2842,2252), then
     re-place the row tile; furniture: remove it by hand;
   - the first house: `mine_area {x1: 2755, y1: 2244, x2: 2783, y2: 2251}` (its floor/roof row 2248 with the platforms
     at x2761-2763 and 2773-2775, the doors on top at x2757 and x2766);
   - single blocks on the row: `mine {x, y: 2251}` at x2788, 2862, 2884, 2948; pillars ending over the row at x2909,
     2923, 2934: `mine_area {x1, y1: 2244, x2, y2: 2248}` each;
   - the hole at (2933,2252) and the half block at (2785,2252): `place` a Stone Block (mine the half block first);
   - or in one go per 200 tiles: `build_platforms {x1, x2, y: 2252, item: "Stone Block", clear_above: 6}` over the
     finished row (it only sweeps), then read `corridorLeft`.
3. The checks of step 4 below (Guide alive, life full, ammo, the Beenades, standing on the last tile).
4. `drop_item`, then `attack` with the **Musket**, 20 s later `attack` with **weapon Beenade** (step 5 below).

## The boss (Classic, 1.4.4)

Wiki ([Wall of Flesh](https://terraria.wiki.gg/wiki/Wall_of_Flesh), [The Hungry](https://terraria.wiki.gg/wiki/The_Hungry),
[Guide Voodoo Doll](https://terraria.wiki.gg/wiki/Guide_Voodoo_Doll)) and what the engine showed (`dev_npcs` samples):

- **8000 life** shared by the mouth (defense 12, 7.5x7.5 tiles) and two eyes (**defense 0**, 7.5x7.5, 17.5 tiles
  above and below the mouth, `realLife` = the mouth). Only these can be hurt.
- **Summon**: a Guide Voodoo Doll destroyed by lava in the Underworld while the Guide lives (he dies). The doll drops
  100% from **Voodoo Demons** (Underworld). Killed over lava, its doll falls in and summons the wall at once. Verified
  in the engine: `drop_item` with `direction` from the end of the bridge put the doll in the lava, the wall spawned
  71 tiles further toward the world's edge, the Guide died.
- **Movement**: it spawns 70+ tiles from you on the side nearer the world's edge (the doll's x vs the world's middle;
  x = 4196 < 4200 here: it came from the left) and sweeps toward the middle. Measured 0.094 tiles/tick (5.6 tiles/s)
  at full life, 0.109 below 75%, 0.134 below 50% (the wiki's 8/9/11/14/17 mph: up to ~3.3 px/tick below 10%, faster
  than the player's 3 px/tick run). It never stops or turns; at the world's edge it despawns and kills you.
- **The wall itself** fills the Underworld top to bottom: touching it is 50 damage (38 through 23 defense) and knocks
  you ahead. 2.5 tiles behind it, or leaving the Underworld: **The Tongue** pulls you into the mouth (in a test the
  pull then dropped the player for 185 fall damage). There is no getting past it.
- Its **mouth stays at a fixed height** set by the Underworld around it (45 tiles below the Underworld's top in the
  test box, whatever the bridge height or a roof over the bridge).
- **The Hungry** (240 life, contact 30/45/60 as the wall loses life) hang on tethers along the wall. Their horizontal
  reach depends on how far the bridge is from the mouth's height: with the bridge 45 tiles below the mouth they
  reached ~24 tiles ahead of the front edge; with the bridge at the mouth's height ~40-50. Hurt ones detach (Hungry II,
  80 life) and fly at you. They did about a third of all damage.
- **Eye lasers** 22-30 (8-18 through the armor), aimed at you, faster and more frequent at low life: the other third.
  **Leeches** (worms from the mouth) a little.
- **Underworld spawns** keep coming during the fight and the build: Demons (sickles 28-40 through the armor, through
  blocks), Fire Imps (burning spheres), Hellbats, Lava Slimes, Bone Serpents, Voodoo Demons, Tortured Souls.
- A **roof** over the bridge (a stone row 6 above it) blocked everything: no laser hit the player, but no shot reached
  the wall either (0 damage dealt in 250 s): useless.

## What the mod does for it

- **attack, target "boss"** recognises the Wall of Flesh (`WallRunner`, Core, unit-tested + `WallOfFleshSim`):
  keep `keep_distance` (default **44**) tiles between the wall's front edge and the player's centre, plus a second of
  the wall's travel (so a faster wall is run from sooner); run away along the bridge when the gap is below that,
  stand and shoot once it is 8 tiles wider, run all the time once the wall is as fast as the player. `kite` walks back
  toward the wall instead of standing (never a standing target; benchmarked: no better). Evasion (Hungry, leeches,
  lasers, other hostiles) may jump or step away but never toward the wall, and while running a dodge never stops
  the run. `hold` never moves (the wall runs it over).
- **Aim**: an eye in line of sight (defense 0) before the mouth (`WallTarget`); the wall's motion is led over the whole
  flight (the eyes report no velocity of their own); fire range 80 tiles.
- **Fair vision**: the wall counts as seen while its columns are on screen (its flesh spans the Underworld top to
  bottom, so the mouth may be off screen above). Out of sight its last sighting is carried along its motion (it never
  stops). The default arena scans 1500 tiles each way; `arena` takes up to 3000 wide, `keep_distance` up to 60.
- **Ballistics** (Core, all fights): each own projectile type's launch speed and fall are learnt from its flight; the
  lead uses the real speed and the aim is raised by the drop over the flight. Wooden arrows went from 0 damage
  (every arrow fell short at 40+ tiles) to ~50% of the wall's life; bows are still much weaker than the Musket here.
- **Progress**: `wall 44 tiles behind, moving right, 812 tiles of bridge left, RUNNING ahead of it, shooting an eye`,
  `END OF THE BRIDGE`; result `travelledTiles`.
- **Summon**: `drop_item` takes `direction` (left/right): turns and throws like the throw key (4 px/tick ahead,
  2 up), so the doll lands a few tiles ahead, in the lava past the bridge's end.
- **Voodoo Demon guard**: attack and auto-defend hold fire at a Voodoo Demon while lava (or unknown) is the first
  thing under it or under any column within 4 tiles of it (the doll drops with some sideways speed; an end-to-end test
  shot one near the bridge's start and the wall came out of the lava mid-build) and the Guide lives (`VoodooGuard`).
  Progress says `HOLDING FIRE`; kill it once it is over wide solid ground, then `pick_up_items`.
- **Building over lava** (build_platforms, `BridgeTip`): over lava or a deadly drop the stand always keeps one finished
  tile between the body and the tile being placed: the player never stands on the bridge's newest tile (a knockback
  there went straight into the lava). Auto-defend pauses the build to shoot what comes in reach, **shoots shooters
  (Demons, Voodoo Demons, Fire Imps) first and from 40 tiles** (25 for the rest), **dodges incoming projectiles**
  (sickles, burning spheres: they now engage the defence too) and, near the tip, a coming shot backs the player off the
  edge like a nearby hostile does (`RimGuard`).
- **Hot blocks in walks** (Pathfinder): without fire immunity (`fireWalk`: Obsidian Skull, Obsidian Skin) every
  position touching Hellstone or Meteorite costs extra (`HotTouchPenalty`), so walks tunnel through ash or detour
  instead of walking a hellstone hill (engine scenario 58: 57 life burnt walking over before, 0 now).
- **Building running** (`BridgeRun`, single row, default `run: true`): the player keeps moving along the row with the
  cursor on the front tile and places a block every item use, the way a player bridges (it used to walk to a stand,
  stop, place ~3 tiles, walk again: 72 game s per 200 tiles with nothing about, now 33). Over danger the body never
  goes past BridgeTip's margin and trails the front by as much as reach allows (~3.5 tiles back). clear_above mines
  the corridor ahead in the same flow (pickaxe reach, hand swaps batched). No walk of build_platforms builds in the
  rows above a single row any more (the user saw blocks "placed too high, then destroyed"): result `misplaced`
  counts our blocks found above the row (0 in every scenario), a play metric flags it. `run: false` = the old way.
- **build_platforms `clear_above N`** (`BridgeCorridor`, single row): before building each column it mines the known
  blocks in the N rows above the row (an ash hill becomes a tunnel instead of a climb) and replaces hot row tiles
  (hellstone, burns without fire immunity) with the item. Result `tunnelMined`, `protectedAbove`.
- `get_boss_info {boss: "wof"}` has the facts and the plan in short.
- Dev (test instances only): `dev_npcs` truth probe, `dev_setup life_max`, engine-test `anchor.above_bottom` and
  `terrain` (any size).

## Benchmarks

Every run: the real loadout (Musket + 560 Musket Balls, Platinum Bow + Jester's / Wooden Arrows, 22 Lesser + 4
Healing Potions, Wood Helmet, Ancient Shadow Scalemail + Greaves, Shackle: 15 defense), 200 max life, Ironskin drunk
(use_item), natural Underworld spawns on. The bridge: one row of Stone Block 1520 long, 1 tall, 22 tiles over a lava
sea (14 deep), at the bottom of the Underworld in a box cleared 107 rows high; the mouth ended up 45 tiles above the
bridge. The wall is summoned (dev_setup, the same `NPC.SpawnWOF` as the doll) at the bridge's left end, 120 tiles
from its start; `attack target "boss", retreat_below 0, arena {bridge}` once it is on screen, up to 420 s. 3 runs
per row. Time = mean kill time (kills), damage = mean life lost (healing not subtracted), travelled = bridge used.

Final rounds (v3/v4: current code; `kill_minions` = shoot Hungry II, Leeches, imps, bats about to reach you first):

| Variant | Runs | Kills | Deaths | Kill time s | Damage | Hits | Potions | Boss life left % |
|---|---|---|---|---|---|---|---|---|
| **musket auto k44 heal 0.75 kill_minions** (4 rows pooled) | 12 | **11** | 1 | 156 | 151 | 11 | 1.2 | 4 |
| musket auto k44 heal 0.75 (2 rows pooled) | 6 | 3 | 3 | 152 | 285 | 18 | 1.8 | 16 |
| musket auto k44 heal 0.75 + Regeneration | 3 | 2 | 1 | 150 | 273 | 18 | 1.0 | 13 |
| musket auto k36 heal 0.5 | 3 | 1 | 2 | 158 | 462 | 29 | 1.7 | 10 |
| bow Jester's auto k44 heal 0.75 + Archery | 3 | 0 | 3 | - | 372 | 23 | 2.0 | 25 |
| Wood Platform bridge, musket auto k44 heal 0.75 | 3 | 0 | 3 | - | 356 | 20 | 1.7 | 28 |

The kill_minions runs: damage 40-338 per fight, mostly eye lasers; the one death came at 91 s from Fire Imps'
burning spheres plus lasers. Travelled 1097-1230 tiles per kill.

Earlier rounds (same scene; v1 = before the ballistics and the 44 default; v2 = with them):

| Variant | Runs | Kills | Deaths | Kill time s | Damage | Potions | Boss life left % |
|---|---|---|---|---|---|---|---|
| v1 musket auto k36 heal 0.5 | 3 | 1 | 2 | 149 | 357 | 1.0 | 14 |
| v1 musket auto k28 heal 0.5 | 3 | 1 | 2 | 154 | 415 | 1.7 | 18 |
| v1 musket auto k44 heal 0.5 | 3 | 2 | 1 | 168 | 269 | 1.3 | 10 |
| v1 bow Jester's auto k36 | 3 | 0 | 3 | - | 272 | 1.0 | 46 |
| v1 bow Wooden auto k36 (no ballistics) | 3 | 0 | 3 | - | 270 | 1.0 | 100 |
| v2 musket auto k36 heal 0.5 | 3 | 2 | 1 | 156 | 313 | 1.7 | 21 |
| v2 musket kite k36 | 3 | 2 | 1 | 156 | 393 | 1.7 | 8 |
| v2 musket kite k44 | 3 | 1 | 2 | 148 | 336 | 1.3 | 30 |
| **v2 musket auto k44 heal 0.75** | 3 | **3** | 0 | 151 | 315 | 2.0 | 0 |
| v2 bow Wooden auto k36 (ballistics) | 3 | 0 | 3 | - | 435 | 2.0 | 47 |
| v2 bow Jester's kite k40 | 3 | 0 | 3 | - | 328 | 1.3 | 46 |

Other measurements:

- One-off probes (fight.mjs): bridge at the mouth's height, musket k44: died at 7% (15 Hungry hits: they reach much
  farther there). Roof 6 above the bridge: 0 damage either way.
- `42-hellbridge-build-over-lava` (before this round): build_platforms Stone Block `clear_above 3`, 200 tiles from an
  ash shore out over lava, tunnelling a 9-wide ash hill, auto-defend with the Musket, no armor/Ironskin in the scene,
  6 runs: 4 built it in 80-130 game s, 2 died (Demon sickles and Hellbats; one knocked off the bridge's tip into the
  lava).

<a id="weapons"></a>Weapons (`43-wall-of-flesh-weapons`, same scene as 40, kill_minions, heal 0.75, 3 runs each):

| Weapon + ammo | Kills | Deaths | Kill time s | Damage | Hits | Potions | Bridge used |
|---|---|---|---|---|---|---|---|
| Musket + Musket Ball (control) | 3 | 0 | 161 | 136 | 10 | 1.0 | 1187-1223 |
| Musket + Meteor Shot | 3 | 0 | 132 | 211 | 13 | 1.7 | 908-1057 |
| Platinum Bow + Hellfire Arrows | 2 | 1 | 187 | 195 | 13 | 1.0 | 1399-1446 (the death: off the end at 1%) |
| **Molten Fury + Hellfire Arrows** | **3** | 0 | **94** | **78** | 7 | 0.7 | **666-686** |
| Molten Fury + Jester's Arrows | 1 | 2 | 89 | 285 | 17 | 1.7 | 671-1401 |

Wood Platform bridge (`41`, this round, 3 runs each): musket heal 0.75: 2 kills, 1 death (151 s, 298 damage);
+ kill_minions: 2 kills, 1 death (175 s, 231 damage; 1329-1449 tiles used, the death ran off the 1400-tile end at 3%).
Eye lasers are the main source (10-16 hits vs 5-9 on stone): they come up through the platforms.

Building the bridge (`42-hellbridge-build-over-lava`, `47-hellbridge-build-buffs`, `48-hellbridge-build-molten`):
build_platforms Stone Block `clear_above 3`, 200 tiles from an ash shore out over a lava sea 21 rows below, through a
9-wide ash hill capped with Hellstone, natural spawns, the real loadout (200 life, 15 defense, Ironskin, 22 Lesser + 4
Healing, quick heal 0.75, auto-defend Musket). Current code (tip margin, shooters first from 40 tiles, shot dodging,
Voodoo Demons near lava never targeted), 3 runs a row unless noted:

| Variant | Runs | Deaths | Build time s | Damage | Hits | Potions |
|---|---|---|---|---|---|---|
| **plan: Obsidian Skin** (4 rows pooled) | 12 | **0** | 129-197 | 247 (67-389) | 12 | 2.0 |
| plan without Obsidian Skin (3 rows pooled) | 9 | 2 | 118-189 | 231 | 9 | 1.4 |
| **plan + Calm** (Calming Potion) | 3 | 0 | **98-118** | **66** | 2.3 | 1.0 |
| plan + Regeneration | 3 | 0 | 118-170 | 220 | 8.3 | 1.3 |
| plan in Molten armour | 3 | 0 | 104-160 | 174 | 10.3 | 1.7 |

Building running (`BridgeRun`, wt/bridgerun; times are whole scenarios, ~2 s of set-up included; the old way is
the same build with `run: false`, measured in the same session):

| Scene (200 tiles, Stone Block, clear_above 3) | Runs | Running | Old (stop and place) |
|---|---|---|---|
| `143-bridge-speed-open`: open lava air, no spawns | 3+3 | **35 s** (~6 tiles/s: the item's use time) | 74 s (2.7 tiles/s) |
| `143-bridge-speed-rock`: 120-wide ash ceiling, 360 tiles to mine | 3+3 | **126-129 s** (mining-bound) | 164 s |
| `144-bridge-uneven-ash`: hills, shelf, hellstone, lower shore | 3+3 | **55 s** | 90 s |
| `42` A/B (natural spawns, plan loadout): finished pieces | 7+6 | **50-61 s** | 99-124 s |
| `42` A/B: knocked off into the lava (deaths) | 10+10 | 3 (2) | 4 (2) |
| `46` end to end (7 pieces, Calm, hook): walls killed / knocked off in a piece | 6+4 | 2 / 4 | 2 / 2 |

Misplaced blocks (ours above the row): 0 in every run of every scene. Running straight up to the stop line (one
finished tile ahead of the body) was knocked off more often (4 deaths in 6 in one batch); trailing the front by as
much as reach allows brought it back to the old way's rate. Knock-offs are Demon sickles and Bone Serpents either way;
this session's spawns knocked the old way off far more often than the earlier rounds above (46: 2 of 4 runs), so the
knock-off rate, not the build speed, is now what limits the hellbridge.

Tried on the way: no margin (stand on the newest tile; before this round): 2 deaths in 6; a 2-tile margin: 2 in 6 and 50%
slower; holding back 10 tiles from the tip while anything was about: 5 of 5 died (2.5 times slower, the damage keeps
coming); before Voodoo Demons near lava were dropped as targets, the defence aimed at held-fire demons: 3 deaths in 6.
Calm cut the damage to a third and the build time by a third: the strongest single addition.

End to end (`46-wall-of-flesh-end-to-end`, 6 runs): an ash pillar on the middle side, 7 × build_platforms 200 Stone
Block toward the edge over a lava sea 22 rows below (Ironskin + Obsidian Skin drunk before each piece, auto-defend
Musket, quick heal 0.75), then the Guide (spawned) and the doll thrown off the bridge's end, attack boss Musket
kill_minions heal 0.75:

| Run | Build | Build damage | Heals | Fight |
|---|---|---|---|---|
| 1 | died in piece 3 (392 s) | 662 | 5 | - |
| 2 | died in piece 3 (355 s) | 604 | 6 | - |
| 3 | 7/7 (1066 s) | 1062 | 10 | **killed** in 149 s, 1136 tiles, 116 damage |
| 4 | 7/7 (1110 s) | 1275 | 11 | **killed** in 149 s, 1119 tiles, 72 damage |
| 5 | 7/7 (1069 s) | 955 | 10 | **killed** in 141 s, 1040 tiles, 76 damage |
| 6 | died after piece 1 (121 s, drinking between pieces) | 257 | 1 | - |

Then the same with a **Calming Potion** drunk before every piece (`plan + Calming`, 6 runs before the feat/v1 merge):
**6 kills, 0 deaths**. After the merge (same scenario, 8 runs): **5 kills**; the other 3 were knocked off the tip into
the lava mid-build (alive with Obsidian Skin, stuck at the sea's bottom), so 11 of 14 overall.

Knock-off rounds (8 runs each, plan + Calming; a run stops before the doll unless every piece and the walk to the
bridge's end succeeded):

| Code | Kills | Knocked off | Died | Notes |
|---|---|---|---|---|
| unattachable rows fail, UnderFire retreat never toward a rim, lava-escape walk | 4 | 3 | 1 | 2 of the 3 knock-offs right after UnderFire's blind fire took the controls at the tip |
| + `tip_guard` (a block above the newest tile) | 1 of 3 | 2 of 3 | 0 | stopped after 3: the build took ~2.3x as long (1750 s, ~1260 damage, 11-14 potions) and the knockback still carried over the 1-tile guard |
| **+ no UnderFire near a fatal drop** (rim back-off first) | **6** | 2 | **0** | both knock-offs by Tortured Souls (contact hits from an NPC that can't be hurt, through blocks) in piece 2 |

| + **Grappling Hook** equipped, grapple-rescue reflex (Hardmode test world, as all rounds above) | 4 | **0** | 3 + 1 | 1 summon failed (no wall after the throw; its doll then summoned the wall into the next run's build: that run died, fixed in the runner); 1 grapple rescue during a build worked; 2 deaths in the fight at 1-3% |
| same, **pre-Hardmode** world (`hardmode: false`, as the real fight) | 5 | **0** | 3 | every build completed (0 knock-offs, 0 build deaths); 3 deaths in the fight at 4%, 9%, 34% (The Hungry and eye lasers, then the wall) |

**The test world had been in Hardmode** since the first engine kill of the wall (killing it starts Hardmode in that
throwaway world), so every round above ran with Hardmode spawns: the **Tortured Soul** is a Hardmode-only Underworld
enemy (wiki: 400 life, 14 contact damage, killable; checked in the engine: attack killed one), the source of the last
knock-offs. The real fight is pre-Hardmode: the WoF scenarios now set `hardmode: false`.

So with the current code (Grappling Hook, pre-Hardmode) **5 of 8, none of them lost in the build**; overall 26 of 38.
The fight itself, over every round with Calm: 30 of 35 won (~86%, the original fight benchmark was 11 of 12). Climbing back out was tried and
can't work in a lava sea: **vanilla never places a block into lava** (checked: "the game refused"), so no pillar; the
lava-escape reflex only wades along the bottom and jumps out where a shore or ledge is in reach. A 2-high wall at the
tip would stop the knockback but would make the build ~3x slower (more time under fire): not tried.

| Run | Build damage | Heals | Fight |
|---|---|---|---|
| 1 | 660 | 7 | killed, 147 s, 1084 tiles, 123 damage |
| 2 | 571 | 6 | killed, 157 s, 1171 tiles, 132 damage |
| 3 | 358 | 1 | killed, 158 s, 1183 tiles, 149 damage |
| 4 | 808 | 7 | killed, 146 s, 1103 tiles, 106 damage |
| 5 | 483 | 4 | killed, 161 s, 1209 tiles, 111 damage |
| 6 | 755 | 8 | killed, 155 s, 1173 tiles, 79 damage |

Whole runs (build + summon + fight) took 916-995 game s; 570-680 Musket Balls used in all.

Earlier tries of the same: building from the edge side and walking the 1400 tiles back died to Bone Serpents on the
walk; 600 Musket Balls ran out before the fight (the build used ~650); a Voodoo Demon shot near the bridge's start
summoned the wall mid-build (now held: `VoodooGuard` spread).

Reading it:

- **kill_minions on.** Shooting what is about to reach you (Hungry II, Leeches, imps, bats) before the wall halved
  the damage and removed almost all deaths; the wall still died as fast.
- **Musket, not the bow.** The Musket (no drop, 38 damage, eyes at defense 0) killed in ~150 s; every bow run died
  with the wall at ~45-50%: arrows at 40-60 tiles are slow and (wooden) fall.
- **Healing is the limit.** Potion sickness allows one potion a minute; with heal_below 0.5 the first potion comes
  late and the fight gets 1-2. heal_below 0.75 drinks as soon as ~50 life is missing, so the clock restarts sooner:
  2-3 potions per fight, and the deaths went away in that variant.
- Damage taken is ~2-3 per second all fight: a third Hungry, a third lasers, the rest Underworld spawns. 200 life +
  ~300 healing barely covers 150 s. More defense helps every hit (Molten armor would add ~10 over the current set).
- Keeping 44 tiles beat 28 and 36 (fewer Hungry hits); kite (never standing) didn't help. Identical settings varied a
  lot between rounds (0/3 then 3/3): read rows of 3 as rough.
- A Wood Platform bridge is worse, not hopeless: 4 of 6 this round (0 of 3 before): eye lasers from below pass through
  it (a stone bridge blocks them), kills are ~25 s slower and use ~200 more tiles. attack's progress now says
  `ON PLATFORMS`. Build of Stone Block.
- The bridge used was 1090-1190 tiles per kill, plus ~70 from the summon spot to where the fight settles: **build
  1400** for slack (a slower kill uses more).

## The plan for instance 0

Fair play throughout: the real character finds, digs and builds everything itself; nothing here says where anything
is in the real Underworld.

1. **Gear and potions** (before going down): best is the **Molten Fury + Hellfire Arrows** (Hellstone trip, gear
   plan: 94 s kills, ~680 tiles of bridge); else the Musket with **1000+ Musket Balls** (1500 without Calm: the build's auto-defend used
   ~650, the fight ~250; buy from the Arms Dealer; Meteor Shot is faster if there is a meteorite). **20+ Lesser + every
   Healing Potion**, **Ironskin**, **Obsidian Skin** and a **Calming Potion** (fewer spawns: a third of the build's
   damage; check its recipe with `list_recipes`) for every 200-tile piece (7 of each for 1400 tiles: ~110-150 s a
   piece), **Regeneration** if possible, **Molten armour** first if the Hellstone is there (fewer hits per piece).
   ~1500 Stone Block (1400 bridge + spare); torches are optional (the Underworld is lit by its lava). A **Grappling
   Hook** (Hook + 3 Chain at an Anvil), equipped (`equip {item: "Grappling Hook"}`): the grapple reflex pulls you back
   onto the bridge when a knockback throws you off it.
2. **The Guide must be alive**: `check_housing` lists him as a resident. Don't summon at night if he is dead (he only
   respawns by day).
3. **Get down**: a hellevator near spawn (`explore {direction: "down"}` repeatedly, or mine a shaft), to the
   Underworld (`get_state.layer` = underworld, below y ≈ 2200 in this 2400-tall world). Note the world is 8400 wide;
   its middle is x = 4200.
4. **Which way**: the wall comes from the side nearer the world's edge and moves toward the middle. Summon at the
   end of the bridge nearer the edge; the bridge runs from there **toward the middle**. **Build it from the middle side
   toward the edge** (from the foot of the shaft), so the last piece ends at the summon spot: in the engine, building
   the other way and walking the 1400 tiles back died to Bone Serpents on the walk. With the shaft near spawn (x ≈
   4196, just left of the middle): start at the shaft's x + ~1300 or at the shaft itself and build **left**, ending
   ~100+ tiles left of the middle. The doll's x must be on the edge side of 4200, and the bridge must have 1400 tiles
   (1000 with the Molten Fury) toward the middle.
5. **Find the row**: low in the open Underworld air, a few tiles above the highest lava there (lava sea surface),
   where `get_map` shows open space. Lower is better: the mouth stays near the middle of the open space and the Hungry
   reach less far the farther the bridge is below it. Kill Voodoo Demons over ground when one comes (attack holds fire
   over lava); `pick_up_items` the Guide Voodoo Doll. Keep it in a normal slot (not favorited, `drop_item` refuses).
6. **Build** in pieces of 200, standing on the last piece, y = the row under your feet. First
   `set_reflexes {auto_defend: true, weapon: "Musket", quick_heal_threshold: 0.75}`, and before every piece drink
   Ironskin, Obsidian Skin and Calming (`use_item`):

```json
build_platforms {"x1": X-199, "x2": X, "y": ROW, "item": "Stone Block", "clear_above": 3}
```

   then `wait_for_task {timeout_s: 300}`, check `get_state` (life, buffs, potions left) and the result (`skipped`:
   occupied tiles are terrain on the row, fine if flat; `protectedAbove`: something protected in the way). Over lava it
   keeps one finished tile between you and the tile it places and auto-defend shoots Demons first: let it work. If life
   is low and potion sickness is on, wait it out on the bridge (`wait`) before the next piece rather than starting it.
   Seven pieces for 1400. If a lava pocket is opened while tunnelling, stop, let it settle, and build over it.
7. **Fight**: you are at the edge-side end. Drink Ironskin (and Regeneration, Swiftness). `move_to` the last stone
   (tolerance 0), facing the lava beyond the end. **Only throw the doll if every piece succeeded and the move_to did**
   (get_state: standing on the bridge's last tile, not in lava); thrown from anywhere else it lands on the bridge or
   nothing comes. Then:

```json
drop_item {"item": "Guide Voodoo Doll", "direction": "left"}
```

   (`"right"` if the bridge's start is on the right, i.e. you are right of the middle), and as soon as `get_state`
   lists the Wall of Flesh with a position (on screen, a few seconds later):

```json
attack {"target": "boss", "weapon": "Musket", "ammo": "Musket Ball", "strategy": "auto", "kill_minions": true,
        "heal_below": 0.75, "retreat_below": 0, "arena": {"x1": BRIDGE_LEFT, "x2": BRIDGE_RIGHT}}
wait_for_task {"timeout_s": 300}
```

   Check `get_state` between waits (life, potions, progress: gap, bridge left). The Musket falls back to the bow by
   itself if the balls run out. If progress says `END OF THE BRIDGE` there is nothing left to do but keep shooting.
8. **If it goes wrong**: dying ends the fight (the wall despawns, the Guide is dead until the next day, the doll is
   gone): kill another Voodoo Demon for a new doll, extend the bridge if it ran out.

## Not verified / gaps

- The real Underworld's shape (ash ceiling and floor heights, lava lakes, ruined houses, hellstone) is unknown here:
  where the mouth will sit relative to the bridge, and so how far the Hungry reach, can only be seen in the real fight.
  Over ash ground instead of a lava sea a knockback off the bridge isn't fatal: real terrain is likely kinder than the
  test's 1500-tile lava sea.
- **Knock-offs at the tip**: carry and equip a **Grappling Hook** (Hook + 3 Chain at an Anvil; `equip` puts it in the
  hook slot): the grapple reflex hooks the nearest bridge tile when a fall would end in lava or fatally (or from the
  lava if the bridge is within ~18 tiles), gets pulled up and jumps back onto it. With it no run ended in the lava (16
  runs). Without a hook a knock-off into a lava sea is the end of the attempt: no blocks can be placed into lava, so
  there is no climbing out; build_platforms then fails "the row is cut off ... knocked off the bridge?".
- **The build is the risk** without Calm: ~1 death in 8 per 200-tile piece over a lava sea (damage, not lava: the
  tip margin ended the knock-offs seen before); 3 of 6 end-to-end runs died building. With Calm 0 of 6 (42 pieces).
  Only Calm was benchmarked end to end; Molten armour / Regeneration only per piece.
- Waiting for the coast to clear before building (holding back 10 tiles from the tip while anything was about) was
  tried and dropped: the build took 2.5 times as long and every run died (the damage rate doesn't stop while waiting).
- Walking over Hellstone without fire immunity now costs the pathfinder (it tunnels or detours); with no other way it
  still crosses (~5 life a tile). Hopping along it burns as much as walking.
- Hearts from killed Hungry aren't collected (they drop near the wall).
