using System.Text.Json;
using LlmPlayer.Bridge;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Gather;
using LlmPlayer.Core.Grid;
using LlmPlayer.Observe;
using LlmPlayer.Tasks;
using Terraria;
using Terraria.ID;

namespace LlmPlayer.Commands;

/// <summary>mine, mine_area, chop_tree, pick_up_items (actions). Validation errors come back immediately; otherwise
/// the task starts and they return <c>{started:true, task}</c>.</summary>
[CommandGroup]
public static class GatherCommands
{
    public const int MaxPickupRadius = 40;

    public static void Register()
    {
        CommandRouter.Register("mine", p =>
        {
            var t = new TilePoint(Params.Int(p, "x"), Params.Int(p, "y"));
            // allow_bed: break your own Bed (protected furniture otherwise), e.g. to drop a spawn point that enemies
            // camp (seen: a Goblin Army killed the bot at its jungle bed on every respawn).
            bool allowBed = Params.Bool(p, "allow_bed", false);
            // allow_station: break a crafting station outside NPC houses / spawn and take it along (an Underworld
            // ruin's Hellforge: the Adamantite Forge recipe consumes one).
            bool allowStation = Params.Bool(p, "allow_station", false);
            bool torches = Params.Bool(p, "torches", true);
            MineTask Make()
            {
                var tiles = MineTask.Validate(Main.LocalPlayer, new[] { t }, area: false, out _, allowBed, allowStation: allowStation);
                return new MineTask(tiles, "mine", torches: torches, allowBed: allowBed, allowStation: allowStation, dryStands: true);
            }
            // Seen before, not in view now (ore a Spelunker Potion showed, a crystal explore_caves reported): walk within
            // sight first, then check and mine as usual. Never-seen tiles are still refused (not_visible).
            if (WorldGen.InWorld(t.X, t.Y, 10) && SeenTiles.Remembered(t.X, t.Y))
            {
                if (HeldItemLease.PickPower(Main.LocalPlayer) <= 0) throw new CommandError(ErrorCodes.MissingItem, "no pickaxe in inventory");
                var walk = new SightFirstTask("mine", t, Make);
                TaskHost.Start(walk);
                return new { Started = true, Task = walk.Name, SightFirst = true, Note = (string?)$"{t} was seen before but is not in view: walking within sight first, then mining" };
            }
            var task = Make();
            TaskHost.Start(task);
            return new { Started = true, Task = task.Name, SightFirst = false, Note = (string?)null };
        }, isAction: true);

        // One ore vein (or `max` tiles of any block): visible tiles of the same type 8-connected to (x,y), nearest to
        // it first, without whatever surrounds them.
        CommandRouter.Register("mine_vein", p =>
        {
            int x = Params.Int(p, "x"), y = Params.Int(p, "y");
            var player = Main.LocalPlayer;
            if (!WorldGen.InWorld(x, y, 10)) throw new CommandError(ErrorCodes.BadParams, $"({x},{y}) is outside the world");
            if (!Visibility.IsTileVisible(x, y)) throw new CommandError(ErrorCodes.NotVisible, $"({x},{y}) is not visible");
            var start = Main.tile[x, y];
            if (!start.HasTile || !Main.tileSolid[start.TileType] || Main.tileAxe[start.TileType])
                throw new CommandError(ErrorCodes.BadParams, $"no block at ({x},{y}) (find category=ore or category=block)");
            ushort type = start.TileType;
            // Ore: the whole vein by default. Other blocks (stone, sand, clay…) form huge connected masses: then max
            // says how many tiles to take (e.g. 20 stone for a furnace).
            bool ore = TileID.Sets.Ore[type];
            int max = Params.Has(p, "max") ? Params.Int(p, "max") : ore ? MiningOrder.MaxAreaTiles : 20;
            if (max < 1 || max > MiningOrder.MaxAreaTiles)
                throw new CommandError(ErrorCodes.BadParams, $"max must be 1..{MiningOrder.MaxAreaTiles}");
            var vein = VeinMath.Collect((tx, ty) => WorldGen.InWorld(tx, ty, 10) && Visibility.IsTileVisible(tx, ty)
                && Main.tile[tx, ty] is { HasTile: true } t && t.TileType == type, new TilePoint(x, y), max);
            var (px, py) = StateReader.StandingTile(player);
            var ordered = MiningOrder.Order(vein, new TilePoint(px, py));
            var tiles = MineTask.Validate(player, ordered, area: true, out var skipped);
            if (tiles.Count == 0)
                throw new CommandError(ErrorCodes.BadParams, $"nothing in that vein can be mined (skipped: {skipped.Summary()})");
            var task = new MineTask(tiles, "mine_vein", skipped, Params.Bool(p, "torches", true), dryStands: true);
            TaskHost.Start(task);
            return new
            {
                Started = true, Task = task.Name, Ore = TileClass.Name(type), Tiles = tiles.Count,
                Skipped = skipped.Count, SkippedReasons = skipped.ByReason,
            };
        }, isAction: true);

        CommandRouter.Register("mine_area", p =>
        {
            int x1 = Params.Int(p, "x1"), y1 = Params.Int(p, "y1"), x2 = Params.Int(p, "x2"), y2 = Params.Int(p, "y2");
            long count = MiningOrder.RectCount(x1, y1, x2, y2);
            if (count > MiningOrder.MaxAreaTiles)
                throw new CommandError(ErrorCodes.BadParams, $"area has {count} tiles; at most {MiningOrder.MaxAreaTiles}");
            var player = Main.LocalPlayer;
            var (px, py) = StateReader.StandingTile(player);
            var ordered = MiningOrder.Order(MiningOrder.Rect(x1, y1, x2, y2), new TilePoint(px, py));
            var notVisible = new List<TilePoint>();
            var tiles = MineTask.Validate(player, ordered, area: true, out var skipped, notVisible: notVisible);
            if (tiles.Count == 0)
                throw new CommandError(ErrorCodes.BadParams, $"nothing a pickaxe can mine in that area (skipped: {skipped.Summary()})");
            // Tiles not visible yet are retried as the digging reveals them (MineTask).
            var task = new MineTask(tiles, "mine_area", skipped, Params.Bool(p, "torches", true), notVisible: notVisible, dryStands: true);
            TaskHost.Start(task);
            return new
            {
                Started = true, Task = task.Name, Tiles = tiles.Count,
                Skipped = skipped.Count, SkippedReasons = skipped.ByReason, SkippedTiles = skipped.Examples,
            };
        }, isAction: true);

        CommandRouter.Register("catch", p =>
        {
            var pl = Main.LocalPlayer;
            int net = CatchTask.NetSlot(pl);
            if (net < 0) throw new CommandError(ErrorCodes.BadParams, "no Bug Net in the inventory (the Merchant sells one)");
            string? name = Params.StringOrNull(p, "name")?.Trim();
            if (name?.Length == 0) name = null;
            int count = Params.Int(p, "count", 1);
            float maxSeconds = Params.Float(p, "max_seconds", 60f);
            if (count is < 1 or > CatchTask.MaxCount) throw new CommandError(ErrorCodes.BadParams, $"count must be 1..{CatchTask.MaxCount}");
            if (!float.IsFinite(maxSeconds) || maxSeconds is < 1 or > 600) throw new CommandError(ErrorCodes.BadParams, "max_seconds must be 1..600");
            var task = new CatchTask(pl.inventory[net], name, count, maxSeconds);
            TaskHost.Start(task);
            return new { Started = true, Task = task.Name, Net = pl.inventory[net].Name };
        }, isAction: true);

        CommandRouter.Register("cut_plants", p =>
        {
            var pl = Main.LocalPlayer;
            int x1 = Params.Int(p, "x1"), y1 = Params.Int(p, "y1"), x2 = Params.Int(p, "x2"), y2 = Params.Int(p, "y2");
            long area = MiningOrder.RectCount(x1, y1, x2, y2);
            if (area > CutPlantsTask.MaxArea) throw new CommandError(ErrorCodes.BadParams, $"area has {area} tiles; at most {CutPlantsTask.MaxArea} (e.g. 400 across x 30 down)");
            int count = Params.Int(p, "count", 5);
            float maxSeconds = Params.Float(p, "max_seconds", 120f);
            if (count is < 1 or > CutPlantsTask.MaxCount) throw new CommandError(ErrorCodes.BadParams, $"count must be 1..{CutPlantsTask.MaxCount}");
            if (!float.IsFinite(maxSeconds) || maxSeconds is < 1 or > 600) throw new CommandError(ErrorCodes.BadParams, "max_seconds must be 1..600");
            int plants = CutPlantsTask.Plants(pl, Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2), Math.Max(y1, y2)).Count;
            if (plants == 0)
                throw new CommandError(ErrorCodes.BadParams, "no visible bait plant in that area (find category bait_plant lists patches nearby)");
            int net = CatchTask.NetSlot(pl);
            var task = new CutPlantsTask(x1, y1, x2, y2, net >= 0 ? pl.inventory[net] : null, count, maxSeconds);
            TaskHost.Start(task);
            return new { Started = true, Task = task.Name, Plants = plants, Net = net >= 0 ? pl.inventory[net].Name : null };
        }, isAction: true);

