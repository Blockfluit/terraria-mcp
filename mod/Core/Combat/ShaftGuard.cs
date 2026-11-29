using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Combat;

/// <summary>How a hostile gets around, for <see cref="ShaftGuard"/>.</summary>
public enum IntruderMove { Walker, Hopper, Flyer }

/// <summary>A visible hostile, in tiles: <paramref name="X"/> the hitbox centre, <paramref name="FeetY"/> its bottom
/// edge (pixels / 16: standing on row R+1 gives R+1), <paramref name="Vx"/> tiles/tick, <paramref name="Height"/> rows
/// (rounded up). <paramref name="PassesTiles"/>: noTileCollide (a ghost, a worm), which no block stops.</summary>
public readonly record struct ShaftIntruder(float X, float FeetY, float Vx, IntruderMove Move, int Height = 3,
    bool PassesTiles = false, string? Name = null);

/// <summary>The shaft being dug: its two columns <paramref name="Left"/>..Left+1, its highest dug row
/// <paramref name="TopRow"/> (the ground's surface row the shaft was cut from), and the digger's feet row
/// <paramref name="FeetRow"/> (the feet-left standing tile's y; the head is FeetRow - 2).</summary>
public readonly record struct ShaftView(int Left, int TopRow, int FeetRow)
{
    public int HeadRow => FeetRow - 2;
}

/// <summary>A predicted intruder: who, and in how many ticks it reaches the open shaft above the digger.</summary>
public readonly record struct ShaftThreat(ShaftIntruder Who, int Ticks);

/// <summary>
/// Keeps walkers out of a shaft being dug down (user report: "enemies walk into the hole the bot is digging").
/// Vanilla fighter AI (Zombies, Skeletons, most cave walkers) walks toward the player's x, jumps up to a few tiles
/// when blocked and walks off ledges; slimes hop the same way. A player digging a shaft is below them, so they walk to
/// the hole and fall in onto the digger, who stands in a 2-wide shaft and only sees them once they're in it (engine
/// 86-dig-walkers-bench: 8 Zombie / 15 Skeleton hits per 40-row descent, all 8-22 rows down the shaft). They also drop
/// through platforms toward a player below (measured: a platform lid over a pit let 24 of 24 hits through, a stone lid
/// 0), so the cover is a row of blocks.
/// <list type="bullet">
/// <item><see cref="Predict"/>: walks each visible, tile-bound hostile above the digger's head along the ground
/// toward the shaft (step ups of at most <see cref="StepUpRows"/>, any drop, the fair-vision grid; unknown cells are
/// assumed walkable) and returns the first one to reach the shaft's open part above the digger within
/// <see cref="HorizonTicks"/> (at its own speed, at least <see cref="MinSpeed"/>). Flyers (not passing tiles) count
/// within <see cref="FlyerTiles"/> of the shaft's top. Hostiles that pass through tiles are left to auto-defend: no
/// block stops them.</item>
/// <item><see cref="LidRow"/>: the highest row above the head, in placing reach, whose two shaft cells are empty air,
/// once the digger is at least <see cref="MinDepth"/> rows into the shaft (above that it is still on the surface,
/// where auto-defend fights them in the open: 0 hits in the same bench).</item>
/// </list>
/// </summary>
public static class ShaftGuard
{
    /// <summary>Look this far ahead (ticks): 2 block placements plus a pickaxe swing to finish fit well inside.</summary>
    public const int HorizonTicks = 300;
    /// <summary>Slowest assumed approach speed (tiles/tick): a Zombie walks at up to 1 px/tick (0.0625).</summary>
    public const float MinSpeed = 0.06f;
    public const float FlyerSpeed = 0.15f;
    /// <summary>Rows a walker climbs in one jump (fighters jump about 5 rows when blocked, slimes about as much).</summary>
    public const int StepUpRows = 5;
    public const float FlyerTiles = 20f;
    /// <summary>Columns a walk is followed before it counts as not coming.</summary>
    public const int MaxWalk = 64;
    /// <summary>Rows the feet must be below the shaft's top row before a lid fits above the head.</summary>
    public const int MinDepth = 3;

    /// <summary>The intruder that reaches the open shaft above the digger first within <see cref="HorizonTicks"/>,
    /// or null. Already closed above the head (a solid row across both columns): null.</summary>
    public static ShaftThreat? Predict(ITileGrid g, ShaftView s, IEnumerable<ShaftIntruder> hostiles)
    {
        if (ClosedAbove(g, s)) return null;
        ShaftThreat? best = null;
        foreach (var h in hostiles)
        {
            if (h.PassesTiles) continue;
            int? t = h.Move == IntruderMove.Flyer ? FlyerTicks(s, h) : WalkTicks(g, s, h);
            if (t is not { } ticks || ticks > HorizonTicks) continue;
            if (best is not { } b || ticks < b.Ticks) best = new ShaftThreat(h, ticks);
        }
        return best;
    }

