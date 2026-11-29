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
    /// <param name="g">The grid, for the bridge rule (no block under either foot); without it that rule is skipped.</param>
    public static bool Endangers(IReadOnlySet<TilePoint> region, TilePoint target, TilePoint stand, ITileGrid? g = null)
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
        // No block under either foot (a platform, or one still to be built) and the lava's way runs through the floor
        // row: standing on a bridge over the pool. Seen in the engine test "Underworld end to end": the far crust tiles
        // were mined from platforms move_to laid into the just-mined crust row; the sweep after the mine stepped to a
        // platform's edge and the player dropped into the pool (2-3 x 64 damage, one death in 3 runs). One foot on a
        // block holds the body (a ledge above a pit that fills).
        var f0 = new TilePoint(stand.X, stand.Y + 1);
        var f1 = new TilePoint(stand.X + 1, stand.Y + 1);
        if (g != null && (region.Contains(f0) || region.Contains(f1)) && !g.Get(f0).BlocksBody && !g.Get(f1).BlocksBody)
            return true;
        for (int dy = 0; dy < 3; dy++)
            for (int dx = 0; dx < 2; dx++)
                if (region.Contains(new TilePoint(stand.X + dx, stand.Y - dy))) return true;
        return false;
    }

    /// <summary>Rows under a floor cell that isn't a block <see cref="UnsafeStand"/> looks down for lava.</summary>
    public const int FloorScan = 6;

    /// <summary>
    /// Is a stand (feet-left tile) itself exposed to lava, whatever is mined from it? True when a body cell holds lava,
    /// or when one of the two floor cells isn't a block (a platform, open air, a cell where a platform would be built)
    /// and lava lies under it within <see cref="FloorScan"/> rows before the next block: one step, a drop through the
    /// platform or the lava filling that cell puts the player in it. A floor of blocks over lava (a crust) is
    /// <see cref="Endangers"/>' business (only mining it opens the way). Unknown cells stop the scan (no lava seen).
    /// For players without lava immunity; seen in the engine test "Underworld end to end": crust tiles mined from a
    /// platform laid over the pool, then the walk off the platform's edge into the lava.
    /// </summary>
    /// <param name="oneBlockHolds">A stand with one foot on a block is fine (standing still to grab a drop, never for
    /// working: a walk's last step or the sweep slid off such stands in engine scenarios 64 and 66).</param>
    public static bool UnsafeStand(ITileGrid g, TilePoint stand, bool oneBlockHolds = false)
    {
        for (int dy = 0; dy < 3; dy++)
            for (int dx = 0; dx < 2; dx++)
                if (g.Get(stand.X + dx, stand.Y - dy).Kind == TileKind.Lava) return true;
        int fy = stand.Y + 1;
        bool b0 = g.Get(stand.X, fy).BlocksBody, b1 = g.Get(stand.X + 1, fy).BlocksBody;
        if (g.Get(stand.X, fy).Kind == TileKind.Lava || g.Get(stand.X + 1, fy).Kind == TileKind.Lava) return true;
        if (oneBlockHolds && (b0 || b1)) return false;
        // A 1-wide gap between blocks: the 1.25-tile hitbox can't go in (the pathfinder's OverLava rule); the rim of a
        // released half tile's hole in a vein (engine scenario 50).
        if (b0 && !b1 && g.Get(stand.X + 2, fy).BlocksBody) return false;
        if (b1 && !b0 && g.Get(stand.X - 1, fy).BlocksBody) return false;
        // Either foot over lava counts, even with the other on a block: a relaxed rule (one block underfoot is enough)
        // brought the touches back in engine scenarios 64 and 66 (the walk's last step or the drop sweep ended half on
        // a platform over the pool and slid off). Costs a few tiles at a pit's bottom (scenario 50: 12 of 15).
        for (int dx = 0; dx < 2; dx++)
            for (int r = 1; r <= FloorScan + 1; r++)
            {
                var t = g.Get(stand.X + dx, stand.Y + r);
                if (t.Kind == TileKind.Lava) return true;
                if (t.BlocksBody || t.Kind == TileKind.Unknown) break;
            }
        return false;
    }

    /// <summary>The nearest stand (Manhattan distance, within <paramref name="radius"/>) that
    /// <see cref="Nav.Pathfinder.CanStand(ITileGrid, TilePoint)"/> and isn't <see cref="UnsafeStand"/>: where to step
    /// back to when a mine left the player over lava. Null if there is none.</summary>
    public static TilePoint? NearestSafeStand(ITileGrid g, TilePoint from, int radius = 10)
    {
        TilePoint? best = null;
        int bestCost = int.MaxValue;
        for (int y = from.Y - radius; y <= from.Y + radius; y++)
            for (int x = from.X - radius; x <= from.X + radius; x++)
            {
                // Higher up costs a little more (climbing), lower a little more too (a drop), sideways least.
                int cost = Math.Abs(x - from.X) * 2 + Math.Abs(y - from.Y) * 3;
                if (cost >= bestCost) continue;
                var s = new TilePoint(x, y);
                if (!Nav.Pathfinder.CanStand(g, s) || UnsafeStand(g, s)) continue;
                // Both feet on blocks beats one over the edge.
                if (!g.Get(x, y + 1).BlocksBody || !g.Get(x + 1, y + 1).BlocksBody) cost += 5;
                if (cost >= bestCost) continue;
                bestCost = cost;
                best = s;
            }
        return best;
    }

    /// <summary>Does the flow region hold a dry pocket lava is about to cover: a cell without lava with a block right
    /// under it (somewhere a walk could step)? Then the miner waits for the lava to settle before walking on (engine
    /// scenario 86: a walk planned at once stepped into the shore's mined floor tiles as the pool flowed in). Holes over
    /// the pool itself (a mined crust) are no such place, and waiting there let the drops sink (scenario 51).</summary>
    public static bool FloodsAFloor(ITileGrid g, IReadOnlySet<TilePoint> region)
    {
        foreach (var c in region)
            if (g.Get(c).Kind != TileKind.Lava && g.Get(c.X, c.Y + 1).BlocksBody) return true;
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
