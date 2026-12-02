# Invasions — Pirate Invasion and Goblin Army

How to end an invasion that camps the town, as concrete tool calls. Pirate numbers are engine benchmarks with the
real character's kit (400 life, defense 41: Cobalt Helmet + Titanium Breastplate/Leggings, Hermes Boots, Cloud in a
Bottle, Star Cloak, Cross Necklace; Musket + Musket Balls, Platinum Bow + arrows, Hel-Fire, potions) against a
Hardmode Pirate Invasion that has already reached the world spawn (`scripts/engine-test/gen-pirates.py`, scenarios
`190`-`194-pirates-*`, 3 runs per variant). Goblin numbers: `docs/hardmode-plan.md` (Goblin Army).

## The rules that matter (wiki)
- An invasion **never ends by itself**: no timeout, no end at dusk or dawn; dying or quitting keeps its progress. Only
  kills end it. Town NPCs fight but don't end it.
- Size: Pirates 120 + 60 per player with 200+ max life (180 alone), Goblins 80 + 40 per such player. Each kill counts 1;
  a Pirate Captain 5, the Flying Dutchman 10. `get_state` `worldEvents` shows `pirate invasion (N% left)`.
- Its enemies **spawn only near a player who is at most ~67 tiles below the surface and within ~187 tiles
  horizontally of the invasion** (it marches to the world spawn and stays there). Deeper underground you are safe and
  nothing progresses; on the surface near town they spawn around you, off screen, and walk in.
- A death or a Recall lands you at your bed, in the middle of the camp.
- Pirates: Deckhands and Corsairs (melee), **Deadeyes** (bullet volleys, 27–31 a hit on this kit), **Crossbowers**
  (Flaming Arrows ~60), **Parrots** (flyers, contact 50–80), the **Captain** (cannon, 5 points; its death spawns a
  **Pirate's Curse**: a ghost that flies **through blocks**), and from 50 % progress the **Flying Dutchman** (a flying
  ship with 4 cannons; cannonballs are stopped by blocks). **No pirate shot passes blocks.**
- Key mechanic the bunker uses: vanilla shooters decide to fire with `Collision.CanHit`, which treats a **1-tall gap
  between two solid tiles as closed**. A Musket ball (4x4 px) flies straight through such a gap. So from a stone box
  with 1-tile windows you shoot out and the Deadeyes/Crossbowers never shoot in (measured in the engine: vanilla canHit false,
  the bot's straight-shot test true; the bot's own line-of-sight test was fixed to allow it).

## Measured (Pirate Invasion, real kit)

