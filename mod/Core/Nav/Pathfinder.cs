using System.Buffers;
using System.Runtime.InteropServices;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Gather;

namespace LlmPlayer.Core.Nav;

/// <summary>
/// A* over positions of the 2x3 player body. A position (x,y) is the feet-left tile; the body
/// covers x..x+1, y-2..y and support comes from (x,y+1) or (x+1,y+1).
///
/// Step semantics (what a follower should do to execute each step):
/// <list type="bullet">
/// <item>Walk: move horizontally one tile onto supported ground; also one tile up a floor slope climbing that way or
/// onto a half block, or one tile down where a slope / half block keeps the feet on the surface (vanilla's slope
/// collision and StepDown: no jump, no fall).</item>
/// <item>StepUp: move one tile sideways and one up (Terraria auto-steps 1-tile ledges; onto a platform only while
/// holding Up, and not onto a platform with another one right above it).</item>
/// <item>Jump: from the previous position jump and steer to Pos. Clearance was checked for a
/// conservative "rise, then across, then down" box path, so rising first is always safe.</item>
/// <item>Fall: walk sideways off an edge (or, at a mid-air start, just fall) and land at Pos.</item>
/// <item>DropThrough: hold down on the platform under the feet and land at Pos.</item>
/// <item>Swim: Pos is adjacent (8-neighbourhood) to the previous position; the body is in or
/// leaving water/honey. Steps with the head in liquid (submerged: either cell of the head row) cost extra and a path
/// never has more than <see cref="MovementProfile.MaxSubmergedSteps"/> of them in a row (breath), unless
/// <see cref="MovementProfile.WaterBreathing"/>. Without <see cref="MovementProfile.CanSwim"/> (vanilla: no
/// swimming without Flippers; the player sinks and can only jump off the bottom) a body in liquid that nothing
/// holds is either rising in a water jump that started on ground (at most
/// <see cref="MovementProfile.MaxWaterJumpUp"/> tiles above it: up, diagonally up, or sideways at the top) or
/// sinking (down, diagonally down, or sideways onto ground). Entering liquid from above (walking off a shore, falling,
/// dropping) sinks. So a non-swimmer crosses water only along its bottom, and a lake deeper than breath and the water
/// jump allow is impassable except over a platform bridge (platforms may be placed into liquid).</item>
/// <item>Dig: stand still at Pos (= the previous position) and mine WorkTile. A tile with known water, honey or lava
/// right above or beside it is never dug (the liquid would flow into the hole onto the player). A run of Dig steps
/// is always followed by the move whose body needs those tiles cleared. A cactus WorkTile
/// (<see cref="TileInfo.IsCactus"/>, only with <see cref="MovementProfile.CanChopCactus"/>) is cut with an axe; it is
/// always beside the standing body (walks and step-ups only), never under it, and the cactus tiles of one column come
/// bottom first (vanilla: cutting a segment brings down everything above it, so the later ones are usually done
/// already).</item>
/// <item>BuildPlatform: place a platform at WorkTile, which ends up directly under Pos. Either
/// bridging (Pos is one tile sideways, WorkTile under it at the current feet+1 row) or climbing
/// (Pos is straight up 1..3 tiles: jump, place WorkTile below the feet near the apex, land).</item>
/// <item>BuildDown: descend a drop too deep to fall safely (e.g. a chasm with walls the pickaxe can't dig). Standing at
/// the previous position, place a platform at WorkTile (1..2 rows under Pos's feet row + 1, i.e. at most 3 rows below
/// the current feet: vanilla placement reach), then either drop through the platform underfoot (Pos straight below:
/// hold Down) or step one tile sideways off the edge (Pos one column over), and land on it. Only generated where the
/// plain fall/drop from there is not safe, finds no floor or ends in liquid (a non-swimmer can't climb back out of a pool:
/// spots above the water are only reached on platforms), so real routes and safe dry falls always win.</item>
/// <item>RopeDown (<see cref="MovementProfile.RopeCount"/> &gt; 0): a drop longer than a safe fall off a floor edge onto
/// known dry ground: hang a rope in the drop's inner column (held by the edge tile; rows from the body's head down to
/// the landing, every cell known air), walk off holding Down to grab it and climb down (<see cref="RopeClimb"/>). Pos
/// is the landing (the drop body's columns), WorkTile = (rope column, landing row). Cheap per row, so a long drop takes
/// a rope instead of a BuildDown platform staircase.</item>
/// <item>OpenDoor: stand at Pos (= the previous position) and open the closed door at WorkTile (any of its tiles);
/// always followed by the Walk into the door's column. Only plain walks pass doors (no digging, jumping or
/// falling through a door column).</item>
/// <item>CloseDoor: stand at Pos (= the previous position, the body clear of the door column) and close the door
/// at WorkTile that an earlier OpenDoor opened (<see cref="PathOptions.CloseDoorsBehind"/>). Best effort.</item>
/// </list>
/// With <see cref="MovementProfile.WaterWalk"/> (and <see cref="MovementProfile.LavaWalk"/>) the topmost cell of a
/// walkable liquid (<see cref="LiquidWalk.IsSurface"/>) supports the body like solid ground for walking, jumping,
/// falling and landing, but never anchors a placed tile and is never dropped through (that needs Down, which sinks).
/// A position held only by a liquid surface is refused once the estimated travel time to it exceeds
/// <see cref="LiquidWalk.UsableTicks"/> (the buff would run out under the player), and with a time-limited buff a path
/// never ends on one (goal, tolerance or best-effort end).
/// </summary>
public static class Pathfinder
{
    private const float WalkCost = 1f, StepUpCost = 1.5f, JumpBase = 2f, DropCost = 1.5f;
    private const float FallBase = 1f, FallPerTile = 0.2f, DigPerTile = 3f, BuildCost = 4f;
    private const float SwimCost = 2f, SwimDiagCost = 2.5f, UnknownPenalty = 2f, DoorCost = 2f;
    /// <summary>The longest fall (rows from the feet to the landing feet row) a plan may take through or onto unseen
    /// cells: a longer one is a gamble on what is down there, and is never planned (falls from a body already in the air,
    /// the start, excepted). Seen in game (Hardmode underground desert): explore_caves planned "Fall (4525,1441) ->
    /// (4525,1482)" onto an off-screen floor that was a lava lake; life 400 -> 99. A lit drop is seen to its floor; a
    /// dark one is lit, dug, roped or built down instead.</summary>
    public const int BlindDropRows = 4;
    /// <summary>Extra cost of each move between two positions in <see cref="PathOptions.NoGo"/> (a walk that starts in
    /// one leaves it by the shortest way; a move into one from outside is never planned).</summary>
    public const float NoGoPenalty = 25f;
    /// <summary>Extra cost of a step that cuts a cactus (<see cref="TileInfo.Cactus"/>), once per step: all the cactus
    /// tiles a step cuts are in one column (beside the body for walks and step-ups, anywhere in reach before a jump:
    /// ChopJumps), and cutting the lowest brings the whole column down (vanilla), so it is one cut, about a second of
    /// work. Walking, jumping, a short detour or up to 2 platforms (4 each) still win; a pillar of 3 or more loses. It
    /// used to be 40 per cactus tile (120 for a 3-row body column) and only beside the body: seen in the engine
    /// (35-cactus-box) and in game (a column of 13 platforms beside a small hill with a cactus), walks pillared up and
    /// over tall cacti instead of cutting one (and boxed in by cacti in a desert thicket, explore failed with
    /// "unreachable: searched 6 nodes" before cutting existed).</summary>
    public const float CactusChopCost = 12f;
    /// <summary>Per cobweb the body enters: the follower breaks it with a swing on the way (a tool's use time, about a
    /// walked tile and a half), far cheaper than wading through it (about 1 px/tick until it tears) but still a reason to
    /// prefer a clear way of the same length.</summary>
    public const float WebCost = 1.5f;
    /// <summary>Per thorn the body enters when thorns are passable (Kind Air with <see cref="TileInfo.Thorns"/>: the mod
    /// reads them so when their touch is cheap for the player, <see cref="Gather.HotRisk.ThornsCheap"/>). Vanilla 1.4.4
    /// breaks a thorn the player touches (TileID.Sets.TouchDamageDestroyTile) and hurts once per immunity window, so
    /// a few tiles of detour still win, a long one doesn't.</summary>
    public const float ThornCost = 3f;
    /// <summary>Extra cost of a position whose body touches a hot block (<see cref="TileInfo.Hot"/>: Hellstone or
    /// Meteorite without fire-block immunity), under the feet or beside the body. Touching one sets the player on fire
    /// (Burning: ~27 life a second and half speed, while in contact and a moment after; measured in the engine: ~5 life
    /// per tile walked over a hellstone hump, the same when hopping along it), so a detour of many tiles or a tunnel
    /// through ash (<see cref="DigPerTile"/> 3 a tile, 9 a column) wins. Since the instance-0 death "Burnt to a crisp" (wiki
    /// Burning: 30 life a second while in contact) a walk never steps onto or against a hot block at all: only a walk that
    /// starts in contact goes on through it (paying this per step), to get off by the shortest way; with no cold way the
    /// walk is refused with <see cref="HotAdvice"/>. Seen in the engine (hellbridge build without Obsidian Skin): a
    /// walk over a hellstone hill burnt the player to death.</summary>
    public const float HotTouchPenalty = 30f;
    /// <summary>Extra cost of a step whose body touches spikes (<see cref="Gather.HotRisk.IsSpike"/>: temple Wooden Spikes
    /// hit for ~80 every immunity window; flights over them are already kept clear by the arc check). A detour or a
    /// platform bridge over them wins; with no other way the walk still crosses. Seen in instance 0: routes jumped across
    /// temple spike strips, the step-off reflex fired and the walk went straight back on (~225 life at one strip).</summary>
    public const float SpikeTouchPenalty = 40f;
    /// <summary>What gets a walk past hot blocks (failure reasons).</summary>
    public const string HotAdvice = "needs an Obsidian Skin Potion or an Obsidian Skull (fire-block immunity), or blocks placed to walk on";
    /// <summary>Extra cost of a step that ends with the head in liquid (drowning risk; a dry detour of a few tiles
    /// is preferred).</summary>
    private const float SubmergedPenalty = 4f;
    /// <summary>Added per step with any body cell in honey: it slows everything to a crawl and a jump out rises ~3 tiles,
    /// so routes go around or over it (seen in play: explore_caves ended in a dark hive honey pit and couldn't get out).</summary>
    private const float HoneyPenalty = 20f;
    /// <summary>Added to <see cref="SubmergedPenalty"/> per submerged step already in the run (breath used): a dip costs
    /// little, a long dive a lot, so a dry detour, a tunnel or a platform row over the surface beats diving through a
    /// lake. Seen in play: jungle explores and walks kept routing through lakes and spent long stretches surfacing.</summary>
    private const float SubmergedRunPenalty = 2f;
    /// <summary>Extra cost of standing right beside a drop the player wouldn't survive (a chasm's rim): knockback or an
    /// overshoot there is fatal, so a route a step away from the edge is preferred (seen in game: surface explore over
    /// the corrupt surface died falling ~140 tiles into a chasm).</summary>
    private const float FatalEdgePenalty = 1f;
    /// <summary>A jump over a drop the player wouldn't survive (no safe landing under its arc) costs this much more, so a
    /// platform bridge (4 per tile: every jumpable gap) or a detour wins whenever there is one; without platforms the jump
    /// stays possible. Seen in the engine: with Eaters of Souls around, a 5-tile jump off a bridge over a chasm was knocked
    /// short and fell 25 rows (a hit in mid-air over the void is fatal; on a bridge it only pushes along it).</summary>
    private const float FatalJumpPenalty = 20f;
    /// <summary>A winged jump whose crossing level has no row of headroom (<see cref="Pathfinder"/> Jumps: it bonks).</summary>
    private const float BonkJumpPenalty = 6f;
    /// <summary>Extra cost of a stand with lava under one foot (the other floor tile holds the body): a slip, a stop a
    /// little off or a knockback there is a lava touch, so a bridge or a detour of a few tiles wins.</summary>
    public const float LavaUnderfootPenalty = 12f;
    /// <summary>A fall/drop/jump of more than <see cref="LedgeDropRows"/> rows that lands beside a fatal drop costs this
    /// much more (see Add).</summary>
    private const float FatalLedgeLandingPenalty = 100f;
    private const int LedgeDropRows = 3;
    /// <summary>A BuildDown step whose lone platform has a fatal drop beside it (building down inside a chasm: a hit
    /// there knocks the player off) costs this much more, so a bridge over the chasm or a detour wins. Seen in the
    /// engine: a walk built down 16 rows into a dark chasm to reach a ledge.</summary>
    private const float FatalBuildDownPenalty = 6f;
    /// <summary>A CloseDoor step is only added while the door is at most this many tiles from the body.</summary>
    private const int CloseDoorReach = 3;
    /// <summary>A goal the body can't occupy snaps to the nearest standable cell within this many tiles.</summary>
    public const int GoalSearchRadius = 3;
    private const int MaxBuildUp = 3, MaxBuildsTracked = 511;
    /// <summary>BuildDown lands at most this many rows lower: its platform then sits 3 rows below the source feet,
    /// the deepest vanilla's placement reach allows (tileRangeY 4: (bottom/16) + 4 - 2 rows below the feet).</summary>
    public const int MaxBuildDown = 2;
    // Jump evaluation works on 64-row column bitmasks: 2*MaxJumpUp + 5 rows must fit.
    private const int MaxJumpUpModelled = 29, MaxJumpGapModelled = 32;

    public static bool CanStand(ITileGrid grid, TilePoint p)
    {
        for (int dy = 0; dy < 3; dy++)
            for (int dx = 0; dx < 2; dx++)
                if (grid.Get(p.X + dx, p.Y - dy).BlocksBody) return false;
        return grid.Get(p.X, p.Y + 1).IsStandable || grid.Get(p.X + 1, p.Y + 1).IsStandable;
    }

    /// <summary><see cref="CanStand(ITileGrid, TilePoint)"/> as a place to stop: with unlimited
    /// <see cref="MovementProfile.WaterWalk"/> / <see cref="MovementProfile.LavaWalk"/> (gear) a walkable liquid surface
    /// under the body holds it too. Not with a time-limited buff: a path never ends on liquid then (the buff would run
    /// out under the waiting player), it only crosses it.</summary>
    public static bool CanStand(ITileGrid grid, TilePoint p, MovementProfile profile)
    {
        if (!(profile.WaterWalk || profile.LavaWalk) || profile.WaterWalkTicks != int.MaxValue) return CanStand(grid, p);
        for (int dy = 0; dy < 3; dy++)
            for (int dx = 0; dx < 2; dx++)
            {
                var t = grid.Get(p.X + dx, p.Y - dy);
                if (t.BlocksBody || (profile.LavaWalk && t.Kind == TileKind.Lava)) return false;
            }
        return LiquidWalk.Holds(grid, p.X, p.Y + 1, profile.WaterWalk, profile.LavaWalk)
               || LiquidWalk.Holds(grid, p.X + 1, p.Y + 1, profile.WaterWalk, profile.LavaWalk);
    }

    /// <summary>
    /// How many tiles the feet may rise above <paramref name="s"/> on a jump to <paramref name="t"/> without the arc
    /// ending up over a platform that lies above both feet rows (it would be risen through and then catch the
    /// player on the way down): the feet must stay strictly below that many tiles. int.MaxValue when there is none within <paramref name="maxLevels"/> + 3 rows.
    /// Same rule the search applies to jump edges; the follower uses it to release jump early.
    /// <paramref name="spikes"/>: also cap under spikes / thorns over the span (a ballistic arc bonks into them); a winged
    /// flight passes false, it holds its level and checks its own L path for hazards (as the search's box path does).
    /// </summary>
    public static int JumpPlatformCeiling(ITileGrid grid, TilePoint s, TilePoint t, int maxLevels, bool spikes = true)
    {
        int x0 = Math.Min(s.X, t.X), x1 = Math.Max(s.X, t.X) + 1, lim = Math.Min(s.Y, t.Y);
        int cap = int.MaxValue;
        // Spikes over the span (a temple corridor's Wooden Spike ceiling): the real arc rises until it bonks, so the head
        // must stay under them: feet below 3 rows under the spike row (head 42 px; seen in the engine, 258: every jump
        // over a floor strip hit the ceiling spikes, 80 a touch). The search's box path already stays under them.
        if (spikes)
            for (int x = x0; x <= x1; x++)
            for (int r = lim; r >= s.Y - maxLevels - 3; r--)
            {
                var k = grid.Get(x, r);
                if (k.BlocksBody) break;
                if (!Gather.HotRisk.IsSpike(k)) continue;
                // (One in body height is an obstacle jumped over, e.g. a cactus, not a ceiling.)
                if (r <= lim - 3) cap = Math.Min(cap, s.Y - r - 3);
                break;
            }
        for (int r = lim - 1; r >= s.Y - maxLevels - 3; r--)
            for (int x = x0; x <= x1; x++)
                if (grid.Get(x, r).Kind == TileKind.Platform) return Math.Min(cap, s.Y - r);
        return cap;
    }

    /// <summary>
    /// The 2-tile-wide body model can put a start cell inside a block the real 1.25-tile hitbox doesn't touch (seen in
    /// game: standing left of a 1-tile sand step, the feet-left tile's body covered the sand; the search treats start
    /// cells as clear and planned to walk through it). If the start body overlaps a blocking tile, use a neighbouring
    /// cell where the body fits: one row up when only floor slopes / half blocks in the feet row are in the way (the
    /// feet ride on them, sunk into their row), else the column to the left, then the right, then those one row up
    /// (again only past floor slopes / half blocks).
    /// </summary>
    public static TilePoint NormalizeStart(ITileGrid grid, TilePoint start)
    {
        if (BodyFits(grid, start)) return start;
        bool lowFeet = OnlyLowTopsInFeetRow(grid, start);
        var up = new TilePoint(start.X, start.Y - 1);
        if (lowFeet && BodyFits(grid, up)) return up;
        foreach (int dx in new[] { -1, 1 })
        {
            var c = new TilePoint(start.X + dx, start.Y);
            if (BodyFits(grid, c)) return c;
        }
        if (lowFeet)
            foreach (int dx in new[] { -1, 1 })
            {
                var c = new TilePoint(start.X + dx, start.Y - 1);
                if (BodyFits(grid, c)) return c;
            }
        // Wedged deeper (a 1-wide water slot beside rock: the 2-wide body fits nowhere next to it): the nearest cell
        // within WedgeRadius where it fits, the same row first, then up, then down. Seen in play (fixture
        // wedge_pocket_real): every move_to from such a start failed "unreachable: searched 1 nodes".
        TilePoint? best = null;
        int bestScore = int.MaxValue;
        for (int dy = -WedgeRadius; dy <= WedgeRadius; dy++)
            for (int dx = -WedgeRadius; dx <= WedgeRadius; dx++)
            {
                int score = Math.Max(Math.Abs(dx), Math.Abs(dy)) * 10 + (dy == 0 ? 0 : dy < 0 ? 1 - dy : 3 + dy) * 2 + Math.Abs(dx);
                if (score >= bestScore) continue;
                var c = new TilePoint(start.X + dx, start.Y + dy);
                if (!BodyFits(grid, c)) continue;
                best = c;
                bestScore = score;
            }
        return best ?? start;
    }

    /// <summary>How far (Chebyshev) <see cref="NormalizeStart"/> looks for a cell the body fits in when none next to the
    /// start does.</summary>
    public const int WedgeRadius = 2;

    private static bool BodyFits(ITileGrid grid, TilePoint p) => NavMath.BodyClear(grid, p);

    /// <summary>Every blocking tile of the body at p is a floor slope or half block in its feet row.</summary>
    private static bool OnlyLowTopsInFeetRow(ITileGrid grid, TilePoint p)
    {
        for (int dy = 0; dy < 3; dy++)
            for (int dx = 0; dx < 2; dx++)
            {
                var t = grid.Get(p.X + dx, p.Y - dy);
                if (t.BlocksBody && !(dy == 0 && t.IsLowTop)) return false;
            }
        return true;
    }

    public static PathResult FindPath(ITileGrid grid, TilePoint start, TilePoint goal,
        MovementProfile profile, PathOptions options)
    {
        start = NormalizeStart(grid, start);
        if (start == goal) return new PathResult(true, Array.Empty<PathStep>(), null, 0, goal);
        var r = Run(grid, start, goal, profile, options);
        return r.Success || r.BreathCuts == 0 || options.BestEffort ? r : ExplainBreath(grid, start, goal, profile, options, r);
    }

    private static PathResult Run(ITileGrid grid, TilePoint start, TilePoint goal, MovementProfile profile, PathOptions options)
    {
        var s = new Search(grid, start, goal, profile, options);
        try { return s.Run(); }
        finally { s.Dispose(); }
    }

    /// <summary>Submerged steps in a row the probe of <see cref="ExplainBreath"/> allows.</summary>
    public const int BreathProbeSteps = 4 * BreathMath.MaxSteps;

    /// <summary>
    /// No route, and the search dropped routes that stay under water/honey longer than breath allows: say so, and how
    /// long the shortest such dive would be (the same search once more with <see cref="BreathProbeSteps"/>), so the
    /// caller learns why instead of a bare "unreachable" (the route isn't taken: the dive would drown the player). Seen
    /// in play: a mine_vein walk toward Honey Blocks at the bottom of a jungle water pool.
    /// </summary>
    private static PathResult ExplainBreath(ITileGrid grid, TilePoint start, TilePoint goal, MovementProfile profile,
        PathOptions options, PathResult failed)
    {
        int allowed = Math.Max(0, profile.MaxSubmergedSteps);
        if (allowed >= BreathProbeSteps) return failed;
        var probe = Run(grid, start, goal, profile with { MaxSubmergedSteps = BreathProbeSteps }, options);
        string why = probe.Success
            ? $"route needs {probe.MaxSubmergedRun} tiles underwater > breath ({allowed} tiles; Flippers or Gills would help, or a dry way in)"
            : $"routes under water/honey longer than breath allows ({allowed} tiles) were dropped, and none within {BreathProbeSteps} tiles either";
        return failed with { FailureReason = $"{failed.FailureReason}: {why}", Underwater = probe.Success ? probe.MaxSubmergedRun : 0 };
    }

