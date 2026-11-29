using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Gather;

/// <summary>A drain channel: <see cref="Path"/> runs from the cell beside the liquid body's low end to the first cell of
/// the open space it empties into (<see cref="Into"/>); <see cref="Dig"/> are the solid cells of it in dig order (far
/// end first, the one touching the liquid last, so nothing flows until the channel is complete).</summary>
public sealed record ChannelPlan(IReadOnlyList<TilePoint> Path, IReadOnlyList<TilePoint> Dig, TilePoint Into, int Capacity, bool CapacityOpen);

/// <summary>
/// drain's planner: move a liquid body away by gravity. A 1-wide channel from the body's lowest row (a cell beside or
/// under it) that only goes down or sideways, never up, through diggable rock, into a seen open space whose cells lie
/// below the body's lowest row and that holds the volume (air counted from the channel's end, only below that row; an
/// edge into unseen tiles counts as "at least"); unseen cells on the way are dug like rock (dark rock: mining reveals it). Never into or beside the cells to keep dry (the main shaft's columns
/// and walls, the player's body): neither the channel nor the space it fills may touch them.
/// </summary>
public static class DrainPlanner
{
    public const int MaxChannel = 60, CapacityScan = 4000;

    /// <param name="keepDry">Cells no liquid may reach (the shaft: its columns, its side walls; the player's stand).</param>
    public static ChannelPlan? Channel(ITileGrid g, LiquidBody body, Func<TilePoint, bool> keepDry, int pickPower, out string why)
    {
        why = "";
        if (body.Kind == TileKind.Lava)
        {
            why = "lava is never channelled (a lava channel can open beside the player): use method bucket (Empty Buckets) or a Water Bucket on it";
            return null;
        }
        var set = new HashSet<TilePoint>(body.Cells);
        var prev = new Dictionary<TilePoint, TilePoint?>();
        var dist = new Dictionary<TilePoint, int>();
        var q = new Queue<TilePoint>();
        foreach (var c in body.Cells.Where(c => c.Y == body.Bottom))
            foreach (var n in new[] { new TilePoint(c.X, c.Y + 1), new TilePoint(c.X - 1, c.Y), new TilePoint(c.X + 1, c.Y) })
            {
                if (set.Contains(n) || prev.ContainsKey(n) || !(Diggable(g.Get(n), pickPower) || g.Get(n).Kind == TileKind.Unknown) || keepDry(n)) continue;
                prev[n] = null;
                dist[n] = 1;
                q.Enqueue(n);
            }
        if (q.Count == 0) { why = "no diggable rock beside the bottom of the liquid to start a channel"; return null; }
        string? rejected = null;
        while (q.Count > 0)
        {
            var c = q.Dequeue();
            if (dist[c] >= MaxChannel) continue;
            foreach (var n in new[] { new TilePoint(c.X, c.Y + 1), new TilePoint(c.X - 1, c.Y), new TilePoint(c.X + 1, c.Y) })
            {
                if (prev.ContainsKey(n) || set.Contains(n) || keepDry(n)) continue;
                var t = g.Get(n);
                if (t.Kind == TileKind.Air && !t.Occupied && n.Y > body.Bottom)
                {
                    var cap = Capacity(g, n, body.Bottom, keepDry, set, out bool open, out bool wet);
                    if (wet) { rejected = $"the open space at {n} reaches the cells to keep dry"; prev[n] = c; continue; }
                    if (cap < body.Tiles && !open) { rejected = $"the open space at {n} holds only ~{cap} of {body.Tiles} tiles"; prev[n] = c; continue; }
                    prev[n] = c;
                    var path = new List<TilePoint>();
                    for (TilePoint? p = c; p is { } pp; p = prev[pp]) path.Add(pp);
                    path.Reverse(); // body end first
                    var dig = path.Where(p => g.Get(p).Kind is TileKind.Solid or TileKind.Unknown).Reverse().ToList();
                    path.Add(n);
                    return new ChannelPlan(path, dig, n, cap, open);
                }
                // Unseen cells (dark rock between the liquid and the space) are dug like rock: mining reveals them.
                if (!Diggable(t, pickPower) && t.Kind != TileKind.Unknown && !(t.Kind == TileKind.Air && !t.Occupied)) continue;
                prev[n] = c;
                dist[n] = dist[c] + 1;
                q.Enqueue(n);
            }
        }
        why = rejected ?? $"no seen open space below row {body.Bottom} within {MaxChannel} tiles of channel (light or explore below first, or use buckets)";
        return null;
    }

    private static bool Diggable(TileInfo t, int power) =>
        t.Kind == TileKind.Solid && !t.Protected && t.PickPowerRequired <= power && !t.LavaSource;

    /// <summary>Known air cells 4-connected to <paramref name="from"/> below row <paramref name="level"/> (where the
    /// drained liquid ends up). <paramref name="open"/>: it runs into unseen tiles or past the scan cap;
    /// <paramref name="wet"/>: it reaches a keep-dry cell (or other liquid of the body itself).</summary>
    public static int Capacity(ITileGrid g, TilePoint from, int level, Func<TilePoint, bool> keepDry, HashSet<TilePoint> body,
        out bool open, out bool wet)
    {
        open = wet = false;
        var seen = new HashSet<TilePoint> { from };
        var q = new Queue<TilePoint>();
        q.Enqueue(from);
        int n = 0;
        while (q.Count > 0)
        {
            var c = q.Dequeue();
            n++;
            if (n >= CapacityScan) { open = true; break; }
            foreach (var m in new[] { new TilePoint(c.X - 1, c.Y), new TilePoint(c.X + 1, c.Y), new TilePoint(c.X, c.Y - 1), new TilePoint(c.X, c.Y + 1) })
            {
                if (m.Y <= level || seen.Contains(m)) continue;
                var t = g.Get(m);
                if (t.Kind == TileKind.Unknown) { open = true; continue; }
                if (t.Kind is not (TileKind.Air or TileKind.Water or TileKind.Honey)) continue;
                if (keepDry(m) || body.Contains(m)) { wet = true; continue; }
                seen.Add(m);
                q.Enqueue(m);
            }
        }
        return n;
    }

    /// <summary>The cells to keep dry for a main column at x..x+width-1 (its two side walls too), every row.</summary>
    public static Func<TilePoint, bool> KeepColumnDry(int x, int width) => p => p.X >= x - 1 && p.X <= x + width;
}
