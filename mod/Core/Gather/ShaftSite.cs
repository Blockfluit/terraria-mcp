using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Gather;

/// <summary>A shaft column <see cref="ShaftSite.Choose"/> looked at and didn't take: its stand and why.
/// Liquid: rejected for water/honey/lava in or next to the shaft (or the stand).</summary>
public sealed record ShaftRejection(TilePoint Stand, string Why, bool Liquid);

/// <summary>
/// <see cref="ShaftSite.Choose"/>'s answer. <see cref="Plan"/>: the shaft chunk to dig (its <see cref="DigPlan.Stand"/>
/// may lie elsewhere: <see cref="Walk"/> = walk there first, a plain move_to; otherwise the stand is at most a flat
/// step or two away and lining the hitbox up does it). Without work, Plan.Stop is the stop under the player's own
/// column (Dark: light it and choose again) and <see cref="Why"/> explains, when set, why no other column was taken.
/// </summary>
public sealed record ShaftChoice(DigPlan Plan, bool Walk, string? Why, IReadOnlyList<ShaftRejection> Rejected)
{
    /// <summary>A sidestep (<see cref="ShaftSite.Sidestep"/>): <see cref="Plan"/>'s tiles are a short tunnel at the
    /// body's height, dug from where the player stands; then walk into it to this stand and choose again (its shaft
    /// was checked clean).</summary>
    public TilePoint? SidestepTo { get; init; }
}

/// <summary>
/// Where to dig a shaft down. Seen in game (surface jungle): explore down failed at once with "liquid below at
/// (5803,615) would flood the hole" and explore_caves failed 15 times in a row with the same message, without moving:
/// the planner only ever tried the body column and the two next to it. A player digs a few tiles to the side, or
/// walks a bit and digs there, keeping a wall between the shaft and the water.
/// <list type="bullet">
/// <item>Candidates: the player's column, then columns 1, 2, … <see cref="Reach"/> tiles to either side (closest
/// first, left before right), each at the stand a walk along the ground reaches (<see cref="WalkChain"/>: a step of at
/// most <see cref="StepUp"/> up / <see cref="StepDown"/> down per column, the body fits, nothing Unknown).</item>
/// <item>A column is good when its shaft, planned <c>lookRows</c> deep (<see cref="DigPlanner.ShaftDown"/>), digs
/// something and meets no liquid or lava in it, beside it or under it, and the stand itself is dry (body and the
/// columns beside it). An Unknown tile the look stops at that touches known liquid counts as liquid (the rest of the
/// pond, not yet in view: seen in a test, a shaft one column from the visible water's edge hit it). DigPlanner already demands a dry tile on both sides of every dug row, so a shaft right beside
/// a pond keeps a 1-tile wall to it (the wall is never dug). A shaft whose deeper rows hit something else (too hard,
/// protected, an unsafe drop) is only taken when no clean one exists.</item>
/// <item><c>blocked</c>: stands that already failed (walk or dig; <see cref="ExploreMemory.ShaftBlocked"/>), never
/// picked again, so a repeated call doesn't repeat the same failed descent.</item>
/// <item>Nothing good in reach: no work, and <see cref="ShaftChoice.Why"/> names the nearest column rejected for
/// something other than liquid (or says that every column had liquid).</item>
/// </list>
/// Pure logic over the fair-vision grid; the player only walks to and digs what it can see.
/// </summary>
public static class ShaftSite
{
    public const int Reach = 20, LookRows = 12, StepUp = 3, StepDown = 4;

    /// <summary>When no column within <see cref="Reach"/> works (and none is a fallback), walkable columns up to this far
    /// are tried too: a cave floor over a wide flooded cavern (seen in play, fixture drown_shaft_flood: every column
    /// within 20 tiles had the pool under it).</summary>
    public const int FarReach = 40;