    /// <summary>
    /// <see cref="FindPath"/>, and when that finds no route ("unreachable") although the pickaxe may dig, the same search
    /// with <see cref="PathOptions.DigUnknown"/>: unseen tiles as diggable rock. Seen in game (cavern, a Life Crystal
    /// ~100 rows above): the caves the player had come down through were dark, and every known way back up ended under an
    /// unseen ceiling; unseen cells hold no platform and nothing to stand on to dig from, so move_to failed "unreachable"
    /// though digging up through them works whatever they are.
    /// </summary>
    public static PathResult FindPathOrDigUnknown(ITileGrid grid, TilePoint start, TilePoint goal,
        MovementProfile profile, PathOptions options)
    {
        var r = FindPath(grid, start, goal, profile, options);
        if (!ShouldDigUnknown(r, profile, options)) return r;
        var dug = FindPath(grid, start, goal, profile, options with { DigUnknown = true });
        return dug.Success ? dug : r;
    }

    /// <summary>A failed search worth repeating with <see cref="PathOptions.DigUnknown"/>: no route (or no known stand at
    /// the goal: it may lie in unseen rock, e.g. explore up's dig goal), digging allowed, not already digging unseen
    /// tiles, and the search ran into some (a fully known dead end stays one).</summary>
    public static bool ShouldDigUnknown(PathResult r, MovementProfile profile, PathOptions options) =>
        !r.Success && !options.DigUnknown && options.AllowDig && profile.PickPower > 0 && r.SawUnknown
        && (r.FailureReason?.StartsWith("unreachable") == true || r.FailureReason?.StartsWith("goal_not_standable") == true);

    /// <summary>
    /// <see cref="PathOptions.DigUnknown"/> searches use weighted A* with this weight on the distance estimate (the coarse
    /// map's, see Search.BuildCoarse). With every unseen cell diggable nearly every cell is reachable, so plain A* expands
    /// everything cheaper than the real route: the fixture's 100-row climb out of a cavern (CrystalClimbTests) took ~32000
    /// nodes over the whole grid with the Manhattan estimate (the budget is 20000), ~23000 with the coarse map, ~1500 with
    /// both and this weight, for a route of the same length. Weighted, it settles for a route at most this much dearer
    /// than the cheapest; it is the fallback anyway, and replans redo it as tiles come into view.
    /// </summary>
    public const float DigUnknownHeuristicWeight = 2f;

    private struct Node
    {
        public int X, Y, Parent, Builds, DigStart, DigCount, WX, WY;
        /// <summary>Hook / HookHang: the tile the hook is thrown at (<see cref="PathStep.Aim"/>).</summary>
        public int AX, AY;
        /// <summary>Steps from the start, and the nearest earlier node on the chain to here whose step dug
        /// tiles (0 = none: the start never digs), for <c>CollectRecentDigs</c>.</summary>
        public int Depth, DigAnc;
        /// <summary>Consecutive steps up to here that ended with the head in liquid (0 = head dry).</summary>
        public int Sub;
        /// <summary>Non-swimmers in liquid with nothing under the feet: tiles risen in the current water jump
        /// (1..MaxWaterJumpUp) or <see cref="Sinking"/>. 0 everywhere else (ground, dry, swimmers).</summary>
        public int Rise;
        /// <summary>Estimated ticks of travel from the start (only tracked while water walking is time-limited).</summary>
        public float T;
        public float G;
        public bool Built, Closed, HasWork, Door;
        public MoveKind Kind;
    }

    private const int Sinking = -1, HangLeft = -2, HangRight = -3;

    private sealed class Search : IDisposable
    {
        private readonly TileCache _t;
        private readonly TilePoint _start, _requestedGoal;
        private TilePoint _goal;
        private readonly MovementProfile _p;
        private readonly PathOptions _o;
        private readonly bool _canDig, _canBuild, _canChop;
        private readonly int _buildCap, _maxFallScan, _maxSub;
        private readonly bool _trackBreath, _swim;
        private readonly int _waterRise, _honeyRise;
        private readonly float _surfaceTicks, _ticksPerTile;
        private int _surfaceCut, _breathCut, _lavaCut, _sealCut, _hotCut;

        /// <summary>A block placed at (x, y) would close a water/honey surface: it goes into the liquid's top cell or right
        /// on top of it (no liquid above it, liquid in it or below it). A block deeper down (a pillar under water) doesn't.</summary>
        private bool SealsLiquid(int x, int y) => !Wet(x, y - 1) && (Wet(x, y) || Wet(x, y + 1));

        private bool Wet(int x, int y) => (_t.F(x, y) & TileCache.Liquid) != 0 || _t.Thin(x, y);

        private Node[] _nodes = new Node[1024];
        private int _count;
        private readonly int[] _flatIndex;   // window-indexed node index + 1
        private readonly int[] _fallMemo;    // window-indexed fall result (see FallScan)
        private readonly int[] _dropMemo;    // window-indexed DropRows + 1 (0 = not computed)
        private readonly ushort[] _edgeMemo; // window-indexed: bits 0-1 FatalAt, 2-3 FatalDropBeside, 4-5 HotTouch, 6-7 SinksIntoLava, 8-9 OverLava, 10-11 SpikeTouch (0 not computed, 1 no, 2 yes)
        private readonly Dictionary<long, int> _dict = new(); // states outside the window
        private readonly Dictionary<(int X, int Y, int Sub, int Rise), int> _wetDict = new(); // see Slot
        private readonly PriorityQueue<int, float> _open = new();
        private readonly List<TilePoint> _digPool = new();
        private readonly List<TilePoint> _digs = new();

        // Body rectangle of the node being expanded: its tiles are known to be clear (it may
        // have been dug out by this very path).
        private int _sx = int.MinValue / 2, _sy = int.MinValue / 2;

        public Search(ITileGrid grid, TilePoint start, TilePoint goal, MovementProfile p, PathOptions o)
        {
            _canDig = o.AllowDig && p.PickPower > 0;
            _canBuild = o.AllowBuild && p.BuildItemCount > 0;
            _canChop = o.AllowDig && p.CanChopCactus;
            _buildCap = Math.Min(p.BuildItemCount, MaxBuildsTracked);
            _t = new TileCache(grid, start, goal, _canDig ? p.PickPower : 0, p.WaterWalk, p.LavaWalk, _canChop, o.NoWork,
                o.DigUnknown && _canDig);
            int usable = p.WaterWalk || p.LavaWalk ? LiquidWalk.UsableTicks(p) : int.MaxValue;
            _surfaceTicks = usable == int.MaxValue ? float.PositiveInfinity : usable;
            _ticksPerTile = LiquidWalk.TicksPerTile(p);
            _flatIndex = ArrayPool<int>.Shared.Rent(_t.Size);
            Array.Clear(_flatIndex, 0, _t.Size);
            _fallMemo = ArrayPool<int>.Shared.Rent(_t.Size);
            Array.Clear(_fallMemo, 0, _t.Size);
            _dropMemo = ArrayPool<int>.Shared.Rent(_t.Size);
            Array.Clear(_dropMemo, 0, _t.Size);
            _edgeMemo = ArrayPool<ushort>.Shared.Rent(_t.Size);
            Array.Clear(_edgeMemo, 0, _t.Size);
            _start = start;
            _requestedGoal = goal;
            _p = p;
            _o = o;
            _maxFallScan = p.NoFallDamage ? 1024 : p.SafeFallTiles + 64;
            _trackBreath = !p.WaterBreathing;
            _maxSub = Math.Max(0, p.MaxSubmergedSteps);
            _swim = p.CanSwim;
            _waterRise = Math.Clamp(p.MaxWaterJumpUp, 0, 64);
            _honeyRise = Math.Clamp(Math.Min(p.MaxHoneyJumpUp, p.MaxWaterJumpUp), 0, 64);
            _hw = o.DigUnknown && _canDig ? DigUnknownHeuristicWeight : 1f;
            _digPerTile = DigPerTile * Math.Max(1f, o.DigPenalty);
        }

        /// <summary>Cost of digging one tile: <see cref="DigPerTile"/> x <see cref="PathOptions.DigPenalty"/>.</summary>
        private readonly float _digPerTile;

        /// <summary>Weight on the heuristic (weighted A*): 1 = the cheapest path. See <see cref="DigUnknownHeuristicWeight"/>.</summary>
        private readonly float _hw;

        public void Dispose()
        {
            ArrayPool<int>.Shared.Return(_flatIndex);
            ArrayPool<int>.Shared.Return(_fallMemo);
            ArrayPool<int>.Shared.Return(_dropMemo);
            ArrayPool<ushort>.Shared.Return(_edgeMemo);
            if (_dugStamp != null) ArrayPool<int>.Shared.Return(_dugStamp);
            if (_coarse != null) ArrayPool<int>.Shared.Return(_coarse);
            _t.Dispose();
        }

        public PathResult Run()
        {
            if (_o.GoalSet is { Count: > 0 } set)
            {
                _goalSet = set;
                _gx0 = set.Min(t => t.X); _gx1 = set.Max(t => t.X);
                _gy0 = set.Min(t => t.Y); _gy1 = set.Max(t => t.Y);
            }
            bool exactOk = true;
            if (!ResolveGoal(out _goal))
            {
                // A wide tolerance (a floating pillar's tile, 35 around) ends on any standable tile within it: the
                // requested tile itself never needs to be one.
                exactOk = false;
                if (!_o.BestEffort && _goalSet == null && _o.GoalTolerance <= GoalSearchRadius)
                    return new PathResult(false, Array.Empty<PathStep>(),
                        $"goal_not_standable: no standable position within {GoalSearchRadius} tiles of {_requestedGoal}", 0)
                    {
                        SawUnknown = (_t.Seen & TileCache.Unknown) != 0,
                    };
                _goal = _requestedGoal; // heuristic target only
            }

            if (_goalSet == null && Math.Abs(_start.X - _goal.X) + Math.Abs(_start.Y - _goal.Y) >= CoarseMinDistance)
                BuildCoarse();
            BodyHas(_start.X, _start.Y, 0xFF); // classify the start body (seeds TileCache.Seen)
            _count = 1;
            // Already under water: the start counts as the first submerged step, or as many as the breath has used up
            // (MovementProfile.BreathUsedSteps: a replan mid-dive must not get a fresh breath's worth), but always leaves
            // a couple of steps (never rejected outright: the path should still lead out; the surfacing reflex covers
            // the breath).
            int startSub = _trackBreath && HeadWet(_start.X, _start.Y)
                ? BreathMath.StartRun(_p.BreathUsedSteps, _maxSub)
                : 0;
            // A non-swimmer starting in liquid with nothing underfoot is assumed to be sinking (conservative).
            int startRise = Afloat(_start.X, _start.Y) ? Sinking : 0;
            _nodes[0] = new Node { X = _start.X, Y = _start.Y, Parent = -1, Sub = startSub, Rise = startRise };
            Slot(_start.X, _start.Y, startSub, startRise) = 1;
            _open.Enqueue(0, H(_start.X, _start.Y));

            int expanded = 0, fallback = -1, fallbackDeadline = 0, closest = 0;
            float closestH = H(_start.X, _start.Y);
            while (_open.TryDequeue(out int ni, out _))
            {
                ref var n = ref _nodes[ni];
                if (n.Closed) continue;
                n.Closed = true;
                // Not in liquid for a non-swimmer: a partial route that ends on a pool's shelf, feet in the water, has
                // dropped the player into a pool it may not leave (explore_caves' fallback leg did, fixture jungle_lake_real).
                if (_o.BestEffort && !n.Built && n.Kind != MoveKind.HookHang && CanEnd(n) && H(n.X, n.Y) < closestH
                    && (_swim || !BodyHas(n.X, n.Y, TileCache.Liquid)))
                {
                    closestH = H(n.X, n.Y);
                    closest = ni;
                }

                if (_goalSet != null)
                {
                    // Only members end the search: the goal merely steers it.
                    if (_goalSet.Contains(new TilePoint(n.X, n.Y))
                        && (CanEnd(n) || (_o.EndSubmergedOk && n.Rise == 0 && (n.Built || !Afloat(n.X, n.Y)) && !EndsOnLiquid(n.X, n.Y))))
                    {
                        var end = new TilePoint(n.X, n.Y);
                        return Success(ni, expanded) with { ResolvedGoal = end };
                    }
                }
                else if (exactOk && n.X == _goal.X && n.Y == _goal.Y && !EndsOnLiquid(n.X, n.Y)) return Success(ni, expanded);
                if (_goalSet == null && fallback < 0 && Chebyshev(n.X, n.Y) <= _o.GoalTolerance && CanEnd(n))
                {
                    // Prefer the exact goal, but don't spend much more effort looking for it.
                    fallback = ni;
                    fallbackDeadline = expanded + 256;
                }
                if (fallback >= 0 && expanded >= fallbackDeadline) break;
                if (expanded >= _o.MaxNodes) break;

                expanded++;
                Expand(ni);
            }
            if (fallback >= 0) return Success(fallback, expanded);
            if (_o.BestEffort && closest != 0)
            {
                var r = Success(closest, expanded);
                return r with { ResolvedGoal = new TilePoint(_nodes[closest].X, _nodes[closest].Y) };
            }
            string why = _surfaceCut > 0
                ? $"; water walking would run out on the way ({_surfaceTicks / 60f + LiquidWalk.MarginTicks / 60f:F0} s left, routes over liquid longer than that were dropped)"
                : "";
            if (_lavaCut > 0)
                why += "; moves into, over or beside lava were dropped (no lava immunity): bring platforms or blocks to bridge it, or Obsidian Skin";
            if (_hotCut > 0)
                why += $"; steps onto or against burning blocks (Hellstone / Meteorite: Burning, 30 life a second) were dropped: {HotAdvice}";
            if (_sealCut > 0)
                why += "; out of platforms: blocks right above water/honey were not placed (they would seal its surface; bring platforms, or seal_liquid: true)";
            return new PathResult(false, Array.Empty<PathStep>(), $"unreachable: searched {expanded} nodes{why}", expanded)
            {
                SawUnknown = (_t.Seen & TileCache.Unknown) != 0,
                BreathCuts = _breathCut,
                SealCuts = _sealCut,
            };
        }

        /// <summary>Submerged steps a step into (x, y) with the head under costs against the breath. Breath runs out per
        /// tick, not per step: a move that covers several tiles while already under (a 3-row platform climb, a jump, a
        /// fall through water) counts every tile, work done under water (a platform placed, tiles dug) counts extra, and
        /// honey twice. Seen in the engine: a walk climbed 30 rows of lake on platforms, 3 rows a step, planned as 10
        /// submerged steps, and came out with a quarter of its breath (scenario 39-navwater-lake-tunnel-flood-30-surface).
        /// Entering the water from a dry head counts one tile (the fall or jump in was in air).</summary>
        private int SubmergedCost(int parent, int x, int y, MoveKind kind, bool withDigs)
        {
            ref var pp = ref _nodes[parent];
            int tiles = pp.Sub > 0 ? Math.Max(1, Math.Max(Math.Abs(x - pp.X), Math.Abs(y - pp.Y))) : 1;
            int work = kind is MoveKind.BuildPlatform or MoveKind.BuildDown ? BreathMath.BuildUnderwaterSteps : 0;
            if (withDigs) work += _digs.Count;
            int per = _t.Honey(x, y - 2) || _t.Honey(x + 1, y - 2) ? 2 : 1;
            return per * tiles + work;
        }

        /// <summary>A path may end here: a non-swimmer can't stay in liquid with nothing underfoot (it sinks) and,
        /// unless it breathes water, mustn't be left with the head under (only swimmers can come up anywhere). Never in
        /// honey (a jump out rises ~3 tiles: seen in the engine, explore_caves ended a leg in a hive pit).</summary>
        private bool CanEnd(in Node n) =>
            (_swim || n.Rise == 0 && (!_trackBreath || !HeadWet(n.X, n.Y))) && !EndsOnLiquid(n.X, n.Y) && !HotTouch(n.X, n.Y)
            && !SpikeNear(n.X, n.Y) && !BodyInHoney(n.X, n.Y);

        /// <summary>With a time-limited water-walking buff, the body at (x, y) would wait on a liquid surface.</summary>
        private bool EndsOnLiquid(int x, int y) => !float.IsPositiveInfinity(_surfaceTicks) && SurfaceOnly(x, y);

        /// <summary>A non-swimmer's body is in liquid with no ground under it: it rises in a water jump or sinks.</summary>
        private bool Afloat(int x, int y) => !_swim && BodyHas(x, y, TileCache.Liquid) && !HasSupport(x, y);

        /// <summary>Keep the goal if the body can be there; otherwise the nearest such cell within 3.</summary>
        private bool ResolveGoal(out TilePoint goal)
        {
            goal = _requestedGoal;
            if (GoalOk(goal.X, goal.Y)) return true;
            int best = int.MaxValue;
            for (int dy = -GoalSearchRadius; dy <= GoalSearchRadius; dy++)
                for (int dx = -GoalSearchRadius; dx <= GoalSearchRadius; dx++)
                {
                    int d = dx * dx + dy * dy;
                    if (d >= best || !GoalOk(_requestedGoal.X + dx, _requestedGoal.Y + dy)) continue;
                    best = d;
                    goal = new TilePoint(_requestedGoal.X + dx, _requestedGoal.Y + dy);
                }
            return best != int.MaxValue;
        }

        /// <summary>The body fits and something holds it: ground, liquid, or — when building is allowed — a plain,
        /// anchored air (or tile-free liquid) cell under the left foot where a platform can go (mid-shaft spots the search reaches by
        /// climbing with platforms; e.g. a stand to mine ore beside a shaft).
        /// Without <see cref="MovementProfile.CanSwim"/> liquid holds nobody, and a goal with the head under water is
        /// refused (the player would be left there to drown) unless it breathes water.</summary>
        private bool GoalOk(int x, int y)
        {
            if (!(BodyClear(x, y) || (_o.DigToGoal && _canDig && BodyDiggable(x, y)))) return false;
            if (SinksIntoLava(x, y)) return false;
            if (HotTouch(x, y) || SpikeNear(x, y)) return false; // never stop on or against a burning block or spikes
            bool wet = BodyHas(x, y, TileCache.Liquid);
            if (!_swim && wet && _trackBreath && HeadWet(x, y)) return false;
            return (HasSupport(x, y) && !EndsOnLiquid(x, y)) || (wet && _swim)
                   || (_canBuild && _buildCap > 0 && PlainAirOrLiquid(x, y + 1) && Anchored(x, y + 1));
        }

        private PathResult Success(int ni, int expanded)
        {
            var chain = new List<int>();
            for (int i = ni; _nodes[i].Parent >= 0; i = _nodes[i].Parent) chain.Add(i);
            chain.Reverse();
            var steps = new List<PathStep>(chain.Count);
            foreach (int i in chain)
            {
                ref var n = ref _nodes[i];
                ref var parent = ref _nodes[n.Parent];
                var from = new TilePoint(parent.X, parent.Y);
                for (int d = 0; d < n.DigCount; d++)
                    steps.Add(new PathStep(from, MoveKind.Dig, _digPool[n.DigStart + d]));
                if (n.Door)
                {
                    steps.Add(new PathStep(from, MoveKind.OpenDoor, new TilePoint(n.WX, n.WY)));
                    steps.Add(new PathStep(new TilePoint(n.X, n.Y), n.Kind));
                    continue;
                }
                steps.Add(new PathStep(new TilePoint(n.X, n.Y), n.Kind,
                    n.HasWork ? new TilePoint(n.WX, n.WY) : null,
                    n.Kind is MoveKind.Hook or MoveKind.HookHang ? new TilePoint(n.AX, n.AY) : null));
            }
            if (_o.CloseDoorsBehind) AddDoorCloses(steps);
            int maxSub = 0;
            foreach (int i in chain) maxSub = Math.Max(maxSub, _nodes[i].Sub);
            return new PathResult(true, steps, null, expanded, _goal) { MaxSubmergedRun = maxSub };
        }

        /// <summary>
        /// After each OpenDoor, close the door again at the first standing position whose body is clear of the door
        /// column (and within <see cref="CloseDoorReach"/> of it), unless the path still has to pass that column later.
        /// </summary>
        private static void AddDoorCloses(List<PathStep> steps)
        {
            for (int i = 0; i < steps.Count; i++)
            {
                if (steps[i].Kind != MoveKind.OpenDoor || steps[i].WorkTile is not { } door) continue;
                int j = i + 1;
                while (j < steps.Count && (!Standing(steps[j].Kind) || Covers(steps[j].Pos, door.X))) j++;
                if (j >= steps.Count) continue;
                var at = steps[j].Pos;
                int gap = at.X > door.X ? at.X - door.X : door.X - (at.X + 1);
                if (gap > CloseDoorReach || Math.Abs(at.Y - door.Y) > CloseDoorReach) continue;
                bool again = false;
                for (int k = j + 1; k < steps.Count && !again; k++) again = Covers(steps[k].Pos, door.X);
                if (again) continue;
                steps.Insert(j + 1, new PathStep(at, MoveKind.CloseDoor, door));
            }
        }

        private static bool Standing(MoveKind k) =>
            k is MoveKind.Walk or MoveKind.StepUp or MoveKind.Jump or MoveKind.Fall or MoveKind.DropThrough or MoveKind.BuildDown
                or MoveKind.RopeDown or MoveKind.Climb;

        private static bool Covers(TilePoint body, int column) => column == body.X || column == body.X + 1;

        private int Chebyshev(int x, int y) => Math.Max(Math.Abs(x - _goal.X), Math.Abs(y - _goal.Y));
        /// <summary>Manhattan distance to the goal, or with a <see cref="PathOptions.GoalSet"/> to the set's bounding box
        /// (the set surrounds the goal: aiming at its centre would overestimate and steer past nearer members).</summary>
        private float H(int x, int y)
        {
            if (_coarse != null && CoarseH(x, y) is var c && c >= 0) return c;
            return _goalSet == null
                ? Math.Abs(x - _goal.X) + Math.Abs(y - _goal.Y)
                : Math.Max(0, Math.Max(_gx0 - x, x - _gx1)) + Math.Max(0, Math.Max(_gy0 - y, y - _gy1));
        }

        // ---- coarse cost-to-goal map (the heuristic of long searches) ------------------------------------------------

