using LlmPlayer.Bridge;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Observe;
using Terraria;

namespace LlmPlayer.Observe;

/// <summary>
/// find: nearest visible ore / tree / chest / station / bed / npc / item / block / valuable (<see cref="ValuableScan"/>), at most 10.
/// Ores: one result per vein (same name within 3 tiles collapses). Trees: the bottom of the trunk (or a root beside it);
/// the tree category lists cacti too (named "Cactus", at the bottom segment: chop_tree cuts them with an axe).
/// Chests, stations and beds: the object's top-left tile. NPCs and items: their standing tile.
/// Liquids ("water", "honey", "lava", "shimmer"): one result per visible pool ("Honey (52 tiles)"), at its tile
/// nearest the player: where to fill a bucket, or to stand for "Near honey/water" recipes (Bottled Honey).
/// </summary>
public static class Finder
{
    public static readonly string[] Categories = { "ore", "tree", "chest", "station", "bed", "npc", "item", "block", "valuable", "plant", "liquid", "bait_plant" };
    public const int DefaultRadius = 60;
    public const int MaxRadius = 100;
    private const int OreClusterRadius = 3;
    private const int TreeClusterRadius = 1; // trunk + its roots

    public static List<FindResult> Find(Player p, string category, string? name, int radius = DefaultRadius)
    {
        var cat = category.Trim().ToLowerInvariant();
        if (Array.IndexOf(Categories, cat) < 0)
            throw new CommandError(ErrorCodes.BadParams, $"category must be one of {string.Join(", ", Categories)}");
        // Blocks are everywhere (dirt, stone…): only searched by name, e.g. "Stone Block", "Sand", "Clay". A block answers
        // to its item's name ("Pink Brick") and its tile names ("PinkDungeonBrick"; "Dungeon Brick" = all three colours).
        if (cat == "block" && string.IsNullOrWhiteSpace(name))
            throw new CommandError(ErrorCodes.BadParams, "category block needs a name, e.g. 'Stone', 'Sand', 'Clay', 'Mud'");
        radius = Math.Clamp(radius, 0, MaxRadius);
        var (px, py) = StateReader.StandingTile(p);

        if (cat is "npc" or "item")
        {
            var entities = EntityReader.ReadAll(p, radius)
                .Where(e => cat == "item" ? e.Kind == EntityKind.Item : e.Kind != EntityKind.Item)
                .Select(e => new FindCandidate(e.Name, e.X, e.Y));
            return FindSelector.Select(entities, px, py, FindSelector.MaxResults, 0, name);
        }

        if (cat == "valuable")
        {
            // Life crystals, pots, chests, the Enchanted Sword shrine, altars, orbs, Fallen Stars: one result per object.
            var hits = ValuableScan.Scan(p, px, py, radius, includeOre: false)
                .Select(h => new FindCandidate(h.Name, h.X, h.Y));
            return FindSelector.Select(hits, px, py, FindSelector.MaxResults, 0, name);
        }

        if (cat == "bait_plant")
            return FindSelector.Select(BaitPlants.Patches(ScanBaitPlants(p, px, py, radius), px, py), px, py, FindSelector.MaxResults, 0, name);

        if (cat == "liquid")
            return FindSelector.Select(ScanLiquids(p, px, py, radius), px, py, FindSelector.MaxResults, 0, name);

        var cands = ScanTiles(p, cat, px, py, radius);
        int cluster = cat switch { "ore" or "block" => OreClusterRadius, "tree" => TreeClusterRadius, _ => 0 };
        return FindSelector.Select(cands, px, py, FindSelector.MaxResults, cluster, name);
    }

    /// <summary>Every visible tree base (or root beside one) within <paramref name="radius"/>, uncapped and unsorted:
    /// chop_tree ranks them itself (near spawn the 10 nearest can all be protected).</summary>
    public static List<FindCandidate> AllTrees(Player p, int radius = DefaultRadius)
    {
        var (px, py) = StateReader.StandingTile(p);
        return ScanTiles(p, "tree", px, py, Math.Clamp(radius, 0, MaxRadius), cacti: false);
    }

