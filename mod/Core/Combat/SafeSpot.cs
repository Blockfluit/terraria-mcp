using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Combat;

/// <summary>
/// Where to go at low life with no heal possible: the stands near the player that are farthest from the attackers and
/// off every hazard. The attack task's retreat only ran left or right along the floor; in a pit, between walls or
/// beside lava neither side is safe and it stood still (instance 0: "the attack task's retreat did nothing at 26
/// life", in a Hellstone pit with a Demon and Hellbats about, Potion Sickness on).
/// </summary>
public static class SafeSpot
{
    public const int Radius = 14;
    /// <summary>A spot must put at least this much more distance (tiles) between the player and the nearest attacker
    /// than staying does, unless the current stand is itself unsafe.</summary>
    public const float MinGain = 3f;
    /// <summary>Distance beyond which more is no better.</summary>
    public const float FarEnough = 20f;

    /// <summary>Up to <paramref name="max"/> stands within <see cref="Radius"/> of <paramref name="here"/>, best first:
    /// holding the body, touching nothing hot, not over or in lava, no hazard in the body
    /// (<see cref="HotRisk.SafeStand"/>); scored by the distance to the nearest of <paramref name="hostiles"/> (tile
    /// centres), minus a little for the way there, plus a roof within two rows over the head (cover from flyers and
    /// their shots). Empty when nothing beats staying.</summary>
    public static List<TilePoint> Pick(ITileGrid g, TilePoint here, IReadOnlyList<(float X, float Y)> hostiles, int max = 3)
    {
        bool hereSafe = HotRisk.SafeStand(g, here);
        float hereScore = hereSafe ? Score(g, here, here, hostiles) : float.NegativeInfinity;
        var scored = new List<(TilePoint S, float Score)>();
        for (int y = here.Y - Radius; y <= here.Y + Radius; y++)
            for (int x = here.X - Radius; x <= here.X + Radius; x++)
            {
                var s = new TilePoint(x, y);
                if (s == here || !HotRisk.SafeStand(g, s)) continue;
                // Both feet on the floor: a retreat that ends half over an edge is the next fall.
                if (!g.Get(x, y + 1).IsStandable || !g.Get(x + 1, y + 1).IsStandable) continue;
                float sc = Score(g, here, s, hostiles);
                if (hereSafe && sc < hereScore + MinGain) continue;
                scored.Add((s, sc));
            }
        scored.Sort((a, b) => b.Score.CompareTo(a.Score));
        // Spread the picks: a second try right beside a failed one fails the same way.
        var picks = new List<TilePoint>();
        foreach (var (s, _) in scored)
        {
            if (picks.Exists(p => Math.Abs(p.X - s.X) + Math.Abs(p.Y - s.Y) < 4)) continue;
            picks.Add(s);
            if (picks.Count >= max) break;
        }
        return picks;
    }

    private static float Score(ITileGrid g, TilePoint here, TilePoint s, IReadOnlyList<(float X, float Y)> hostiles)
    {
        float nearest = FarEnough;
        foreach (var (hx, hy) in hostiles)
        {
            float dx = hx - (s.X + 1f), dy = hy - (s.Y - 1f);
            nearest = Math.Min(nearest, MathF.Sqrt(dx * dx + dy * dy));
        }
        float way = (Math.Abs(s.X - here.X) + 2 * Math.Abs(s.Y - here.Y)) * 0.25f;
        bool roof = false;
        for (int r = 3; r <= 5 && !roof; r++) roof = g.Get(s.X, s.Y - r).BlocksBody && g.Get(s.X + 1, s.Y - r).BlocksBody;
        return nearest - way + (roof ? 2f : 0f);
    }
}
