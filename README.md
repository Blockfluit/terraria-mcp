# terraria-mcp

Let an LLM play Terraria **as your character**. You play normally. When you press **Insert**, the AI
takes over through an [MCP](https://modelcontextprotocol.io) server, and a pulsing border plus an "AI IS PLAYING"
banner show it has the controls. Press **Insert** again to take control back.

```
MCP client (e.g. Claude Code)
   │ stdio
mcp-server/   TypeScript MCP server (runs in WSL / Linux / Windows)
   │ TCP, newline-delimited JSON (port 7878)
mod/LlmPlayer tModLoader mod inside Terraria
   └─ mod/Core  pure C# library: pathfinding, path following, map rendering, tasks
```

Everything the MCP server exposes (tools, events, error codes, environment variables) is documented in
[docs/MCP.md](docs/MCP.md), with a generated per-tool reference in [docs/MCP-tools.md](docs/MCP-tools.md).

## What the AI can do

- **See fairly.** It only sees tiles you've explored or that are lit near the screen, shown as an
  ASCII map with a legend. Unknown tiles show as `?`. Spelunker, Hunter and Dangersense potions
  widen its view the same way they widen yours.
- **Read a fight at a glance.** `get_entities` shows each enemy's velocity, contact damage and defense,
  flags bosses (always listed first), and includes visible hostile projectiles. `get_state` counts nearby
  hostiles, lists every living boss with its health (like the vanilla boss bar; its position only while visible), and names events such as
  a blood moon or goblin army. `get_inventory` tags items as weapon (with damage), heal, ammo, consumable,
  placeable, or pickaxe/axe/hammer power. Weapons also show their use time, mana cost and the ammo type they fire,
  and ammo stacks show their damage and ammo type, so the LLM can choose what to fight with.
- **Move smartly.** `move_to` plans an A* route over the real tile grid. The route walks, jumps,
  drops through platforms, swims, digs with your best pickaxe, and places platforms to cross gaps
  or climb out of shafts. It opens doors in its way like a player does (right-click, normal reach)
  and closes them again behind itself, so it can walk in and out of houses without letting zombies in. The route-following code is tested against a physics simulation of
  vanilla movement.
- **Explore and dig.** `explore` walks toward the farthest visible ground in a direction. When there's
  nothing visible to walk to, it digs with your best pickaxe: a 2-wide shaft straight down (you drop as the floor
  goes, and `move_to` climbs back out with platforms) or a 3-tall tunnel left or right. It only digs tiles it can
  see. It stops with a reason before lava or water next to the hole, protected tiles, tiles too hard for your
  pickaxe, or a drop longer than a safe fall. In the dark it places torches from your inventory, like you would:
  it lights a tile it needs to see, and it places a torch every ~10 tiles underground. The result reports tiles
  covered, tiles dug, torches placed and why it stopped. `allow_dig` and `torches` turn each part off.
- **Gather, build, fight.** It can mine, chop trees, pick up items, place, craft (only with real
  ingredients and stations), equip, use items, attack, and talk to NPCs.
- **Mine what it needs.** `mine_vein` mines one whole ore vein from any of its tiles, or a set number of
  tiles of any block (`max`, e.g. 20 Stone), without the surrounding rock. `find` locates ore and,
  with `category: "block"` and a name, blocks like Stone, Sand or Clay. Mining walks to a spot in reach,
  builds a platform to stand on in a shaft, or digs toward a tile no open spot can reach.
- **Explore caves and loot them.** `explore_caves` explores underground through the open cave space, frontier by
  frontier: it walks to a known ledge next to the nearest reachable edge between known open space and unknown
  tiles (digging only through walls up to 3 tiles thick to reach the next cave), lights the dark opening with your
  torches, looks, and moves on. Started on the surface it first goes underground (walking or digging a shaft down).
  When a cave pocket is exhausted it tunnels toward the nearest large unrevealed region (down preferred, else
  sideways; at most 40 tiles per tunnel, never toward known lava, through liquids or into unsafe drops) and explores
  again as soon as it breaks into open space (`tunnels`/`tunnelled` in the result). It never walks through lava, skips
  openings next to it and keeps to safe falls. It stops when something you asked for comes into view (`stop_on`:
  life crystals, chests, the Enchanted Sword shrine, pots, ore, altars, orbs, Fallen Stars), when time is up or when
  nothing reachable and no safe tunnel is left, and reports what it found, tiles revealed, torches placed and every
  Life Crystal seen (`lifeCrystals`; a Life Crystal coming into view stops it with its coordinates).
  `collect_pots` breaks pots on the way. `find` with `category: "valuable"` lists the same things by name
  ("Life Crystal", "Pot", "Locked Gold Chest", "Demon Altar", "Shadow Orb (don't break)"…). `collect` breaks a pot,
  life crystal, life fruit or the sword in stone with your pickaxe and picks up what drops. `loot_chest` opens a
  chest, presses *Loot All* and closes it again.
- **Blast what a pickaxe can't break.** `blast` throws a Sticky Bomb, Bomb, Sticky Dynamite or Dynamite (default:
  the smallest blast, sticky first) at a block, e.g. the Ebonstone / Crimstone around a Shadow Orb. It is the only
  path that uses explosives: `use_item`, `attack` and auto-defend still refuse them. Before throwing it checks every
  real tile within the blast radius (vanilla: 4 tiles for bombs, 7 for dynamite) plus a 2-tile margin around the
  target and the predicted landing spot, and refuses if that holds furniture, a chest, door, bed or crafting station,
  an NPC house or the spawn area, loot (Life Crystals, pots: collect them first) or an orb (only with `allow_orb`;
  the third orb also needs `allow_boss_summon`). Altars and other explosion-proof blocks are fine. The reply lists
  the blocks it expects to destroy. It picks a stand outside the explosion's damage area plus a margin and a throw
  predicted with the real throw speed and gravity (only through tiles the player can see), walks there, throws with
  real controls, stays clear (backing off if the bomb rolls close) until the fuse runs out, retries once if the
  target survived, and picks up the drops. Auto-defend can't interrupt it from the throw to the explosion. A target
  buried in rock is refused with the closest reachable spot, so the LLM blasts its way in layer by layer.
