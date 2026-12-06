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

    public static (TilePoint Stand, TilePoint Aim)? Pick(ITileGrid g, LiquidBody pool, TilePoint from)
    {
        // Seen in instance 0 (a cavern lake): the aim was a surface-row cell under a rock ledge, so every cast landed on
        // the ledge. Only water with open air above it counts as surface.
        var surface = pool.Cells.Where(c => g.Get(c.X, c.Y - 1) is var a && a.Kind != TileKind.Unknown && !a.BlocksBody
            && !LiquidBody.IsLiquid(a.Kind)).ToList();
        var solid = LineOfFire.Solid(g);
        (TilePoint, TilePoint)? best = null;
        long bestD = long.MaxValue;
        for (int y = pool.Top - 4; y <= pool.Top; y++)
            for (int x = pool.MinX - 4; x <= pool.MaxX + 2; x++) // the body at most 2 tiles from the water, or over it
            {
                var s = new TilePoint(x, y);
                long d = (long)(x - from.X) * (x - from.X) + (long)(y - from.Y) * (y - from.Y);
                if (d >= bestD || !InteractStands.Standable(g, s) || Wet(g, s)) continue;
                int centerX = x + (pool.MinX + pool.MaxX >= 2 * x + 1 ? 1 : 0); // the body column facing the pool
                int dir = pool.MinX + pool.MaxX >= 2 * x + 1 ? 1 : -1;
                var (cx, cy) = LineOfFire.Centre(s);
                // The bobber flies straight toward the cursor first: a ledge or ceiling in that line catches it.
                var aim = surface.Where(c => LineOfFire.Clear(solid, cx, cy, c.X + 0.5f, c.Y + 0.25f, BobberHalf))
                    .OrderBy(c => Math.Abs(c.X - (centerX + CastOut * dir))).ThenBy(c => c.Y).Cast<TilePoint?>().FirstOrDefault();
                if (aim != null) { bestD = d; best = (s, aim.Value); }
            }
        return best;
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