    public static ShaftChoice Choose(ITileGrid g, TilePoint here, int chunkRows, int lookRows, int pickPower, int safeFall,
        bool noFallDamage, Func<TilePoint, bool>? blocked = null, int reach = Reach)
    {
        lookRows = Math.Max(chunkRows, lookRows);
        int far = Math.Max(reach, Math.Min(FarReach, 2 * reach));
        var left = WalkChain(g, here, -1, far);
        var right = WalkChain(g, here, 1, far);
        var rejected = new List<ShaftRejection>();
        DigPlan? own = null;
        DigStop? ownLook = null;
        (TilePoint Stand, DigPlan Chunk)? fallback = null;

        for (int d = 0; d <= far; d++)
        {
            if (d == reach + 1)
            {
                // Past the usual reach: only when nothing nearer works at all and every near column had liquid.
                if (fallback != null || !rejected.Any(r => r.Liquid)) break;
                reach = far;
            }
            foreach (int sign in d == 0 ? new[] { 0 } : new[] { -1, 1 })
            {
                TilePoint s;
                if (d == 0) s = here;
                else
                {
                    var chain = sign < 0 ? left : right;
                    if (d > chain.Count)
                    {
                        // Past the end of the walk: one rejection for the first column it can't reach.
                        if (d == chain.Count + 1)
                            rejected.Add(new ShaftRejection(new TilePoint(here.X + sign * d, here.Y), "can't walk there", false));
                        continue;
                    }
                    s = chain[d - 1];
                }

                if (d == 0) own = DigPlanner.ShaftDown(g, s, chunkRows, pickPower, safeFall, noFallDamage);
                if (blocked?.Invoke(s) == true)
                {
                    rejected.Add(new ShaftRejection(s, "a shaft there failed before", false));
                    continue;
                }
                if (WetStand(g, s) is { } wet)
                {
                    rejected.Add(new ShaftRejection(s, $"liquid at {wet} next to the stand", true));
                    continue;
                }
                var look = DigPlanner.ShaftDown(g, s, lookRows, pickPower, safeFall, noFallDamage);
                if (d == 0) ownLook = look.Stop;
                var chunk = d == 0 ? own! : DigPlanner.ShaftDown(g, s, chunkRows, pickPower, safeFall, noFallDamage);
                if (look.Stop is { Kind: DigStopKind.Liquid or DigStopKind.Lava } ls)
                {
                    rejected.Add(new ShaftRejection(s, ls.Describe(pickPower), true));
                    continue;
                }
                if (look.Stop is { Kind: DigStopKind.Dark } dark && LiquidBeside(g, dark.At) is { } wetBy)
                {
                    // The unseen tile the shaft would need touches known water: most likely more of the same pond.
                    rejected.Add(new ShaftRejection(s, $"unseen tile {dark.At} next to liquid at {wetBy}", true));
                    continue;
                }
                if (!chunk.HasWork)
                {
                    // Too dark under the player's own column: the caller lights it and chooses again.
                    if (d == 0 && chunk.Stop?.Kind == DigStopKind.Dark)
                        return new ShaftChoice(chunk, false, null, rejected);
                    rejected.Add(new ShaftRejection(s, chunk.Stop?.Describe(pickPower) ?? "already open below", false));
                    continue;
                }
                if (look.Stop is null or { Kind: DigStopKind.Dark })
                    return new ShaftChoice(chunk, NeedsWalk(g, here, s), null, rejected);
                fallback ??= (s, chunk);
                rejected.Add(new ShaftRejection(s, look.Stop.Describe(pickPower), false));
            }
        }

        // Inside a shaft (no walkable column beside it) with liquid in the way: dig a few columns to the side first.
        if (Sidestep(g, here, chunkRows, lookRows, pickPower, safeFall, noFallDamage, blocked, rejected) is { } side) return side;
        if (fallback is { } fb) return new ShaftChoice(fb.Chunk, NeedsWalk(g, here, fb.Stand), null, rejected);
        // Nothing to dig: the own column's stop when it had no work itself (protected, too hard, dark…: the caller may
        // handle those), else what its deeper look found (null when memory or a wet stand ruled it out); Why says more.
        var stop = own is { HasWork: false } ? own.Stop : ownLook;
        var none = new DigPlan(here, Array.Empty<TilePoint>(), stop);
        return new ShaftChoice(none, false, Explain(rejected, reach), rejected);
    }

