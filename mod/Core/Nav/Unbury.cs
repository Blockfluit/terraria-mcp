using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Nav;

/// <summary>The tiles the hitbox overlaps (inclusive tile rectangle).</summary>
public readonly record struct BodyTiles(int Left, int Top, int Right, int Bottom)
{
    public bool Contains(int x, int y) => x >= Left && x <= Right && y >= Top && y <= Bottom;
}

/// <param name="Buried">Blocks are inside the body: the reflex owns the controls.</param>
/// <param name="Mine">The tile to swing the pickaxe at this tick (null: nothing to mine, only walk).</param>
/// <param name="Walk">-1 / +1: walk out that way while mining (a body inside tiles isn't held by them sideways:
/// vanilla only stops a move INTO a tile it wasn't overlapping); 0: stay.</param>
/// <param name="Inside">How many solid blocks overlap the body.</param>
/// <param name="Suffocating">One of them is sand/silt/slush (vanilla's Suffocation: 20 life/s).</param>
public readonly record struct UnburyStep(bool Buried, TilePoint? Mine, int Walk, int Inside, bool Suffocating);

/// <summary>
/// The dig-out decision of the suffocation reflex. A body whose hitbox is inside Sand, Silt or Slush suffocates
/// (wiki: Suffocation, "as long as the player's hitbox intersects with any Sand Blocks, Silt Blocks, and Slush Blocks",
/// 20 life per second; checked in the engine: one silt tile at the feet is enough). A death in play: 391 life gone in
/// ~20 s after silt came down in a cave pocket, and nothing reacted.
/// <list type="bullet">
/// <item>Buried = a full solid block overlaps the hitbox (a falling block at once; any other block only when the caller
/// saw it there for a while, <paramref name="includeRock"/>): slopes, half blocks, platforms, doors and protected
/// tiles never count.</item>
/// <item>Mine the blocks in the body, falling blocks first, top row first (the head), nearer the open side first.
/// What still comes down lands in the same cells and is mined in turn.</item>
/// <item>Walk out toward the side whose next column is open at body height (a stack keeps falling into the old
/// columns); with both sides shut, after <see cref="SideDigAfter"/> blocks mined without getting free, dig sideways
/// through the side with the fewest diggable blocks.</item>
/// </list>
/// Pure: grid + hitbox in, one step out. Fair: only tiles in or beside the body (felt even in the dark).
/// </summary>
public static class Unbury
{
    /// <summary>Hitbox pixels left out on every side: a body resting against a wall or on a floor overlaps nothing.</summary>
    public const float InsetPx = 2f;
    /// <summary>Blocks mined out of the body without getting free before digging sideways (a stack keeps coming).</summary>
    public const int SideDigAfter = 4;

    public static BodyTiles Body(float px, float py, float widthPx, float heightPx) =>
        new((int)MathF.Floor((px + InsetPx) / 16f), (int)MathF.Floor((py + InsetPx) / 16f),
            (int)MathF.Floor((px + widthPx - InsetPx - 0.01f) / 16f), (int)MathF.Floor((py + heightPx - InsetPx - 0.01f) / 16f));

    private static bool Blocks(TileInfo t, bool includeRock) =>
        t.Kind == TileKind.Solid && !t.IsLowTop && t.Slope == TileSlope.None && !t.Door && (t.Falling || (includeRock && !t.Protected));

    private static bool Minable(TileInfo t, int pick) => !t.Protected && t.PickPowerRequired <= pick;

    /// <summary>Solid blocks inside the body (see the class remarks).</summary>
    public static List<TilePoint> Inside(ITileGrid g, BodyTiles b, bool includeRock)
    {
        var list = new List<TilePoint>();
        for (int y = b.Top; y <= b.Bottom; y++)
            for (int x = b.Left; x <= b.Right; x++)
                if (Blocks(g.Get(x, y), includeRock)) list.Add(new TilePoint(x, y));
        return list;
    }

    /// <summary>Solid cells in the column beside the body on side <paramref name="dir"/> at body height; -1 when one of
    /// them can't be dug (too hard, protected), lava or a hazard is there.</summary>
    public static int SideBlocks(ITileGrid g, BodyTiles b, int dir, int pick)
    {
        int x = dir < 0 ? b.Left - 1 : b.Right + 1, n = 0;
        for (int y = b.Top; y <= b.Bottom; y++)
        {
            var t = g.Get(x, y);
            if (t.Kind is TileKind.Lava or TileKind.Hazard or TileKind.Unknown) return -1;
            if (t.Kind != TileKind.Solid) continue;
            if (!Minable(t, pick)) return -1;
            n++;
        }
        return n;
    }

    /// <param name="minedSoFar">Blocks this dig-out already mined out of the body.</param>
    /// <param name="keepDir">The way it walks already (kept while that side stays usable).</param>
    public static UnburyStep Decide(ITileGrid g, BodyTiles b, int pick, bool includeRock, int minedSoFar = 0, int keepDir = 0)
    {
        var inside = Inside(g, b, includeRock);
        if (inside.Count == 0) return default;
        bool suffocating = inside.Any(t => g.Get(t.X, t.Y).Falling);
        int left = SideBlocks(g, b, -1, pick), right = SideBlocks(g, b, 1, pick);
        // The open side (nothing to dig there); else, once mining in place doesn't free the body, the cheaper side.
        int walk = left == 0 && right == 0 ? (keepDir != 0 ? keepDir : NearerSide(inside, b))
            : left == 0 ? -1 : right == 0 ? 1 : 0;
        TilePoint? side = null;
        if (walk == 0 && minedSoFar >= SideDigAfter && (left > 0 || right > 0))
        {
            int dir = keepDir != 0 && (keepDir < 0 ? left : right) > 0 ? keepDir
                : left > 0 && (right <= 0 || left <= right) ? -1 : 1;
            int x = dir < 0 ? b.Left - 1 : b.Right + 1;
            for (int y = b.Top; y <= b.Bottom && side == null; y++)
                if (g.Get(x, y).Kind == TileKind.Solid) side = new TilePoint(x, y);
            walk = dir;
        }
        // In the body: sand/silt first (it is what hurts), the head's row first, then the column on the way out.
        TilePoint? mine = inside
            .Where(t => Minable(g.Get(t.X, t.Y), pick))
            .OrderBy(t => g.Get(t.X, t.Y).Falling ? 0 : 1)
            .ThenBy(t => t.Y)
            .ThenBy(t => walk > 0 ? -t.X : t.X)
            .Select(t => (TilePoint?)t).FirstOrDefault();
        // Digging sideways alternates with the body's own blocks, so the head stays free while the way out opens.
        if (side != null && (mine == null || minedSoFar % 2 == 1)) mine = side;
        return new UnburyStep(true, mine, walk, inside.Count, suffocating);
    }

    /// <summary>Away from the buried columns: the side opposite the column holding most of the blocks.</summary>
    private static int NearerSide(List<TilePoint> inside, BodyTiles b)
    {
        int l = inside.Count(t => t.X == b.Left), r = inside.Count(t => t.X == b.Right);
        return b.Left == b.Right ? 1 : l > r ? 1 : r > l ? -1 : 1;
    }
}
