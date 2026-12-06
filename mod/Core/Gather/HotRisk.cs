using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Gather;

/// <summary>
/// Blocks that burn on touch (<see cref="TileInfo.Hot"/>: Hellstone, Hellstone Brick, Meteorite; only set for a player
/// without fire-block immunity, <c>Player.fireWalk</c>: Obsidian Skull and its upgrades, the Obsidian Skin buff).
/// Wiki (terraria.wiki.gg Burning, Hellstone, Meteorite): touching one, standing on it or pressing against it, gives
/// the Burning debuff for as long as the contact lasts: 30 life a second (5 every 0.17 s) and slowed movement.
/// Instance 0 died of it ("Burnt to a crisp", 400 life in about 25 s): mine_vein on Hellstone worked from stands on and
/// against the vein in the pit it dug, with the lava each mined tile leaves (half a tile, 80 damage a touch) on top.
/// So without immunity a hot block is never a stand and never touched: this is the stand rule every tile worker and
/// every reflex walk uses (the pathfinder has its own, <see cref="Nav.Pathfinder.HotTouchPenalty"/>).
/// </summary>
public static class HotRisk
{
    /// <summary>Burning's life loss per second (wiki "Burning").</summary>
    public const int BurningLifePerSecond = 30;

    /// <summary>Reason prefix of a tile given up because every stand in reach touches a hot block.</summary>
    public const string Reason = "hot";

    /// <summary>What gets a player past the rule (for refusals).</summary>
    public const string Remedy = "needs an Obsidian Skin Potion or an Obsidian Skull (fire-block immunity), or place blocks to stand on";

    /// <summary>Does a body standing at <paramref name="stand"/> (feet-left tile; 2 wide, 3 tall) touch a hot block:
    /// one of the two floor tiles, a tile beside one of the three body rows (a wall pressed against), or one of the two
    /// tiles over the head (a hop). <paramref name="margin"/>: also the four corner tiles (a stand to work from for
    /// seconds: the hitbox, 1.25 tiles wide, stops a few pixels off the stand's middle).</summary>
    public static bool Touches(ITileGrid g, TilePoint stand, bool margin = false)
    {
        int x = stand.X, y = stand.Y;
        bool H(int tx, int ty) => Hurts(g.Get(tx, ty));
        if (H(x, y + 1) || H(x + 1, y + 1)) return true;
        for (int r = y - 2; r <= y; r++)
            if (H(x - 1, r) || H(x + 2, r)) return true;
        if (H(x, y - 3) || H(x + 1, y - 3)) return true;
        return margin && (H(x - 1, y + 1) || H(x + 2, y + 1) || H(x - 1, y - 3) || H(x + 2, y - 3));
    }

    /// <summary>Does a hitbox (pixels: left, top, width, height) touch a hot block right now? Vanilla's test
    /// (<c>Collision.HurtTiles</c>) counts every tile whose square the box overlaps or touches, edges and corners
    /// included: standing with the hitbox's side flush over the seam to a Hellstone floor tile burns. A pixel of slack
    /// on every side.</summary>
    public static bool TouchesBox(ITileGrid g, float left, float top, float width, float height) =>
        TouchedTile(g, left, top, width, height) != null;

    /// <summary>The hot block a hitbox touches (<see cref="TouchesBox"/>), null if none: the cause to report.</summary>
    public static TilePoint? TouchedTile(ITileGrid g, float left, float top, float width, float height)
    {
        const float Slack = 1f;
        float l = left - Slack, r = left + width + Slack, t = top - Slack, b = top + height + Slack;
        int x0 = (int)MathF.Floor(l / 16f), x1 = (int)MathF.Floor(r / 16f);
        int y0 = (int)MathF.Floor(t / 16f), y1 = (int)MathF.Floor(b / 16f);
        for (int y = y1; y >= y0; y--)
            for (int x = x0; x <= x1; x++)
                if (Hurts(g.Get(x, y))) return new TilePoint(x, y);
        return null;
    }

    /// <summary>Hurts on touch: a hot block, or a touch-damage hazard (Spikes, temple Wooden Spikes 80 a touch, thorns,
    /// cactus; vanilla <c>Collision.HurtTiles</c> counts edges and corners for them too). Not a pressure plate or
    /// Land Mine (glyph '^': harmless beside it) or shimmer.</summary>
    public static bool Hurts(TileInfo t) => t.Hot || IsSpike(t);

