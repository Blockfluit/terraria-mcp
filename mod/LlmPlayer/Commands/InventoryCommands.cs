using System.Text.Json;
using LlmPlayer.Bridge;
using LlmPlayer.Core.Bridge;
using LlmPlayer.Core.Grid;
using LlmPlayer.Core.Observe;
using LlmPlayer.Observe;
using LlmPlayer.Safety;
using LlmPlayer.Tasks;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.UI;

namespace LlmPlayer.Commands;

/// <summary>select_hotbar, equip, unequip (instant actions); use_item, place (tasks).</summary>
[CommandGroup]
public static class InventoryCommands
{
    /// <summary>Empty / filled buckets (vanilla bucket items, incl. the bottomless ones and the sponges that soak liquid).</summary>
    /// <summary>A liquid item (buckets, sponges): one list, <see cref="LlmPlayer.Tasks.Buckets.Kind"/>.</summary>
    private static bool IsBucket(int type) => LlmPlayer.Tasks.Buckets.Kind(type) != LlmPlayer.Core.Inventory.BucketKind.None;

    public static void Register()
    {
        CommandRouter.Register("select_hotbar", p =>
        {
            int slot = Params.Int(p, "slot");
            if (slot is < 0 or > 9) throw new CommandError(ErrorCodes.BadParams, $"slot must be 0..9, got {slot}");
            var pl = Main.LocalPlayer;
            if (pl.itemAnimation > 0 || pl.itemTime > 0 || pl.channel)
                throw new CommandError(ErrorCodes.BadParams, "can't switch items in the middle of a use; try again in a moment");
            pl.selectedItem = slot;
            var held = pl.inventory[slot];
            return new { Selected = slot, Item = held.IsAir ? null : held.Name };
        }, isAction: true);

        CommandRouter.Register("equip", p => Params.Has(p, "slot")
            ? EquipToSlot(Main.LocalPlayer, Params.String(p, "item"), Params.Int(p, "slot"))
            : Equip(Main.LocalPlayer, Params.String(p, "item")), isAction: true);

        // Throw items out of the inventory, like the vanilla "throw" key (the stack lands at the player's feet as a
        // normal dropped item). Frees slots when the inventory is full (seen in game: a crafted bow fell on the floor).
        // Swap two inventory slots (0-49 inventory incl. hotbar 0-9, 50-53 coins, 54-57 ammo), like dragging an item
        // onto another slot. Ammo is used from the ammo slots left to right, so this picks which arrows fire first.
        CommandRouter.Register("swap_slots", p =>
        {
            var pl = Main.LocalPlayer;
            int a = Params.Int(p, "a"), b = Params.Int(p, "b");
            if (a < 0 || a > 57 || b < 0 || b > 57 || a == b) throw new CommandError(ErrorCodes.BadParams, "a and b must be different slots 0..57");
            if (pl.itemAnimation > 0 && (a == pl.selectedItem || b == pl.selectedItem))
                throw new CommandError(ErrorCodes.BadParams, "the held item is in use right now");
            bool coinOk(int s, Item it) => s is < 50 or > 53 || it.IsAir || it.IsACoin;
            bool ammoOk(int s, Item it) => s < 54 || it.IsAir || it.ammo > 0;
            var ia = pl.inventory[a]; var ib = pl.inventory[b];
            if (!coinOk(b, ia) || !coinOk(a, ib)) throw new CommandError(ErrorCodes.BadParams, "coin slots (50-53) only take coins");
            if (!ammoOk(b, ia) || !ammoOk(a, ib)) throw new CommandError(ErrorCodes.BadParams, "ammo slots (54-57) only take ammo");
            (pl.inventory[a], pl.inventory[b]) = (ib, ia);
            return new { Swapped = new[] { new { Slot = a, Item = pl.inventory[a].IsAir ? null : pl.inventory[a].Name },
                                           new { Slot = b, Item = pl.inventory[b].IsAir ? null : pl.inventory[b].Name } } };
        }, isAction: true);

        CommandRouter.Register("drop_item", p =>
        {
            var pl = Main.LocalPlayer;
            int slot = ItemLookup.FindSlot(pl, Params.ItemOrSlot(p, "item"));
            var it = pl.inventory[slot];
            if (it.favorited) throw new CommandError(ErrorCodes.BadParams, $"{it.Name} is favorited; refusing to drop it");
            if (pl.itemAnimation > 0 && slot == pl.selectedItem)
                throw new CommandError(ErrorCodes.BadParams, $"{it.Name} is being used right now");
            int count = Params.Has(p, "count") ? Math.Clamp(Params.Int(p, "count"), 1, it.stack) : it.stack;
            string name = it.Name;
            // trash: vanilla's trash slot (the item goes there and is gone once something else is trashed). Thrown items
            // get picked straight back up when walking over them (seen in game), trash doesn't.
            if (Params.Has(p, "trash") && Params.Bool(p, "trash"))
            {
                var trashed = it.Clone();
                trashed.stack = count;
                pl.trashItem = trashed;
                it.stack -= count;
                if (it.stack <= 0) it.TurnToAir();
                return new { Trashed = name, Count = count, Slot = slot };
            }
            // Voodoo dolls (vanilla rules, VoodooDollGuard): a Guide Voodoo Doll thrown while the Guide is dead, outside the
            // Underworld or with the Wall already alive burns for nothing (a real doll was lost after a Goblin Army killed
            // the Guide). The Guide being alive is what the housing menu shows a player.
            bool force = Params.Has(p, "force") && Params.Bool(p, "force");
            string doll = it.type == ItemID.GuideVoodooDoll ? LlmPlayer.Core.Inventory.VoodooDollGuard.GuideDoll
                : it.type == ItemID.ClothierVoodooDoll ? LlmPlayer.Core.Inventory.VoodooDollGuard.ClothierDoll : name;
            if (!force && LlmPlayer.Core.Inventory.VoodooDollGuard.Refusal(doll, NPC.AnyNPCs(NPCID.Guide), NPC.AnyNPCs(NPCID.Clothier),
                    pl.ZoneUnderworldHeight, Main.wofNPCIndex >= 0 && Main.npc[Main.wofNPCIndex].active) is { } refusal)
                throw new CommandError(ErrorCodes.BadParams, $"refusing to throw the {name}: {refusal}");
            // direction: turn that way first (the player faces where it throws), e.g. toward lava to summon the Wall of
            // Flesh with a Guide Voodoo Doll from the edge of a bridge. Like vanilla's throw: 4 px/tick forward plus the
            // player's own motion, 2 px/tick up, so it lands a few tiles ahead.
            if (Params.Has(p, "direction"))
            {
                string d = Params.String(p, "direction").Trim().ToLowerInvariant();
                if (d is not ("left" or "right")) throw new CommandError(ErrorCodes.BadParams, "direction must be left or right");
                pl.ChangeDir(d == "left" ? -1 : 1);
            }
            var dropped = it.Clone();
            dropped.stack = count;
            int idx = Item.NewItem(pl.GetSource_DropAsItem(), pl.getRect(), dropped);
            if (idx >= 0 && idx < Main.maxItems)
            {
                Main.item[idx].noGrabDelay = 100; // like a thrown item: not picked straight back up
                Main.item[idx].velocity.X = pl.direction * 4f + pl.velocity.X;
                Main.item[idx].velocity.Y = -2f;
                LlmPlayer.Tasks.PickUpTask.Ignore(idx); // pick_up_items leaves things the AI threw away
            }
            it.stack -= count;
            if (it.stack <= 0) it.TurnToAir();
            return new
            {
                Dropped = name, Count = count, Slot = slot, Direction = pl.direction > 0 ? "right" : "left",
                Warning = dropped.type == ItemID.EncumberingStone ? LlmPlayer.Inventory.PickupBlock.DropWarning
                    : LlmPlayer.Core.Inventory.VoodooDollGuard.Warning(doll),
            };
        }, isAction: true);

        CommandRouter.Register("unequip", p =>
        {
            bool hasItem = Params.Has(p, "item"), hasSlot = Params.Has(p, "slot");
            if (hasItem == hasSlot) throw new CommandError(ErrorCodes.BadParams, "give exactly one of item or slot");
            return Unequip(Main.LocalPlayer, hasItem ? Params.String(p, "item") : null, hasSlot ? Params.Int(p, "slot") : -1);
        }, isAction: true);

        CommandRouter.Register("use_item", p =>
        {
            var pl = Main.LocalPlayer;
            // Crates, Treasure Bags, Lock Boxes, presents…: vanilla opens them with a right click in the inventory, not "use".
            if (!Params.Has(p, "x") && !Params.Has(p, "y") && ResolveItemOrSlot(pl, p) is var cs && ItemLoader.CanRightClick(pl.inventory[cs]))
            {
                var open = new OpenContainerTask(pl, cs, LlmPlayer.Core.Inventory.ContainerOpen.Opens(Params.Has(p, "count") ? Params.Int(p, "count") : null, pl.inventory[cs].stack));
                TaskHost.Start(open);
                return new { Started = true, Task = open.Name, Item = pl.inventory[cs].Name, Queued = (int?)null, SightFirst = false, Note = (string?)"opened with a right click in the inventory, like vanilla: result lists the inventory change" };
            }
            // A target seen before but not in view now: walk up to it first, then check (reach, protection, …) and use
            // the item as usual. Never-seen tiles are still refused (not_visible).
            if (Params.Has(p, "x") && Params.Has(p, "y") && Target(p) is var far && LlmPlayer.Observe.SeenTiles.Remembered(far.X, far.Y))
            {
                string name = pl.inventory[ResolveItemOrSlot(pl, p)].Name;
                var args = p.Clone();
                var walk = new LlmPlayer.Tasks.SightFirstTask("use_item", far, () =>
                {
                    var (s2, a2, _) = PrepareUse(Main.LocalPlayer, args);
                    return new UseItemTask(Main.LocalPlayer, s2, a2);
                }, near: true);
                TaskHost.Start(walk);
                return new { Started = true, Task = walk.Name, Item = name, Queued = (int?)null, SightFirst = true, Note = (string?)$"{far} was seen before but is not in view: walking up to it first, then using {name}" };
            }
            var (slot, aim, item) = PrepareUse(pl, p);
            // A use_item already running (e.g. buff potions drunk one after another): queue behind it instead of
            // cancelling it before its use happened.
            if (TaskHost.Runner.CurrentTask is UseItemTask running && running.TryEnqueue(pl, slot, aim))
                return new { Started = true, Task = running.Name, Item = item.Name, Queued = (int?)running.Queued, SightFirst = false, Note = (string?)null };
            var task = new UseItemTask(pl, slot, aim);
            TaskHost.Start(task);
            return new { Started = true, Task = task.Name, Item = item.Name, Queued = (int?)null, SightFirst = false, Note = (string?)null };
        }, isAction: true);

        CommandRouter.Register("place", p =>
        {
            var pl = Main.LocalPlayer;
            int slot = ItemLookup.FindSlot(pl, Params.ItemOrSlot(p, "item"));
            var item = pl.inventory[slot];
            if (item.createTile < 0 && item.createWall <= 0)
                throw new CommandError(ErrorCodes.BadParams, $"{item.Name} can't be placed");
            var t = Target(p);
            if (!Visibility.IsTileVisible(t.X, t.Y))
                throw new CommandError(ErrorCodes.NotVisible, $"{t} is not visible");
            // Only what stands ON the target matters: placing into empty space near town (spawn area, NPC houses)
            // breaks nothing, as in vanilla. Natural decoration (piles, rocks) isn't protected: it is "not empty" below.
            if (IsProtectedObject(t.X, t.Y))
            {
                var held = Main.tile[t.X, t.Y];
                var (ox, oy) = LlmPlayer.Observe.TileClass.ObjectOrigin(t.X, t.Y, held);
                var spots = LlmPlayer.Tasks.FurniturePlace.Of(item) != null ? LlmPlayer.Tasks.FurniturePlace.Spots(pl, item, t, 3) : new List<TilePoint>();
                throw new CommandError(ErrorCodes.ProtectedTile,
                    $"{t} is part of the {LlmPlayer.Observe.TileClass.Name(held.TileType)} at ({ox},{oy}) ({Protection.Kind(held.TileType)}, protected: " +
                    "place never replaces it) — pick an empty tile" + (spots.Count > 0 ? $"; a {item.Name} fits at {string.Join(", ", spots)}" : ""));
            }
            var tile = Main.tile[t.X, t.Y];
            int soil = LlmPlayer.Core.Observe.GrassSeeds.SoilFor(item.createTile);
            // Furniture (Work Bench, table, bed, ...): vanilla's own placement check, explained (which tile is in the
            // way, which floor is missing, the y to use) with the nearest spots where it fits.
            if (soil < 0 && LlmPlayer.Tasks.FurniturePlace.Refusal(pl, item, t) is { } furnitureNo)
                throw new CommandError(ErrorCodes.BadParams, furnitureNo);
            if (soil >= 0)
            {
                // Grass seeds go ON the soil block (Jungle Grass Seeds on Mud): it turns into grass.
                if (!tile.HasTile || tile.TileType != soil)
                    throw new CommandError(ErrorCodes.BadParams, $"{item.Name} must be aimed at a {LlmPlayer.Observe.TileClass.Name(soil)} tile; {t} holds " +
                        (tile.HasTile ? LlmPlayer.Observe.TileClass.Name(tile.TileType) : "nothing"));
            }
            else if (item.createTile >= 0)
            {
                if (tile.HasTile && !Main.tileCut[tile.TileType])
                    throw new CommandError(ErrorCodes.BadParams, $"{t} is not empty: it holds {LlmPlayer.Observe.TileClass.Name(tile.TileType)} (mine it first or pick another tile)");
            }
            else if (tile.WallType != WallID.None)
            {
                throw new CommandError(ErrorCodes.BadParams, $"{t} already has a wall");
            }
            var task = new PlaceTask(pl, slot, t);
            TaskHost.Start(task);
            return new { Started = true, Task = task.Name, Item = item.Name };
        }, isAction: true);

        // Grass seeds on every exposed, visible soil tile of an area (Jungle Grass Seeds on Mud makes a dug room count as
        // jungle again): spots thinned to `spacing`, nearest first, each walked to and planted like place.
        CommandRouter.Register("plant", p =>
        {
            var pl = Main.LocalPlayer;
            int slot = ItemLookup.FindSlot(pl, Params.ItemOrSlot(p, "item"));
            var item = pl.inventory[slot];
            int soil = LlmPlayer.Core.Observe.GrassSeeds.SoilFor(item.createTile);
            bool herb = item.createTile == TileID.ImmatureHerbs;
            if (item.createTile == TileID.Saplings)
                throw new CommandError(ErrorCodes.BadParams, $"{item.Name} goes on the empty tile ABOVE its grass: place {{item, x, y}} one per tile (chop_tree replants Acorns by itself)");
            if (soil < 0 && !herb) throw new CommandError(ErrorCodes.BadParams, $"{item.Name} is not a grass seed (plant takes Jungle Grass Seeds, Grass Seeds, Mushroom Grass Seeds, ...)");
            int x1 = Params.Int(p, "x1"), y1 = Params.Int(p, "y1"), x2 = Params.Int(p, "x2"), y2 = Params.Int(p, "y2");
            if (Math.Abs(x2 - x1) + 1 > 200 || Math.Abs(y2 - y1) + 1 > 100) throw new CommandError(ErrorCodes.BadParams, "area is at most 200 wide x 100 tall");
            int spacing = Params.Int(p, "spacing", 1), max = Params.Int(p, "max", 200);
            if (spacing is < 1 or > 50) throw new CommandError(ErrorCodes.BadParams, "spacing must be 1..50");
            if (max is < 1 or > 500) throw new CommandError(ErrorCodes.BadParams, "max must be 1..500");
            var screen = Visibility.Screen;
            int TypeAt(int x, int y)
            {
                if (!WorldGen.InWorld(x, y, 2) || !Visibility.IsTileVisible(x, y, screen, pl) || Protection.IsProtected(x, y)) return -1;
                var t = Main.tile[x, y];
                return t.HasTile ? t.TileType : -1;
            }
            bool Open(int x, int y)
            {
                if (!WorldGen.InWorld(x, y)) return false;
                var t = Main.tile[x, y];
                return !t.HasTile || !Main.tileSolid[t.TileType] || Main.tileSolidTop[t.TileType] || t.IsActuated;
            }
            var (sx, sy) = StateReader.StandingTile(pl);
            var me = new TilePoint(sx, sy);
            var grid = new GameTileGrid(pl);
            var reach = new LlmPlayer.Core.Gather.ReachSpec(Player.tileRangeX, Player.tileRangeY, item.tileBoost);
            // Herb seeds: the empty cell above each visible Planter Box / Clay Pot (placing into it breaks nothing,
            // so the spawn area doesn't matter; as for place).
            bool Pot(int x, int y) => WorldGen.InWorld(x, y, 2) && Visibility.IsTileVisible(x, y, screen, pl)
                && Main.tile[x, y] is { HasTile: true } t && t.TileType is TileID.PlanterBox or TileID.ClayPot;
            var exposed = herb
                ? LlmPlayer.Core.Observe.GrassSeeds.HerbSpots(x1, y1, x2, y2, Pot, (x, y) => !Main.tile[x, y].HasTile)
                : LlmPlayer.Core.Observe.GrassSeeds.Exposed(x1, y1, x2, y2, soil, TypeAt, Open);
            // Only spots some visible floor reaches (a 24-tall room's ceiling doesn't), nearest first, then thinned.
            var reachable = exposed
                .Select(s => (Spot: s, Stand: LlmPlayer.Core.Observe.GrassSeeds.StandFor(grid, s, reach, me)))
                .Where(s => s.Stand != null)
                .OrderBy(s => (long)(s.Spot.X - sx) * (s.Spot.X - sx) + (long)(s.Spot.Y - sy) * (s.Spot.Y - sy))
                .ToList();
            var kept = LlmPlayer.Core.Observe.GrassSeeds.Thin(reachable.Select(s => s.Spot), spacing, Math.Min(max, CountOf(pl, item.type)));
            string soilName = herb ? "Planter Box / Clay Pot" : LlmPlayer.Observe.TileClass.Name(soil);
            if (kept.Count == 0 && herb)
                throw new CommandError(ErrorCodes.BadParams, exposed.Count == 0
                    ? $"no visible Planter Box or Clay Pot with an empty tile above it in ({x1},{y1})..({x2},{y2}) (give the planter row or the row above it)"
                    : $"{exposed.Count} free planter spots in the area, but none within reach of a floor you could stand on");
            if (kept.Count == 0)
                throw new CommandError(ErrorCodes.BadParams, exposed.Count == 0
                    ? $"no visible {soilName} touching air in ({x1},{y1})..({x2},{y2}) (seeds need an exposed {soilName} face)"
                    : $"{exposed.Count} exposed {soilName} tiles in the area, but none within reach of a floor you could stand on (a high ceiling: build a platform row under it first)");
            var standOf = reachable.ToDictionary(s => s.Spot, s => s.Stand!.Value);
            var order = LlmPlayer.Core.Observe.GrassSeeds.Order(kept, sx, sy).Select(s => (s, standOf[s])).ToList();
            var task = new PlantTask(pl, slot, order);
            TaskHost.Start(task);
            return new { Started = true, Task = task.Name, Item = item.Name, Spots = order.Count, Exposed = exposed.Count,
                Unreachable = exposed.Count - reachable.Count, First = order[0].s };
        }, isAction: true);
    }