| Variant | Runs | Deaths | Game min | Kills / run | Progress / run | Damage taken | Potions |
|---|---|---|---|---|---|---|---|
| (a) open floor, `attack all` kite, Musket | 5 | **5** | 0.3–1.2 | 9–16 | 3–8 % | 400–519 (died) | 1 |
| (a) open floor, hold, Musket | 6 | **6** | 0.4–0.7 | 7–18 | 3–7 % | 347–483 (died) | 1 |
| (a) open floor, kite, auto weapon | 6 | **6** | 0.5–1.0 | 10–17 | 3–7 % | 396–518 (died) | 1 |
| (d) open floor, kite, `weapons` Grenades then Musket | 3 | **3** | 0.3–1.0 | 5–16 | 1–7 % | ~450 (died; 1 hit a run from its own Grenade) | 1 |
| prebuilt box on a pillar 13 up, feet-row windows, turret | 3 | 0 | 5 | 8–14 | 4–6 % | 0 | 0 |
| prebuilt box raised 3, feet-row windows, turret | 3 | 0 | 5 | 9–11 | 2–5 % | 0 | 0 |
| prebuilt box on the ground, feet-row windows | 3 | 0 | 5 | **0** (no line out) | 0 % | 0 | 0 |
| **prebuilt box on the ground, middle-row windows, turret** | 3 | **0** | 20 | **139–156** | **63–67 %** | 475–819 (all from Pirate's Curses) | 1–3 |
| **(b) bot-built: `shelter` box `window: "sides"`, Musket turret** | 5 | **0** | 20 | **133–155** | **61–77 %** | 514–1194 (all from Pirate's Curses) | 2–4 |
| (c) the same + Campfire and Heart Lantern buffs | 3 | 0 | 20 | 119–143 | 66–68 % | 1098–1845 (Curses) | 4–6 |
| the same box, Platinum Bow + Unholy Arrows | 3 | 0 | 20 | 1–10 | 0–3 % | 0 | 0 |

The (a) rows hold runs before and after the fixes (shooters first did not change the outcome). (c): the regeneration
buffs made no difference (the damage is small and comes in bursts from the Curse). In the engine the Platinum Bow fired almost nothing from
the side-window box; in real play the Titanium Repeater + Unholy Arrows fired fine through a ROOF window and finished
the second invasion (~1300 arrows for the last ~35%) — use `window: "up"` and set_reflexes weapon/ammo to the bow when the
balls run out. Ammo: the bunker used **all 1800 Musket Balls in 20 game minutes**
(~12 per kill: the windows' edges eat shots; ~7 per kill in the open).
Before the fixes below, every bunker variant shot nothing at all (the line-of-sight test refused 1-tile windows) and a
30 s `wait` inside a busy bunker never returned (630+ game s).

**What wins: a 2x3 stone box on flat ground with 1-tile windows on both sides at the body's middle row, and auto-defend
as a turret.** Walkers press against the wall and get shot point-blank, Deadeyes and Crossbowers walk up into the
window's line and die, Parrots can't get in, cannonballs and bullets hit stone. Only the Pirate's Curse (through
walls, ~55 a hit, 8–15 hits per 20 min, killed in ~6 s each) and nothing else hurt.

A side window needs open ground in its row: next to an older wall/box (solid within 6 tiles) it shoots nothing and
`shelter` ends with "WARNING: window right faces a wall …". Pirates idling on the roof: `window: "up"` (engine
196: a Deckhand on the roof killed with 11 shots in 20 s; a right window facing a wall 4 tiles out fired once).

Not: fighting in the open (every run died within 1.2 game minutes: Deadeye volleys and Crossbower arrows were half the
hits, melee the rest, and Potion Sickness allows one potion a minute); a box raised on a pillar (walkers gather under
it, out of the windows' line: ~2 kills a minute instead of ~7.5); windows at the feet row on the ground (no level line
out); hiding inside an NPC house (protected tiles: no windows can be cut, and pirates never come in).

## Pirate Invasion — the procedure

1. **Prepare where it is safe** (deeper than ~70 tiles below the surface nothing spawns): at least 20 plain blocks
   (Stone Block), a pickaxe, Musket + every Musket Ball (~12 balls per kill from the box: 1800 balls ≈ 150 kills ≈
   75 % of a 180-point invasion; buy more from the Arms Dealer or craft Silver/Tungsten Bullets at an anvil if you
   can; the bow does not work from the box), the healing potions. Then:
   `set_reflexes {"auto_defend": true, "weapon": "Musket", "ammo": "Musket Ball", "fallback_weapon": "Platinum Bow",
   "quick_heal_threshold": 0.5, "emergency_item": "", "on_respawn": []}` (fallback_weapon only matters once the
   balls are gone; no Recall: it lands in the camp; no
   on_respawn walk: it walks into the camp).
2. **Pick the bunker spot from what you have seen**: flat solid ground on the surface, **outside the protected area**
   (more than 20 tiles from the bed and the world spawn, not inside an NPC house: the windows are mined, and protected
   tiles can't be mined; `shelter` refuses there), with open ground on both sides (the windows look left and right).
3. **Come up and build at once**: `move_to` the spot (arrive with full life), then immediately
   `shelter {"mode": "box", "window": "sides", "item": "Stone Block"}` (8 blocks on flat ground, about 3–4 game s;
   auto-defend fights while it builds). `report.result.window` shows `side: "sides"`.
4. **Turret**: `run_plan` of 40 × `wait {"seconds": 30}` (20 game minutes) with `stop_on: ["life_below:0.4"]`;
   the waits end on time even while auto-defend fires nonstop. Check `get_state worldEvents` (N % left), life and
   ammo between plans; `get_inventory` for Musket Balls (switch `weapon` to the bow when they run out).
   About **7 kills per game minute (3–4 % progress a minute): 73 % left ≈ 20–25 game minutes** if the ammo lasts.
5. **Pirate's Curse** (after a Captain dies; it passes the walls): auto-defend shoots it once it is inside or in line
   (it died in ~6 s in every run); the potions cover its hits. If life falls below 40 % with Potion Sickness on, stay in
   the box: everything else can't reach you.
6. **Flying Dutchman** (from 50 %): its cannonballs hit the box; it hangs around and keeps dropping pirates (more kills).
   Its cannons are only hit when they pass a window's line; ignore it, keep the turret going.
7. When `worldEvents` no longer lists the invasion: mine a wall block (`report.result.leave` names one) or just
   `move_to` out; `pick_up_items` around the box (coins, Pirate drops).

If you died and respawned at a camped bed: don't walk out. Stay inside the house (pirates don't come in), heal, then
either dig down out of the 67-tile band and come up at a bunker spot, or build the bunker right outside the protected
area.

## Goblin Army

Measured in `docs/hardmode-plan.md` (benchmarks 79): **stand your ground with auto-defend** (`wait 60` again and
again, weapon = the bow with Unholy Arrows, quick heal 0.5) beat the army with the Molten / post-WoF kits (0 deaths,
~6 game minutes), and with the weak pre-Hardmode kit only among 5 town NPCs. `attack all` walks into the crowd, kiting
runs into the next group, a platform perch gets shot by Archers and teleported onto by Sorcerers.
The bunker works against Goblin Archers (they use the same CanHit test), but **not** against Goblin Sorcerers' Chaos
Balls and Hardmode Shadowflame Apparitions, which fly through blocks: for goblins prefer standing on flat ground in town
with auto-defend (shooters and casters are shot first), and use the box only to heal or wait out a bad moment.

## After the % reaches 0
worldEvents drops the invasion at 0% while leftover pirates (even the Captain) can stay around the box for minutes.
Don't walk out for the loot until `observe` shows no pirates near; the Magic Mirror from the box to the bed is safe when
they all crowd the box.