        /// <summary>Coarse cost from each window cell to the goal (window-indexed; <see cref="CoarseUnreached"/> = no way
        /// there even for a 1x1 body that digs everything diggable), or null: Manhattan distance instead.</summary>
        private int[]? _coarse;
        private const int CoarseUnreached = int.MaxValue;
        /// <summary>Per cell entered: open 1 (like the Manhattan estimate), liquid 2 (a swim step), diggable rock 10 (a
        /// body moving a tile through solid rock digs a 3-tall column, 3 x <see cref="DigPerTile"/> + the step; climbing a
        /// row digs 2 and places a platform). Cheaper rock (4) let the search wander the open caves first: 4x the nodes.</summary>
        private const int CoarseOpen = 1, CoarseLiquid = 2, CoarseRock = 10;
        /// <summary>Added to the Manhattan estimate of a cell the coarse map can't reach the goal from: searched last
        /// (a route may still leave the window).</summary>
        private const float CoarseUnreachedPenalty = 100000f;

        /// <summary>
        /// Searches whose straight-line estimate is at least this long get the coarse map as their heuristic: Manhattan
        /// distance counts a tile of rock like a tile of air, so a search that has to dig (or go round) expands every cell
        /// cheaper than the real route first. Seen in game (cavern, a Life Crystal ~100 rows up): "unreachable: searched
        /// 20000 nodes" without a window.
        /// </summary>
        public const int CoarseMinDistance = 48;

        /// <summary>Coarse estimate for the body at (x, y): the cheapest of its cells; -1 = outside the map (Manhattan).</summary>
        private float CoarseH(int x, int y)
        {
            int best = CoarseUnreached;
            for (int r = y - 2; r <= y; r++)
                for (int c = x; c <= x + 1; c++)
                {
                    if (!_t.TryIndex(c, r, out int i)) return -1;
                    if (_coarse![i] < best) best = _coarse[i];
                }
            if (best == CoarseUnreached)
                return Math.Abs(x - _goal.X) + Math.Abs(y - _goal.Y) + CoarseUnreachedPenalty;
            return best;
        }

        /// <summary>Dial's algorithm (costs 1..4) from the goal body's cells over the planning window, 4-connected, every
        /// cell the search could ever put part of the body in: open, liquid, a door, a cactus it may cut, or rock it may
        /// dig (unseen cells too with DigUnknown). A relaxation of the real moves (no body size, no support, no breath),
        /// so a cell it can't reach can't reach the goal inside the window either.</summary>
        private void BuildCoarse()
        {
            int size = _t.Size, w = _t.W;
            var d = ArrayPool<int>.Shared.Rent(size);
            Array.Fill(d, CoarseUnreached, 0, size);
            const int buckets = CoarseRock + 1;
            var q = new Queue<int>[buckets];
            for (int b = 0; b < buckets; b++) q[b] = new Queue<int>();
            int pending = 0;
            for (int r = _goal.Y - 2; r <= _goal.Y; r++)
                for (int c = _goal.X; c <= _goal.X + 1; c++)
                    if (_t.TryIndex(c, r, out int gi) && d[gi] != 0)
                    {
                        d[gi] = 0;
                        q[0].Enqueue(gi);
                        pending++;
                    }
            int cur = 0, dist = 0;
            Span<int> nb = stackalloc int[4];
            while (pending > 0)
            {
                while (q[cur].Count == 0)
                {
                    cur = (cur + 1) % buckets;
                    dist++;
                }
                int i = q[cur].Dequeue();
                pending--;
                if (d[i] != dist) continue; // stale entry
                int cx = _t.X0 + i % w, cy = _t.Y0 + i / w;
                // The cost of entering a cell is paid by whoever steps into it; going backwards from the goal, the cell
                // being left (i) is the one entered.
                int step = CoarseCost(cx, cy);
                if (step < 0) continue;
                nb[0] = cx - 1; nb[1] = cx + 1; nb[2] = cx; nb[3] = cx;
                for (int k = 0; k < 4; k++)
                {
                    int nx = nb[k], ny = k < 2 ? cy : cy + (k == 2 ? -1 : 1);
                    if (!_t.TryIndex(nx, ny, out int ni) || d[ni] <= dist + step) continue;
                    if (CoarseCost(nx, ny) < 0) continue;
                    d[ni] = dist + step;
                    q[(cur + step) % buckets].Enqueue(ni);
                    pending++;
                }
            }
            _coarse = d;
        }

        /// <summary>Coarse cost of a cell (see BuildCoarse), -1 = impassable.</summary>
        private int CoarseCost(int x, int y)
        {
            ushort f = _t.F(x, y);
            if ((f & TileCache.Deadly) != 0) return (f & TileCache.Choppable) != 0 ? CoarseRock : -1;
            if ((f & TileCache.Block) != 0)
                return (f & TileCache.Door) != 0 ? CoarseOpen : (f & TileCache.Diggable) != 0 ? CoarseRock : -1;
            return (f & TileCache.Liquid) != 0 ? CoarseLiquid : CoarseOpen;
        }

        private IReadOnlySet<TilePoint>? _goalSet;
        private int _gx0, _gx1, _gy0, _gy1;

        /// <summary>
        /// States are keyed by position only. Builds used are carried in the node (and capped when
        /// generating edges) but are not part of the key: keying on them multiplies the state
        /// space by the build cap and made budget-exhausting searches ~4x slower. "Built" needs no
        /// key either: an unsupported, dry position is only ever reachable by building under it.
        /// Trade-off: a cheaper route using more platforms can shadow a dearer one using fewer.
        /// Submerged positions (head in liquid) are the exception: they are keyed with their run length of submerged
        /// steps (≤ MaxSubmergedSteps, so at most that many states per wet cell), so a cheap route that has been
        /// under water for long can't shadow one with air left. A cell is wet or dry for the whole search.
        /// Likewise a non-swimmer afloat is keyed with its water-jump state (rise so far, or sinking), so a cheap
        /// sinking arrival can't shadow a rising one that still gets out.
        /// </summary>
        private ref int Slot(int x, int y, int sub, int rise)
        {
            if (sub > 0 || rise != 0)
                return ref CollectionsMarshal.GetValueRefOrAddDefault(_wetDict, (x, y, sub, rise), out _);
            if (_t.TryIndex(x, y, out int i)) return ref _flatIndex[i];
            long key = ((long)x << 32) | (uint)y;
            return ref CollectionsMarshal.GetValueRefOrAddDefault(_dict, key, out _);
        }

        /// <param name="rise">For a non-swimmer ending afloat (in liquid, nothing underfoot): tiles risen in the
        /// current water jump, or <see cref="Sinking"/> (the default: falling or walking into liquid sinks).
        /// Ignored (0) anywhere else.</param>
        private void Add(int parent, int x, int y, int builds, bool built, float cost, MoveKind kind,
            bool withDigs = false, int wx = 0, int wy = 0, bool hasWork = false, bool door = false, int rise = Sinking,
            int ax = 0, int ay = 0)
        {
            if (built || !Afloat(x, y)) rise = 0;
            // Nothing is built inside a kept-clear column (PathOptions.NoBuild).
            if (hasWork && kind is MoveKind.BuildPlatform or MoveKind.BuildDown && _o.NoBuild is { Count: > 0 } keep)
                foreach (var r in keep)
                    if (r.Contains(wx, wy)) return;
            // A body hanging on its hook is its own state (per side of the latched tile): it must not shadow, or be
            // shadowed by, a stand or a platform built at the same cell.
            if (kind == MoveKind.HookHang) rise = HookSim.HangSide(new TilePoint(x, y), new TilePoint(wx, wy)) < 0 ? HangLeft : HangRight;
            // A block (platforms ran out) right above water/honey seals the surface (MovementProfile.SealLiquid).
            if (hasWork && kind is MoveKind.BuildPlatform or MoveKind.BuildDown && !_p.SealLiquid && !_p.BuildIsPlatform(builds)
                && SealsLiquid(wx, wy))
            {
                _sealCut++;
                return;
            }
            // A stand whose feet sink into a lava row (a half block / slope's low side beside lava) is never planned: the
            // hitbox touches the lava there (a platform placed under the feet holds it at the row's top instead).
            if (!built && SinksIntoLava(x, y))
            {
                _lavaCut++;
                return;
            }
            float t = 0f;
            if (!float.IsPositiveInfinity(_surfaceTicks))
            {
                ref var pp = ref _nodes[parent];
                int tiles = Math.Max(1, Math.Max(Math.Abs(x - pp.X), Math.Abs(y - pp.Y)));
                t = pp.T + tiles * _ticksPerTile + (withDigs ? _digs.Count * DigTicksEstimate : 0)
                    + (hasWork ? WorkTicksEstimate : 0) + (door ? WorkTicksEstimate : 0);
                if (t > _surfaceTicks && !built && SurfaceOnly(x, y))
                {
                    _surfaceCut++;
                    return; // the buff would be gone by then: the player would sink
                }
            }
            float g = _nodes[parent].G + cost;
            if (_o.AvoidMoves is { } avoid
                && avoid.TryGetValue((new TilePoint(_nodes[parent].X, _nodes[parent].Y), new TilePoint(x, y)), out float failed))
            {
                if (float.IsPositiveInfinity(failed)) return; // failed twice while followed: never again this walk
                g += failed;
            }
            if (_o.AvoidStands is { } stands && stands.TryGetValue(new TilePoint(x, y), out float missed))
            {
                if (float.IsPositiveInfinity(missed)) return;
                g += missed;
            }
            // Kept-out cells (PathOptions.NoGo: an avoided biome, lava the walk's caller touched): never moved into; a walk
            // that starts inside leaves at a cost per move.
            if (_o.NoGo is { } nogo && nogo.HasBody(x, y))
            {
                if (!nogo.HasBody(_nodes[parent].X, _nodes[parent].Y)) return;
                g += NoGoPenalty;
            }
            if (BodyHas(x, y, TileCache.Unknown)) g += UnknownPenalty;
            if (BodyInHoney(x, y)) g += HoneyPenalty;
            int sub = 0;
            if (_trackBreath && HeadWet(x, y))
            {
                // Honey: half water's speed (a quarter of the velocity moves the body), so a step there takes as long as
                // two in water and counts twice against the breath.
                sub = _nodes[parent].Sub + SubmergedCost(parent, x, y, kind, withDigs);
                if (sub > _maxSub)
                {
                    _breathCut++;
                    return; // out of breath
                }
                g += SubmergedPenalty + SubmergedRunPenalty * (sub - 1);
            }
            ref int slot = ref Slot(x, y, sub, rise);
            int idx = slot - 1;
            if (idx >= 0)
            {
                ref var old = ref _nodes[idx];
                if (old.Closed || g >= old.G) return;
            }
            // (After the cheap check: the penalty only adds.)
            if (!_p.NoFallDamage && kind == MoveKind.BuildDown && (FatalAt(x - 1, y) || FatalAt(x + 1, y)))
            {
                g += FatalBuildDownPenalty;
                if (idx >= 0 && g >= _nodes[idx].G) return;
            }
            if (!_p.NoFallDamage && !built && FatalDropBeside(x, y) && !Afloat(x, y))
            {
                g += FatalEdgePenalty;
                // Dropping more than a few rows onto a ledge with a fatal drop beside it (a chasm wall's ledge): landing
                // with sideways speed or a hit there goes over (the planned stop is only a tile or two wide).
                if (kind is MoveKind.Fall or MoveKind.DropThrough or MoveKind.Jump && y - _nodes[parent].Y > LedgeDropRows)
                    g += FatalLedgeLandingPenalty;
                if (idx >= 0 && g >= _nodes[idx].G) return;
            }
            if (_t.AnyWeb && WebsEntered(parent, x, y) is > 0 and var webs)
            {
                g += webs;
                if (idx >= 0 && g >= _nodes[idx].G) return;
            }
            if (HotTouch(x, y) || (kind == MoveKind.Jump && HotCeiling(x, y))
                || (_t.AnyHot && kind is MoveKind.Jump or MoveKind.Fall or MoveKind.DropThrough && HotUnderFlight(_nodes[parent].X, _nodes[parent].Y, x, y)))
            {
                // Never onto or against a hot block; only a walk that starts in contact may go on through it, to get out
                // (every step costs HotTouchPenalty, so it leaves by the shortest way).
                if (!HotTouch(_nodes[parent].X, _nodes[parent].Y))
                {
                    _hotCut++;
                    return;
                }
                g += HotTouchPenalty;
                if (idx >= 0 && g >= _nodes[idx].G) return;
            }
            if (SpikeTouch(x, y))
            {
                g += SpikeTouchPenalty;
                if (idx >= 0 && g >= _nodes[idx].G) return;
            }
            if (!built && LavaUnderfoot(x, y))
            {
                g += LavaUnderfootPenalty;
                if (idx >= 0 && g >= _nodes[idx].G) return;
            }
            if (idx < 0)
            {
                idx = _count++;
                if (idx == _nodes.Length) Array.Resize(ref _nodes, _nodes.Length * 2);
                slot = idx + 1;
            }
            int digStart = 0, digCount = 0;
            if (withDigs && _digs.Count > 0)
            {
                digStart = _digPool.Count;
                digCount = _digs.Count;
                _digPool.AddRange(_digs);
            }
            ref var par = ref _nodes[parent];
            int depth = par.Depth + 1, digAnc = par.DigCount > 0 ? parent : par.DigAnc;
            _nodes[idx] = new Node
            {
                Depth = depth, DigAnc = digAnc,
                X = x, Y = y, G = g, Parent = parent, Builds = builds, Built = built, Kind = kind, Sub = sub, Rise = rise, T = t,
                DigStart = digStart, DigCount = digCount, HasWork = hasWork, WX = wx, WY = wy, Door = door, AX = ax, AY = ay,
            };
            _open.Enqueue(idx, g + _hw * H(x, y));
        }

        /// <summary>The body at (x, y) stands on ground and one or two tiles to either side (two: off a 2-wide ledge) there
        /// is nothing under it but a drop longer than a safe fall (or one into the dark: no known landing). Tiles only (no
        /// path state). Seen in game: a fall onto a 2-wide ledge inside a chasm counted as safe ground beside the body.</summary>
        private bool FatalDropBeside(int x, int y)
        {
            int memo = -1;
            if (_t.TryIndex(x, y, out int wi))
            {
                memo = wi;
                int m = (_edgeMemo[wi] >> 2) & 3;
                if (m != 0) return m == 2;
            }
            bool fatal = ((_t.F(x, y + 1) | _t.F(x + 1, y + 1)) & TileCache.Stand) != 0
                && (FatalAt(x - 1, y) || FatalAt(x + 1, y) || (BodyOpen(x - 1, y) && FatalAt(x - 2, y))
                    || (BodyOpen(x + 1, y) && FatalAt(x + 2, y)));
            if (memo >= 0) _edgeMemo[memo] |= (ushort)((fatal ? 2 : 1) << 2);
            return fatal;
        }

        /// <summary>Cost of the cobwebs (each one is cleared with a swing on the way: <see cref="WebCost"/>) and passable
        /// thorns (<see cref="ThornCost"/>) in the body at (x, y) that the parent's body didn't already hold.</summary>
        private float WebsEntered(int parent, int x, int y)
        {
            ref var pp = ref _nodes[parent];
            float n = 0;
            for (int r = y - 2; r <= y; r++)
                for (int c = x; c <= x + 1; c++)
                    if (!(c >= pp.X && c <= pp.X + 1 && r >= pp.Y - 2 && r <= pp.Y))
                        n += _t.Web(c, r) ? WebCost : _t.Thorn(c, r) ? ThornCost : 0;
            return n;
        }

        /// <summary>A body at (x, y) touches a hot block (<see cref="TileInfo.Hot"/>): one of the two floor tiles under the
        /// feet, or a tile right beside the body's three rows (memoised per cell).</summary>
        private bool HotTouch(int x, int y)
        {
            int memo = -1;
            if (_t.TryIndex(x, y, out int wi))
            {
                memo = wi;
                int m = (_edgeMemo[wi] >> 4) & 3;
                if (m != 0) return m == 2;
            }
            // The floor row's corner tiles count too: the hitbox stops a few pixels off the stand's middle, and vanilla's
            // touch test includes edges and corners (engine scenario 118: one such touch at a vein's edge, 28 ticks of Burning).
            bool hot = _t.Hot(x, y + 1) || _t.Hot(x + 1, y + 1) || _t.Hot(x - 1, y + 1) || _t.Hot(x + 2, y + 1);
            for (int r = y - 2; r <= y && !hot; r++) hot = _t.Hot(x - 1, r) || _t.Hot(x + 2, r);
            if (memo >= 0) _edgeMemo[memo] |= (ushort)((hot ? 2 : 1) << 4);
            return hot;
        }

        /// <summary>A body at (x, y) touches spikes: a floor tile, a tile beside the body or right over the head. Not the floor
        /// corners (<see cref="SpikeNear"/>): a run or a take-off passes flush beside a strip with the hitbox 6 px clear of it
        /// (before, explore paths dug under a spike strip they used to jump cleanly: engine 78-temple-corridor-*-explore).</summary>
        private bool SpikeTouch(int x, int y)
        {
            int memo = -1;
            if (_t.TryIndex(x, y, out int wi))
            {
                memo = wi;
                int m = (_edgeMemo[wi] >> 10) & 3;
                if (m != 0) return m == 2;
            }
            bool s = _t.Spike(x, y + 1) || _t.Spike(x + 1, y + 1) || _t.Spike(x, y - 3) || _t.Spike(x + 1, y - 3);
            for (int r = y - 2; r <= y && !s; r++) s = _t.Spike(x - 1, r) || _t.Spike(x + 2, r);
            if (memo >= 0) _edgeMemo[memo] |= (ushort)((s ? 2 : 1) << 10);
            return s;
        }

        /// <summary><see cref="SpikeTouch"/> or a floor corner on spikes: no walk stops there (the hitbox stops a few
        /// pixels off the stand's middle).</summary>
        private bool SpikeNear(int x, int y) => SpikeTouch(x, y) || _t.Spike(x - 1, y + 1) || _t.Spike(x + 2, y + 1);

        /// <summary>A jump or fall from (px, py) to (x, y) passes low over a hot block: one lies in the take-off or the
        /// landing floor row (or between them) under the columns the flight crosses. The planner only checks where a
        /// flight ends; the body comes down along the landing row and lands a tile or two short on the hot block. Seen in
        /// engine scenario 118: "Jump (4511,2249)->(4517,2250)" off a platform bridge over a Hellstone vein's last two
        /// tiles landed on them four times in a row (30 life each).</summary>
        private bool HotUnderFlight(int px, int py, int x, int y)
        {
            int c0 = Math.Min(px, x) - 1, c1 = Math.Max(px, x) + 2;
            int r0 = Math.Min(py, y) + 1, r1 = Math.Max(py, y) + 1;
            for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++)
                    if (_t.Hot(c, r)) return true;
            return false;
        }

        /// <summary>A hot block right over the head of a body at (x, y): a jump landing there bumps into it.</summary>
        private bool HotCeiling(int x, int y) => _t.Hot(x, y - 3) || _t.Hot(x + 1, y - 3);

        /// <summary>Lava in a cell (or an unseen cell taken for lava: Deadly and Unknown). Not a liquid surface the
        /// profile walks on (LavaWalk: the mod sets it only with lava immunity).</summary>
        private bool LavaCell(int x, int y)
        {
            ushort f = _t.F(x, y);
            if ((f & TileCache.Deadly) == 0 || (f & (TileCache.Block | TileCache.Stand)) != 0) return false;
            var k = _t.Kind(x, y);
            return k == TileKind.Lava || k == TileKind.Unknown;
        }

        /// <summary>
        /// A body standing at (x, y) sinks into a floor row that holds lava: one of the two floor tiles is a half block or
        /// a floor slope whose low side faces a lava cell in the same row (under the body or right beside it). The hitbox
        /// rests on the highest surface point under it, so where it overlaps both the lava column and the low side of
        /// the shaped block its feet go below the lava's top. Seen in play (Underworld, fixture lava_walk): move_to walked
        /// off a block row onto the low left side of a '/' slope with lava in the column beside it; the hitbox sank 6 px
        /// into the lava row (one lava touch, 270 → 229 life). A slope rising toward the lava ('\' with lava on its left)
        /// holds the hitbox at the row's top there: safe. Memoised per cell.
        /// </summary>
        private bool SinksIntoLava(int x, int y)
        {
            if (_p.LavaWalk) return false;
            int memo = -1;
            if (_t.TryIndex(x, y, out int wi))
            {
                memo = wi;
                int m = (_edgeMemo[wi] >> 6) & 3;
                if (m != 0) return m == 2;
            }
            bool sinks = false;
            for (int c = x; c <= x + 1 && !sinks; c++)
            {
                ushort f = _t.F(c, y + 1);
                if ((f & TileCache.LowTop) == 0 || RecentlyDug(c, y + 1)) continue;
                bool lowLeft = (f & TileCache.RisesLeft) == 0, lowRight = (f & TileCache.RisesRight) == 0;
                sinks = (lowLeft && LavaCell(c - 1, y + 1)) || (lowRight && LavaCell(c + 1, y + 1));
            }
            if (memo >= 0) _edgeMemo[memo] |= (ushort)((sinks ? 2 : 1) << 6);
            return sinks;
        }

        /// <summary>One of the two floor tiles under a body at (x, y) is lava (the other holds it).</summary>
        private bool LavaUnderfoot(int x, int y) => !_p.LavaWalk && (LavaCell(x, y + 1) || LavaCell(x + 1, y + 1));

        /// <summary>
        /// Without lava walking: a body at (x, y) with nothing under it would come down into lava, i.e. the first row under
        /// it that holds anything has lava under one column and no full-height floor (a block, not a half block or slope,
        /// or a platform) under the other. A 1-wide lava gap between full blocks doesn't count: the 1.25-tile hitbox can't
        /// go in and rests at the floor's top. The scan stops at unseen cells (not lava as far as anyone knows). Memoised per cell.
        /// </summary>
        private bool OverLava(int x, int y)
        {
            if (_p.LavaWalk) return false;
            int memo = -1;
            if (_t.TryIndex(x, y, out int wi))
            {
                memo = wi;
                int m = (_edgeMemo[wi] >> 8) & 3;
                if (m != 0) return m == 2;
            }
            bool lava = false;
            // Only as deep as FatalAt's drop scan looks (deeper is a fatal fall anyway), and no further than known
            // tiles: classifying unseen cells far below would mark the search as having seen unknown tiles
            // (SawUnknown, the DigUnknown fallback) for nothing.
            int scan = Math.Min(OverLavaScan, _p.SafeFallTiles + 2);
            for (int r = y + 1; r <= y + scan; r++)
            {
                if (_t.Kind(x, r) == TileKind.Unknown || _t.Kind(x + 1, r) == TileKind.Unknown) break;
                bool l0 = LavaCell(x, r), l1 = LavaCell(x + 1, r);
                ushort f0 = _t.F(x, r), f1 = _t.F(x + 1, r);
                if (l0 || l1)
                {
                    lava = !(l0 ? FullTop(f1) : FullTop(f0)) || (l0 && l1);
                    break;
                }
                if (((f0 | f1) & (TileCache.Stand | TileCache.Liquid)) != 0) break;
            }
            if (memo >= 0) _edgeMemo[memo] |= (ushort)((lava ? 2 : 1) << 8);
            return lava;
        }