- **The LLM decides the fight; the mod reacts.** The LLM picks the weapon (`weapon`: name or slot), the ammo
  (`ammo`) and the strategy (`strategy`: `kite` keeps `keep_distance` tiles and keeps running, `hit_and_run` steps
  in, swings and backs off, `hold` stands its ground, `flee_and_shoot` keeps moving away while it shoots). The mod
  only does what has to happen within a second: aiming, dodging and stepping. Without a choice, `auto` picks the
  highest damage per second after the target's defense, but that is only a convenience. In a real boss fight it
  once switched to a useless Wand of Sparking. A chosen weapon that becomes unusable (gone, out of ammo or mana)
  falls back to the best alternative, with a `weapon_switch` event, until it works again. With `fallback: false`
  the attack stops instead. The chosen ammo is moved to the front of the ammo slots and put back afterwards. The
  progress and result report the weapon, ammo and strategy used and every switch. `set_reflexes` takes `weapon` and
  `ammo` for auto-defend too.
- **Fight without trading hits.** `attack` predicts when an enemy is about to touch the player (from its hitbox
  and velocity) and backs off or jumps instead, never into a hole or lava, while it keeps swinging or shooting.
  Melee becomes hit-and-run. `target: "all"` clears every visible hostile nearby in one call. Below a life
  threshold with no healing potion available, it retreats and reports "low life". The result reports kills,
  damage taken, duration and dodges. This movement is also tested against the physics simulation.
- **Fight bosses.** When the target is a boss (`target: "boss"` picks the nearest one in sight, else a living boss that is not on screen yet, e.g.
  right after the summon item: it then stands ready until the boss shows up; out of sight it goes by the last sighting,
  never the real position), `attack` switches to arena mode. It never pathfinds and never leaves the arena
  (`arena: {x1, x2}`, by default the walkable ground or platform span around you, up to 50 tiles each way). With a bow
  it kites back and forth across the arena and shoots with lead aim. It dodges dashes sideways, by jumping, or by
  dropping through the platform under it to the row below. Servants and other minions about to reach you get shot
  first (`kill_minions`), then it goes back to the boss. If the boss leaves the screen it stays the target. The task
  fails with "boss fled" only when the boss despawns alive (the Eye of Cthulhu at dawn). `heal_below` raises the
  quick-heal threshold while the fight runs. The strategy applies in arena mode too (kite and flee_and_shoot run
  across the arena, hit_and_run steps in and out, hold stays put). When the chosen ammo runs out, the next stack of
  the same ammo type fires, and once none is left `attack` falls back to another weapon (or stops with
  `fallback: false`). The result adds potions used, ammo left, and the
  boss's life left in percent if it survived. Build the arena first: `build_platforms` with 2-3 rows about 5 tiles
  apart, so you can jump between them. `get_boss_info` gives short facts about the Eye of Cthulhu and King Slime:
  summon item and recipe, spawn rules, when it leaves, and whether this world has beaten it. In a simulated fight
  against an Eye-of-Cthulhu-like dasher on a 3-level platform arena, kiting takes about 25-50% fewer hits than
  standing still.
