using LlmPlayer.Core.Grid;
using LlmPlayer.Bridge;
using LlmPlayer.Config;
using LlmPlayer.Observe;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;

namespace LlmPlayer.Safety;

/// <summary>
/// Tiles the AI must never break: containers, crafting stations, doors and other frame-important
/// multi-tile objects (trees and natural loot excepted: pots, life crystals, life fruit, the sword in stone;
/// <see cref="LlmPlayer.Core.Observe.Valuables"/>; shadow orbs and altars stay protected); every tile within
/// ProtectSpawnRadius of the world spawn and of the player's bed spawn; every tile in or bounding the
/// room of a housed town NPC. Rooms are recomputed by <see cref="Refresh"/> every 600 ticks.
/// </summary>
public static class Protection
{
    public const int RefreshTicks = 600;

    private static readonly List<Rectangle> Rooms = new();
    private static readonly List<string> RoomOwners = new();
    private static int _ticksUntilRefresh;

    public static IReadOnlyList<Rectangle> HouseRooms => Rooms;

    public static bool IsProtected(int x, int y)
    {
        if (!WorldGen.InWorld(x, y)) return true;
        var tile = Main.tile[x, y];
        if (tile.HasTile && TileClass.IsProtectedTile(tile)) return true;
        if (SupportRules.SupportsProtectedObject(IsProtectedObject, x, y)) return true;
        return IsProtectedArea(x, y);
    }

    /// <summary>Location-based part only (spawn radii and NPC houses), ignoring what's on the tile.</summary>
    public static bool IsProtectedArea(int x, int y)
    {
        int r = LlmConfig.Current.ProtectSpawnRadius;
        if (r > 0)
        {
            if (Within(x, y, Main.spawnTileX, Main.spawnTileY, r)) return true;
            var p = Main.LocalPlayer;
            if (p != null && p.SpawnX >= 0 && p.SpawnY >= 0 && Within(x, y, p.SpawnX, p.SpawnY, r)) return true;
        }
        foreach (var room in Rooms)
            if (x >= room.Left && x < room.Right && y >= room.Top && y < room.Bottom) return true;
        return false;
    }

    /// <summary>
    /// Which protection rule covers (x,y), in words ("is a Work Bench (crafting station)", "holds up the Sunflower at
    /// (4276,543)", "is within 20 tiles of your bed spawn point (4248,548)", "is inside the Guide's house (…)"), or null
    /// when it isn't protected. Seen in game: a Grass tile under a Sunflower was refused as "protected (furniture, station,
    /// door, NPC house or near spawn)", which named every rule but the one that applied.
    /// </summary>
    public static string? Explain(int x, int y)
    {
        if (!WorldGen.InWorld(x, y)) return "is outside the world";
        var tile = Main.tile[x, y];
        if (tile.HasTile && TileClass.IsProtectedTile(tile)) return $"is a {TileClass.Name(tile.TileType)} ({Kind(tile.TileType)}: never broken)";
        foreach (var (dx, dy) in new[] { (0, -1), (0, 1), (-1, 0), (1, 0) })
            if (!IsProtectedObject(x, y) && IsProtectedObject(x + dx, y + dy))
            {
                var n = Main.tile[x + dx, y + dy];
                var (ox, oy) = TileClass.ObjectOrigin(x + dx, y + dy, n);
                return $"holds up the {TileClass.Name(n.TileType)} at ({ox},{oy}) ({Kind(n.TileType)}: breaking this tile would break it)";
            }
        int r = LlmConfig.Current.ProtectSpawnRadius;
        if (r > 0)
        {
            if (Within(x, y, Main.spawnTileX, Main.spawnTileY, r))
                return $"is within {r} tiles of the world spawn point ({Main.spawnTileX},{Main.spawnTileY}) (spawn area: nothing is broken there)";
            var p = Main.LocalPlayer;
            if (p != null && p.SpawnX >= 0 && p.SpawnY >= 0 && Within(x, y, p.SpawnX, p.SpawnY, r))
                return $"is within {r} tiles of your bed spawn point ({p.SpawnX},{p.SpawnY}) (spawn area: nothing is broken there)";
        }
        for (int i = 0; i < Rooms.Count; i++)
        {
            var room = Rooms[i];
            if (x >= room.Left && x < room.Right && y >= room.Top && y < room.Bottom)
                return $"is part of {RoomOwners[i]}'s house (columns {room.Left}..{room.Right - 1}, rows {room.Top}..{room.Bottom - 1}, walls included: nothing is broken there)";
        }
        return null;
    }

    /// <summary>"crafting station", "chest/container", "door", "boss summon", "world object" (orb, altar), "furniture or other multi-tile object".</summary>
    public static string Kind(int type) =>
        TileClass.IsContainer(type) ? "chest/container"
        : TileClass.IsStation(type) ? "crafting station"
        : TileClass.IsDoor(type) ? "door"
        : LlmPlayer.Core.Observe.Valuables.IsBossSummonType(type) ? "boss summon"
        : type is Terraria.ID.TileID.ShadowOrbs or Terraria.ID.TileID.DemonAltar ? "world object"
        : "furniture or other multi-tile object";

    private static bool Within(int x, int y, int cx, int cy, int r)
    {
        long dx = x - cx, dy = y - cy;
        return dx * dx + dy * dy <= (long)r * r;
    }

    /// <summary>Recompute housed town NPC rooms (bounds expanded by 1 to include walls, floor and ceiling).</summary>
    public static void Refresh()
    {
        Rooms.Clear();
        RoomOwners.Clear();
        foreach (var npc in Main.npc)
        {
            if (!npc.active || !npc.townNPC || npc.homeless) continue;
            if (!WorldGen.InWorld(npc.homeTileX, npc.homeTileY - 1)) continue;
            if (!WorldGen.StartRoomCheck(npc.homeTileX, npc.homeTileY - 1)) continue;
            int x1 = WorldGen.roomX1 - 1, y1 = WorldGen.roomY1 - 1, x2 = WorldGen.roomX2 + 1, y2 = WorldGen.roomY2 + 1;
            if (x2 < x1 || y2 < y1) continue;
            Rooms.Add(new Rectangle(x1, y1, x2 - x1 + 1, y2 - y1 + 1));
            RoomOwners.Add($"the {npc.TypeName}");
        }
    }

    internal static void Tick()
    {
        if (--_ticksUntilRefresh > 0) return;
        _ticksUntilRefresh = RefreshTicks;
        Refresh();
    }

    internal static void Reset()
    {
        Rooms.Clear();
        RoomOwners.Clear();
        _ticksUntilRefresh = 0; // refresh on the first in-world tick
    }

    private static bool IsProtectedObject(int x, int y) =>
        WorldGen.InWorld(x, y) && Main.tile[x, y].HasTile && TileClass.IsProtectedTile(Main.tile[x, y]);
}

public sealed class ProtectionSystem : ModSystem
{
    public override void OnModLoad() => BridgeSystem.Tick += Protection.Tick;

    public override void OnWorldLoad()
    {
        Protection.Reset();
        TileClass.Reset();
    }

    public override void OnWorldUnload() => Protection.Reset();

    public override void Unload()
    {
        Protection.Reset();
        TileClass.Reset();
    }
}