        private static bool FullTop(ushort f) => (f & TileCache.Stand) != 0 && (f & (TileCache.LowTop | TileCache.Surface)) == 0;

        /// <summary>Rows <see cref="OverLava"/> looks down.</summary>
        private const int OverLavaScan = 200;

        /// <summary>A body at (x, y) would have nothing under it and fall further than is safe (memoised per cell).</summary>
        private bool FatalAt(int x, int y)
        {
            int memo = -1;
            if (_t.TryIndex(x, y, out int wi))
            {
                memo = wi;
                int m = _edgeMemo[wi] & 3;
                if (m != 0) return m == 2;
            }
            bool fatal = ((_t.F(x, y + 1) | _t.F(x + 1, y + 1)) & TileCache.Stand) == 0 && BodyOpen(x, y)
                         && (!SafeLanding(x, y) || DeepLiquidLanding(x, y));
            if (memo >= 0) _edgeMemo[memo] |= fatal ? (ushort)2 : (ushort)1;
            return fatal;
        }

        /// <summary>Liquid rows under a landing that make it a trap for a non-swimmer who can drown: more than a water jump
        /// off the bottom gets the head back out of (<see cref="MovementProfile.MaxWaterJumpUp"/> + the body's height).</summary>
        private int DeepLiquidRows => _waterRise + 3;

        /// <summary>
        /// A non-swimmer who can drown falling from (x, y) lands in liquid deeper than <see cref="DeepLiquidRows"/>: it
        /// sinks to the bottom with no way up but building or digging (counted like a fatal drop: a route right beside
        /// such water, or a long drop onto its rim, costs extra, so a slip or an overshoot doesn't end in it). Seen in play
        /// (fixture drown_jungle_shaft): a cave floor beside a lake whose middle was a pit flooded 23 rows deep; the
        /// player ended at the pit's bottom and drowned.
        /// </summary>
        private bool DeepLiquidLanding(int x, int y)
        {
            if (_swim || !_trackBreath) return false;
            int ly = y + DropRows(x, y);
            int rows = 0;
            for (int r = ly + 1; rows <= DeepLiquidRows; r++, rows++)
            {
                int f0 = _t.F(x, r), f1 = _t.F(x + 1, r);
                if (((f0 | f1) & TileCache.Stand) != 0) return false; // the bottom (either column holds the body)
                if (((f0 & f1) & TileCache.Liquid) == 0) return false;
            }
            return true;
        }

        /// <summary>The body cells at (x, y) hold no block or deadly tile (by the tiles alone).</summary>
        private bool BodyOpen(int x, int y)
        {
            for (int r = y - 2; r <= y; r++)
                if (((_t.F(x, r) | _t.F(x + 1, r)) & (TileCache.Block | TileCache.Deadly)) != 0) return false;
            return true;
        }

        /// <summary>A body falling from (x, y) lands within a safe fall, or in liquid.</summary>
        private bool SafeLanding(int x, int y) => _p.NoFallDamage || DropRows(x, y) <= _p.SafeFallTiles;

        /// <summary>Rows a body at (x, y) falls before something holds it (liquid holds), capped at SafeFallTiles + 1
        /// (also for a deadly tile or the window's edge). Memoised per cell (+1, 0 = not computed): a column's cells
        /// share their answer, so each is computed once.</summary>
        private int DropRows(int x, int y)
        {
            int cap = _p.SafeFallTiles + 1;
            // Walk down to a cell that is memoised or decides itself, then fill the memo back up.
            Span<int> path = stackalloc int[Math.Min(cap + 1, 256)];
            int n = 0, result, yy = y;
            bool cut = false;
            for (;;)
            {
                // At the cap the walked rows decide (they are all open); outside the window nothing is known: unsafe,
                // and not memoised.
                if (yy - y >= cap)
                {
                    // Only the first cell's depth is decided (it is cap); the ones below may still find ground.
                    if (n > 0) _dropMemo[path[0]] = cap + 1;
                    return cap;
                }
                if (n >= path.Length || !_t.TryIndex(x, yy, out int wi)) { result = cap; cut = true; break; }
                int m = _dropMemo[wi];
                if (m != 0) { result = m - 1; break; }
                int f = _t.F(x, yy + 1) | _t.F(x + 1, yy + 1);
                if ((f & (TileCache.Stand | TileCache.Liquid)) != 0) { _dropMemo[wi] = 1; result = 0; break; }
                if ((f & TileCache.Deadly) != 0) { _dropMemo[wi] = cap + 1; result = cap; break; }
                path[n++] = wi;
                yy++;
            }
            for (int i = n - 1; i >= 0; i--)
            {
                result = Math.Min(cap, result + 1);
                if (!cut) _dropMemo[path[i]] = result + 1;
            }
            return result;
        }

        /// <summary>Rough ticks per dug tile and per placed tile / opened door, for the water-walk time estimate.</summary>
        private const float DigTicksEstimate = 30f, WorkTicksEstimate = 20f;

        // ---- tile predicates -------------------------------------------------------------

        /// <summary>The body at (x, y) is held, but only by a liquid surface (water walking).</summary>
        private bool SurfaceOnly(int x, int y)
        {
            bool surface = false;
            for (int c = x; c <= x + 1; c++)
            {
                if (!Holds(c, y + 1)) continue;
                if ((_t.F(c, y + 1) & TileCache.Surface) == 0) return false;
                surface = true;
            }
            return surface;
        }

        private bool InSource(int x, int y) => x >= _sx && x <= _sx + 1 && y >= _sy - 2 && y <= _sy;

        /// <summary>Body may occupy this tile (not solid, not lava/hazard).</summary>
        private bool Passable(int x, int y) =>
            InSource(x, y) || (_t.F(x, y) & (TileCache.Block | TileCache.Deadly)) == 0;

        /// <summary>Some body cell holds honey (a water jump there rises <see cref="MovementProfile.MaxHoneyJumpUp"/>).</summary>
        private bool BodyInHoney(int x, int y)
        {
            for (int r = y - 2; r <= y; r++)
                if (_t.Honey(x, r) || _t.Honey(x + 1, r)) return true;
            return false;
        }

        /// <summary>The head (top body row, either column) is in water/honey: the player can't breathe.
        /// Water under half full in the head row counts (<see cref="TileInfo.ThinLiquid"/>: vanilla drowns in it).</summary>
        private bool HeadWet(int x, int y) =>
            ((_t.F(x, y - 2) | _t.F(x + 1, y - 2)) & TileCache.Liquid) != 0 || _t.Thin(x, y - 2) || _t.Thin(x + 1, y - 2);

        /// <summary>Ground under the body at (x, y). The cells of the body being expanded are clear (it stands there; this
        /// path may have dug them out), so they hold nothing.</summary>
        private bool HasSupport(int x, int y) => Holds(x, y + 1) || Holds(x + 1, y + 1);

        /// <summary>Standable, not in the body being expanded and not mined by this path (<see cref="_recentDigs"/>).</summary>
        private bool Holds(int x, int y) => (Held(x, y) & TileCache.Stand) != 0 && !RecentlyDug(x, y);

        /// <summary>Every body cell is open or a block the current pickaxe can dig (not deadly, not protected).</summary>
        private bool BodyDiggable(int x, int y)
        {
            for (int r = y - 2; r <= y; r++)
                for (int c = x; c <= x + 1; c++)
                {
                    if (Passable(c, r)) continue;
                    ushort f = _t.F(c, r);
                    if ((f & TileCache.Deadly) != 0 || (f & TileCache.Diggable) == 0) return false;
                }
            return true;
        }

        /// <summary><see cref="BodyClear"/>, counting the blocks this move mines first (<see cref="_digs"/>) as clear.</summary>
        private bool BodyClearOrDug(int x, int y)
        {
            for (int r = y - 2; r <= y; r++)
                for (int c = x; c <= x + 1; c++)
                    if (!Passable(c, r) && !_digs.Contains(new TilePoint(c, r))) return false;
            return true;
        }

        private bool BodyClear(int x, int y)
        {
            for (int r = y - 2; r <= y; r++)
                if (!Passable(x, r) || !Passable(x + 1, r)) return false;
            return true;
        }

        private bool BodyHas(int x, int y, ushort flag)
        {
            // Rare kinds (liquid, unknown) can't be in a body if the search never classified one.
            // Every move classifies its target body before asking, so this is exact in practice.
            if ((_t.Seen & flag) == 0) return false;
            int f = 0;
            for (int r = y - 2; r <= y; r++) f |= _t.F(x, r) | _t.F(x + 1, r);
            return (f & flag) != 0;
        }

        /// <summary>1 = must dig (recorded in _digs), 0 = clear, -1 = impassable. <paramref name="chop"/>: a cactus may be
        /// cut here (only for cells beside the standing body: walks and step-ups).</summary>
        private int Classify(int x, int y, bool chop = false)
        {
            if (InSource(x, y)) return 0;
            ushort f = _t.F(x, y);
            if ((f & TileCache.Deadly) != 0)
            {
                if (!chop || (f & TileCache.Choppable) == 0) return -1;
                if (_recentDigs.Count > 0 && RecentlyDug(x, y)) return 0; // cut earlier on this path
                var c = new TilePoint(x, y);
                if (!_digs.Contains(c)) _digs.Add(c);
                return 1;
            }
            if ((f & TileCache.Block) == 0) return 0;
            if (_recentDigs.Count > 0 && RecentlyDug(x, y)) return 0; // mined earlier on this path
            if (!_canDig || (f & TileCache.Diggable) == 0) return -1;
            // Never dig a block above the own head that holds sand/silt/slush: the stack on it falls onto the body and
            // buries it (Suffocation, 20 life/s; a death in play). Beside the body the stack only refills the hole.
            if (y < _sy - 2 && x >= _sx && x <= _sx + 1 && _t.Falling(x, y - 1)) return -1;
            var p = new TilePoint(x, y);
            if (!_digs.Contains(p)) _digs.Add(p);
            return 1;
        }

        // ---- expansion -------------------------------------------------------------------

        private void Expand(int ni)
        {
            ref var n = ref _nodes[ni];
            int x = n.X, y = n.Y, builds = n.Builds;
            bool built = n.Built;
            _sx = x;
            _sy = y;
            CollectRecentDigs(ni);

            if (BodyHas(x, y, TileCache.Liquid))
            {
                // A platform this path placed under a wet body (a pillar out of deep water, see BuildUp) holds it like
                // the bottom does.
                bool supported = HasSupport(x, y) || built;
                if (_swim)
                {
                    Swim(ni, x, y, builds);
                    Jumps(ni, x, y, builds);
                }
                else
                {
                    // Not from a platform placed in the water: the water jump's sideways drift is half speed (Wade's
                    // diagonal rise overstates it), and from mid-pool the next pillar platform or a jump to dry land is
                    // the reliable way on (seen in the fuzz: a water jump planned 8 tiles diagonally off such a platform
                    // fell short and sank into lava).
                    if (!built) Wade(ni, x, y, builds, n.Rise, supported);
                    // Jumping needs the bottom under the feet (vanilla: velocity.Y == 0). Not in honey: a jump there gets
                    // honey's physics (JumpModel.HoneyJumpUp, ~3 tiles), which Wade models; a land jump of 5 rows planned
                    // out of a 5-deep honey pit never made it.
                    if (supported && !BodyInHoney(x, y)) Jumps(ni, x, y, builds);
                }
                // Standing on the bottom of shallow liquid (e.g. one body column in a pool's edge): the feet have real
                // ground, so every land move works as well. Without this a wet start whose only way on is walking off
                // an edge, stepping up, digging or building had no moves at all ("unreachable: searched 2 nodes").
                // (Wet positions are never Built: platforms only go under dry bodies.)
                if (!supported) return;
                Horizontal(ni, x, y, builds, -1);
                Horizontal(ni, x, y, builds, +1);
                StepUp(ni, x, y, builds, -1);
                StepUp(ni, x, y, builds, +1);
                DropThrough(ni, x, y, builds, built && _p.BuildIsPlatform(builds));
                if (!built) DigDown(ni, x, y, builds);
                BuildUp(ni, x, y, builds);
                return;
            }

            if (!built && !HasSupport(x, y))
            {
                // Mid-air (e.g. the start while jumping): the only thing that can happen is falling. A start hanging on a
                // rope (a ride that was interrupted) may also ride on; a body hanging on its hook may hook on.
                if (ni == 0) Climb(ni, x, y, builds, hanging: true);
                if (ni == 0) RopeExtend(ni, x, y, builds);
                if (ni == 0 ? _o.StartHook != null : n.Kind == MoveKind.HookHang) Hooks(ni, x, y, builds, hanging: true);
                if (FallScan(x, y, out int ly, out bool lq) && (lq || FallOk(ly - y)))
                    Add(ni, x, ly, builds, false, FallCost(ly - y), MoveKind.Fall);
                return;
            }

            Horizontal(ni, x, y, builds, -1);
            Horizontal(ni, x, y, builds, +1);
            StepUp(ni, x, y, builds, -1);
            StepUp(ni, x, y, builds, +1);
            Jumps(ni, x, y, builds);
            ChopJumps(ni, x, y, builds);
            DropThrough(ni, x, y, builds, built && _p.BuildIsPlatform(builds)); // a placed block can't be dropped through
            if (!built) DigDown(ni, x, y, builds);
            BuildUp(ni, x, y, builds);
            BuildDown(ni, x, y, builds, built);
            if (!built) RopeDown(ni, x, y, builds);
            Climb(ni, x, y, builds, hanging: false, built);
            if (!built) Hooks(ni, x, y, builds, hanging: false);
        }

        // ---- grappling hook ------------------------------------------------------------------------------------------

        /// <summary>
        /// Cost of a hook move, from its measured time (a walked tile, cost 1, is ~5.3 ticks): stopping centred for the
        /// throw (~15 ticks), per tile the flight and the pull (11.5 and 11 px/tick: ~2.9 ticks a tile), waiting for the
        /// pull to come to rest (~15: the jump off needs exact rest) and the jump off onto the stand (~30). Engine: a
        /// 17-tile hook across a gap took ~110 ticks (cost 24 here). So a hook never undercuts running and jumping the
        /// same way (seen in the engine with a lower base: a hook over four 2-row stairs, slower than running them), and
        /// wins against a platform pillar (<see cref="BuildCost"/> 4 a row; engine: 20-row cliff 5.8 s vs 12.1 s) or
        /// dug steps (9 a column). A hang (no stop, no rest, no jump) is cheaper.
        /// </summary>
        private const float HookBase = 11f, HookHangBase = 5f, HookPerTile = 0.6f, HookOffCost = 3f;
        /// <summary>Hook shots simulated per search at most (each a flight, a pull and maybe a jump: ~10 µs), and per node.</summary>
        private const int MaxHookSims = 2500, MaxHookTries = 8, MaxHookMoves = 4;
        /// <summary>A hook move must bring the body at least this much closer to the goal (estimate): hooks to ledges
        /// that lead nowhere aren't worth simulating.</summary>
        private const float MinHookGain = 4f;
        private int _hookSims;
        private PlayerPhysics _phys => _p.Physics ?? PlayerPhysics.Vanilla;
        private FlagGrid? _flagGrid;
        private readonly List<(float Score, TilePoint Aim)> _hookCands = new();

        /// <summary>The tiles as the search knows them, for <see cref="HookSim"/>: the real tile (its shape matters to
        /// a body sliding on it), but deadly or unknown wherever the search's cache says so (liquid beside a hazard,
        /// unseen cells under liquid).</summary>
        private sealed class FlagGrid(TileCache t) : ITileGrid
        {
            public TileInfo Get(int x, int y)
            {
                ushort f = t.F(x, y);
                if ((f & TileCache.Unknown) != 0) return new TileInfo(TileKind.Unknown);
                if ((f & TileCache.Deadly) != 0) return new TileInfo(TileKind.Hazard);
                return t.Raw(x, y);
            }
        }

        /// <summary>
        /// Grappling-hook moves from the body at (x, y), standing centred or hanging on its hook (the equipped hook's
        /// numbers: <see cref="MovementProfile.Hook"/>; everything is simulated with <see cref="HookSim"/> on the known
        /// tiles, so a planned shot latches the tile it is aimed at, the pull touches nothing it must not and the body
        /// ends where the plan says):
        /// <list type="bullet">
        /// <item>Hook: the lip of a ledge or a platform in reach (a standable tile, open above and on the side facing
        /// the body): pulled beside it, then a jump off the hook onto the stand on top of it. Up a cliff, across a gap
        /// onto the far rim, up to a platform.</item>
        /// <item>HookHang: a wall tile (the first block met sideways at its row, open on the body's side): pulled beside
        /// it and left hanging there, to hook on from (the opposite wall higher up: a shaft is climbed in a zigzag; the
        /// same wall only gives a row or two a shot, measured) or to let go where the fall is safe. Never a hang with
        /// floor under it (that is a stand).</item>
        /// </list>
        /// Only where it gains at least <see cref="MinHookGain"/> on the goal, the best few per node. A hang is planned
        /// only as a way on: the search never ends on one.
        /// </summary>
        private void Hooks(int ni, int x, int y, int builds, bool hanging)
        {
            if (_p.Hook is not { Single: true } hook || !_o.AllowHook || _hookSims >= MaxHookSims) return;
            float sx, sy;
            if (!hanging) (sx, sy) = HookSim.StandPx(new TilePoint(x, y));
            else if (ni == 0) (sx, sy) = (_o.StartLeftPx, _o.StartTopPx);
            else
            {
                var at = new TilePoint(_nodes[ni].WX, _nodes[ni].WY);
                int hs = HookSim.HangSide(new TilePoint(x, y), at);
                if (hs == 0) return;
                (sx, sy) = HookSim.HangPx(at, hs);
            }
            float cx = sx + PlayerPhysics.HitboxWidthPx / 2f, cy = sy + PlayerPhysics.HitboxHeightPx / 2f;
            float reach = hook.PlanReachTiles, here = H(x, y);
            // (From a hang every row counts: along the wall it hangs on, a shot gains a row or two.)
            // A walk that starts hanging (a hook move that ended somewhere else than planned) takes any way off the hook:
            // also to a stand below or farther from the goal.
            bool stranded = hanging && ni == 0;
            float minGain = stranded ? float.NegativeInfinity : hanging ? 1f : MinHookGain;
            int below = stranded ? (int)reach : 3;
            int r = (int)reach, cxT = (int)MathF.Floor(cx / 16f), cyT = (int)MathF.Floor(cy / 16f);
            _hookCands.Clear();

            bool InReach(int tx, int ty)
            {
                float dx = tx + 0.5f - cx / 16f, dy = ty + 0.5f - cy / 16f;
                return dx * dx + dy * dy <= reach * reach;
            }

            // Tiles to throw at. Lips: a standable tile with open cells above it and beside it on the body's side (a
            // platform's every tile).
            for (int ty = cyT - r; ty <= cyT + below; ty++)
                for (int tx = cxT - r; tx <= cxT + r; tx++)
                {
                    if (!InReach(tx, ty) || !IsLip(tx, ty, cx, out int side)) continue;
                    float gain = here - H(side < 0 ? tx - 1 : tx, ty - 1);
                    if (gain >= minGain) _hookCands.Add((-gain, new TilePoint(tx, ty)));
                }
            // Walls: per row, the first block met to either side of the body's column.
            for (int ty = cyT - r; ty <= (stranded ? cyT + below : cyT - 1); ty++)
                for (int side = -1; side <= 1; side += 2)
                {
                    // side: where the body would hang relative to the tile (the wall is on the body's other side).
                    int tx = cxT;
                    bool found = false;
                    for (int k = 0; k <= r; k++, tx -= side)
                    {
                        ushort f = _t.F(tx, ty);
                        if ((f & (TileCache.Unknown | TileCache.Deadly | TileCache.Liquid | TileCache.Plat)) != 0) break;
                        if ((f & TileCache.Block) == 0) continue;
                        found = true;
                        break;
                    }
                    if (!found || !InReach(tx, ty)) continue;
                    var node = HookSim.HangTile(new TilePoint(tx, ty), side);
                    float gain = here - H(node.X, node.Y);
                    if (gain >= minGain) _hookCands.Add((-gain + 0.5f, new TilePoint(tx, ty)));
                }
            if (_hookCands.Count == 0) return;
            _hookCands.Sort(static (a, b) => a.Score.CompareTo(b.Score));

            var g = _flagGrid ??= new FlagGrid(_t);
            int shots = 0, pulls = 0;
            _hookSeen.Clear();
            _hookMoves.Clear();
            foreach (var c in _hookCands)
            {
                if (shots >= MaxHookShots || pulls >= MaxHookTries || _hookSims >= MaxHookSims) break;
                shots++;
                // What the throw really latches (the first tile its flight touches): often not the tile aimed at, and
                // the same tile for many aims.
                if (HookSim.Shoot(g, cx, cy, c.Aim, hook, out int flight, hanging ? _phys : null) is not { } latch) continue;
                if (_hookSeen.Contains(latch)) continue;
                _hookSeen.Add(latch);
                if (_o.AvoidLatches is { } bad && bad.Contains(latch)) continue;
                pulls++;
                _hookSims++;
                // Thrown from a hang the old latch lets go at once: the body falls while the new hook flies.
                float px = sx, py = sy;
                if (hanging)
                {
                    if (HookSim.Drop(g, sx, sy, flight + 1, _phys) is not { } fell) continue;
                    (px, py) = fell;
                }
                if (HookSim.Pull(g, px, py, latch, hook) is not { } rest) continue;
                // From a planned hang (not the body's real one): the body will rest up to a pixel off it, and a shot that
                // only holds from the exact spot is refused there ("the throw from this hang wouldn't hold", seen in
                // game hanging at (4001,2147): the walk failed four such throws in a row). Keep only shots that still
                // reach the same tile from there, with the aim the ride corrects to.
                if (hanging && ni != 0)
                {
                    _hookSims += 4;
                    if (!HookSim.HoldsFromSlackHang(g, sx, sy, c.Aim, latch, hook, _phys)) continue;
                }
                float ddx = latch.X * 16 + 8 - cx, ddy = latch.Y * 16 + 8 - cy, dist = MathF.Sqrt(ddx * ddx + ddy * ddy) / 16f;
                bool added = false;
                if (IsLip(latch.X, latch.Y, cx, out int ls))
                {
                    // Onto the stand on top of the tile: the side the body hangs on first.
                    for (int k = 0; k < 2 && !added; k++)
                    {
                        int tx = (ls < 0) == (k == 0) ? latch.X - 1 : latch.X, ty = latch.Y - 1;
                        if (!BodyClear(tx, ty) || BodyHas(tx, ty, TileCache.Liquid) || !StandsOn(tx, ty)) continue;
                        if ((tx == x && ty == y) || here - H(tx, ty) < minGain) continue;
                        if (HookSim.JumpOff(g, rest.X, rest.Y, new TilePoint(tx, ty), _phys) == null) continue;
                        _hookMoves.Add((here - H(tx, ty), new TilePoint(tx, ty), latch, c.Aim, HookBase + HookPerTile * dist + HookOffCost, MoveKind.Hook));
                        added = true;
                    }
                }
                if (!added && (_t.F(latch.X, latch.Y) & TileCache.Plat) == 0)
                {
                    // Left hanging beside the wall tile, exactly as HangPx says (a body stopped short hangs somewhere
                    // the next shot can't be planned from) and with nothing under it (else it is a stand).
                    int side = rest.X + PlayerPhysics.HitboxWidthPx / 2f < latch.X * 16 + 8 ? -1 : 1;
                    var (hx, hy) = HookSim.HangPx(latch, side);
                    var node = HookSim.HangTile(latch, side);
                    if (MathF.Abs(rest.X - hx) > 1.5f || MathF.Abs(rest.Y - hy) > 1.5f || HasSupport(node.X, node.Y)) continue;
                    if (here - H(node.X, node.Y) < minGain) continue;
                    _hookMoves.Add((here - H(node.X, node.Y), node, latch, c.Aim, HookHangBase + HookPerTile * dist, MoveKind.HookHang));
                }
            }
            // The best few by what they really gain (the stands first: a hang is only a way on).
            _hookMoves.Sort(static (a, b) => (b.Gain + (b.Kind == MoveKind.Hook ? 2f : 0f)).CompareTo(a.Gain + (a.Kind == MoveKind.Hook ? 2f : 0f)));
            int moves = 0, hangs = 0;
            foreach (var mv in _hookMoves)
            {
                if (moves >= MaxHookMoves) break;
                if (mv.Kind == MoveKind.HookHang && ++hangs > 2) continue;
                Add(ni, mv.Pos.X, mv.Pos.Y, builds, false, mv.Cost, mv.Kind, wx: mv.Latch.X, wy: mv.Latch.Y, hasWork: true, ax: mv.Aim.X, ay: mv.Aim.Y);
                moves++;
            }
        }

