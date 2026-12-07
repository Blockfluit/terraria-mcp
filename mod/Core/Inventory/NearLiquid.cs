namespace LlmPlayer.Core.Inventory;

/// <summary>
/// Vanilla's "Near Water/Lava/Honey" crafting condition (<c>Player.AdjTiles</c>, 1.4.4.9): a tile holding MORE than 200 of
/// 255 liquid of that kind (or a Sink for water) in columns center-4..center+4 and rows standRow-3..standRow+2
/// (standRow = the row under the feet). Seen in play: Bottled Water refused "Near Water" beside a 2-tile trace of water
/// on a platform (too shallow), worked standing in a pool; the refusal now says the rule and the nearest full tile. Pure.
/// </summary>
public static class NearLiquid
{
    public const int MinAmount = 201, Dx = 4, Up = 3, Down = 2;

    /// <summary>Vanilla's box test for one tile (center column <paramref name="cx"/>, row under the feet <paramref name="standRow"/>).</summary>
    public static bool InBox(int x, int y, int cx, int standRow) =>
        Math.Abs(x - cx) <= Dx && y >= standRow - Up && y < standRow + Down + 1;

    /// <summary>" (vanilla: … ; nearest full enough: (x,y) N tiles away; too shallow here: (x,y) 90/255)".
    /// <paramref name="amountAt"/> gives the liquid of this kind at a SEEN tile (0 none), null for unseen tiles.</summary>
    public static string Hint(string liquid, int cx, int standRow, Func<int, int, int?> amountAt, int radius = 30)
    {
        (int x, int y, int d2)? full = null, shallow = null;
        for (int y = standRow - radius; y <= standRow + radius; y++)
            for (int x = cx - radius; x <= cx + radius; x++)
            {
                if (amountAt(x, y) is not int a || a <= 0) continue;
                int d2 = (x - cx) * (x - cx) + (y - standRow) * (y - standRow);
                if (a >= MinAmount) { if (full == null || d2 < full.Value.d2) full = (x, y, d2); }
                else if (InBox(x, y, cx, standRow) && (shallow == null || d2 < shallow.Value.d2)) shallow = (x, y, d2);
            }
        string s = $" (vanilla: a {liquid} tile more than {MinAmount - 1}/255 full{(liquid == "water" ? " or a Sink" : "")} within " +
                   $"{Dx} tiles left/right of your center and {Up - 1} rows above to {Down + 1} rows below your feet";
        s += full is { } f ? $"; nearest full enough seen: ({f.x},{f.y}), {Math.Sqrt(f.d2):0} tiles away" : $"; no full enough {liquid} seen";
        if (shallow is { } sh) s += $"; too shallow here: ({sh.x},{sh.y}) {amountAt(sh.x, sh.y)}/255";
        return s + ")";
    }
}
