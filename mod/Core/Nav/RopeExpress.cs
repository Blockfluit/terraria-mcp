using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Nav;

/// <summary>A long ride along a rope column (<see cref="RopeExpress.Pick"/>): grab the rope in column
/// <see cref="Col"/> with the body at <see cref="Hang"/>, ride to <see cref="HangFeet"/>, get off at <see cref="Exit"/>.</summary>
public sealed record ExpressRide(int Col, int Hang, int HangFeet, TilePoint Exit, int Rows);

/// <summary>
/// move_to's main-shaft express: a goal far above or below whose way runs along a rope column (a main shaft lined with
/// rope, see dig_shaft) is ridden in one go, however long the rope, instead of plan by plan. The planner's window is
/// <see cref="PlanJob.MaxHeight"/> rows tall, so a 1700-row trip would otherwise be a dozen partial plans, each ending
/// at a stand in the shaft (with a platform stop every few dozen rows) and grabbing the rope again.
/// <list type="bullet">
/// <item>The rope must be grabbable from where the player stands (the pathfinder's Climb rules: a rope column in or
/// beside the body, the hanging body within a step), and every cell the hanging body passes known and open: no block,
/// hazard, liquid or unseen cell (fair: the shaft is on the map because the player dug or rode it).</item>
/// <item>The exit is the stand along the rope nearest the goal's row: under the hanging body (a platform stop, the
/// shaft's floor), level with the hanging feet up to <see cref="RopeRide.MaxSide"/> columns over (a side tunnel), or a
/// safe fall below the rope's bottom.</item>
/// <item>Only worth it when the exit is at least <see cref="MinGain"/> rows closer to the goal's row; nearer goals are
/// left to the planner (its Climb step covers ropes inside one window).</item>
/// </list>
/// Pure: reads the grid it is given (the mod: the live fair-vision grid).
/// </summary>
public static class RopeExpress
{
    public const int MinGain = 60, MaxRows = 4000;
    /// <summary>Goals at least this many rows away are worth looking for a rope ride to.</summary>
    public const int MinGoalRows = 100;

    private static bool Open(ITileGrid g, int x, int y)
    {
        var t = g.Get(x, y);
        return t.Kind is TileKind.Air or TileKind.Platform;
    }

    /// <summary>The body at (x, y) can hang / move there: every cell air (rope, plants...) or a platform.</summary>
    public static bool BodyOpen(ITileGrid g, int x, int y)
    {
        for (int r = y - 2; r <= y; r++)
            if (!Open(g, x, r) || !Open(g, x + 1, r)) return false;
        return true;
    }

    private static bool Supported(ITileGrid g, int x, int y) => g.Get(x, y + 1).IsStandable || g.Get(x + 1, y + 1).IsStandable;

