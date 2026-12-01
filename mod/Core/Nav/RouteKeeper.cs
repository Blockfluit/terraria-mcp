using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Nav;

/// <summary>
/// The rough cost of a path, in the planner's units (about one per tile walked), for comparing two routes to the same
/// goal like with like: the current path's remaining steps and a new plan's, both measured here against the same
/// (current) tiles. Mirrors <see cref="Pathfinder"/>'s move costs; work that is already done (a dug tile now open, a
/// platform already placed) costs nothing.
/// </summary>
public static class RouteCost
{
    public static float Of(ITileGrid g, TilePoint from, IEnumerable<PathStep> steps)
    {
        float c = 0f;
        var prev = from;
        foreach (var s in steps)
        {
            int dx = Math.Abs(s.Pos.X - prev.X), dy = s.Pos.Y - prev.Y;
            c += s.Kind switch
            {
                MoveKind.Walk => Math.Max(1, dx),
                MoveKind.StepUp => 1.5f,
                MoveKind.Jump => 2f + Math.Max(dx, Math.Abs(dy)),
                MoveKind.Fall => 1f + 0.2f * Math.Max(0, dy),
                MoveKind.DropThrough => 1.5f,
                MoveKind.Swim => 2f,
                MoveKind.Dig => s.WorkTile is { } w && g.Get(w).BlocksBody ? 3f : 0f,
                MoveKind.BuildPlatform or MoveKind.BuildDown => s.WorkTile is { } b && g.Get(b).IsStandable ? 0f : 4f,
                MoveKind.OpenDoor or MoveKind.CloseDoor => 2f,
                MoveKind.RopeDown => 6f + 0.1f * Math.Max(0, dy),
                MoveKind.Hook => 14f + 0.6f * MathF.Sqrt(dx * dx + dy * dy),
                MoveKind.HookHang => 5f + 0.6f * MathF.Sqrt(dx * dx + dy * dy),
                _ => 1f,
            };
            if (s.Kind is not (MoveKind.Dig or MoveKind.OpenDoor or MoveKind.CloseDoor))
            {
                if (BodyUnknown(g, s.Pos)) c += 2f;
                c += Danger(g, s.Pos);
            }
            prev = s.Pos;
        }
        return c;
    }

    /// <summary>Extra cost of standing at <paramref name="p"/> as the tiles are now: lava in or beside the body or under
    /// the feet (<see cref="LavaCost"/>), a hazard (spikes, cactus) in it, the head under water. A path that was planned
    /// safe and now runs past newly seen lava costs that much more, so a replan around it wins (the follower only reports
    /// a path whose body is blocked or unsupported).</summary>
    private static float Danger(ITileGrid g, TilePoint p)
    {
        float c = 0f;
        for (int y = p.Y - 2; y <= p.Y + 1; y++)
            for (int x = p.X - 1; x <= p.X + 2; x++)
            {
                var k = g.Get(x, y).Kind;
                bool body = x >= p.X && x <= p.X + 1 && y <= p.Y;
                if (k == TileKind.Lava) c = Math.Max(c, LavaCost);
                else if (body && k == TileKind.Hazard) c = Math.Max(c, HazardCost);
            }
        for (int x = p.X; x <= p.X + 1; x++)
            if (g.Get(x, p.Y - 2).Kind is TileKind.Water or TileKind.Honey) { c += 4f; break; }
        return c;
    }

    public const float LavaCost = 100f, HazardCost = 30f;

    private static bool BodyUnknown(ITileGrid g, TilePoint p)
    {
        for (int y = p.Y - 2; y <= p.Y; y++)
            for (int x = p.X; x <= p.X + 1; x++)
                if (g.Get(x, y).Kind == TileKind.Unknown) return true;
        return false;
    }
}