        private readonly List<(float Gain, TilePoint Pos, TilePoint Latch, TilePoint Aim, float Cost, MoveKind Kind)> _hookMoves = new();
        private const int MaxHookShots = 40;
        private readonly List<TilePoint> _hookSeen = new();

        /// <summary>A tile whose top a body pulled beside it can jump onto: standable (not a slope or half block), open
        /// above, and open beside it on the body's side (<paramref name="side"/>: -1 the body is to its left; a
        /// platform is passed through, so any side does).</summary>
        private bool IsLip(int tx, int ty, float cx, out int side)
        {
            side = tx * 16 + 8 > cx ? -1 : 1;
            ushort f = _t.F(tx, ty);
            if ((f & TileCache.Stand) == 0 || (f & (TileCache.Deadly | TileCache.Unknown | TileCache.Liquid | TileCache.LowTop)) != 0) return false;
            return Open(tx, ty - 1) && ((f & TileCache.Plat) != 0 || Open(tx + side, ty));
        }

        /// <summary>Plain open cell: no block, platform, liquid, hazard or unknown.</summary>
        private bool Open(int x, int y) =>
            (_t.F(x, y) & (TileCache.Block | TileCache.Plat | TileCache.Deadly | TileCache.Liquid | TileCache.Unknown)) == 0;

        /// <summary>Tiles (not this path's builds) hold the body at (x, y).</summary>
        private bool StandsOn(int x, int y) => ((_t.F(x, y + 1) | _t.F(x + 1, y + 1)) & TileCache.Stand) != 0;

        /// <summary>Base cost of a rope descent (rigging, grabbing) and per row: a 60-row drop costs ~12, a BuildDown
        /// staircase over the same drop ~150.</summary>
        private const float RopeBase = 6f, RopePerRow = 0.1f;

        /// <summary>
        /// Off a floor edge into a drop that isn't a safe fall, onto known dry ground: a rope in the drop body's inner
        /// column (beside the edge tile that holds it), rows y-2..landing, all known plain air (see the class doc).
        /// </summary>
        private void RopeDown(int ni, int x, int y, int builds)
        {
            if (_p.RopeCount <= 0 || !_o.AllowBuild) return;
            for (int dx = -1; dx <= 1; dx += 2)
            {
                int tx = x + dx, col = dx > 0 ? tx : tx + 1, anchor = dx > 0 ? x : x + 1;
                if (!BodyClear(tx, y) || HasSupport(tx, y) || BodyHas(tx, y, TileCache.Liquid)) continue;
                ushort af = _t.F(anchor, y + 1);
                if ((af & TileCache.Stand) == 0 || (af & TileCache.Surface) != 0) continue;
                if (!FallScan(tx, y, out int ly, out bool lq) || lq) continue;
                int d = ly - y;
                if (FallOk(d)) continue; // the plain fall covers it
                // A rope already hanging in one of the drop's two columns is this drop's rope: hang on to it (above its
                // top, below its end), never a new one beside it. The far column only when its rope starts near enough
                // to be rigged up from (each new tile held by the one below).
                int far = dx > 0 ? tx + 1 : tx;
                if (!RopeIn(col, y - 2, ly) && RopeTopIn(far, y - 2, ly) is int ft && ft <= y + RigFarRows) col = far;
                // A rope one column further across the same hole (a 3-wide hole's far column) is the drop's rope too: no
                // new one here (a Climb rides it).
                int beyond = dx > 0 ? tx + 2 : tx - 1;
                if (!RopeIn(col, y - 2, ly) && (_t.F(beyond, y + 1) & TileCache.Block) == 0 && RopeIn(beyond, y - 2, ly)) continue;
                int need = 0;
                for (int r = y - 2; r <= ly; r++)
                    if (!_t.Rope(col, r)) need++;
                if (need > _p.RopeCount) continue; // not enough rope
                bool ok = true;
                for (int r = y - 2; r <= ly && ok; r++)
                {
                    if (((_t.F(tx, r) | _t.F(tx + 1, r)) & (TileCache.Block | TileCache.Deadly | TileCache.Liquid | TileCache.Unknown)) != 0
                        && !InSource(tx, r) && !InSource(tx + 1, r)) ok = false;
                    ushort f = _t.F(col, r);
                    bool free = (f & (TileCache.Block | TileCache.Deadly | TileCache.Liquid | TileCache.Unknown | TileCache.Plat)) == 0
                                && ((f & TileCache.Occupied) == 0 || _t.Rope(col, r) || TorchCell(col, r));
                    if (!free) ok = false;
                }
                if (!ok) continue;
                Add(ni, tx, ly, builds, false, RopeBase + RopePerRow * d, MoveKind.RopeDown, wx: col, wy: ly, hasWork: true);
            }
        }

        /// <summary>
        /// The start hangs on a rope that ends over a drop (a ride that stopped there; seen in play: a rope ending 25+ rows
        /// over the floor was a dead end): with rope in the inventory, hang it on below the rope's end down to the known
        /// dry floor under the hanging body and slide down (a RopeDown step the follower starts from the hang). Every
        /// cell on the way known plain air; one rope per row from the rope's end to the landing's feet row.
        /// </summary>
        private void RopeExtend(int ni, int x, int y, int builds)
        {
            if (_p.RopeCount <= 0 || !_o.AllowBuild) return;
            for (int col = x; col <= x + 1; col++)
            {
                int probe = int.MinValue;
                for (int r = y - 3; r <= y - 2 && probe == int.MinValue; r++)
                    if (RopeCell(col, r)) probe = r;
                if (probe == int.MinValue) continue;
                int rb = probe;
                while (rb - probe < MaxClimbRun && RopeCell(col, rb + 1)) rb++;
                int ly = int.MinValue;
                for (int f = y + 1; f - y <= MaxClimbRun; f++)
                {
                    if (!RideCell(x, f)) break;
                    if (HasSupport(x, f)) { ly = f; break; }
                }
                if (ly == int.MinValue || ly <= rb) continue; // no known floor / the rope reaches it (Climb rides it)
                // Rows that already hold rope (an old rope below a gap: the rope-gap stall seen in play at row 1699, a
                // 3-row gap in a shaft's rope ended every ride there) need none: only the missing ones are hung.
                int need = 0;
                bool free = true;
                for (int r = rb + 1; r <= ly && free; r++)
                {
                    if (RopeCell(col, r)) continue;
                    free = (_t.F(col, r) & (TileCache.Plat | TileCache.Occupied)) == 0 || TorchCell(col, r);
                    need++;
                }
                if (!free || need > _p.RopeCount) continue;
                Add(ni, x, ly, builds, false, RopeBase + RopePerRow * (ly - y), MoveKind.RopeDown, wx: col, wy: ly, hasWork: true);
                return;
            }
        }

        /// <summary>A torch in a rope's way: the descent mines it (one swing) and hangs the rope on (<see cref="RopeClimb"/>).
        /// shortcut: only RopeDown / RopeExtend look past torches, not a Climb's gap fill; extend that if one stalls there.</summary>
        private bool TorchCell(int x, int y) => _t.Raw(x, y) is { Torch: true, Protected: false };

        /// <summary>Rows under the stand a rope in the drop's far column may start at and still be rigged up from.</summary>
        private const int RigFarRows = 4;

        private bool RopeIn(int col, int from, int to) => RopeTopIn(col, from, to) != null;

        private int? RopeTopIn(int col, int from, int to)
        {
            for (int r = from; r <= to; r++)
                if (_t.Rope(col, r)) return r;
            return null;
        }

        /// <summary>Cost of a Climb step: grabbing and getting off, per row ridden up / down (vanilla: ~4-7 px/tick up,
        /// 10 px/tick down, against ~3 px/tick walking at cost 1 a tile) and per column of a side exit.</summary>
        private const float ClimbBase = 4f, ClimbUpPerRow = 0.3f, ClimbDownPerRow = 0.15f, ClimbSidePerColumn = 0.5f;
        /// <summary>Rows a walk-off entry may fall before the grab row meets the rope's top.</summary>
        private const int ClimbGrabFall = 4;
        /// <summary>Rows a side exit may lie above the hanging feet (a jump off the rope rises ~5.8).</summary>
        private const int ClimbJumpUp = 4;
        private const int MaxClimbRun = 4096;

        /// <summary>A body at (x, y) may hang / move there on a rope: no block, hazard, liquid or unseen cell in it.</summary>
        private bool RideCell(int x, int y)
        {
            for (int r = y - 2; r <= y; r++)
                for (int c = x; c <= x + 1; c++)
                {
                    if (InSource(c, r)) continue;
                    if ((_t.F(c, r) & (TileCache.Block | TileCache.Deadly | TileCache.Liquid | TileCache.Unknown)) != 0) return false;
                }
            return true;
        }

        /// <summary><see cref="RideCell"/> without the start body's exemption: the cells of a hang column next to the one
        /// the start was read as (which may be the wall beside the rope).</summary>
        private bool HangCell(int x, int y)
        {
            for (int r = y - 2; r <= y; r++)
                for (int c = x; c <= x + 1; c++)
                    if ((_t.F(c, r) & (TileCache.Block | TileCache.Deadly | TileCache.Liquid | TileCache.Unknown)) != 0) return false;
            return true;
        }

        /// <summary>Read through, never classified: probing for rope around every stand must not add to the cells the
        /// search "saw" (TileCache.Seen decides SawUnknown and with it the DigUnknown retry).</summary>
        private bool RopeCell(int x, int y) => _t.Rope(x, y);

        /// <summary>
        /// Ride a rope that already hangs here (a main shaft's, an earlier descent's): grab it from this stand (walking
        /// up to two tiles over, or off an edge onto a rope that starts up to <see cref="ClimbGrabFall"/> rows lower),
        /// go up or down it and get off at any stand along it: under the hanging body (a platform stop, the floor), up
        /// to <see cref="RopeRide.MaxSide"/> columns beside it at the hanging height (a jump off the rope), or off the
        /// rope's bottom within a safe fall. One edge per exit, however long the rope: a straight rope column is a single
        /// step for the search. Fair: only known rope and known open cells (see <see cref="RopeRide"/> for the physics).
        /// </summary>
        private void Climb(int ni, int x, int y, int builds, bool hanging, bool built = false)
        {
            for (int col = x - 1; col <= x + 2; col++)
            {
                // Hanging, the rope ridden is the one the body hangs on (in its own columns): Left / Right only lean on
                // it, so a rope two columns over can't be reached (engine 89-tangle-up-top: hanging on a broken rope,
                // the plan rode the one two columns over, "couldn't grab the rope" five times).
                if (hanging && (col < x || col > x + 1)) continue;
                int probe = int.MinValue, last = hanging ? y - 2 : y - 3 + ClimbGrabFall;
                for (int r = y - 3; r <= last; r++)
                    if (RopeCell(col, r)) { probe = r; break; }
                if (probe == int.MinValue) continue;
                int rt = probe, rb = probe;
                while (rb - rt < MaxClimbRun && RopeCell(col, rt - 1)) rt--;
                while (rb - rt < MaxClimbRun && RopeCell(col, rb + 1)) rb++;
                // Down an old, broken rope: short gaps are slid across (RopeRide keeps Down held, it catches again).
                int c0 = col;
                // With rope carried, longer gaps of plain air are filled on the way (RopeRide.RopeItems).
                Func<int, bool>? fill = _p.RopeCount > 0 && _o.AllowBuild
                    ? r => (_t.F(c0, r) & (TileCache.Block | TileCache.Deadly | TileCache.Liquid | TileCache.Unknown | TileCache.Plat | TileCache.Occupied)) == 0
                    : null;
                rb = RopeRide.BottomAcrossGaps(r => RopeCell(c0, r), rb, MaxClimbRun, fill, _p.RopeCount);
                // ... and up: a gap above the top is filled from below (RopeRide), never a hanging start (its top is the
                // one it hangs under).
                if (fill != null && !hanging) rt = RopeRide.TopAcrossGaps(r => RopeCell(c0, r), rt, fill, _p.RopeCount);
                for (int h = col - 1; h <= col; h++)
                {
                    // Hanging: the body's column is read from a hitbox that may sit between two columns (centred on the
                    // rope its left edge is at col - 0.125: it rounds to col or col - 1 by the column's parity), so both
                    // hang columns are tried; one inside a wall is dropped in ClimbFrom.
                    if (hanging ? Math.Abs(h - x) > 1 : Math.Abs(h - x) > 2) continue;
                    // The follower reads the rope's column back from the hanging body (RopeRide.RopeColumn): rope in the
                    // column right of the body means the body leans left onto it, so a body leaning right needs none there.
                    if (h == col && (RopeCell(col + 1, probe) || RopeCell(col + 1, probe - 1) || RopeCell(col + 1, probe + 1))) continue;
                    ClimbFrom(ni, x, y, builds, col, h, rt, rb, built, hanging);
                }
            }
        }

        private void ClimbFrom(int ni, int x, int y, int builds, int col, int h, int rt, int rb, bool built, bool hanging = false)
        {
            // Walk over to the hanging spot at this height (a hanging start is there already: its own cells must be open).
            int sd = Math.Sign(h - x);
            if (hanging && !HangCell(h, y)) return;
            for (int xx = x; !hanging && xx != h; xx += sd)
                if (!RideCell(xx + sd, y)) return;
            // The grab: at once (the rope is at the grab row), or after falling until the grab row meets the rope's top.
            int enter = Math.Max(y, rt + 3);
            for (int f = y + 1; f <= enter; f++)
                if (!RideCell(h, f) || HasSupport(h, f - 1) && f - 1 > y) return;
            if (enter > y && HasSupport(h, y)) return; // standing there: nothing to fall from
            // On a platform this path placed (the grid doesn't show it): the same, a rope out of the grab row's reach.
            // Seen in the engine: platforms built across a shaft's mouth, then "couldn't grab the rope" standing on them.
            if (enter > y && built) return;
            // A grab that needs a fall (the rope's top is below the grab row) can be missed (the centre must be over the
            // rope's column while falling): only where a miss still lands within a safe fall. Instance 0: a walk off a
            // shaft's rim onto such a rope missed it and fell to death at full life.
            // (Not for a start that already hangs on the rope: nothing to miss. Seen in the engine and in play: a body
            // caught on a rope over a fatal drop, leaning a little off the hang spot, had no Climb at all and move_to
            // sat there "stuck: no progress" - the hang read as a dead end.)
            if (!hanging && !HasSupport(h, y) && !SafeLanding(h, y))
            {
                // No floor under the hanging body and a miss is fatal: its centre must be over the rope's column before
                // the body leaves the edge (vanilla grabs only there; a little steering in the air allowed).
                int y1 = y + 1;
                if (!RopeRide.CentreReachesRopeBeforeEdge(c => Holds(c, y1), x + 0.15f, RopeRide.HangLeft(col, h), col)) return;
            }
            int top = rt + 2, bot = rb + 3;
            int lo = enter, hi = enter;
            while (lo - 1 >= top && enter - lo < MaxClimbRun && RideCell(h, lo - 1)) lo--;
            while (hi + 1 <= bot && hi - enter < MaxClimbRun && RideCell(h, hi + 1)) hi++;
            float Ride(int he) => ClimbBase + (he < enter ? (enter - he) * ClimbUpPerRow : (he - enter) * ClimbDownPerRow);

            for (int f = lo; f <= hi; f++)
            {
                // Under the hanging body: a platform stop or the floor (a solid floor ends the slide).
                if ((h != x || f != y) && HasSupport(h, f))
                    Add(ni, h, f, builds, false, Ride(f), MoveKind.Climb, wx: h, wy: f, hasWork: true);
            }
            // Over the rope's top: a platform up to ClimbJumpUp rows over the hang at the top (an old platform in the rope's
            // column ends the rope under it), reached with the jump off the rope through it from below. Seen in the
            // fixture: under such a platform the walk built 16 platforms up beside the rope instead.
            if (lo == top && lo > rt)
                for (int f = lo - 1; f >= lo - ClimbJumpUp; f--)
                {
                    if (!RideCell(h, f)) break;
                    if (!HasSupport(h, f)) continue;
                    // Only through platforms: a block over the hang can't be jumped through.
                    if (((_t.F(h, f + 1) | _t.F(h + 1, f + 1)) & TileCache.Block) != 0) break;
                    if (h != x || f != y) Add(ni, h, f, builds, false, Ride(lo) + 1f, MoveKind.Climb, wx: h, wy: lo, hasWork: true);
                    break;
                }
            // Beside: a stand level with the hanging feet, or up to ClimbJumpUp rows higher (a jump off the rope).
            int jumpFrom = Math.Max(lo, Math.Min(rt + 3, hi));
            for (int f = Math.Max(lo - ClimbJumpUp, top - ClimbJumpUp); f <= hi; f++)
            {
                int he = Math.Clamp(f, jumpFrom, hi);
                if (he - f > ClimbJumpUp || he < lo) continue;
                bool rise = true;
                for (int r = f; r < he && rise; r++) rise = RideCell(h, r);
                if (!rise) continue;
                for (int sgn = -1; sgn <= 1; sgn += 2)
                    for (int d = 1; d <= RopeRide.MaxSide; d++)
                    {
                        int tx = h + sgn * d;
                        if (!RideCell(tx, f)) break; // the way across is blocked from here on
                        if (tx == x && f == y) continue;
                        if (!HasSupport(tx, f))
                        {
                            // The hang rests on a floor here (the rope ends over the ground beside a hole): the way off is
                            // a hop and a walk, and a hole between it and a farther stand is fallen into (seen in the
                            // fixture: a side exit 3 columns over across the next shaft's mouth; the body fell in and hung
                            // on that shaft's rope). Hanging in the shaft itself, the jump off clears it as before.
                            if (HasSupport(h, f)) break;
                            continue;
                        }
                        Add(ni, tx, f, builds, false, Ride(he) + d * ClimbSidePerColumn, MoveKind.Climb, wx: h, wy: he, hasWork: true);
                    }
            }
            // Off the rope's bottom: the fall counts from there.
            if (hi == bot && !HasSupport(h, bot) && FallScan(h, bot, out int ly, out bool lq) && !lq && ly > bot && FallOk(ly - bot))
                Add(ni, h, ly, builds, false, Ride(bot) + FallCost(ly - bot), MoveKind.Climb, wx: h, wy: ly, hasWork: true);
        }

