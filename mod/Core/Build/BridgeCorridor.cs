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
    /// <summary>6 = room for a full dodge jump over the row (the Wall of Flesh run: <see cref="Combat.BridgeCheck.JumpRows"/>),
    /// all within pickaxe reach from the row.</summary>
    public const int MaxRows = 6;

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

    /// <summary>
    /// What still stands in the corridor over x1..x2 (the end-of-build sweep and its report): tiles the pickaxe can take
    /// and protected ones. The build clears only the columns it builds past, so a stretch whose row already existed (a
    /// ruined house's floor, natural rock: nothing to place there) kept its walls and bumps; seen in instance 0, whose
    /// hellbridge kept a 3-high wall, five single blocks and two house roofs in the Wall of Flesh's corridor.
    /// </summary>
    public static Clearance Leftover(ITileGrid g, int x1, int x2, int rowY, int rows)
    {
        var mine = new List<TilePoint>();
        var prot = new List<TilePoint>();
        for (int x = Math.Min(x1, x2); x <= Math.Max(x1, x2); x++)
        {
            var c = Column(g, x, rowY, rows, (_, _) => false);
            mine.AddRange(c.Mine);
            prot.AddRange(c.Protected);
        }
        return new Clearance(mine, prot, false);
    }

    /// <summary>"x2842 (3), x2757-2760 (4)": tiles grouped into runs of adjacent columns with their tile counts.</summary>
    public static string Ranges(IEnumerable<TilePoint> tiles, int max = 8)
    {
        var parts = new List<string>();
        int? a = null, b = null;
        int n = 0, more = 0;
        void Flush()
        {
            if (a is not { } x1) return;
            if (parts.Count < max) parts.Add(x1 == b ? $"x{x1} ({n})" : $"x{x1}-{b} ({n})");
            else more++;
        }
        foreach (var grp in tiles.GroupBy(t => t.X).OrderBy(t => t.Key))
        {
            if (b is { } last && grp.Key == last + 1) { b = grp.Key; n += grp.Count(); continue; }
            Flush();
            a = b = grp.Key;
            n = grp.Count();
        }
        Flush();
        return string.Join(", ", parts) + (more > 0 ? $", +{more} more stretches" : "");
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