/// <summary>
/// Route commitment for move_to's replans that aren't forced (the periodic replan while the path crosses unseen tiles):
/// seen in game, a walk "decides a couple of blocks in that it will take another route" every time a replan from a few
/// tiles further on scored a different route a little cheaper. The path being followed is kept unless the new plan
/// heads for the same target and is clearly cheaper on what is left (<see cref="ShouldSwitch"/>), or reaches the goal
/// itself where the current one is partial. Unseen tiles coming into view off the path change nothing; lava or a hazard
/// seen beside it makes it dear (<see cref="RouteCost"/>), so a replan around it wins. A path that became blocked or
/// unsupported is the follower's to report (NeedsReplan / Stuck), and the replan after that is taken as is.
/// </summary>
public static class ReplanPolicy
{
    /// <summary>A new route replaces the current one only when it costs at most (1 - this) of the current path's
    /// remaining cost...</summary>
    public const float MinGainRatio = 0.25f;
    /// <summary>...and saves at least this much (about a dozen tiles of walking, 1-2 s).</summary>
    public const float MinGain = 12f;

    public static bool ShouldSwitch(float remaining, float candidate) =>
        candidate <= remaining * (1f - MinGainRatio) && remaining - candidate >= MinGain;

    /// <summary>Adopt a periodic replan's path? <paramref name="currentTarget"/>/<paramref name="newTarget"/>: where each
    /// plan heads (the goal or a partial target).</summary>
    public static bool Adopt(ITileGrid g, TilePoint here, IEnumerable<PathStep> remaining, TilePoint currentTarget, bool currentPartial,
        IReadOnlyList<PathStep> candidate, TilePoint newTarget, bool newPartial)
    {
        if (currentPartial && !newPartial) return true; // the goal itself came into reach
        if (newTarget != currentTarget) return false;   // not like with like: the committed target stays
        return ShouldSwitch(RouteCost.Of(g, here, remaining), RouteCost.Of(g, here, candidate));
    }

    /// <summary>Gain an entity walk's replan (the goal moved) must bring to switch to another way (tiles of walking).</summary>
    public const float MovedGoalMinGain = 6f;

    /// <summary>Steps at the head of two routes compared to tell "the same way, adjusted" from "another way".</summary>
    public const int HeadSteps = 8;

    /// <summary>
    /// Adopt the replan of a walk after a moving goal (attack's chase, a drop to pick up)? It used to be taken every
    /// time (once a second), so a target dancing between two sides of a house flipped the route each time (attack: "3
    /// route oscillations A→B→A, 14 switches in 66 replans"). Now:
    /// <list type="bullet">
    /// <item>a new route that starts the way the current one goes (most of its first <see cref="HeadSteps"/> on the current
    /// one's head) is taken: the same way, extended to where the goal is now;</item>
    /// <item>another way only when it is clearly cheaper than finishing the current path and then walking from its end to
    /// the goal (<see cref="MovedGoalMinGain"/>, <see cref="MinGainRatio"/>): the goal ran off to the other side.</item>
    /// </list>
    /// </summary>
    public static bool AdoptMovedGoal(ITileGrid g, TilePoint here, IReadOnlyList<PathStep> remaining, IReadOnlyList<PathStep> candidate,
        TilePoint goal)
    {
        if (remaining.Count == 0) return true;
        if (SameWay(remaining, candidate)) return true;
        var end = remaining[^1].Pos;
        float stay = RouteCost.Of(g, here, remaining) + Math.Max(Math.Abs(goal.X - end.X), Math.Abs(goal.Y - end.Y));
        float take = RouteCost.Of(g, here, candidate);
        return take <= stay * (1f - MinGainRatio) && stay - take >= MovedGoalMinGain;
    }

    /// <summary>Most of the candidate's first steps lie on (or right beside) the current route's first steps (as many as
    /// the shorter of the two has, up to <see cref="HeadSteps"/>).</summary>
    public static bool SameWay(IReadOnlyList<PathStep> current, IReadOnlyList<PathStep> candidate)
    {
        int n = Math.Min(HeadSteps, Math.Min(candidate.Count, current.Count));
        if (n == 0) return false;
        int m = Math.Min(current.Count, HeadSteps + 4);
        int on = 0;
        for (int i = 0; i < n; i++)
        {
            var c = candidate[i].Pos;
            for (int j = 0; j < m; j++)
            {
                var r = current[j].Pos;
                if (Math.Abs(r.X - c.X) <= 1 && Math.Abs(r.Y - c.Y) <= 1) { on++; break; }
            }
        }
        return on * 2 > n;
    }
}