    /// <summary>
    /// Equip armor or an accessory through vanilla's own right-click equip (<c>ItemSlot.SwapEquip</c>, inventory
    /// context), so the game's rules apply unchanged:
    /// <list type="bullet">
    /// <item>Armor goes to its slot (head/body/legs by headSlot/bodySlot/legSlot; vanity armor to the vanity slot),
    /// swapping out what was there.</item>
    /// <item>An accessory goes to the first empty accessory slot the player has unlocked and can use
    /// (<c>Player.IsItemSlotUnlockedAndUsable</c>: the 6th/7th slots need expert/master or the Demon Heart), then
    /// empty modded accessory slots. If none is empty it replaces an identical accessory or a conflicting one
    /// (e.g. other wings); failing that, it swaps with the first accessory slot.</item>
    /// <item>A swapped-out item lands in the inventory slot the new item came from, so nothing is ever destroyed.
    /// Equip-locked items and mod CanEquipAccessory vetoes are respected (equip fails with bad_params).</item>
    /// </list>
    /// </summary>
    private static object Equip(Player pl, string query)
    {
        int slot = ItemLookup.FindSlot(pl, query);
        var item = pl.inventory[slot];
        // A grappling hook goes to the hook equip slot (vanilla's swap does it: miscEquips[4]); the grapple key throws it.
        if (item.shoot > 0 && item.shoot < Main.projHook.Length && Main.projHook[item.shoot])
        {
            string hookName = item.Name;
            var old = pl.miscEquips[4];
            ItemSlot.SwapEquip(pl.inventory, ItemSlot.Context.InventoryItem, slot);
            if (ReferenceEquals(pl.miscEquips[4], old))
                throw new CommandError(ErrorCodes.BadParams, $"{hookName} couldn't be equipped as a hook");
            return new { Equipped = hookName, ArmorSlot = (int?)null, SlotKind = "hook", SwappedOut = pl.inventory[slot].IsAir ? null : pl.inventory[slot].Name };
        }
        if (item.headSlot < 0 && item.bodySlot < 0 && item.legSlot < 0 && !item.accessory)
            throw new CommandError(ErrorCodes.BadParams, $"{item.Name} is not armor, an accessory or a grappling hook");
        if (slot == pl.selectedItem && (pl.itemAnimation > 0 || pl.channel))
            throw new CommandError(ErrorCodes.BadParams, $"{item.Name} is being used right now; try again in a moment");

