using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Gather;

/// <summary>
/// Which cactus tile chop_tree swings at. Vanilla (WorldGen.CheckCactus): cutting any segment of a cactus brings down
/// every segment above it (and the arms on them), so it need not be the bottom one. A cactus standing in a 2-3 deep sand
/// pit has its base out of every stand's reach (the pit too narrow to stand in beside it, the rim too high above it;
/// seen in game: 11 of 12 chops failed with goal_not_standable), but the segments above the rim are within reach from
/// the rim. Pure.
/// </summary>
public static class CactusCut
{
    /// <summary>The trunk column from <paramref name="baseTile"/> upward, bottom first (stops at the first non-cactus tile).</summary>
    public static List<TilePoint> Column(Func<int, int, bool> isCactus, TilePoint baseTile, int max = 64)
    {
        var col = new List<TilePoint>();
        for (int y = baseTile.Y; col.Count < max && isCactus(baseTile.X, y); y--) col.Add(new TilePoint(baseTile.X, y));
        return col;
    }

    /// <summary>
    /// The lowest tile of <paramref name="column"/> (bottom first) that some stand reaches with
    /// <paramref name="margin"/> to spare (<see cref="StandFinder.Best"/>), skipping <paramref name="tried"/>; null if none.
    /// </summary>
    public static TilePoint? LowestReachable(ITileGrid grid, TilePoint player, IReadOnlyList<TilePoint> column, ReachSpec reach,
        IReadOnlySet<TilePoint>? tried = null, float margin = 0.5f, bool headUnderOk = true)
    {
        foreach (var t in column)
        {
            if (tried != null && tried.Contains(t)) continue;
            if (StandFinder.Best(grid, player, t, reach, margin: margin, headUnderOk: headUnderOk) != null) return t;
        }
        return null;
    }
}