/// <summary>
/// Moves (one path node to the next) the follower got stuck on (Stuck; a NeedsReplan is the path changing as tiles come into
/// view or work gets done, not a failure), remembered for the whole walk, or for every walk of a task that shares one (<see cref="NewGoal"/>). Seen in
/// game (explore down in a cavern, fixture replan_loop): route A got stuck, the replan took route B, and a replan from
/// partway along B scored A cheapest again, so the walk went back to A, round and round, until the 20 s stall watchdog
/// cancelled it, five explore calls in a row. Now:
/// <list type="bullet">
/// <item>a failed move costs <see cref="Penalty"/> more in later plans (<see cref="PathOptions.AvoidMoves"/>: about as
/// much as a long detour, so another route is taken where there is one), and after <see cref="ExcludeAfter"/> failures it
/// is never planned again. Moves to the same stand from a tile next to the failed one's start count as the same move (a
/// stuck jump or fall leaves the player a tile aside, and the replan tried "the same" move from there);</item>
/// <item>a stand that moves from <see cref="ExcludeAfter"/> different starts failed to reach costs <see cref="Penalty"/>
/// to enter whatever the move (<see cref="PathOptions.AvoidStands"/>), and is never planned after one more (seen in the
/// fixture: falls into the same narrow gap from five different tiles);</item>
/// <item>a failed hook move (Hook / HookHang) rules the tile it latches out for the rest of the walk
/// (<see cref="PathOptions.AvoidLatches"/>), and after <see cref="HookGiveUp"/> failed hook moves the walk plans without
/// the hook (<see cref="HooksOff"/>: walk, dig, build instead). A failed hook move never ends the walk by itself
/// ("again"): seen in game, a move_to hanging at (4001,2147) failed four throws from four hangs and stands, and
/// another threw at (4404,1390) 19 times over two move_to calls, visibly flailing;</item>
/// <item>give up at once, with the moves and why they failed (<see cref="Summary"/>), when a move fails again without the
/// walk getting <see cref="ProgressTiles"/> closer to the goal since its last failure (the plans went round to it again:
/// A, B, A), when a stand is failed to reach <see cref="StandGiveUp"/> times without such progress, or after
/// <see cref="MaxFailures"/> failed moves without it.</item>
/// </list>
/// </summary>
public sealed class FailedMoves
{
    public const float Penalty = 150f;
    /// <summary>Moves from within this many tiles of a failed move's start to its stand count as that move.</summary>
    public const int FromRadius = 1;
    public const int ExcludeAfter = 2, StandGiveUp = 3, MaxFailures = 5, ProgressTiles = 3, MaxTracked = 64;

    private readonly Dictionary<(TilePoint From, TilePoint To), (int Count, MoveKind Kind, string Why, int Epoch)> _moves = new();
    private readonly Dictionary<TilePoint, (int Count, int SinceProgress, int Epoch)> _stands = new();
    private readonly Dictionary<TilePoint, int> _latches = new();
    private int _hookFailures;
    /// <summary>Failed hook moves after which the walk plans without the hook.</summary>
    public const int HookGiveUp = 2;

    /// <summary>Hook moves failed <see cref="HookGiveUp"/> times this walk: plan without the hook from now on.</summary>
    public bool HooksOff => _hookFailures >= HookGiveUp;
    private int _best = int.MaxValue, _sinceProgress, _epoch;

    public int Count => _moves.Count;

    /// <summary>The planner's move penalties: (from, to) → extra cost, infinite = never. Null when none.</summary>
    public IReadOnlyDictionary<(TilePoint From, TilePoint To), float>? Penalties()
    {
        if (_moves.Count == 0) return null;
        var d = new Dictionary<(TilePoint From, TilePoint To), float>(_moves.Count * 9);
        foreach (var (k, v) in _moves)
        {
            float pen = v.Count >= ExcludeAfter ? float.PositiveInfinity : v.Count * Penalty;
            for (int dy = -FromRadius; dy <= FromRadius; dy++)
                for (int dx = -FromRadius; dx <= FromRadius; dx++)
                {
                    var key = (new TilePoint(k.From.X + dx, k.From.Y + dy), k.To);
                    if (!d.TryGetValue(key, out float old) || old < pen) d[key] = pen;
                }
        }
        return d;
    }