        string name = item.Name;
        var before = pl.armor.Select(Snapshot).ToArray();
        ItemSlot.SwapEquip(pl.inventory, ItemSlot.Context.InventoryItem, slot);

        int equippedAt = -1;
        for (int i = 0; i < pl.armor.Length; i++)
            if (Snapshot(pl.armor[i]) != before[i])
            {
                equippedAt = i;
                break;
            }
        var back = pl.inventory[slot];
        bool moved = !ReferenceEquals(back, item); // a refused swap puts the very same Item back
        if (equippedAt < 0 && !moved)
            throw new CommandError(ErrorCodes.BadParams, $"{name} couldn't be equipped (equip-locked, or a mod/game rule refused it)");

        return new
        {
            Equipped = name,
            ArmorSlot = equippedAt >= 0 ? equippedAt : (int?)null,
            SlotKind = SlotKind(equippedAt),
            SwappedOut = back.IsAir ? null : back.Name,
        };
    }

    /// <summary>First accessory slot (<c>p.armor</c> index) and one past the last functional one (3..9, as get_inventory
    /// numbers them).</summary>
    public const int FirstAccessorySlot = 3, EndAccessorySlot = 10;

    /// <summary>
    /// Put an accessory into a specific accessory slot (<c>p.armor</c> index 3-9, as get_inventory lists them), replacing
    /// what is there; the replaced item goes to the inventory slot the new one came from. Mirrors vanilla dropping an
    /// item from the cursor onto an accessory slot (ItemSlot.LeftClick, context EquipAccessory):
    /// <list type="bullet">
    /// <item>The slot must be unlocked and usable (<c>Player.IsItemSlotUnlockedAndUsable</c>: the 8th needs expert mode +
    /// Demon Heart, the 9th master mode).</item>
    /// <item><c>ItemSlot.AccCheck</c> (PickItemMovementAction): no duplicate of the same accessory elsewhere, no second pair
    /// of wings unless replacing wings; plus the mod rules <c>ItemLoader.CanAccessoryBeEquippedWith</c> against the
    /// other equipped accessories and <c>ItemLoader.CanEquipAccessory</c> for the slot.</item>
    /// <item>Then the swap, the equip sound and a recipe refresh, as vanilla. Modded extra accessory slots aren't
    /// addressable here (use equip without slot).</item>
    /// </list>
    /// </summary>
    private static object EquipToSlot(Player pl, string query, int armorSlot)
    {
        if (armorSlot < FirstAccessorySlot || armorSlot >= EndAccessorySlot)
            throw new CommandError(ErrorCodes.BadParams, $"slot must be an accessory slot {FirstAccessorySlot}..{EndAccessorySlot - 1} (as get_inventory numbers them); armor goes to its own slot (equip without slot)");
        int invSlot = ItemLookup.FindSlot(pl, query);
        var item = pl.inventory[invSlot];
        if (!item.accessory)
            throw new CommandError(ErrorCodes.BadParams, $"{item.Name} is not an accessory (slot is only for accessories)");
        if (invSlot == pl.selectedItem && (pl.itemAnimation > 0 || pl.channel))
            throw new CommandError(ErrorCodes.BadParams, $"{item.Name} is being used right now; try again in a moment");
        if (!pl.IsItemSlotUnlockedAndUsable(armorSlot))
            throw new CommandError(ErrorCodes.BadParams, $"accessory slot {armorSlot} is locked (slot 8 needs expert mode and the Demon Heart, slot 9 master mode)");
        if (ItemSlot.AccCheck(pl.armor, item, armorSlot))
            throw new CommandError(ErrorCodes.BadParams, $"{item.Name} can't go there: the same accessory is already equipped, or it would be a second pair of wings");
        for (int i = FirstAccessorySlot; i < EndAccessorySlot; i++)
            if (i != armorSlot && !pl.armor[i].IsAir && !ItemLoader.CanAccessoryBeEquippedWith(pl, pl.armor[i], item))
                throw new CommandError(ErrorCodes.BadParams, $"{item.Name} can't be worn together with {pl.armor[i].Name} (mod rule)");
        if (!ItemLoader.CanEquipAccessory(pl, item, armorSlot, false))
            throw new CommandError(ErrorCodes.BadParams, $"{item.Name} can't be equipped in slot {armorSlot} (a mod rule refused it)");