    private static List<FindCandidate> ScanTiles(Player p, string cat, int px, int py, int radius, bool cacti = true)
    {
        var screen = Visibility.Screen;
        var seen = new HashSet<(int, int)>();
        var list = new List<FindCandidate>();
        long r2 = (long)radius * radius;
        for (int y = py - radius; y <= py + radius; y++)
        for (int x = px - radius; x <= px + radius; x++)
        {
            long dx = x - px, dy = y - py;
            if (dx * dx + dy * dy > r2 || !WorldGen.InWorld(x, y)) continue;
            var tile = Main.tile[x, y];
            if (!tile.HasTile || tile.IsActuated) continue;
            int type = tile.TileType;
            bool match = cat switch
            {
                "ore" => TileClass.IsOre(type),
                "tree" => (TileClass.IsTree(type) && IsTreeBase(x, y)) || (cacti && type == Terraria.ID.TileID.Cactus && IsCactusBase(x, y)),
                "chest" => TileClass.IsContainer(type),
                "station" => TileClass.IsStation(type),
                "bed" => LlmPlayer.Interact.BedAccess.IsBed(type),
                // Ores too: a name is required, so "Gold Ore" finds ore tiles here as well.
                "block" => Main.tileSolid[type] && !TileClass.IsTree(type)
                           && !TileClass.IsContainer(type) && !TileClass.IsStation(type),
                "plant" => PlantName(tile) != null,
                _ => false,
            };
            if (!match || !Visibility.IsTileVisible(x, y, screen, p)) continue;
            int rx = x, ry = y;
            if (cat is "chest" or "station" or "bed") (rx, ry) = TileClass.ObjectOrigin(x, y, tile);
            SeenTiles.Note(x, y); // every tile of the object: the LLM may name any of them later
            if (!seen.Add((rx, ry))) continue;
            SeenTiles.Note(rx, ry);
            list.Add(cat switch
            {
                "plant" => new FindCandidate(PlantName(tile)!, rx, ry),
                "block" => BlockCandidate(type, rx, ry),
                _ => new FindCandidate(TileClass.Name(type), rx, ry, TileClass.InternalName(type)),
            });
        }
        return list;
    }

    /// <summary>Every visible plant that releases a bait critter when cut (<see cref="BaitPlants"/>), one entry per
    /// object (a big jungle plant or a rubble pile at its top-left tile).</summary>
    internal static List<(int X, int Y, string Name)> ScanBaitPlants(Player p, int px, int py, int radius)
    {
        var screen = Visibility.Screen;
        var seen = new HashSet<(int, int)>();
        var list = new List<(int, int, string)>();
        long r2 = (long)radius * radius;
        for (int y = py - radius; y <= py + radius; y++)
        for (int x = px - radius; x <= px + radius; x++)
        {
            long dx = x - px, dy = y - py;
            if (dx * dx + dy * dy > r2 || !WorldGen.InWorld(x, y)) continue;
            var tile = Main.tile[x, y];
            if (!tile.HasTile || BaitPlants.Of(tile.TileType, tile.TileFrameX, tile.TileFrameY) is not { } b) continue;
            if (!Visibility.IsTileVisible(x, y, screen, p)) continue;
            var o = TileClass.ObjectOrigin(x, y, tile);
            if (seen.Add(o)) list.Add((o.Item1, o.Item2, b.Name));
        }
        return list;
    }

