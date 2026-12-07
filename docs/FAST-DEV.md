# Fast development: test instances at full speed

Goal: test the mod against the real Terraria engine as fast as possible, in **test instances only**. Exactly one
instance, instance 0 (the user's real world "The Weird Fjord", Steam launch, port 7878, normal UI), plays the game:
it stays fully fair and runs at normal speed. Everything on this page is dev tooling for instances 1, 2, ...
(`scripts/instance.sh`), which are throwaway copies and need no UI at all.

## Summary

| Idea | Verdict | What we have |
|---|---|---|
| Speed the game up | **Works** (not yet measured in game) | `dev_timescale {factor: 1..8 \| "max"}`: runs `Main.Update` several times per engine frame |
| Headless / no drawing | **Works with a minimal pass** | `dev_render {mode: "full" \| "minimal" \| "off"}`: off skips all drawing; the mod runs the camera and lighting itself |
| Real headless client | Not possible | tModLoader has no headless client; a dedicated server has no local player and no lighting |
| Journey "time speed" (`dayRate`) | Not useful | Only advances the clock and weather, not physics or AI |
| Test scenes without travel | **Works** | `dev_setup {...}`: teleport, items, life, time, clear/spawn NPCs, build terrain |
| Engine tests | **Works** | `scripts/engine-test.sh`: scenario files, parallel across instances, pass/fail, benchmark tables |
| Defaults | **Fastest** | `instance.sh start N` launches with `-llmrender off -llmtimescale max`; `--watch` = full drawing at 1x |

All of these are refused with `not_test_instance` in the main game, even with `DevCommands` on (see [Gate](#the-gate)).

## The gate

`FastDev.Check` (mod/Core/Control/FastDev.cs, unit-tested) allows the test-only commands only when **all** hold:

1. `DevCommands` is on in the mod config (instance.sh turns it on in the instance's own config copy).
2. The command line has `-tmlsavedirectory <dir>` (instance.sh passes it; a Steam launch never does) and
   `Main.SavePath` is that folder.
3. That folder holds `LlmPlayerTestInstance.json` = `{"instance": N}` with N >= 1. Only `instance.sh` writes it, and
   only into `<instances>/N` (it refuses an instances root inside the main save folder).
4. The bridge is listening, and not on 7878.

Instance 0 fails 2, 3 and 4. With the defaults (time scale 1, render full) the `Main.Update` detour is a plain
pass-through, and nothing else can change them: instance 0 runs exactly as before.

## 1. Time scale

Terraria runs one world update per engine frame at a fixed 60 Hz. FNA's `Game.Tick` sleeps until
`TargetElapsedTime` (1/60 s) has passed, then calls `Update` (once, or several times to catch up, capped at 500 ms)
and `Draw` once, unless `SuppressDraw()` was called
([FNA Game.cs](https://github.com/FNA-XNA/FNA/blob/master/src/Game.cs), `Tick`).
tModLoader's `Main.Update` wraps `DoUpdate` (input, the world update with every ModPlayer/ModSystem hook) in a
try/catch and then runs main-thread actions
([Main.cs.patch](https://github.com/tModLoader/tModLoader/blob/1.4.4/patches/tModLoader/Terraria/Main.cs.patch),
hunk `@@ -13392`).

Options considered:

- **Shorter `TargetElapsedTime`** (1/(60k) s): FNA would call Update k times as often, but it also draws after every
  tick, so drawing would run k times as often too; pacing would then hang on the draw cost. Not used.
- **Detour `Main.Update`, call the original k times per frame** (used): every tick runs the whole vanilla update,
  so tasks, the path follower, reflexes, NPC AI and physics run exactly as at 60 Hz, only more ticks per wall
  second. All the mod's logic is tick-based (`Main.GameUpdateCount`, tick counters, `wait` uses 60 ticks per
  second), so it behaves the same per update. Wall-clock things don't scale: MCP `wait_for_task` timeouts, the
  autosave timer, call.mjs deadlines (all fine, things just finish sooner).
- **Journey mode time rate / `Main.dayRate`**: tModLoader replaced it with `desiredWorldEventsUpdateRate`, which only
  repeats `UpdateWeather` and the clock (`Main.cs.patch` hunk `@@ -13787`). Physics and AI stay at 60 Hz. Not useful.

How `FastDevSystem` (mod/LlmPlayer/Dev/FastDevSystem.cs) does it:

- `factor` 1..8: `TimeScalePacer` turns wall time into owed updates (k per 1/60 s), whatever rate the engine calls
  Update at, and drops the backlog beyond 4 frames instead of spiralling on a slow PC.
- `"max"`: updates until 15 ms of the frame are used (10 ms when the frame is drawn), at most 40 per frame.
- Vanilla's frame pacing (`Main.UpdateTimeAccumulator`, used with frame skip off) is topped up to 1/60 s before each
  call so it doesn't skip one. `dev_status.fastDev.extraUpdateEffect` is the share of extra calls that really
  advanced `GameUpdateCount` (should be 1.0; lower while the game is paused, e.g. PauseWhenIdle).
- Input: `PlayerInput.UpdateInput` runs every update; the AI sets its controls every update anyway, and nobody uses
  the test window's keyboard. Audio updates k times too (volume is 0 in test instances).

## 2. Rendering: headless as far as it goes

tModLoader has no headless client mode. What the AI depends on that lives in the draw path (`Main.DoDraw`):

- **The camera.** `Main.screenPosition` is set in `Main.DoDraw_UpdateCameraPosition`. Fair vision's screen rectangle
  (`Visibility.Screen`) and mouse aiming (`AiModPlayer` maps world → mouse with it) use it.
- **Lighting**, and with it **map reveal**: `Main.DoLightTiles` calls `Lighting.LightTiles(firstX, lastX, firstY,
  lastY)`; the lighting engine also exports to the map (`Main.Map`), which is what `IsRevealed` reads. Fair vision
  uses `Lighting.Brightness` and `Main.Map.IsRevealed`. Lighting is client-only ("Lighting is not calculated on the
  server", [Lighting.cs.patch](https://github.com/tModLoader/tModLoader/blob/1.4.4/patches/tModLoader/Terraria/Lighting.cs.patch)).
- Everything else in DoDraw is pictures: tiles (tModLoader notes `RenderTiles()` alone is "~30ms at peak",
  `Main.cs.patch` hunk `@@ -50898`), walls, backgrounds, entities, dust, UI. The mod's chest, shop, chat and crafting
  code calls the game APIs directly (`SetTalkNPC`, `npcShop`, `BuyItem`, ...), not the UI.

The symbols were checked by compiling against the installed tModLoader (`On_Main.DoDraw_UpdateCameraPosition`,
`On_Main.DoLightTiles`, `Lighting.LightTiles(int,int,int,int)`, `Main.UpdateTimeAccumulator` (double),
`Game.SuppressDraw()`), not by decompiling.

Modes:

- `full`: vanilla.
- `minimal`: one drawn frame in 12 (about 5 fps at 1x): enough to watch what happens.
- `off`: `SuppressDraw()` every frame: no Draw, no Present, the window keeps its last picture. After every update
  that no vanilla draw follows, `HeadlessPass` runs vanilla's camera update (`Main.DoDraw_UpdateCameraPosition`, by
  reflection; fallback: centre on the player) and lights the screen area like `DoLightTiles`. That is one camera +
  lighting step per game update, the same as vanilla at 60 fps, so fair vision sees the same thing per tick.
  With a time scale above 1 the same pass runs between the extra updates in every mode, so lighting never lags.

Trade-offs and what to verify in game (the agent could not run the game):

- `off` with the camera/light pass: compare `get_map` and `find` near the player in `off` vs `full`; they should
  match. `dev_status.fastDev.headlessError` is set if the pass ever threw.
- Biome detection (scene metrics) and anything else vanilla might compute only while drawing: compare
  `get_state.biome` in both modes.
- `minimal`/`off` save GPU and the draw CPU time, the biggest part of a frame; lighting stays (it is needed).
- Smaller windows (`--res`) light fewer tiles but also shrink the screen rectangle, i.e. what fair vision sees.
  Keep the main game's resolution for vision-dependent tests (instance.sh copies it from instance 0's config by default
  and logs `screen WxH`; until 2026-12 that read failed and every instance ran at 1920x1080 = 120 tiles across, while
  instance 0's 1363x1360 window shows 75: see the forced minimum zoom below). Fair vision (`Visibility.Screen`) is the
  window divided by the game zoom (vanilla forces zoom >= max(1, w/1920, h/1200): 1360/1200 = 1.133 there), centred on
  the camera; `dev_status.view` shows the window, zoom and tiles across. Retro/Trippy lighting is cheaper but gives different
  brightness than instance 0's Color mode, so test results wouldn't carry over; kept at Color.
- `--no-audio` launches with `SDL_AUDIODRIVER=dummy` (SDL's null audio device, which FNA/FAudio open through SDL);
  opt-in until it has been tried once.

### Dedicated server?

Not for this. A tModLoader server process has no local player (`Main.LocalPlayer` input, `ModPlayer.SetControls`
are client-side), no lighting (see above) and therefore no fair vision. A "bot client" would have to be a full
client anyway, which is what a test instance with `render off` is.

## 3. Test scenes and engine tests

`dev_setup` (test instances only; it cheats by design) builds a scene in one call, in this order:

```json
{"place_tiles": [{"x1":0,"y1":0,"x2":50,"y2":12,"tile":"Stone"}, {"x1":25,"y1":0,"y2":10,"clear":true},
                 {"x1":16,"y1":0,"x2":55,"y2":6,"liquid":"water"}, {"x1":14,"y1":3,"tile":"Heart"}],
 "clear_hostiles": true, "clear_items": true,
 "x": 3, "y": -1,
 "clear_inventory": true, "items": [{"name": "Copper Pickaxe"}, {"name": "Wooden Arrow", "count": 999}],
 "life": 100, "clear_buffs": true, "time": "noon",
 "spawn": [{"npc": "King Slime", "x": 95, "y": -2}]}
```

- Coordinates as everywhere: tile x,y, y down; `x,y` is the feet-left standing tile (as `get_state`).
- Walls: `{"x1":..,"y1":..,"x2":..,"y2":..,"wall":"EbonstoneUnsafe"}` (WallID names) sets the background wall: it keeps
  sunlight out, so a chasm built in the sky stays dark like a real one.
- `Trees` and `Cactus` columns are placed bottom-up (each piece needs the one below; a trunk vanilla won't place is set
  directly): trees for the passable-trunk case, cacti (on `Sand`) as touch-damage hazards. Sand/Silt/Slush (falling blocks)
  go bottom-up too, so a rect replacing other blocks doesn't drop each block as the one under it is swapped.
- Tiles: TileID names (`Stone`, `Dirt`, `Platforms`, `Heart` = Life Crystal at its bottom-left tile,
  `PressurePlates`, `Torches`, `WoodBlock`); `clear` removes tile, wall and liquid; liquids `water|lava|honey|shimmer`.
  Max 40 000 tiles per call.
- `clear_inventory` also empties the grappling-hook equipment slot (a hook equipped by an earlier scenario changes walks: hook moves, the grapple rescue).
- Items by display or internal name; ammo goes into ammo slots. Time: `dawn|noon|dusk|midnight|H:MM`.
- `shape` on a tile entry: `half`, `down-left`, `down-right`, `up-left`, `up-right`, or the map glyphs `_ \ / r q`
  (so a fixture crop converts 1:1; scenario 06 is one).
- `boss: "Eater of Worlds"` (or a list): summoned the way the game does it, not a bare NewNPC: `NPC.SpawnOnPlayer`
  (what Suspicious Looking Eye, Slime Crown, Worm Food, Bloody Spine, Abeemination, Deer Thing and the mechanical
  summons call: off screen near the player, worms build their segments, the Brain its creepers),
  `NPC.SpawnSkeletron` (the Old Man's curse: night only) and `NPC.SpawnWOF` (underworld only). Known names and aliases:
  `DevSetup.Summons` (EoC, King Slime, EoW, BoC, Queen Bee, Skeletron, Deerclops, WoF, Queen Slime, The Twins, The
  Destroyer, Skeletron Prime, Plantera, Golem, Duke Fishron, Empress of Light). The reply lists what spawned or why not.
- `no_spawns: true|false`: no natural enemy spawns (a GlobalNPC sets maxSpawns 0, and a slime rain is ended; cleared on entering a world; the runner switches it off after a scenario that set it). For terrain scenarios in dangerous biomes (Underworld mining).
- `god: true|false`: hits land as usual (knockback, immunity, the mod's damage events), but life and breath are
  refilled every tick and death is cancelled. `dev_status.god` = `{on, hits, damageTaken, worstHit, deathsPrevented,
  bossDamageDealt, seconds, kills, potionsUsed, defendDodges, hitsBy, underFire, placeableBreakSwings, burningTicks, onFireTicks, lavaTicks}` (reset by any `god` value; the counters also
  run with god mode off, so `god: false` starts a measurement that may end in a death; off again on entering a world).
  `damageDealt` (every hit on a non-town NPC), `hittableTicks` / `useTicks` / `uptime` (ticks with a visible attackable hostile hittable by the held weapon right now — melee: within reach, swing not blocked; ranged: line of sight within 20 tiles — and the share of them with the weapon in use; ~0.93 is the ceiling, the gaps between uses; test instances only); BENCH lines show `dealt` and `uptime`, tables a damage dealt / uptime % column, and `"bench_all_kills": true` counts every kill (god's counter) instead of the attack's own targets; `arrowHits` / `arrows` = own arrows that hit, and where every arrow went: who fired it (defend, a task, blind), by range and by target, each "fired (hit, miss, overkill = its target was already dead)", plus the ticks the overkill guard held fire (BENCH `[arrows: ...]`; ammo economy: `242-ammo-economy-jungle-corridor`, `243-ammo-economy-slimes`, read with `bench_items: ["Wooden Arrow"]`); `hitsBy` = "Eater of Souls 3, Devourer 1" (who hit the player); `underFire` = "1 alerts, 1 torches, 0 retreats" (the under-fire reflex, null if it never fired). For combat benchmarks.

  bossDamageDealt, seconds, lastHits: [{damage, source, x, y}]}` (the last 10 hits with the death text they would have
  given, e.g. "forgot their happy thought" = a fall; `dev_status.path` lists the running walk's next steps) (reset by `god: true`; off again on entering a world). For combat benchmarks.
- `falling_stars: [{"x": 10, "y": -30, "vx": 1}]`: a falling star at that tile (vanilla's star-fall projectile, 12 px/tick
  down, `vx` px/tick sideways): it falls visibly and lands as a Fallen Star item (scenario 74, the star-night routine).
- `drop_items: [{"name": "Lens", "count": 2, "x": 10, "y": -2}]`: a dropped item lying at that tile (it falls onto the
  floor below), as a kill or a mined block leaves one; the reply's `dropped` lists their entity ids. For pickup tests
  (scenarios `90`-`95`: the opt-in auto_pickup reflex along a move_to route — two safe pickups, one down a pit with no way
  back, one in lava and one beyond it skipped; the `-off` files are the timing controls — fight loot after auto-defend,
  a full inventory (nothing trashed unless named), targeted `pick_up_items {items, max_detour_s, trash}`).
- `buffs: [{"name": "Ironskin", "seconds": 300}]`: potion buffs by display or internal name.
- `invasion: "goblin army" | "pirates" | "martians" | "none"` (every invasion is centred on the world spawn and spawns only within ~187 tiles of it: build the scene above the spawn, anchor dx 0) (`invasion_size: N` points, default the game's: 120 on this world): starts a Goblin
  Army or a Pirate Invasion (`190`-`193-pirates-*`, [playbooks/invasions.md](playbooks/invasions.md)) that has already reached the world spawn (`Main.StartInvasion`, then `invasionX = spawnTileX`, no delay), or ends
  any invasion; the reply's `invasion` shows type, size and x. The runner ends it after a scenario that set it.
  get_state's `worldEvents` then reads e.g. `goblin army (62% left)` (the progress bar).
- `sync_jobs: true|false`: the game thread waits for background searches (path plans, explore_caves surveys;
  `Core.Grid.BackgroundWait`, up to 2 s per poll) instead of polling them next tick. At max time scale a 50 ms search
  otherwise costs ~60 game ticks of standing still where instance 0 loses ~3, which swamps walk metrics (still time,
  full stops, distance per minute). The engine runner resets it to false for every scenario; the 159-explore-wobble
  scenarios set it.
- `hardmode: true|false`: sets `Main.hardMode` in the throwaway world (hardmode spawns and boss behaviour; no world
  conversion). The runner switches it off after a scenario that set it.
- `hang: true` (with `x`, `y`): the player hangs still on the rope in column `x` with the feet on row `y` (vanilla's
  pulley state, centred on the rope), as after a rope ride that stopped there: the start state of the rope-end scenarios
  (`121-rope-end-*`: a rope ending 40 rows over a cave floor; move_to / explore down / dig_shaft / mine_area /
  build_platforms from the hang, with and without spare rope). `122-rope-grab-*`: a rope whose top is 1 below / level
  with / 1 / 2 above a hole's mouth, 2- and 3-wide holes, near and far column, with and without rope in the inventory.
  `123-rope-reuse-*`: a rope already in one column of a 2-wide shaft: move_to / explore down / dig_shaft / dig_column
  use it (move_to's result `ropesUsed` 0; an `inspect` step shows no rope in the other column). `124-hook-rope-*`: the same
  with a Grappling Hook equipped (the rope catch and the hook rescue never take turns). `125-rope-gap-*` /
  `125-rope-under-lip-*`: a 1-3 row gap in an old rope, and a rope that starts under a 1-tile stone lip the player stands on. `120-buried-*` are the falling sand/silt benchmarks
  (BENCH lines show `life N` at the end of the run).
- `hook: "none" | "Grappling Hook"`: empties (or fills) the grappling hook slot, e.g. a fall test without the grapple
  rescue reflex.
- `wear: ["Titanium Mask", "Titanium Breastplate", "Titanium Leggings", "Hermes Boots"]`: armour into the armour
  slots by piece, accessories in order after them; every other equipment slot is emptied (`wear: []` strips all).
  `"Hermes Boots@Warding"` wears it with that modifier (refused if vanilla's `Item.Prefix` won't give it; wings take
  Warding).
- `downed_plantera` / `downed_golem: true|false`: the world's defeated flags (the Lihzahrd Altar and Door need Plantera
  dead; the runner resets them after a scenario that set them). place_tiles: `wire: true` (red wire on the entry's cells,
  or alone: only wire), `Traps` with `style` 0-4 (dart, super dart, flame, spiky ball, spear) and `dir: left|right`,
  `PressurePlates` with `style` (6 = Lihzahrd), `ClosedDoor` with `style` at its middle tile (11 = the locked Lihzahrd
  Door). `expect.life_below: N`: the player must end hurt (control scenarios).
- Endgame (test instances only): `downed: {"skeletron"|"plantera"|"golem"|"cultist"|"solar"|"vortex"|"nebula"|"stardust"|"moonlord": bool}`
  (the world's defeated flags; the runner resets the ones a scenario set), `cultist_ritual: {x, y}` (vanilla's
  `CultistRitual.TrySpawning` there: the tablet now, the devotees and archers over the next seconds; it needs a floor,
  no other tablet in the world (`despawn: ["CultistTablet", "CultistDevote", ...]` the copy's own first) and the player
  ~100+ tiles away), `lunar_event: true|false` (start the Lunar Events as the Cultist's death does / end them: flags off,
  pillars and Moon Lord removed; the runner ends them after a scenario that used them), `pillar_shields: {"solar": 100,
  ...}` (kills left on a shield; marks the event and that pillar active: spawn the pillar itself with `spawn`), and
  `boss: "Moon Lord"` (the Celestial Sigil's 12 s countdown). The reply's `lunar` shows the event's counters.
- `life_max: 200`: the character's base max life (sets the consumed Life Crystals/Fruit, 100..500), e.g. the real
  character's, before `life`.
- `mana_max: 60` / `mana: 5`: the base max mana (sets the consumed Mana Crystals, 20..200) and the mana now.
- `forget_map: true`: forget what the player knows — the whole revealed map, explore/explore_caves memory (failed
  walks, shafts, tunnels) and travel trails — so a scenario about something found on the way (a dark water pocket
  under a shaft) or a discovery benchmark doesn't start with an earlier run's knowledge of the same spot.
- `reveal_map: {x1, y1, x2, y2}`: reveal that rectangle of the map, as if the player had seen it in an earlier session
  (the game keeps the map across reloads; the travel trail is memory only). E.g. a main shaft built by the terrain whose
  rope move_to should ride (scenarios 86-*). Applied after `forget_map`.
- `unreveal_map: {x1, y1, x2, y2}`: take that rectangle off the vanilla map again (after `reveal_map`); what the session
  remembers having seen (`SeenTiles`: get_map, find, inspect, explore_caves reports) stays. For "seen before, not in view"
  targets that never got onto the map (scenarios `112`, `113-loot-chest-seen-before-walled-in`). A list of rectangles
  works too: a fixture crop's `?` cells built as rock but kept off the map (`330-hallow-walk-dug-pocket`: wing flights
  planned through an unseen blob of rock in the dark; `332-dark-tunnel-wraiths-*`: Wraiths through the rock of an unlit
  tunnel, felt once they touch the body).
- `screen: {width, height, zoom?}`: fair vision assumes a window of that size (and zoom setting 1..2) instead of this
  instance's own, e.g. instance 0's `{width: 1363, height: 1360}` (scenario `140-wof-real-bridge-real-screen`); `"window"`
  (the engine runner's default for every scenario) goes back to the instance's window. Only smaller than the real window
  is exact (the headless light pass covers the real window). The reply's `viewTilesAcross` says what it sees.
- It cancels the running task first and returns `{tilesChanged, tilesFailed?, items, spawned, bosses, buffs, god,
  position, life}`.

`scripts/engine-test.sh [-i 1,2] [--start] [--filter TEXT] [files]` runs scenario files
(`scripts/engine-test/scenarios/*.json`) through `scripts/engine-test/run.mjs`, one scenario at a time per instance,
instances in parallel. A scenario:

```json
{"name": "...", "anchor": {"dx": 300},
 "setup": {...dev_setup, coordinates relative to the anchor...},
 "settle_s": 1,
 "steps": [{"method": "move_to", "params": {...}, "timeout_s": 30},
           {"method": "attack", "params": {...}, "run_s": 30, "stop_when_done": true}],
 "expect": {"task": "succeeded", "near": {"x": 45, "y": -1, "tol": 1}, "alive": true, "life_min": 1,
            "buff": "Water Walking", "inventory": {"Life Crystal": ">=1"}, "reason_contains": "..."}}
```

- `expect.near: {x, y, tol}` (Chebyshev); `tol_x` / `tol_y` set the two axes apart (e.g. "ended on this side,
  whatever the depth"). `expect.x_range: {min, max}`: the x the player stood at while the steps ran (anchor-relative,
  sampled with get_state about every 2 game s) stayed within, e.g. never crossed into an avoided biome.
- `expect.recent_contains` / `expect.recent_excludes`: text the run's recent events must / must not include (a
  string or a list; e.g. a reflex that must not have fired). Every get_state / observe reply drains the recent events
  (the runner's own polls with `ENGINE_TRACE` or `min_breath_pct`, a `probe` client, a get_state step), so the runner
  collects each reply's events from the setup's last read to the final one and checks that list; before this, only
  the final read's events counted and a forbidden event drained by a mid-run poll passed unseen.
- `expect.result: {"placed": ">=58", "platformsUsed": "<=2"}` compares numeric fields of the last task's
  `report.result`. A text field must contain the spec (`"used.0.detail": "poured: no"`); `null` means missing or null (`"webShots": null`). `expect.breath_full: true`: the player ends breathing (get_state shows no `breath` below max).
  `expect.min_breath_pct: ">=40"`: the lowest breath the runner saw while the steps ran (it polls get_state on every
  wait poll, about every 2 game s at max speed; with `ENGINE_TRACE` the trace file also gets `minBreathPct` and a `path`
  of anchor-relative positions with breath %).
  `"print_result": true` prints the last task's `report.result` JSON after the scenario line. A `"report": true` scenario's metrics also show `used N platforms, M blocks` (inventory before the
  steps minus after: any "… Platform", and the cheap blocks walks build with).

- The anchor is `spawnX + dx`, `y = 0.45 * worldSurface` (from `dev_status.world`, test instances only): sky above
  the spawn area, below the space layer (low gravity starts at 0.35 * worldSurface), on any world size. Every
  `x/x1/x2` and `y/y1/y2` in setup, steps and expect is shifted by it. Each scenario clears its own box first, so it
  doesn't depend on the world's terrain.
- Steps call bridge methods (the same names and params as the MCP tools). `timeout_s` and `run_s` are **game**
  seconds (polled through `dev_status.fastDev.gameUpdateCount`), so a scenario means the same at any time scale.
- Deaths are detected through `get_state.lastDeaths` (by text, place and time, not `secondsAgo`). Exit code 0 = all
  passed.
- `anchor.above_bottom: N` puts the anchor N tiles above the world's bottom row (the Underworld: the Wall of Flesh
  only spawns there; scenarios 40-42 use 110).
- `"terrain": [place_tiles entries]` (any size): built before `setup`, cut into dev_setup batches of at most 40 000
  tiles (`terrainBatches`), for scenes too big for one call (a 1500-wide Underworld bridge over a lava sea).
- `anchor.below_surface: N` puts the anchor N tiles below the surface layer instead (underground biomes; e.g. the
  Underground Jungle, where Queen Bee is not enraged). `JungleGrass` (any grass) can be placed: dev_setup sets it.
- A step with `"may_fail": true` doesn't fail the scenario when the bridge refuses it (the error is noted and the
  next step runs): for steps whose refusal is a normal outcome of the scene (a pour that made no Obsidian to mine).
- A step with `"expect_error": "bad_params"` must be refused with that code (the scenario fails if it succeeds);
  `"expect_error_contains": ["inventory_full: no room", "cheapest stacks"]` also checks the message (a string or a list;
  coordinates in messages are absolute, so match the words). `"print_reply": true` prints the refusal.
- A step with `"expect_reply": {"here.zoneJungle": false, "here.jungleTiles": "<140", "arena.allEnough": true}` checks
  the bridge reply itself (dotted paths; booleans/strings equal, numbers by comparison, `null` = null or absent), for read-only commands such as
  `check_biome` between actions; it fails the scenario (a benchmark only notes it on the BENCH line).
  `"print_reply": true` prints the reply.
- A step `{"await": "boss_visible", "timeout_s": 30}` waits (runner side, no action) until a boss is on screen: summons
  spawn off screen. `{"await": "time", "timeout_s": 20}` just lets the game run that long (a step before it with
  `"wait": false` keeps running; with ENGINE_TRACE its path is traced; with no task the reflexes keep running, e.g.
  surfacing that holds the controls longer than a `wait` task would allow).
- `"bench_items": ["Soul of Flight", "Feather"]` (benchmarks): each BENCH line adds how many of each the run gained
  (inventory after minus before) and the table a mean `items gained / run` column. A scenario whose setup starts an
  `invasion` adds `invasion N% left` per run and `invasions beaten` / `invasion left %` columns.
- `"report": true` makes a scenario a benchmark: after the steps the runner prints `metrics:` (dev_status.god's
  counters, the last task's outcome, the bosses left) and switches god mode off. Scenario 08 (Eater of Worlds, 60 s,
  god mode) is one: it passes unless a step errors; read the numbers.
- A step with `"stop_unless_succeeded": true` ends the run when its task doesn't succeed (benchmarks: noted on the
  BENCH line), e.g. a bridge piece or the walk to the summon spot before the doll is thrown.
- `ENGINE_TRACE=<dir>` (env): one JSON file per finished run with every bridge event (reflexes, damage taken, tasks
  finished, deaths, with wall-clock stamps), the death list and god mode's last hits: for finding out how a benchmark
  run died. With `ENGINE_TRACE_TASK=1` as well, every `path` sample also carries the first boss's life (`boss`) and the
  running task's progress text (`task`): a timeline of a fight (how the lost Wall of Flesh run on the real bridge was
  read: `139-wof-real-bridge*`, generated by `scripts/engine-test/gen-wof-real-bridge.mjs` from the fixture
  `wof_bridge_tip_real`; `-repaired` applies the repair list, `-build-sweep` runs build_platforms clear_above 6 over it
  and then `check_bridge`).
- **Benchmark mode** (`"benchmark": {"repeat": N, "step"?: i, "variants": [{"label", "params"?, "setup"?}]}`): one run
  per variant and repeat; a variant's `params` are merged into every `attack` step (or only into `steps[i]` with
  `step`), its `setup` into the setup. Runs don't pass or fail: each prints a `BENCH` line (killed or boss life left,
  died, fight time, damage taken, potions, dodges) and the run ends with a Markdown table per scenario + variant
  (kills, deaths, mean kill time, damage, hits, potions, enemies killed, boss life left). Without an `attack` step
  (e.g. an idle `wait`) damage, hits, potions, kills and dodges come from `dev_status.god`. A benchmark run whose player
  died stops its remaining steps. `--filter` also matches a variant label. A run
  that ended in a death waits for the respawn before the next scene. Boss benchmarks: `40-wall-of-flesh-stone-bridge.json`, `41-wall-of-flesh-platform-bridge.json` (results in
  [bosses/wall-of-flesh.md](bosses/wall-of-flesh.md)), `1[0-7]-queen-bee-*.json`
  (results in [bosses/queen-bee.md](bosses/queen-bee.md)); the summon itself: `41-queen-bee-craft-abeemination.json` (pass/fail: the recipe chain with real buckets, mining and crafting), `42`-`45` (benchmarks: Abeemination in 90x24 / 90x12 rooms, the Larva route), `73-queen-bee-real-loadouts.json` (the real character's loadouts: arrows, Musket, Light's Bane, potions, hold vs kite), `126`-`130-queen-bee-kit-*.json` (the 400-life kit without buff potions: room east end / middle / solid floor / platform rows, and the low nook under the hive that lost the real fights), `75-queen-bee-enrage-check.json` (jungle room vs plain mud room vs a room at the surface line), `78-queen-bee-jungle-zone-seeds.json` (a mud room jungle only in the middle: check_biome before/after `plant` Jungle Grass Seeds, then the fight from the short end; BENCH lines show `ENRAGED N s` and the table an "enraged runs" column from attack's `enragedS`), `20-skeletron-flat.json`, `21-skeletron-platforms.json`
  (results in [bosses/skeletron.md](bosses/skeletron.md)), `6[0-4]-destroyer-*.json` (open platform arena, 60 s god-mode
  probes, a sky box built with `shelter`; results in [bosses/destroyer.md](bosses/destroyer.md)),
  `65-twins-flat-rows.json`, `70-twins-fly-kite.json` (with wings), `72-twins-wide-fly-kite.json` (600 wide)
  ([bosses/twins.md](bosses/twins.md)), `71-skeletron-prime.json` ([bosses/skeletron-prime.md](bosses/skeletron-prime.md)), `73-plantera-jungle-tunnel.json` / `76-plantera-end-to-end.json` (benchmarks: Plantera in a 160-wide Underground Jungle room 14/22/30 tall; the bulb broken with collect, then the fight) with `74-plantera-bulb-collect.json` / `75-plantera-arena-dig.json` (pass/fail: the bulb refused without allow_boss_summon, broken with it; mine_area 9x22 slices out of jungle mud) ([bosses/plantera.md](bosses/plantera.md)), `78-temple-*.json` (pass/fail: a Lihzahrd Brick corridor with Lihzahrd pressure plates wired to dart traps and a wooden spike pit: move_to lit, explore dark, explore with Dangersense, a held-right control that must get hurt, and a locked Lihzahrd Door unlocked with the Temple Key), `79-golem-*.json` (benchmarks: Golem summoned at the Lihzahrd Altar with collect, floor vs a platform row 28 up, weapons, hands_first, end to end with a ladder climb; [bosses/golem.md](bosses/golem.md)), `207`-`216-golem-*.json` (benchmarks generated by `gen-golem-real-kit.py`: Golem with the real 2026-12 kit in a vanilla-sized 84x50 altar room with temple spawns at instance 0's window: floor vs row 28/40/44, strategies, arrows, Grenade Launcher, god-mode weapon kill times, Golem kept off the row, which part of the older kit wins; `217-golem-fist-dodge.json`: the fist dodge, one kit piece at a time, a ladder at the wall; `218-golem-real-room.json` from `gen-golem-real-room.py`: the real altar room and kit end to end with the player's exact calls) with `211-temple-lihzahrd-chest-no-key.json` (pass/fail: a Lihzahrd Chest opens without the Temple Key), `80-cultist-*.json` (benchmarks: the Cultist ritual on a sky floor, devotees killed with the real tools, then the fight; [bosses/lunatic-cultist.md](bosses/lunatic-cultist.md)) and `219-cultist-real-kit.json` from `gen-cultist-real-kit.py`: the real 2026-12 kit at a Dungeon-entrance mock (ground vs a platform row, arrows, Heart Lantern / Campfire, fished potions, the Magic Mirror), `81-pillar-*.json` (benchmarks: one Celestial Pillar on a sky floor with natural spawns, attack target "pillar" from a full shield; [bosses/lunar-pillars.md](bosses/lunar-pillars.md)), `220-pillars-real-kit.json` from `gen-pillars-real-kit.py` (each pillar with the real 2026-12 kit: a life from a full shield / with the shield down, upgrades), `221-saucer-real-kit.json` / `222-martians-real-kit.json` from `gen-saucer-real-kit.py` / `gen-martians-real-kit.py` (the Martian Saucer and ending Martian Madness with the real kit; [bosses/martian-saucer.md](bosses/martian-saucer.md)), `82-moon-lord-*.json` (benchmarks: Moon Lord on a 600-wide sky bridge; [bosses/moon-lord.md](bosses/moon-lord.md)), `249-moon-lord-instance0-kit-*.json` from `gen-moonlord-real-kit.py` (the instance-0 character's exact gear and buffs: Honey buff vs a real Honey pool, Greater Healing, Charm of Myths, Frozen Turtle Shell, Lifeforce), `250-moon-lord-no-honey.json` (the same kit without Honey on the real 200-wide row: Endurance, head first, upgrades, arena, call variants), `166`-`171-*-real-kit*.json` (benchmarks: the Destroyer, the Twins and Skeletron Prime with the real character's kit at instance 0's window: weapons, potion buffs, arena height; a variant may replace `anchor`/`terrain`) with `172-destroyer-low-arena-*.json` (pass/fail: the LOW ARENA warning and its control) and `173-destroyer-real-arena-no-daybloom.json` (benchmark: the real arena with solid stone rows vs platform rows, no Daybloom buffs vs Regeneration / Archery / Campfire + Heart Lantern) ([bosses/destroyer.md](bosses/destroyer.md)), `174-twins-real-kit-gear.json` / `175-prime-real-kit-gear.json` (benchmarks generated by `gen-mech-real-kit.py`: the Twins / Prime on the real 3-row sky arena with the real kit + Hallowed Repeater, Hallowed/Titanium Helmet, Angel Wings, Megashark, 500 life; [bosses/twins.md](bosses/twins.md), [bosses/skeletron-prime.md](bosses/skeletron-prime.md)), `206-plantera-real-arena.json` (benchmark generated by `gen-plantera-real-arena.py`: the real player's 106x22 room, the bulb 170 tiles away through tunnels: fight in the room, run back, fight at the bulb, a new 160x22 room beside the bulb, Band of Regeneration), `199-plantera-real-kit.json` (benchmark generated by `gen-plantera-real-kit.py`: Plantera with the real kit in a dug 160x22 jungle room at instance 0's window: Cursed/Chlorophyte Arrows, Chlorophyte armour, 500 life, buffs, 30 tall; [bosses/plantera.md](bosses/plantera.md)), `68-destroyer-god-probe-alternatives.json` /
  `69-destroyer-no-stormbow.json` (weapons without a Stormbow: 60 s probes and whole fights). Wings and boots route ([hardmode-plan.md](hardmode-plan.md),
  "Wings, boots, Hallowed and Chlorophyte gear"): `77-wyvern-sky-fight.json` (a spawned Wyvern on a sky floor at y 215:
  armour, buffs, arrows, strategies), `78-sky-farm-idle.json` (5 min idle there with natural Harpy/Wyvern spawns, noon vs
  night: Feathers and Souls of Flight per run), `79-goblin-army.json` / `79-goblin-army-defend.json` (a Goblin Army on a
  600-wide floor over the world spawn: attack rounds vs standing with auto-defend; pre-hardmode, town-NPC, Molten and
  post-WoF kits, floor vs platform perch), `81-sky-tower-build.json` (pass/fail: a build_platforms staircase 360 tiles
  up to sky height), `82-chlorophyte-megashark-chain.json` (pass/fail: Pickaxe Axe, Chlorophyte, bullets, Megashark), `80-soul-farm-cavern.json` (5 min idle in a lit
  cavern-layer Pearlstone / Ebonstone tunnel: Souls of Light / Night). Hardmode chain (pass/fail):
  `67-hardmode-altar-ore-chain.json` (collect allow_altar with the Pwnhammer, mine allow_station on a Hellforge, Cobalt →
  Mythril → Adamantite with each pick, Furnace, Mythril Anvil, Adamantite Forge, Adamantite Mask; [hardmode-plan.md](hardmode-plan.md)). Night survival: `30-night-corruption-idle.json` (idle `wait` 120 s on a
  platform bridge by a surface Corruption, waves of Eaters of Souls, Devourers, zombies, demon eyes every 20 s, plus
  natural spawns) and `31-night-shelter.json` (the same night after `shelter` box / hole / box on the bridge). Running without files runs every scenario, benchmarks
  included (hours): pass the files or a `--filter` for the pass/fail set (01-08).
- The bridge has ONE controlling client ([MCP.md, Bridge clients](MCP.md#bridge-clients)): a read-only call (call.mjs
  `get_*`, `find`, `check_*`, or `--read`, which say `hello {role: "read"}`) runs next to the runner without disturbing
  it, but any connection that sends an action (call.mjs actions, `instance.sh status --probe`) takes over and drops the
  runner's; the runner then fails that scenario and reconnects for the next. Don't act on an instance mid-run.
- Plans (scenarios `100`-`108`): a step `"think_s": 3` waits that many game seconds before its call (an LLM thinking;
  `100-plan-six-steps-separate-think3` vs `100-plan-six-steps` measures what `run_plan` saves); runner-side waits
  `{"await": "plan_step", "step": 2}` (until that plan step runs), `{"await": "plan_paused"}` and `{"await": "task_done"}`
  (the report is then the plan's); `expect.plan_steps: ["done:move_to", "skipped:mine", ...]` checks each step's
  status:method; `{"await": "plan_wake", "wake": "steps_left:1", "expect_early": true}` waits like
  `wait_for_task {wake}` (get_task {wake, since}); `expect.plan_gaps: {"3": "<=0.2"}` = game seconds between plan step
  3's end and step 4's start (the steps' `at` + `seconds`); `expect.metrics` keys `gaps.plan.count`, `gaps.chained`, ...
  read get_metrics `gaps`. Think ahead (`140-plan-think-ahead-append` vs `140-plan-think-after-end-control`, and
  `140-plan-grace-append-after-end`): a 3-step plan, wake at steps_left:1, a 5 s think, append 3 steps: gap after step 3
  0.0 s, no plan gap, idle 0.4-0.8 s (the runner noticing the end), vs 5.5 s plan gap and 6.1 s idle when the LLM
  waits for the end first; a scenario `"probe": {"method": "get_state", "every_s": 0.2}` runs a read-only second client polling
  during the steps and fails the scenario if a poll fails or the main connection drops. Polls
  that time out (the game paused for a moment at max speed) are retried, not failed.
- Plan polish (scenarios `109`-`117`, from a real session's notes): `109-move-to-cave-crowd-uptime` (benchmark: move_to
  through 8 melee enemies in a cave corridor, uptime / hits; see "Fight start, floor holes, target hold" below), `110-plan-on-fail-skip` / `-pause` (a refused step skipped
  with its reason / pausing the plan), `111-plan-hostile-near-walled-off` / `-free` / `111-plan-damage-above`
  (hostile_near counts only hostiles that can get at the player; damage_above), `112-mine-seen-before-not-in-view` and
  `113-loot-chest-seen-before-walled-in` (a remembered target is walked into sight first; never-seen tiles stay refused),
  `113-move-to-chest-walled-in` / `114-loot-chest-walled-in-dig-stand` (a chest with nowhere to stand at it: a stand within
  interaction reach, else a dug one), `115-encumbering-stone-pickups`, `116-plan-*-auto-defend-restored` (a plan that
  switched auto-defend off and ended early), `117-get-task-instant-action-life-crystal-cap`.
- Fight start, floor holes, target hold (scenarios `131`-`134`, from the three real Queen Bee fights and earlier
  benches; instance 3, before = feat/v1 e37e458):
  `131-queen-bee-summon-wait-then-attack` / `-attack-at-once` (hits in the first 7 s after the Abeemination: 2-3 → 0,
  10 runs each; `attack {target: "boss"}` now takes a living boss that is not on screen yet), `132-queen-bee-arena-floor-holes`
  (a platform floor with two holes over pits / the lake: time below the floor 16.6% → 2.3% with pits, 12.4% → 9.8%
  over the lake, Musket hold; tables in [bosses/queen-bee.md](bosses/queen-bee.md)), `133-nymph-open-ground-attackers-bench`
  (Nymph + Giant Shelly + 2 zombies on flat ground, 30 s of auto-defend, 5 runs: sword damage 111 → 170, the Nymph
  never dies to Light's Bane in 30 s on either build; Musket 10 → 12, all four dead in every run on both),
  `134-metrics-mine-musket-defend`. Auto-defend keeps its target (`TargetHold`: until it dies, leaves reach / range,
  another is clearly more dangerous for 30 ticks, or another one hits the player): `109-move-to-cave-crowd-uptime`
  switched target 65-223 times in 15 s before, 8-16 after; deaths 4 of 6 → 5 of 12 (2 of 6 on the last build), kills
  3.0 → 5.2 of 8, damage 449 → 400. It still dies there: the walk starts 5 tiles from the corridor's dead end, the
  defence backs into it and is pinned (the hits land at the end wall), and the Musket's ~55 damage a second can't clear
  8 enemies in time; the ceiling's part is small (a dodge hop under fewer than 4 free rows is now the last choice,
  `Evasion.LowCeilingRows`). `99-rim-edge-attackers-bench` (6 runs): damage 138 → 100, hits 6.2 → 4.8, no death.
  Not worse, 3 runs per row, auto-defend rows of `89-goblin-crowd-uptime` damage 269 → 192 (sword), 170 → 153 (bow),
  `89-goblin-dodge-uptime` 217 → 310 (sword), 113 → 103 (bow); the Eye (bow, 90 s) 50% → 44% left.
- Offline self-test of the runner and the scenario files: `node --test scripts/engine-test/lib.test.mjs`.

The scenarios come from failures seen in play: walk over a 1-wide hole, climb out of a flooded pit, cross a lake
with Water Walking, collect a Life Crystal next to a pressure plate under water, survive King Slime for 30 s, jump out
of a narrow V shaft past a ceiling slope (a fair-vision crop from instance 0), build out of a flooded shaft with blocks
only (platform reserve), plus the Eater of Worlds benchmark. Travel: `30-chasm-dark-*` (explore surface over two dark
chasms 7 and 10 wide, 126 deep, with ledges; one with Eaters of Souls: the instance-0 death "forgot their happy
thought"), `31-chasm-real*` (the corruption_chasm fixture, both ways; its `^` are spikes here) and `32-course-*`
(explore tunnel / surface and move_to over trees, cacti, bumps, a hill, gaps and a pond). `35-cactus-box-*`: boxed in by
cacti too tall to jump on an obsidian floor; with a Copper Axe move_to / explore cut the cactus beside them and walk out
(metrics: hits, expected 0), without one move_to stays "unreachable" (control). `35-cactus-field-ledge-move-to`: on a 2-wide ledge among tall cacti the nearest cut is 3 tiles aside and 3 rows below the feet, out of a Copper Axe's reach (tileBoost -1: 2 rows below the feet); move_to must plan cuts it can make and walk off without stalling (it used to swing at air until the 20 s watchdog). `35-cactus-hill-explore-surface`: a cactus taller than the jump on a hill's near edge is cut from below and the hill jumped (it used to leave a pillar of platforms; expect at most 2). `36-build-platforms-*`: build_platforms in the open sky with Stone Block (the walk bridges with stone, the whole row is stone, no platform used), with rows 2 and with rows 3 of platforms (upper rows get a support column from the row below). `42-hellbridge-build-over-lava`: build_platforms Stone Block `clear_above 3` lays 200 tiles out over an Underworld lava sea from an ash shore and tunnels through an ash hill (natural Underworld spawns, auto-defend with the Musket, an Obsidian Skin buff; it can still die to Demon sickles). `43-wall-of-flesh-weapons` (benchmark: Musket + Meteor Shot, Platinum Bow / Molten Fury + Hellfire Arrows), `46-wall-of-flesh-end-to-end` (benchmark: build 1400 tiles in 7 pieces, summon with the doll, fight), `47`/`48-hellbridge-build-*` (the 200-tile build with Calm / Regeneration / Molten armour), `135-wall-of-flesh-real-kit` (benchmark: the 400-life kit with Hermes Boots: keep_distance, heal, Ironskin, the bow, 13-200 Beenades, Bee Keeper), `136-wall-of-flesh-real-kit-doll-beenades` (the doll thrown from the bridge's end, Musket 20 s, then the Beenades), `137-wall-of-flesh-real-kit-end-to-end` (build 1400 tiles without buff potions, doll, fight), `138-voodoo-doll-farm-on-bridge` (waiting on a bridge for a Voodoo Demon: dolls per 10 minutes), `151-doll-hunt-*` (benchmarks from `gen-doll-hunt.py`, 30 game minutes of natural spawns each: standing / walking / 300-tile hops on a bridge over open lava vs through cluttered rock, Battle Potion, Water Candle; read enemies killed and `seen→dead` Voodoo Demon; `gen-doll-hunt.py <dir> 30 3 all` writes all 25 measured variants), `58-hellstone-hill-walk` (move_to tunnels through an ash hill capped with hellstone instead of walking the cap without fire immunity). `33-bench-chasm-eaters-*` (benchmarks: idle on a chasm rim / explore over the chasms
with Eaters of Souls; variants god, mortal (Wooden Sword, 100 life) and mortal-bow (Platinum Bow, 140 life); a fatal
fall shows as a worst hit of hundreds, deaths prevented in god mode).
`38-drown-*`: no drowning — idle at the bottom of a deep steep-walled pond without flippers, explore down at the
bottom of a flooded 2-wide shaft, explore down over a dark water pocket found only on the way (`forget_map`), idle in
a water tunnel under a dirt ceiling (the surfacing reflex walks out: builds up or digs up through the ceiling);
honey (the instance-0 death "Bot tried to drink a lake." in an Underground Jungle honey pool, fixture
`jungle_honey_drown`): idle at the bottom of a deep honey pool (honey jumps ~3 tiles, water 8), move_to across a deep
dark honey pool without building (unseen cells under liquid count as liquid, not as a floor), move_to onto a shelf over a
deep honey pool with bees, mine_vein of Honey Blocks at the bottom of a water pool beside a hive with bees (reach or
refuse, never drown), and a move_to whose only route is a long flooded tunnel (refused with "route needs N tiles
underwater > breath"). The third instance-0 drowning (fixture `drown_shaft_flood`, Underground Jungle: explore down
under a platform room over a water layer failed 5x beside a flooded cavern, its legs ending at the pool's bottom; then
move_to drowned on the pool's ledge, "Bot is sleeping with the fish."): `38-drown-shaft-flood-explore-room` /
`-explore-cave` (the fixture as terrain, dark under mud walls: explore down must get past the pool, tunnelling aside
through dry rock), `-move-to` / `-move-to-ledge` (from the pool's bottom and the drowning spot, torches placed: reach the
cave's far exit), `38-drown-thin-water-head` (idle in a basin whose top water row is under half full: fair vision shows
it as air, vanilla drowns in it; failed on the old build with a no-op walk-out every tick) and
`38-drown-thin-water-move-to` (wading such a basin: surfacing first, then the reflex takes over the route at 45 %). Every 37/38 scenario sets `forget_map`: several share one anchor, and the map revealed by an earlier one (its dug
shafts and tunnels) misled the next one's planner (38-drown-deep-honey-pool-idle drowned after 38-drown-flooded-shaft-explore,
also on the old build).
`244-honey-pit-hive-*` (instance 0: explore_caves ended in a dark hive honey pit, surfacing looped "no way to swim up"
for 90+ s): idle at the bottom of a 6-wide pit (honey 4 rows, rim 7 rows up), dark and with the rim lit, and explore_caves
in a dark hive whose shaft drops into such a pit. Before: dark 3/3 still in the honey after 30 s (surfacing 25 s), lit
surfacing 10-30 s, explore 2/3 dead; after: 9/9 pass: out of the honey onto a platform after 0.3-3.5 s of surfacing, explore 0 s of surfacing, no deaths.
`253-explosives-plate-corridor-move-to` (instance 0: "degloved by Explosives" in jungle caves): move_to right and back
past a known plate wired to Explosives buried 6 below (worldgen layout); the 20 px hitbox reaches 4 px into the column
right of the 2-tile body, so the planner keeps that column clear of plates. Before 4/4 blown up (or dead), after 3/3 pass.
`259-temple-spike-floor-*` (instance 0: routes crossed temple Wooden Spike floors, the step-off reflex fired and the walk
went straight back on, ~225 life at one strip): move_to past two spike strips in a temple corridor floor with platforms in
the bag (`-platforms`), with a tunnel under each (`-detour`) or nothing to build with (`-crossing`). The planner now costs
every stand touching spikes (floor, floor corners, beside, head: SpikeTouchPenalty) and never ends on them. Before: platforms 3/3 dead (~540 damage: stood beside the strip to build); after 9/9 pass with 0 damage.
`37-shaft-wet-cavern-*` (instance 0: explore down 500 gave up 6 times in caverns full of small pools, "liquid below …
would flood the hole", "liquid … next to the stand", "a shaft there failed before"): explore down 60 must succeed
without drowning from a platform over a 10-wide pool with small pools all around (`-platform-pool`), from a narrow pocket
over a pool (tunnel into dry rock, `-pocket-tunnel`), through rock full of 2x2 water pockets every 4 columns (no dry
4-column strip anywhere: wall the pockets off with blocks, `-pocket-field`, expects blocksUsed ≥ 4), through staggered
pocket layers (sidestep between layers, walling a pocket over the tunnel off first, `-shifted-field`) and past a chest in
a pocket under the player (`-chest-below`). Engine probe behind the walling rule: a Stone Block placed into a water tile
keeps the water inside (inspect still shows it) and mining the block lets it out again, so only tiles the shaft never
digs are sealed, and the planners never dig such a block (`ExploreMemory.Sealed`).
`39-explore-caves-platforms-seed*` (benchmarks, `print_result`): explore_caves 120 s in a carved cave box under an
obsidian shell (generated: worm caves with pits and ledges; god mode, 200 platforms, no blocks at the start); read
revealedTiles, legs, platformsUsed and built {bridge, climb, descent}.
`58-jungle-spike-*` (benchmarks): a Spiked Jungle Slime in a dark Underground Jungle tunnel (variants floor 12 tiles
away, on a ledge above, behind a wall with a 1-tile gap, in a water pool) shooting Jungle Spikes at a player with the
real loadout (260 life, gold armour, Platinum Bow, auto-defend, quick heal 0.6), idle `wait` 60 s / `explore_caves`
right 90 s: the instance-0 deaths "impaled by Jungle Spike" (it never saw the slime). Read deaths, damage, kills.
`5[0-6]-*` (gear plan, [gear-plan.md](gear-plan.md)): Hellstone veins at Underworld depth (`anchor.y` 2290 on the large
world: mined Hellstone leaves lava there) beside lava, without and with Obsidian Skin (`no_spawns`), bucket Obsidian
(sky and Underworld), mine_area of an Obsidian crust over a lava pool, Hellforge smelting + Molten Helmet + Obsidian
Skull crafted and equipped.
`83-rope-*` (ropes and falls, pass/fail, 0 fall damage expected): explore down from a shaft's 1-tile floor into a
60-deep, 100-wide cave on a rope, lit and dark (stone walls behind: by touch); move_to off a ledge into a 34-row drop
(RopeDown step); the same drop with a Cloud in a Bottle and no rope (the fall-break jump), and a control with nothing
(refused). `84-hellevator-rope`: scenario 60 with 300 Rope and only 20 platforms (rope through the roof, platforms
from the rope over the lava basin).
`86-hellevator-fall-rope` (pass/fail, user request "a continuous shaft and maybe rope at the end", wiki
Guide:Hellevator): move_to from 3 columns beside the mouth of a dug, map-known 300-row 2-wide column with 13 rows of rope
at its bottom must fall it in one go (`ShaftFall`, result `shaftFalls` ≥ 1) and grab the rope: 0 damage (life 400),
~10 game s. The composed hellevator flow (docs/playbooks/hellevator.md) is benchmarked by
`node scripts/engine-test/flows/hellevator.mjs --port P [--old] [--runs N] [--descent-only]` on
`flows/hellevator-column.json` (500 rows under an obsidian shell: a 13-row cave, a 6-tile and a 55-tile water pocket in
the column with a lit cave below-left, a lake beside the column, a 41-row cave across it, lava 2 columns away and lava
touching it, sand): it calls dig_column and, on each stop, what the playbook says (drain / wall_liquid / drops:"rope" /
lava_margin / drain lava), then moves the player beside the mouth (dev teleport) and times move_to to the bottom. BENCH
line: columns the body used outside the column (sampled every 250 ms; drain walks listed apart), calls, game seconds
digging / draining / descending, damage, items used; `--old` runs dig_shaft (rope all the way) instead.
The hard column (`flows/hellevator-hard.json`, the real game's failed attempt: 640 rows; lakes of 95-230 tiles across
and beside the column, open-edged ones of 406 and 1170 tiles, films, stalactites in wet cells, caves of 13, 36 and 51 rows
(one dark, over a lake), sand and silt, lava touching and 2 columns away; a flow file's `params` are passed to every
dig_column call (`liquid: "caisson"`, `drops: "rope"`), `side_entry` adds a descent that starts in a side tunnel meeting
the column) also prints `column scan` (dev_dump of the finished column: tiles left inside it, water cells).
`86-dig-column-caisson-*`, `-cave-lake-rope-caisson`, `-films-stalactite`, `-rope-drop-cave-edge`,
`-continue-roped-shaft` (pass/fail): the caisson through a 341-tile lake, pockets scooped away, a rope down to a cave
lake and the caisson from a platform stand, films that fall, a rope from a cave floor with no wall, an existing roped
shaft continued. `86-clear-column-platforms` (clear_column: 31 platforms, blocks and a rope piece out of a 300-row
column), `86-shaft-platform-stack-move-to` (move_to down the same stack without a rope: chained drop-throughs, no new
platforms).
`60-66` (Underworld trip, [gear-plan.md](gear-plan.md) C/D): a hellevator through 150 rows of stone with lava pockets
into an open cavern (60); Underworld mobs vs the real loadout, idle and while mining (61, 62: benchmarks per enemy and
weapon); a Voodoo Demon around an ash island in a lava lake (63); the whole trip end to end with natural spawns (64);
move_to across a lava pool (65); bucket Obsidian twice on a flush pool (66). dev_setup extras they use: `life_max`,
`style` on a tile entry (herbs: `{"tile": "BloomingHerbs", "style": 5}` = a blooming Fireblossom; furniture styles),
`despawn: ["Guide"]` (remove every NPC of those names, town NPCs too).
`83-town-*` (pass/fail, town services, a Nurse / Merchant spawned on a sky floor): `nurse-heal` (122 life + Poisoned
healed, Potion Sickness kept; result shows tier, happiness and the price), `nurse-no-money`, `nurse-max-cost`,
`sell-count` (3 of 5 Rubies), `sell-all` (every Iron Bar; selling coins refused), `sleep-until-dawn` (3:00 AM → dawn in
~19 s: the first ~2 s falling asleep run at 1x, then 5x), `sleep-seconds`, `sleep-wake-on-hostile` (a Zombie walking up
ends the sleep 25 tiles away), `sleep-refused-boss`, `teleport-guard-queen-bee` (Magic Mirror / Recall refused, `force`
uses it), `teleport-guard-horrified` (a Wall of Flesh in an Underworld box: vanilla drops the Horrified buff at once
without a Wall, so dev_setup buffs can't fake it).
`86-dig-walkers-bench` / `86-dig-walkers-tunnel-bench` (benchmarks, user report "enemies walk into the hole the bot is
digging"): explore down 40 from a 340-wide surface at dusk (torches every 10 tiles) / from a dark stone tunnel, with 6
Zombies / Skeletons / Blue Slimes spawned 75-150 tiles away (off screen) walking in while the shaft is dug; read hits per
descent and the time. The shaft lid (`ShaftGuard`, explore down): a visible walker / hopper / flyer predicted to reach the
open shaft above the head within 5 s gets two cheap blocks placed over the head (never platforms: a probe with zombies
walking over a 2-wide pit took 24 hits with a platform lid, 0 with a stone lid; fighters drop through platforms toward a
player below). `87-held-tool-pillar-then-dig` (pass/fail, user report "the bot tries to break blocks using an item
instead of a pickaxe"): move_to up a 2-wide Lihzahrd Brick shaft capped by Dirt with only Dirt Blocks, kept in the main inventory:
pillar up, then dig the plug; `dev_status.god.placeableBreakSwings` (new swings with a placeable item in hand at a solid block) must
stay 0.
`89-goblin-crowd-uptime` / `89-goblin-dodge-uptime` (benchmarks, user report "attacking the goblins is really
inefficient... fixed on getting somewhere even though it could hit a goblin... when it's dodging it stops with
everything else"): 12 goblins (peons, thieves, warriors, archers, two sorcerers) / 4 archers + 2 sorcerers + a peon
spawned on a 200-wide sky floor with a Goblin Army running (it adds its own), 300 life, 18 defense, Light's Bane /
Platinum Bow, attack all 90 s vs auto-defend; read kills, dealt, uptime, damage, deaths. Before the weapon layer
(`OpportunisticFire`: the weapon goes at whatever can be hit now, whatever the movement does) attack all with Light's
Bane had 16-25 % uptime and died 2 of 3 times in the dodge case; after, 93-94 % and no deaths (bow 39 → 93 % in the
crowd). `89-boss-eye-king-slime-weapon-layer` (benchmark): Eye of Cthulhu at night / King Slime by day on a lit floor,
90 s, bow and sword: the regression check for boss fights.
`99-reach-*` (pass/fail, user report "auto defense triggers even though the enemy can't physically reach me since
there is a wall in between"): zombies behind 1-wide walls (wait with Light's Bane / Wooden Bow, move_to), outside a
closed room with a closed door (wait, move_to), across a 12-wide 10-deep chasm (wait, move_to with a bow: passing fire
may shoot) and in a lit cave under a 1-thick floor: `auto-defend.ticks` must stay 0 (metrics), no recent event may
contain "auto-defend vs" / "can't reach them" / "paused" (`expect.recent_excludes`), and with melee no hittable ticks;
the `-control` files (a 3-tall opening at the wall's foot, the doorway open, a 3-wide hole they jump) must engage
(`auto-defend.ticks >= 60`). Before the fix (feat/v1 3d49279) all 8 non-control scenarios failed (auto-defend
211-568 ticks); after, 0. Core: `Reachability` (bounded search, `CombatKit.CanReach`, cached 12 ticks per NPC).
`145-reach-*` (pass/fail, the same report again after that fix, "auto-defend vs Wall Creeper (paused move_to)" in a cavern):
Wall Creeper, Black Recluse, Blood Crawler, Cave Bat, Blue Slime and Zombie in a lit pocket behind 7 tiles of unlit
rock (wait, move_to), behind a 1-thick wall, in a closed cave under the floor (wait, move_to), and with an opening
(controls); `-chasm-nowall`: two spiders (or zombies) on their background-wall patch across a 9-wide wall-less chasm
with a line of sight to the player (Musket), wait + move_to: no engagement; `-chasm-walls-control`: walls over the
chasm too, they crawl across and must engage. feat/v1 b436b38 failed the three spider `-chasm-nowall` files (146-168
ticks of auto-defend, "auto-defend vs Wall Creeper (paused wait)": the wall forms counted as flyers); after: all 42
pass. Model changes (`Reachability`): `ReachMove.Climber` (flyer moves only where a background wall is behind the
body's centre, walker moves elsewhere), unknown cells open only within 2 cells of a seen open cell (else rock nobody
enters or stands on; an unseen cell is no floor, so a dark chasm is no bridge), the node budget covers the whole box
(never a budget "yes"). Every engagement logs `[reach] engaged X at (x,y): reachable by walk|fly|climb|dig|contact|boss|shot|unknown-cells|far|budget`
in the client log (and `reach` on the reflex event); `dev_status.god.reachChecks / reachBudgetHits`.
`146-attack-all-unreachable-demon` (pass/fail): attack all with the only hostile a Demon in a closed box 25 tiles
away ends succeeded "no reachable hostiles left" (was "stuck" in instance 0; target all skips a target it can't hit
from where it is and whose body can't get to the player after 1.5 s, and never picks one).
`166-lavafall-*` (the instance-0 death chain in a Hardmode underground desert: explore_caves planned "Fall
(4525,1441)->(4525,1482)" onto an off-screen floor that was a lava lake, and with avoid ["desert","underground_desert"]
started beside the desert walked into it again and again). `-dark-ledge-hidden-lava`: a corridor seen earlier ends over a
shaft whose top 18 rows are seen and the rest dark, a lava pool 47 rows down below the screen, a floor seen earlier and an
opening beyond it (400 life, Lucky Horseshoe, no hook): feat/v1 died 3 of 3 (139 lava ticks, the DigUnknown fallback took
the first unseen row for a floor), after 0 of 3 (0 lava ticks; Pathfinder.BlindDropRows). `-desert-border-avoid`: started
in stone 9 tiles from a Hardened Sand / Sandstone desert, openings on both sides (`expect.x_range`): feat/v1 stood up to
x 108-109 (48 tiles in) 3 of 3, the vanilla zone flag never even fired; after x <= 59 3 of 3 (BiomeMask from seen blocks).

`140-lava-bridge-*` (benchmarks, the instance-0 death "Bot likes to play in magma": knocked off near the tip of the
Wall of Flesh bridge by a Fire Imp, ~19 rows into a lava pool, the hook rescue aimed at (3957,2271) at the pool's
surface): the player is teleported 9+ tiles past the tip of a 1-row stone bridge while build_platforms runs (400 life,
the real kit, no Obsidian Skin). `-fall-pit` (lava 16 rows down, sheer banks): feat/v1 with a Grappling Hook 3 of 5
died (the climb steered under the bridge's end and the body fell into the lava and sank; `attached` read empty
`grappling[]`), after 0 of 10 (one throw, back on the bridge, 0 lava ticks); `-fall-pit-19` (19 rows, an ash bank level
with the lava's surface beside the pool): 0 of 5, one throw each. Without a hook the pit is a dead end either way (5 of
5: vanilla has no swimming, a body sinks and jumps ~6 rows off the bottom, no block goes into lava), as is the 7-row
`-fall-shallow` pool without a shore in a jump's reach: carry the hook. `-build-imps-serpent` (2 Fire Imps, a Bone
Serpent, natural spawns, a 59-tile build): 0 deaths and 0 lava ticks in 10 runs; one knock-off was hooked back.
GrappleRescue: in lava never a target at the lava's surface (`SurfaceLimit`, `NearLava`), else a wall tile high up to
hang from and climb by throws; the climb rises straight while beside the end and below its top, jumps again on the way
down, and throws again at once when it falls back out from under the bridge. `LavaClimbOut` (in lava, nothing else
getting out): walks the bottom toward a shore in a jump's reach, jumps, places a block under the feet when out; it owns
the controls in lava, so the defence never fights from it. Burn reflex: a hot-block episode needs the Burning debuff
(vanilla's own touch test); the hitbox test with its pixel of slack alone started walks past a Hellstone Brick beside
the bridge in instance 0.
`99-pickup-under-attack-{sword,bow}` (pass/fail) / `-bench` (instance 0, user watching: pick_up_items went on
collecting with "attack uptime 0% (hittable 1091 ticks, weapon used 0)"): 8 drops on a sky floor, 4 zombies + 2
Goblin Archers arriving; auto-defend must take over (`auto-defend.ticks >= 60`) and the pickups finish. The game's
cause was DefendStall: a defence whose hits didn't land for 4 s released its task, and projectile hits never counted
as useful, so archers kept it released; now a target in reach or a contact hit within 2 s
(`ThreatRules.ReachContactTicks`) never stalls. Bench (3 runs, god counters reset): damage sword 6 → 10, bow 24 → 23
(this layout fights on both builds); `89-goblin-*` auto-defend variants unchanged within noise (uptime 89-93 %).
`99-rim-edge-attackers-bench` (instance 0: a Nymph and a Giant Shelly at a lake edge, "rim_back_off edgeLeft 3" over
and over alternating with the defence, 28 engagements, death): a cliff with 3 tiles of floor to a fatal drop, Giant
Shelly + Nymph + 2 zombies, wait 30 s with Light's Bane. `RimBackOffGate`: one back-off per episode, stopped by a hit,
the attacker close on that side, safe floor or 90 ticks; none restarts for 240 ticks. Before (3d49279) → after, 3 runs:
damage 156 → 35-56, hits 7.7 → 1.3-2.7, auto_defend engagements 18-30 → 3-8. `33-bench-chasm-eaters-rim` (5 runs,
mortal): sword 2 → 3 deaths (damage 82 → 109; feat/v1 already loses 2 of 5 there), bow 0 → 0.
Re-measured over 27 runs (feat/v1 56b90fe 5/9 deaths, the merge that added the gate 60b2a4b 4/9, its branch tip 4/9):
the "35-56 damage, no deaths" above was 3 lucky runs. Every death was a fall after two or three Nymph hits: the first
hit, taken 5 tiles from the edge, was ridden out onto the rim (no fatal fall in sight, so no `rim_recover`), the back-off
gave up there with the attackers in the way ("fighting here", then 240 ticks of cooldown), and the next hit threw the
player over. The runs that lived were those where a dodge hop happened to carry it over the attackers, or the Nymph ran
off the cliff itself. Fix: `RimEscape` (pinned between a fatal drop and walking attackers: a jump over them when the
forecast of the whole jump is clear, or a run through them during the hit immunity, to the land side, where a hit's
knockback goes inland; `rim_escape`), `RimGuard.Recover` brakes a knockback that would land on the rim, and right at the
edge (under 3 tiles) the back-off's cooldown doesn't hold it. After, 36 runs: 0 falls; 2 deaths, both from 13 Nymph hits
in under 30 s on open ground (300 life, no potions); damage 0-256 a run, mean about 105 (4.6 hits): the Nymph now stays
alive on the plateau for the whole 30 s and lands a hit every 3-5 s there, where before the run ended in a fall or
with the Nymph over the cliff. Open issue, not rim-related: a leaping Nymph beats the defence's hop in place, and the
target flips between hostiles several times a second. `99-rim-edge-attackers-no-fall` (pass/fail, the same scene at 500
life: only a fall kills) 9/9; `99-rim-fall-hook-rescue` (in the air beside the cliff with a Grappling Hook: the grapple
rescue still fires). A slime rain dropped slimes into the scene during the measurements: `no_spawns` now ends one.
Unchanged within noise on the same commit: `33-bench-chasm-eaters-rim` mortal sword 9/10 deaths before, 5/5 after (all
by Eater hits at 100 life, none a fall; the scene inherits the armour worn before it), bow 0/10 and 0/5;
`89-goblin-*-uptime` auto-defend damage sword 247/290 → 251/246, bow 75/87 → 117/112; `98-goblin-town-*`, `89-tangle-*`,
`86-hellevator-fall-rope`, `39-surfacing-*` (4) pass.
`88-underworld-descent-demons-bench` (benchmark, the instance-0 death entering the Underworld): explore down 67 through
30 rows of stone into an Underworld cavern 37 deep with 2 Demons and 3 Hellbats spawned in it (gold armour, 260 life,
Platinum Bow / Musket / Light's Bane, natural spawns off), platforms vs 300 Rope; read deaths, hits and the time.
Measured (5 runs each): platforms 8.8 hits, 1 death, ~81 s (the breakthrough's ~16-platform column down through the
open cavern is the exposure); rope 4.0 hits, 0 deaths, ~45 s. Tried and dropped (no gain within the noise): holding
at the shaft's mouth until the flyers are cleared (7.6 hits, 1 death, and the 20 s stall watchdog cancelled 4 of 5
runs), swinging the sword at Demons inside the rock (9.4 hits, 0 deaths, ~90 s).
`100-underworld-waves-{open,roof}-{idle,mine,place}` (benchmark, the instance-0 deaths at the Underworld roof: Musket
auto-defend, place/mine tasks, Demon Sickles / Burning Spheres / Hellbats over 15-30 min): 300 life, gold armour (18
defense), Lesser Healing Potions, a wave every 60 s for 5 game minutes (Hellbat + Demon, Fire Imps, a Voodoo Demon),
Musket / Platinum Bow + Wooden Arrows / Light's Bane, natural spawns off, 3 runs; "open" = on the cavern floor,
"roof" = at the bottom of a roped shaft whose floor is the cavern's roof (roof-idle also: `window` = shelter box with
window down first, `descend` = explore down through the roof, then fight below). Numbers: docs/playbooks/underworld-arrival.md.
`145-hellmobs-{imps,demons,hellbats,mixed}-{open-idle,bridge-idle,bridge-build}` (benchmarks, generated by
`scripts/engine-test/gen-hellmobs.py`; the user: "the Fire Imp's fireballs reach the bot a lot", "the Demon is also an
issue"; the real death: Burning Sphere and Fire Imp hits on a stone bridge, then lava): the real kit (400 life, 18
defense, Hermes Boots, Cloud in a Bottle, Grappling Hook, Musket auto-defend with the Bee Keeper as fallback) in a
Lihzahrd arena at Underworld depth with stalactites, ash hills and an overhang, on an ash floor or a 1-row Stone bridge
over lava (bridge-build: `build_platforms` the last 39 tiles while the waves come, spawned with dev_setup `keep_task:
true` so the build isn't cancelled), waves at 0/30/60 s (imps 0/40/80 s), 5 runs; `-mixed-open-idle-hellfire-bow` =
the Platinum Bow with Hellfire Arrows. The BENCH lines and tables show dev_status.god's per-kind counters: `hitsBy`,
`killTimes` ("Fire Imp 3 x 4.2 s +1 alive": first seen → dead), `shotsNear` ("Burning Sphere 1/9": hit / came within
4 tiles, projectiles and shot NPCs), `lavaEntries` (knock-offs), `projKinds` (each hostile shot's tile collision, speed
range, size, turn and speed-up per tick: the Demon Sickle collides with tiles and speeds up ×1.06 a tick, the Burning
Sphere is an NPC flying straight through blocks at 5 px/tick) and `hitCtx` (what the bot was doing at each hit: task,
defending, dodging, the shot's direction, ground/air); `lastHits` carries the dodge's last moves. Numbers:
docs/playbooks/underworld-arrival.md ("The Underworld's hostiles").
`101-underworld-roof-*` (pass/fail, the instance-0 stall "drop 25" / "lava below" at the roof): explore down and
dig_shaft from 30 rows above a 4-row ash roof over a shallow cavern with lava under the shaft, or a 28-deep cavern over
a lava sea: rope through the roof, stand on 2 platforms 3 rows above the lava, unhurt (before: a 33-column sidestep
tunnel through the rock, or climbing back out). Their shell is Lihzahrd Brick: an Obsidian shell was dug through into
the world copy's own Underworld once.
`96-craft-full-inventory*` / `97-place-*` (pass/fail, instance 0 during a Goblin Army: craft with 0 free slots put 99
Torches and a Work Bench on the ground while reporting them produced; place Work Bench on the grass floor row and on
sunflowers was refused as "holds a protected object"): craft with all 50 slots full is refused before anything is used
(naming the cheapest stacks that aren't its own ingredients), crafts 33 Torches once a slot is trashed, and refuses the
Work Bench again; with one free slot, 3 Wooden Swords make 1 and stop with the reason. place Work Bench: refused at the
grass row itself / one row too high (the y to use, spots where it fits), on and beside a Sunflower (which object, which
rule); placed over grass plants, on a platform and beside a chair (find sees all three); and near a spawn bed: placing
outside and inside the house succeeds while mining the grass there names the bed-spawn rule.
`39-navwater-lake-tunnel-*` (instance 0: mine_area of a tunnel under a lake, then move_to drowned going through the
lake): a 61-wide lake 12 / 20 / 30 rows deep over a dry tunnel, mine_area opens the 3-row plug between them, then
move_to the surface beyond the lake (stairs at the tunnel's far end; `-nostairs` without them) or the tunnel's far end:
alive, breath never below 40 % (`min_breath_pct`). Before the fix the 30-deep one pillared up through the lake on
platforms (3 rows a step, planned as 10 submerged steps) and fell to 25 % breath; after it the walk stays out of the
water (min ≥ 97 %). `86-navwater-two-shafts-rope*` (instance 0: a trip from town to the bottom of a known roped shaft
went down a messy older shaft, ~10 min, "stuck at Fall", platforms used up): two known shafts (map revealed, no
trail), the goal at the roped one's bottom 300 tiles away on the surface: move_to must ride the rope (`ropeRides ≥ 1`);
before: down the other shaft (35 s, falls and a platform), after: walk to the rope's top and ride (33.5 s).
`118-*` / `119-*` (pass/fail; the instance-0 death "Burnt to a crisp" at a Hellstone pit, and the reports that came
with it): Underworld depth under a Lihzahrd Brick shell, 400 life, no armour. `118-burn-hellstone-pit-mine-vein`
(mine_vein on a pit with Hellstone walls and floor, lava nearby, no immunity; before, 5 runs: 1 death with 309 Burning
ticks and 4 lava touches, 79 Burning ticks in each of the other 4; after, 5 runs: 0 Burning ticks, 0 hits, 12 of 48
tiles mined, the rest skipped with the remedy), `-pit-obsidian-skin` (the same with the buff: 47 of 48 tiles; before
20-36 and "5 tiles in a row failed"), `118-burn-forced-start-idle` (placed on a Hellstone floor, wait 8 s; before: stood
there, 400 → 125-160 life; after: off it in ~0.6 s, 35-80 Burning ticks, 17-40 life), `-forced-start-pit-task` (at the
bottom of a Hellstone-lined pit while a mine task runs), `118-lowlife-attack-retreat-safe-spot` (attack at 60/400 life
with Potion Sickness and a Demon in a pit; before "retreated" on the spot, after "retreated to (x,y)" 12 tiles away under
a roof), `118-lowlife-emergency-recall` (set_reflexes emergency_item Recall Potion: used within ~1 s, task cancelled),
`118-lava-dive-obsidian-skin-60s` (Hellstone on the floor of a 5-deep lava lake, 60 s of Obsidian Skin left, Grappling
Hook equipped; before, 3 runs: 2 deaths when the buff ended in the lava, the third pulled out by lava_escape; after, 5
runs: 27-28 tiles mined, out of the lava before the buff ends, 0 damage), `119-rim-loop-desert-antlion` (move_to to a
spot 2 tiles from a desert cliff with an Antlion across the canyon and a sword: before, "backing off a fatal drop" 244
times in 13 s with the task held; after, one give-up event and the walk goes on, auto-defend under 9 s).
`118-burn-tile-*` (which tiles burn in this game version: Hellstone Brick, Ancient Hellstone Brick and Meteorite do,
Obsidian Brick doesn't; the reflex hops onto a platform one row up, 35 Burning ticks, 1 platform),
`118-burn-brick-tower-fight` (attack all against a Hellbat and a Demon from the top of a Hellstone Brick tower, 400
life; feat/v1, 6 runs: 1 death, survivors at 118-294 life after ~7 s of fighting in the fire; a reflex that took the
controls from the fight to hop onto a platform was worse — the hop is interrupted by every hit and nobody shoots back:
3 deaths in 14 runs, 5-9 hits instead of 1-3 — so in a fight it only steps off to a cold stand within 4 tiles and
otherwise hands back to the fight, also one that begins mid-walk, and steps off when it is over: 5 runs, 0 deaths, 1-2 hits, 226-267 life left), `118-lava-deep-lake-vein-obsidian-skin` (Hellstone lining a shaft over a 15-deep lake with 20-row
walls, potion on: 13 of 18 tiles from the ground, the rest skipped as lava risk, 0 ticks in lava; feat/v1 mined all 18
from platforms in the shaft without falling in here — the rule trades those tiles for never working over a lake with no
way out).
`expect.god: {"burningTicks": 0, "hits": 0, "lavaTicks": "<=5"}` compares `dev_status.god` counters at the end of the
run (`burningTicks` / `onFireTicks` / `lavaTicks`: ticks with the Burning debuff, with On Fire!, with the body in lava;
damage over time never shows as a hit); report scenarios print them when nonzero.
They are regression tests: some may fail until the behaviour they describe is fixed.

## Play metrics (get_metrics) in engine scenarios

`get_metrics` (MCP tool and bridge command, every instance: it measures only the bot's own play, so it is fair in
instance 0 too; Core `PlayMetrics`, glue `Observe/PlayMetricsHost`) counts per task kind how the bot plays: path
ticks below half the top speed on flat ground, full stops mid-path, cobweb ticks, replans / route switches / A→B→A
oscillations, walked vs route length, attack uptime (a visible enemy in weapon reach or range with line of sight vs
a weapon used), dodges (without attacking, ending in a hit anyway, jumps under a low ceiling), hits by source and in a
shaft, tool swings that did nothing, swings with a placeable, still ticks, items left (full inventory, notable drops,
crafted results), deaths, idle control time. `flags` lists the worst over fixed thresholds (`PlayMetrics.*Flag`) with an
example position. The client log gets a `[metrics] 10m: …` line every 5 minutes of wall time;
`scripts/play/metrics.sh [port] [10m|session] [--reset]` prints the flags and a table.

The runner resets the metrics right before a scenario's steps and reads them (window `session`) after:

- `"expect": {"metrics": {"move_to.slowPct": "<12", "move_to.webTicks": "<=20", "total.deadSwings": "<=2"}}`: keys
  `kind.field` (or `total.field`) of the reply, compared like `expect.result`; a counter missing from the reply is 0.
- `"expect": {"no_flags": ["cobwebs", "half speed"]}`: no flag may contain these texts.
- `"print_metrics": true` (implied by `report`, `expect.metrics`, `expect.no_flags`) prints a `play:` line (headline
  numbers per kind) and the flags under the scenario's PASS/FAIL or BENCH line. A benchmark only shows them.
- `81-pillar-vortex-idle-defend-death` (pass/fail): dies idle at the Vortex Pillar; respawn time is not measured (the
  reflex "defending" the corpse read as auto-defend uptime 1% in instance 0). `81-pillar-vortex-idle-defend-uptime`
  (benchmark): the real kit (Hallowed Repeater, Chlorophyte) idle with auto-defend, god mode: uptime ~98%.
- `87-metrics-cobweb-cut` (pass/fail): scenario 86's cobweb corridor with a pickaxe must stay below every movement
  flag; `87-metrics-cobweb-wade-control`: the same without a tool must count ≥ 60 web ticks (the flag fires).
  `87-metrics-ledge-run`: scenario 86's ledge course (no natural spawns): at most 1 full stop, slowPct < 5,
  walk/route < 1.3, no movement flag. Checked against the walk from before the edgejump fix (feat/v1 with 1101b9a
  reverted): ledge course 4 full stops (20/min, flagged), slowPct 6, walk/route 1.46, 18.4 s (now 0-1, 0, 1.15,
  ~11.7 s); cobweb corridor with a pickaxe 1073 web ticks (flagged; now 5): both 87 scenarios fail on that build.

- Full stops, causes and planned stops (flowhook): a "full stop mid-path" is a tick standing still (< 0.05 px/tick) on
  flat ground right after running or being in the air, in a walk / jump / fall step: mostly a landing with no sideways
  speed, after which the walk needs ~12 ticks to get going again (the user's "it stops at that block for a fraction of a
  second"). `get_metrics` now returns `stopCauses` (cause → count) and the stop flag names the top two ("…; mostly
  Walk→Fall 31, replan 12"): `replan` (a new path took over within 30 ticks), `after reflex` (a reflex had the controls
  within 45 ticks), `torch` (pausing to place one), `before Dig` / `before BuildPlatform` / … (work within the next 3
  steps), `Walk→Jump` (the step it stopped in → the next move of another kind), `path end`, else the step's kind
  (`StopCause.Of`). Not counted (planned, `PlannedStop`): standing at the stand the next step works from, and the 12
  ticks after a work step ended (the landing on a platform a climb just placed); with the old rules a third of all
  "stops" were those. Reproduced without the game: the real-terrain fuzz (640 walks over terrain crops) counts the same
  metric: 45.4 stops per minute of walking with the old rules (instance 0: 49-58), 43.0 with the planned-stop rules on
  feat/v1 e6f3992, 34.4 after the flowhook change (1499 → 1022 stops, path ticks 125 k → 107 k); `STOP_DEBUG=1` lists
  the stops by the step that just ended and the one that follows. What is left: landings in vertical jump chains
  (zigzag climbs: no sideways speed to keep), turns, drops whose landing has no room to run on.
  `114-cave-mix-course-bench` (dark corridor with plugs, pits, torches and a rope underground) does not reproduce it
  (0-4 stops a run): a flat corridor has no landings.
- Bridge speed (bridgerun): `143-bridge-speed-open`, `143-bridge-speed-rock`, `144-bridge-uneven-ash` (benchmarks,
  variants `running` vs `run: false`) and `147-bridge-pieces-leftward` (pass/fail) measure build_platforms on a 200-tile
  Stone Block row with `clear_above 3`; every one expects `result.misplaced` 0 (our blocks found above the row, the
  user's "placed too high, then destroyed"; also the `Misplaced` play metric). Open air: 72.6 → ~33 game s of build
  (2.75 → 6 tiles/s, the item's use time); 360 tiles of ash to tunnel: 162 → ~126 s (mining-bound); see
  [bosses/wall-of-flesh.md](bosses/wall-of-flesh.md) for the spawns A/B. Bench runs with `print_result` now print the
  task result under the BENCH line.
- Flow and hook scenarios: `110-flow-chain-course(-bench)` (landings followed by another jump, a step-up, a drop, a
  turn; `allow_hook: false`): move_to 13.7-13.8 s on feat/v1 e6f3992 → 12.1-12.2 s (3 runs each).
  `111-hook-cliff20`, `112-hook-gap12`, `113-hook-shaft60` (+ `-bench` with the `allow_hook false` variant): see
  [hook.md](hook.md).
- `98-goblin-town-fight-move` (benchmark): a sky town (two wooden houses with doors 3 tiles apart, a low wall) and 12
  goblins; Musket with auto-defend. Variants: move_to `defend:false` across the town, move_to with auto-defend pausing,
  attack all kite then pick_up_items, and attack all kite over 3 waves then pick_up_items (3 runs each). Before
  (feat/v1 38a7477) → after the fight-move fixes: move_to defend:false uptime 0-5% → 80-91% (0 → 9-12 kills, damage
  taken 87-178 → 69-212); attack waves 47-65 replans → 2-4, 3-8 route switches → 0-2, 0-3 oscillations → 0, hits
  4-10 → 2-3. `98-goblin-town-passing-fire` and `98-goblin-town-kite-waves` are the pass/fail checks (uptime > 50%;
  ≤ 1 oscillation, ≤ 12 replans).
- Run kind: a run's walk, route and replans belong to the task (`MetricSample.RunKind`) even when auto-defend owns its
  first tick (that is how "auto-defend: walked 7.2x the first planned route" came about in instance 0); a walk to a new
  goal (the next drop, attack's next walk) adds its first plan to the route instead of counting as a replan; "hits in a
  shaft" needs a passage open above with walls above the head and a hitter above the body (`ShaftShape`), so goblins
  walking in between two houses' doors no longer count.
- Tool swings (`toolSwings` / `deadSwings`): vanilla hits every `useTime` ticks at the cursor of that update, not once
  per animation at the tile aimed at when it began (Nightmare Pickaxe: a hit every 15 ticks, an animation every 19), so
  a swing counts as effective when any update during its animation changed the tile under the cursor it used (the tile
  is read before the update at the end of TaskHost's tick, `PlayMetricsHost.AfterControls`, and after it in the next
  sample). A swing is counted for the kind that started it; one a reflex takes over before it hit anything (auto-defend
  releases "use", so vanilla's remaining hits never come) is cut, not counted. The client log gets a `[metrics] dead
  tool swing (kind): item at (x,y) tile T, from (px,py), in reach R, protected P` line at most every 10 s.
  Instance 0 flagged "move_to: 11 of 35 tool swings did no damage" and "auto-defend: 6 of 10" in a surface town: both
  were the old judge (it watched the tile under the cursor when the animation began, and counted a task's swing judged
  after auto-defend took over for auto-defend). `98-metrics-*` (pass/fail, at most 1 dead swing): `tunnel-hill` (move_to
  through a grassy dirt hill, zombies about; the old judge counted 11 of 39, 3 of 23, 1 of 57 on three runs, now 0),
  `mine-zombies-defend` (mine_area a stone block while zombies arrive: the old judge 1-2 dead for auto-defend and 6-7
  for mine_area per run, now 0-1 of ~130), `dig-town-night` / `dig-town-goblins` (dig down beside a spawn-bed house, sunflowers
  and plants, at night / with goblins; old 3-6 dead per run, now 0), and the control `dead-swing-control` (a Copper
  Pickaxe at Lihzahrd Brick: every swing dead).
  Only tools are judged: a swing whose hand a weapon takes before it hit (auto-defend's or passing fire's Musket) is
  cut, like a reflex takeover. Instance 0: `dead tool swing (dig_column|mine|mine_area): Musket at (...) tile -1`: the
  pickaxe's swing reopened on the update whose hit broke the tile, the Musket took the hand before the next hit, and
  the open swing aged out as dead (the log named the item held when it was judged; it now names the tool).
  `134-metrics-mine-musket-defend` (mine_area a stone block while six zombies arrive, Musket auto-defend; at most 1
  dead swing): 5 of 5 pass on both builds (the timing is rare in the engine; the exact sequence is a Core test).

Use it as a regression check for "obvious" inefficiencies: when a fix lands, add `expect.metrics`/`no_flags` to its
scenario so a later change that brings the slowdown back fails. Measured on instance 3 (feat/v1 + metrics): ledge run
(86) plain slowPct 0, 1 stop, walk/route 1.15-1.2; cobweb corridor with a pickaxe 5 web ticks, without a tool 1025 (flagged);
King Slime (05) attack uptime 86%, 24 dodges; Goblin Army defend (79, Musket) auto-defend uptime 94%, dodges without
attacking 1.7%; explore down 40 (86-dig-walkers) 73 tool swings, 4-5 without damage.

## Game-thread time (get_perf) in engine scenarios

`"expect": {"perf": {"task:explore_caves.maxMs": "<16", "task:explore_caves.slow": "<=3"}}` checks `get_perf` rows
(reset right before the steps): keys are `name.field` with field `maxMs`, `avgMs`, `slow` (measurements over 8 ms) or
`count`; a name that never ran is 0. `"print_perf": true` (or a list of name prefixes, e.g. `["task:", "caves.",
"move."]`) prints the rows under the result. The numbers are milliseconds of the game thread per measured piece, so
they hold at any timescale; the first run after a mod (re)load includes JIT (`update.jit`), so judge the second run.
`expect.result` keys may be dotted (`"hazards.length": ">=3"`).

explore_caves' own rows: `caves.survey_step` (copying tiles for a decision, 2000 a tick, and collecting the result),
`caves.decide`, `caves.leg` / `caves.pot` / `caves.tunnel` / `caves.descend` / `caves.relocate` (the sub-task's tick),
`caves.break_check`, `caves.scan` (`caves.scan_valuables`, `caves.scan_hazards`), `caves.reveal_count`,
`caves.torch_check`; walks: `move.start_plan`, `move.poll_plan` (`move.plan_step`), `move.follower`.

`scripts/engine-test/gen-big-cave.mjs` writes the `88-*` scenarios (seeded, so they can be regenerated):

- `88-caves-big-perf`: a closed 200x110 stone/dirt box underground with worm caves, 40 cobweb pockets, 40 pots, 8
  chests, 2 Life Crystals, ore veins, natural spawns, god mode; explore_caves 150 s with `collect_pots`. Instance 0 had
  logged 255 `[perf] slow: task:explore_caves` lines in 10 minutes (ticks of 14-70 ms).
- `88-caves-big-full-junk`: the same kind of cave, all 50 slots taken, nothing valuable to dig: no item may be noted as
  left behind (`ignore_junk`), no oscillation.
- `88-caves-full-valuable-pause`: a full inventory and ore veins everywhere: the first ore a walk digs through fails
  the call with "inventory full: … cheapest stacks: …".
- `88-caves-trap-only-way` / `-alternative`: a pressure plate wired to Explosives under a corridor floor: alive at
  full life, `result.hazards` lists the plate and the charges. `88-caves-max-damage`: four zombies, no weapon,
  `max_damage: 60`: fails with "took N damage during this call (max_damage 60)".
- `88-web-*`: move_to / pick_up_items through dense cobweb pockets (every cell a web), starting inside one with a
  torch in hand, and down a pit hung with webs.

## 4. Other speed-ups

- **Reuse running instances.** Scenarios rebuild their own terrain, so `engine-test.sh` runs on instances that are
  already up; only a new mod build needs `instance.sh build` + `reload N` (~25 s; tModLoader can't swap a mod's
  assembly without reloading all mods, which costs about the same).
- **Parallel instances.** `-i 1,2,3` spreads the scenarios over three instances (each ~1-2 GB RAM; with drawing off
  the GPU cost is small).
- **Startup.** Test instances load only LlmPlayer (`enabled.json`) and skip the menus with the auto-load file
  (menus and world loading are always drawn: the fast-dev modes apply in a world only). The auto-load waits 3 s at the title screen for input profiles to settle;
  that could be shortened for test instances if it proves safe.
- **Change speed without restarting:** `scripts/instance.sh speed N --timescale 4` / `--render minimal` / `--watch`.

## Command reference (bridge only, never MCP tools)

| Command | Gate | Reply |
|---|---|---|
| `dev_timescale {factor}` | test instance | `dev_status.fastDev` |
| `dev_render {mode}` | test instance | `dev_status.fastDev` |
| `dev_setup {...}` | test instance, in a world | what was done |
| `dev_npcs` | test instance | truth probe for measuring boss mechanics (never fair): every active NPC (centre, size, velocity in tiles/tick, life, defense, damage, ai slots) and hostile projectile, the player's own projectiles (`own`: type, identity, centre, velocity, timeLeft, minion) and the cursor, the player's centre, velocity, life, Horrified / The Tongue |
| `dev_controls {segments: [{ticks, left?, right?, jump?, down?, up?, use?, hook?, aim_x?, aim_y?}]}` | test instance | starts a task that holds those keys for `ticks` each (max 3600 in all) and records the player's motion every tick; `hook` presses the grapple key with the cursor on tile (`aim_x`, `aim_y`); `get_task` → result `{stats: {wingTimeMax, rocketTimeMax, accRunSpeed, ..., hook: {name, type, shoot, shootSpeed}}, rows: [[t, x, y, vx, vy, wingTime, rocketTime, jump, grounded, hook, hookX, hookY, fallStart]]}` (px, px/tick; hook: -1 none, 0 flying, 1 coming back, 2 latched). How the flight model ([flight.md](flight.md)) and the grappling hook ([hook.md](hook.md)) were measured |
| `dev_status` | none | adds `fastDev {testInstance, testInstanceReason, timeScale, render, ups, fps, engineFramesPerSecond, gameUpdateCount, extraUpdateEffect, headlessPasses, headlessError, launchNote}` and, in test instances, `world {spawnX, spawnY, maxTilesX, maxTilesY, worldSurface}` |

Launch options (test instances; ignored with a log line elsewhere): `-llmrender off|minimal|full`,
`-llmtimescale 1..8|max`. `instance.sh start/reload N` passes `--render` (default `off`) and `--timescale`
(default `max`); `--watch` = `--render full --timescale 1`.
