using LlmPlayer.Core.Inventory;
using Xunit;

namespace LlmPlayer.Core.Tests;

public class CraftRoomTests
{
    private const int Torch = 8, Gel = 23, Wood = 9, Dirt = 2, WorkBench = 36, Arrow = 40;

    /// <summary>All 50 main slots full: 48 Dirt stacks plus the given two, ammo slots empty.</summary>
    private static List<SlotStack> Full(SlotStack a, SlotStack b)
    {
        var slots = new List<SlotStack> { a, b };
        for (int i = 2; i < 50; i++) slots.Add(new SlotStack(i, Dirt, 10, 9999));
        for (int i = 50; i < 58; i++) slots.Add(new SlotStack(i, 0, 0, 0));
        return slots;
    }

    [Fact]
    public void FullInventory_NewItem_DoesNotFit()
    {
        var inv = Full(new SlotStack(0, Gel, 20, 9999), new SlotStack(1, Wood, 30, 9999));
        Assert.False(CraftRoom.Fits(inv, Torch, 9999, ammo: false, yield: 3,
            new[] { new Consumption(new HashSet<int> { Gel }, 1), new Consumption(new HashSet<int> { Wood }, 1) }));
    }

    [Fact]
    public void FullInventory_StackWithRoom_Fits()
    {
        var inv = Full(new SlotStack(0, Torch, 90, 9999), new SlotStack(1, Wood, 30, 9999));
        Assert.True(CraftRoom.Fits(inv, Torch, 9999, false, 3));
    }

    [Fact]
    public void StackAlmostFull_PartialRoomIsNotEnough()
    {
        var inv = Full(new SlotStack(0, Torch, 9998, 9999), new SlotStack(1, Wood, 30, 9999));
        Assert.False(CraftRoom.Fits(inv, Torch, 9999, false, 3));
    }

    [Fact]
    public void ConsumingTheLastIngredients_FreesTheirSlot()
    {
        // The last 10 Wood become a Work Bench: the Wood slot empties first, as in vanilla (ingredients, then the result).
        var inv = Full(new SlotStack(0, Gel, 20, 9999), new SlotStack(1, Wood, 10, 9999));
        var bench = new[] { new Consumption(new HashSet<int> { Wood, 620 }, 10) };
        Assert.True(CraftRoom.Fits(inv, WorkBench, 9999, false, 1, bench));
        var moreWood = Full(new SlotStack(0, Gel, 20, 9999), new SlotStack(1, Wood, 11, 9999));
        Assert.False(CraftRoom.Fits(moreWood, WorkBench, 9999, false, 1, bench));
    }

    [Fact]
    public void Ammo_UsesTheAmmoSlots()
    {
        var inv = Full(new SlotStack(0, Gel, 20, 9999), new SlotStack(1, Wood, 30, 9999));
        Assert.True(CraftRoom.Fits(inv, Arrow, 9999, ammo: true, yield: 25));
        Assert.False(CraftRoom.Fits(inv, Arrow, 9999, ammo: false, yield: 25));
    }

    [Fact]
    public void FreeSlot_TakesAWholeStack()
    {
        var inv = Full(new SlotStack(0, Gel, 20, 9999), new SlotStack(1, 0, 0, 0));
        Assert.True(CraftRoom.Fits(inv, Torch, 9999, false, 3));
        Assert.False(CraftRoom.Fits(inv, 100, 1, false, 2)); // two unstackable items, one slot
    }

    [Fact]
    public void FullReason_NothingCrafted_ListsCheapestStacks()
    {
        var r = CraftRoom.FullReason("Torch", 3, 0, 33, new[] { "Dirt Block 10 (0 c, slot 2)" });
        Assert.StartsWith("inventory_full: no room for Torch x3", r);
        Assert.Contains("nothing crafted, no ingredients used", r);
        Assert.Contains("cheapest stacks: Dirt Block 10 (0 c, slot 2)", r);
        Assert.Contains("drop_item", r);
    }

    [Fact]
    public void FullReason_Partial_SaysHowMany()
    {
        var r = CraftRoom.FullReason("Work Bench", 1, 2, 5, Array.Empty<string>());
        Assert.StartsWith("crafted 2 of 5, then the inventory was full (no room for another Work Bench)", r);
    }

    [Fact]
    public void DroppedNote_NamesPlaceAndId()
    {
        var n = CraftRoom.DroppedNote(new[] { ("Torch", 99, 4270, 546, 12) });
        Assert.Contains("dropped on the ground at your feet: Torch x99 at (4270,546) (id 12)", n);
        Assert.Contains("pick_up_items", n);
    }
}
