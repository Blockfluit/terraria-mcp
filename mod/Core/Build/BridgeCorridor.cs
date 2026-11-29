using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Build;

/// <summary>
/// build_platforms <c>clear_above</c>: a bridge you can run along without stopping (the Wall of Flesh hellbridge) needs
/// the rows above it free, so terrain standing on the row (an ash hill, a hellstone lump) is tunnelled through rather
/// than climbed over. For each column the walk reaches, in sweep order, the known solid tiles (and platforms) in the
/// <c>rows</c> rows above the bridge row are mined first; unknown tiles are left for when they come into view, and
/// protected ones are never touched (reported). A hot tile (hellstone) in the row itself is mined too and then built
/// over with the bridge item, since standing on it burns.
/// </summary>
public static class BridgeCorridor
{
    public const int MaxRows = 4;

    public readonly record struct Clearance(List<TilePoint> Mine, List<TilePoint> Protected, bool RowHot);

    /// <param name="isHot">Is the tile at (x, y) hot to stand on (hellstone, meteorite) without fire immunity?</param>
    public static Clearance Column(ITileGrid g, int x, int rowY, int rows, Func<int, int, bool> isHot)
    {
        var mine = new List<TilePoint>();
        var prot = new List<TilePoint>();
        rows = Math.Clamp(rows, 0, MaxRows);
        for (int y = rowY - 1; y >= rowY - rows; y--)
        {
            var t = g.Get(x, y);
            if (t.Kind is not (TileKind.Solid or TileKind.Platform)) continue;
            if (t.Protected) prot.Add(new TilePoint(x, y));
            else mine.Add(new TilePoint(x, y));
        }
        var row = g.Get(x, rowY);
        bool hot = rows > 0 && row.Kind == TileKind.Solid && !row.Protected && isHot(x, rowY);
        if (hot) mine.Add(new TilePoint(x, rowY));
        return new Clearance(mine, prot, hot);
    }

    /// <summary>The columns to clear before building at <paramref name="targetX"/>: those from the one after
    /// <paramref name="lastCleared"/> (or <paramref name="fromX"/>) up to and including the target, in walking order.</summary>
    public static IEnumerable<int> ColumnsUpTo(int? lastCleared, int fromX, int targetX)
    {
        int dir = targetX >= (lastCleared ?? fromX) ? 1 : -1;
        int start = lastCleared is { } l ? l + dir : fromX;
        if ((targetX - start) * dir < 0) yield break;
        for (int x = start; x != targetX + dir; x += dir) yield return x;
    }
}
