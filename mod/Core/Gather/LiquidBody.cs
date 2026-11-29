using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Gather;

/// <summary>
/// A connected body of one liquid (water, honey or lava) as the player knows it: the cells reading as that liquid in
/// the fair-vision grid, 4-connected from a start cell. <see cref="OpenEdge"/>: it touches unknown cells or the scan cap,
/// so it may be bigger than counted (a lake running off screen). Used by dig_column's stop report and drain.
/// </summary>
public sealed record LiquidBody(TileKind Kind, IReadOnlyList<TilePoint> Cells, bool OpenEdge, int Top, int Bottom, int MinX, int MaxX)
{
    public int Tiles => Cells.Count;
    public string KindName => Kind switch { TileKind.Lava => "lava", TileKind.Honey => "honey", _ => "water" };

    public static bool IsLiquid(TileKind k) => k is TileKind.Water or TileKind.Lava or TileKind.Honey;

    /// <summary>The body containing <paramref name="start"/> (null: no liquid there), at most <paramref name="cap"/> cells.</summary>
    public static LiquidBody? Measure(ITileGrid g, TilePoint start, int cap = 600)
    {
        var kind = g.Get(start).Kind;
        if (!IsLiquid(kind)) return null;
        var seen = new HashSet<TilePoint> { start };
        var q = new Queue<TilePoint>();
        q.Enqueue(start);
        var cells = new List<TilePoint>();
        bool open = false;
        int top = start.Y, bottom = start.Y, minX = start.X, maxX = start.X;
        while (q.Count > 0)
        {
            var c = q.Dequeue();
            cells.Add(c);
            top = Math.Min(top, c.Y); bottom = Math.Max(bottom, c.Y);
            minX = Math.Min(minX, c.X); maxX = Math.Max(maxX, c.X);
            foreach (var n in new[] { new TilePoint(c.X - 1, c.Y), new TilePoint(c.X + 1, c.Y), new TilePoint(c.X, c.Y - 1), new TilePoint(c.X, c.Y + 1) })
            {
                if (seen.Contains(n)) continue;
                var k = g.Get(n).Kind;
                if (k == TileKind.Unknown) { open = true; continue; }
                if (k != kind) continue;
                if (seen.Count >= cap) { open = true; continue; }
                seen.Add(n);
                q.Enqueue(n);
            }
        }
        return new LiquidBody(kind, cells, open, top, bottom, minX, maxX);
    }

    /// <summary>"water pocket of ~12 tiles (rows 150-153, x 4497-4502)" (+ "or more: it runs into unseen tiles").</summary>
    public string Describe() =>
        $"{KindName} {(Tiles >= 200 ? "body" : "pocket")} of {(OpenEdge ? "at least " : "~")}{Tiles} tiles (rows {Top}-{Bottom}, x {MinX}-{MaxX})"
        + (OpenEdge ? ", running on into unseen tiles" : "");
}