    /// <summary>One candidate per visible pool: its tiles (at least a quarter tile of liquid, not inside a solid block)
    /// grouped 4-connected by liquid type, reported at the pool's tile nearest the player, named "Honey (52 tiles)".</summary>
    private static List<FindCandidate> ScanLiquids(Player p, int px, int py, int radius)
    {
        var screen = Visibility.Screen;
        var cells = new Dictionary<(int, int), int>();
        long r2 = (long)radius * radius;
        for (int y = py - radius; y <= py + radius; y++)
        for (int x = px - radius; x <= px + radius; x++)
        {
            long dx = x - px, dy = y - py;
            if (dx * dx + dy * dy > r2 || !WorldGen.InWorld(x, y)) continue;
            var tile = Main.tile[x, y];
            if (tile.LiquidAmount < 64 || (tile.HasTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType])) continue;
            if (!Visibility.IsTileVisible(x, y, screen, p)) continue;
            cells[(x, y)] = tile.LiquidType;
        }
        var list = new List<FindCandidate>();
        var done = new HashSet<(int, int)>();
        var queue = new Queue<(int, int)>();
        foreach (var (start, type) in cells)
        {
            if (!done.Add(start)) continue;
            queue.Enqueue(start);
            int count = 0;
            (int X, int Y) best = start;
            long bestD = long.MaxValue;
            while (queue.Count > 0)
            {
                var c = queue.Dequeue();
                count++;
                long d = (long)(c.Item1 - px) * (c.Item1 - px) + (long)(c.Item2 - py) * (c.Item2 - py);
                if (d < bestD) { bestD = d; best = c; }
                foreach (var n in new[] { (c.Item1 + 1, c.Item2), (c.Item1 - 1, c.Item2), (c.Item1, c.Item2 + 1), (c.Item1, c.Item2 - 1) })
                    if (cells.TryGetValue(n, out int t2) && t2 == type && done.Add(n)) queue.Enqueue(n);
            }
            string name = LlmPlayer.Tasks.Buckets.LiquidName(type);
            list.Add(new FindCandidate($"{char.ToUpperInvariant(name[0])}{name[1..]} ({count} tiles)", best.X, best.Y));
        }
        return list;
    }

    /// <summary>A block by its item's name ("Pink Brick", "Stone Block"), answering to its tile names too.</summary>
    private static FindCandidate BlockCandidate(int type, int x, int y)
    {
        string tile = TileClass.Name(type);
        string? item = TileClass.ItemNameFor(type), internalName = TileClass.InternalName(type);
        return new FindCandidate(item ?? tile, x, y, tile + "|" + internalName, tile);
    }

    /// <summary>Any herb tile with its stage ("Daybloom (blooming)", "Daybloom", "Daybloom (sprout)"), or null. Blooming
    /// is the game's own check (what it draws bloomed and what drops seeds): a grown Daybloom blooms by day without
    /// changing tile type.</summary>
    internal static string? HerbName(Tile tile) =>
        Core.Observe.Herbs.Describe(tile.TileType, tile.TileFrameX,
            WorldGen.IsHarvestableHerbWithSeed(tile.TileType, tile.TileFrameX / 18));

    /// <summary>A plant worth harvesting (cut it with mine / any swing): a grown herb (blooming ones also drop seeds),
    /// a mushroom (forest Mushroom, Vile / Vicious Mushroom, Glowing Mushroom) or a Hallow crystal (Crystal Shard,
    /// Gelatin Crystal: mine them with a pickaxe). Sprouts and grass decoration are null.
    /// The mushroom is style 8 (frameX 144) of the forest and corruption plant sheets and style 15 (frameX 270) of the
    /// crimson one.</summary>
    internal static string? PlantName(Tile tile)
    {
        int type = tile.TileType, fx = tile.TileFrameX;
        if (type is Terraria.ID.TileID.MatureHerbs or Terraria.ID.TileID.BloomingHerbs) return HerbName(tile);
        if (type == Terraria.ID.TileID.Plants && fx == 144) return "Mushroom";
        if (type == Terraria.ID.TileID.CorruptPlants && fx == 144) return "Vile Mushroom";
        if (type == Terraria.ID.TileID.CrimsonPlants && fx == 270) return "Vicious Mushroom";
        if (type == Terraria.ID.TileID.MushroomPlants) return "Glowing Mushroom";
        return Core.Observe.Crystals.Name(type, fx);
    }

    /// <summary>Bottom segment of a cactus: it rests on a solid block that isn't cactus (an arm's elbow hangs beside the
    /// trunk over air).</summary>
    private static bool IsCactusBase(int x, int y)
    {
        if (!WorldGen.InWorld(x, y + 1)) return false;
        var below = Main.tile[x, y + 1];
        return below.HasTile && below.TileType != Terraria.ID.TileID.Cactus && Main.tileSolid[below.TileType];
    }

    /// <summary>Bottom trunk tile: it rests on solid non-tree ground (branches hang over air, so they don't count;
    /// roots beside the trunk do, and are collapsed by the tree cluster radius).</summary>
    private static bool IsTreeBase(int x, int y)
    {
        if (!WorldGen.InWorld(x, y + 1)) return false;
        var below = Main.tile[x, y + 1];
        return below.HasTile && !TileClass.IsTree(below.TileType) && Main.tileSolid[below.TileType];
    }
}