    /// <summary>Thorns (Corruption 10, Crimson 10, Jungle 17 touch damage in 1.4.4.9) are cheap to walk through: vanilla
    /// breaks a touched thorn (TileID.Sets.TouchDamageDestroyTile, even during immunity) and hurts once per immunity
    /// window, by <paramref name="raw"/> less <paramref name="defense"/> times <paramref name="defenseFactor"/> (0.5 /
    /// 0.75 expert / 1 master), at least 1. Cheap = <see cref="ThornTouchesAffordable"/> such hits leave the player
    /// alive; the mod then reads thorns as passable air (Thorns flag kept, <see cref="Nav.Pathfinder.ThornCost"/>).</summary>
    public static bool ThornsCheap(int raw, int defense, float defenseFactor, int life) =>
        Math.Max(1, raw - (int)MathF.Ceiling(defense * defenseFactor)) * ThornTouchesAffordable < life;

    /// <summary>Thorn hits <see cref="ThornsCheap"/> wants the current life to cover.</summary>
    public const int ThornTouchesAffordable = 5;

    /// <summary>A touch-damage hazard tile (<see cref="Hurts"/> without the hot blocks).</summary>
    public static bool IsSpike(TileInfo t) => t.Kind == TileKind.Hazard && t.Glyph != '^' && t.Name != "shimmer";

    /// <summary>A stand that neither touches a hot block nor is exposed to lava (<see cref="LavaRisk.UnsafeStand"/>) and
    /// holds the body (<see cref="Nav.Pathfinder.CanStand(ITileGrid, TilePoint)"/>).</summary>
    public static bool SafeStand(ITileGrid g, TilePoint s) =>
        Nav.Pathfinder.CanStand(g, s) && !Touches(g, s, margin: true) && !LavaRisk.UnsafeStand(g, s) && !Hazard(g, s);

    /// <summary>Every <see cref="SafeStand"/> within <paramref name="radius"/> (Chebyshev) of <paramref name="from"/>:
    /// the goal set of the burn reflex's walk. With <paramref name="wet"/>: only stands with water in the body's cells
    /// (On Fire! goes out in water, wiki "On Fire!").</summary>
    public static HashSet<TilePoint> SafeStands(ITileGrid g, TilePoint from, int radius, bool wet = false)
    {
        var set = new HashSet<TilePoint>();
        for (int y = from.Y - radius; y <= from.Y + radius; y++)
            for (int x = from.X - radius; x <= from.X + radius; x++)
            {
                var s = new TilePoint(x, y);
                if (wet ? !WaterStand(g, s) : !SafeStand(g, s)) continue;
                set.Add(s);
            }
        return set;
    }

    /// <summary>The member of <paramref name="stands"/> nearest to <paramref name="from"/> (sideways counts 2, a row
    /// 3: a step aside beats a climb), null if empty.</summary>
    public static TilePoint? Nearest(IEnumerable<TilePoint> stands, TilePoint from)
    {
        TilePoint? best = null;
        int bd = int.MaxValue;
        foreach (var s in stands)
        {
            int d = Math.Abs(s.X - from.X) * 2 + Math.Abs(s.Y - from.Y) * 3;
            if (d < bd) { bd = d; best = s; }
        }
        return best;
    }

    /// <summary>A place to put a fire out: water in the feet row (not over the head: no drowning), nothing hot, no lava,
    /// and something to stand on.</summary>
    private static bool WaterStand(ITileGrid g, TilePoint s)
    {
        if (Touches(g, s, margin: true)) return false;
        var feet0 = g.Get(s.X, s.Y).Kind;
        var feet1 = g.Get(s.X + 1, s.Y).Kind;
        if (feet0 != TileKind.Water && feet1 != TileKind.Water) return false;
        for (int dy = 0; dy < 3; dy++)
            for (int dx = 0; dx < 2; dx++)
            {
                var t = g.Get(s.X + dx, s.Y - dy);
                if (t.BlocksBody || t.Kind is TileKind.Lava or TileKind.Hazard or TileKind.Unknown) return false;
                if (dy == 2 && t.Kind == TileKind.Water) return false;
            }
        return g.Get(s.X, s.Y + 1).IsStandable || g.Get(s.X + 1, s.Y + 1).IsStandable;
    }

    private static bool Hazard(ITileGrid g, TilePoint s)
    {
        for (int dy = 0; dy < 3; dy++)
            for (int dx = 0; dx < 2; dx++)
                if (g.Get(s.X + dx, s.Y - dy).Kind == TileKind.Hazard) return true;
        return false;
    }
}
