using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Gather;

/// <summary>
/// Falling-block awareness for mining (wiki: Sand, Silt and Slush fall when the block under them goes; "Mining any Sand
/// Block supporting additional Sand Blocks will cause an entire stack of Sand Blocks to fall"; a body whose hitbox is in
/// one suffocates, 20 life/s). Seen in play: silt buried the bot in a cave pocket and killed it from 391 life.
/// Checked in the engine: the stack lands as tiles inside the body when the body can't be lifted on top of it (a ceiling
/// over half of it), and world-gen sand/silt that hangs over air comes down as soon as a tile beside it changes.
/// Pure: grid in, yes/no out. Positions are feet-left standing tiles (body = x..x+1, y-2..y).
/// </summary>
public static class FallingBlocks
{
    /// <summary>Rows above the head searched for a hanging falling block.</summary>
    public const int LookRows = 12;

    /// <summary>Falling blocks stacked directly on <paramref name="t"/> (they come down when it is mined).</summary>
    public static int StackOn(ITileGrid g, TilePoint t)
    {
        int n = 0;
        while (n < 64 && g.Get(t.X, t.Y - 1 - n).Falling) n++;
        return n;
    }

    /// <summary>The tile is a falling block or touches one (above, left or right): mining it re-frames them, and a
    /// part that hangs over air falls then.</summary>
    public static bool TouchesFalling(ITileGrid g, TilePoint t) =>
        g.Get(t.X, t.Y).Falling || g.Get(t.X, t.Y - 1).Falling || g.Get(t.X - 1, t.Y).Falling || g.Get(t.X + 1, t.Y).Falling;

    /// <summary>A falling block hangs over the body at <paramref name="stand"/>: the first thing above the head in one
    /// of its two columns, within <see cref="LookRows"/>, is sand/silt/slush with open air under it.</summary>
    public static bool HangsOver(ITileGrid g, TilePoint stand)
    {
        for (int x = stand.X; x <= stand.X + 1; x++)
            for (int y = stand.Y - 3; y >= stand.Y - 2 - LookRows; y--)
            {
                var t = g.Get(x, y);
                if (t.Kind == TileKind.Solid)
                {
                    if (t.Falling) return true;
                    break;
                }
                if (t.Kind is TileKind.Platform or TileKind.Unknown) break; // it lands on a platform; unseen: unknown
            }
        return false;
    }

    /// <summary>
    /// Mining <paramref name="t"/> from <paramref name="stand"/> drops falling blocks onto the body: the tile is above
    /// the head in one of the body's columns, holds a stack, and nothing between would catch it; or the tile touches
    /// sand/silt/slush while a part of it hangs over the body. Step aside first (another stand), then mine.
    /// </summary>
    public static bool Endangers(ITileGrid g, TilePoint t, TilePoint stand)
    {
        if (t.X >= stand.X && t.X <= stand.X + 1 && t.Y < stand.Y - 2 && StackOn(g, t) > 0)
        {
            bool caught = false;
            for (int y = t.Y + 1; y <= stand.Y - 3 && !caught; y++)
                caught = g.Get(t.X, y).Kind is TileKind.Solid or TileKind.Platform;
            if (!caught) return true;
        }
        return TouchesFalling(g, t) && HangsOver(g, stand);
    }
}
