# Grappling hook: measured mechanics and hook moves

User report: "The bot also has a hook. It can use that to move up or away faster." The hook used to be a fall rescue
only (`GrappleRescue`, the grapple reflex). Now the pathfinder plans hook moves and the follower runs them.

## Measured in the engine

Instance 3 (tModLoader 1.4.4, Classic), a sky lab below the space layer (above `y ≈ 208` on this world gravity is
reduced: a jump off the hook rose 8.4 tiles there instead of 3.85), Grappling Hook in the hook slot, `dev_controls`
(scripted keys per tick; segments take `hook: true, aim_x, aim_y`, rows carry the hook projectile's state and centre and
the player's `fallStart`). Wiki values (terraria.wiki.gg "Hooks", "Grappling Hook") for comparison.

| What | Measured | Wiki |
|---|---|---|
| Flight speed | 11.5 px/tick (the item's `shootSpeed`) | "59 mph" |
| Pull speed | 11.0 px/tick toward the hook's centre (e.g. v = (5.93, -9.27)) | "56 mph" |
| Reach | latched ceilings 17.2, 18.2, 19.2 and 20.2 tiles above the body's centre (the range is checked once a tick, 11.5 px apart, and the tick it turns back still latches); planned with 17.5 | 18.75 tiles |
| What it latches | the first solid block **or platform** a 10 x 10 px box around the hook's centre overlaps, checked every tick before it moves, columns left to right then rows top to bottom. Along a wall's face that is short of the aim: aimed 12 rows up a wall 5.4 tiles away it latched 11 rows up; aimed 14 up, 12 up | "a surface or platform" |
| Where the pull ends | centre on the latched tile's centre where nothing is in the way (a platform: the body passes through it); beside a wall tile the hitbox is flush with the face, centre level with the tile's (feet 13 px below the tile's bottom edge); under a ceiling tile the head is against it. The body slides along walls and floors (a hook across a gap drags it off the edge) | |
| Time | flight `d / 11.5` ticks, pull `d / 11` ticks, then 10-25 more ticks until the body is exactly at rest (the pull closes the last pixels geometrically) | |
| Gravity / fall damage | none while latched; `fallStart` follows the body, so a fall counts from where it hung | "latching resets fall damage" |
| Jump | lets go. **Only a body exactly at rest (velocity.Y == 0) jumps**: the jump's speed with half the jump time (`jump = 7`), 61.6 px = 3.85 tiles of rise, steering as in any jump. With any speed left it only lets go (seen: 0.03 px/tick short of rest, no jump, the body fell) | 1.4.4: half-height jump |
| Throwing again while latched | the old latch lets go at once (single hook): the body falls while the new hook flies (0.2 n² px in n ticks) and is pulled back up once it latches. Up the wall it hangs on, a throw gains 1-5 rows (the box touches the face right above); the opposite wall of a 6-wide shaft gains ~13 | "single hooks dislodge the first hook" |
| `Player.grappling[0]` | reads -1 at the point of the tick where reflexes run, even while latched: the hook's state is read from its projectile (AI style 7, `ai[0]`: 0 flying, 1 coming back, 2 latched) | |

## Hook moves

- **Data**: `HookStats` (reach, flight speed, pull speed, single latch, name) from the equipped hook
  (`mod/LlmPlayer/Nav/HookGear.cs`: reach and pull speed per vanilla hook from the wiki table, flight speed from the
  item). Hook moves are planned for single-latch hooks only (Grappling, Squirrel, the gem hooks, Candy Cane, Bat): with a
  multi-hook a second latch hangs the player between both. `MovementProfile.Hook`; `move_to {allow_hook: false}` /
  `PathOptions.AllowHook` turns them off.
- **Simulation** (`mod/Core/Nav/HookSim.cs`, pure, checked against the measurements in `HookTests`): `Shoot` (which tile
  a throw latches; reach from a falling body when thrown from a hang), `Pull` (where the body ends hanging), `Drop` (the
  fall during a re-throw), `JumpOff` (the jump onto the stand, with the follower's own steering). An unknown tile in the
  hook's or body's way, liquid, lava, a hazard or a cobweb make the result "no".
- **Planner** (`Pathfinder.Hooks`): from a stand (centred) or a hang, the tiles thrown at are lips (a standable tile open
  above and beside, any platform tile) and wall tiles (the first block sideways per row) within the planned reach; what
  each throw really latches decides the move:
  - `Hook`: pulled beside a lip, jump off onto the stand on top of it. Up a ledge, across a gap onto the far rim, up to a
    platform.
  - `HookHang`: left hanging beside a wall tile (exactly as `HookSim.HangPx`; never with floor under it), to throw on
    from or to let go where the fall is safe. A hang is its own search state and never ends a path.
  - Cost from measured time: `Hook` 14 + 0.6 per tile, `HookHang` 5 + 0.6 per tile (a walked tile is 1, a platform 4):
    never cheaper than running and jumping the same way, cheaper than a pillar, bridge or dug steps.
  - Only moves that gain on the goal (4 tiles from a stand, 1 from a hang), the best 4 per node, at most 2500 simulated
    throws per search.
  - From a planned hang (not the body's own), a throw is kept only if it still reaches the same tile and holds from a
    body resting 1.1 px off the hang in any direction (`HookSim.HoldsFromSlackHang`, with the ride's re-aim): on the
    real fixture `hook_hang_real` a quarter of the throws that hold from the exact hang miss from 1 px off (2700 of
    10830), which is what looped move_to at (4001,2147) in instance 0 ("the throw from this hang wouldn't hold").
  - A tile a failed hook move latched is left out for the rest of the walk (`PathOptions.AvoidLatches`,
    `FailedMoves.BadLatches`), and after 2 failed hook moves the walk (an explore leg) plans without the hook
    (`FailedMoves.HooksOff`: walk, dig, build instead). A hook move latching another tile than planned counts as failed.
- **Follower** (`HookRide`): stand centred and still (or hang at rest), press the grapple key with the cursor on the aim
  tile, wait for the latch, wait out the pull, then stay (HookHang) or wait for exact rest and jump off, holding jump
  until the feet are 0.4 tiles above the stand's floor. From a hang the aim is corrected for where the body really
  hangs, and from a stand for where the body really stands (a floor slope or half block leaves it a few pixels lower than
  planned: `HookSim.AimFromStand`) (`HookSim.AimFromHang`: the planned aim, else the latch or a tile up to 2 around it that reaches the same tile
  and holds, also from 0.5 px off). Standing on a floor with the hook still out, it lets go first (a fresh jump press).
  Latched on another tile (reported once the pull has left the body at rest) or hanging elsewhere: the walk plans on
  from the hang (`PathOptions.StartHook`), it never lets go by itself. Not latched: one more throw, then the move fails
  and is avoided (`FailedMoves`).
- **Reflex**: the grapple rescue no longer starts while a hook is out (it called a hook move's hook back).
- **MiniPhysics** models the throw (via `HookSim.Shoot`), the pull with its own collision code, the let-go / jump rule.

## Numbers

Engine (instance 3, 3 runs each, `111`-`113-hook-*-bench`), move_to seconds and platforms used; MiniPhysics in brackets.

| Course | hook moves | allow_hook false |
|---|---|---|
| 20-row cliff | 5.8 s, 0 platforms, 3 throws (sim 5.4 s) | 12.1 s, 15 platforms (sim 11.7 s) |
| 12-wide gap over a fatal drop | 5.3 s, 0 platforms, 1 throw (sim 5.0 s) | 5.7 s, 11 platforms (sim 5.4 s) |
| 60-row shaft, 6 wide | 7.2 s, 0 platforms, 5 throws (sim 7.0 s) | 15.1 s, 23 platforms (sim 15.0 s) |

## Not built: a hook dodge reflex

A "hook up / away" dodge would need, inside a reflex tick, a latch tile above or away from the threat with a clear
flight and pull (the `HookSim` checks, ~10 µs each) and a safe way down afterwards. It costs ~15 ticks to stop and throw
plus the flight (`d / 11.5` ticks) before the body moves at all, so against contact damage and projectiles the jump /
run dodges are faster; it only helps to leave a pit or a crowd on the ground, and then the body hangs in the open
(immune to knockback, not to damage) until the next move is planned. Worth trying only for melee crowds in pits, as a
move the fight asks the planner for (`Hook` to a stand above), not as a blind reflex.
