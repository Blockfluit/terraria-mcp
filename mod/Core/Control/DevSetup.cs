using System.Globalization;
using System.Text.Json;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Grid;

namespace LlmPlayer.Core.Control;

public enum TileOpKind { Clear, Tile, Liquid, Wall, Wire }

/// <summary>One <c>place_tiles</c> entry of dev_setup, normalized (X1 ≤ X2, Y1 ≤ Y2). <see cref="Name"/>: the tile
/// name (Tile) or water/lava/honey (Liquid). <see cref="Slope"/> / <see cref="Half"/>: the block's shape (Tile only;
/// Slope as vanilla SlopeType, 0 = none). <see cref="Style"/>: the placement style (Tile only; -1 = default), e.g. the
/// herb kind of <c>BloomingHerbs</c> (5 = Fireblossom), a furniture style, a trap kind (<c>Traps</c>: 0 dart, 1 super dart,
/// 2 flame, 3 spiky ball, 4 spear) or a pressure plate kind (<c>PressurePlates</c>: 6 = Lihzahrd).
/// <see cref="Wire"/>: red wire on every cell too (a <see cref="TileOpKind.Wire"/> entry lays only wire).
/// <see cref="Dir"/>: a trap's facing (-1 left, 1 right, 0 default left).</summary>
public sealed record TileOp(TileOpKind Kind, int X1, int Y1, int X2, int Y2, string? Name, TileSlope Slope = TileSlope.None,
    bool Half = false, int Style = -1, bool Wire = false, int Dir = 0)
{
    public long Count => (long)(X2 - X1 + 1) * (Y2 - Y1 + 1);
}

public sealed record ItemSpec(string Name, int Count);

/// <param name="Home">A town NPC housed at its spawn tile (homeless false, home tile = the floor under it): its house
/// counts for Protection like a real one.</param>
public sealed record SpawnSpec(string Npc, int X, int Y, bool Home = false);

/// <summary>A buff to apply (dev_setup <c>buffs</c>): display or internal name, duration in seconds.</summary>
public sealed record BuffSpec(string Name, int Seconds);

/// <summary>How the game itself summons a boss (what its summon item / event calls), for dev_setup <c>boss</c>.</summary>
public enum SummonKind
{
    /// <summary><c>NPC.SpawnOnPlayer</c> (Suspicious Looking Eye, Slime Crown, Worm Food, Bloody Spine, Abeemination,
    /// Deer Thing, mechanical summons, ...): off screen near the player, as vanilla.</summary>
    OnPlayer,
    /// <summary><c>NPC.SpawnSkeletron</c>: the Old Man's curse (needs night and the Old Man).</summary>
    Skeletron,
    /// <summary><c>NPC.SpawnWOF</c>: the Guide Voodoo Doll in lava (needs the underworld).</summary>
    WallOfFlesh,
    /// <summary>The Celestial Sigil: <c>WorldGen.StartImpendingDoom</c> (the 12 s countdown, then Moon Lord over the player).</summary>
    MoonLord,
}

/// <summary>A boss summon: the NPCs (TileID-style internal names, NPCID.Search) the game's summon spawns.</summary>
public sealed record BossSummon(string Display, SummonKind Kind, IReadOnlyList<string> Npcs);