- **Build bigger things.** `build_platforms` lays whole rows of platforms or blocks (bridges, floors,
  stacked platform rows): it walks along, stands on what it just built and places every tile in reach
  before moving on. Occupied tiles, NPC houses and tiles with nothing to attach to are skipped and
  reported. `mine_area` likewise skips protected or unminable tiles instead of failing.
- **House town NPCs.** `build_house` builds a valid NPC house with the player's own items and reach: a frame of
  blocks (Wood first), a door, background walls on every inside tile, a table, a chair and a torch. Without `x,y` it
  picks the nearest flat, clear spot it can see. Before it starts it works out the full bill of materials, crafts what
  it can (walls 4 per block, door, chair and table at a Work Bench in range; torches from Gel), and fails with exact
  counts if anything is still short (no Work Bench in range: it places one on the new floor inside, where it doubles as
  the table). When no spot fits it names the cheapest fix (lay a floor with `build_platforms`, chop these trees).
  Reruns at the same `x,y` keep what is already built and place only what is missing; `place_bed: true` adds the bed
  and sets the spawn point. It builds from inside, walks out through the door, then runs vanilla's housing
  query and reports valid or vanilla's reason. `check_housing` runs that same query on any room, lists which town NPCs
  live in the world and which are homeless, and says which useful NPCs (Merchant, Nurse, Arms Dealer,
  Demolitionist, Dryad…) could move in now, or what they still need. `get_state` shows homeless NPCs and NPCs ready
  to move in.
- **Manage gear and supplies.** `equip` can target a specific accessory slot, and `unequip` takes
  items off. `craft` with `with_intermediates` crafts missing ingredients first from what you have
  (Sand → Glass → Bottle → Lesser Healing Potion). `buy` purchases from a town NPC's shop with your
  own coins, at the shop's real price.
- **Use chests and beds.** `open_chest` walks to a chest (or dresser, piggy bank, safe, ...) and opens
  it the way your right-click does; only then does the AI see what's inside. `chest_deposit` /
  `chest_withdraw` move items like shift-click, or use the chest's own *Deposit All*, *Quick Stack* and
  *Loot All* buttons, and never drop or delete an item that doesn't fit. Locked chests, trapped Dead
  Man's Chests and chests someone else has open are refused; keys are never used up. The chest closes
  when the AI is done (`close_chest`), starts another task, walks away, or hands control back.
  `use_bed` sets your spawn point at a bed, with the game's housing rules and failure messages.
- **Survive while thinking.** Reflexes auto-attack nearby hostiles and quick-heal while the LLM
  thinks. Under water they surface for air when breath drops below 45% (even mid-attack) and
  resume the task once breath is back; where no air can be swum or waded to (a non-swimmer in a deep
  steep pond, a flooded shaft, a water tunnel under rock) they start at 80% and build up (platforms
  or blocks) or dig up through the rock to the nearest air instead; walks never dig a tile with
  water, honey or lava above or beside it; routes never stay under water for more than ~11 tiles in
  a row (no limit with gills), and `get_state` shows `breath` while it isn't full. You can optionally pause the world while the AI is idle.
- **Keep playing unfocused.** While the AI drives, the game keeps running when the Terraria window
  isn't focused, so you can type in your terminal.

### Safety

The AI plays on your real saves, so the mod enforces these rules:

- It never cheats. There's no teleporting or item spawning. Every action uses your real controls,
  with normal reach, tool power and cooldowns.
- The AI may switch AI mode on itself (`request_control`), but only your hotkey takes control back, and it cancels the running task at once. After you take control back, the AI cannot take it again until you hand it over with the hotkey (or restart the game).
- The first time you hand over control in a session, it backs up your `.plr` and `.wld` files to
  `Documents/My Games/Terraria/tModLoader/LlmPlayerBackups/<timestamp>/`. It keeps the newest 5.
- It never breaks chests, furniture, doors, crafting stations, anything inside an NPC house, or
  blocks near spawn. It never attacks town NPCs or critters. Natural cave loot is the exception: pots, life
  crystals, life fruit and the Enchanted Sword shrine's sword may be broken (but not in an NPC house or near spawn).
  Shadow Orbs, Crimson Hearts and altars are never broken: breaking an orb has world effects.

## Setup

Prerequisites:

- Terraria with **tModLoader** (free on Steam). Launch it once and open *Workshop → Develop Mods*
  so `ModSources` exists.
- The **.NET 8 SDK on Windows**: `winget install Microsoft.DotNet.SDK.8`.
- **Node.js 20+**, for the MCP server.
- Optional: the .NET 8 SDK in WSL/Linux, to run the Core tests.

