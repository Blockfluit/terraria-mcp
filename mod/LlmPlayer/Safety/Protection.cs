using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Interact;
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

    private static readonly List<HouseRoom> Rooms = new();
    private static int _ticksUntilRefresh;

    public static IReadOnlyList<HouseRoom> HouseRooms => Rooms;

    public static bool IsProtected(int x, int y)
    {
        if (!WorldGen.InWorld(x, y)) return true;
        var tile = Main.tile[x, y];
        if (tile.HasTile && TileClass.IsProtectedTile(tile)) return true;
        if (SupportRules.SupportsProtectedObject(IsProtectedObject, x, y)) return true;
        if (tile.HasTile && IsAreaExempt(tile)) return false;
        return IsProtectedArea(x, y, LooseCandidate(tile));
    }

    /// <summary>Solid-top tiles (Planter Boxes, platforms) may be loose things inside a room, not its frame
    /// (<see cref="HouseRoom.IsLoose"/>); solid blocks touching a room always count as its frame.</summary>
    private static bool LooseCandidate(Tile tile) => tile.HasTile && Main.tileSolidTop[tile.TileType];

    private static bool Blocks(int x, int y) =>
        WorldGen.InWorld(x, y) && Main.tile[x, y] is { HasTile: true, IsActuated: false } t && Main.tileSolid[t.TileType];

    /// <summary>The housed room whose protection covers (x,y) (<paramref name="loose"/>: a loose tile inside it is
    /// exempt), or null.</summary>
    private static HouseRoom? ProtectingRoom(int x, int y, bool loose)
    {
        foreach (var room in Rooms)
            if (room.Contains(x, y) && !(loose && room.IsLoose(x, y, Blocks))) return room;
        return null;
    }

    /// <summary>Objects the spawn / NPC-house areas don't protect: the player's own tombstones (seen in play: graves
    /// around town blocked chest and house spots and couldn't be mined) and world loot (pots, life crystals, life fruit,
    /// the sword in stone: breaking one never harms a house). Their supporting blocks stay protected by area.</summary>
    public static bool IsAreaExempt(Tile tile) =>
        tile.TileType == Terraria.ID.TileID.Tombstones || LlmPlayer.Core.Observe.Valuables.IsBreakableLoot(tile.TileType, tile.TileFrameX);

    /// <summary>Location-based part only (spawn radii and NPC houses), ignoring what's on the tile.</summary>
    public static bool IsProtectedArea(int x, int y) => IsProtectedArea(x, y, false);

    private static bool IsProtectedArea(int x, int y, bool loose)
    {
        int r = LlmConfig.Current.ProtectSpawnRadius;
        if (r > 0)
        {
            if (Within(x, y, Main.spawnTileX, Main.spawnTileY, r)) return true;
            var p = Main.LocalPlayer;
            if (p != null && p.SpawnX >= 0 && p.SpawnY >= 0 && Within(x, y, p.SpawnX, p.SpawnY, r)) return true;
        }
        return ProtectingRoom(x, y, loose) != null;
    }

    /// <summary>The housed NPC room covering (x,y), or null.</summary>
    public static HouseRoom? RoomAt(int x, int y)
    {
        foreach (var room in Rooms)
            if (room.Contains(x, y)) return room;
        return null;
    }

    /// <summary>"(x,y) is protected: <see cref="Explain"/>" for refusals, falling back to the generic rule list.</summary>
    public static string Why(int x, int y) => Explain(x, y) ?? "is protected (furniture, station, door, NPC house or near spawn)";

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
        if (tile.HasTile && IsAreaExempt(tile)) return null;
        int r = LlmConfig.Current.ProtectSpawnRadius;
        if (r > 0)
        {
            if (Within(x, y, Main.spawnTileX, Main.spawnTileY, r))
                return $"is within {r} tiles of the world spawn point ({Main.spawnTileX},{Main.spawnTileY}) (spawn area: nothing is broken there)";
            var p = Main.LocalPlayer;
            if (p != null && p.SpawnX >= 0 && p.SpawnY >= 0 && Within(x, y, p.SpawnX, p.SpawnY, r))
                return $"is within {r} tiles of your bed spawn point ({p.SpawnX},{p.SpawnY}) (spawn area: nothing is broken there)";
        }
        if (ProtectingRoom(x, y, LooseCandidate(tile)) is { } room)
            return $"is part of {room.Describe()}, walls included: nothing is broken there";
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

    /// <summary>Recompute housed town NPC rooms: the tiles vanilla's room check fills from the NPC's home tile, plus
    /// the tiles bounding them (<see cref="HouseRoom"/>; not the fill's bounding rectangle, which reached far outside
    /// odd-shaped rooms).</summary>
    public static void Refresh()
    {
        Rooms.Clear();
        foreach (var npc in Main.npc)
        {
            if (!npc.active || !npc.townNPC || npc.homeless) continue;
            if (!WorldGen.InWorld(npc.homeTileX, npc.homeTileY - 1)) continue;
            if (!WorldGen.StartRoomCheck(npc.homeTileX, npc.homeTileY - 1)) continue;
            int n = Math.Min(WorldGen.numRoomTiles, WorldGen.roomX.Length);
            if (n <= 0) continue;
            var fill = new (int, int)[n];
            for (int i = 0; i < n; i++) fill[i] = (WorldGen.roomX[i], WorldGen.roomY[i]);
            Rooms.Add(new HouseRoom($"the {npc.TypeName}", npc.homeTileX, npc.homeTileY, fill));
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