        private void Horizontal(int ni, int x, int y, int builds, int dx)
        {
            int tx = x + dx;
            int col = dx > 0 ? x + 2 : x - 1;
            _digs.Clear();
            int doorRow = int.MinValue;
            for (int r = y - 2; r <= y; r++)
            {
                if (_o.OpenDoors && !InSource(col, r) && (_t.F(col, r) & TileCache.Door) != 0)
                {
                    doorRow = r;
                    continue;
                }
                if (Classify(col, r, chop: true) < 0) return;
            }
            int chops = OrderChops();

            if (doorRow != int.MinValue)
            {
                // Open the door, then walk into its column. Kept simple: no digging, falling or swimming with it.
                if (_digs.Count > 0 || BodyHas(tx, y, TileCache.Liquid) || !HasSupport(tx, y)) return;
                Add(ni, tx, y, builds, false, WalkCost + DoorCost, MoveKind.Walk, wx: col, wy: doorRow, door: true);
                return;
            }

            if (BodyHas(tx, y, TileCache.Liquid))
            {
                if (_digs.Count == 0) Add(ni, tx, y, builds, false, SwimCost, MoveKind.Swim);
                return;
            }
            if (HasSupport(tx, y))
            {
                // Feet sunk on a half block / a slope's low side are below the top of a platform beside them, and
                // vanilla never lifts the body onto a platform from below (seen in game: "stuck at Walk", repeatedly,
                // walking off a slope's low side onto a pillar's platform). A jump does it.
                if (!PlatformOnlySupport(tx, y) || !SunkBelowStep(x, y, dx))
                    Add(ni, tx, y, builds, false, WalkCost + DigCost(chops), MoveKind.Walk, withDigs: true);
                return;
            }
            if (_digs.Count > 0) return;

            // A platform this path just placed under the target body holds it: that is no fall (bridging still works).
            if (!PlannedUnder(ni, tx, y) && FallScan(tx, y, out int ly, out bool lq) && (lq || FallOk(ly - y)))
            {
                // One row down along a slope or off / onto a half block: vanilla keeps the feet on the surface
                // (Collision.StepDown), so it's a walk the follower can flow through at full speed.
                if (!lq && ly == y + 1 && (LowTopUnder(x, y) || LowTopUnder(tx, ly)))
                    Add(ni, tx, ly, builds, false, WalkCost, MoveKind.Walk);
                else Add(ni, tx, ly, builds, false, FallCost(ly - y), MoveKind.Fall);
            }

            // Bridge: place a platform under the target's inner column, next to our support.
            if (_canBuild && builds < _buildCap)
            {
                int wx = dx > 0 ? x + 1 : x, wy = y + 1;
                if (PlainAirOrLiquid(wx, wy) && AnchoredFrom(ni, wx, wy) && !SunkBelowBridge(dx > 0 ? x : x + 1, wy, dx))
                    Add(ni, tx, y, builds + 1, true, BuildCost, MoveKind.BuildPlatform, wx: wx, wy: wy, hasWork: true);
            }
        }

        private void StepUp(int ni, int x, int y, int builds, int dx)
        {
            int tx = x + dx, ty = y - 1;
            _digs.Clear();
            // Head room above the current body, then the target body.
            if (Classify(x, y - 3) < 0 || Classify(x + 1, y - 3) < 0) return;
            // Only the column beside the body may hold a cactus to cut (the other target column is the body's own).
            int side = dx > 0 ? x + 2 : x - 1;
            for (int r = ty - 2; r <= ty; r++)
                if (Classify(tx, r, chop: tx == side) < 0 || Classify(tx + 1, r, chop: tx + 1 == side) < 0) return;
            int chops = OrderChops();
            // A wet target only when the step digs into a bank (TileCache.BankStep: out of a pool onto rock with the
            // feet still in its surface row); other wet steps are Wade's.
            if (BodyHas(tx, ty, TileCache.Liquid) && (_digs.Count == 0 || HeadWet(tx, ty)) || !HasSupport(tx, ty)) return;
            // Vanilla auto-steps onto solid blocks; onto a platform only while Up is held (the follower does) and
            // never when another platform sits right above it.
            if (!StepSupport(tx, y) && !StepSupport(tx + 1, y)) return;
            // A rise made of a floor slope climbing our way or a half block is a plain walk in vanilla (the slope
            // lifts the hitbox as it moves; a half block is a half-tile step).
            if (_digs.Count == 0 && SmoothRise(tx, y, dx))
            {
                Add(ni, tx, ty, builds, false, WalkCost, MoveKind.Walk);
                return;
            }
            // Feet sunk into a half block / a slope falling toward the step: the step is up to 1.5 tiles high, more
            // than vanilla's auto step-up lifts (16 px); a jump covers it (seen on the fuzz's desert fixture: the
            // player stood still against the step until Stuck, five times over).
            if (SunkBelowStep(x, y, dx)) return;
            Add(ni, tx, ty, builds, false, StepUpCost + DigCost(chops), MoveKind.StepUp, withDigs: true);
        }

        /// <summary>Cost of the work in <see cref="_digs"/>, <paramref name="chops"/> of them cactus tiles (one cut,
        /// <see cref="CactusChopCost"/>), the rest mined (<see cref="DigPerTile"/> each).</summary>
        private float DigCost(int chops) => _digPerTile * (_digs.Count - chops) + (chops > 0 ? CactusChopCost : 0f);

        /// <summary>The cactus tiles among <see cref="_digs"/>: counted, and put bottom first in the slots they hold
        /// (cutting a cactus segment brings down every segment above it). Returns how many there are.</summary>
        private int OrderChops()
        {
            int n = 0;
            for (int i = 0; i < _digs.Count; i++)
                if ((_t.F(_digs[i].X, _digs[i].Y) & TileCache.Choppable) != 0) n++;
            if (n < 2) return n;
            Span<int> slots = stackalloc int[n];
            Span<TilePoint> cut = stackalloc TilePoint[n];
            int k = 0;
            for (int i = 0; i < _digs.Count; i++)
                if ((_t.F(_digs[i].X, _digs[i].Y) & TileCache.Choppable) != 0) { slots[k] = i; cut[k++] = _digs[i]; }
            // Bottom first (insertion sort: a column has at most a handful).
            for (int i = 1; i < n; i++)
                for (int j = i; j > 0 && cut[j].Y > cut[j - 1].Y; j--) (cut[j], cut[j - 1]) = (cut[j - 1], cut[j]);
            for (int i = 0; i < n; i++) _digs[slots[i]] = cut[i];
            return n;
        }

        /// <summary>The body at (x, y) rests only on half blocks / floor slopes that keep its feet below the row top on
        /// the side facing direction dx (a slope climbing toward dx lifts the feet to the top at its high side).</summary>
        private bool SunkBelowStep(int x, int y, int dx)
        {
            bool low = false;
            for (int c = x; c <= x + 1; c++)
            {
                ushort f = _t.F(c, y + 1);
                if ((f & TileCache.Stand) == 0) continue;
                if ((f & TileCache.LowTop) == 0) return false;
                if ((f & (dx > 0 ? TileCache.RisesRight : TileCache.RisesLeft)) != 0) return false;
                low = true;
            }
            return low;
        }

        /// <summary>
        /// Jump targets within MaxJumpUp vertically and MaxJumpGap horizontally (and, across a gap
        /// of at least 2, down to MaxJumpUp lower). Clearance is the conservative box path: straight
        /// up from the source to one above the higher feet row, across, then straight down.
        /// </summary>
        private void Jumps(int ni, int x, int y, int builds)
        {
            int maxUp = Math.Clamp(_p.MaxJumpUp, 0, MaxJumpUpModelled);
            int maxGap = Math.Clamp(_p.MaxJumpGap, 0, MaxJumpGapModelled);
            int levels = maxUp + 1;

            // Cheap early out (the common case underground): no head room at all.
            if (!Passable(x, y - 3) || !Passable(x + 1, y - 3)) return;
            // Taking off from a puddle (liquid in the feet row only): the hitbox leaves the water at once, which cuts
            // the stronger water jump short (vanilla: jump = jumpHeight / 5), after moving at half speed while wet: the
            // dry reach table overestimates it. Seen in the fuzz: a jump out of a 1-deep puddle fell short back into
            // it, sliding on into the cactus beside it. (From deeper water the long water jump carries the body out.)
            bool puddle = ((_t.F(x, y) | _t.F(x + 1, y)) & TileCache.Liquid) != 0
                          && ((_t.F(x, y - 1) | _t.F(x + 1, y - 1)) & TileCache.Liquid) == 0;
            int wetPenalty = puddle ? WetJumpPenalty : 0;

            // Column bitmasks over rows top..top+63 (bit i = row top+i), for every column a jump
            // from here can touch. Rows needed: y-maxUp-3 (apex head) .. y+maxUp+1 (lowest support).
            int top = y - maxUp - 3;
            int c0 = x - maxGap - 1, nCols = 2 * maxGap + 4;
            Span<ulong> pass = stackalloc ulong[nCols], stand = stackalloc ulong[nCols],
                desc = stackalloc ulong[nCols], liq = stackalloc ulong[nCols];
            Span<ulong> plat = stackalloc ulong[nCols];
            for (int i = 0; i < nCols; i++)
            {
                _t.Column(c0 + i, top, out pass[i], out stand[i], out desc[i], out liq[i]);
                plat[i] = stand[i] & pass[i]; // standable but passable = platform
            }
            ulong src = Bits(y - 2, y, top); // the source body is clear (this path may have dug it)
            for (int i = x - c0; i <= x + 1 - c0; i++)
            {
                pass[i] |= src;
                desc[i] |= src;
                stand[i] &= ~src; // dug out: nothing to land on (seen in the fuzz: a jump planned onto the tile just dug)
                plat[i] &= ~src;
            }
            foreach (var d in _recentDigs)
            {
                int i = d.X - c0, bit = d.Y - top;
                if (i < 0 || i >= nCols || bit < 0 || bit >= 64) continue;
                pass[i] |= 1UL << bit;
                desc[i] |= 1UL << bit;
                stand[i] &= ~(1UL << bit);
            }

            // rise = how many tiles the body can move straight up.
            int rise = 0;
            ulong srcCols = pass[x - c0] & pass[x + 1 - c0];
            while (rise < levels && ((srcCols >> (y - 3 - rise - top)) & 1) != 0) rise++;
            if (rise == 0) return;

            Span<int> across = stackalloc int[levels + 1];
            ulong bodyAtY = Bits(y - 2, y, top), supportRow = 1UL << (y + 1 - top);
            for (int dir = -1; dir <= 1; dir += 2)
            {
                // across[a] = how far the body can move horizontally with feet at row y-a (a = 0: the source row).
                for (int a = 0; a <= rise; a++)
                {
                    ulong body = Bits(y - a - 2, y - a, top);
                    int k = 0;
                    while (k < maxGap)
                    {
                        int col = dir > 0 ? x + 2 + k : x - 1 - k;
                        if ((pass[col - c0] & body) != body) break;
                        k++;
                    }
                    across[a] = k;
                }

                // Same-level jumps that plain walking also reaches are never better; skip them. (Also over hot floor:
                // measured in the engine, hopping along a hellstone hump burnt as much as walking it, ~5 life a tile,
                // since every landing stands on it and Burning lingers.)
                int walkReach = 0;
                while (walkReach < maxGap)
                {
                    int k = walkReach + 1, col = dir > 0 ? x + 1 + k : x - k, tx = x + dir * k;
                    if ((pass[col - c0] & bodyAtY) != bodyAtY) break;
                    if (((stand[tx - c0] | stand[tx + 1 - c0]) & supportRow) == 0) break;
                    walkReach = k;
                }

                // Platforms over the span the jump crosses (OR of the columns from the source body to the target body).
                ulong platSpan = plat[x - c0] | plat[x + 1 - c0];
                bool overFatal = false; // a body position between source and target has no safe landing below it
                int maxAcross = 0;
                for (int a = 0; a <= rise; a++) maxAcross = Math.Max(maxAcross, across[a]);
                for (int k = dir > 0 ? 0 : 1; k <= maxGap; k++)
                {
                    int tx = x + dir * k, i0 = tx - c0;
                    if (k >= 2 && k <= maxAcross && !overFatal && !_p.NoFallDamage)
                    {
                        if (FatalAt(x + dir * (k - 1), y)) overFatal = true;
                    }
                    // Never over lava without lava walking (whatever the fall damage): a jump short or a hit in mid-air
                    // ends in it. Platforms or blocks bridge it instead; farther targets cross it too.
                    if (k >= 2 && k <= maxAcross && OverLava(x + dir * (k - 1), y))
                    {
                        _lavaCut++;
                        break;
                    }
                    float extra = 0f;
                    int lowCross = k >= 2 ? LowCrossing(across, Math.Min(rise, maxUp), k, x, y, dir) : int.MaxValue;
                    int arcFail = int.MinValue; // ArcFailTick for this k, computed on first use
                    platSpan |= plat[i0] | plat[i0 + 1];
                    ulong pp = pass[i0] & pass[i0 + 1], dd = desc[i0] & desc[i0 + 1];
                    ulong ss = stand[i0] | stand[i0 + 1], ll = liq[i0] | liq[i0 + 1];
                    for (int ty = y - maxUp; ty <= y + maxUp; ty++)
                    {
                        if (ty >= y && k < 2) continue; // walking/falling covers these
                        if (ty == y && k <= walkReach) continue;
                        // Crossing level: a higher target is crossed to one row above its feet; a target at the same
                        // height or lower at the lowest level the body clears the whole span at (over a cactus, a
                        // bump, a tree stump: rise, across, then down onto it), so obstacles taller than a tile no
                        // longer need digging under or a platform pillar to get over.
                        int a = ty >= y ? lowCross : y - ty + 1;
                        if (a > rise || across[a] < k) continue;
                        // The real arc goes higher than the box path. It bonks on anything lower than its apex, so
                        // the ceiling is the highest level the body can cross the whole distance at. A platform
                        // above both feet rows is risen through and then lands the player on top of it, so the
                        // apex must stay under it (the follower releases jump early: JumpPlatformCeiling).
                        int ceiling = rise;
                        while (ceiling > a && across[ceiling] < k) ceiling--;
                        int lim = Math.Min(y, ty);
                        ulong above = lim - top >= 64 ? ulong.MaxValue : (1UL << (lim - top)) - 1;
                        ulong plats = platSpan & above;
                        if (plats != 0)
                        {
                            int r = top + 63 - System.Numerics.BitOperations.LeadingZeroCount(plats);
                            ceiling = Math.Min(ceiling, y - r);
                            if (ceiling < a) continue;
                        }
                        // (With wings the follower flies the box path instead: the reach table covers it.)
                        bool overObstacle = ty >= y && a >= 2 && _p.Physics?.Flight is not { WingTicks: > 0, Glide: true };
                        if (overObstacle)
                        {
                            // Over something taller than a tile to a target no higher: checked against the real arc
                            // (standing take-off at the edge, steering at once), tick by tick. A platform over the span
                            // would make the follower release early (a lower arc): not modelled, not planned.
                            if (plats != 0 || !ArcClear(x, y, dir, k, ty, ref arcFail)) continue;
                            extra = overFatal ? FatalJumpPenalty : 0f;
                        }
                        else if (_p.JumpReach != null)
                        {
                            // Launch level: the lowest level from which the body can cross the whole distance at
                            // every level up to the crossing level a. Anything lower blocks sideways motion until the
                            // feet clear it (worst case: right in front). Contiguous: an overhang beside the source
                            // (a shaft's lip) blocks the arc above an open bottom row too (seen on real terrain).
                            int launch = a;
                            while (launch > 0 && across[launch - 1] >= k) launch--;
                            int reachK = _p.JumpReachAt(ty - y, ceiling, launch) - wetPenalty;
                            if (k > reachK) continue;
                            extra = overFatal ? FatalJumpPenalty : 0f;
                        }
                        // Wings, crossing one row up with no row over that: the jump press alone rises ~2 rows (31 px)
                        // and the head bonks (real play: "14 bumps (5662,618) ceiling, flight across", off a 1-tile ledge
                        // under an overhang); a walk / step / fall that gets there is taken instead when it costs about the same.
                        if (a == 1 && (rise < 2 || across[2] < k) && _p.Physics?.Flight is { WingTicks: > 0, Glide: true }) extra += BonkJumpPenalty;
                        if (ty >= y)
                        {
                            // Straight down from the crossing row y-a to ty; platforms would catch the body.
                            ulong need = Bits(y - a + 1, ty, top);
                            if ((dd & need) != need) break; // deeper targets are blocked too
                        }
                        // Higher target: across at feet row ty-1, then down one row into ty. A platform in
                        // t's feet row would catch the body one row early, so row ty must be descendable.
                        else if (((dd >> (ty - top)) & 1) == 0) continue;
                        if (((ss >> (ty + 1 - top)) & 1) == 0) continue;
                        if ((ll & Bits(ty - 2, ty, top)) != 0) continue;
                        // 2 + |dx|: a jump never undercuts walking the same distance.
                        if (_chop != null)
                        {
                            // ChopJumps: cut the cactus column first (Dig steps from here), then jump where it stood.
                            _digs.Clear();
                            _digs.AddRange(_chop);
                            Add(ni, tx, ty, builds, false, JumpBase + k + extra + CactusChopCost, MoveKind.Jump, withDigs: true);
                        }
                        else Add(ni, tx, ty, builds, false, JumpBase + k + extra, MoveKind.Jump);
                    }
                }
            }
        }

        /// <summary>The cactus column ChopJumps is planning to cut before a jump (bottom first), else null.</summary>
        private List<TilePoint>? _chop;
        private readonly List<TilePoint> _chopBuf = new();

        /// <summary>
        /// Jumps that first cut a cactus within reach (<see cref="MovementProfile.CanChopCactus"/>): from the stand, the
        /// lowest cactus tile of a column in reach is cut (vanilla brings down everything above it) and the jump is
        /// planned as if the column were gone. Walks and step-ups only cut the column right beside the body, so a cactus on
        /// a hill's edge, which a jump onto the hill would land in, could only be pillared over (seen in game: a column of
        /// 13 platforms left beside a small hill with a cactus). Costs <see cref="CactusChopCost"/> more than the jump.
        /// </summary>
        private void ChopJumps(int ni, int x, int y, int builds)
        {
            if (!_p.CanChopCactus || (_t.Seen & TileCache.Choppable) == 0) return;
            // The axe's real reach from this stand (Reach.CanHit, vanilla IsTargetTileInItemRange): fixed "4 beside, 3
            // below" boxes planned cuts a Copper Axe (tileBoost -1, 2 rows below the feet at most) can't reach (seen in
            // game: it swung at a cactus 3 rows below the feet until the stall watchdog).
            var reach = _p.CutReachOrWeakest;
            int spanX = Math.Max(0, reach.RangeX + reach.TileBoost) + 1, spanY = Math.Max(0, reach.RangeY + reach.TileBoost) + 1;
            var stand = new TilePoint(x, y);
            for (int cx = x - spanX; cx <= x + 1 + spanX; cx++)
            {
                if (cx == x || cx == x + 1) continue;
                for (int cy = y + spanY; cy >= y - 2 - spanY; cy--)
                {
                    if ((_t.F(cx, cy) & TileCache.Choppable) == 0 || RecentlyDug(cx, cy)) continue;
                    if (!Reach.CanHit(stand, new TilePoint(cx, cy), reach)) continue;
                    // The lowest cactus tile in reach: cut it, the rest of the column above comes down with it.
                    _chopBuf.Clear();
                    for (int r = cy; (_t.F(cx, r) & TileCache.Choppable) != 0 && _chopBuf.Count < 64; r--)
                        _chopBuf.Add(new TilePoint(cx, r));
                    foreach (var t in _chopBuf) AddRecentDig(t);
                    _chop = _chopBuf;
                    try { Jumps(ni, x, y, builds); }
                    finally
                    {
                        _chop = null;
                        CollectRecentDigs(ni); // drop the pretend digs
                    }
                    break;
                }
            }
        }

        /// <summary>Forward clearance kept from blocks (the take-off may be a little ahead of the planned edge) and from
        /// hazards (touching a cactus hurts), in tiles.</summary>
        private const float ArcBlockMargin = 0.15f, ArcHazardMargin = 0.3f;

        /// <summary>
        /// The jump from (x, y) to (x + dir * k, ty), ty ≥ y, along the profile's standing arc (<see cref="MovementProfile.ArcU"/>):
        /// take-off with the hitbox's leading edge 0.15 tiles inside the source body's edge, the move key held toward the
        /// target. Every tick the hitbox (plus a margin: <see cref="ArcBlockMargin"/> ahead, <see cref="ArcHazardMargin"/>
        /// around for hazards) must be clear; the arc must be over the target (the JumpModel landing rule plus a quarter
        /// tile) by the time the feet come down to its row.
        /// </summary>
        private bool ArcClear(int x, int y, int dir, int k, int ty, ref int failTick)
        {
            var arcU = _p.ArcU;
            var arcRise = _p.ArcRise;
            if (arcU == null || arcRise == null) return false;
            const float w = PlayerPhysics.HitboxWidth;
            const float lead0 = -0.15f;
            float drop = (ty - y) * (float)PlayerPhysics.TilePx;
            // The landing tick: the first one coming down to the target's row.
            int land = -1;
            for (int i = 1; i < arcU.Count; i++)
                if (arcRise[i] < arcRise[i - 1] && arcRise[i] <= -drop)
                {
                    land = i;
                    break;
                }
            if (land < 0 || lead0 + arcU[land] < k - 2 - 0.125f + w + 0.25f) return false;
            // The first tick whose box hits something (memoised per k: the arc is the same for every target row).
            if (failTick == int.MinValue) failTick = ArcFailTick(x, y, dir, arcU, arcRise);
            return land <= failTick; // (at the landing tick the box reaches into the floor it lands on)
        }

        /// <summary>The first tick of the standing arc from (x, y) whose hitbox (plus margins) touches a block or a
        /// hazard; int.MaxValue when none within the arc.</summary>
        private int ArcFailTick(int x, int y, int dir, IReadOnlyList<float> arcU, IReadOnlyList<float> arcRise)
        {
            const float w = PlayerPhysics.HitboxWidth, hTiles = PlayerPhysics.HitboxHeightPx / (float)PlayerPhysics.TilePx;
            const float lead0 = -0.15f;
            int maxUp = Math.Clamp(_p.MaxJumpUp, 0, MaxJumpUpModelled);
            for (int i = 1; i < arcU.Count; i++)
            {
                // Below the lowest target row a jump lands on: nothing left to check.
                if (arcRise[i] < -(maxUp + 1) * PlayerPhysics.TilePx) return int.MaxValue;
                float lead = lead0 + arcU[i];
                float bottom = y + 1 - arcRise[i] / PlayerPhysics.TilePx, topRow = bottom - hTiles;
                if (!BoxClear(x, dir, lead - w, lead + ArcBlockMargin, topRow, bottom, TileCache.Block)) return i;
                if (!BoxClear(x, dir, lead - w - ArcHazardMargin, lead + ArcHazardMargin, topRow - ArcHazardMargin,
                        bottom + ArcHazardMargin, TileCache.Deadly)) return i;
            }
            return int.MaxValue;
        }

        /// <summary>No cell of the box (forward units u0..u1 from the source body's leading edge, rows top..bottom in tile
        /// units) has <paramref name="flags"/>; the source body's own cells never count.</summary>
        private bool BoxClear(int x, int dir, float u0, float u1, float top, float bottom, ushort flags)
        {
            const float eps = 0.01f;
            int j0 = (int)MathF.Floor(u0 + eps), j1 = (int)MathF.Floor(u1 - eps);
            int r0 = (int)MathF.Floor(top + eps), r1 = (int)MathF.Floor(bottom - eps);
            for (int j = j0; j <= j1; j++)
            {
                int c = dir > 0 ? x + 2 + j : x - 1 - j;
                for (int r = r0; r <= r1; r++)
                    if (!InSource(c, r) && (_t.F(c, r) & flags) != 0 && !RecentlyDug(c, r)) return false; // (a cut cactus is gone)
            }
            return true;
        }