### 1. Build the mod

From WSL:

```bash
scripts/build-mod.sh
```

The script copies the mod into your tModLoader `ModSources` folder, then builds it with the
Windows `dotnet`. The script finds the Documents folder itself; set `TML_MODSOURCES` to override.
`LlmPlayer.tmod` lands in tModLoader's `Mods` folder. Enable **LLM Player** in *Workshop → Manage
Mods* if it isn't already enabled.

### 2. Build and register the MCP server

```bash
cd mcp-server && npm ci && npm run build
claude mcp add terraria -- node "$PWD/dist/index.js"
```

The server finds the game at `TERRARIA_HOST` (default: the WSL default gateway, i.e. the Windows
host) and `TERRARIA_PORT` (default 7878). The first time you load a world, Windows Firewall asks
about tModLoader listening on port 7878. Allow it on private networks.

### 3. Play

1. Load a world in tModLoader.
2. Press **Insert** (rebindable under *Settings → Controls*, mod keybinds). A pulsing cyan border and an
   "AI IS PLAYING" banner appear. Switch to your MCP client however you like: while the AI drives your own
   keys and mouse do nothing in game, and the game keeps running while its window is unfocused.
3. Ask your MCP client to play, for example: *"Gather wood, make a workbench and wooden tools, then
   find some copper."*
4. Press **Insert** again (in the Terraria window) to take control back. Nothing else does: if the character
   dies, its current task is cancelled but the AI keeps control. Leaving the world also hands control back.

A good loop for the LLM is `get_state` → `get_map` → an action → `wait_for_task`.

## Configuration

In game: *Workshop → Manage Mods → LLM Player → Config*.

| Option | Default | Meaning |
|---|---|---|
| Port | 7878 | TCP port the mod listens on. `-llmport N` on the command line or the `LLMPLAYER_PORT` environment variable override it; a taken port moves to the next free one (see test instances below) |
| BindAddress | 0.0.0.0 | Use `127.0.0.1` if your MCP client runs on Windows or WSL uses mirrored networking |
| ProtectSpawnRadius | 20 | Blocks within this many tiles of spawn are never broken |
| BackupKeep | 5 | How many save backups to keep |
| AutoDefend | on | Reflex: attack hostiles in reach (or that just hit you) while idle, moving, gathering, placing or picking up; the task pauses and resumes after the fight (not during `attack`) |
| QuickHealThreshold | 0.35 | Reflex: quick-heal below this fraction of max life (an `attack` with `heal_below` raises it while it runs) |
| PauseWhenIdle | off | Singleplayer only: pause while the AI is driving but has no task |
| ShowPathOverlay | on | Draw the planned path in game |
| DevCommands | off | Allow `dev_save_and_exit` (save and quit the game) for `scripts/dev-reload.sh`, see below |

`set_reflexes` changes the reflex options at runtime, and also sets which `weapon` and `ammo` auto-defend uses
(default `auto`).

## Development

```bash
export PATH="$HOME/.dotnet:$PATH"
dotnet test mod/Core.Tests        # pathfinding, follower physics sim, map, tasks, bridge, ...
cd mcp-server && npm test         # MCP server
scripts/build-mod.sh              # compile and package the mod
```

The design and implementation plan are in `docs/superpowers/`.

### Development: one-command reload

tModLoader refuses to build the mod while it's loaded, and only the menus can load a world. From WSL,

```bash
scripts/dev-reload.sh
```

does the whole loop: it saves and quits the game, rebuilds the mod, relaunches tModLoader through Steam,
re-enters the same character and world, then calls `request_control` to switch AI mode on.

Enable it once: in game, *Workshop → Manage Mods → LLM Player → Config*, turn on **DevCommands**. It's off by
default because anyone who can reach the bridge port (BindAddress `0.0.0.0` listens on your LAN too) could then
close your game. It always saves first, but set BindAddress to `127.0.0.1` if you use mirrored networking.

How it works:

1. The script finds the game like the MCP server does (`TERRARIA_HOST`, else the WSL default gateway; port
   `TERRARIA_PORT`, default 7878). It sends the bridge command `dev_save_and_exit {"reload":true}` (not an MCP
   tool). The mod runs the same code as the in-game *Save & Exit* button: the player and the world are saved.
   It writes `LlmPlayerAutoload.json` to `Documents/My Games/Terraria/tModLoader/` and exits the way the title
   screen's *Exit* button does. The command only works in single player, and it refuses while an item is held
   on the mouse cursor. At the title screen it just exits.
