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
public sealed record ShaftChoice(DigPlan Plan, bool Walk, string? Why, IReadOnlyList<ShaftRejection> Rejected);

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

    public static ShaftChoice Choose(ITileGrid g, TilePoint here, int chunkRows, int lookRows, int pickPower, int safeFall,
        bool noFallDamage, Func<TilePoint, bool>? blocked = null, int reach = Reach)
    {
        lookRows = Math.Max(chunkRows, lookRows);
        var left = WalkChain(g, here, -1, reach);
        var right = WalkChain(g, here, 1, reach);
        var rejected = new List<ShaftRejection>();
        DigPlan? own = null;
        DigStop? ownLook = null;
        (TilePoint Stand, DigPlan Chunk)? fallback = null;

        for (int d = 0; d <= reach; d++)
        {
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

        if (fallback is { } fb) return new ShaftChoice(fb.Chunk, NeedsWalk(g, here, fb.Stand), null, rejected);
        // Nothing to dig: the own column's stop when it had no work itself (protected, too hard, dark…: the caller may
        // handle those), else what its deeper look found (null when memory or a wet stand ruled it out); Why says more.
        var stop = own is { HasWork: false } ? own.Stop : ownLook;
        var none = new DigPlan(here, Array.Empty<TilePoint>(), stop);
        return new ShaftChoice(none, false, Explain(rejected, reach), rejected);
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