        // fish: the given water tile's pool, else the nearest visible water of at least 75 tiles (vanilla catches nothing below).
        CommandRouter.Register("fish", p =>
        {
            var pl = Main.LocalPlayer;
            int rodSlot = -1;
            for (int i = 0; i < 58; i++)
                if (!pl.inventory[i].IsAir && pl.inventory[i].fishingPole > (rodSlot < 0 ? 0 : pl.inventory[rodSlot].fishingPole)) rodSlot = i;
            if (rodSlot < 0) throw new CommandError(ErrorCodes.BadParams, "no fishing rod in the inventory (craft a Wood Fishing Pole: 8 Wood at a Work Bench)");
            if (Params.Has(p, "bait"))
            {
                int b = ItemLookup.FindSlot(pl, Params.String(p, "bait"));
                if (pl.inventory[b].bait <= 0) throw new CommandError(ErrorCodes.BadParams, $"{pl.inventory[b].Name} is not bait");
                int next = FishTask.NextBaitSlot(pl);
                // Vanilla takes the first bait (ammo slots, then main): put the chosen stack there, as a player would.
                if (next != b) Utils.Swap(ref pl.inventory[next], ref pl.inventory[b]);
            }
            int baitSlot = FishTask.NextBaitSlot(pl);
            if (baitSlot < 0) throw new CommandError(ErrorCodes.BadParams, "no bait (worms, fireflies, Apprentice/Journeyman/Master Bait...)");
            if (pl.inventory[baitSlot].type == ItemID.TruffleWorm && !Params.Has(p, "bait"))
                throw new CommandError(ErrorCodes.BadParams, "the first bait is a Truffle Worm (summons Duke Fishron in the Ocean): move it away or pass bait:\"Truffle Worm\"");
            int maxCatches = Params.Int(p, "max_catches", 10);
            float maxSeconds = Params.Float(p, "max_seconds", 120f);
            if (maxCatches is < 1 or > 200) throw new CommandError(ErrorCodes.BadParams, "max_catches must be 1..200");
            if (!float.IsFinite(maxSeconds) || maxSeconds is < 1 or > 1800) throw new CommandError(ErrorCodes.BadParams, "max_seconds must be 1..1800");

            var grid = new GameTileGrid(pl);
            LiquidBody? pool;
            var (sx, sy) = StateReader.StandingTile(pl);
            var near = new TilePoint(sx, sy); // the stand nearest this wins: the given water tile, else the player
            if (Params.Has(p, "x") || Params.Has(p, "y"))
            {
                var t = near = new TilePoint(Params.Int(p, "x"), Params.Int(p, "y"));
                pool = LiquidBody.Measure(grid, t, 2000);
                if (pool == null || pool.Kind != TileKind.Water) throw new CommandError(ErrorCodes.BadParams, $"({t.X},{t.Y}) is not visible water");
            }
            else
            {
                pool = Finder.Find(pl, "liquid", null, Finder.MaxRadius).Where(f => f.Name.StartsWith("Water", StringComparison.Ordinal))
                    .Select(f => LiquidBody.Measure(grid, new TilePoint(f.X, f.Y), 2000))
                    .FirstOrDefault(b => b is { Kind: TileKind.Water, Tiles: >= 75 });
                if (pool == null) throw new CommandError(ErrorCodes.BadParams, "no visible water pool of 75+ tiles nearby (vanilla catches nothing in smaller ones); give x,y of a water tile");
            }
            if (pool.Tiles < 75 && !pool.OpenEdge)
                throw new CommandError(ErrorCodes.BadParams, $"{pool.Describe()}: vanilla needs 75+ water tiles to catch anything (300+ for full power)");
            var spot = FishingSpot.PickCounted(grid, pool, near)
                ?? throw new CommandError(ErrorCodes.BadParams, $"no dry place to stand beside the {pool.Describe()}");
            // Vanilla counts only the bobber row's run of water and the columns below it, not the whole body.
            string? waterNote = spot.Water >= FishingSpot.FullWater ? null
                : $"vanilla counts ~{spot.Water} water tiles at the aim (the surface run there and the water straight below it): "
                  + (spot.Water < FishingSpot.MinWater ? $"under {FishingSpot.MinWater} nothing bites" : $"under {FishingSpot.FullWater} fishing power is reduced");
            FishingSpot.PondCount(grid, spot.Aim, out bool aimOpen);
            if (spot.Water < FishingSpot.MinWater && !aimOpen)
                throw new CommandError(ErrorCodes.BadParams, $"pool too small at every throw from a reachable stand: {waterNote} ({pool.Describe()}); pick a wider, deeper stretch of water");
            var task = new FishTask(pl, pl.inventory[rodSlot], spot.Stand, spot.Aim, spot.Water, maxCatches, maxSeconds);
            TaskHost.Start(task);
            return new { Started = true, Task = task.Name, Rod = pl.inventory[rodSlot].Name, Bait = pl.inventory[baitSlot].Name,
                Pool = pool.Describe(), Stand = spot.Stand, Aim = spot.Aim, AimWater = spot.Water, Note = waterNote,
                FishingPower = pl.GetFishingConditions().FinalFishingLevel };
        }, isAction: true);