/// <summary>
/// Parsing and validation for the test-only <c>dev_setup</c> command (docs/FAST-DEV.md). Pure: the mod applies it.
/// <code>
/// {"x":..,"y":..,                      teleport (feet-left standing tile, like get_state)
///  "clear_inventory":true, "items":[{"name":"Wooden Bow","count":1}],
///  "life":100, "life_max":260, "time":"noon"|"dusk"|"midnight"|"dawn"|"HH:MM", "clear_hostiles":true, "clear_items":true,
///  "forget_map":true,                   forget the revealed map, explore memory and travel trails
///  "reveal_map":{"x1":..,"y1":..,"x2":..,"y2":..},   reveal a rectangle of the map (seen in an earlier session)
///  "place_tiles":[{"x1":..,"y1":..,"x2":..,"y2":..,"clear":true} | {..,"tile":"Stone","shape":"q"} | {..,"tile":"BloomingHerbs","style":5} | {..,"liquid":"water"}],
///  "spawn":[{"npc":"King Slime","x":..,"y":..,"home"?:true}],
///  "boss":"Eater of Worlds" | ["The Twins", ...],   summoned the way the game does (<see cref="Summons"/>)
///  "god":true|false,                                 life (and breath) refilled every tick, death prevented; hits counted
///  "despawn":["Guide"],                             remove every NPC of these names (town NPCs too)
///  "no_spawns":true|false,                           no natural enemy spawns (cleared on entering a world)
///  "sync_jobs":true|false,                           the game thread waits for background searches (BackgroundWait)
///  "buffs":[{"name":"Ironskin","seconds":300}]}
/// </code>
/// Tile shapes (<c>shape</c>): "half", "down-left", "down-right", "up-left", "up-right", or the map glyphs '_', '\', '/',
/// 'r', 'q' (ArrayTileGrid.Parse), so fixture rows convert directly.
/// </summary>
public static class DevSetup
{
    public const long MaxTiles = 40_000;
    public const int MaxItems = 40, MaxSpawns = 20, MaxStack = 9999;
    public static readonly string[] Liquids = { "water", "lava", "honey", "shimmer" };

