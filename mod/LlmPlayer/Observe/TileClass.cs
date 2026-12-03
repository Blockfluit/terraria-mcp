using LlmPlayer.Core.Observe;
using Terraria;
using Terraria.ID;
using Terraria.Map;
using Terraria.ModLoader;
using Terraria.ObjectData;

namespace LlmPlayer.Observe;

/// <summary>Per-tile-type classification shared by GameTileGrid, Protection and Finder. Main thread only.</summary>
public static class TileClass
{
    private static HashSet<int>? _stations;
    private static readonly Dictionary<int, string> Names = new();

    public static void Reset()
    {
        _stations = null;
        Names.Clear();
        _placedBy = null;
    }

    private static Dictionary<int, string>? _placedBy;

    /// <summary>Display name of the item that places tile <paramref name="type"/> (the lowest item id whose createTile it
    /// is: "Pink Brick" for PinkDungeonBrick, "Stone Block" for Stone, "Wood" for WoodBlock), or null. Players and
    /// recipes use these names, not the tile's.</summary>
    public static string? ItemNameFor(int type)
    {
        if (_placedBy == null)
        {
            var map = new Dictionary<int, string>();
            try
            {
                for (int i = 1; i < ItemLoader.ItemCount; i++)
                {
                    if (!ContentSamples.ItemsByType.TryGetValue(i, out var it) || it.createTile < 0 || map.ContainsKey(it.createTile)) continue;
                    var n = Lang.GetItemNameValue(i);
                    if (!string.IsNullOrWhiteSpace(n)) map[it.createTile] = n;
                }
            }
            catch (Exception)
            {
                // Content not loaded yet: try again next time.
                return null;
            }
            _placedBy = map;
        }
        return _placedBy.TryGetValue(type, out var name) ? name : null;
    }

    /// <summary>The tile's internal TileID / ModTile name ("PinkDungeonBrick"), or null.</summary>
    public static string? InternalName(int type) =>
        TileLoader.GetTile(type)?.Name ?? (TileID.Search.TryGetName(type, out var s) ? s : null);

    public static bool IsTree(int type) => TileID.Sets.IsATreeTrunk[type] || type == TileID.MushroomTrees;

    public static bool IsOre(int type) => TileID.Sets.Ore[type] || type is >= TileID.Sapphire and <= TileID.Diamond;

    public static bool IsContainer(int type) => Main.tileContainer[type];

    /// <summary>A door, open or closed. tModLoader leaves <c>TileID.Sets.OpenDoorID/CloseDoorID</c> at -1 for vanilla
    /// doors (TileLoader resolves them itself), so vanilla's Closed/Open Door types are checked by id (seen in game:
    /// build_house took its own door for "another object" and the door tool said "no door").</summary>
    public static bool IsDoor(int type) =>
        type is TileID.ClosedDoor or TileID.OpenDoor || TileID.Sets.OpenDoorID[type] != -1 || TileID.Sets.CloseDoorID[type] != -1;

    /// <summary>An open door (vanilla's or a modded one): one that can be closed.</summary>
    public static bool IsOpenDoor(int type) => type == TileID.OpenDoor || TileID.Sets.CloseDoorID[type] != -1;

    /// <summary>Any tile some recipe lists as a required crafting station.</summary>
    public static bool IsStation(int type)
    {
        if (_stations == null)
        {
            _stations = new HashSet<int>();
            for (int i = 0; i < Recipe.numRecipes; i++)
                foreach (var t in Main.recipe[i].requiredTile)
                    if (t >= 0) _stations.Add(t);
        }
        // The Lihzahrd Altar is in no recipe, but it is the Golem summoning station (find category "station").
        return _stations.Contains(type) || type == TileID.LihzahrdAltar;
    }

    /// <summary>Frame-important tile larger than 1x1 (furniture, banners, pots, ...).</summary>
    public static bool IsMultiTileObject(int type)
    {
        if (!Main.tileFrameImportant[type]) return false;
        var data = TileObjectData.GetTileData(type, 0);
        return data != null && (data.Width > 1 || data.Height > 1);
    }

    /// <summary>Furniture/objects the AI must never break (type-based part of Protection). World-generated loot
    /// (pots, life crystals, life fruit: <see cref="Valuables.IsLootType"/>) isn't, nor are tombstones (the player's
    /// own graves: seen in game, one blocked a blast at a Shadow Orb and couldn't be mined); shadow orbs, altars, chests,
    /// doors and stations are.</summary>
    public static bool IsProtectedType(int type) =>
        Valuables.IsBossSummonType(type)
        || !IsTree(type) && !Valuables.IsLootType(type) && type != TileID.Tombstones
        && (IsContainer(type) || IsStation(type) || IsDoor(type) || IsMultiTileObject(type));

    /// <summary><see cref="IsProtectedType"/> with the frame: also lets the sword in stone of an Enchanted Sword
    /// shrine be broken (<see cref="Valuables.IsBreakableLoot"/>).</summary>
    public static bool IsProtectedTile(Tile tile) =>
        IsProtectedType(tile.TileType) && !Valuables.IsBreakableLoot(tile.TileType, tile.TileFrameX)
        && !Valuables.IsNaturalDecor(tile.TileType, tile.TileFrameX);

    /// <summary>Which cave valuable the tile is (<see cref="Valuables.Classify"/>), or null.</summary>
    public static ValuableKind? Valuable(Tile tile) =>
        tile.HasTile ? Valuables.Classify(tile.TileType, tile.TileFrameX, IsContainer(tile.TileType)) : null;

    /// <summary>Localized tile name ("Copper Ore", "Chest"), cached per type.</summary>
    public static string Name(int type)
    {
        if (Names.TryGetValue(type, out var n)) return n;
        n = "";
        try
        {
            n = Lang.GetMapObjectName(MapHelper.TileToLookup(type, 0));
        }
        catch (Exception)
        {
            // Lookup tables not ready, or modded tile without a map entry.
        }
        if (string.IsNullOrWhiteSpace(n))
            n = TileLoader.GetTile(type)?.Name ?? (TileID.Search.TryGetName(type, out var s) ? s : $"tile {type}");
        Names[type] = n;
        return n;
    }

    /// <summary>Top-left tile of the multi-tile object containing (x,y), from its frame (18 px per sub-tile).</summary>
    public static (int X, int Y) ObjectOrigin(int x, int y, Tile tile)
    {
        // Pots, life crystals, life fruit and orbs are always 2x2 (explore_caves listed each pot 4 times; blast
        // counted one Shadow Orb as two): don't rely on TileObjectData for them.
        (int w, int h) = Valuables.IsFixed2x2(tile.TileType) ? (2, 2)
            : TileObjectData.GetTileData(tile.TileType, 0) is { } data ? (data.Width, data.Height) : (1, 1);
        return Valuables.FrameOrigin(x, y, tile.TileFrameX, tile.TileFrameY, w, h);
    }
}
