# terraria-mcp — working notes for Claude

## Goal
Play the user's character through the MCP and beat Terraria boss by boss (first: Eye of Cthulhu). Plan only the
next step when the current one is done. Fix or add tools when play shows a real gap.

## Rules that never bend
- Dev instances run a COPY of the real world: nothing learned there about the real world's layout (where the
  Dungeon, hives, crystals, chests or ores are) may inform instance 0 or be written down. Test scenarios build
  their own terrain in the sky; don't explore or map the copy for real-world locations.
- Instance 0 (the real playthrough) never gets cheats or hidden information: dev_setup / dev_timescale / dev_render
  refuse there (not_test_instance), and dev_dump returns only fair-vision tiles there. Don't use dev tools to decide
  anything in instance 0; cheats (spawning bosses, items, teleports, god mode) are for test instances only.
- Completely fair play: only what the player could see (fair vision, map-revealed tiles, tiles touching the body);
  no off-screen positions, no teleporting, no item spawning, real controls and vanilla reach only.
- The AI may take control with `request_control`, but when the user presses Insert to take it back, stop and wait.

## Workflow
- Play state lives in `.claude/play-journal.md` (gitignored, never committed): read it at the start of every session
  and update it after every milestone, death, discovery or plan change (current goal, character, fair-found atlas,
  lessons). Only instance-0 knowledge goes there. Keep it short; replace stale lines.
- Use subagents to speed things up (the user wants this). Each agent works in its own worktree:
  `git worktree add -b wt/<name> .claude/worktrees/<name> feat/v1`. Agents may run Core tests, MCP tests and
  `scripts/check-mod.sh <name>` (compile only, safe while the game runs). They must never run `build-mod.sh`,
  `sync-mod.sh`, `dev-reload.sh` or start/stop the game, and they commit on their branch without pushing.
- The main session owns the play instance (instance 0): it plays, tests in game, merges agent branches into `feat/v1`,
  runs all checks, commits and pushes.
- Worktrees install their own MCP dependencies (`cd mcp-server && npm ci`); never symlink node_modules (a symlink
  made in the wrong folder looped the main checkout's node_modules onto itself and broke its tests).
- Checks before every commit: `scripts/check-all.sh [checkmod-name]` (Core tests, MCP tests, build and generated-docs
  check, engine-test lib tests, script tests, mod compile, merge-conflict marker scan). A passing run records the checked
  content in the shared git folder, so a later check-all of the same tree (e.g. the coordinator's check of a merge equal
  to what the agent checked) returns at once; `--force` reruns. A Core flake reruns only the failed tests. While
  iterating, agents run targeted tests (`dotnet test --filter …`, the scenarios they touched) or
  `scripts/check-all.sh --quick <name>` (~45 s, skips the slow suites, not a merge gate); one full check-all on the final
  commit after merging feat/v1.
- Merges: `scripts/setup-git.sh` once per clone (`docs/MCP-tools.md` keeps our side; run `npm run docs` if check-all says
  the docs are stale). Tool descriptions in tools.ts are one sentence per line
  (`node scripts/split-long-strings.mjs mcp-server/src/tools.ts`), so parallel edits merge.
- Trivial fixes: one engine run per scenario (3 only for timing-sensitive borderline results), no wide regression set
  unless Pathfinder/MoveToTask/Reflexes changed; report within ~30 min. Bundle small issues into one agent; run engine
  scenarios on several instances when an agent owns more than one (`engine-test.sh -i 1,2`).
- Token budget = wall clock: the 5-hour usage limit stalled every agent 5 times in 2 days. The coordinator keeps its
  context small and does merge + check + push in one foreground command where possible; agents cut output with
  tail/grep and wait on background work via notifications, not sleep-polling loops.
- Deploy to the game: `scripts/dev-reload.sh` (saves and exits the running game, builds, relaunches through Steam,
  auto-loads the same character and world, takes control; ~25 s). Needs `DevCommands` on in the mod config.
- Logs: `C:\Program Files (x86)\Steam\steamapps\common\tModLoader\tModLoader-Logs\client.log` (with test instances
  running, a client started later logs to `client2.log`...: `scripts/instance.sh log 0` / `log N` finds the right one).
- Instance roles (user decision): exactly ONE instance plays to finish the game: instance 0, the user's real world,
  with the full UI, normal speed and completely fair play. Every other instance is purely for development: no UI
  needed, run it as fast and cheap as possible (no rendering, max timescale, dev setup commands), never fair-play
  bound, and its world is a throwaway copy. Dev/cheat commands must refuse to run in instance 0.
- Test instances (`scripts/instance.sh`, see README): instance 0 = the user's main game on 7878 with the real world
  "The Weird Fjord" (only `dev-reload.sh` touches it). Instances 1, 2, ... are extra clients on port 7878+N with
  throwaway copies of the player/world in `%LOCALAPPDATA%\LlmPlayerInstances\<N>`; use them to test features in
  parallel and to try things that could hurt the real world. Order for a new build: `scripts/instance.sh build`
  (packages into `<instances>/_build`, or `_build<N>` with `build N`, never the main game's .tmod; builds are serialized by a lock) → `scripts/instance.sh reload N` → test with
  `node scripts/play/call.mjs --port "$(scripts/instance.sh port N)" ...` → when good, merge and `dev-reload.sh` for instance 0.
- Fast dev loop (docs/FAST-DEV.md): test instances run with drawing off at max timescale (~1200 updates/s, ~20x);
  `scripts/engine-test.sh -i N` runs scenario files (scripts/engine-test/scenarios) against the real engine.
- The main session may hand ONE agent exclusive ownership of a test instance N (build into `_build`, `reload N`,
  engine tests, bridge calls on its port) for a task; nobody else touches that instance meanwhile.
- Otherwise only the main session starts, stops or reloads instances, and it assigns them: an agent may be told "use
  instance N" and then only calls the bridge on that port (reads and actions), never starts/stops/reloads anything.
  Reasons: every client costs ~1-2 GB RAM and a GPU context, starting one can race another for ports and log files,
  and `instance.sh build` writes the shared ModSources/LlmPlayer folder, so builds must be serialized by one owner.
- Never leave unbounded waits: every background wait loop must be wrapped in `timeout N` (e.g. `timeout 1800 bash -c
  'until grep -q done log; do sleep 15; done'`); engine tests via `timeout … scripts/engine-test.sh`. Agents get this rule
  in their prompt. `scripts/stuck-check.sh [--max-min N] [--kill]` finds/kills leftovers (check-all reports them; the main
  session also runs it periodically). Seen: two agent wait loops polled a dead log for 9+ hours.
- Agents never use `git stash` (the stash is shared by all worktrees: one agent popped another agent's stash) and
  never wait on `pgrep check-all` (it matches other worktrees' checks); they open only one action connection per port.
- Play helpers for the main session: `scripts/play/` (see its README); every loop sources `guard.sh` (bridge down ->
  one auto reload, else exit; 30 min cap; stops when not moving) so a crash never leaves a loop spinning unnoticed. Every loop and bridge call must be bounded
  (call.mjs has a hard deadline) and background launches fully detached, so nothing can hang a session.
- Put decision logic in `mod/Core` (unit-testable, MiniPhysics sim for movement); keep `mod/LlmPlayer` glue thin.
