using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Nav;

namespace LlmPlayer.Core.Gather;

/// <summary>
/// Where an avoided biome lies, from the blocks the player has seen (fair vision: unseen tiles count for nothing).
/// Vanilla puts a player in a biome by counting that biome's blocks around it (the desert: 1500 sand-type blocks in about a
/// screen), so its border is fuzzy and the zone flag only says "you are in it" once the player already is; explore_caves'
/// avoid used to react only to that flag: seen in game (Hardmode underground desert), started beside it, every walk
/// crossed into it, eight "entered the underground_desert (avoid): turning back" in 45 s, and the next opening lay just
/// past the last turn-back spot each time, deeper in. A cell is in the biome when, within <see cref="Radius"/> tiles, at
/// least <see cref="MinTiles"/> seen blocks are typical of it (<see cref="BiomeTile"/>) and they make up at least
/// <see cref="SharePct"/>% of the seen solid blocks there.
/// </summary>
public static class BiomeMask
{
    public const int Radius = 10, MinTiles = 12, SharePct = 30;
    /// <summary>Tiles the cells found are grown by (Chebyshev): the fringe where few blocks are seen yet (a corridor's
    /// lit walls) and a margin off the border. Seen in an engine run: a tunnel start 23 tiles inside the avoided desert
    /// wasn't in the cells (too few of its blocks seen), and the tunnel went on deeper.</summary>
    public const int Grow = 2;

    /// <summary>The biome blocks an avoid name stands for (<c>StateReader.Biome</c> names, spaces as underscores);
    /// None: no block signature (hive, meteorite, underworld, ocean …: only the zone flag tells).</summary>
    public static BiomeTile For(string name) => name.Replace(' ', '_').ToLowerInvariant() switch
    {
        "desert" or "underground_desert" => BiomeTile.Desert,
        "jungle" or "underground_jungle" => BiomeTile.Jungle,
        "snow" or "ice" or "underground_snow" => BiomeTile.Snow,
        "corruption" => BiomeTile.Corrupt,
        "crimson" => BiomeTile.Crimson,
        "hallow" => BiomeTile.Hallow,
        "dungeon" => BiomeTile.Dungeon,
        "glowing_mushroom" or "mushroom" => BiomeTile.Mushroom,
        _ => BiomeTile.None,
    };

    public static BiomeTile For(IEnumerable<string> names)
    {
        var b = BiomeTile.None;
        foreach (var n in names) b |= For(n);
        return b;
    }

    /// <summary>The cells of <paramref name="area"/> in a biome of <paramref name="want"/> (null when none is).</summary>
    public static CellMask? Build(ITileGrid g, GridRect area, BiomeTile want)
    {
        if (want == BiomeTile.None || area.IsEmpty) return null;
        // Summed-area tables over the area grown by the radius: biome blocks and seen solid blocks.
        int x0 = area.X0 - Radius, y0 = area.Y0 - Radius, w = area.Width + 2 * Radius, h = area.Height + 2 * Radius;
        var bio = new int[(w + 1) * (h + 1)];
        var sol = new int[(w + 1) * (h + 1)];
        int any = 0;
        for (int y = 0; y < h; y++)
        {
            int rb = 0, rs = 0;
            for (int x = 0; x < w; x++)
            {
                var t = g.Get(x0 + x, y0 + y);
                if (t.Kind == TileKind.Solid)
                {
                    rs++;
                    if ((t.Biome & want) != 0) { rb++; any++; }
                }
                int i = (y + 1) * (w + 1) + x + 1;
                bio[i] = bio[i - (w + 1)] + rb;
                sol[i] = sol[i - (w + 1)] + rs;
            }
        }
        if (any < MinTiles) return null;
        int aw = area.Width, ah = area.Height;
        var core = new bool[aw * ah];
        bool anyCore = false;
        for (int y = 0; y < ah; y++)
            for (int x = 0; x < aw; x++)
            {
                // Window [x, x + 2R] x [y, y + 2R] in table coordinates (cell (x + R, y + R) at its centre).
                int b = Sum(bio, w, x, y, x + 2 * Radius + 1, y + 2 * Radius + 1);
                if (b < MinTiles) continue;
                int s = Sum(sol, w, x, y, x + 2 * Radius + 1, y + 2 * Radius + 1);
                if (b * 100 >= SharePct * s) { core[y * aw + x] = true; anyCore = true; }
            }
        if (!anyCore) return null;
        // Grow (separable: rows, then columns).
        var rows = new bool[aw * ah];
        for (int y = 0; y < ah; y++)
        {
            int last = int.MinValue / 2;
            for (int x = 0; x < aw; x++)
            {
                if (core[y * aw + x]) last = x;
                if (x - last <= Grow) rows[y * aw + x] = true;
            }
            last = int.MaxValue / 2;
            for (int x = aw - 1; x >= 0; x--)
            {
                if (core[y * aw + x]) last = x;
                if (last - x <= Grow) rows[y * aw + x] = true;
            }
        }
        var mask = new CellMask(area.X0, area.Y0, aw, ah);
        for (int x = 0; x < aw; x++)
        {
            int last = int.MinValue / 2;
            for (int y = 0; y < ah; y++)
            {
                if (rows[y * aw + x]) last = y;
                if (y - last <= Grow) mask.Set(area.X0 + x, area.Y0 + y);
            }
            last = int.MaxValue / 2;
            for (int y = ah - 1; y >= 0; y--)
            {
                if (rows[y * aw + x]) last = y;
                if (last - y <= Grow) mask.Set(area.X0 + x, area.Y0 + y);
            }
        }
        return mask;
    }

    private static int Sum(int[] t, int w, int xa, int ya, int xb, int yb) =>
        t[yb * (w + 1) + xb] - t[ya * (w + 1) + xb] - t[yb * (w + 1) + xa] + t[ya * (w + 1) + xa];
}
