using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Nav;

/// <summary>A known rope column worth walking to: stand at <see cref="Stand"/> (the rope grabbable there), ride it
/// (<see cref="Ride"/>, <see cref="RopeExpress"/>), then go on to the goal. <see cref="Cost"/>: the estimate it won with.</summary>
public sealed record RopeWaypoint(TilePoint Stand, ExpressRide Ride, double Cost);

/// <summary>
/// Long trips and known rope shafts (pure, incremental): move_to's planner sees one window (<see cref="PlanJob.MaxWidth"/>
/// x <see cref="PlanJob.MaxHeight"/>) at a time and picks each partial target by straight-line distance to the goal, and
/// <see cref="RopeExpress"/> only starts from a stand beside the rope. Seen in game: move_to from town to the bottom of a
/// known roped shaft 780 rows down and 340 tiles west went down a messy older shaft instead (closer in a straight line
/// from the windows it planned in), took ~10 minutes, failed "stuck at Fall" and used up the platforms. Before such a
/// trip this scans the known map (the grid it is given: fair vision, tiles the player has seen) for rope columns between
/// the player and the goal and picks the one whose ride ends nearest the goal for the least detour; the walk then
/// heads for its stand first (<see cref="Best"/>) and rides it there.
/// <list type="bullet">
/// <item>Only trips at least <see cref="RopeExpress.MinGoalRows"/> rows up or down whose goal lies beyond one planning
/// window (<see cref="Wanted"/>).</item>
/// <item>Columns from <see cref="SideMargin"/> left of the leftmost to right of the rightmost of player and goal, rows
/// between them (plus <see cref="RowMargin"/>), sampled every <see cref="RowStride"/> rows: a rope at least
/// <see cref="RopeExpress.MinGain"/> long can't be missed. A rope found is followed up and down to its ends.</item>
/// <item>A stand within reach of the rope's top (going down) or bottom (going up) the express can start from
/// (<see cref="RopeExpress.Pick"/>, which also checks the whole ride is open and known and finds the exit).</item>
/// <item>Cost: straight distance to the stand, <see cref="RideCost"/> per row ridden, straight distance from the exit to
/// the goal. Taken when it is at most <see cref="MaxDetour"/> x the straight distance plus <see cref="DetourSlack"/>
/// (a rope ride is quick and never gets stuck in a messy shaft, but not worth any detour).</item>
/// </list>
/// <see cref="Step"/> reads at most a time budget's worth of tiles per call (main thread: live fair-vision reads).
/// </summary>
public sealed class RopeShaftScan
{
    public const int SideMargin = 48, RowMargin = 24, RowStride = 6, MaxColumns = 1200, MaxRopeRows = RopeExpress.MaxRows;
    public const double RideCost = 0.4, MaxDetour = 1.25, DetourSlack = 32;

    private readonly TilePoint _here, _goal;
    private readonly int _safeFall, _x0, _x1, _y0, _y1;
    private int _x, _y;
    private readonly List<(int Col, int Top, int Bottom)> _ropes = new();
    private readonly HashSet<(int, int)> _seen = new();
    private int _evaluated;

    /// <summary>The waypoint to walk to (null: none worth it). Valid once <see cref="Done"/>.</summary>
    public RopeWaypoint? Best { get; private set; }
    public bool Done { get; private set; }
    /// <summary>Rope columns found (for reports and tests).</summary>
    public int RopesFound => _ropes.Count;
    /// <summary>Tiles read so far.</summary>
    public long Reads { get; private set; }

    /// <summary>A trip worth scanning for: far up or down and beyond one planning window.</summary>
    public static bool Wanted(TilePoint here, TilePoint goal) =>
        Math.Abs(goal.Y - here.Y) >= RopeExpress.MinGoalRows && TrailTravel.BeyondWindow(here, goal);

    /// <summary>Rides not to choose (column, exit): rides this walk took already or that failed recently
    /// (<see cref="RopeRideMemory"/>). Seen in play: the same ride (column 4137 to (4136,1668)) was chosen nine times in
    /// eleven minutes, each time walking back up to its stand.</summary>
    public Func<int, TilePoint, bool>? Skip { get; init; }
    /// <summary>Rope carried: rides may cross gaps they fill (<see cref="RopeExpress.Pick"/>).</summary>
    public int Ropes { get; init; }

    public RopeShaftScan(TilePoint here, TilePoint goal, int safeFall)
    {
        _here = here;
        _goal = goal;
        _safeFall = safeFall;
        _x0 = Math.Min(here.X, goal.X) - SideMargin;
        _x1 = Math.Max(here.X, goal.X) + SideMargin;
        if (_x1 - _x0 + 1 > MaxColumns)
        {
            // Too wide: the columns nearest the goal (where a shaft down to it would be).
            int mid = goal.X;
            _x0 = Math.Max(_x0, mid - MaxColumns / 2);
            _x1 = _x0 + MaxColumns - 1;
        }
        _y0 = Math.Min(here.Y, goal.Y) - RowMargin;
        _y1 = Math.Max(here.Y, goal.Y) + RowMargin;
        _x = _x0;
        _y = _y0;
    }

