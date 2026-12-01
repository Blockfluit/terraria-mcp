using Terraria;
using Terraria.ID;

namespace LlmPlayer.Tasks;

/// <summary>
/// "Select an item temporarily, then put things back." Hotbar items (slots 0-9) are selected by changing
/// <c>Player.selectedItem</c>; an item in the main inventory is swapped into the selected hotbar slot. Selection
/// only changes between uses (itemAnimation == 0 and itemTime == 0), like vanilla's hotbar. <see cref="Restore"/>
/// undoes the swap (if both items are still where we left them) and reselects the originally held slot.
/// Use one lease per task; call <see cref="Restore"/> when the task ends or is cancelled. Main thread only.
/// </summary>
public sealed class HeldItemLease
{
    private readonly Core.Inventory.SlotLease<Item> _lease = new();

    private static ArraySegment<Item> Inv(Player p) => new(p.inventory, 0, 58);
    private static bool Busy(Player p) => p.itemAnimation > 0 || p.itemTime > 0 || p.channel;
    private static bool Empty(Item it) => it == null || it.IsAir;

    public bool Active => _lease.Active;

    /// <summary>Hold the item that was in inventory slot <paramref name="slot"/> (0..57) when the caller picked it,
    /// before any swap of this lease (a slot remembered for a whole task: place, use_item, a weapon). Returns true
    /// once it is the held item. For a slot found by a fresh scan this tick use <see cref="HoldNow"/>.</summary>
    public bool Hold(Player p, int slot) => _lease.Hold(Inv(p), ref p.selectedItem, slot, Busy(p), Empty);

    /// <summary>Hold the item that is in <paramref name="slot"/> right now (a fresh scan: <see cref="BestPickaxe"/>,
    /// the build item, the rope): never answers "held" for an item an earlier swap of this lease put in hand instead
    /// (<see cref="Core.Inventory.SlotLease{T}.HoldNow"/>: a walk swung a placed block at the tile it meant to dig).</summary>
    public bool HoldNow(Player p, int slot) => _lease.HoldNow(Inv(p), ref p.selectedItem, slot, Busy(p), Empty);

    /// <summary>Hold this very item wherever it is now (a weapon: its slot changes when this lease swaps something else
    /// into the hotbar). Seen in instance 0's third Wall of Flesh fight: the Grenades were swapped into the selected slot,
    /// which parked the Musket in their main slot; when the Grenades ran out, Hold(the Musket's new slot) read that slot
    /// as "the Grenades' original slot", answered "held" for the empty hand, and the Musket never fired for 100+ s.</summary>
    public bool HoldItem(Player p, Item item)
    {
        for (int i = 0; i < 58; i++)
            if (ReferenceEquals(p.inventory[i], item)) return !item.IsAir && HoldNow(p, i);
        return false;
    }

    /// <summary>Is the item that was in <paramref name="slot"/> (before any swap of ours) the held item?</summary>
    public bool IsHeld(Player p, int slot) => _lease.IsHeld(Inv(p), p.selectedItem, slot);

    public void Restore(Player p) => _lease.Restore(Inv(p), ref p.selectedItem);

    // ---- item choice -------------------------------------------------------------------------------------------

    /// <summary>Inventory slot (0..57, coins excluded) of the pickaxe with the highest pick power, or -1.</summary>
    public static int BestPickaxe(Player p)
    {
        int best = -1, power = 0;
        for (int i = 0; i < 58; i++)
        {
            var it = p.inventory[i];
            if (it.IsAir || it.pick <= power) continue;
            best = i;
            power = it.pick;
        }
        return best;
    }

    public static int PickPower(Player p) => BestPickaxe(p) is >= 0 and var s ? p.inventory[s].pick : 0;

    /// <summary>Cheap blocks the pathfinder may build with, after any platform.</summary>
    private static readonly int[] CheapBlocks = { ItemID.DirtBlock, ItemID.MudBlock, ItemID.StoneBlock, ItemID.AshBlock, ItemID.ClayBlock, ItemID.Wood };

