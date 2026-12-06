using LlmPlayer.Bridge;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Map;
using LlmPlayer.Observe;
using LlmPlayer.Tasks;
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

        // Wall of Flesh pre-fight check: what stops or hides the run along the bridge row x1..x2 (standing row y, default
        // the player's), from the tiles seen so far (Core BridgeCheck).
        CommandRouter.Register("check_bridge", p =>
        {
            int x1 = Params.Int(p, "x1"), x2 = Params.Int(p, "x2");
            if (Math.Abs(x2 - x1) > 3000) throw new CommandError(ErrorCodes.BadParams, "the bridge is at most 3000 wide");
            var player = Main.LocalPlayer;
            int y = Params.Has(p, "y") ? Params.Int(p, "y") : StateReader.StandingTile(player).Y;
            var found = Core.Combat.BridgeCheck.Scan(new GameTileGrid(player), y, Math.Min(x1, x2), Math.Max(x1, x2));
            string? text = Core.Combat.BridgeCheck.Describe(found, y, out int? seenTo);
            var shown = found.Where(o => o.Kind != Core.Combat.BridgeIssue.Unknown).ToList();
            int unseen = found.Where(o => o.Kind == Core.Combat.BridgeIssue.Unknown).Sum(o => o.X2 - o.X1 + 1);
            // doll: "left" / "right" = the end the Guide Voodoo Doll is thrown from (and the way it is thrown): is there
            // lava under the columns past that tip, or rock that catches it?
            object? doll = null;
            string? dollText = null;
            bool dollBad = false;
            if (Params.StringOrNull(p, "doll") is { } side)
            {
                int dir = side switch { "left" => -1, "right" => 1, _ => throw new CommandError(ErrorCodes.BadParams, "doll must be \"left\" or \"right\"") };
                int tip = dir < 0 ? Math.Min(x1, x2) : Math.Max(x1, x2);
                var (rock, unk) = Core.Combat.BridgeCheck.DollColumn(new GameTileGrid(player), tip, y, dir);
                dollBad = rock.Count > 0 || unk.Count > 0;
                dollText = rock.Count > 0
                    ? $"DOLL COLUMN: rock under the throw at {string.Join(", ", rock.Select(r => $"({r.X},{r.Y})"))}: the doll lands on it instead of the lava (mine it, or throw from where only lava is below)"
                    : unk.Count > 0 ? $"doll column: x{string.Join(", x", unk)} not seen down to the lava: look below the tip first"
                    : $"doll column: lava under x{tip + dir}..x{tip + dir * Core.Combat.BridgeCheck.DollColumns}";
                doll = new { Side = side, Tip = tip, Ok = !dollBad, Rock = rock.Select(r => new { r.X, r.Y }).ToList(), Unseen = unk.Count > 0 ? unk : null, Summary = dollText };
            }
            return new
            {
                Y = y,
                X1 = Math.Min(x1, x2),
                X2 = Math.Max(x1, x2),
                Clear = shown.Count == 0 && unseen == 0 && !dollBad,
                Doll = doll,
                Blocked = shown.Any(o => o.Blocks),
                Obstacles = shown.Take(60).Select(o => new
                {
                    Kind = o.Kind switch
                    {
                        Core.Combat.BridgeIssue.Wall => "wall",
                        Core.Combat.BridgeIssue.Block => "block",
                        Core.Combat.BridgeIssue.LowCeiling => "low_ceiling",
                        Core.Combat.BridgeIssue.Gap => "gap",
                        _ => "platform",
                    },
                    o.X1,
                    o.X2,
                    Rows = o.Rows > 0 ? o.Rows : (int?)null,
                    o.Blocks,
                    Protected = o.Protected ? true : (bool?)null,
                    Object = o.Object ? true : (bool?)null,
                }).ToList(),
                More = shown.Count > 60 ? shown.Count - 60 : (int?)null,
                UnseenColumns = unseen > 0 ? unseen : (int?)null,
                UnseenFrom = seenTo,
                Summary = (text ?? (unseen == 0 ? $"clear: nothing on row y{y} from x{Math.Min(x1, x2)} to x{Math.Max(x1, x2)} stops the run, hides the wall or lowers the ceiling"
                              : "nothing wrong in the columns seen so far"))
                          + (unseen > 0 ? $"; {unseen} columns not seen yet (from x{seenTo}): walk the bridge once and check again" : "")
                          + (dollText != null ? "; " + dollText : ""),
            };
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
                Tile = t.HasTile ? Finder.HerbName(t) ?? Core.Observe.Crystals.Name(t.TileType, t.TileFrameX) ?? TileClass.Name(t.TileType) : null,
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

        CommandRouter.Register("observe", p => Observe(p), isAction: false);
    }

    private static readonly Core.Observe.InventoryDelta InvDelta = new();

    /// <summary>
    /// observe: several reads in one reply, from the same readers as the separate tools (get_state, get_entities, the
    /// state's drops, get_inventory, get_plan, get_task, get_metrics flags, the recent events). The inventory comes as
    /// changes since the last observe when since_version names it. Read-only (ClientPolicy): safe from a read client.
    /// </summary>
    private static object Observe(System.Text.Json.JsonElement p)
    {
        using var _ = Perf.Measure("observe");
        List<string>? include = null;
        if (Params.Has(p, "include"))
        {
            var v = p.GetProperty("include");
            if (v.ValueKind != System.Text.Json.JsonValueKind.Array || v.EnumerateArray().Any(e => e.ValueKind != System.Text.Json.JsonValueKind.String))
                throw new CommandError(ErrorCodes.BadParams, "include must be an array of part names, e.g. [\"state\", \"plan\"]");
            include = v.EnumerateArray().Select(e => e.GetString()!).ToList();
        }
        var parts = Core.Observe.ObserveParts.Parse(include, out var bad) ?? throw new CommandError(ErrorCodes.BadParams, bad!);
        int radius = Math.Clamp(Params.Int(p, "radius", EntityReader.DefaultRadius), 1, EntityReader.MaxRadius);
        int? since = Params.Has(p, "since_version") ? Params.Int(p, "since_version") : null;
        var player = Main.LocalPlayer;
        var o = new Dictionary<string, object?>();
        bool has(string part) => parts.Contains(part);
        if (has(Core.Observe.ObserveParts.State))
            using (Perf.Measure("observe.state"))
                o["State"] = StateReader.Read(recentEvents: !has(Core.Observe.ObserveParts.RecentEvents), task: !has(Core.Observe.ObserveParts.Task));
        if (has(Core.Observe.ObserveParts.Entities))
            using (Perf.Measure("observe.entities")) o["Entities"] = EntityReader.Read(player, radius);
        if (has(Core.Observe.ObserveParts.Drops))
            using (Perf.Measure("observe.drops")) o["Drops"] = LlmPlayer.Inventory.Drops.StateView(player) ?? new List<object>();
        if (has(Core.Observe.ObserveParts.Inventory))
            using (Perf.Measure("observe.inventory")) InventoryPart(player, since, o);
        if (has(Core.Observe.ObserveParts.Plan)) o["Plan"] = PlanRunner.View();
        if (has(Core.Observe.ObserveParts.Task))
            o["Task"] = new { Current = TaskHost.CurrentReport, LastFinished = TaskHost.LastFinished,
                InstantActionSince = TaskHost.CurrentReport == null ? TaskHost.InstantSinceFinished : null };
        if (has(Core.Observe.ObserveParts.MetricsFlags))
            using (Perf.Measure("observe.metrics")) o["MetricsFlags"] = PlayMetricsHost.Report("10m", false).Flags;
        if (has(Core.Observe.ObserveParts.RecentEvents)) o["RecentEvents"] = RecentEvents.Log.Drain();
        return o;
    }

    /// <summary>The full inventory (get_inventory's shape) and a version; with since_version = the last observe's
    /// version only the changed slots ({where, slot, name, stack, wasName, wasStack}) and the coin change in copper.</summary>
    private static void InventoryPart(Player player, int? since, Dictionary<string, object?> o)
    {
        var inv = InventoryReader.Read(player);
        var now = new Dictionary<Core.Observe.SlotKey, (string, int)>();
        foreach (var s in inv.Hotbar.Concat(inv.Inventory).Concat(inv.Ammo)) now[new("inventory", s.Slot)] = (s.Name, s.Stack);
        foreach (var s in inv.Armor.Concat(inv.Accessories)) now[new("armor", s.Slot)] = (s.Name, s.Stack);
        long coins = inv.Coins.Copper + inv.Coins.Silver * 100L + inv.Coins.Gold * 10_000L + inv.Coins.Platinum * 1_000_000L;
        var (changes, coinDelta) = InvDelta.Update(now, coins, since);
        o["InventoryVersion"] = InvDelta.Version;
        if (changes == null) o["Inventory"] = inv;
        else o["InventoryChanges"] = new { Slots = changes, CoinsCopper = coinDelta, inv.FreeSlots, inv.SelectedSlot };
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