    /// <param name="safeFall">Rows the player falls without damage (off the rope's bottom).</param>
    /// <param name="ropes">Rope carried: gaps of plain air up to <see cref="RopeRide.MaxRepairGap"/> rows are crossed (the
    /// ride fills them, <see cref="RopeRide.RopeItems"/>).</param>
    public static ExpressRide? Pick(ITileGrid g, TilePoint here, TilePoint goal, int safeFall, int ropes = 0)
    {
        if (Math.Abs(goal.Y - here.Y) < MinGoalRows) return null;
        int dir = Math.Sign(goal.Y - here.Y);
        ExpressRide? best = null;
        for (int col = here.X - 1; col <= here.X + 2; col++)
        {
            // Grabbable from here: rope at the grab row (feet - 3), or starting a little lower beside the stand (walked
            // off holding Down, the grab row meets it on the way down), down to the row under the feet (a rope that
            // starts in the shaft's mouth below the floor, as dig_shaft hangs it: the planner's Climb grabs such a rope,
            // the express never did: in the fixture's chamber over a 220-row roped shaft no ride was found).
            int probe = int.MinValue;
            for (int r = here.Y - 3; r <= here.Y + 1; r++)
                if (g.Get(col, r).Rope) { probe = r; break; }
            if (probe == int.MinValue) continue;
            int rt = probe, rb = probe;
            while (here.Y - rt < MaxRows && g.Get(col, rt - 1).Rope) rt--;
            while (rb - here.Y < MaxRows && g.Get(col, rb + 1).Rope) rb++;
            int c0 = col;
            // Short gaps slid across; longer ones of plain air filled on the way with rope carried.
            Func<int, bool>? fill = ropes > 0 ? r => g.Get(c0, r) is { Kind: TileKind.Air, Rope: false, Occupied: false, Web: false } : null;
            if (dir > 0) rb = RopeRide.BottomAcrossGaps(r => g.Get(c0, r).Rope, rb, MaxRows, fill, ropes);
            else if (fill != null) rt = RopeRide.TopAcrossGaps(r => g.Get(c0, r).Rope, rt, fill, ropes, MaxRows);
            for (int h = col - 1; h <= col; h++)
            {
                if (Math.Abs(h - here.X) > 2 || !BodyOpen(g, h, here.Y)) continue;
                if (h - here.X == 2 * Math.Sign(h - here.X) && !BodyOpen(g, here.X + Math.Sign(h - here.X), here.Y)) continue;
                if (h == col && g.Get(col + 1, probe).Rope) continue; // RopeRide.RopeColumn would read col + 1
                // The rope starts below the grab row: grabbed only by falling onto it, never from a floor under the hang.
                if (probe > here.Y - 3 && Supported(g, h, here.Y)) continue;
                // No floor under the hanging body and a miss is fatal: the centre must reach the rope's column before the
                // body leaves the edge (a little steering in the air allowed).
                if (!Supported(g, h, here.Y) && RopeRide.DropRows(g, h, here.Y, safeFall) > safeFall)
                {
                    int y1 = here.Y + 1;
                    if (!RopeRide.CentreReachesRopeBeforeEdge(c => g.Get(c, y1).IsStandable, here.X + 0.15f, RopeRide.HangLeft(col, h), col)) continue;
                }
                var r = Scan(g, here, goal, dir, col, h, rt, rb, safeFall);
                if (r != null && (best == null || Math.Abs(r.Exit.Y - goal.Y) < Math.Abs(best.Exit.Y - goal.Y))) best = r;
            }
        }
        if (best == null || Math.Abs(here.Y - goal.Y) - Math.Abs(best.Exit.Y - goal.Y) < MinGain) return null;
        return best;
    }

    private static ExpressRide? Scan(ITileGrid g, TilePoint here, TilePoint goal, int dir, int col, int h, int rt, int rb, int safeFall)
    {
        int top = rt + 3, bot = rb + 3; // hang feet rows with the grab row on rope
        ExpressRide? best = null;
        int bestD = int.MaxValue;
        void Consider(int hangFeet, TilePoint exit)
        {
            int d = Math.Abs(exit.Y - goal.Y) * 4 + Math.Abs(exit.X - goal.X);
            if (d >= bestD) return;
            bestD = d;
            best = new ExpressRide(col, h, hangFeet, exit, Math.Abs(hangFeet - here.Y));
        }
        int f = here.Y;
        for (int n = 0; n < MaxRows; n++)
        {
            int next = f + dir;
            // (Going down from a stand over a rope that starts lower, the first rows are the fall to the grab.)
            if ((dir < 0 && next < top - 1) || next > bot || !BodyOpen(g, h, next)) break;
            if (next < top - 1) { f = next; continue; }
            f = next;
            if (Supported(g, h, f)) Consider(f, new TilePoint(h, f));
            for (int s = -1; s <= 1; s += 2)
                for (int d = 1; d <= RopeRide.MaxSide; d++)
                {
                    int tx = h + s * d;
                    if (!BodyOpen(g, tx, f)) break;
                    if (Supported(g, tx, f)) Consider(Math.Max(f, top), new TilePoint(tx, f));
                }
        }
        // Off the bottom: a safe fall onto a floor.
        if (dir > 0 && f == bot && !Supported(g, h, bot))
        {
            int y = bot;
            while (y - bot <= safeFall && BodyOpen(g, h, y + 1) && !Supported(g, h, y)) y++;
            if (Supported(g, h, y) && y - bot <= safeFall && !Liquid(g, h, y + 1)) Consider(y, new TilePoint(h, y));
        }
        return best;
    }

    private static bool Liquid(ITileGrid g, int x, int y) =>
        g.Get(x, y).Kind is TileKind.Water or TileKind.Lava or TileKind.Honey || g.Get(x + 1, y).Kind is TileKind.Water or TileKind.Lava or TileKind.Honey;
}
