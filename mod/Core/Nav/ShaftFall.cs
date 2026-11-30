using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Nav;

/// <summary>A fall down an open column (a hellevator) caught by a rope segment near its bottom (or ending in liquid):
/// the body drops in columns <see cref="Col"/>/Col+1 from the stand row and holds Up while its grab row passes rope rows
/// <see cref="RopeTop"/>..<see cref="RopeBottom"/> in <see cref="RopeCol"/> (grabbing a rope ends the fall: no fall
/// damage). <see cref="LandFeet"/>: the feet row of the floor (or liquid) under it.</summary>
public sealed record ShaftFallPlan(int Col, int RopeCol, int RopeTop, int RopeBottom, int LandFeet, bool WaterLanding, int Rows,
    IReadOnlyList<int>? PlatformRows = null);

/// <summary>
/// move_to's hellevator fall: a goal far below, straight down an open column the player knows (seen or on the map,
/// e.g. a column dug with dig_column), longer than a safe fall, with a rope segment near its bottom to catch onto
/// (wiki Guide:Hellevator: "a line of Rope to catch on") or water/honey to land in. The planner's window
/// (<see cref="PlanJob.MaxHeight"/> rows) can't judge a 500-row fall, so without this it built platforms down the shaft.
/// <list type="bullet">
/// <item>The column: the body's own columns or up to <see cref="MaxAside"/> columns aside (walked into at the stand's row), every cell open
/// air or platforms (dropped through holding Down, <see cref="WantsDown"/>), nothing unseen, down to the landing.</item>
/// <item>The rope: the lowest segment (at least <see cref="MinRopeRows"/> rows) in either body column whose bottom is
/// within a safe fall of the landing; ropes higher up (a cave crossing) are fallen past without Up.</item>
/// <item>The goal must lie at or below the rope's top and within a few columns of the column.</item>
/// </list>
/// </summary>
public static class ShaftFall
{
    public const int MinGoalRows = 60, MinRopeRows = 3, MaxRows = 3000, MaxAside = 3;

    private static bool Open(TileInfo t) => t.Kind == TileKind.Air; // rope and plants are Air too
    /// <summary>Open, or a platform the falling body passes holding Down.</summary>
    private static bool Passable(TileInfo t) => t.Kind is TileKind.Air or TileKind.Platform;

    private static bool BodyOpen(ITileGrid g, int x, int y)
    {
        for (int r = y - 2; r <= y; r++)
            if (!Open(g.Get(x, r)) || !Open(g.Get(x + 1, r))) return false;
        return true;
    }

    private static bool IsLiquid(TileKind k) => k is TileKind.Water or TileKind.Honey or TileKind.Lava;

    public static ShaftFallPlan? Pick(ITileGrid g, TilePoint here, TilePoint goal, int safeFall) => Pick(g, here, goal, safeFall, out _);

    /// <param name="why">No plan: why not, for the column nearest the stand that has an open way down (else "").</param>
    public static ShaftFallPlan? Pick(ITileGrid g, TilePoint here, TilePoint goal, int safeFall, out string why)
    {
        why = "";
        if (goal.Y - here.Y < MinGoalRows) return null;
        ShaftFallPlan? best = null;
        foreach (int cx in Enumerable.Range(-MaxAside, 2 * MaxAside + 1).OrderBy(Math.Abs).Select(d => here.X + d))
        {
            if (Math.Abs(goal.X - cx) > 4) continue;
            // Walked into at the stand's row.
            int step = Math.Sign(cx - here.X);
            bool reach = true;
            for (int x = here.X + step; step != 0 && reach && x != cx + step; x += step) reach = BodyOpen(g, x, here.Y);
            if (!reach) continue;
            var plan = Scan(g, cx, here.Y, goal, safeFall, out string w);
            if (plan == null && why == "" && w != "") why = $"column {cx}: {w}";
            if (plan != null && (best == null || Math.Abs(cx - here.X) < Math.Abs(best.Col - here.X))) best = plan;
            if (best != null && best.Col == here.X) break;
        }
        return best;
    }

    /// <summary>The open column (a dug shaft: air, platforms, rope, films) at least <see cref="MinGoalRows"/> rows deep
    /// straight below the stand or up to <see cref="MaxAside"/> columns aside, whether or not anything catches a fall in
    /// it: walks never build platforms or blocks inside it (<see cref="PathOptions.NoBuild"/>). Null: none known.</summary>
    public static TileRect? OpenColumn(ITileGrid g, TilePoint here)
    {
        foreach (int cx in Enumerable.Range(-MaxAside, 2 * MaxAside + 1).OrderBy(Math.Abs).Select(d => here.X + d))
        {
            int y = here.Y;
            while (y - here.Y < MaxRows)
            {
                var a = g.Get(cx, y + 1);
                var b = g.Get(cx + 1, y + 1);
                bool open(TileInfo t) => t.Kind is TileKind.Air or TileKind.Platform or TileKind.Water or TileKind.Honey;
                if (!open(a) || !open(b)) break;
                y++;
            }
            if (y - here.Y >= MinGoalRows) return new TileRect(cx, here.Y - 2, cx + 1, y);
        }
        return null;
    }