        /// <summary>
        /// The lowest level (feet tiles above y) at which the body can move k tiles across from (x, y), for a jump to a
        /// target at the same height or lower; int.MaxValue when none up to <paramref name="rise"/> (at most MaxJumpUp: the
        /// feet must really get that high). Over a hazard
        /// (cactus, spikes) the arc keeps one more row of air: the real hitbox drifts, and touching one hurts.
        /// </summary>
        private int LowCrossing(Span<int> across, int rise, int k, int x, int y, int dir)
        {
            int a = 1;
            while (a <= rise && across[a] < k) a++;
            if (a > rise) return int.MaxValue;
            if (a == 1) return 1;
            // Something stood in the way below level a: a hazard right under the crossing row?
            int c0 = dir > 0 ? x + 2 : x - k, c1 = dir > 0 ? x + 1 + k : x - 1;
            for (int c = c0; c <= c1; c++)
                if ((_t.F(c, y - a + 1) & TileCache.Deadly) != 0 && !RecentlyDug(c, y - a + 1))
                    return a + 1 <= rise && across[a + 1] >= k ? a + 1 : int.MaxValue;
            return a;
        }

        /// <summary>Tiles less horizontal reach for a jump that starts in a puddle (see Jumps).</summary>
        private const int WetJumpPenalty = 2;

        /// <summary>Mask of rows lo..hi (inclusive) relative to `top`.</summary>
        private static ulong Bits(int lo, int hi, int top) => ((1UL << (hi - lo + 1)) - 1) << (lo - top);

        /// <param name="built">Standing on a platform this path placed (not in the grid yet).</param>
        private void DropThrough(int ni, int x, int y, int builds, bool built)
        {
            ushort a = _t.F(x, y + 1), b = _t.F(x + 1, y + 1);
            if (((a | b) & TileCache.Block) != 0) return;
            if (!built && ((a | b) & TileCache.Plat) == 0) return;
            if (!Passable(x, y + 1) || !Passable(x + 1, y + 1)) return;
            if (!FallScan(x, y + 1, out int ly, out bool lq)) return;
            int d = ly - y;
            if (!lq && !FallOk(d)) return;
            Add(ni, x, ly, builds, false, DropCost + FallPerTile * (d - 1), MoveKind.DropThrough);
        }

        /// <summary>Mine the support tiles and drop one tile onto the next support down.</summary>
        private void DigDown(int ni, int x, int y, int builds)
        {
            if (!_canDig) return;
            _digs.Clear();
            if (Classify(x, y + 1) < 0 || Classify(x + 1, y + 1) < 0 || _digs.Count == 0) return;
            if (!HasSupport(x, y + 1) || BodyHas(x, y + 1, TileCache.Liquid)) return;
            Add(ni, x, y + 1, builds, false, FallCost(1) + _digPerTile * _digs.Count, MoveKind.Fall, withDigs: true);
        }

        /// <summary>Climb straight up by jumping and placing a platform under the feet.</summary>
        private void BuildUp(int ni, int x, int y, int builds)
        {
            if (!_canBuild || builds >= _buildCap) return;
            int maxK = Math.Min(MaxBuildUp, _p.MaxJumpUp);
            // Standing on the bottom of shallow liquid (head dry): vanilla jumps off the bottom (the water part is slow,
            // then leaving the water cuts the jump to jumpHeight / 5, like the puddle case in Jumps) and places the
            // platform into the liquid cell (it displaces the liquid). From 1-2 rows of water the feet still rise ~5
            // tiles (MiniPhysics), more than the 3 a climb needs; one row less than dry keeps a weaker profile honest.
            // Seen in game: a non-swimmer on rock at the bottom of a flooded Ebonstone pit, water in the feet rows, no
            // ledge within reach: "unreachable" because the climb platform had to go into plain air.
            bool wet = BodyHas(x, y, TileCache.Liquid), deep = false;
            if (wet)
            {
                bool honey = BodyInHoney(x, y);
                if (HeadWet(x, y) || honey)
                {
                    // Head under (deep water, non-swimmer): the water jump off the bottom (or a platform placed
                    // earlier) rises ~8 tiles at half speed, slow enough to place a platform under the feet anywhere on
                    // the way. The landing may still be under water: the next climb starts from that platform. Two
                    // tiles under the jump's top keep the placement well before the apex. Seen in the engine test
                    // "climb out of a flooded pit": 11 rows of water in a 13-deep shaft, "unreachable".
                    if (_swim && HeadWet(x, y)) return; // swimmers swim up
                    deep = true;
                    // Honey anywhere in the body, head under or not: its jump rises ~3 tiles (JumpModel.HoneyJumpUp), one
                    // row of margin, and the landing may still be in it (the climb goes on from the new platform). Seen
                    // in the engine (244-honey-pit-hive-idle-lit): a 4-row land-jump climb planned out of a hive pit,
                    // jumped for 20 s.
                    maxK = honey ? _honeyRise - 1 : Math.Min(_waterRise - 2, MaxDeepBuildUp);
                }
                else maxK = Math.Min(maxK, _p.MaxJumpUp - 1);
            }
            // A platform above (or in) the body would be risen through and land the player on it instead: the
            // jump's apex must stay below it, yet get the feet above the new platform (follower: ApexAbove).
            for (int r = y - 1; r >= y - maxK - 1; r--)
                if (((_t.F(x, r) | _t.F(x + 1, r)) & TileCache.Plat) != 0)
                {
                    maxK = Math.Min(maxK, y - r - 1);
                    break;
                }
            for (int k = 1; k <= maxK; k++)
            {
                int r = y - 2 - k; // new head row
                if (!Passable(x, r) || !Passable(x + 1, r))
                {
                    // Rock overhead: dig the two tiles above the head first, then climb one row (a platform pillar
                    // through rock). Without it a cave with a flat ceiling and no step to stair-dig from was a dead
                    // end ("unreachable" with a pocket a few tiles overhead, seen in the real-terrain fuzz).
                    if (k == 1 && _canDig) ClimbDigging(ni, x, y, builds, r, wet);
                    return;
                }
                int ty = y - k, wy = ty + 1;
                // The landing body must be dry, except on a climb out of deep water (the wet branch of Expand counts
                // the new platform as support).
                if (HasSupport(x, ty) || (!deep && BodyHas(x, ty, TileCache.Liquid))) continue;
                // Into plain air, or (from a wet stand, see above) into a liquid cell with no tile in it. Under either
                // body column: vanilla places a platform only next to a tile on one of its 4 sides or in front of a
                // background wall, and in a pit only one side may have a wall (the other: deeper water).
                for (int wx = x; wx <= (wet ? x + 1 : x); wx++)
                {
                    if (!(wet ? PlainAirOrLiquid(wx, wy) : PlainAir(wx, wy))) continue;
                    if (!AnchoredFrom(ni, wx, wy)) continue;
                    Add(ni, x, ty, builds + 1, true, wet ? BuildCost + WetBuildPenalty : BuildCost, MoveKind.BuildPlatform,
                        wx: wx, wy: wy, hasWork: true);
                    break;
                }
            }
        }

        /// <summary>Extra cost of a climb that starts standing in liquid: a last resort (the jump off the bottom is the
        /// least certain part of a climb), so routes that only wade on keep their old shape.</summary>
        private const float WetBuildPenalty = 12f;

        /// <summary>Most rows one climb out of deep water rises (see BuildUp).</summary>
        private const int MaxDeepBuildUp = 6;

        /// <summary>BuildUp by one row after digging the head-room row <paramref name="r"/> (see BuildUp). With
        /// <paramref name="wet"/> (a non-swimmer standing in liquid: a water tunnel under a ceiling, seen in the engine
        /// test "under a ceiling in a water-filled tunnel"): the platform goes into the liquid feet cell and the body
        /// rising onto it may stay wet; the dug rows let the head out of the water, one row per climb.</summary>
        private void ClimbDigging(int ni, int x, int y, int builds, int r, bool wet = false)
        {
            _digs.Clear();
            if (Classify(x, r) < 0 || Classify(x + 1, r) < 0 || _digs.Count == 0) return;
            int ty = y - 1, wy = y;
            // The feet-row cell is clear: plain air, or rock this path dug out (the body stands in it).
            bool clear = PlainAir(x, wy) || (wet && PlainAirOrLiquid(x, wy))
                         || (InSource(x, wy) && (_t.F(x, wy) & (TileCache.Liquid | TileCache.Plat)) == 0);
            bool anchored = AnchoredFrom(ni, x, wy);
            if (!clear || !anchored) return;
            if (HasSupport(x, ty) || (!wet && BodyHas(x, ty, TileCache.Liquid))) return;
            Add(ni, x, ty, builds + 1, true, BuildCost + _digPerTile * _digs.Count + (wet ? WetBuildPenalty : 0f), MoveKind.BuildPlatform,
                withDigs: true, wx: x, wy: wy, hasWork: true);
        }

        /// <summary>
        /// Descend where falling isn't safe: place a platform 2–3 rows under the feet (anchored to a known tile or the
        /// platform this path placed last), then drop through the platform underfoot or step off the edge onto it.
        /// Repeated, this walks a deep shaft down a platform at a time, every fall short.
        /// </summary>
        private void BuildDown(int ni, int x, int y, int builds, bool built)
        {
            if (!_canBuild || builds >= _buildCap) return;
            // Straight down: through a platform underfoot (one from the grid, or the one this path placed: built, unless
            // that was a block). The new tile may be a block: it is only landed on.
            ushort a = _t.F(x, y + 1), b = _t.F(x + 1, y + 1);
            bool platformOnly = (built && _p.BuildIsPlatform(builds)) || (!built && ((a | b) & TileCache.Block) == 0 && ((a | b) & TileCache.Plat) != 0);
            _digs.Clear();
            if (platformOnly && Passable(x, y + 1) && Passable(x + 1, y + 1) && !SafeFall(x, y + 1, y))
                Descend(ni, y, x, builds);
            if (built) return; // stepping off a platform this path placed: the grid doesn't know where it ends
            for (int dx = -1; dx <= 1; dx += 2)
            {
                int tx = x + dx, col = dx > 0 ? x + 2 : x - 1;
                // Blocks in the way are mined first (seen in game, corruption chasm: a dirt block at head height on the
                // rim's only open side left the planner no way down: "unreachable: searched 20000 nodes").
                _digs.Clear();
                if (Classify(col, y) < 0 || Classify(col, y - 1) < 0 || Classify(col, y - 2) < 0) continue;
                if (HasSupport(tx, y) || BodyHas(tx, y, TileCache.Liquid)) continue;
                if (_digs.Count == 0 && SafeFall(tx, y, y)) continue; // the plain fall covers it
                Descend(ni, y, tx, builds);
            }
            _digs.Clear();
        }

        /// <summary>Land 1..<see cref="MaxBuildDown"/> rows below source row <paramref name="y"/> in column tx on a
        /// platform placed under the landing body.</summary>
        private void Descend(int ni, int y, int tx, int builds)
        {
            for (int k = 1; k <= MaxBuildDown; k++)
            {
                int ty = y + k;
                if (!BodyClearOrDug(tx, ty) || BodyHas(tx, ty, TileCache.Liquid)) return;
                if (k > 1 && HasSupport(tx, ty - 1)) return; // something would catch the feet a row early
                if (HasSupport(tx, ty)) continue;            // the plain fall/drop covers it
                for (int wx = tx; wx <= tx + 1; wx++)
                {
                    int wy = ty + 1;
                    if (!PlainAir(wx, wy) || !AnchoredFrom(ni, wx, wy)) continue;
                    Add(ni, tx, ty, builds + 1, true, BuildCost + FallCost(k) + _digPerTile * _digs.Count, MoveKind.BuildDown,
                        withDigs: true, wx: wx, wy: wy, hasWork: true);
                    break;
                }
            }
        }

        /// <summary>Falling from feet row <paramref name="fy"/> (column x) lands safely on dry ground, measured from source
        /// row y, so BuildDown isn't needed. A fall into liquid doesn't count: it is harmless, but a non-swimmer can't get
        /// back up out of a pool (no building while wet), so every spot above the water would be lost (seen in game: a
        /// shaft over a pool beside a Shadow Orb; each mid-shaft stand to hammer the orb from was "unreachable").</summary>
        private bool SafeFall(int x, int fy, int y) => FallScan(x, fy, out int ly, out bool lq) && !lq && FallOk(ly - y);

        /// <summary>The node was reached by placing a platform that lies under the body at (tx, y).</summary>
        private bool PlannedUnder(int ni, int tx, int y)
        {
            ref var n = ref _nodes[ni];
            return n.Built && n.HasWork && n.WY == y + 1 && (n.WX == tx || n.WX == tx + 1);
        }

        /// <summary>Every block in row y under the body at column tx (stepping in direction dx) is a half block or a floor
        /// slope climbing in direction dx, and there is at least one.</summary>
        private bool SmoothRise(int tx, int y, int dx)
        {
            bool any = false;
            for (int c = tx; c <= tx + 1; c++)
            {
                ushort f = _t.F(c, y);
                if ((f & TileCache.Block) == 0) continue;
                if ((f & TileCache.LowTop) == 0) return false;
                bool slope = (f & (TileCache.RisesRight | TileCache.RisesLeft)) != 0;
                if (slope && (f & (dx > 0 ? TileCache.RisesRight : TileCache.RisesLeft)) == 0) return false;
                any = true;
            }
            return any;
        }

        /// <summary>The feet standing on block (x, y) sit below a platform placed next to it in direction dx: a half block,
        /// or a slope falling toward the gap. The platform's top is then above the feet and walking on doesn't climb
        /// it (seen in the sim: the player slid down the slope under the new platform and into the pit).</summary>
        private bool SunkBelowBridge(int x, int y, int dx)
        {
            ushort f = _t.F(x, y);
            if ((f & TileCache.LowTop) == 0) return false;
            if ((f & (TileCache.RisesRight | TileCache.RisesLeft)) == 0) return true; // half block
            return (f & (dx > 0 ? TileCache.RisesLeft : TileCache.RisesRight)) != 0;
        }

        /// <summary>Everything holding the body at (x, y) is a platform (no block under either column).</summary>
        private bool PlatformOnlySupport(int x, int y)
        {
            for (int c = x; c <= x + 1; c++)
                if (Holds(c, y + 1) && (Held(c, y + 1) & TileCache.Plat) == 0) return false;
            return true;
        }

        /// <summary>A full block or platform in the support row of the body at (x, y) (it holds the feet at the row top).</summary>
        private bool FlatUnder(int x, int y)
        {
            for (int c = x; c <= x + 1; c++)
            {
                ushort f = _t.F(c, y + 1);
                if ((f & TileCache.Stand) != 0 && (f & TileCache.LowTop) == 0) return true;
            }
            return false;
        }

        /// <summary>A half block or floor slope in the support row of the body at (x, y).</summary>
        private bool LowTopUnder(int x, int y) => ((_t.F(x, y + 1) | _t.F(x + 1, y + 1)) & TileCache.LowTop) != 0;

        private bool StepSupport(int x, int y)
        {
            if (RecentlyDug(x, y)) return false;
            ushort f = _t.F(x, y);
            if ((f & TileCache.Block) != 0) return true;
            return (f & TileCache.Plat) != 0 && (_t.F(x, y - 1) & TileCache.Plat) == 0;
        }

        /// <summary>Vanilla lets a tile (platform) be placed only next to a tile on one of its 4 sides, or in front of a
        /// background wall. Diagonals don't count: seen in game, a climb whose platform was only diagonal to the floor
        /// never got placed and the player jumped and fell back forever.</summary>
        private bool Anchored(int x, int y) =>
            (_t.F(x, y) & TileCache.Wall) != 0
            || AnchorTile(Held(x - 1, y)) || AnchorTile(Held(x + 1, y)) || AnchorTile(Held(x, y - 1)) || AnchorTile(Held(x, y + 1));

        /// <summary>A tile something can be placed against: standable, but not a liquid surface (water walking).</summary>
        private static bool AnchorTile(int f) => (f & (TileCache.Stand | TileCache.Surface)) == TileCache.Stand;

        /// <summary>Tile flags, except that the cells of the body being expanded are clear (it stands there; this path may
        /// have dug them out: seen in the fuzz, a climb platform "anchored" to the rock just mined and never placed).</summary>
        private int Held(int x, int y) => InSource(x, y) ? 0 : _t.F(x, y);

        /// <summary><see cref="Anchored"/>, or orthogonally next to the platform this path placed in the step that
        /// reached node <paramref name="ni"/> (the search doesn't write its own platforms into the grid; chained
        /// bridge/climb platforms hang off the previous one).</summary>
        private bool AnchoredFrom(int ni, int x, int y)
        {
            if ((_t.F(x, y) & TileCache.Wall) != 0) return true;
            ref var n = ref _nodes[ni];
            if (n.Kind is (MoveKind.BuildPlatform or MoveKind.BuildDown) && n.HasWork && Math.Abs(n.WX - x) + Math.Abs(n.WY - y) == 1)
                return true;
            return HeldBy(ni, x - 1, y) || HeldBy(ni, x + 1, y) || HeldBy(ni, x, y - 1) || HeldBy(ni, x, y + 1);
        }

        /// <summary>A standable tile at (x, y) that this path hasn't mined (nor stands in).</summary>
        private bool HeldBy(int ni, int x, int y) => Holds(x, y) && (_t.F(x, y) & TileCache.Surface) == 0;

        /// <summary>
        /// Tiles mined by the last <see cref="DugLookback"/> steps up to the node being expanded. The search doesn't write
        /// its digs into the grid, so a tile mined a few steps back still looks solid: a climb platform was planned against
        /// it (never placeable: the player jumped at the rock it had just mined until Stuck) and a staircase turning back
        /// stepped onto it ("path changed at Dig" over and over; both seen in the real-terrain fuzz).
        /// </summary>
        private readonly List<TilePoint> _recentDigs = new();

        private int _rdX0, _rdY0, _rdX1 = -1, _rdY1 = -1; // bounding box of _recentDigs (empty: x1 < x0)
        private int _digStamp;          // per expansion; _dugStamp[i] == _digStamp marks a recent dig (window cells)
        private int[]? _dugStamp;

        private void CollectRecentDigs(int ni)
        {
            _recentDigs.Clear();
            _digStamp++;
            _rdX0 = _rdY0 = int.MaxValue;
            _rdX1 = _rdY1 = int.MinValue;
            int depth = _nodes[ni].Depth;
            for (int i = _nodes[ni].DigCount > 0 ? ni : _nodes[ni].DigAnc; i > 0 && depth - _nodes[i].Depth < DugLookback; i = _nodes[i].DigAnc)
            {
                ref var n = ref _nodes[i];
                for (int j = 0; j < n.DigCount; j++) AddRecentDig(_digPool[n.DigStart + j]);
            }
        }

        private void AddRecentDig(TilePoint t)
        {
            _recentDigs.Add(t);
            if (_t.TryIndex(t.X, t.Y, out int wi))
            {
                _dugStamp ??= NewStamps();
                _dugStamp[wi] = _digStamp;
            }
            _rdX0 = Math.Min(_rdX0, t.X);
            _rdX1 = Math.Max(_rdX1, t.X);
            _rdY0 = Math.Min(_rdY0, t.Y);
            _rdY1 = Math.Max(_rdY1, t.Y);
        }

        private int[] NewStamps()
        {
            var a = ArrayPool<int>.Shared.Rent(_t.Size);
            Array.Clear(a, 0, _t.Size);
            return a;
        }

        private bool RecentlyDug(int x, int y)
        {
            if (x < _rdX0 || x > _rdX1 || y < _rdY0 || y > _rdY1) return false;
            if (_t.TryIndex(x, y, out int wi)) return _dugStamp != null && _dugStamp[wi] == _digStamp;
            foreach (var t in _recentDigs)
                if (t.X == x && t.Y == y) return true;
            return false;
        }

        private const int DugLookback = 8;

        /// <summary>Known empty air (a background wall behind it is fine).</summary>
        private bool PlainAir(int x, int y) => (_t.F(x, y) & ~TileCache.Wall) == TileCache.Computed;

        /// <summary><see cref="PlainAir"/> or water/honey with no tile in it: vanilla places platforms into liquid
        /// (a bridge over a lake's surface row).</summary>
        private bool PlainAirOrLiquid(int x, int y) => (_t.F(x, y) & ~(TileCache.Wall | TileCache.Liquid)) == TileCache.Computed;

