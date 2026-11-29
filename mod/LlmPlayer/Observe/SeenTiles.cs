using System.Collections;
using Terraria;
using Terraria.ModLoader;

namespace LlmPlayer.Observe;

/// <summary>
/// Tiles the player has seen this session: everything <c>get_map</c> drew as known and every target <c>find</c>,
/// <c>inspect</c> and explore_caves reported (ore, chests, crystals, …). Fair vision's "visible now"
/// (<see cref="Visibility.IsTileVisible(int,int)"/>) forgets what was seen without ending up on the vanilla map: ore lit
/// only by a Spelunker Potion, a chest at the dim edge of the screen. Seen in the real game: "mine refused:
/// not_visible: (x,y) is not visible (unexplored or dark)" for a Life Crystal explore_caves had just reported, so every
/// plan needed a move_to in front of it. A remembered target is walked into sight first (<see cref="Tasks.SightFirstTask"/>),
/// then checked and acted on as usual; tiles never seen are still refused. One bit per world tile, kept in memory only
/// (a reload starts again from the vanilla map), cleared with the world and by dev_setup forget_map.
/// </summary>
public static class SeenTiles
{
    private static BitArray? _bits;
    private static int _w, _h;

    private static bool Ready()
    {
        if (_bits != null && _w == Main.maxTilesX && _h == Main.maxTilesY) return true;
        if (Main.maxTilesX <= 0 || Main.maxTilesY <= 0) return false;
        _w = Main.maxTilesX;
        _h = Main.maxTilesY;
        _bits = new BitArray(_w * _h);
        return true;
    }

    /// <summary>The player saw this tile (it was reported or drawn as known).</summary>
    public static void Note(int x, int y)
    {
        if (x < 0 || y < 0 || !Ready() || x >= _w || y >= _h) return;
        _bits![y * _w + x] = true;
    }

    /// <summary>Note every tile of the rectangle that is visible now (get_map's window).</summary>
    public static void NoteVisible(Player p, int left, int top, int width, int height)
    {
        if (!Ready()) return;
        var screen = Visibility.Screen;
        for (int y = Math.Max(0, top); y < Math.Min(_h, top + height); y++)
            for (int x = Math.Max(0, left); x < Math.Min(_w, left + width); x++)
                if (!_bits![y * _w + x] && Visibility.IsTileVisible(x, y, screen, p)) _bits[y * _w + x] = true;
    }

    /// <summary>Seen earlier this session (whether or not it is visible now).</summary>
    public static bool Seen(int x, int y) => x >= 0 && y >= 0 && Ready() && x < _w && y < _h && _bits![y * _w + x];

    /// <summary>Not visible now, but seen before: a target to walk into sight of.</summary>
    public static bool Remembered(int x, int y) => Seen(x, y) && !Visibility.IsTileVisible(x, y);

    public static void Clear() => _bits = null;
}

public sealed class SeenTilesSystem : ModSystem
{
    public override void OnWorldUnload() => SeenTiles.Clear();
}