    /// <summary>Columns a sidestep tunnel may dig (2..this).</summary>
    public const int SidestepMax = 8;

    /// <summary>
    /// A hellevator meets a lava (or water) pocket beside or under the shaft deep in rock: no column is walkable, so
    /// <see cref="Choose"/>'s walk candidates are all out. A player digs a few tiles sideways, away from it, and goes on
    /// down there. Only when some rejection was for liquid: the nearest stand <c>d</c> = 2..<see cref="SidestepMax"/>
    /// columns over (left first per distance) whose 3-tall tunnel from here (<see cref="DigPlanner.Tunnel"/>: every
    /// tile known, diggable, no liquid above, below or ahead) has no stop, whose stand is dry and whose shaft, looked
    /// <c>lookRows</c> deep, is clean (no liquid, no unseen tile touching liquid, has work). The plan's tiles are the
    /// tunnel; <see cref="ShaftChoice.SidestepTo"/> the stand.
    /// </summary>
    public static ShaftChoice? Sidestep(ITileGrid g, TilePoint here, int chunkRows, int lookRows, int pickPower, int safeFall,
        bool noFallDamage, Func<TilePoint, bool>? blocked, List<ShaftRejection> rejected)
    {
        if (!rejected.Any(r => r.Liquid)) return null;
        if (!Pathfinder.CanStand(g, here)) return null;
        for (int d = 2; d <= SidestepMax; d++)
            foreach (int sign in new[] { -1, 1 })
            {
                var s = new TilePoint(here.X + sign * d, here.Y);
                if (blocked?.Invoke(s) == true) continue;
                var tunnel = DigPlanner.Tunnel(g, here, sign, d, d, pickPower);
                if (tunnel.Stop != null || !tunnel.HasWork) continue;
                // The tunnel must reach s's body columns: d columns from the body's edge.
                int far = sign < 0 ? s.X : s.X + 1;
                if (!tunnel.Tiles.Any(t => t.X == far) && g.Get(far, here.Y).BlocksBody) continue;
                if (!g.Get(s.X, s.Y + 1).IsStandable && !g.Get(s.X + 1, s.Y + 1).IsStandable) continue;
                if (WetStand(g, s) != null) continue;
                var look = DigPlanner.ShaftDown(g, s, lookRows, pickPower, safeFall, noFallDamage);
                if (look.Stop is { Kind: DigStopKind.Liquid or DigStopKind.Lava }) continue;
                if (look.Stop is { Kind: DigStopKind.Dark } dark && LiquidBeside(g, dark.At) != null) continue;
                if (look.Stop is { } other && other.Kind != DigStopKind.Dark) continue;
                if (!DigPlanner.ShaftDown(g, s, chunkRows, pickPower, safeFall, noFallDamage).HasWork) continue;
                return new ShaftChoice(tunnel, false, null, rejected) { SidestepTo = s };
            }
        // No clean shaft within SidestepMax: tunnel on through dry rock (the known part; the rock further out is often
        // unseen: a torch at the tunnel's end lights the next stretch) toward the side where the liquid ends sooner,
        // and look again from its end. Seen in play (fixture drown_shaft_flood): a cave floor over a pool 20 wide,
        // rock on its left; the old rule went toward the nearest liquid tile's other side, into the open cave.
        if (NearestLiquidX(g, here, lookRows) is null) return null;
        var sides = new[] { -1, 1 }
            .Select(sg => (Sign: sg, Extent: WetExtent(g, here, sg, lookRows)))
            .Where(e => e.Extent < WetScan).OrderBy(e => e.Extent).ThenBy(e => e.Sign);
        foreach (var (away, _) in sides)
            if (TunnelOn(g, here, away, pickPower, blocked) is { } part)
                return new ShaftChoice(part.Plan, false, null, rejected) { SidestepTo = part.End };
        return null;
    }