2. The script waits up to 60 s for the port to close and the tModLoader process to end. It never kills the
   game. If the game is running but the bridge doesn't answer, the script stops without doing anything.
3. `scripts/build-mod.sh`, then `steam://rungameid/1281930`.
4. At the title screen, once per launch, the mod reads the autoload file and deletes it before doing anything,
   so it can't loop. It then picks that player and world and presses *Play* for you. If something doesn't
   match (unknown name, Journey mode mismatch, a file older than 10 minutes), it shows the reason on screen and
   loads nothing.
5. The script waits up to 5 min for `get_state` to answer, prints it, and calls `request_control`. A freshly
   launched game lets the AI take control, so the AI drives right away. Press **Insert** at any time to take
   control back. After that, only your own Insert hands control over again in that game session. If the call
   is refused (for example, the player is dead), the script tells you to press Insert.

Options: `--player NAME --world NAME` enters a different save, which also works when the game isn't running.
`--no-build` skips the build. `--no-launch` stops after the build. `scripts/test-dev-reload.sh` checks the
script's argument handling.

### Development: test instances

Several tModLoader clients can run at once, so features can be tested in parallel and without touching your real
world. Instance 0 is your main game (port 7878, your real saves, `scripts/dev-reload.sh`). Test instances 1, 2, ...
are extra clients with their own throwaway save folder (`%LOCALAPPDATA%\LlmPlayerInstances\<N>`, override with
`TML_INSTANCES`), their own bridge port (7878 + N) and their own copy of the built mod:

```bash
scripts/instance.sh start 1            # copy player + world + mod, launch, auto-load, request_control
node scripts/play/call.mjs --port 7879 get_state     # or TERRARIA_PORT=7879
scripts/instance.sh status             # pid, port and get_state of every instance
scripts/instance.sh build              # build this checkout into <instances>/_build only (main game untouched)
scripts/instance.sh reload 1           # save & exit, recopy the newest mod build, launch again
scripts/instance.sh stop 1             # save & exit (--force kills it if the bridge doesn't answer)
scripts/instance.sh log 1              # path of that instance's client log (log 0: the main game's)
```

- Saves: on the first start (or with `--fresh`) the script copies the main game's last player (with its map) and
  world, or `--player NAME --world NAME`, into the instance folder. The copies are the instance's own from then on:
  your real files are only ever read. Worlds are looked up in `<instances>/templates/Worlds` first, so a small test
  world can be made once in an instance (title screen → New World) and kept with `scripts/instance.sh template N`.
- Launch: `dotnet tModLoader.dll -tmlsavedirectory <folder> -llmport <port>` straight from the install folder, not
  through Steam (Steam only starts one copy of an app). `-tmlsavedirectory` makes that folder `Main.SavePath`, so
  the instance has its own `config.json`, `ModConfigs`, `Mods`, `Players`, `Worlds`, autoload request
  (`LlmPlayerAutoload.json`) and status file (`LlmPlayerInstance.json`, the port the bridge got). Only our mod is
  enabled (`--all-mods` copies your mod list), the window is 1024x640 (`--res`), sound and backgrounds are off.
  DevCommands is on in the instance's config.
- Mod builds: each instance runs a copy of `LlmPlayer.tmod`, so building never touches a running instance.
  `scripts/instance.sh build` packages into `<instances>/_build/Mods` (tModLoader's `-tmlsavedirectory` passed
  through `ExtraBuildModFlags`), so the main game can keep running too. `start`/`reload` use the newer of that build
  and the main `Mods/LlmPlayer.tmod` (`--mod main|build|PATH` to choose).
- Logs: all clients log to the install's `tModLoader-Logs`; the second client that starts gets `client2.log` and
  so on. `scripts/instance.sh log N` finds the right one by the "save path" line the mod logs.
- Several MCP clients: register one MCP server per instance with its own `TERRARIA_PORT`, e.g.
  `claude mcp add terraria-test1 -e TERRARIA_PORT=7879 -- node /path/to/mcp-server/dist/index.js`.

- Speed: test instances start with drawing off and the time scale at max (`--render off --timescale max`; `--watch`
  for normal drawing at 1x, `scripts/instance.sh speed N ...` to change it while running). Engine tests:
  `scripts/engine-test.sh -i 1,2` runs `scripts/engine-test/scenarios/*.json` in parallel. Both only work in test
  instances; details in [docs/FAST-DEV.md](docs/FAST-DEV.md).

`scripts/test-instance.sh` checks the script's argument handling.

## Status

v1. Everything that doesn't need the game is covered by automated tests. In-game behaviour still
needs a full playtest. Multiplayer isn't supported yet.
