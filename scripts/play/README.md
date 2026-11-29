# Play helpers (main session only)

Small scripts the main session uses to drive the game through the mod's TCP bridge (port 7878) without the MCP
server. Fair play rules apply exactly as through the MCP tools.

- `call.mjs [--read] <method> '<json>' [wait_s]`: one bridge call; with `wait_s` it polls `get_task` until the task ends
  (read methods say `hello {role: "read"}` first, so they never replace the playing client's connection; actions do)
  (prints `RESULT`, progress lines, `DONE`/`TIMEOUT`, `EVENTS`). Never hangs: hard deadline `wait_s + 60 s`
  (90 s without wait_s), exits on a closed connection or a closed stdout pipe (`| head -1`).
- `cave_loop.sh N`: N rounds of explore_caves (stops on life crystals), collect + use crystals, mine nearby veins.
- `mine_nearby.sh [n] [radius]`: mine the nearest visible ore veins.
- `farm.sh X` / `Y=… farm2.sh X`: night farming rounds at x=X (attack all, pick up), until dawn.
- `stars.mjs [--port N] [--x1 X --x2 X] [--leg 30] [--max-min 15]`: star night: collects Fallen Stars (for Jester's
  Arrows) on the surface until dawn: `find item "Fallen Star"` → `pick_up_items name "Fallen Star"`, else waits 4 s
  (or patrols x1..x2 in legs). Fair (only visible stars), one bridge connection, bounded; exits 3 on a dead bridge
  (it never reloads the game).
- `caves.py`: summarises an explore_caves result.
- `metrics.sh [port] [10m|session] [--reset]`: the bot's own play metrics (get_metrics): flags (worst first, with an
  example position) and a per-kind table (slow %, stops, webs, route switches, attack uptime, dodges, dead swings, …).
  Read-only and fair; use it on instance 0 now and then to spot inefficiencies before the user does.

Rule for scripts: every loop must end on its own (bounded iterations, and every bridge call has a deadline), and
background jobs must be fully detached (`setsid … </dev/null >/dev/null 2>&1 &`) so they never keep a caller's
output pipe open.

## Never stuck (guard.sh)

Every loop sources `guard.sh` and calls `guard` before each leg. A dead bridge (crashed or closed game) triggers one
`dev-reload.sh` (which also kills a game hung after an engine crash and relaunches it with the same player/world) and
restores the reflexes; if the bridge is still down the loop exits 3. Loops also stop after `MAX_MIN` minutes (default
30, exit 4) and after `STUCK_LEGS` legs at the same position (default 3, exit 5), so the main session is notified
quickly instead of a loop spinning for a quarter of an hour.
