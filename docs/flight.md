# Flight: wings, rocket boots, run boots

What the mod knows about flying and how it uses it. Every number was measured in a test instance (tModLoader
1.4.4, Classic) with `dev_controls`, a test-only bridge command that holds scripted keys for N ticks and records
the player's position and velocity every tick (`mod/LlmPlayer/Dev/ControlScriptTask.cs`). The traces are replayed
in `mod/Core.Tests/Sim/FlightTests.cs`, through the planners' model (`FlightMath`) and through the sim
(`MiniPhysics`, written separately): both match the engine to 0.02 px/tick every tick until landing.

## The model (px/tick, y down, 60 ticks/s)

| | Measured |
|---|---|
| Ground jump (held) | velocity.Y −5.01 + gravity = −4.61 for 15 ticks (vanilla, unchanged) |
| Flying tick (key held, jump over, flight time left) | −0.1, then −0.5 more while still falling or −0.1 more while rising slower than jumpSpeed/2 (2.5); no gravity; climb capped at 1.5 × jumpSpeed = **7.52** |
| The tick a held jump ends | already flies: −5.01 → −5.11, so holding jump from the ground climbs straight on |
| Key let go | gravity 0.4 up to 10.01 (a fall); Down does not stop flight while jump is held |
| Glide (wings, key held, no flight time, falling) | a third of gravity, fall speed clamped at once to 3.34 (also from a fast fall) |
| Hover (hold only while falling) | the height stays within ~1 tile, every other tick flies: twice the time in the air |
| Flight time | refills on any floor (platforms too) the tick the player stands |
| Rocket boots without wings | 7 units × 10 ticks = 70 ticks; they light **only after the key was released in the air** (holding it from the ground jump never does); then the same climb as wings |
| Wings + Rocket/Spectre/Lightning Boots | the boots add 6 ticks per unit to the wings: Angel 100 + 42 = 142 |
| Horizontal | run speed 3 (Lightning Boots 3.24), then 0.4 × runAcceleration a tick (0.032-0.035) toward the sprint speed on the ground with run boots, or toward the wings' speed in the air (gliding and falling too); in the air without wings no sprint |
| Firing a Megashark | doesn't slow the sprint or the flight |

Per wing (all climb the same way):

| Wings | Flight ticks | Air speed px/tick | Climb from a standing jump, key held |
|---|---|---|---|
| none (plain jump) | 0 | 3 | 5.8 tiles |
| Fledgling Wings | 25 | 3 (none) | 18 tiles |
| Angel / Demon Wings | 100 | 6.25 | 53 tiles |
| Frozen Wings | 130 | 6.75 | 67 tiles |
| Leaf Wings | 160 | 7.5 | 82 tiles |
| Angel Wings + Lightning Boots | 142 | 6.75 | 73 tiles |
| Rocket / Lightning / Spectre Boots only | 70 (after a release) | 3 (Lightning/Spectre sprint 6.75/6 on the ground only) | 30 tiles (jump 10 ticks, release 10, hold) |