    /// <summary>Tiles failed hook moves latched (the planner's <see cref="PathOptions.AvoidLatches"/>; a copy). Null when none.</summary>
    public IReadOnlySet<TilePoint>? BadLatches() => _latches.Count == 0 ? null : new HashSet<TilePoint>(_latches.Keys);

    /// <summary>The planner's stand penalties: stand → extra cost of any move into it, infinite = never. Null when none.</summary>
    public IReadOnlyDictionary<TilePoint, float>? StandPenalties()
    {
        Dictionary<TilePoint, float>? d = null;
        foreach (var (t, v) in _stands)
        {
            if (v.Count < ExcludeAfter) continue;
            (d ??= new())[t] = v.Count > ExcludeAfter ? float.PositiveInfinity : Penalty;
        }
        return d;
    }

    /// <summary>A walk to another goal starts with this memory (a task's later walk): the failed moves stay avoided, the
    /// give-up counts start afresh.</summary>
    public void NewGoal()
    {
        _hookFailures = 0; // a new leg may try the hook again (the failed latches stay avoided)
        _best = int.MaxValue;
        _sinceProgress = 0;
        _epoch++;
    }

    /// <summary>Call on arriving at a plan's end (and with every failure): a new best distance resets the failure run.</summary>
    public void Progress(int distanceToGoal)
    {
        if (_best != int.MaxValue && distanceToGoal > _best - ProgressTiles) return;
        _best = Math.Min(_best, distanceToGoal);
        _sinceProgress = 0;
        _epoch++;
    }

    /// <summary>Record the move <paramref name="from"/> → <paramref name="move"/> failing with <paramref name="why"/>, at
    /// <paramref name="distanceToGoal"/>. True = give up (see the class summary).</summary>
    public bool Record(TilePoint from, PathStep move, string why, int distanceToGoal)
    {
        Progress(distanceToGoal);
        bool hookMove = move.Kind is MoveKind.Hook or MoveKind.HookHang;
        if (hookMove)
        {
            _hookFailures++;
            if (move.WorkTile is { } latch && (_latches.ContainsKey(latch) || _latches.Count < MaxTracked))
                _latches[latch] = _latches.GetValueOrDefault(latch) + 1;
        }
        var key = (from, move.Pos);
        bool again = false;
        if (_moves.TryGetValue(key, out var old))
        {
            again = old.Epoch == _epoch;
            _moves[key] = (old.Count + 1, move.Kind, why, _epoch);
        }
        else if (_moves.Count < MaxTracked) _moves[key] = (1, move.Kind, why, _epoch);
        if (_stands.TryGetValue(move.Pos, out var st))
        {
            int since = st.Epoch == _epoch ? st.SinceProgress + 1 : 1;
            _stands[move.Pos] = (st.Count + (old.Count == 0 ? 1 : 0), since, _epoch);
            if (since >= StandGiveUp) again = true;
        }
        else if (_stands.Count < MaxTracked) _stands[move.Pos] = (1, 1, _epoch);
        // (A hook move failing again is handled by AvoidLatches / HooksOff: the next plans go without it.)
        return ++_sinceProgress >= MaxFailures || (again && !hookMove);
    }

    /// <summary>"Jump (3,4)->(6,2) failed 2x (stuck at Jump (6, 2)); …", worst first.</summary>
    public string Summary(int max = 4) => string.Join("; ", _moves.OrderByDescending(m => m.Value.Count).ThenByDescending(m => m.Value.Epoch)
        .Take(max).Select(m => $"{m.Value.Kind} {m.Key.From}->{m.Key.To} failed {m.Value.Count}x ({m.Value.Why})"));

    /// <summary>The failing move of a follower that stopped: from where the step began to the first step at or after the
    /// current one that moves the body (a dig or door step works from the node before it).</summary>
    public static (TilePoint From, PathStep Move)? Of(TilePoint? from, IEnumerable<PathStep> remaining)
    {
        if (from is not { } f) return null;
        foreach (var s in remaining)
            if (s.Kind is not (MoveKind.Dig or MoveKind.OpenDoor or MoveKind.CloseDoor)) return (f, s);
        return null;
    }
}