    public static bool IsPlatform(Item it) => !it.IsAir && it.createTile >= 0 && TileID.Sets.Platforms[it.createTile];

    public static bool IsBuildItem(Item it) => IsPlatform(it) || (!it.IsAir && it.createTile >= 0 && Array.IndexOf(CheapBlocks, it.type) >= 0);

    /// <summary>Slot of the item to build with: any platform first, then the cheapest block; -1 if none.</summary>
    public static int BuildItem(Player p)
    {
        for (int i = 0; i < 58; i++)
            if (IsPlatform(p.inventory[i])) return i;
        foreach (int type in CheapBlocks)
            for (int i = 0; i < 58; i++)
                if (!p.inventory[i].IsAir && p.inventory[i].type == type) return i;
        return -1;
    }

    /// <summary>Slot of the item a walk's build step places (<see cref="Core.Build.BuildReserve.Pick"/>): BuildDown
    /// takes a platform whenever there is one; bridges and climbs use platforms above <paramref name="reserve"/>, then
    /// cheap blocks, then the reserve. -1 if none.</summary>
    public static int BuildItemFor(Player p, bool buildDown, int reserve)
    {
        var pick = Core.Build.BuildReserve.Pick(buildDown, PlatformCount(p), BlockCount(p), reserve);
        if (pick == Core.Build.BuildPick.None) return -1;
        if (pick == Core.Build.BuildPick.Platform)
        {
            for (int i = 0; i < 58; i++)
                if (IsPlatform(p.inventory[i])) return i;
            return -1;
        }
        foreach (int type in CheapBlocks)
            for (int i = 0; i < 58; i++)
                if (!p.inventory[i].IsAir && p.inventory[i].type == type) return i;
        return -1;
    }

    /// <summary>Inventory slot of a cheap block a walk builds with (dirt first, <see cref="CheapBlocks"/> order), or -1.</summary>
    public static int BlockSlot(Player p)
    {
        foreach (int type in CheapBlocks)
            for (int i = 0; i < 58; i++)
                if (!p.inventory[i].IsAir && p.inventory[i].type == type) return i;
        return -1;
    }

    /// <summary>A rope item placed tile by tile (Rope, Vine / Silk / Web Rope; vanilla <c>Main.tileRope</c>; not the
    /// thrown Rope Coils, which are projectiles, and not chains: those are climbable but sold as decoration).</summary>
    public static bool IsRope(Item it) => !it.IsAir && it.createTile >= 0 && Main.tileRope[it.createTile] && it.createTile != TileID.Chain;

    /// <summary>Slot of a rope item (the biggest stack), or -1.</summary>
    public static int RopeSlot(Player p)
    {
        int best = -1;
        for (int i = 0; i < 58; i++)
            if (IsRope(p.inventory[i]) && (best < 0 || p.inventory[i].stack > p.inventory[best].stack)) best = i;
        return best;
    }

    public static int RopeCount(Player p)
    {
        int n = 0;
        for (int i = 0; i < 58; i++)
            if (IsRope(p.inventory[i])) n += p.inventory[i].stack;
        return n;
    }

    public static int PlatformCount(Player p)
    {
        int n = 0;
        for (int i = 0; i < 58; i++)
            if (IsPlatform(p.inventory[i])) n += p.inventory[i].stack;
        return n;
    }

    /// <summary>Cheap blocks a walk may build with (dirt, mud, stone, ash, clay, wood).</summary>
    public static int BlockCount(Player p) => BuildItemCount(p) - PlatformCount(p);

    public static int BuildItemCount(Player p)
    {
        int n = 0;
        for (int i = 0; i < 58; i++)
            if (IsBuildItem(p.inventory[i])) n += p.inventory[i].stack;
        return n;
    }
}