    /// <summary>Columns <see cref="WetExtent"/> scans away from the body.</summary>
    public const int WetScan = 40;

    /// <summary>How many columns away from the body (direction <paramref name="sign"/>) the first 4 columns in a row
    /// (a shaft's two and a wall on each side) hold no known liquid from the head's row to <paramref name="lookRows"/>+2
    /// rows under the feet; <see cref="WetScan"/> when there are none.</summary>
    public static int WetExtent(ITileGrid g, TilePoint here, int sign, int lookRows)
    {
        int run = 0;
        for (int i = 0; i < WetScan; i++)
        {
            int x = sign > 0 ? here.X + 2 + i : here.X - 1 - i;
            bool dry = true;
            for (int y = here.Y - 2; y <= here.Y + lookRows + 2 && dry; y++)
                dry = g.Get(x, y).Kind is not (TileKind.Water or TileKind.Honey or TileKind.Lava);
            run = dry ? run + 1 : 0;
            if (run == 4) return i - 3;
        }
        return WetScan;
    }

    /// <summary>The known, dry part of a tunnel from <paramref name="here"/> (at most <see cref="SidestepMax"/> columns
    /// dug) and the stand at its end, or null when it digs nothing, meets liquid or a hazard, or its end is no dry stand.</summary>
    private static (DigPlan Plan, TilePoint End)? TunnelOn(ITileGrid g, TilePoint here, int away, int pickPower,
        Func<TilePoint, bool>? blocked)
    {
        var part = DigPlanner.Tunnel(g, here, away, SidestepMax, SidestepMax, pickPower);
        if (part.Stop is { Kind: not DigStopKind.Dark } || part.Tiles.Count == 0) return null;
        int edge = away < 0 ? part.Tiles.Min(t => t.X) : part.Tiles.Max(t => t.X);
        var end = new TilePoint(away < 0 ? edge : edge - 1, here.Y);
        if (end.X == here.X || blocked?.Invoke(end) == true || WetStand(g, end) != null) return null;
        // Only whole columns the body fits in: every tile of the end's body columns is in the plan or already open.
        for (int x = end.X; x <= end.X + 1; x++)
            for (int y = here.Y - 2; y <= here.Y; y++)
                if (g.Get(x, y).BlocksBody && !part.Tiles.Contains(new TilePoint(x, y))) return null;
        if (!g.Get(end.X, end.Y + 1).IsStandable && !g.Get(end.X + 1, end.Y + 1).IsStandable) return null;
        return (part, end);
    }

    /// <summary>X of the known liquid tile nearest the body (columns ±<see cref="SidestepMax"/>+2, rows from the feet
    /// to <paramref name="lookRows"/>+2 below).</summary>
    private static int? NearestLiquidX(ITileGrid g, TilePoint here, int lookRows)
    {
        int? best = null;
        int bestD = int.MaxValue;
        for (int y = here.Y - 2; y <= here.Y + lookRows + 2; y++)
            for (int x = here.X - SidestepMax - 2; x <= here.X + SidestepMax + 3; x++)
                if (g.Get(x, y).Kind is TileKind.Water or TileKind.Honey or TileKind.Lava)
                {
                    int d = Math.Abs(2 * x - (2 * here.X + 1)) + 2 * Math.Abs(y - here.Y);
                    if (d < bestD) { bestD = d; best = x; }
                }
        return best;
    }

