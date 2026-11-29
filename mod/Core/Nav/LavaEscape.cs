using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Nav;

/// <summary>
/// Knocked off the hellbridge into a lava sea with lava immunity (Obsidian Skin): the player sinks to the bottom and,
/// before this, stayed there (engine benchmark 46: 3 of 8 end-to-end runs ended so after the merge; the build then had
/// nothing to attach to). The lava-escape reflex plans a walk out with the lava read as air (only while immune) to the
/// nearest real stand on dry ground: along the bottom and a jump out onto a shore or ledge in reach. It can't pillar:
/// vanilla never places a block into lava (checked in the engine: "the game refused"), so out of a deep lava sea 20+
/// rows under the bridge there is no way back; the bridge's tip has to keep the player from falling in.
/// </summary>
public static class LavaEscape
{
    /// <summary>How far (Chebyshev, tiles) dry stands are looked for: the bridge was 22 rows over the lava sea's
    /// surface and the sea 14 deep.</summary>
    public const int Radius = 45;
    /// <summary>A walk out running longer than this is dropped and retried.</summary>
    public const int MaxTicks = 40 * 60;
    public const int RetryTicks = 60;

    /// <summary>Positions (feet-left) within <paramref name="radius"/> where the body stands on solid ground or a
    /// platform with every body cell free of blocks and liquid (by the real tiles: lava stays lava here).</summary>
    public static HashSet<TilePoint> Stands(ITileGrid g, TilePoint body, int radius = Radius)
    {
        var set = new HashSet<TilePoint>();
        for (int y = body.Y - radius; y <= body.Y + radius; y++)
            for (int x = body.X - radius; x <= body.X + radius; x++)
            {
                var s = new TilePoint(x, y);
                if (!Pathfinder.CanStand(g, s) || !Dry(g, s)) continue;
                set.Add(s);
            }
        return set;
    }

    private static bool Dry(ITileGrid g, TilePoint s)
    {
        for (int dy = 0; dy < 3; dy++)
            for (int dx = 0; dx < 2; dx++)
            {
                var k = g.Get(s.X + dx, s.Y - dy).Kind;
                if (k is TileKind.Water or TileKind.Honey or TileKind.Lava or TileKind.Hazard or TileKind.Unknown) return false;
            }
        return true;
    }

    /// <summary>Nearest stand (straight-line distance: the bridge lies 20+ rows up, where every column ties by
    /// Chebyshev), higher first on ties.</summary>
    public static TilePoint? Nearest(IEnumerable<TilePoint> stands, TilePoint body)
    {
        TilePoint? best = null;
        long bd = long.MaxValue;
        foreach (var s in stands)
        {
            long dx = s.X - body.X, dy = s.Y - body.Y, d = dx * dx + dy * dy;
            if (d < bd || (d == bd && best is { } b && s.Y < b.Y)) { bd = d; best = s; }
        }
        return best;
    }
}