        private void Swim(int ni, int x, int y, int builds)
        {
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int tx = x + dx, ty = y + dy;
                    if (!BodyClear(tx, ty)) continue;
                    // No corner cutting: a diagonal needs one of its two orthogonal neighbours clear too.
                    if (dx != 0 && dy != 0 && !BodyClear(tx, y) && !BodyClear(x, ty)) continue;
                    if (!BodyHas(tx, ty, TileCache.Liquid) && !HasSupport(tx, ty)) continue;
                    Add(ni, tx, ty, builds, false, dx != 0 && dy != 0 ? SwimDiagCost : SwimCost, MoveKind.Swim);
                }
        }

        /// <summary>
        /// Non-swimmer moves in liquid (vanilla without Flippers: the player sinks, and a jump needs the bottom). On
        /// ground: every direction (up starts a water jump). Rising (<paramref name="rise"/> tiles into a water jump):
        /// up and diagonally up while the jump lasts, sideways (it then sinks unless ground holds it), down. Sinking:
        /// down and diagonally down, sideways only onto ground. Targets must be in liquid or have ground under them
        /// (the shore). Breath is capped by <see cref="Add"/> as for any submerged step.
        /// </summary>
        private void Wade(int ni, int x, int y, int builds, int rise, bool onGround)
        {
            // A water jump off a half block / floor slope starts with the feet sunk up to half a tile: one tile less of
            // the jump (seen in the real-terrain fuzz: an 8-row rise from a slope in a flooded cave fell short, "stuck
            // at Swim" over and over).
            if (onGround) rise = HasSupport(x, y) && LowTopUnder(x, y) && !FlatUnder(x, y) ? 1 : 0;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nr = Sinking;
                    if (dy < 0)
                    {
                        if (rise < 0 || rise >= (BodyInHoney(x, y) ? _honeyRise : _waterRise)) continue;
                        nr = rise + 1;
                    }
                    int tx = x + dx, ty = y + dy;
                    if (!BodyClear(tx, ty)) continue;
                    if (dx != 0 && dy != 0 && !BodyClear(tx, y) && !BodyClear(x, ty)) continue;
                    // Rising diagonally in a water jump: the hitbox rises much faster than it drifts sideways (half speed
                    // in water), so the column straight above must be clear too. Cutting the corner, the head bonked on
                    // it and the bonk ended the jump (seen in the fuzz: a pool exit one tile beside an overhang, stuck).
                    if (dx != 0 && dy < 0 && !BodyClear(x, ty)) continue;
                    bool supported = HasSupport(tx, ty);
                    if (!BodyHas(tx, ty, TileCache.Liquid) && !supported) continue;
                    if (dy == 0 && rise < 0 && !supported) continue; // no drifting sideways while sinking
                    Add(ni, tx, ty, builds, false, dx != 0 && dy != 0 ? SwimDiagCost : SwimCost, MoveKind.Swim, rise: nr);
                }
        }

        /// <summary>From an unsupported, clear body position, find where the player lands.</summary>
        private bool FallScan(int x, int y, out int landY, out bool liquid)
        {
            landY = y;
            liquid = false;
            if (BodyHas(x, y, TileCache.Liquid)) { liquid = true; return true; }

            // Memoised per start cell: the result only depends on the tiles below it.
            int memoIdx = -1;
            if (_t.TryIndex(x, y, out int wi) && !InSource(x, y) && (x != _start.X || y != _start.Y))
            {
                memoIdx = wi;
                int m = _fallMemo[wi];
                if (m != 0)
                {
                    if (m == FallFails) return false;
                    liquid = m < 0;
                    landY = y + Math.Abs(m) - 1;
                    return true;
                }
            }

            bool ok = false, blind = false;
            for (int yy = y; yy - y <= _maxFallScan; yy++)
            {
                // The row under the feet is both the support row and the next feet row.
                int f = _t.F(x, yy + 1) | _t.F(x + 1, yy + 1);
                if ((f & TileCache.Unknown) != 0) blind = true;
                if ((f & TileCache.Stand) != 0) { landY = yy; ok = true; break; }
                if ((f & TileCache.Deadly) != 0) break;
                if ((f & TileCache.Liquid) != 0) { landY = yy + 1; liquid = true; ok = true; break; }
            }
            // A blind drop: longer than BlindDropRows through or onto unseen cells (a dark shaft, an off-screen floor that
            // may be a lava lake). Only from a body already in the air (the start) is there nothing else to plan.
            if (ok && blind && landY - y > BlindDropRows && (x != _start.X || y != _start.Y)) ok = false;
            if (memoIdx >= 0)
                _fallMemo[memoIdx] = !ok ? FallFails : (liquid ? -(landY - y + 1) : landY - y + 1);
            return ok;
        }

        private const int FallFails = int.MinValue;

        /// <summary>The longest drop (rows) a fall may take through or onto unseen cells (see <see cref="Pathfinder.BlindDropRows"/>).</summary>
        private const int BlindDropRows = Pathfinder.BlindDropRows;

        private bool FallOk(int d) => _p.NoFallDamage || d <= _p.SafeFallTiles;
        private static float FallCost(int d) => FallBase + FallPerTile * d;
    }

    /// <summary>
    /// Per-search cache of classified tiles over a window around start/goal, so the hot loops
    /// don't repeatedly hit the (possibly slow) game-backed grid. Outside the window it reads through.
    /// </summary>
    private sealed class TileCache : IDisposable
    {
        public const ushort Computed = 1, Block = 2, Stand = 4, Plat = 8, Liquid = 16, Deadly = 32, Unknown = 64, Diggable = 128,
            Door = 256, Wall = 512, Occupied = 1024,
            // Shaped solid blocks (still Block|Stand): LowTop = half block or floor slope; RisesRight / RisesLeft = a
            // floor slope whose surface climbs toward the right (vanilla SlopeDownRight) / the left (SlopeDownLeft).
            LowTop = 2048, RisesRight = 4096, RisesLeft = 8192,
            // Water walking: the topmost cell of a walkable liquid (also Stand; still Liquid / Deadly for the body).
            Surface = 16384,
            // A cactus the player may cut with its axe (still Deadly: never entered while it stands).
            Choppable = 32768;
        private const int Margin = 128, MaxDim = 1024;

        private readonly ITileGrid _g;
        private readonly int _x0, _y0, _w, _h, _pick;
        private readonly bool _waterWalk, _lavaWalk, _chop;
        private readonly bool _wetStart;
        private readonly ushort[] _f;
        /// <summary>Window-indexed extra bits (the flag ushort is full): 1 = hot (<see cref="TileInfo.Hot"/>), 2 = cobweb, 4 = thin liquid, 8 = falling block, 16 = spikes (<see cref="Gather.HotRisk.IsSpike"/> but not cactus or thorns: those are cut through), 32 = passable thorns.</summary>
        private readonly byte[] _extra;
        /// <summary>A cobweb or passable thorn was classified (<see cref="Web"/> / <see cref="Thorn"/> can only be true then).</summary>
        public bool AnyWeb { get; private set; }
        /// <summary>A hot tile was classified (the hot rules only run then).</summary>
        public bool AnyHot { get; private set; }
        private readonly IReadOnlySet<TilePoint>? _noWork;
        private readonly bool _unknownAsRock;
        private readonly TilePoint _start;

        /// <summary>OR of the flags of every tile classified so far.</summary>
        public int Seen;

        /// <summary>Is the tile hot to touch (<see cref="TileInfo.Hot"/>)? Cached with the classification (window-indexed,
        /// a separate array: the flag ushort is full).</summary>
        /// <summary>A rope tile (<see cref="TileInfo.Rope"/>), read through (only rope moves ask).</summary>
        public bool Rope(int x, int y) => _g.Get(x, y).Rope;

        /// <summary>The tile's kind, read through (only the lava rules ask, for cells already known to be Deadly).</summary>
        public TileKind Kind(int x, int y) => _g.Get(x, y).Kind;

        /// <summary>The tile itself (uncached).</summary>
        public TileInfo Raw(int x, int y) => _g.Get(x, y);

        /// <summary>Is the tile a cobweb (<see cref="TileInfo.Web"/>)? Cached like <see cref="Hot"/>.</summary>
        public bool Web(int x, int y)
        {
            if (!TryIndex(x, y, out int i)) return _g.Get(x, y).Web;
            if (_f[i] == 0) F(x, y);
            return (_extra[i] & 2) != 0;
        }

        /// <summary>A passable thorn (Kind Air with <see cref="TileInfo.Thorns"/>). Cached like <see cref="Hot"/>.</summary>
        public bool Thorn(int x, int y)
        {
            if (!TryIndex(x, y, out int i)) return _g.Get(x, y) is { Thorns: true, Kind: TileKind.Air };
            if (_f[i] == 0) F(x, y);
            return (_extra[i] & 32) != 0;
        }

        /// <summary>Water/honey under half full (<see cref="TileInfo.ThinLiquid"/>): air for the body, wet for a head.
        /// Cached like <see cref="Hot"/>.</summary>
        public bool Thin(int x, int y)
        {
            if (!TryIndex(x, y, out int i)) return _g.Get(x, y).ThinLiquid;
            if (_f[i] == 0) F(x, y);
            return (_extra[i] & 4) != 0;
        }

        /// <summary>A falling block (<see cref="TileInfo.Falling"/>: sand, silt, slush). Cached like <see cref="Hot"/>.</summary>
        public bool Falling(int x, int y)
        {
            if (!TryIndex(x, y, out int i)) return _g.Get(x, y).Falling;
            if (_f[i] == 0) F(x, y);
            return (_extra[i] & 8) != 0;
        }

        /// <summary>Spikes (<see cref="Gather.HotRisk.IsSpike"/>, not cactus or thorns). Cached like <see cref="Hot"/>.</summary>
        public bool Spike(int x, int y)
        {
            if (!TryIndex(x, y, out int i)) return _g.Get(x, y) is var t && Gather.HotRisk.IsSpike(t) && !t.Cactus && !t.Thorns;
            if (_f[i] == 0) F(x, y);
            return (_extra[i] & 16) != 0;
        }

        public bool Hot(int x, int y)
        {
            if (!TryIndex(x, y, out int i)) return _g.Get(x, y).Hot;
            if (_f[i] == 0) F(x, y);
            return (_extra[i] & 1) != 0;
        }

        public TileCache(ITileGrid g, TilePoint start, TilePoint goal, int pickPower, bool waterWalk = false, bool lavaWalk = false,
            bool chopCactus = false, IReadOnlySet<TilePoint>? noWork = null, bool unknownAsRock = false)
        {
            _g = g;
            _unknownAsRock = unknownAsRock;
            _noWork = noWork is { Count: > 0 } ? noWork : null;
            _chop = chopCactus;
            _pick = pickPower;
            // In liquid, or over liquid it falls into (a replan mid-jump out of the pool).
            for (int c = start.X; c <= start.X + 1; c++)
                for (int r = start.Y - 2; r <= start.Y + 8; r++)
                {
                    var k = g.Get(c, r).Kind;
                    if (k is TileKind.Water or TileKind.Honey) _wetStart = true;
                    if (k is not (TileKind.Air or TileKind.Water or TileKind.Honey)) break;
                }
            _waterWalk = waterWalk;
            _lavaWalk = lavaWalk;
            _start = start;
            _w = Math.Min(MaxDim, Math.Abs(goal.X - start.X) + 2 * Margin);
            _h = Math.Min(MaxDim, Math.Abs(goal.Y - start.Y) + 2 * Margin);
            int cx = (int)(((long)start.X + goal.X) / 2), cy = (int)(((long)start.Y + goal.Y) / 2);
            if (_w == MaxDim) cx = start.X;
            if (_h == MaxDim) cy = start.Y;
            _x0 = cx - _w / 2;
            _y0 = cy - _h / 2;
            _f = ArrayPool<ushort>.Shared.Rent(Size);
            Array.Clear(_f, 0, Size);
            _extra = ArrayPool<byte>.Shared.Rent(Size);
            Array.Clear(_extra, 0, Size);
            _blocks = (_h + 63) / 64;
            _cols = ArrayPool<ColMask>.Shared.Rent(_w * _blocks);
            Array.Clear(_cols, 0, _w * _blocks);
        }

        public int Size => _w * _h;
        public int X0 => _x0;
        public int Y0 => _y0;
        public int W => _w;
        public int H => _h;

        public void Dispose()
        {
            ArrayPool<ushort>.Shared.Return(_f);
            ArrayPool<byte>.Shared.Return(_extra);
            ArrayPool<ColMask>.Shared.Return(_cols);
        }

        /// <summary>Per-column bitmasks for 64 rows (bit i = row y0+i).</summary>
        private struct ColMask
        {
            public ulong Pass, Stand, Desc, Liq;
            public bool Done;
        }

        private readonly int _blocks;
        private readonly ColMask[] _cols;

        /// <summary>
        /// Bitmasks for rows top..top+63 of column x: Pass = body may occupy (not solid/lava/hazard),
        /// Stand = solid or platform, Desc = a descending body passes (Pass and not a platform),
        /// Liq = water/honey.
        /// </summary>
        public void Column(int x, int top, out ulong pass, out ulong stand, out ulong desc, out ulong liq)
        {
            int lx = x - _x0, rel = top - _y0;
            if ((uint)lx >= (uint)_w || rel < 0 || (rel >> 6) + 1 >= _blocks)
            {
                var m = default(ColMask);
                Fill(ref m, x, top);
                (pass, stand, desc, liq) = (m.Pass, m.Stand, m.Desc, m.Liq);
                return;
            }
            int b = rel >> 6, off = rel & 63;
            ref var m0 = ref MaskBlock(lx, b);
            if (off == 0)
            {
                (pass, stand, desc, liq) = (m0.Pass, m0.Stand, m0.Desc, m0.Liq);
                return;
            }
            ref var m1 = ref MaskBlock(lx, b + 1);
            int back = 64 - off;
            pass = (m0.Pass >> off) | (m1.Pass << back);
            stand = (m0.Stand >> off) | (m1.Stand << back);
            desc = (m0.Desc >> off) | (m1.Desc << back);
            liq = (m0.Liq >> off) | (m1.Liq << back);
        }

        private ref ColMask MaskBlock(int lx, int b)
        {
            ref var m = ref _cols[lx * _blocks + b];
            if (!m.Done) Fill(ref m, _x0 + lx, _y0 + b * 64);
            return ref m;
        }

        private void Fill(ref ColMask m, int x, int y0)
        {
            ulong pass = 0, stand = 0, desc = 0, liq = 0;
            for (int i = 0; i < 64; i++)
            {
                int f = F(x, y0 + i);
                ulong bit = 1UL << i;
                if ((f & (Block | Deadly)) == 0) pass |= bit;
                if ((f & Stand) != 0) stand |= bit;
                if ((f & (Stand | Deadly)) == 0) desc |= bit;
                if ((f & Liquid) != 0) liq |= bit;
            }
            m = new ColMask { Pass = pass, Stand = stand, Desc = desc, Liq = liq, Done = true };
        }

        public bool TryIndex(int x, int y, out int i)
        {
            uint lx = (uint)(x - _x0), ly = (uint)(y - _y0);
            if (lx >= (uint)_w || ly >= (uint)_h) { i = 0; return false; }
            i = (int)ly * _w + (int)lx;
            return true;
        }

        public ushort F(int x, int y)
        {
            if (!TryIndex(x, y, out int i)) return Classify(_g.Get(x, y), x, y);
            ushort b = _f[i];
            if (b == 0)
            {
                var t = _g.Get(x, y);
                _f[i] = b = Classify(t, x, y);
                _extra[i] = (byte)((t.Hot ? 1 : 0) | (t.Web ? 2 : 0) | (t.ThinLiquid ? 4 : 0) | (t.Falling ? 8 : 0) | (Gather.HotRisk.IsSpike(t) && !t.Cactus && !t.Thorns ? 16 : 0)
                    | (t is { Thorns: true, Kind: TileKind.Air } ? 32 : 0));
                if (t.Web || t.Thorns) AnyWeb = true;
                if (t.Hot) AnyHot = true;
            }
            return b;
        }

        private bool NoWork(int x, int y) => _noWork != null && _noWork.Contains(new TilePoint(x, y));

        /// <summary>Known liquid above or beside the tile: mining it lets the liquid flow into the hole, onto the
        /// player in it (a walk that dug down into a dark water pocket under a jungle pond drowned there). Liquid
        /// below doesn't rise into it.</summary>
        private bool LiquidBeside(int x, int y) =>
            IsLiquidKind(_g.Get(x, y - 1).Kind)
            || IsLiquidKind(_g.Get(x - 1, y).Kind) && !BankStep(x, y, x - 1)
            || IsLiquidKind(_g.Get(x + 1, y).Kind) && !BankStep(x, y, x + 1);

        /// <summary>A search starting in water may mine a bank tile in the pool's surface row (open air above the
        /// liquid beside it, not a flooded pocket's ceiling; rock under the tile): the hole only fills to the surface it already has, and it is the first
        /// step of a staircase out. Seen in play (fixture jungle_lake_real): a non-swimmer with only a pickaxe on the
        /// lake's shelf had no way up, every bank tile it could step into touched the water, and surfacing looped.
        /// shortcut: the static grid doesn't know a later dig under the hole would drain the pool into it; fine while
        /// the route leads up out of the water.</summary>
        private bool BankStep(int x, int y, int side) =>
            _wetStart && _g.Get(x, y).Kind == TileKind.Solid && _g.Get(side, y - 1).Kind == TileKind.Air
            && _g.Get(x, y + 1).Kind == TileKind.Solid;

        private static bool IsLiquidKind(TileKind k) => k is TileKind.Water or TileKind.Honey or TileKind.Lava;

        /// <summary>The cell is honey, or an unseen cell taken for honey (<see cref="LiquidOverUnknown"/>).</summary>
        public bool Honey(int x, int y)
        {
            if ((F(x, y) & Liquid) == 0) return false;
            var k = _g.Get(x, y).Kind;
            return k == TileKind.Honey || (k == TileKind.Unknown && LiquidOverUnknown(x, y) == TileKind.Honey);
        }

        /// <summary>Rows <see cref="LiquidOverUnknown"/> looks up through unseen cells for known liquid: deeper than a
        /// vanilla breath's worth of sinking (<see cref="BreathMath.VanillaMaxSubmergedSteps"/>), so an unseen pool under
        /// a visible surface is already too deep to cross; further down unseen stays unseen (a whole dark cavern under a
        /// pond taken for water left fog-of-war climbs without a way, CrystalClimbTests).</summary>
        public const int UnknownLiquidScan = BreathMath.VanillaMaxSubmergedSteps + 1;


        /// <summary>The liquid an unseen cell at (x, y) has to be taken for: the first known cell straight above it, or
        /// to its left or right in its row (through unseen ones, up to <see cref="UnknownLiquidScan"/> tiles), is water /
        /// honey / lava. Unknown when none is: no liquid to assume.</summary>
        private TileKind LiquidOverUnknown(int x, int y)
        {
            for (int dx = -1; dx <= 1; dx += 2)
                for (int xx = x + dx; Math.Abs(xx - x) <= UnknownLiquidScan; xx += dx)
                {
                    var k = _g.Get(xx, y).Kind;
                    if (k == TileKind.Unknown) continue;
                    if (IsLiquidKind(k)) return k;
                    break;
                }
            for (int yy = y - 1; yy >= y - UnknownLiquidScan; yy--)
            {
                var k = _g.Get(x, yy).Kind;
                if (k == TileKind.Unknown) continue;
                return IsLiquidKind(k) ? k : TileKind.Unknown;
            }
            return TileKind.Unknown;
        }

        private bool HazardBeside(int x, int y) =>
            _g.Get(x - 1, y).Kind == TileKind.Hazard || _g.Get(x + 1, y).Kind == TileKind.Hazard
            || _g.Get(x, y - 1).Kind == TileKind.Hazard || _g.Get(x, y + 1).Kind == TileKind.Hazard;

        private ushort Classify(TileInfo t, int x, int y)
        {
            int b = Computed;
            switch (t.Kind)
            {
                case TileKind.Solid:
                    b |= Block | Stand;
                    if (_pick > 0 && !t.Protected && !t.LavaSource && t.PickPowerRequired <= _pick && !NoWork(x, y) && !LiquidBeside(x, y)) b |= Diggable;
                    if (t.Door) b |= Door;
                    if (t.IsLowTop) b |= LowTop;
                    if (t.Slope == TileSlope.DownRight) b |= RisesRight;
                    else if (t.Slope == TileSlope.DownLeft) b |= RisesLeft;
                    break;
                case TileKind.Platform: b |= Stand | Plat; break;
                case TileKind.Water:
                case TileKind.Honey:
                    b |= Liquid;
                    // A swimmer drifts: a liquid cell beside a hazard (a pressure plate wired to a dart trap, spikes) is
                    // as bad as the hazard (seen in game: "Bot was decapitated by Poison Dart", swimming past a
                    // pressure plate in a pool next to a Life Crystal; the plan passed one tile beside the plate).
                    if (HazardBeside(x, y)) b |= Deadly;
                    break;
                case TileKind.Lava: b |= Deadly; break;
                case TileKind.Air:
                    // The 20 px hitbox of a body whose feet-left tile is x reaches up to 4 px into column x+2, so a
                    // pressure plate there fires (vanilla Collision.SwitchTiles). Seen in instance 0: "Bot was degloved by
                    // Explosives" walking right past a known plate (engine 253). Protected hazards = plates and Land Mines.
                    var right = _g.Get(x + 1, y);
                    if (right.Kind == TileKind.Hazard && right.Protected) b |= Deadly;
                    break;
                case TileKind.Hazard:
                    b |= Deadly;
                    // Spikes are solid: they hold the body, each step on them paying SpikeTouchPenalty, so a start on them
                    // walks off (258) and a fall or way that only passes them still goes (instance 0, temple: hanging on
                    // the hook over a spike slope, every move_to failed "unreachable: searched 1 nodes", 260).
                    // Only named ones (the game's Spikes / Wooden Spikes): an unnamed hazard (an old fixture's '^') may be thorns, which
                    // don't hold anybody.
                    if (Gather.HotRisk.IsSpike(t) && !t.Cactus && !t.Thorns && t.Name is { } sn && sn != PlanJob.WindowEdge.Name
                        || y == _start.Y + 1 && (x == _start.X || x == _start.X + 1)) b |= Stand;
                    // Thorns break with any pickaxe hit: a start boxed in by thorny bushes (seen in play in the Corruption:
                    // move_to, explore and mine_area all failed "searched 1 nodes") mines its way out.
                    if ((_chop && t.Cactus || _pick > 0 && t.Thorns) && !t.Protected && !NoWork(x, y)) b |= Choppable;
                    break;
                case TileKind.Unknown:
                    b |= Unknown;
                    // Under (or beside) known liquid an unseen cell is liquid as far as planning goes: liquid flows down
                    // and sideways into open cells, so only liquid or rock can be there, and taking it for rock (a pool
                    // floor) or air (a dry pocket to breathe in) is what drowned a walk: "Bot tried to drink a lake."
                    // in a jungle honey pool whose visible top rows hid a deep pool below (fixture jungle_honey_drown;
                    // the DigUnknown search had planned to wade along an assumed floor 2 rows down). Lava: deadly.
                    var below = LiquidOverUnknown(x, y);
                    if (below == TileKind.Lava) b |= Deadly;
                    else if (below != TileKind.Unknown) b |= Liquid;
                    // PathOptions.DigUnknown: rock the pickaxe digs (the worst case for cost; still Unknown for the
                    // penalty). Never next to known liquid, like real rock.
                    else if (_unknownAsRock)
                    {
                        b |= Block | Stand;
                        if (!NoWork(x, y) && !LiquidBeside(x, y)) b |= Diggable;
                    }
                    break;
            }
            if (t.Wall) b |= Wall;
            if (t.Occupied) b |= Occupied;
            if ((_waterWalk || _lavaWalk) && LiquidWalk.IsSurface(_g, x, y, _waterWalk, _lavaWalk)) b |= Stand | Surface;
            Seen |= b;
            return (ushort)b;
        }
    }
}