        var old = pl.armor[armorSlot];
        pl.armor[armorSlot] = item;
        pl.inventory[invSlot] = old.IsAir ? new Item() : old;
        Terraria.GameContent.Achievements.AchievementsHelper.HandleOnEquip(pl, item, ItemSlot.Context.EquipAccessory);
        SoundEngine.PlaySound(SoundID.Grab);
        Recipe.FindRecipes();
        return new
        {
            Equipped = item.Name,
            ArmorSlot = armorSlot,
            SlotKind = SlotKind(armorSlot),
            SwappedOut = old.IsAir ? null : old.Name,
            SwappedOutTo = old.IsAir ? (int?)null : invSlot,
        };
    }

    /// <summary>
    /// Take off an equipped item (<c>p.armor</c> 0-19: armor 0-2, accessories 3-9, vanity 10-19), by name or slot, into
    /// the first empty main inventory slot (10-49, then the hotbar), like picking it up from its slot and dropping it
    /// into an empty inventory slot. Fails with bad_params when the inventory has no empty slot (nothing is dropped).
    /// </summary>
    private static object Unequip(Player pl, string? query, int armorSlot)
    {
        if (query != null)
        {
            var names = new ItemName?[pl.armor.Length];
            for (int i = 0; i < pl.armor.Length; i++)
                if (!pl.armor[i].IsAir) names[i] = new ItemName(pl.armor[i].Name, ItemLookup.InternalName(pl.armor[i].type));
            armorSlot = ItemMatcher.Find(names, query);
            if (armorSlot < 0) throw new CommandError(ErrorCodes.MissingItem, $"no '{query.Trim()}' equipped");
        }
        else if (armorSlot < 0 || armorSlot >= pl.armor.Length)
        {
            throw new CommandError(ErrorCodes.BadParams, $"slot must be 0..{pl.armor.Length - 1} (0-2 armor, 3-9 accessories, 10-19 vanity)");
        }
        var item = pl.armor[armorSlot];
        if (item.IsAir) throw new CommandError(ErrorCodes.MissingItem, $"equipment slot {armorSlot} is empty");