    public static List<TileOp> ParseTiles(JsonElement p)
    {
        var ops = new List<TileOp>();
        if (!Params.Has(p, "place_tiles")) return ops;
        var arr = p.GetProperty("place_tiles");
        if (arr.ValueKind != JsonValueKind.Array) throw Bad("place_tiles must be an array");
        long total = 0;
        int i = 0;
        foreach (var e in arr.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object) throw Bad($"place_tiles[{i}] must be an object");
            int x1 = Params.Int(e, "x1"), y1 = Params.Int(e, "y1");
            int x2 = Params.Int(e, "x2", x1), y2 = Params.Int(e, "y2", y1);
            if (x2 < x1) (x1, x2) = (x2, x1);
            if (y2 < y1) (y1, y2) = (y2, y1);
            bool clear = Params.Bool(e, "clear", false);
            string? tile = Params.Has(e, "tile") ? Params.String(e, "tile") : null;
            string? liquid = Params.Has(e, "liquid") ? Params.String(e, "liquid").Trim().ToLowerInvariant() : null;
            string? wall = Params.Has(e, "wall") ? Params.String(e, "wall").Trim() : null;
            bool wire = Params.Bool(e, "wire", false);
            int kinds = (clear ? 1 : 0) + (tile != null ? 1 : 0) + (liquid != null ? 1 : 0) + (wall != null ? 1 : 0);
            if (kinds > 1 || (kinds == 0 && !wire)) throw Bad($"place_tiles[{i}] needs exactly one of clear: true, tile, liquid, wall (or only wire: true)");
            int dir = 0;
            if (Params.Has(e, "dir"))
            {
                string d = Params.String(e, "dir").Trim().ToLowerInvariant();
                dir = d == "left" ? -1 : d == "right" ? 1 : throw Bad($"place_tiles[{i}].dir must be left or right");
            }
            TileOp op;
            if (kinds == 0) op = new TileOp(TileOpKind.Wire, x1, y1, x2, y2, null, Wire: true);
            else if (clear) op = new TileOp(TileOpKind.Clear, x1, y1, x2, y2, null);
            else if (wall != null)
            {
                if (wall.Length == 0) throw Bad($"place_tiles[{i}].wall is empty");
                op = new TileOp(TileOpKind.Wall, x1, y1, x2, y2, wall, Wire: wire);
            }
            else if (tile != null)
            {
                if (tile.Trim().Length == 0) throw Bad($"place_tiles[{i}].tile is empty");
                var slope = TileSlope.None;
                bool half = false;
                if (Params.Has(e, "shape") && !TryShape(Params.String(e, "shape"), out slope, out half))
                    throw Bad($"place_tiles[{i}].shape must be half, down-left, down-right, up-left, up-right (or _ \\ / r q)");
                int style = Params.Int(e, "style", -1);
                if (style < -1 || style > 1000) throw Bad($"place_tiles[{i}].style must be 0..1000");
                op = new TileOp(TileOpKind.Tile, x1, y1, x2, y2, tile.Trim(), slope, half, style, wire, dir);
            }
            else
            {
                if (Array.IndexOf(Liquids, liquid) < 0) throw Bad($"place_tiles[{i}].liquid must be one of {string.Join(", ", Liquids)}");
                op = new TileOp(TileOpKind.Liquid, x1, y1, x2, y2, liquid);
            }
            total += op.Count;
            if (total > MaxTiles) throw Bad($"place_tiles covers more than {MaxTiles} tiles");
            ops.Add(op);
            i++;
        }
        return ops;
    }

    public static bool TryShape(string s, out TileSlope slope, out bool half)
    {
        slope = TileSlope.None;
        half = false;
        switch (s.Trim().ToLowerInvariant())
        {
            case "half": case "_": half = true; return true;
            case "down-left": case "\\": slope = TileSlope.DownLeft; return true;
            case "down-right": case "/": slope = TileSlope.DownRight; return true;
            case "up-left": case "r": slope = TileSlope.UpLeft; return true;
            case "up-right": case "q": slope = TileSlope.UpRight; return true;
            case "none": case "": return true;
            default: return false;
        }
    }

    public static List<BuffSpec> ParseBuffs(JsonElement p)
    {
        var list = new List<BuffSpec>();
        if (!Params.Has(p, "buffs")) return list;
        var arr = p.GetProperty("buffs");
        if (arr.ValueKind != JsonValueKind.Array) throw Bad("buffs must be an array");
        foreach (var e in arr.EnumerateArray())
        {
            var name = Params.String(e, "name").Trim();
            int seconds = Params.Int(e, "seconds", 300);
            if (name.Length == 0) throw Bad("buffs: empty name");
            if (seconds < 1 || seconds > 3600 * 24) throw Bad("buffs: seconds must be 1..86400");
            list.Add(new BuffSpec(name, seconds));
        }
        if (list.Count > MaxItems) throw Bad($"at most {MaxItems} buffs");
        return list;
    }

    /// <summary>Bosses by display name or alias, with the summon the game uses for each.</summary>
    public static readonly IReadOnlyList<(string[] Names, BossSummon Summon)> Summons = new (string[], BossSummon)[]
    {
        (new[] { "eye of cthulhu", "eoc", "eyeofcthulhu" }, new("Eye of Cthulhu", SummonKind.OnPlayer, new[] { "EyeofCthulhu" })),
        (new[] { "king slime", "kingslime" }, new("King Slime", SummonKind.OnPlayer, new[] { "KingSlime" })),
        (new[] { "eater of worlds", "eow", "eaterofworlds", "eaterofworldshead" }, new("Eater of Worlds", SummonKind.OnPlayer, new[] { "EaterofWorldsHead" })),
        (new[] { "brain of cthulhu", "boc", "brainofcthulhu" }, new("Brain of Cthulhu", SummonKind.OnPlayer, new[] { "BrainofCthulhu" })),
        (new[] { "queen bee", "queenbee" }, new("Queen Bee", SummonKind.OnPlayer, new[] { "QueenBee" })),
        (new[] { "skeletron", "skeletronhead" }, new("Skeletron", SummonKind.Skeletron, new[] { "SkeletronHead" })),
        (new[] { "deerclops" }, new("Deerclops", SummonKind.OnPlayer, new[] { "Deerclops" })),
        (new[] { "wall of flesh", "wof", "wallofflesh" }, new("Wall of Flesh", SummonKind.WallOfFlesh, new[] { "WallofFlesh" })),
        (new[] { "queen slime", "queenslime", "queenslimeboss" }, new("Queen Slime", SummonKind.OnPlayer, new[] { "QueenSlimeBoss" })),
        (new[] { "the twins", "twins" }, new("The Twins", SummonKind.OnPlayer, new[] { "Retinazer", "Spazmatism" })),
        (new[] { "the destroyer", "destroyer", "thedestroyer" }, new("The Destroyer", SummonKind.OnPlayer, new[] { "TheDestroyer" })),
        (new[] { "skeletron prime", "skeletronprime" }, new("Skeletron Prime", SummonKind.OnPlayer, new[] { "SkeletronPrime" })),
        (new[] { "plantera" }, new("Plantera", SummonKind.OnPlayer, new[] { "Plantera" })),
        (new[] { "golem" }, new("Golem", SummonKind.OnPlayer, new[] { "Golem" })),
        (new[] { "duke fishron", "dukefishron" }, new("Duke Fishron", SummonKind.OnPlayer, new[] { "DukeFishron" })),
        (new[] { "empress of light", "empress", "hallowboss" }, new("Empress of Light", SummonKind.OnPlayer, new[] { "HallowBoss" })),
        (new[] { "moon lord", "moonlord", "moonlordcore" }, new("Moon Lord", SummonKind.MoonLord, new[] { "MoonLordCore" })),
    };

    /// <summary>World progress flags dev_setup <c>downed</c> may set (test instances only): key → the vanilla flag.</summary>
    public static readonly IReadOnlyList<string> DownedKeys = new[]
    {
        "skeletron", "plantera", "golem", "cultist", "solar", "vortex", "nebula", "stardust", "moonlord",
    };

    /// <summary><c>downed: {"golem": true, "cultist": false, ...}</c>: the world's defeated flags (<see cref="DownedKeys"/>).
    /// Unknown keys or non-booleans are bad_params.</summary>
    public static Dictionary<string, bool> ParseDowned(JsonElement p)
    {
        var d = new Dictionary<string, bool>();
        if (!Params.Has(p, "downed")) return d;
        var o = p.GetProperty("downed");
        if (o.ValueKind != JsonValueKind.Object) throw Bad("downed must be an object like {\"golem\": true}");
        foreach (var prop in o.EnumerateObject())
        {
            string k = prop.Name.Trim().ToLowerInvariant();
            if (!DownedKeys.Contains(k)) throw Bad($"downed: unknown flag '{prop.Name}' (one of: {string.Join(", ", DownedKeys)})");
            if (prop.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw Bad($"downed.{prop.Name} must be true or false");
            d[k] = prop.Value.GetBoolean();
        }
        return d;
    }

    /// <summary>The four Celestial Pillars, as dev_setup <c>pillar_shields</c> keys.</summary>
    public static readonly IReadOnlyList<string> PillarKeys = new[] { "solar", "vortex", "nebula", "stardust" };

    /// <summary><c>pillar_shields: {"solar": 100, ...}</c>: kills left before each pillar's shield drops (0..100).</summary>
    public static Dictionary<string, int> ParsePillarShields(JsonElement p)
    {
        var d = new Dictionary<string, int>();
        if (!Params.Has(p, "pillar_shields")) return d;
        var o = p.GetProperty("pillar_shields");
        if (o.ValueKind != JsonValueKind.Object) throw Bad("pillar_shields must be an object like {\"solar\": 100}");
        foreach (var prop in o.EnumerateObject())
        {
            string k = prop.Name.Trim().ToLowerInvariant();
            if (!PillarKeys.Contains(k)) throw Bad($"pillar_shields: unknown pillar '{prop.Name}' (one of: {string.Join(", ", PillarKeys)})");
            if (prop.Value.ValueKind != JsonValueKind.Number || !prop.Value.TryGetInt32(out int v) || v < 0 || v > 100)
                throw Bad($"pillar_shields.{prop.Name} must be 0..100");
            d[k] = v;
        }
        return d;
    }

    public static BossSummon? FindBoss(string name)
    {
        var n = name.Trim().ToLowerInvariant();
        foreach (var (names, summon) in Summons)
            if (Array.IndexOf(names, n) >= 0) return summon;
        return null;
    }

    /// <summary><c>boss</c>: one name or a list. Unknown names are bad_params (with the known ones).</summary>
    public static List<BossSummon> ParseBosses(JsonElement p)
    {
        var list = new List<BossSummon>();
        if (!Params.Has(p, "boss")) return list;
        var v = p.GetProperty("boss");
        var names = v.ValueKind switch
        {
            JsonValueKind.String => new List<string> { v.GetString()! },
            JsonValueKind.Array => v.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString()! : "").ToList(),
            _ => throw Bad("boss must be a name or a list of names"),
        };
        foreach (var n in names)
            list.Add(FindBoss(n) ?? throw Bad($"unknown boss '{n}' (one of: {string.Join(", ", Summons.Select(s => s.Summon.Display))})"));
        if (list.Count > 4) throw Bad("at most 4 bosses");
        return list;
    }

    public static List<ItemSpec> ParseItems(JsonElement p)
    {
        var list = new List<ItemSpec>();
        if (!Params.Has(p, "items")) return list;
        var arr = p.GetProperty("items");
        if (arr.ValueKind != JsonValueKind.Array) throw Bad("items must be an array");
        foreach (var e in arr.EnumerateArray())
        {
            var name = Params.String(e, "name").Trim();
            int count = Params.Int(e, "count", 1);
            if (name.Length == 0) throw Bad("items: empty name");
            if (count < 1 || count > MaxStack) throw Bad($"items: count must be 1..{MaxStack}");
            list.Add(new ItemSpec(name, count));
        }
        if (list.Count > MaxItems) throw Bad($"at most {MaxItems} items");
        return list;
    }

    public static List<SpawnSpec> ParseSpawns(JsonElement p)
    {
        var list = new List<SpawnSpec>();
        if (!Params.Has(p, "spawn")) return list;
        var arr = p.GetProperty("spawn");
        if (arr.ValueKind != JsonValueKind.Array) throw Bad("spawn must be an array");
        foreach (var e in arr.EnumerateArray())
            list.Add(new SpawnSpec(Params.String(e, "npc").Trim(), Params.Int(e, "x"), Params.Int(e, "y"), Params.Bool(e, "home", false)));
        if (list.Count > MaxSpawns) throw Bad($"at most {MaxSpawns} spawns");
        return list;
    }

    /// <summary>"dawn" (4:30 AM), "noon", "dusk" (7:30 PM), "midnight" or "H:MM" (24 h) → Main.dayTime / Main.time.</summary>
    public static bool TryParseTime(string s, out bool dayTime, out double time)
    {
        dayTime = true;
        time = 0;
        int minutes;
        switch (s.Trim().ToLowerInvariant())
        {
            case "dawn": minutes = 4 * 60 + 30; break;
            case "noon": minutes = 12 * 60; break;
            case "dusk": minutes = 19 * 60 + 30; break;
            case "midnight": minutes = 0; break;
            default:
                var parts = s.Trim().Split(':');
                if (parts.Length != 2
                    || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var h)
                    || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var m)
                    || h > 23 || m > 59)
                    return false;
                minutes = h * 60 + m;
                break;
        }
        // Game clock: day starts 4:30 AM and lasts 54000 ticks (until 7:30 PM); 1 game minute = 60 ticks.
        int sinceDawn = ((minutes - (4 * 60 + 30)) % 1440 + 1440) % 1440;
        double ticks = sinceDawn * 60.0;
        if (ticks < 54000) { dayTime = true; time = ticks; }
        else { dayTime = false; time = ticks - 54000; }
        return true;
    }

    private static CommandError Bad(string msg) => new("bad_params", msg);
}
