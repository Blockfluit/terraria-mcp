using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Gather;

/// <summary>
/// Where lava can go when a tile is broken, so mining never floods the player's own stand (seen in the engine test
/// "mine a Hellstone vein beside lava in the Underworld": without lava immunity the player died in 2 of 3 runs, standing
/// in the pit the vein left while every mined Hellstone tile poured half a tile of lava into it).
/// <para>Lava gets loose when the broken tile <b>releases</b> some (vanilla: Hellstone mined in the Underworld leaves
/// half a tile of lava, wiki "Hellstone") or when lava <b>touches</b> it (8 neighbours: a wall holding back a pool).
/// Liquid only flows down and sideways, so the flow region is a breadth-first fill from the broken tile through every
/// cell that isn't a solid block, moving down or sideways; it may move up only while it stays at or below the top row
/// of the lava pool that touches the tile (a pool levels out up to its own surface, a released half tile never rises).
/// Sideways spread is capped (<see cref="MaxSide"/>: half a tile spreads thin but still burns on contact; a pool's
/// volume goes further: <see cref="MaxSidePool"/>), falling is capped by <see cref="MaxDown"/>. Unknown cells count as
/// open (conservative).</para>
/// <para>A stand is endangered when one of the body's six cells is in that region, when the broken tile is one of
/// the two floor tiles under the feet (the player drops into the lava's way), or when a cell right under the floor is in
/// the region (a crust over the pool: its floor is lava's next way up). Lava-immune players (Obsidian Skin) skip
/// all of this.</para>
/// </summary>
public static class LavaRisk
{
    public const int MaxSide = 10, MaxSidePool = 40, MaxDown = 40, MaxPoolScan = 400;

    /// <summary>Does breaking <paramref name="target"/> let lava loose at all?</summary>
    /// <param name="releases">The tile itself leaves lava when broken (Hellstone in the Underworld).</param>
    public static bool IsSource(ITileGrid g, TilePoint target, bool releases) => releases || TouchingLava(g, target);

    /// <summary>The cells lava may reach once <paramref name="target"/> is broken; empty if it isn't a source.</summary>
    public static HashSet<TilePoint> FlowRegion(ITileGrid g, TilePoint target, bool releases)
    {
        var region = new HashSet<TilePoint>();
        if (!IsSource(g, target, releases)) return region;

        // The touching pool's top row: lava levels out up to it. A released half tile alone never rises.
        int ceiling = target.Y;
        bool pool = false;
        var poolSeen = new HashSet<TilePoint>();
        var pq = new Queue<TilePoint>();
        foreach (var n in Neighbours8(target))
            if (g.Get(n).Kind == TileKind.Lava && poolSeen.Add(n)) pq.Enqueue(n);
        while (pq.Count > 0 && poolSeen.Count < MaxPoolScan)
        {
            var c = pq.Dequeue();
            pool = true;
            ceiling = Math.Min(ceiling, c.Y);
            foreach (var n in Neighbours4(c))
                if (g.Get(n).Kind == TileKind.Lava && poolSeen.Add(n)) pq.Enqueue(n);
        }
        int side = pool ? MaxSidePool : MaxSide;

        var q = new Queue<TilePoint>();
        region.Add(target);
        q.Enqueue(target);
        while (q.Count > 0)
        {
            var c = q.Dequeue();
            Visit(new TilePoint(c.X, c.Y + 1));
            Visit(new TilePoint(c.X - 1, c.Y));
            Visit(new TilePoint(c.X + 1, c.Y));
            if (c.Y - 1 >= ceiling) Visit(new TilePoint(c.X, c.Y - 1));
        }
        return region;

        void Visit(TilePoint n)
        {
            if (Math.Abs(n.X - target.X) > side || n.Y - target.Y > MaxDown) return;
            if (region.Contains(n) || g.Get(n).BlocksBody) return;
            region.Add(n);
            q.Enqueue(n);
        }
    }

    /// <summary>Would the player standing at <paramref name="stand"/> (feet-left tile) be caught by lava from
    /// breaking <paramref name="target"/>, given its <paramref name="region"/> (<see cref="FlowRegion"/>)?</summary>
    public static bool Endangers(IReadOnlySet<TilePoint> region, TilePoint target, TilePoint stand)
    {
        if (region.Count == 0) return false;
        if (target.Y == stand.Y + 1 && (target.X == stand.X || target.X == stand.X + 1)) return true;
        // Standing on a crust over the lava (an Obsidian sheet made by a Water Bucket on a pool): the cells under the
        // floor are in the lava's reach, and the floor itself is the next tile to mine. Seen in the engine test
        // "Underworld end to end": mine_area walked out onto the crust for the far tiles, mined them from there and was
        // left on a last tile over the pool; the next walk stepped into the lava (2 x 64 damage in 3 of 4 runs).
        for (int dx = 0; dx < 2; dx++)
        {
            var floor = new TilePoint(stand.X + dx, stand.Y + 1);
            // Only a solid floor tile (region cells are never solid) with the lava's way right under it.
            if (!region.Contains(floor) && region.Contains(new TilePoint(floor.X, floor.Y + 1))) return true;
        }
        for (int dy = 0; dy < 3; dy++)
            for (int dx = 0; dx < 2; dx++)
                if (region.Contains(new TilePoint(stand.X + dx, stand.Y - dy))) return true;
        return false;
    }

    private static bool TouchingLava(ITileGrid g, TilePoint t)
    {
        foreach (var n in Neighbours8(t))
            if (g.Get(n).Kind == TileKind.Lava) return true;
        return false;
    }

    private static IEnumerable<TilePoint> Neighbours8(TilePoint t)
    {
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if (dx != 0 || dy != 0) yield return new TilePoint(t.X + dx, t.Y + dy);
    }

    private static IEnumerable<TilePoint> Neighbours4(TilePoint t)
    {
        yield return new TilePoint(t.X - 1, t.Y);
        yield return new TilePoint(t.X + 1, t.Y);
        yield return new TilePoint(t.X, t.Y - 1);
        yield return new TilePoint(t.X, t.Y + 1);
    }
}