        CommandRouter.Register("chop_tree", p =>
        {
            bool hasX = Params.Has(p, "x"), hasY = Params.Has(p, "y");
            if (hasX != hasY) throw new CommandError(ErrorCodes.BadParams, "give both x and y, or neither (nearest tree)");
            TilePoint? at = hasX ? new TilePoint(Params.Int(p, "x"), Params.Int(p, "y")) : null;
            var target = ChopTreeTask.ResolveBase(Main.LocalPlayer, at);
            var task = new ChopTreeTask(target) { Replant = Params.Bool(p, "replant", true) };
            TaskHost.Start(task);
            var trunk = target.Base;
            return new
            {
                Started = true, Task = task.Name, Tree = new { trunk.X, trunk.Y },
                Skipped = target.Choice is { Skipped: > 0 } c ? c.Skipped : (int?)null,
                SkippedReasons = target.Choice is { Skipped: > 0 } c2 ? c2.SkipText() : null,
                Fallbacks = target.Alternatives.Count > 0 ? target.Alternatives.Select(t => new { t.X, t.Y }) : null,
            };
        }, isAction: true);

        CommandRouter.Register("pick_up_items", p =>
        {
            // items: chosen drops, by name (any part, ignoring case) or by entity id from get_state nearbyDrops /
            // get_entities (1000 + item index). With items, max_detour_s or trash the task is "targeted": a full
            // inventory fails it with the cheapest stacks to free, and only the named trash stacks are ever trashed.
            var names = new List<string>();
            var ids = new HashSet<int>();
            if (Params.Has(p, "items"))
            {
                var v = p.GetProperty("items");
                if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() == 0)
                    throw new CommandError(ErrorCodes.BadParams, "items must be a non-empty array of item names or entity ids");
                foreach (var e in v.EnumerateArray())
                {
                    if (e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out int id))
                    {
                        if (id < EntityReader.ItemIdOffset || id >= EntityReader.ItemIdOffset + Main.maxItems)
                            throw new CommandError(ErrorCodes.BadParams, $"items: {id} is not a dropped item's entity id (1000-{EntityReader.ItemIdOffset + Main.maxItems - 1})");
                        ids.Add(id - EntityReader.ItemIdOffset);
                    }
                    else if (e.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(e.GetString())) names.Add(e.GetString()!.Trim());
                    else throw new CommandError(ErrorCodes.BadParams, $"items: {e} is not an item name or entity id");
                }
            }
            var trash = new List<string>();
            if (Params.Has(p, "trash"))
            {
                var v = p.GetProperty("trash");
                if (v.ValueKind != JsonValueKind.Array)
                    throw new CommandError(ErrorCodes.BadParams, "trash must be an array of item names");
                foreach (var e in v.EnumerateArray())
                {
                    if (e.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(e.GetString()))
                        throw new CommandError(ErrorCodes.BadParams, $"trash: {e} is not an item name");
                    trash.Add(e.GetString()!.Trim());
                }
            }
            double? maxDetour = null;
            if (Params.Has(p, "max_detour_s"))
            {
                double d = Params.Float(p, "max_detour_s");
                if (!double.IsFinite(d) || d <= 0 || d > 120) throw new CommandError(ErrorCodes.BadParams, "max_detour_s must be > 0 and <= 120");
                maxDetour = d;
            }
            bool targeted = names.Count > 0 || ids.Count > 0 || maxDetour != null || trash.Count > 0;
            // Drops chosen in items (by name or id) are fetched even when the AI threw them away on purpose (drop_item):
            // seen in play, pick_up_items {items: ["Guide Voodoo Doll"]} ignored the doll the player had dropped.
            bool chosen = names.Count > 0 || ids.Count > 0;
            int radius = Params.Int(p, "radius", targeted ? 20 : 10);
            if (radius < 1 || radius > MaxPickupRadius)
                throw new CommandError(ErrorCodes.BadParams, $"radius must be 1..{MaxPickupRadius}");
            // name: only items whose name matches (any part, like find's name filter), e.g. "Fallen Star" on a star night.
            string? only = Params.Has(p, "name") ? Params.String(p, "name") : null;
            if (only != null && string.IsNullOrWhiteSpace(only)) throw new CommandError(ErrorCodes.BadParams, "name must not be empty");
            if (only != null) names.Add(only);
            var idTypes = ids.Where(i => Main.item[i].active).ToDictionary(i => i, i => Main.item[i].type);
            if (ids.Count > 0 && idTypes.Count == 0 && names.Count == 0)
                throw new CommandError(ErrorCodes.BadParams, "none of the item ids is lying there any more (picked up, merged or despawned): get_state nearbyDrops again");
            Func<int, bool>? filter = names.Count == 0 && ids.Count == 0 ? null
                : i => (idTypes.TryGetValue(i, out int t) && Main.item[i].type == t)
                       || names.Any(n => Core.Observe.NameMatch.Matches(n, Main.item[i].Name));
            // An Encumbering Stone in the inventory: vanilla picks up nothing but hearts and stars; say so instead of
            // walking around and returning pickedUp [] (seen in the real game).
            if (LlmPlayer.Inventory.PickupBlock.Active(Main.LocalPlayer))
                throw new CommandError(ErrorCodes.PickupsBlocked, LlmPlayer.Inventory.PickupBlock.Why);
            var task = new PickUpTask(radius, filter: filter)
            {
                Targeted = targeted, MaxDetourSeconds = maxDetour, Trash = trash, IncludeThrown = chosen,
            };
            TaskHost.Start(task);
            return new { Started = true, Task = task.Name, Name = only, Items = names.Count > 0 || ids.Count > 0 ? names.Concat(idTypes.Keys.Select(i => (EntityReader.ItemIdOffset + i).ToString())).ToList() : null,
                MaxDetourS = maxDetour, Trash = trash.Count > 0 ? trash : null, Radius = radius };
        }, isAction: true);
    }
}