    /// <summary>Scan on for at most <paramref name="maxMs"/> (checked every 256 reads); true once done.</summary>
    public bool Step(ITileGrid g, double maxMs = 2.0)
    {
        if (Done) return true;
        long deadline = double.IsFinite(maxMs)
            ? System.Diagnostics.Stopwatch.GetTimestamp() + (long)(maxMs * System.Diagnostics.Stopwatch.Frequency / 1000)
            : long.MaxValue;
        int n = 0;
        while (_x <= _x1)
        {
            if ((++n & 255) == 0 && System.Diagnostics.Stopwatch.GetTimestamp() > deadline) return false;
            Reads++;
            if (!_seen.Contains((_x, _y)) && g.Get(_x, _y).Rope) Follow(g, _x, _y);
            _y += RowStride;
            if (_y > _y1)
            {
                _y = _y0;
                _x++;
            }
        }
        // Evaluate the ropes found (a few per call: each Pick walks the ride).
        while (_evaluated < _ropes.Count)
        {
            if (System.Diagnostics.Stopwatch.GetTimestamp() > deadline) return false;
            Evaluate(g, _ropes[_evaluated++]);
        }
        Done = true;
        return true;
    }

    private void Follow(ITileGrid g, int col, int row)
    {
        int top = row, bottom = row;
        while (row - top < MaxRopeRows && g.Get(col, top - 1).Rope) top--;
        while (bottom - row < MaxRopeRows && g.Get(col, bottom + 1).Rope) bottom++;
        Reads += bottom - top + 2;
        for (int y = top; y <= bottom; y++) _seen.Add((col, y));
        if (bottom - top + 1 >= RopeExpress.MinGain) _ropes.Add((col, top, bottom));
    }

    private void Evaluate(ITileGrid g, (int Col, int Top, int Bottom) rope)
    {
        bool down = _goal.Y > _here.Y;
        // Stands the rope can be grabbed from (RopeExpress.Pick: rope in the rows feet-3..feet of a column beside or in
        // the body): at its top going down, at its bottom going up.
        int end = down ? rope.Top : rope.Bottom;
        double straight = Euclid(_here, _goal);
        for (int y = end - 1; y <= end + 6; y++)
            for (int x = rope.Col - 2; x <= rope.Col + 1; x++)
            {
                var s = new TilePoint(x, y);
                if (!Pathfinder.CanStand(g, s)) continue;
                if (RopeExpress.Pick(g, s, _goal, _safeFall, Ropes) is not { } ride) continue;
                double cost = Euclid(_here, s) + RideCost * ride.Rows + Euclid(ride.Exit, _goal);
                if (cost > MaxDetour * straight + DetourSlack) continue;
                // Riding must get much closer than walking there does: the exit nearer the goal than the stand.
                if (Euclid(ride.Exit, _goal) > Euclid(s, _goal) - RopeExpress.MinGain) continue;
                // ... and much closer than the player is now. Seen in play: standing at the exit of a ride (or below it),
                // the scan picked that same ride again (the walk back up to its stand fitted the detour allowance), ride
                // after ride, nine times in eleven minutes.
                if (Euclid(ride.Exit, _goal) > straight - RopeExpress.MinGain) continue;
                if (Skip != null && Skip(ride.Col, ride.Exit)) continue;
                if (Best == null || cost < Best.Cost) Best = new RopeWaypoint(s, ride, cost);
            }
    }

    private static double Euclid(TilePoint a, TilePoint b) =>
        Math.Sqrt((double)(a.X - b.X) * (a.X - b.X) + (double)(a.Y - b.Y) * (a.Y - b.Y));
}

/// <summary>
/// Rope rides that failed lately (column + exit), across move_to calls: a ride that failed is not chosen again by the
/// shaft scan or the express for <see cref="ForgetAfterTicks"/> (the LLM's next move_to toward the same goal used to start
/// with the same scan, pick the same ride and fail the same way). Ticks are game ticks (the caller's clock).
/// </summary>
public sealed class RopeRideMemory
{
    public const long ForgetAfterTicks = 60 * 60 * 10; // 10 minutes
    public const int MaxEntries = 64;
    private readonly Dictionary<(int Col, TilePoint Exit), (long Tick, int Count)> _failed = new();

    /// <summary>The world's memory (the mod: one per session, cleared on entering a world).</summary>
    public static RopeRideMemory Current { get; set; } = new();

    public void Failed(int col, TilePoint exit, long now)
    {
        if (_failed.Count >= MaxEntries)
            foreach (var old in _failed.Where(e => now - e.Value.Tick > ForgetAfterTicks).Select(e => e.Key).ToList())
                _failed.Remove(old);
        if (_failed.Count >= MaxEntries) _failed.Remove(_failed.MinBy(e => e.Value.Tick).Key);
        _failed[(col, exit)] = (now, _failed.TryGetValue((col, exit), out var v) ? v.Count + 1 : 1);
    }

    /// <summary>The ride (column, exit within a tile) failed within <see cref="ForgetAfterTicks"/>.</summary>
    public bool RecentlyFailed(int col, TilePoint exit, long now)
    {
        foreach (var ((c, e), v) in _failed)
            if (c == col && Math.Abs(e.X - exit.X) <= 1 && Math.Abs(e.Y - exit.Y) <= 2 && now - v.Tick <= ForgetAfterTicks) return true;
        return false;
    }

    public void Clear() => _failed.Clear();
}
