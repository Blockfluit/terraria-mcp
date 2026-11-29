using LlmPlayer.Core.Gather;
using Terraria;

namespace LlmPlayer.Tasks;

/// <summary>Game-side inputs of the shared tool reach check (<see cref="Reach"/>) and of <see cref="SwingProgress"/>.</summary>
public static class ToolReach
{
    /// <summary>Reach of the tool in <paramref name="slot"/>: <c>Player.tileRangeX/Y</c> + its <c>tileBoost</c> (vanilla
    /// <c>IsTargetTileInItemRange</c>). Null for an empty / invalid slot.</summary>
    public static ReachSpec? Of(Player p, int slot) =>
        slot is >= 0 and < 58 && !p.inventory[slot].IsAir
            ? new ReachSpec(Player.tileRangeX, Player.tileRangeY, p.inventory[slot].tileBoost)
            : null;

    /// <summary>Does the tool in <paramref name="slot"/> reach (x, y) from the player's real hitbox right now?
    /// <paramref name="extraRange"/>: tiles added to the range (e.g. <c>Player.blockRange</c> to be lenient).</summary>
    public static bool InReach(Player p, int slot, int x, int y, int extraRange = 0) =>
        Of(p, slot) is { } r && Reach.InRange(p.position.X / 16f, p.position.Y / 16f, p.width / 16f, p.height / 16f,
            new Core.Grid.TilePoint(x, y), r with { RangeX = r.RangeX + extraRange, RangeY = r.RangeY + extraRange });

    /// <summary>Damage the game has recorded on tile (x, y) from the player's pickaxe/axe hits (vanilla
    /// <c>Player.hitTile</c>, which also drives the crack overlay; it fades after a while without hits). 0 = none.</summary>
    /// <summary>What sits on the tile for <see cref="SwingProgress"/>: its type, or -1 for air (a type change is progress).</summary>
    public static int TileKey(int x, int y) => Terraria.WorldGen.InWorld(x, y) && Terraria.Main.tile[x, y].HasTile ? Terraria.Main.tile[x, y].TileType : -1;

    public static int TileDamage(Player p, int x, int y)
    {
        var data = p.hitTile?.data;
        if (data == null) return 0;
        int best = 0;
        foreach (var h in data)
            if (h != null && h.X == x && h.Y == y && h.type == 1 && h.damage > best) best = h.damage;
        return best;
    }
}