    /// <summary>A solid row across both shaft columns between the top row and the head: nothing falls in from above.</summary>
    public static bool ClosedAbove(ITileGrid g, ShaftView s)
    {
        for (int y = s.TopRow; y < s.HeadRow; y++)
            if (g.Get(s.Left, y).IsSolid && g.Get(s.Left + 1, y).IsSolid) return true;
        return false;
    }

    private static int? FlyerTicks(ShaftView s, ShaftIntruder h)
    {
        if (h.FeetY > s.HeadRow) return null; // below the head: not coming down the shaft
        float dx = h.X - (s.Left + 1f), dy = h.FeetY - s.TopRow;
        float d = MathF.Sqrt(dx * dx + dy * dy);
        if (d > FlyerTiles) return null;
        return (int)(d / FlyerSpeed);
    }

    /// <summary>Ticks for a walker/hopper to walk along the ground to a shaft column (and fall in above the head), or
    /// null when the ground stops it (a wall higher than <see cref="StepUpRows"/>) or it is not above the head.</summary>
    public static int? WalkTicks(ITileGrid g, ShaftView s, ShaftIntruder h)
    {
        int row = (int)MathF.Ceiling(h.FeetY - 0.01f) - 1; // the row the feet are in
        if (row >= s.HeadRow) return null;
        int c = (int)MathF.Floor(h.X);
        int height = Math.Max(1, h.Height);
        int steps = 0;
        int dir = c < s.Left ? 1 : c > s.Left + 1 ? -1 : 0;
        for (int i = 0; i <= MaxWalk; i++)
        {
            if (c >= s.Left && c <= s.Left + 1)
            {
                if (!OpenDown(g, c, row, s.HeadRow)) return null; // a block / lid in between
                float speed = Math.Max(MinSpeed, Math.Abs(h.Vx));
                return (int)(steps / speed);
            }
            int next = c + dir;
            int r = row;
            if (Blocks(g.Get(next, r)) || !Clear(g, next, r, height))
            {
                int up = 1;
                while (up <= StepUpRows && !(Clear(g, next, r - up, height) && !Blocks(g.Get(next, r - up)))) up++;
                if (up > StepUpRows) return null;
                // Clear above the walker's own column too, for the jump.
                for (int k = 1; k <= up; k++) if (Blocks(g.Get(c, row - height + 1 - k))) return null;
                r -= up;
                steps += up;
            }
            // Walk off a ledge (or the top of a step that is only a lip): fall until a floor. Over a shaft column the
            // check at the loop's top decides.
            bool shaftCol = next >= s.Left && next <= s.Left + 1;
            for (int fell = 0; !shaftCol && !Floor(g.Get(next, r + 1)) && fell < 60; fell++) r++;
            c = next;
            row = r;
            steps++;
            if (row >= s.HeadRow && !(c >= s.Left && c <= s.Left + 1)) return null; // fell below the digger elsewhere
        }
        return null;
    }

    /// <summary>The shaft column <paramref name="x"/> is open from <paramref name="row"/> down to the head (platforms
    /// count as open: walkers drop through them toward a player below).</summary>
    private static bool OpenDown(ITileGrid g, int x, int row, int headRow)
    {
        for (int y = Math.Max(row, 0); y < headRow; y++)
            if (g.Get(x, y).IsSolid) return false;
        return true;
    }

    private static bool Blocks(TileInfo t) => t.Kind == TileKind.Solid;
    /// <summary>Something to walk on: solid, platform, liquid (swum across), unknown (assumed ground).</summary>
    private static bool Floor(TileInfo t) => t.Kind is TileKind.Solid or TileKind.Platform or TileKind.Water
        or TileKind.Honey or TileKind.Lava or TileKind.Unknown;

    private static bool Clear(ITileGrid g, int x, int feetRow, int height)
    {
        for (int k = 0; k < height; k++)
            if (Blocks(g.Get(x, feetRow - k))) return false;
        return true;
    }

    /// <summary>The highest row (smallest y) between the shaft's top row and the row above the head whose two cells
    /// are empty air (no rope, nothing standing there) and in placing reach (<paramref name="inReach"/>), or null. The
    /// digger must be at least <see cref="MinDepth"/> rows into the shaft.</summary>
    public static int? LidRow(ITileGrid g, ShaftView s, Func<int, int, bool> inReach)
    {
        if (s.FeetRow - s.TopRow < MinDepth) return null;
        for (int y = s.TopRow; y <= s.HeadRow - 1; y++)
        {
            var a = g.Get(s.Left, y);
            var b = g.Get(s.Left + 1, y);
            if (!EmptyAir(a) || !EmptyAir(b)) continue;
            if (inReach(s.Left, y) && inReach(s.Left + 1, y)) return y;
        }
        return null;
    }

    private static bool EmptyAir(TileInfo t) => t.Kind == TileKind.Air && !t.Occupied && !t.Rope;
}