The mod reads the gear in `ProfileBuilder.Flight`: `wingTimeMax` (read between updates it lacks the boots' bonus,
so the wing's base `FlyTime` + 6 × `rocketTimeMax` is taken when larger), the wings' `AccRunSpeedOverride`
(`ArmorIDs.Wing.Sets.Stats`), `accRunSpeed`, `runAcceleration`. Hover wings, mounts and modded wings with their own
movement are not modelled (they are treated like standard wings).

## Where it is used

- **Evasion** (`Evasion`, `ContactPredictor`): with flight, every maneuver holds the jump key for its whole
  horizon (jump and fly on / fly / hover / let go), and in the air all three vertical choices are tried in each
  direction. Used in boss fights for every strategy (the plan itself keeps the old jump behaviour; only the dodges
  fly).
- **fly_kite** (`attack strategy: "fly_kite"`, `FlyKite`): kite across the arena in the air at the wings' speed,
  hovering 7-13 tiles above the ground (platform rows don't count), dropping to the nearest floor to refill when 30
  ticks are left; turns before an arena end (braking distance + 12 tiles) so it never stops in a corner. Without wings
  it runs as kite. **Measured worse than kite for the Twins (0 wins in 14 runs vs 7 in 9)**: hovering at a steady
  height is easier to hit than sprinting on the floor and flying only to dodge. Kept as an option for other flyers.
- **Dash anticipation** (`DashThreat`): against the Twins every visible eye within 20 tiles is also treated as if it
  dashed at the player right now (13 px/tick, 12 ticks, then slowing), so the dodges keep the player on paths such a
  dash would miss (a dash can't be dodged once it has started: it covers 10 tiles in 12 ticks).
- **Plain jumps stay jumps**: with wings the key is let go when the wings would take over (holding on climbed 50-70
  tiles, out of the arena); in the air only the arena's ends bound the plan (nothing underfoot is a step to fall from).
- **Breakout** (`Breakout`): pinned near an arena end (< 20 tiles behind, the boss within 25 on the open side), fly past
  the boss, over it (under it when it is well above), until it is behind.
- **Walks** (`PathFollower.Jump`, `JumpModel`, user: "it jumps forward and flies up, instead of flying forwards or
  trying to keep a height"): a winged jump climbs only to its crossing level (`PathFollower.FlyLevel`: the lowest feet
  level clearing every column from the source to the target, one row above a higher target, plus a row of margin when
  clear), holds it (the key held only while the ballistic apex is below the level + 3 px: hover), and lets go over the
  target. Before, the key stayed held while rising, so the wings climbed until the flight time ran out (126 airborne
  stretches more than 6 tiles above both ends in 60 jungle walks). `JumpModel` models that flight (climb, hover, glide;
  run speed only, no air sprint), so with wings the planner reaches 29 tiles up and 32 across and flies over gaps, walls
  and shafts it used to pillar or bridge with platforms (the box path, not the plain arc, is checked over obstacles).
  Running jumps that carry speed (`RunningTakeoff`) stay plain jumps. Rocket boots without wings: plain jumps (not modelled).
  The play metric `overshoots` (flag at 2) counts airborne stretches on a path more than 6 tiles above both ends.
  Measured: sim course (`WingCourseTests`) 1397 → 896 ticks, 50 → 0 platforms; engine `218-wing-course` 25.4 → 15.2 s, 42
  → 0 blocks/platforms; jungle sim (60 walks) 36247 → 27901 ticks, 343 → 66 platforms; engine `205-jungle-falljump-real`
  move_to 79 → 66 s, replans 25 → 2 (but full stops 8 → 14: each flight lands and stops before the next jump).
- **Chained flights** (play metrics after the deploy: "38 full stops mid-path, mostly Jump"): once a winged jump lets go
  over its target the rest is a plain fall, so `Carries` predicts it and keeps the speed when the landing runs on into
  the next jump; a landing before another winged jump may run on over that jump's approach (`Window`, floor only)
  instead of braking short of the takeoff point. A takeoff waits one update on the ground: vanilla refills the flight
  time only in an update that starts standing and doesn't jump (a jump pressed on the touchdown tick flew on with 6
  ticks left and fell into the pit it was crossing; `MiniPhysics` models that now). Measured (3 runs each): engine
  `205` full stops 14 → 10 (42 → 30/min), move_to 66.2 → 67.3 s; `218` 14.9 → 12.0 s; jungle sim full stops 160 → 118,
  ticks 27901 → 27781; wing course sim 896 → 699 ticks.
- **Combat hops** (auto-defend / attack dodges and steps, `JumpPulse`, `CombatKit.Step`): held only while the jump
  itself lifts (`player.jump > 0`); held while rising, wings kept the body climbing until the flight time ran out
  ("auto-defend: 4 jumps climbed more than 6 tiles above both ends"). The boss plan's flying moves are unchanged.
  A walk's winged jump with no clear crossing level (`FlyLevel` 0: a crooked way up, a roof over the source) used to
  hold the key while rising up to the platform ceiling (instance 0, jungle: "move_to: 10 jumps climbed more than 6
  tiles"); it now climbs at most two rows over the higher end.
- **Air steering** (user: "if it flies straight up it goes from left to right very fast"): the landing steering
  (`WindowKey`) was bang-bang on the braking-distance limit, so on the limit it pressed Left and Right on alternate
  ticks (every press turns the sprite). It now coasts (no key: vanilla's air drag, half of RunSlowdown) while the speed
  is at most 0.3 px/tick over the limit (`AirCoastBand`; over it, as the planned brake 0.2 is under the real 0.28), and
  skips a brake inside the window when coasting still stops in it: braking alternates with coasting, not with the other
  key. Play metric `airFlips` (flag at 2 per airborne second, 10+) counts the reversals. Measured (engine, 3 runs,
  identical): `205` 264 → 74 reversals in 39 s airborne, full stops 10 → 9, move_to 67.3 → 68.5 s; `218` 50 → 8,
  12.0 → 11.9 s; `270-fly-straight-*` (a 20-high cliff, 3- and 4-wide shafts 25 deep) 8 / 4 / 4 → 1 / 2 / 2, climb
  times unchanged (2.0 / 2.5 / 2.4 s). Real-terrain fuzz (no wings) 33.9 → 29.2 full stops a minute; jungle sim (60
  winged walks) reversals 2163 → 727, ticks 27781 → ~27400, full stops 118 → 131. A coast band under the limit cut
  more reversals (`205` 60) but landed slower: fuzz 38.6 full stops a minute.
- **Corners** (user: "the bot keeps flying into walls ... doesn't take corners into account?"): `FlyLevel` plans an L (rise
  in the source column, then across), but the follower steered at the target from takeoff, so the body cut the corner of
  a ledge, a lip or a hole's edge (sim: at a full run up through a 3-wide hole in a cave roof it sailed past the hole and
  stuck under the roof). Now, below the crossing level, `RiseLimit` gives the farthest body column the hitbox may drift
  into: a column counts when the body there is clear from the level down to the feet row it will have by the time it
  gets there (pressing on at the current climb), so a diagonal stays where nothing is in the way; `LimitKey` presses on
  while coasting still stops short of that column, brakes only when coasting wouldn't (and not below 1 px/tick: a graze,
  not a reversal), and a winged takeoff is no faster than stops by it. `FlyLevel` adds its margin row only with a row of
  headroom over it (the hover overshoots its level by a few px: a stalactite tip right over the level was most of the
  jungle sim's bumps). Play metric `airBumps` (flag at 5) counts airborne ticks a wall or ceiling took the speed away
  (|vx| from 1+ px/tick to ~0, or a rise into a ceiling); its example names the kind (ceiling / wall going up / down) and
  the follower's air mode (`PathFollower.AirMode`: carry jump, plain jump, flight rising / across, flight no level, or the
  step kind), e.g. "(e.g. at (5152,579) ceiling, carry jump, 12s ago)". Measured: jungle sim (60 winged walks) bumps 40 → 23 (the rest:
  pillaring platforms under a roof, not flight), ticks 27339 → 26885, full stops 131 → 122, reversals 727 → 691;
  `FlyCornerTests` ledges/lips 5-10 tick wall contacts → none and up to 16% faster, hole 357 ticks + a replan → 152;
  `FlyStraightTests` reversals 3 → 2.
- **Town / hut bumps** (real play on the bump-metric build: "9-14 bumps (4298,540) wall going up, flight rising" in
  town, "14 (5662,618) ceiling, flight across" at a roofed hut, "24 (3953,1283) wall going down, Climb" in a rope
  shaft). Rebuilt from the fair map crops in `FlyTownTests` (every pair of stands, wings) and engine `277-fly-town-*`
  (`gen-fly-town.mjs`). Causes and fixes: (1) `RiseLimit` timed a leftward drift one tile late (it measured to the
  far edge of the next body column, not to where the hitbox enters it), so leftward rises past a wall stub weren't
  held; (2) a drop that drifted back past its target (the landing steering) counted as "not over" again and the hover
  climbed back up to the level into a house wall: `over` is latched for the flight; (3) a crossing level with no row
  of headroom (a 3-row pocket: 6 px over the body) took the hover's ~6 px overshoot into the ceiling: there it holds
  only while the apex after one more held tick (+0.5 px/tick) stays 5 px over the level; (4) a winged jump crossing one
  row up with no row over that (off a 1-tile ledge under an overhang) bonks however short the press (a press rises
  ~31 px): the planner adds `BonkJumpPenalty` 6, so the step / walk / fall wins; (5) a takeoff held at the drift limit
  short of the jump window waited there forever ("stuck at Jump", a 2-wide pit, under a lip): the limit counts as
  ready. The Climb bumps were the metric: a rope grab snaps vx to 0 and a rope's top stops the climb, so ticks on a
  rope (vanilla `pulley`) count no bumps. Sim (all pairs, every column): town flight bumps 18 → 0, fails 17 → 0, ticks
  504790 → 492394 (22 "wall going down, Fall" left: the head clips a door frame on a 1-row drop under it); hut bumps
  471 → 0, fails 323 → 0, ticks 549473 → 398209. Jungle sim (60 winged walks) bumps 23 → 20 (the rest pillaring),
  ticks 26885 → 27006, full stops 122 → 127; desert surface bumps 7 → 1, ticks 42251 → 40045, full stops 79 → 90. Engine: `277-fly-town-hut` bumps 3 → 1, 20.4 → 12.3 s,
  replans 5 → 1; `277-fly-town-town` 0 → 0; `205` airBumps 16 → 10, full stops 11 → 9; `218`, `270-*`, `275-*`,
  `276-*` unchanged; `129-ropeshaft-real-stack-down` 1 → 0, `-waypoint-down` 2 → 1. Left: `129-…-top-down-up` 53 → 51
  "ceiling, Climb": jumping off a rope's top sideways under a low roof bonks (a real bump, not fixed here).
- **Cloud in a Bottle** (measured): a jump pressed again in the air uses the extra jump first (−4.61 for 11 ticks), then
  the wings. A hover re-presses, so the first re-press of a flight is the cloud jump; the hover lets go the next tick
  (its apex is already above the level), a 1-2 tile bump. Harpy Wings: 130 flight ticks.

- **Floating drops** (`AirFetch`, `pick_up_items` / `collect`; real play: Lunar Fragments float up to ~25 tiles over a
  dead pillar, the walk failed with unreachable / goal_not_standable and the player built platform rows up to them):
  with wings, a resting drop with no floor within 5 rows under it is flown to: steer the hitbox centre at it, climb
  while the apex after letting go stays under it, hover there (vanilla's 42 px grab range pulls it in), glide down to
  refill when the flight time is gone; 8 s per drop, then the old walk (platforms). No obstacle avoidance (open sky).
  Measured: engine `282-floating-fragments-pickup` (15 stacks 6-26 tiles up, Harpy Wings) 30 of 66 fragments, 23
  platforms, 20 s time limit → 66 of 66 in 10.3 s, 0 platforms (2 runs each); a real Solar pillar kill (`221` with a
  pick_up_items step) 10 stacks in 3 s, 0 platforms; sim `AirFetchSimTests` 25 tiles up 50-72 ticks.

## Benchmarks

- [bosses/twins.md](bosses/twins.md) rounds 6-13: kite + flight dodges, keep_distance 28, spazmatism_first: 7 wins in 9
  (on foot: 0 in 15; old wing behaviour: 3 in 6).
- [bosses/skeletron-prime.md](bosses/skeletron-prime.md): kite 28 + hands_first: 8 wins, 1 timeout, 0 deaths in 9.
- `Core.Tests/Sim/TwinsSimTests.cs`: two 13 px/tick dashers in the sim (harsher than the engine): fly_kite / kite with
  wings take ~25% fewer contact hits than kite on foot.
