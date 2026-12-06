# What the MCP server provides

`mcp-server/` is the MCP server an LLM client (e.g. Claude Code) talks to. It owns no game logic: every tool except
`wait_for_task` forwards to a bridge command of the same name in the LlmPlayer mod and returns the mod's reply, with
the mod's events attached. This page covers the whole surface. The per-tool reference (descriptions, parameter
schemas, annotations) and the full prompt texts are generated from the code into [MCP-tools.md](MCP-tools.md).

| MCP feature | Provided? |
|---|---|
| Tools | Yes ([index below](#tools), [full reference](MCP-tools.md)) |
| Server instructions | Yes (`initialize` → `instructions`, text in [MCP-tools.md](MCP-tools.md#server-instructions)) |
| Prompts | Yes: `play`, `prepare_boss`, `after_death`, one `playbook-<name>` per playbook ([below](#prompts), [full text](MCP-tools.md#prompts)) |
| Resources | **No**, deliberately ([why](#why-no-resources)); `resources/list` answers "Method not found" |
| Sampling, elicitation, logging, completions | No |
| Notifications to the client | None; game events ride along in tool results (see [Events](#events)) |

Advertised capabilities are `{"tools": {"listChanged": true}, "prompts": {"listChanged": true}}` (the SDK defaults;
neither list changes at runtime).

## Server

- **Name / version:** `terraria` `0.1.0` (`SERVER_INFO` in `src/tools.ts`).
- **Transport:** stdio only (`StdioServerTransport`). stdout carries the protocol; logs go to stderr as
  `[terraria-mcp] ...`. The process exits on SIGINT, SIGTERM or when stdin closes.
- **Register:** `claude mcp add terraria -- node "$PWD/dist/index.js"` after `npm ci && npm run build`.
- **Behind it:** a TCP connection to the mod (`src/connection.ts`): newline-delimited JSON, requests
  `{"id", "method", "params"}`, replies `{"id", "result"}` or `{"id", "error": {"code", "message"}}`, and unsolicited
  `{"event": "<name>", ...payload}` lines. All JSON is camelCase. It connects lazily on the first tool call and again
  on the next call after a drop. A connect attempt times out after 3 s; each bridge call after 10 s (error `timeout`).

### Bridge clients

The mod's bridge keeps **one controlling client** and up to 7 more connections (`ClientPolicy`, `JsonLineServer`):

- The first connection is the controller; events go to the controller only.
- Any other connection may call read methods meanwhile (`get_state`, `get_map`, `get_entities`, `find`, `inspect`,
  `get_inventory`, `get_task`, `get_plan`, `get_metrics`, `get_perf`, `list_recipes`, `get_boss_info`, `get_control`,
  `ping`, `dev_status`, `dev_dump`, `check_*`) without disturbing it.
- A connection that never said `hello` (this MCP server, old scripts) or said role `control` takes over on its first
  action: the previous controller is closed ("new client replaces the previous one"), as when the only client
  reconnects. A connection that said `hello {role: "read"}` gets `read_only_client` for every other method instead.
- When the controller disconnects, the oldest connection that may act becomes the controller.

`scripts/play/call.mjs` says `hello {role: "read"}` for read methods (or with `--read`), so a probe while the MCP
server or an engine test plays no longer kicks it. This server sends no hello and needs no change.

### Environment variables

| Variable | Default | Meaning |
|---|---|---|
| `TERRARIA_HOST` | WSL default gateway from `/proc/net/route` (the Windows host), else `127.0.0.1` | Host running tModLoader |
| `TERRARIA_PORT` | `7878` | Bridge port (must match the mod config's `Port`) |

There are no others. The mod side is configured in game (*Workshop → Manage Mods → LLM Player → Config*): `Port`,
`BindAddress` (default `0.0.0.0`), `ProtectSpawnRadius`, `BackupKeep`, `AutoDefend`, `QuickHealThreshold`,
`PauseWhenIdle`, `ShowPathOverlay`, `DevCommands`.

## Tools

How every tool behaves:

- **Arguments** are validated twice: by the zod schema in `src/tools.ts` (MCP-level validation error), then by an
  optional cross-field `check` (e.g. "give exactly one of item or slot"), which returns a `bad_params` tool error
  without calling the mod. `undefined` arguments are stripped before forwarding.
- **Success** is one text content block holding the mod's JSON result. If events arrived since the last tool call
  they are added as `events: [...]` (an object result gets an `events` key; any other result becomes
  `{"result": ..., "events": [...]}`).
- **Failure** is `isError: true` with the text `<code>: <message>`, then (for `user_has_control`) a hint to call
  `request_control` or ask the user, then `events: [...]` when there are any.
- **Kinds:** *read-only* tools observe and work while the user drives (annotation `readOnlyHint: true`).
  *Async task* tools start a task in the mod and return at once; only one task runs at a time and a new one cancels
  the old, so follow with `wait_for_task` or poll `get_task`. *Instant action* tools act and return the outcome.
  All non-read-only tools carry `readOnlyHint: false, destructiveHint: false`, and all of them except
  `request_control` fail with `user_has_control` while the user has control.
- **`wait_for_task`** is the only tool implemented in the server: it polls the mod's `get_task` every 250 ms until
  the current task is no longer running or `timeout_s` (default 30, max 300) passes, and returns
  `{timed_out, report}` (`report: null` with a note if no task has ever run). Task status arrives as a string
  (`running`, `succeeded`, `failed`, `cancelled`); a numeric enum from the mod is normalized.
- **Compact plan views** (mcp-server/src/compact.ts): every plan view in a reply (wait_for_task, get_plan, edit_plan,
  run_plan, resume_plan, get_task, observe) shows each step as one line (`3 done mine 4.2s: <reason, 100 chars>`), only
  the steps that changed since this session last saw that plan (by its `id`; `unchangedSteps` counts the rest), and
  results only for a newly finished last step or a failed one; `verbose: true` gives the full view. Measured on a test
  instance, a 12-step plan with wait_for_task wake step_done: 4229 bytes per wake in full vs 1080 compact (12 wakes).
- **`observe`** (read-only, also for read clients): several reads in one reply from the same readers as the separate
  tools (`include`: state, entities, drops, inventory, plan, task, metrics_flags, recent_events; default state +
  entities + plan + recent_events). The inventory comes as changes since the last observe when `since_version` names
  its `inventoryVersion`. Measured on a test instance (idle scene, 20 runs): one observe of state + entities + plan +
  task 14 ms / 492 bytes vs the 4 separate bridge calls 58 ms / 585 bytes; game thread ~2 ms per observe; inventory
  1273 bytes in full vs 122 bytes as an empty change set. The bigger saving is the LLM's turns: one call instead of 3-5.
- **Think ahead** (`wake`): `wait_for_task {wake: "steps_left:N" | "step_done" | "plan_paused" | "task_done"}` returns
  early while a plan still runs (`{woke, plan_running: true, report, next}`), so the LLM thinks while the last steps
  run and appends the next ones (`edit_plan {if_version, append}`) before the queue runs dry; appended steps chain on
  with no stop, and an append within 5 s after the plan ran to its end (nothing started since) still continues it as
  the same plan. The server sends `get_task {wake, since}` (Core `PlanWake`: the mod decides; `since` = the marks of
  the wait's first poll, so a repeated wait never spins); a mod without it just waits for the end. `run_plan` and
  `edit_plan` take `wake` / `wait_s` too: the call, then that wait in the same tool call (not sent to the mod).
  `get_metrics` `gaps` measures what it saves: plan / task gaps (no task between a plan's / a task's end and the next
  task start: count, median, total s) and chained appends; the `[metrics]` log line shows them.

The index below is generated; do not edit between the markers.

<!-- BEGIN GENERATED TOOL INDEX (npm run docs) -->

70 tools. Full parameters and descriptions: [MCP-tools.md](MCP-tools.md).

**Control**

| Tool | Kind | Purpose |
|---|---|---|
| [`get_control`](MCP-tools.md#get_control) | read-only | Who drives the character right now: the user or the AI. |
| [`request_control`](MCP-tools.md#request_control) | action | Switch AI mode on; refused after the user took control back with Insert, or while dead. |
| [`set_nameplate`](MCP-tools.md#set_nameplate) | action | Name tag above the character while the AI drives (your model name); purely visual, kept across reloads. |

**Observation**

| Tool | Kind | Purpose |
|---|---|---|
| [`observe`](MCP-tools.md#observe) | read-only | Several reads in one call: state, entities, drops, inventory (or its changes since the last observe), plan, task, metrics flags, recent events. |
| [`get_state`](MCP-tools.md#get_state) | read-only | Player status (position, life, buffs, time, biome, bosses, housing, last deaths) plus recent events. Start every decision here. |
| [`get_map`](MCP-tools.md#get_map) | read-only | Fair-vision ASCII map around the player with a legend ('?' = never seen). |
| [`get_entities`](MCP-tools.md#get_entities) | read-only | Visible enemies, town NPCs, critters, dropped items and hostile projectiles, bosses first. |
| [`find`](MCP-tools.md#find) | read-only | Nearest visible ores, trees, chests, stations, beds, NPCs, items, blocks, cave valuables or plants. |
| [`inspect`](MCP-tools.md#inspect) | read-only | Exactly what is on one visible tile (tile, wall, liquid, protection, shape, pick power). |
| [`get_inventory`](MCP-tools.md#get_inventory) | read-only | Hotbar, inventory, armor, accessories, ammo and coins, with weapon/tool/consumable tags. |
| [`list_recipes`](MCP-tools.md#list_recipes) | read-only | Recipes craftable now, or every recipe for a named item. |
| [`check_housing`](MCP-tools.md#check_housing) | read-only | Vanilla housing query for a room, plus residents, homeless NPCs and who could move in. |
| [`check_biome`](MCP-tools.md#check_biome) | read-only | The game's jungle tile count here vs the threshold, and seen-tile counts along an arena (Queen Bee's enrage check). |
| [`check_bridge`](MCP-tools.md#check_bridge) | read-only | Wall of Flesh pre-fight check of the bridge row: walls, blocks, low ceilings and gaps that stop the run or hide the wall. |
| [`get_boss_info`](MCP-tools.md#get_boss_info) | read-only | Static prep facts for the bosses up to Plantera (summon, recipe, stats, tips, defeated). |
| [`get_playbook`](MCP-tools.md#get_playbook) | read-only | Playbooks for multi-step jobs (e.g. hellevator): how players do it and the decision procedure with the tools. |
| [`get_metrics`](MCP-tools.md#get_metrics) | read-only | Your own play efficiency per task kind (slowdowns, stops, route switches, attack uptime, dodges, dead swings, drops left) with flags for the worst. |
| [`save_game`](MCP-tools.md#save_game) | action | Save player, map and world now (background); the mod also saves after boss kills and every 10 minutes. |

**Tasks**

| Tool | Kind | Purpose |
|---|---|---|
| [`get_task`](MCP-tools.md#get_task) | read-only | The running task and the last finished one, with status, reason, progress and result. |
| [`wait_for_task`](MCP-tools.md#wait_for_task) | read-only, blocks | Block until the current task ends or timeout_s passes, or earlier on a running plan with wake (steps_left:N, step_done) to think ahead (MCP-server side, polls get_task). |
| [`cancel_task`](MCP-tools.md#cancel_task) | instant action | Stop the running task. |
| [`wait`](MCP-tools.md#wait) | async task | Stand still for up to 60 s with reflexes active. |
| [`run_plan`](MCP-tools.md#run_plan) | async task (a plan of steps) | Run up to 20 actions in a row with no LLM round trip between them; stop_on / pause_on conditions, per-step guards. |
| [`edit_plan`](MCP-tools.md#edit_plan) | instant action | Change the running or paused plan's pending steps or conditions (version-checked); append chains on while it runs (or within 5 s after its end). |
| [`cancel_plan`](MCP-tools.md#cancel_plan) | instant action | End the plan now or after the current step. |
| [`resume_plan`](MCP-tools.md#resume_plan) | async task | Continue a paused plan from its paused step. |
| [`get_plan`](MCP-tools.md#get_plan) | read-only | The plan's steps with status and results, its version and what stopped or paused it. |

**Movement and exploration**

| Tool | Kind | Purpose |
|---|---|---|
| [`move_to`](MCP-tools.md#move_to) | async task | A\* walk to a tile or entity: jumps, drops, swims, digs, builds platforms, opens doors, lights tunnels. |
| [`explore`](MCP-tools.md#explore) | async task | Travel a distance in a direction, digging a shaft or tunnel when nothing visible is walkable. |
| [`explore_caves`](MCP-tools.md#explore_caves) | async task | Systematic cave exploration frontier by frontier; stops when loot such as a Life Crystal comes into view; direction/bias and x_min..y_max bounds steer it. |
| [`dig_shaft`](MCP-tools.md#dig_shaft) | async task | Build or extend a main shaft lined with rope all the way (climbed both ways by move_to), optional platform stops, torches. |
| [`dig_column`](MCP-tools.md#dig_column) | async task | Dig a strictly straight column (hellevator) down; walls water out (caisson) and ropes across caves when asked, else stops with a structured reason before liquid, lava, deep caves or darkness. |
| [`clear_column`](MCP-tools.md#clear_column) | async task | Remove platforms, blocks and rope pieces left inside an existing shaft so it can be fallen again. |
| [`door`](MCP-tools.md#door) | instant action | Open or close a door within reach. |

**Gathering and mining**

| Tool | Kind | Purpose |
|---|---|---|
| [`mine`](MCP-tools.md#mine) | async task | Mine one tile with the best pickaxe (also harvests herbs). |
| [`mine_area`](MCP-tools.md#mine_area) | async task | Mine a rectangle (max 200 tiles), skipping what can't or mustn't be mined. |
| [`mine_vein`](MCP-tools.md#mine_vein) | async task | Mine a whole ore vein, or N tiles of one block type, from any visible tile of it. |
| [`chop_tree`](MCP-tools.md#chop_tree) | async task | Chop a tree (given or nearest allowed) and collect the wood. |
| [`pick_up_items`](MCP-tools.md#pick_up_items) | async task | Walk over visible dropped items in a radius. |
| [`collect`](MCP-tools.md#collect) | async task | Break cave loot (pot, Life Crystal, Life Fruit, sword in stone) and pick up the drops. |
| [`drain`](MCP-tools.md#drain) | async task | Move a liquid body away: a gravity channel into a seen space below, or Empty Buckets (lava, small pockets). |
| [`blast`](MCP-tools.md#blast) | async task | Blow up a block with a thrown explosive after a full safety check of the blast area. |

**Building**

| Tool | Kind | Purpose |
|---|---|---|
| [`place`](MCP-tools.md#place) | async task | Place one block, platform, torch or piece of furniture. |
| [`plant`](MCP-tools.md#plant) | async task | Plant grass seeds (e.g. Jungle Grass Seeds on Mud) on every reachable exposed soil tile of an area. |
| [`fish`](MCP-tools.md#fish) | async task | Fish a water pool with real clicks: walk to its edge, cast, reel in on each bite, until max catches/time or no bait. |
| [`catch`](MCP-tools.md#catch) | async task | Catch critters (bait) with a Bug Net: follow the nearest or a named one and swing until caught. |
| [`cut_plants`](MCP-tools.md#cut_plants) | async task | Make bait: cut the bait plants (grass, jungle plants, rubble) in an area and catch the critters that pop out. |
| [`build_platforms`](MCP-tools.md#build_platforms) | async task | Lay rows of platforms or blocks (bridges, floors, boss arenas). |
| [`build_house`](MCP-tools.md#build_house) | async task | Build a valid town-NPC house from your own materials, crafting what is missing. |
| [`shelter`](MCP-tools.md#shelter) | async task | Wall yourself in where you stand (box), dig a covered hole or build a partial pillbox (auto picks), e.g. to wait out a night in the wild. |

**Crafting and inventory**

| Tool | Kind | Purpose |
|---|---|---|
| [`craft`](MCP-tools.md#craft) | instant action | Craft an item with real ingredients and stations, optionally crafting intermediates first. |
| [`select_hotbar`](MCP-tools.md#select_hotbar) | instant action | Select a hotbar slot as the held item. |
| [`equip`](MCP-tools.md#equip) | instant action | Equip armor or an accessory (optionally into a given accessory slot). |
| [`unequip`](MCP-tools.md#unequip) | instant action | Take off armor or an accessory. |
| [`use_item`](MCP-tools.md#use_item) | async task | Use an item once (potion, tool, summon), optionally aimed; queues back to back. |
| [`swap_slots`](MCP-tools.md#swap_slots) | instant action | Swap two inventory slots (e.g. to order ammo). |
| [`drop_item`](MCP-tools.md#drop_item) | instant action | Throw items on the ground or trash them to free slots. |

**Combat and reflexes**

| Tool | Kind | Purpose |
|---|---|---|
| [`attack`](MCP-tools.md#attack) | async task | Fight a target, the nearest, every visible hostile, or a boss, with the weapon, ammo and strategy you choose. |
| [`set_reflexes`](MCP-tools.md#set_reflexes) | instant action | Configure auto-defend, quick-heal, idle pause, auto-defend weapon/ammo, platform reserve, trash list. |

**NPCs and shops**

| Tool | Kind | Purpose |
|---|---|---|
| [`talk_to_npc`](MCP-tools.md#talk_to_npc) | async task | Walk into talk range of a town NPC, open its chat and read its shop. |
| [`buy`](MCP-tools.md#buy) | async task | Buy items from a town NPC's shop with your own coins. |
| [`sell`](MCP-tools.md#sell) | async task | Sell inventory items to a town NPC's shop (1/5 of value, happiness applies). |
| [`nurse_heal`](MCP-tools.md#nurse_heal) | async task | Pay the Nurse to restore all life and remove debuffs. |
| [`reforge`](MCP-tools.md#reforge) | async task | Reforge an item at the Goblin Tinkerer until a wanted prefix or the budget is spent. |

**Chests and beds**

| Tool | Kind | Purpose |
|---|---|---|
| [`open_chest`](MCP-tools.md#open_chest) | async task | Walk to a container and open it; its contents become visible. |
| [`chest_deposit`](MCP-tools.md#chest_deposit) | instant action | Put items into the open chest (item, Deposit All, Quick Stack). |
| [`chest_withdraw`](MCP-tools.md#chest_withdraw) | instant action | Take items out of the open chest (item or Loot All). |
| [`close_chest`](MCP-tools.md#close_chest) | instant action | Close the open chest. |
| [`loot_chest`](MCP-tools.md#loot_chest) | async task | open_chest + Loot All + close_chest in one task. |
| [`use_bed`](MCP-tools.md#use_bed) | async task | Set the spawn point at a bed, or sleep in it to fast-forward time (5x) until a clock time. |

<!-- END GENERATED TOOL INDEX -->

## Prompts

Prompts are templates the **user** invokes (in Claude Code as slash commands, e.g. `/mcp__terraria__after_death`, arguments after the command in order).
`prompts/get` returns one user message that packages how to use the tools for a recurring situation; a prompt calls
nothing and holds no game data. They live in `src/prompts.ts`.

**Playbooks** ([docs/playbooks/](playbooks/), the single source): how-tos for multi-step jobs the LLM composes from the
general tools, e.g. [hellevator.md](playbooks/hellevator.md) (dig_column with liquid:"caisson" and drops:"rope" → on a lava stop drain bucket /
lava_margin → bottom rope → Recall; later trips: move_to falls the column and grabs the rope). Each file is
served as the prompt `playbook-<name>` and by the read-only tool `get_playbook {name?}` (lists them without a name), so a
playing LLM can read one itself; dig_column and drain point to it. Files are read on every call (no rebuild needed).

<!-- BEGIN GENERATED PROMPT INDEX (npm run docs) -->

Advertised capabilities: `{"prompts":{"listChanged":true},"tools":{"listChanged":true}}`.

12 prompts. Full text: [MCP-tools.md](MCP-tools.md#prompts).

| Prompt | Arguments | Purpose |
|---|---|---|
| [`play`](MCP-tools.md#prompt-play) | `goal`, `time_budget` (optional) | Play the character toward a goal with the standard loop, fair-play rules and control etiquette. |
| [`prepare_boss`](MCP-tools.md#prompt-prepare_boss) | `boss` | Checklist to get ready for a boss (gear, potions, arena, summon) and then fight it with attack. |
| [`after_death`](MCP-tools.md#prompt-after_death) | none | Read what killed the player, recover dropped coins/items fairly and adjust the plan before retrying. |
| [`playbook-guide-voodoo-doll`](MCP-tools.md#prompt-playbook-guide-voodoo-doll) | none | Playbook "Getting a Guide Voodoo Doll (Wall of Flesh summon)": how players do it and the decision procedure with the tools (docs/playbooks/guide-voodoo-doll.md; also the get_playbook tool). |
| [`playbook-hellevator`](MCP-tools.md#prompt-playbook-hellevator) | none | Playbook "hellevator (a straight shaft to the Underworld)": how players do it and the decision procedure with the tools (docs/playbooks/hellevator.md; also the get_playbook tool). |
| [`playbook-herb-farm`](MCP-tools.md#prompt-playbook-herb-farm) | none | Playbook "Herb farm (Daybloom and other potion herbs)": how players do it and the decision procedure with the tools (docs/playbooks/herb-farm.md; also the get_playbook tool). |
| [`playbook-invasions`](MCP-tools.md#prompt-playbook-invasions) | none | Playbook "Invasions — Pirate Invasion and Goblin Army": how players do it and the decision procedure with the tools (docs/playbooks/invasions.md; also the get_playbook tool). |
| [`playbook-inventory`](MCP-tools.md#prompt-playbook-inventory) | none | Playbook "Inventory management": how players do it and the decision procedure with the tools (docs/playbooks/inventory.md; also the get_playbook tool). |
| [`playbook-jungle-temple`](MCP-tools.md#prompt-playbook-jungle-temple) | none | Playbook "jungle-temple (from the Temple Key to Golem's altar)": how players do it and the decision procedure with the tools (docs/playbooks/jungle-temple.md; also the get_playbook tool). |
| [`playbook-playing-efficiently`](MCP-tools.md#prompt-playbook-playing-efficiently) | none | Playbook "Playing efficiently — rules for the playing LLM": how players do it and the decision procedure with the tools (docs/playbooks/playing-efficiently.md; also the get_playbook tool). |
| [`playbook-town-layout`](MCP-tools.md#prompt-playbook-town-layout) | none | Playbook "Town layout — one large house instead of huts everywhere (style guide)": how players do it and the decision procedure with the tools (docs/playbooks/town-layout.md; also the get_playbook tool). |
| [`playbook-underworld-arrival`](MCP-tools.md#prompt-playbook-underworld-arrival) | none | Playbook "underworld-arrival (from the shaft's end into the Underworld)": how players do it and the decision procedure with the tools (docs/playbooks/underworld-arrival.md; also the get_playbook tool). |

<!-- END GENERATED PROMPT INDEX -->

Why prompts: starting or resuming a session, preparing a boss and recovering from a death are the situations the user
kicks off by hand, and they should go the same way every time (fair-play rules, `request_control` etiquette, the
`wait_for_task` loop, the LLM choosing weapon/ammo/strategy). As prompts this text costs tokens only when used, instead
of on every `initialize` / `tools/list`.

## Why no resources

Considered and rejected:

- **Live state as resources** (`terraria://state`, `terraria://inventory`, `terraria://map/{radius}`): the model reads
  state by calling `get_state` & co. directly, and those results also carry the event stream (damage, deaths, control
  changes, task ends). A resource is an extra indirection (in Claude Code: list, then read through a generic tool, or
  an `@` mention by the user), has no event channel, and would be a second copy of the same data. Worse, not better.
- **`terraria://rules`**: the fair-play, control and coordinate rules are already in the server `instructions` (sent
  on every `initialize`) and repeated in the prompts; a resource would only duplicate them.
- **`terraria://guide/progression`** (boss order, requirements, summon items): `get_boss_info` already returns the
  facts for the bosses we target (with the live `defeated` flag), and the model already knows vanilla progression; a
  hand-written table would be more text to keep correct without adding information. Revisit if a boss needs facts the
  model gets wrong.

## Events

The mod pushes events at any time. The server buffers them (at most 1000; past that the oldest non-must-keep events
are dropped first) and attaches them to the **next** tool result of any tool, so every result carries what happened
since the previous call. Events the mod sends:

| Event | Payload | When |
|---|---|---|
| `task_finished` | `name, status, reason, progress` (`result` stripped, see below) | A task ended (succeeded, failed, cancelled), or a `run_plan` ended or paused (name `run_plan`, status also `paused`) |
| `plan_step` | `plan, step, of, method, name, status, reason` | A task started by a `run_plan` step ended (instead of its own `task_finished`; the plan goes on or ends) |
| `control_changed` | `driver: "user"\|"ai", reason` | Insert pressed, `request_control`, leaving the world |
| `player_died` | `text, killer, x, y` | The player died (the running task is cancelled; control stays with the AI) |
| `took_damage` | `amount, source, life, lifeMax` | Each hit taken |
| `reflex` | `kind: "auto_defend"` (`target, name, paused, reach`: `reach` = why the hostile counts as able to get at the player: `walk`, `fly`, `climb` (wall spiders over background walls), `dig` (passes through tiles: worms, ghosts), `contact` (touched the player within 2 s), `boss`, `shot` (its projectiles get through), `touching`, `unknown-cells` (the route runs through unseen cells next to seen open ones), `far` / `budget` (unsure); the client log gets a `[reach] engaged …` line too), `"auto_defend_end"` (`resumed`), `"auto_defend_released"` (`hostiles, nearest, resumed, releases`: a defence that could not hit or be hit for ~4 s let the paused task run; the first per episode is also a sticky recent event), `"auto_defend_reengaged"` (`name, distance, paused`), `"under_fire"` (`source, from, x, y, seen, action, paused`: repeated projectile hits with nothing hit back; `action` light = placing a torch toward the shooter, shoot = shooting back blind, retreat = backing off, none = auto-defend is shooting it; also a sticky recent event), `"under_fire_retreat"` (`source, from, dir, retreats, paused`) / `"under_fire_retreat_end"` (`retreats`), `"rim_back_off"` (`dir, edgeLeft, edgeRight, paused`: walking away from a fatal drop before fighting), `"rim_recover"` (`dir, paused`: steering against knockback over a fatal drop, or one that would land on its rim), `"rim_escape"` (`how: "over"|"through", dir, edgeLeft, edgeRight, paused`: pinned between a fatal drop and walking attackers: a jump over them, or a run through them while immune after a hit, to the land side, where a hit's knockback goes inland), `"quick_heal"` (`item, lifeBefore, life, lifeMax`), `"surface"` / `"surface_end"` (`breath, breathMax, paused`/…), `"surface_escape"` (`goal, breath, breathMax, paused`: no swim/wade way to air, walking out by building/digging) / `"surface_escape_end"` (`ok, reason, breath, breathMax`), `"surface_dig"` (`tiles`: digging straight up through a ceiling) / `"surface_dig_end"` (`ok, reason`), `"auto_trash"` (`trashed, count, slot, for`), `"burn_escape"` (`cause: HotBlock|Lava|OnFire, at, hot, goal, life, paused`: burning — touching Hellstone / Meteorite without fire-block immunity, or in lava — and walking to the nearest safe stand, over every task) / `"burn_escape_end"` (`ok, x, y, life, resumed`) / `"burn_escape_failed"` (`reason`), `"emergency_item"` (`item, ok, lifeBefore, life, from, to, cancelled` or `reason`: set_reflexes emergency_item was used, or why not), `"rim_back_off_give_up"` (`edgeLeft, edgeRight, seconds, paused`: the rim back-off kept holding a task; the rim is ignored for a while), `"grapple"` (`target, inLava, anchor, paused`: knocked off over lava / a fatal drop, or in lava, with a grappling hook: hooking a stand (the bridge) to get pulled up; `anchor` true = in lava with no stand in reach, hooking a wall tile high up to hang out of the lava, then throwing again at a stand as soon as one is in reach from the hang) / `"grapple_end"` (`ok, x, y`) / `"grapple_phase"` (`from, to, attached, x, y, vy, inLava`: each step of the hook rescue, Idle → Firing → Pulled → Climbing / Hanging, for traces), `"lava_climb"` (`x, y, life, dir, blocks, paused`: in lava without immunity and neither the hook nor the burn walk getting out: swimming up (toward a dry stand or under the bridge) and placing a block under the feet at the top of a jump to stand on out of the lava; it owns the controls while in lava, so the defence never fights from the lava) / `"lava_climb_end"` (`ok, x, y, life`), `"lava_escape"` (`goal, leaving, secondsLeft, paused`: lava-immune and in lava with no task that works there, or `leaving`: the immunity is about to end) / `"lava_escape_end"` (`ok, reason`) | A reflex fired |
| `weapon_switch` | `by, from, to, message` | The chosen weapon/ammo became unusable (fallback) or works again |
| `inventory_full` | `item, stack, x, y, freeSlots, suggestion` | A drop could not be picked up |

`get_state` additionally has its own `recent events` text list (drained by each `get_state`) and `lastDeaths`
(never drained); those are part of the mod's result, not this stream.

### How `compactEvents` folds them (`src/events.ts`)

Seen in play, one call could carry ~100 events, so before attaching, the server shrinks them:

1. All `reflex` events with kind `auto_defend` / `auto_defend_end` become **one**
   `{event: "reflex", kind: "auto_defend", engagements, targets: {name: times}}` at the first one's position.
2. More than 3 (`DAMAGE_DETAIL_LIMIT`) `took_damage` events become **one**
   `{event: "took_damage", hits, total, sources: {source: damage}, minLife, life, lifeMax}`; up to 3 are listed one by one.
3. `task_finished` loses its `result` payload (`wait_for_task` / `get_task` already return it).
4. Everything else is kept in order. Past 25 (`MAX_EVENTS`) events, the oldest events **not** in `MUST_KEEP` are
   dropped and `{event: "omitted", count, note: "older events dropped"}` leads the list.

`MUST_KEEP` = `control_changed`, `task_finished`, `player_died`, `died`, `respawned`, `weapon_switch`: never folded
and never dropped by the caps (`died` and `respawned` are listed defensively; the mod currently emits deaths only as
`player_died` and sends no respawn event).

## Error codes

Mod errors arrive as `{"error": {"code", "message"}}` and become `isError` tool results `<code>: <message>`.
The message is written for the LLM and usually says what to do next.

| Code | Source | Meaning |
|---|---|---|
| `bad_params` | mod, server | Missing/invalid parameter, or a request that can't be done as asked (no such target, nothing visible nearby, refused chest such as `locked:` / `rigged` / `in_use:`, `chest_full`, `inventory_full` on a chest transfer, site not clear, ...) |
| `user_has_control` | mod | An action tool was called while the user drives. Call `request_control`; if refused, stop and ask the user |
| `player_dead` | mod | A task-starting tool was called while the player is dead. Wait for the respawn (`get_state` life > 0) and decide again from the spawn; a running task already ended with reason `player_died` |
| `not_in_world` | mod | At the main menu or loading |
| `not_visible` | mod | The target tile/entity is not visible to the player (fair vision) |
| `pickups_blocked` | mod | pick_up_items with an Encumbering Stone in the inventory: vanilla picks up no item (get_state `pickupsBlocked`) |
| `protected_tile` | mod | The target is protected (furniture, chest, door, station, NPC house, spawn area, or a `blast` radius containing such) |
| `missing_item` | mod | The required item or ingredients aren't in the inventory (message lists counts) |
| `missing_station` | mod | `craft`: the crafting station is not in range |
| `unknown_method` | mod | No such bridge command (version mismatch between server and mod) |
| `internal` | mod, server | Unexpected exception (`<Type>: <message>`) or a non-mod error in the server |
| `not_connected` | server | The game isn't reachable at `TERRARIA_HOST:TERRARIA_PORT` (not running, mod disabled, no world, firewall) |
| `timeout` | server | The mod didn't reply to one bridge call within 10 s |
| `version_conflict` | mod | `edit_plan` with an `if_version` that is not the plan's version; the message carries the current plan |
| `no_plan` | mod | `edit_plan` / `cancel_plan` / `resume_plan` with no plan running or paused (or `resume_plan` on a running one) |
| `read_only_client` | mod | An action from a bridge connection that said `hello {role: "read"}` (see [Bridge clients](#bridge-clients)) |
| `too_many_clients` | mod | More than 8 bridge connections at once; the new one is closed |
| `dev_commands_disabled`, `not_singleplayer`, `item_on_cursor`, `not_test_instance` | mod | Dev commands only (below) |

`no_path` and `out_of_reach` exist in `ErrorCodes` but no command raises them today: unreachable targets show up as
a failed task with a reason instead. Task failures in general (`status: "failed"`) carry their explanation in
`report.reason`, not in an error code.

## Bridge commands that are not MCP tools

The mod registers these commands on the bridge; the MCP server deliberately does not expose them.

| Command | Gate | What it does |
|---|---|---|
| `ping` | none, works at the menu | `{pong: true, version}`: mod version check |
| `hello {role: "read"\|"control"}` | none; answered by the bridge itself | Declares what this connection is: `read` = read methods only, never takes over the bridge ([Bridge clients](#bridge-clients)); replies `{role, controller}` |
| `dev_status` | none, works at the menu, read-only | `{devCommands, inWorld, autoload, port, savePath, pid, fastDev, world}`: whether dev commands are on, the last auto-load outcome (used by `scripts/dev-reload.sh` to fail fast), and the fast-dev state (test instance?, time scale, render mode, measured ups/fps; `world` only in test instances) |
| `get_perf {reset?, top?}` | none, works at the menu, read-only (fine in instance 0: only the mod's own timings) | Main-thread budget watchdog: `{slowMs, updateSlowMs, gc, tileReads, rows: [{name, count, avgMs, maxMs, lastMs, slow, maxDetails}]}`, worst max first. Names: `cmd:<method>` (handler + reply serialization), `tick:<hook>`, `host.*` / `task:<name>` / `reflex.*` (TaskHost tick parts), `state.*` (get_state parts), `drops.*` (route checks), `move.*`, `draw.*`, `update.mod` (the mod's share of one game update), `update.total` (the whole update), `update.jit` / `update.gc_pause` (runtime time inside an update). The client log gets `[perf] slow: <name> <ms> ms (<details>)` above 8 ms (rate-limited per name) and `[perf] slow update: …` when the mod's share of an update is over 33 ms. Load test: `node scripts/perf/load.mjs --port <test port>` |
| `dev_save_and_exit {reload?}` | `DevCommands` config, single player | Runs the in-game *Save & Exit* (player + world), optionally writes an auto-load file so the next launch loads the same character and world, then quits the game. Used by `scripts/dev-reload.sh` |
| `dev_dump {x1, y1, x2, y2}` | `DevCommands`, in a world | The real tiles of a rectangle (max 200k tiles) as `ArrayTileGrid` glyph rows, **ignoring fair vision**: test-fixture capture for offline navigation fuzzing, never for the playing AI |
| `dev_plan {x, y, tolerance?}` | `DevCommands`, in a world | The path `move_to` would plan from the player's tile to (x,y) plus the follower's first tick: navigation debugging |
| `dev_timescale {factor: 1..8\|"max"}` | test instance only (`not_test_instance` elsewhere) | Game updates per 1/60 s of wall time; see [FAST-DEV.md](FAST-DEV.md) |
| `dev_render {mode: "full"\|"minimal"\|"off"}` | test instance only | How much is drawn; `off` keeps camera, lighting and map reveal running |
| `dev_controls {segments}` | test instance only, in a world | Scripted keys for N ticks each (also the grapple key aimed at a tile), the player's motion and hook recorded every tick (movement measurement, [flight.md](flight.md), [hook.md](hook.md)) |
| `dev_setup {...}` | test instance only, in a world | Build a test scene: teleport, items, life, time, clear/spawn NPCs, place tiles (with shapes), summon bosses as the game does, god mode, buffs. Cheating by design, for `scripts/engine-test.sh` |

`DevCommands` is off by default because anyone who can reach the bridge port could close the game. The dev commands
are not actions (`user_has_control` does not apply), which is why they must stay out of the MCP tool list: `dev_dump`
would break fair play.

## Keeping this page correct

- The tool index, the prompt index (with the capabilities line) and all of [MCP-tools.md](MCP-tools.md) are
  generated by `mcp-server/scripts/tool-reference.ts`, which registers the real tools and prompts on an in-memory MCP
  server and reads `tools/list`, `prompts/list`, `prompts/get` and the capabilities back, so names, descriptions,
  JSON schemas, annotations and prompt texts are what clients see.
- After changing `src/tools.ts` or `src/prompts.ts`, run `cd mcp-server && npm run docs` (or `npm run docs -- --check` to only verify).
  `npm test` fails (`test/docs.test.ts`) while the generated files are stale, or when a tool has no area/summary
  entry in `AREAS` in `scripts/tool-reference.ts`.
- The rest of this page (events, errors, environment, dev commands) is hand-written: update it with
  `src/events.ts`, `src/connection.ts`, `src/host.ts` and `mod/LlmPlayer/Bridge/Protocol.cs`.
