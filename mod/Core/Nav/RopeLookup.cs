using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Nav;

/// <param name="Col">The rope's column.</param>
/// <param name="Top">Its highest row.</param>
/// <param name="Bottom">Its lowest row.</param>
public readonly record struct RopeFound(int Col, int Top, int Bottom);

/// <summary>
/// Before any rope is hung for a descent: is there one already? Seen in play: in a 2-wide shaft with a rope in its left
/// column, descents hung a second rope in the other column (each picked its rope column from the stand: the column
/// beside a wall, the drop's inner column, the body's left column) instead of using or extending the one there.
/// Rule: a rope in either column of the body that goes down (the shaft's two columns), from the head down to
/// <see cref="Below"/> rows under the feet (through the floor: a rope that starts in the hole under a floor counts),
/// is THE rope of that drop: ride it, and hang more only on its own column (above its top / below its end). Never a
/// new rope beside it. Pure: fair grid in.
/// </summary>
public static class RopeLookup
{
    /// <summary>Rows above the feet where the rope may start (the grab row is 3 above the feet).</summary>
    public const int Above = 3;
    /// <summary>Rows under the feet searched for the rope's top (a rope that starts in the hole under the floor).</summary>
    public const int Below = 8;

    /// <summary>The rope chain in <paramref name="col"/> that has a tile in rows <paramref name="from"/>..<paramref name="to"/>.</summary>
    public static RopeFound? InColumn(ITileGrid g, int col, int from, int to)
    {
        for (int r = from; r <= to; r++)
        {
            if (!g.Get(col, r).Rope) continue;
            int top = r, bottom = r;
            while (top - 1 > r - 8192 && g.Get(col, top - 1).Rope) top--;
            while (bottom + 1 < r + 8192 && g.Get(col, bottom + 1).Rope) bottom++;
            return new RopeFound(col, top, bottom);
        }
        return null;
    }

    /// <summary>The existing rope for a body going down at <paramref name="body"/> (feet-left; columns x and x + 1):
    /// the one reaching deeper when both columns hold one (the left one on a tie). Null: none.</summary>
    public static RopeFound? InBody(ITileGrid g, TilePoint body, int below = Below)
    {
        var a = InColumn(g, body.X, body.Y - Above, body.Y + below);
        var b = InColumn(g, body.X + 1, body.Y - Above, body.Y + below);
        if (a is { } l && b is { } r) return r.Bottom > l.Bottom ? r : l;
        return a ?? b;
    }

    /// <summary>The column a descent of the body at <paramref name="body"/> hangs its rope in: the existing rope's, else
    /// <paramref name="fallback"/> (the caller's own choice: beside a wall, the drop's inner column …).</summary>
    public static int Column(ITileGrid g, TilePoint body, int fallback, int below = Below) =>
        InBody(g, body, below)?.Col ?? fallback;
}
