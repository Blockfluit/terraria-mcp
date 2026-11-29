namespace LlmPlayer.Core.Grid;

/// <summary>
/// Fair inference for an unseen cell inside a flooded column: known water (or honey) above it and below it in the same
/// column, with only unseen cells between, within <see cref="Reach"/> rows each way. Seen in a test: at the bottom of
/// a dark pit flooded 26 rows deep, the light showed the water around the player and near the surface but not the rows
/// between, so the surfacing reflex's walk out found no route up ("unreachable: searched 105 nodes") and the player
/// drowned. Water doesn't hang over unseen air: those rows are water.
/// </summary>
public static class UnseenLiquid
{
    public const int Reach = 16;

    /// <summary>The liquid the unseen cell (x, y) is taken to hold, or null. <paramref name="known"/> reads the grid
    /// without this inference.</summary>
    public static TileKind? Between(Func<int, int, TileKind> known, int x, int y, int reach = Reach)
    {
        var up = Scan(known, x, y, -1, reach);
        if (up is null) return null;
        var down = Scan(known, x, y, 1, reach);
        if (down is null) return null;
        return up == TileKind.Honey && down == TileKind.Honey ? TileKind.Honey : TileKind.Water;
    }

    private static TileKind? Scan(Func<int, int, TileKind> known, int x, int y, int dir, int reach)
    {
        for (int i = 1; i <= reach; i++)
        {
            var k = known(x, y + dir * i);
            if (k == TileKind.Unknown) continue;
            return k is TileKind.Water or TileKind.Honey ? k : null;
        }
        return null;
    }
}
