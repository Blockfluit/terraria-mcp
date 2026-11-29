using LlmPlayer.Bridge;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Map;
using LlmPlayer.Observe;
using Terraria;

namespace LlmPlayer.Commands;

/// <summary>Observation commands (always allowed while in a world; never need control).</summary>
[CommandGroup]
public static class ObserveCommands
{
    private static readonly Dictionary<char, string> MarkerNames = new()
    {
        ['E'] = "hostile npc",
        ['N'] = "town npc",
        ['i'] = "dropped item",
    };

    public static void Register()
    {
        CommandRouter.Register("get_state", _ => StateReader.Read(), isAction: false);

        // Main-thread budget watchdog (Observe/Perf): per-name count/avg/max/slow of the mod's own work (commands, task and
        // reflex ticks, get_state's parts), worst first. Bridge only (dev tooling, fine in instance 0: no world info).
        CommandRouter.Register("get_perf", p => Perf.View(Params.Bool(p, "reset", false), Params.Int(p, "top", 60)),
            isAction: false, requiresWorld: false);

        // Jungle biome check (Queen Bee enrages outside the Underground Jungle): the game's count here, seen-tile counts
        // along an optional arena row x1..x2 at y (default the player's row).
        CommandRouter.Register("check_biome", p =>
        {
            int? Opt(string n) => Params.Has(p, n) ? Params.Int(p, n) : null;
            int? x1 = Opt("x1"), x2 = Opt("x2");
            if ((x1 == null) != (x2 == null)) throw new CommandError(ErrorCodes.BadParams, "give both x1 and x2 (the arena's columns), or neither");
            if (x1 != null && Math.Abs(x2!.Value - x1.Value) > 3000) throw new CommandError(ErrorCodes.BadParams, "arena is at most 3000 wide");
            return JungleCheck.Read(Main.LocalPlayer, x1, x2, Opt("y"));
        }, isAction: false);

        // Open or close a door in interaction reach, like a right-click (vanilla WorldGen.OpenDoor/CloseDoor path).
        CommandRouter.Register("door", p =>
        {
            int x = Params.Int(p, "x"), y = Params.Int(p, "y");
            string action = (Params.Has(p, "action") ? p.GetProperty("action").GetString() : "close")?.Trim().ToLowerInvariant() ?? "close";
            var player = Main.LocalPlayer;
            if (!WorldGen.InWorld(x, y) || !Visibility.IsTileVisible(x, y)) throw new CommandError(ErrorCodes.NotVisible, $"({x},{y}) is not visible");
            if (!TileClass.IsDoor(Main.tile[x, y].TileType) || !Main.tile[x, y].HasTile)
                throw new CommandError(ErrorCodes.BadParams, $"no door at ({x},{y}) (inspect shows what is there)");
            if (!LlmPlayer.Interact.DoorActions.InReach(player, x, y))
                throw new CommandError(ErrorCodes.BadParams, $"door at ({x},{y}) is out of reach: move_to next to it first");
            // A locked door (the Lihzahrd Door): "open" unlocks it first with a Temple Key, as a right-click does.
            bool unlocked = false;
            if (action == "open" && LlmPlayer.Interact.DoorActions.IsLocked(x, y))
            {
                if (LlmPlayer.Interact.DoorActions.UnlockRefusal(player) is { } lockWhy)
                    throw new CommandError(ErrorCodes.MissingItem, $"door at ({x},{y}): {lockWhy}");
                unlocked = LlmPlayer.Interact.DoorActions.TryUnlock(player, x, y);
                if (!unlocked) throw new CommandError(ErrorCodes.BadParams, $"door at ({x},{y}) didn't unlock (the game refused)");
            }
            bool ok = action switch
            {
                "open" => LlmPlayer.Interact.DoorActions.TryOpen(player, x, y),
                "close" => LlmPlayer.Interact.DoorActions.TryClose(player, x, y),
                _ => throw new CommandError(ErrorCodes.BadParams, "action must be open or close"),
            };
            return new { Door = new { X = x, Y = y }, Action = action, Done = ok, Unlocked = unlocked ? true : (bool?)null,
                Note = ok ? null : (action == "close" ? "it didn't close (already closed, or something stands in the doorway)" : "it didn't open (already open, locked or blocked)") };
        }, isAction: true);

        // What exactly is on one visible tile: get_map draws small objects (saplings, rocks, herbs) as air.
        CommandRouter.Register("inspect", p =>
        {
            int x = Params.Int(p, "x"), y = Params.Int(p, "y");
            if (!WorldGen.InWorld(x, y)) throw new CommandError(ErrorCodes.BadParams, $"({x},{y}) is outside the world");
            if (!Visibility.IsTileVisible(x, y)) throw new CommandError(ErrorCodes.NotVisible, $"({x},{y}) is not visible");
            var t = Main.tile[x, y];
            SeenTiles.Note(x, y);
            var info = new GameTileGrid(Main.LocalPlayer).Get(x, y);
            return new
            {
                X = x, Y = y,
                Tile = t.HasTile ? TileClass.Name(t.TileType) : null,
                Solid = t.HasTile && Main.tileSolid[t.TileType] && !t.IsActuated,
                Cuttable = t.HasTile && Main.tileCut[t.TileType],
                Wall = t.WallType == 0 ? null
                    : Terraria.ID.WallID.Search.TryGetName(t.WallType, out var wn) ? wn : $"wall {t.WallType}",
                Liquid = t.LiquidAmount > 0 ? (t.LiquidType == Terraria.ID.LiquidID.Lava ? "lava" : t.LiquidType == Terraria.ID.LiquidID.Honey ? "honey" : "water") : null,
                Protected = Safety.Protection.IsProtected(x, y),
                PickPower = t.HasTile && Main.tileSolid[t.TileType] ? info.PickPowerRequired : (int?)null,
                // Sloped / half blocks: the player walks over them without jumping.
                Shape = info.ShapeName,
            };
        }, isAction: false);

        // A square around the player (radius) or around any x,y, or a rectangle x1,y1..x2,y2 up to 160x100: e.g. a planned
        // arena far off. Fair vision as everywhere: only map-revealed / visible / touching tiles, the rest '?'.
        CommandRouter.Register("get_map", p =>
        {
            int? Opt(string n) => Params.Has(p, n) ? Params.Int(p, n) : null;
            var player = Main.LocalPlayer;
            var (x, y) = StateReader.StandingTile(player);
            var me = new TilePoint(x, y);
            var w = MapWindow.Resolve(me, Opt("radius"), Opt("x"), Opt("y"), Opt("x1"), Opt("y1"), Opt("x2"), Opt("y2"), out var err)
                    ?? throw new CommandError(ErrorCodes.BadParams, err!);
            SeenTiles.NoteVisible(player, w.Left, w.Top, w.Width, w.Height); // what the map shows is remembered (mine / loot_chest later)
            return new { Map = MapRenderer.RenderRect(new GameTileGrid(player), w.Left, w.Top, w.Width, w.Height, me, Markers(player), MarkerNames) };
        }, isAction: false);

        CommandRouter.Register("get_entities", p =>
        {
            int radius = Params.Int(p, "radius", EntityReader.DefaultRadius);
            return new { Entities = EntityReader.Read(Main.LocalPlayer, radius) };
        }, isAction: false);

        CommandRouter.Register("find", p => new
        {
            Results = Finder.Find(Main.LocalPlayer, Params.String(p, "category"), Params.StringOrNull(p, "name"),
                Params.Int(p, "radius", Finder.DefaultRadius)),
        }, isAction: false);

        CommandRouter.Register("get_inventory", _ => InventoryReader.Read(Main.LocalPlayer), isAction: false);
    }

    /// <summary>Visible hostiles 'E', town NPCs 'N', dropped items 'i'. Critters aren't marked.
    /// Hostiles win when several share a tile.</summary>
    private static Dictionary<TilePoint, char> Markers(Player player)
    {
        var markers = new Dictionary<TilePoint, char>();
        foreach (var e in EntityReader.ReadAll(player, MapRenderer.MaxWidth)) // only visible ones (on screen)
        {
            char c = e.Kind switch
            {
                EntityKind.Hostile => 'E',
                EntityKind.Town => 'N',
                EntityKind.Item => 'i',
                _ => '\0',
            };
            if (c == '\0') continue;
            var pt = new TilePoint(e.X, e.Y);
            if (c == 'E' || !markers.ContainsKey(pt)) markers[pt] = c;
        }
        return markers;
    }
}