    private static ShaftFallPlan? Scan(ITileGrid g, int cx, int y0, TilePoint goal, int safeFall, out string why)
    {
        why = "";
        if (!BodyOpen(g, cx, y0 + 1)) return null;
        var segs = new List<(int Col, int Top, int Bottom)>();
        var open = new int[2];
        List<int>? platforms = null;
        int y = y0;
        bool water = false;
        for (int n = 0; n < MaxRows; n++)
        {
            int next = y + 1;
            var a = g.Get(cx, next);
            var b = g.Get(cx + 1, next);
            if (a.Kind == TileKind.Unknown || b.Kind == TileKind.Unknown) { why = $"unseen cell at row {next}"; return null; }
            if (a.Kind == TileKind.Lava || b.Kind == TileKind.Lava) { why = $"lava at row {next}"; return null; }
            if (IsLiquid(a.Kind) || IsLiquid(b.Kind))
            {
                // A pool (2+ rows of liquid on a floor) catches the fall; a film or water falling down the column
                // (drained from a pocket above) doesn't: scan on through it.
                int d = 0;
                while (d < 8 && (IsLiquid(g.Get(cx, next + d).Kind) || IsLiquid(g.Get(cx + 1, next + d).Kind))) d++;
                var below = g.Get(cx, next + d);
                var below2 = g.Get(cx + 1, next + d);
                if (d >= 2 && (below.IsStandable || below2.IsStandable)) { water = true; break; }
                if (below.Kind == TileKind.Unknown || below2.Kind == TileKind.Unknown) { why = $"unseen cell under the water at row {next + d}"; return null; }
                if (below.IsStandable || below2.IsStandable) { y = next + d - 1; break; } // a shallow puddle on the floor: a floor landing
                y = next + d - 1;
                continue;
            }
            if (!Passable(a) || !Passable(b) || (a.Kind == TileKind.Platform && b.Kind == TileKind.Platform && next > goal.Y)) break; // the floor
            if (a.Kind == TileKind.Platform || b.Kind == TileKind.Platform) (platforms ??= new()).Add(next);
            y = next;
            for (int i = 0; i < 2; i++)
            {
                bool isRope = g.Get(cx + i, y).Rope;
                if (isRope && open[i] == 0) open[i] = y;
                if (!isRope && open[i] != 0) { segs.Add((cx + i, open[i], y - 1)); open[i] = 0; }
            }
        }
        for (int i = 0; i < 2; i++) if (open[i] != 0) segs.Add((cx + i, open[i], y));
        int land = y, rows = land - y0;
        if (rows <= safeFall) return null;
        why = $"lands at row {land} ({rows} rows)";
        var rope = segs.Where(s => s.Bottom - s.Top + 1 >= MinRopeRows && land - s.Bottom <= safeFall)
            .OrderByDescending(s => s.Bottom).FirstOrDefault();
        if (rope == default && !water) { why += $" with no rope ({MinRopeRows}+ rows) ending within {safeFall} rows above it and no water"; return null; }
        // A rope already hangs in the column from the stand's height (an old roped shaft): ride it (Climb / the
        // express), don't fall past it holding Down for platforms (Down grabs it; seen in the engine's tangled
        // shafts: the fall hung on a higher rope and stalled, "falling down the shaft").
        if (segs.Any(s => s != rope && s.Top <= y0 + 3)) { why += ": a rope hangs in the column from here (ride it)"; return null; }
        int ropeTop = rope == default ? land : rope.Top;
        if (goal.Y < ropeTop - 3) { why += ": the goal is above the rope"; return null; } // the planner's business
        return new ShaftFallPlan(cx, rope == default ? cx : rope.Col, ropeTop, rope == default ? land : rope.Bottom, land, water, rows, platforms);
    }

    /// <summary>Left/right to bring the hitbox's left edge to <paramref name="targetX"/> (tiles) and stop there: a wanted
    /// speed proportional to the distance (at most 0.1 tiles/tick), pressed toward when slower, against when faster.</summary>
    public static (bool Left, bool Right) Steer(PlayerKinematics k, float targetX)
    {
        float want = Math.Clamp((targetX - k.X) * 0.15f, -0.1f, 0.1f);
        if (k.VelX < want - 0.015f) return (false, true);
        if (k.VelX > want + 0.015f) return (true, false);
        return (false, false);
    }

    /// <summary>A platform left in the column (a stop someone placed) is within 3 rows under the feet: hold Down to drop
    /// through it, except over the catching rope.</summary>
    public static bool WantsDown(ShaftFallPlan plan, PlayerKinematics k, ITileGrid g)
    {
        if (plan.PlatformRows is not { Count: > 0 } rows) return false;
        int feet = (int)MathF.Floor(k.Y);
        if (!rows.Any(r => r > feet && r <= feet + 3)) return false;
        // Not over the catching rope (Up is wanted there). A rope higher up caught by Down only slides the body down it
        // (vanilla), off its end and on through the platform.
        int grab = RopeClimb.GrabRow(k);
        return !(grab >= plan.RopeTop - 1 && grab <= plan.RopeBottom);
    }

    /// <summary>The grab row (hitbox top - 8 px) passes the rope: hold Up.</summary>
    public static bool WantsUp(ShaftFallPlan plan, PlayerKinematics k)
    {
        if (plan.RopeTop >= plan.LandFeet && plan.WaterLanding) return false;
        int grab = RopeClimb.GrabRow(k);
        return grab >= plan.RopeTop - 1 && grab <= plan.RopeBottom;
    }
}