        int free = -1;
        for (int i = 10; i < 50 && free < 0; i++)
            if (pl.inventory[i].IsAir) free = i;
        for (int i = 0; i < 10 && free < 0; i++)
            if (pl.inventory[i].IsAir) free = i;
        if (free < 0) throw new CommandError(ErrorCodes.BadParams, $"inventory is full: no empty slot for {item.Name}");

        pl.inventory[free] = item;
        pl.armor[armorSlot] = new Item();
        SoundEngine.PlaySound(SoundID.Grab);
        Recipe.FindRecipes();
        return new { Unequipped = item.Name, FromSlot = armorSlot, SlotKind = SlotKind(armorSlot), InventorySlot = free };
    }

    private static (int Type, int Stack, int Prefix) Snapshot(Item it) => (it.type, it.stack, it.prefix);

    private static string SlotKind(int armorIndex) => armorIndex switch
    {
        0 => "head",
        1 => "body",
        2 => "legs",
        >= 3 and < 10 => "accessory",
        10 or 11 or 12 => "vanity armor",
        >= 13 and < 20 => "vanity accessory",
        < 0 => "modded accessory slot",
        _ => "equipment",
    };

    private static int ResolveItemOrSlot(Player pl, JsonElement p)
    {
        bool hasItem = Params.Has(p, "item"), hasSlot = Params.Has(p, "slot");
        if (hasItem == hasSlot) throw new CommandError(ErrorCodes.BadParams, "give exactly one of item or slot");
        if (hasItem) return ItemLookup.FindSlot(pl, Params.ItemOrSlot(p, "item"));
        return ItemLookup.FindSlot(pl, Params.Int(p, "slot").ToString());
    }

