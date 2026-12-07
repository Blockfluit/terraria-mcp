using LlmPlayer.Core.Combat;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Interact;

namespace LlmPlayer.Core.Gather;

/// <summary>
/// Where to fish a water body from: a dry stand (body out of the liquid, known floor) on the shore at most 2 tiles from
/// the water, or on a platform above it, and the surface cell to cast at (about
/// <see cref="CastOut"/> tiles out from the body, so the bobber lands in the water rather than on the bank).
/// The stand nearest <paramref name="from"/> wins.
/// </summary>
public static class FishingSpot
{
    public const int CastOut = 4;

    /// <summary>Vanilla's minimum pool (fewer: "Not Enough Water", no catch at all) and full-power size.</summary>
    public const int MinWater = 75, FullWater = 300;

    public static (TilePoint Stand, TilePoint Aim)? Pick(ITileGrid g, LiquidBody pool, TilePoint from) =>
        PickCounted(g, pool, from) is { } r ? (r.Stand, r.Aim) : null;

    /// <summary>
    /// <see cref="Pick"/> with the water vanilla would count at the aim (<see cref="PondCount"/>). A stand whose best
    /// throw reaches a bigger tier (below 75, 75+, 300+) beats a nearer one: seen in instance 0, an aim at a narrow
    /// stretch of the surface got 0 bites in 27 casts while a throw further out in the same lake caught 14.
    /// </summary>
    public static (TilePoint Stand, TilePoint Aim, int Water)? PickCounted(ITileGrid g, LiquidBody pool, TilePoint from)
    {
        // Seen in instance 0 (a cavern lake): the aim was a surface-row cell under a rock ledge, so every cast landed on
        // the ledge. Only water with open air above it counts as surface.
        var surface = pool.Cells.Where(c => g.Get(c.X, c.Y - 1) is var a && a.Kind != TileKind.Unknown && !a.BlocksBody
            && !LiquidBody.IsLiquid(a.Kind)).Select(c => (Cell: c, Water: PondCount(g, c))).ToList();
        var solid = LineOfFire.Solid(g);
        (TilePoint, TilePoint, int)? best = null;
        long bestD = long.MaxValue;
        int bestTier = -1;
        for (int y = pool.Top - 4; y <= pool.Top; y++)
            for (int x = pool.MinX - 4; x <= pool.MaxX + 2; x++) // the body at most 2 tiles from the water, or over it
            {
                var s = new TilePoint(x, y);
                long d = (long)(x - from.X) * (x - from.X) + (long)(y - from.Y) * (y - from.Y);
                if (!InteractStands.Standable(g, s) || Wet(g, s)) continue;
                int centerX = x + (pool.MinX + pool.MaxX >= 2 * x + 1 ? 1 : 0); // the body column facing the pool
                int dir = pool.MinX + pool.MaxX >= 2 * x + 1 ? 1 : -1;
                var (cx, cy) = LineOfFire.Centre(s);
                // The bobber flies straight toward the cursor first: a ledge or ceiling in that line catches it.
                var clear = surface.Where(c => LineOfFire.Clear(solid, cx, cy, c.Cell.X + 0.5f, c.Cell.Y + 0.25f, BobberHalf)).ToList();
                if (clear.Count == 0) continue;
                int tier = clear.Max(c => Tier(c.Water));
                if (tier < bestTier || (tier == bestTier && d >= bestD)) continue;
                var aim = clear.Where(c => Tier(c.Water) == tier)
                    .OrderBy(c => Math.Abs(c.Cell.X - (centerX + CastOut * dir))).ThenBy(c => c.Cell.Y).First();
                bestTier = tier; bestD = d; best = (s, aim.Cell, aim.Water);
            }
        return best;
    }

    private static int Tier(int water) => water >= FullWater ? 2 : water >= MinWater ? 1 : 0;

    /// <summary>
    /// The water vanilla counts for a bobber in <paramref name="at"/> (Projectile.GetFishingPondState, 1.4.4): the run of
    /// liquid along that row (left and right until a non-liquid cell), then each of those columns straight down until a
    /// non-liquid cell. Not the connected body: a pool under an overhang or a narrow neck counts only what lies below the
    /// bobber's row. Unseen cells count as dry (fair vision; the real count may be bigger).
    /// </summary>
    public static int PondCount(ITileGrid g, TilePoint at) => PondCount(g, at, out _);

    /// <param name="open">The count stopped at an unseen cell somewhere: the real pool may be bigger.</param>
    public static int PondCount(ITileGrid g, TilePoint at, out bool open)
    {
        open = false;
        if (!LiquidBody.IsLiquid(g.Get(at).Kind)) return 0;
        int minX = at.X, maxX = at.X, n = 0;
        while (minX - at.X > -500 && LiquidBody.IsLiquid(g.Get(minX - 1, at.Y).Kind)) minX--;
        while (maxX - at.X < 500 && LiquidBody.IsLiquid(g.Get(maxX + 1, at.Y).Kind)) maxX++;
        open = g.Get(minX - 1, at.Y).Kind == TileKind.Unknown || g.Get(maxX + 1, at.Y).Kind == TileKind.Unknown;
        for (int x = minX; x <= maxX; x++)
        {
            int y = at.Y;
            for (; y - at.Y < 500 && LiquidBody.IsLiquid(g.Get(x, y).Kind); y++) n++;
            open |= g.Get(x, y).Kind == TileKind.Unknown;
        }
        return n;
    }

    /// <summary>Half the bobber's size in tiles (a Wood Fishing Pole's bobber is about 14x14 px).</summary>
    private const float BobberHalf = 7f / 16f;

    private static bool Wet(ITileGrid g, TilePoint s)
    {
        for (int dy = 0; dy < 3; dy++)
            for (int dx = 0; dx < 2; dx++)
                if (LiquidBody.IsLiquid(g.Get(s.X + dx, s.Y - dy).Kind)) return true;
        return false;
    }
}
