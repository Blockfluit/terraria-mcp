using LlmPlayer.Core.Nav;

namespace LlmPlayer.Nav;

/// <summary>
/// The hellevator columns this session knows (dig_column / clear_column register theirs): walks never place platforms
/// or blocks inside one (<see cref="PathOptions.NoBuild"/>), because anything left in the column stops every later
/// fall (seen in play: move_to built ~120 platform stairs down a 330-row column). In memory only; after a reload
/// <see cref="ShaftFall.OpenColumn"/> still finds the column under the stand from the map.
/// </summary>
public static class ShaftColumns
{
    private static readonly List<TileRect> Known = new();

    public static IReadOnlyList<TileRect> All => Known;

    /// <summary>Register (or grow) the column x..x+width-1 from row top to bottom.</summary>
    public static void Note(int x, int width, int top, int bottom)
    {
        for (int i = 0; i < Known.Count; i++)
        {
            var r = Known[i];
            if (r.X0 != x || r.X1 != x + width - 1 || bottom < r.Y0 - 3 || top > r.Y1 + 3) continue;
            Known[i] = new TileRect(x, Math.Min(r.Y0, top), x + width - 1, Math.Max(r.Y1, bottom));
            return;
        }
        Known.Add(new TileRect(x, top, x + width - 1, bottom));
        if (Known.Count > 32) Known.RemoveAt(0);
    }

    public static void Clear() => Known.Clear();
}