    /// <summary>use_item's checks (item, target visibility, protection, reach, lava, explosives, teleports, potion
    /// sickness) for the player as it is now; throws the refusal. Returns the slot, the aim and the item.</summary>
    private static (int Slot, TilePoint? Aim, Item Item) PrepareUse(Player pl, JsonElement p)
    {
        int slot = ResolveItemOrSlot(pl, p);
        var item = pl.inventory[slot];
        TilePoint? aim = null;
        if (Params.Has(p, "x") || Params.Has(p, "y"))
        {
            var t = Target(p);
            if (!Visibility.IsTileVisible(t.X, t.Y))
                throw new CommandError(ErrorCodes.NotVisible, $"{t} is not visible");
            // Breaking tools respect full protection (incl. spawn area / houses); placing only
            // needs the target itself not to be a protected object — placing into empty space is harmless.
            bool breaks = item.pick > 0 || item.axe > 0 || item.hammer > 0;
            bool places = item.createTile >= 0 || item.createWall > 0;
            if (breaks && Protection.IsProtected(t.X, t.Y))
                throw new CommandError(ErrorCodes.ProtectedTile, $"{t} {Protection.Explain(t.X, t.Y) ?? "is protected"}: {item.Name} would break it");
            if (places && IsProtectedObject(t.X, t.Y))
                throw new CommandError(ErrorCodes.ProtectedTile, $"{t} {Protection.Explain(t.X, t.Y) ?? "holds a protected object"}: pick an empty tile");
            // Vanilla ignores a tool swung at a tile beyond its reach (IsTargetTileInItemRange; blockRange counted to be
            // lenient): say so instead of animating a swing that does nothing. Seen in game: six "used Copper Axe" at
            // a cactus 3 rows below the feet, none of which hit.
            if (breaks && !LlmPlayer.Tasks.ToolReach.InReach(pl, slot, t.X, t.Y, pl.blockRange))
                throw new CommandError(ErrorCodes.OutOfReach,
                    $"{t} is out of the {item.Name}'s reach from here (about {Player.tileRangeX + item.tileBoost - 1} tiles beside the body, " +
                    $"{Player.tileRangeY + item.tileBoost - 1} rows below the feet, {Player.tileRangeY + item.tileBoost + 1} rows above them; " +
                    $"tileBoost {item.tileBoost}): move closer first (mine / chop_tree walk into reach themselves)");
            // Buckets work on the cursor tile within the same reach as a tool (vanilla ItemCheck_UseBuckets).
            bool bucket = IsBucket(item.type);
            if (bucket && !LlmPlayer.Tasks.ToolReach.InReach(pl, slot, t.X, t.Y, pl.blockRange))
                throw new CommandError(ErrorCodes.OutOfReach,
                    $"{t} is out of the {item.Name}'s reach from here (about {Player.tileRangeX + item.tileBoost - 1} tiles beside the body): move closer first");
            // Pouring lava: never where it could run into the player's own stand (LavaRisk, as mining does).
            if (item.type is ItemID.LavaBucket or ItemID.BottomlessLavaBucket && !pl.lavaImmune)
            {
                var grid = new GameTileGrid(pl);
                var region = Core.Gather.LavaRisk.FlowRegion(grid, t, releases: true);
                var k = Core.Nav.NavMath.FromPixels(pl.position.X, pl.position.Y, pl.velocity.X, pl.velocity.Y, pl.height);
                if (Core.Gather.LavaRisk.Endangers(region, t, Core.Nav.NavMath.StandingTile(k, grid)))
                    throw new CommandError(ErrorCodes.BadParams,
                        $"pouring lava at {t} could run into where you stand: pour it lower than your feet or with a wall between (or drink an Obsidian Skin Potion)");
            }
            aim = t;
        }
        else if (IsBucket(item.type))
        {
            throw new CommandError(ErrorCodes.BadParams, $"{item.Name} works on a tile: give x and y (scoop: a liquid tile; pour: an empty tile)");
        }
        else if (item.pick > 0 || item.axe > 0 || item.hammer > 0 || item.createTile >= 0 || item.createWall > 0)
        {
            throw new CommandError(ErrorCodes.BadParams, $"{item.Name} works on tiles: give x and y to aim it (or use mine/place)");
        }
        if (LlmPlayer.Tasks.CombatKit.IsExplosive(item.shoot))
            throw new CommandError(ErrorCodes.BadParams, $"{item.Name} is an explosive: use_item never throws explosives (they destroy tiles, furniture and walls in a radius): use blast, which checks the radius and keeps you clear");
        // Teleports away (Recall Potion, mirrors, phones, conches) are refused while Horrified or while a boss that
        // follows you (Queen Bee) is alive, unless force: true (docs/wiki-audit.md item 8).
        var bossesAlive = Main.npc.Where(n => n.active && LlmPlayer.Observe.EntityReader.IsBoss(n))
            .Select(n => NPCID.Search.TryGetName(n.type, out var bn) ? bn : n.TypeName).ToList();
        if (Core.Npc.TeleportGuard.Refusal(ItemLookup.InternalName(item.type), item.Name, pl.HasBuff(BuffID.Horrified),
                bossesAlive, Params.Bool(p, "force", false)) is { } tpNo)
            throw new CommandError(ErrorCodes.BadParams, tpNo);
        if (item.potion && pl.potionDelay > 0)
            throw new CommandError(ErrorCodes.BadParams, $"potion sickness: can't drink {item.Name} for another {(pl.potionDelay + 59) / 60}s");
        // Life Crystals stop at 400 max life (15 of them), Life Fruit at 500 and only from 400 on: vanilla refuses the
        // use silently. Say so, so the LLM stops collecting them (seen: a plan ended on use_item Life Crystal at 400).
        if (item.type == ItemID.LifeCrystal && pl.ConsumedLifeCrystals >= Player.LifeCrystalMax)
            throw new CommandError(ErrorCodes.BadParams, $"max life from Life Crystals reached ({pl.statLifeMax}): a Life Crystal does nothing any more; Life Fruit needed (Underground Jungle in hardmode, up to 500). Stop collecting Life Crystals (sell or stash them)");
        if (item.type == ItemID.LifeFruit && pl.ConsumedLifeCrystals < Player.LifeCrystalMax)
            throw new CommandError(ErrorCodes.BadParams, $"Life Fruit only works at 400 max life (now {pl.statLifeMax}): use Life Crystals first");
        if (item.type == ItemID.LifeFruit && pl.ConsumedLifeFruit >= Player.LifeFruitMax)
            throw new CommandError(ErrorCodes.BadParams, $"max life from Life Fruit reached ({pl.statLifeMax}): a Life Fruit does nothing any more");
        if (item.type == ItemID.ManaCrystal && pl.ConsumedManaCrystals >= Player.ManaCrystalMax)
            throw new CommandError(ErrorCodes.BadParams, $"max mana from Mana Crystals reached ({pl.statManaMax}): a Mana Crystal does nothing any more");
        return (slot, aim, item);
    }

    private static TilePoint Target(JsonElement p)
    {
        if (!Params.Has(p, "x") || !Params.Has(p, "y")) throw new CommandError(ErrorCodes.BadParams, "give both x and y");
        int x = Params.Int(p, "x"), y = Params.Int(p, "y");
        if (!WorldGen.InWorld(x, y, 10)) throw new CommandError(ErrorCodes.BadParams, $"({x},{y}) is outside the world");
        return new TilePoint(x, y);
    }

    private static int CountOf(Player pl, int type)
    {
        int n = 0;
        for (int i = 0; i < 58; i++) if (!pl.inventory[i].IsAir && pl.inventory[i].type == type) n += pl.inventory[i].stack;
        return n;
    }

    /// <summary>Protected because of what is on the tile (not where it is).</summary>
    /// <summary>The tile itself is a protected object (furniture, station, door, chest; frame-aware: natural piles and
    /// the sword in stone aren't). Location rules (spawn area, NPC houses) don't apply to placing.</summary>
    private static bool IsProtectedObject(int x, int y) =>
        !WorldGen.InWorld(x, y)
        || (Main.tile[x, y].HasTile && LlmPlayer.Observe.TileClass.IsProtectedTile(Main.tile[x, y]));
}