    /// <summary>"no shaft column within N tiles works: …": the own column's problem and the nearest dry column
    /// rejected for something else (or that all had liquid).</summary>
    public static string Explain(IReadOnlyList<ShaftRejection> rejected, int reach)
    {
        var s = $"no shaft column within {reach} tiles works";
        if (rejected.Count == 0) return s;
        var first = rejected[0];
        s += $" (here {first.Stand}: {first.Why})";
        var dry = rejected.Skip(1).FirstOrDefault(r => !r.Liquid);
        if (dry != null) s += $"; nearest liquid-free column {dry.Stand}: {dry.Why}";
        else s += "; every other reachable column has liquid in or next to its shaft";
        return s;
    }

    /// <summary>
    /// Stands a walk from <paramref name="here"/> reaches column by column in direction <paramref name="sign"/>, at most
    /// <paramref name="reach"/>: [0] is the stand one column over. Each next stand is the standable cell in that column
    /// within <see cref="StepUp"/> rows up / <see cref="StepDown"/> down of the last one (nearest row first), with no
    /// Unknown in its body or support row. The chain ends at the first column without one.
    /// </summary>
    public static List<TilePoint> WalkChain(ITileGrid g, TilePoint here, int sign, int reach)
    {
        var chain = new List<TilePoint>();
        var cur = here;
        for (int i = 1; i <= reach; i++)
        {
            int x = here.X + sign * i;
            TilePoint? next = null;
            for (int k = 0; k <= Math.Max(StepUp, StepDown) && next == null; k++)
                foreach (int dy in k == 0 ? new[] { 0 } : new[] { -k, k })
                {
                    if (dy < -StepUp || dy > StepDown) continue;
                    var c = new TilePoint(x, cur.Y + dy);
                    if (Pathfinder.CanStand(g, c) && !ExploreTargets.HasUnknown(g, c) && HeadRoom(g, cur, c)) { next = c; break; }
                }
            if (next == null) break;
            chain.Add(next.Value);
            cur = next.Value;
        }
        return chain;
    }

    /// <summary>Stepping up from <paramref name="a"/> to <paramref name="b"/>: the column(s) above a's body stay clear
    /// up to b's head (the jump's rise), so a wall isn't "walked" through.</summary>
    private static bool HeadRoom(ITileGrid g, TilePoint a, TilePoint b)
    {
        for (int y = b.Y - 2; y < a.Y - 2; y++)
            for (int x = a.X; x <= a.X + 1; x++)
                if (g.Get(x, y).BlocksBody) return false;
        return true;
    }

    /// <summary>Liquid (or lava) in one of the 8 tiles around <paramref name="t"/>.</summary>
    public static TilePoint? LiquidBeside(ITileGrid g, TilePoint t)
    {
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if ((dx != 0 || dy != 0) && g.Get(t.X + dx, t.Y + dy).Kind is TileKind.Water or TileKind.Honey or TileKind.Lava)
                    return new TilePoint(t.X + dx, t.Y + dy);
        return null;
    }

    /// <summary>Liquid (or lava) in the body at <paramref name="s"/> or the column on either side of it: digging
    /// under the stand would let it run in.</summary>
    public static TilePoint? WetStand(ITileGrid g, TilePoint s)
    {
        for (int y = s.Y - 2; y <= s.Y; y++)
            for (int x = s.X - 1; x <= s.X + 2; x++)
                if (g.Get(x, y).Kind is TileKind.Water or TileKind.Honey or TileKind.Lava) return new TilePoint(x, y);
        return null;
    }

    /// <summary>False when <paramref name="s"/> is here or a flat step of at most 2 columns on the same row (lining the
    /// hitbox up reaches it); true otherwise.</summary>
    private static bool NeedsWalk(ITileGrid g, TilePoint here, TilePoint s)
    {
        if (s == here) return false;
        if (s.Y != here.Y || Math.Abs(s.X - here.X) > 2) return true;
        int step = Math.Sign(s.X - here.X);
        for (int x = here.X + step; x != s.X + step; x += step)
            if (!Pathfinder.CanStand(g, new TilePoint(x, here.Y))) return true;
        return false;
    }
}
